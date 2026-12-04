using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class CopilotWorkProtocolTests
    {
        static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
        const string Original="content from the real project file";

        public static int Main()
        {
            if (Path.GetFileName(Assembly.GetExecutingAssembly().Location)=="DeskPet.CopilotBridge.exe")
            {
                Console.InputEncoding=new UTF8Encoding(false);
                Console.OutputEncoding=new UTF8Encoding(false);
                try { return BridgeFixture(); }
                catch(Exception error)
                {
                    File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("COPILOT_HOME"),"fixture-error.txt"),error.ToString());
                    return 1;
                }
            }
            try { RunAsync().GetAwaiter().GetResult(); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static void Check(bool condition,string message)
        {
            if (!condition) throw new Exception(message);
        }

        sealed class RuntimeResponse : HttpMessageHandler
        {
            readonly byte[] package;
            internal int Requests;
            internal RuntimeResponse(byte[] package) { this.package=package; }

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                Interlocked.Increment(ref Requests);
                Check(AuthorizationCopilot.IsDownloadingRuntime,"download status is visible while requesting the runtime");
                Check(request.RequestUri.AbsoluteUri=="https://github.com/Eason4869/deskpet/releases/download/v"+
                    ReleaseInfo.DisplayVersion+"/DeskPet-Windows-Copilot-Runtime-"+ReleaseInfo.DisplayVersion+".zip",
                    "runtime download is bound to the installed DeskPet release");
                Check(request.Headers.Authorization==null,"runtime download is anonymous");
                await Task.Delay(30,token).ConfigureAwait(false);
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(package)};
            }
        }

        static byte[] RuntimeArchive(string extraEntry=null)
        {
            using(var data=new MemoryStream())
            {
                using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true))
                {
                    using(var writer=new StreamWriter(zip.CreateEntry("DeskPet.CopilotBridge.exe").Open()))
                        writer.Write("verified bridge fixture");
                    if(extraEntry!=null)
                    {
                        using(var writer=new StreamWriter(zip.CreateEntry(extraEntry).Open()))writer.Write("outside");
                    }
                }
                return data.ToArray();
            }
        }

        static Stream RuntimeMetadata(byte[] package,long? size=null,string digest=null)
        {
            using(var sha=SHA256.Create())
            {
                string hash=digest??BitConverter.ToString(sha.ComputeHash(package)).Replace("-","").ToLowerInvariant();
                return new MemoryStream(Encoding.UTF8.GetBytes(hash+"\n"+
                    (size??package.LongLength).ToString(System.Globalization.CultureInfo.InvariantCulture)+"\n"));
            }
        }

        static async Task<string> ResolveDownloadedRuntimeAsync(GitHubUpdates updates,ConnectionSettings settings,
            Stream manifest,string parent)
        {
            using(manifest)
                return await AuthorizationCopilot.DownloadRuntimeAsync(updates,settings,manifest,parent,CancellationToken.None);
        }

        static async Task RuntimeDownloadAsync(string parent)
        {
            var archive=RuntimeArchive();
            var proxied=new RuntimeResponse(archive);
            var settings=new ConnectionSettings{UseProxy=true,ProxyAddress="127.0.0.1:7890"};
            using(var updates=new GitHubUpdates(new Uri("https://api.github.com/"),new RuntimeResponse(new byte[0])))
            {
                updates.AssetClientFactory=(enabled,address)=>
                {
                    Check(enabled&&address==settings.ProxyAddress,"runtime download uses the configured proxy");
                    return new HttpClient(proxied,false);
                };
                var first=ResolveDownloadedRuntimeAsync(updates,settings,RuntimeMetadata(archive),parent);
                var second=ResolveDownloadedRuntimeAsync(updates,settings,RuntimeMetadata(archive),parent);
                string[] paths=await Task.WhenAll(first,second);
                Check(paths[0]==paths[1]&&Path.IsPathRooted(paths[0])&&File.ReadAllText(paths[0])=="verified bridge fixture",
                    "concurrent calls get the verified extracted bridge");
                Check(proxied.Requests==1,"concurrent calls share one archive download");
                Check(!AuthorizationCopilot.IsDownloadingRuntime,"download status clears when the verified bridge is available");
            }
            var offline=new RuntimeResponse(new byte[0]);
            using(var updates=new GitHubUpdates(new Uri("https://api.github.com/"),offline))
            {
                string path=await ResolveDownloadedRuntimeAsync(updates,new ConnectionSettings(),RuntimeMetadata(archive),parent);
                Check(File.ReadAllText(path)=="verified bridge fixture"&&offline.Requests==0,
                    "a fresh lookup can use the persistent verified runtime archive without a request");
            }
            Console.WriteLine("PASS Copilot runtime download shares verified archive with concurrent and offline requests");

            var wrong=new RuntimeResponse(archive);
            using(var updates=new GitHubUpdates(new Uri("https://api.github.com/"),wrong))
            {
                string rejected=Path.Combine(parent,"rejected");
                await ExpectRuntimeFailureAsync<ApiException>(ResolveDownloadedRuntimeAsync(updates,new ConnectionSettings(),
                    RuntimeMetadata(archive,archive.LongLength+1),rejected),"runtime archive size mismatch must fail");
                await ExpectRuntimeFailureAsync<ApiException>(ResolveDownloadedRuntimeAsync(updates,new ConnectionSettings(),
                    RuntimeMetadata(archive,digest:new String('0',64)),rejected),"runtime archive digest mismatch must fail");
                Check(!Directory.EnumerateFiles(rejected,"*.zip",SearchOption.AllDirectories).Any()&&
                    !Directory.EnumerateFiles(rejected,"*.part",SearchOption.AllDirectories).Any(),
                    "a rejected transfer leaves neither a cached archive nor a partial download");
                await ExpectRuntimeFailureAsync<InvalidDataException>(ResolveDownloadedRuntimeAsync(updates,new ConnectionSettings(),
                    RuntimeMetadata(archive,300L*1024*1024+1),rejected),"oversized runtime manifest must fail");
                Check(wrong.Requests==2,"oversized runtime manifest fails before any request");
                Check(!AuthorizationCopilot.IsDownloadingRuntime,"download status clears when verification fails");
            }
            var traversal=RuntimeArchive("../outside.txt");
            using(var updates=new GitHubUpdates(new Uri("https://api.github.com/"),new RuntimeResponse(traversal)))
            {
                await ExpectRuntimeFailureAsync<InvalidDataException>(ResolveDownloadedRuntimeAsync(updates,new ConnectionSettings(),
                    RuntimeMetadata(traversal),parent),"a verified archive still rejects paths outside the extraction directory");
                Check(!File.Exists(Path.Combine(parent,"outside.txt")),"no runtime archive entry escaped extraction");
            }
            Console.WriteLine("PASS Copilot runtime rejects oversized, truncated, altered and unsafe archives");
        }

        static async Task ExpectRuntimeFailureAsync<T>(Task<string> result,string message) where T:Exception
        {
            try { await result; }
            catch(T) { return; }
            throw new Exception(message);
        }

        static async Task RunAsync()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"copilot-"+Guid.NewGuid().ToString("N").Substring(0,8));
            string project=Path.Combine(root,"project"),accounts=Path.Combine(root,"accounts");
            string file=Path.Combine(project,"example.txt");
            string bridge=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","copilot","DeskPet.CopilotBridge.exe");
            Directory.CreateDirectory(project);
            File.WriteAllText(file,Original);
            Directory.CreateDirectory(Path.GetDirectoryName(bridge));
            File.Copy(Assembly.GetExecutingAssembly().Location,bridge);
            try
            {
                await RuntimeDownloadAsync(Path.Combine(root,"bundles"));
                typeof(AuthorizationAccounts).GetField("StorageDirectory",BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,accounts);
                typeof(AuthorizationAccounts).GetField("Default",BindingFlags.Static|BindingFlags.NonPublic)
                    .SetValue(null,new AuthorizationAccounts(accounts,DeepSeekHarnessAuth.Default));
                AuthorizationAccounts.Save(new AuthorizationLocalRecord{Protocol="copilot-cli",Id="copilot-fixture",AccessToken="fixture"});
                var settings=new PetSettings{AgentEnabled=false,AgentWorkspace=project,AgentApprovalMode=AgentApprovalMode.Ask,ReadReplies=false,
                    Text=new ConnectionSettings{Protocol="copilot-cli",OAuthRegistrationId="copilot-fixture",Model="copilot-fixture",StreamReplies=true}};
                using(var api=new ApiClient())
                using(var chat=new ConversationSession(api,new SilentSpeech(),null))
                {
                    var deltas=new List<string>();
                    chat.MessageUpdated+=message=>deltas.Add(message.Content);
                    await chat.SendTextAsync("ordinary-chat",settings,"DeskPet");
                    Check(deltas.Contains("fixture stream ")&&chat.History.Messages.Last().Content=="fixture stream complete",
                        "ordinary Copilot chat streams a partial and completes the same reply");
                    Console.WriteLine("PASS ordinary Copilot chat still streams");
                }
                settings.AgentEnabled=true;
                await FinishWorkAsync(settings,file,false);
                await CancelWorkAsync(settings,file,false);
                await CancelWorkAsync(settings,file,true);
                await FinishWorkAsync(settings,file,true);
                settings.AgentPlanMode=true;
                using(var api=new ApiClient())
                using(var session=new ConversationSession(api,new SilentSpeech(),null))
                {
                    await session.SendTextAsync("plan-only",settings,"DeskPet");
                    Check(session.History.Messages.Last().Content=="read-only plan"&&File.ReadAllText(file)=="approved content",
                        "planning advertises read tools and rejects a forged write request");
                    Console.WriteLine("PASS Copilot planning only admits read tools");
                }
                var workHomes=File.ReadAllLines(Path.Combine(project,"fixture-runtime-homes.txt"));
                Check(workHomes.Length==5&&workHomes.Distinct(StringComparer.OrdinalIgnoreCase).Count()==5&&
                    workHomes.All(path=>!Directory.Exists(path)),
                    "each Copilot work turn discards the private runtime directory and its transcript");
                Check(Directory.Exists(Path.Combine(accounts,"copilot-runtime")),"the ordinary chat runtime must still be available");
                Console.WriteLine("PASS Copilot work discards SDK transcript state when the turn ends");
            }
            catch(Exception error)
            {
                Console.Error.WriteLine(error.Message);
                string fixtureError=Path.Combine(accounts,"copilot-runtime","fixture-error.txt");
                if(File.Exists(fixtureError))Console.Error.WriteLine(File.ReadAllText(fixtureError));
                throw;
            }
            finally
            {
                File.Delete(bridge);
                string cleanupRoot=Environment.OSVersion.Platform==PlatformID.Win32NT?Maintenance.CachePaths.NativePath(root):root;
                Directory.Delete(cleanupRoot,true);
            }
        }

        static async Task FinishWorkAsync(PetSettings settings,string file,bool allow)
        {
            var approval=new Approval();
            using(var api=new ApiClient())
            using(var session=new ConversationSession(api,new SilentSpeech(),null))
            {
                session.ApprovalProvider=approval;
                Task run=session.SendTextAsync(allow?"read-then-approve":"read-then-deny",settings,"DeskPet",
                    onAgentStarted:()=>RequireApprovalForFixtureFile(session));
                try
                {
                    var arrived=await Task.WhenAny(approval.Request.Task,run,Task.Delay(8000));
                    if(arrived==run)await run;
                    Check(arrived==approval.Request.Task,"bound Copilot work did not use the project tool approval path");
                    var request=await approval.Request.Task;
                    Check(request.ToolName=="write_file"&&request.Arguments.Contains("approved content")&&request.Resource.EndsWith("example.txt"),
                        "approval presents the proposed file and write contents");
                    Check(File.ReadAllText(file)==Original,"the project file stays unchanged while approval is pending");
                }
                finally { approval.Decision.TrySetResult(allow); }
                await run;
                Check(session.History.Messages.Last().Content==(allow?"write allowed":"write denied"),
                    "Copilot receives the host tool result");
                Check(File.ReadAllText(file)==(allow?"approved content":Original),"the host applies only an approved write");
                Console.WriteLine(allow?"PASS Copilot reads and writes the project file after approval":"PASS Copilot reads the project file and honors denied approval");
            }
        }

        static void RequireApprovalForFixtureFile(ConversationSession session)
        {
            // Exercise the existing DeskPet policy for a protected write in this project.
            const BindingFlags privateInstance=BindingFlags.Instance|BindingFlags.NonPublic;
            var operation=typeof(ConversationSession).GetField("active",privateInstance).GetValue(session);
            var workspace=(AgentWorkspace)operation.GetType().GetField("Workspace").GetValue(operation);
            var permissions=(AgentPermissionRuntime)typeof(AgentWorkspace).GetField("kernelPermissions",privateInstance).GetValue(workspace);
            permissions.Add(new AgentPermissionRule{Action="write",Resource="example.txt",Effect=AgentPermissionEffect.Ask});
        }

        static async Task CancelWorkAsync(PetSettings settings,string file,bool wholeTurn)
        {
            var approval=new Approval();
            using(var api=new ApiClient())
            using(var session=new ConversationSession(api,new SilentSpeech(),null))
            {
                session.ApprovalProvider=approval;
                var run=session.SendTextAsync("read-then-cancel-tool",settings,"DeskPet",
                    onAgentStarted:()=>RequireApprovalForFixtureFile(session));
                var reached=await Task.WhenAny(approval.Request.Task,run,Task.Delay(8000));
                if(reached==run)await run;
                Check(reached==approval.Request.Task,"the tool to be canceled did not reach approval");
                if(wholeTurn)await session.StopAsync();
                else File.WriteAllText(Path.Combine(settings.AgentWorkspace,"cancel-pending"),"cancel");
                var finished=await Task.WhenAny(run,Task.Delay(8000));
                Check(finished==run,"canceling one tool blocked the rest of the Copilot turn");
                try { await run; Check(!wholeTurn,"stopping a Copilot work turn must cancel it"); }
                catch(OperationCanceledException) { if(!wholeTurn)throw; }
                if(!wholeTurn)File.Delete(Path.Combine(settings.AgentWorkspace,"cancel-pending"));
                approval.Decision.TrySetResult(true);
                Check(File.ReadAllText(file)==Original,"a late approval for a canceled tool must not change the project file");
                Console.WriteLine(wholeTurn?"PASS stopping Copilot work cancels the pending write":"PASS a canceled Copilot tool cannot write after a late approval");
            }
        }

        static int BridgeFixture()
        {
            var request=(IDictionary<string,object>)Json.DeserializeObject(Console.ReadLine());
            string method=CodexRpcPeer.String(request,"method");
            var parameters=CodexRpcPeer.Object(request,"params");
            var input=CodexRpcPeer.Object(parameters,"input");
            string prompt=CodexRpcPeer.String(input,"prompt");
            string answer="fixture stream complete";
            if(method=="chat")
            {
                Send(new {method="delta",@params=new {text="fixture stream "}});
                Send(new {method="delta",@params=new {text="complete"}});
            }
            else if(method=="work")
            {
                var tools=CodexRpcPeer.Value(input,"tools") as object[];
                var names=tools.Select(tool=>CodexRpcPeer.String((IDictionary<string,object>)tool,"name")).ToArray();
                Check(names.Contains("read_file"),"read_file missing from published tools");
                string working=CodexRpcPeer.String(input,"project");
                Check(Path.IsPathRooted(working)&&Directory.Exists(working),"missing project working directory");
                string home=Environment.GetEnvironmentVariable("COPILOT_HOME");
                File.AppendAllLines(Path.Combine(working,"fixture-runtime-homes.txt"),new[]{home});
                File.WriteAllText(Path.Combine(home,"fixture-transcript.txt"),"SDK work transcript fixture");
                var read=Tool("read","read_file",new {path="example.txt"});
                Check(CodexRpcPeer.String(read,"text").Contains(prompt.Contains("plan-only")?"approved content":Original),
                    "relative read did not return the real project file contents");
                if(prompt.Contains("plan-only"))
                {
                    Check(!names.Contains("write_file"),"plan mode offered a write tool");
                    Check(CodexRpcPeer.Value(Tool("unexpected-write","write_file",new {path="example.txt",content="bad write"}),"success").Equals(false),
                        "unadvertised write request succeeded");
                    answer="read-only plan";
                }
                else if(prompt.Contains("read-then-cancel-tool"))
                {
                    Send(new {id="cancel-write",method="tool/call",@params=new{callId="write",name="write_file",
                        arguments=Json.Serialize(new {path="example.txt",content="unwanted write"})}});
                    string marker=Path.Combine(working,"cancel-pending");
                    var timer=System.Diagnostics.Stopwatch.StartNew();
                    while(!File.Exists(marker)&&timer.ElapsedMilliseconds<8000)Thread.Sleep(20);
                    Check(File.Exists(marker),"work did not reach pending write approval before timeout");
                    Send(new {method="serverRequest/resolved",@params=new {requestId="cancel-write"}});
                    answer="write tool canceled";
                }
                else
                {
                    Check(names.Contains("write_file"),"write_file missing from published tools");
                    var write=Tool("write","write_file",new {path="example.txt",content="approved content"});
                    answer=(bool)write["success"]?"write allowed":"write denied";
                }
                var followUp=Call("continue","work/continue",new {});
                Check(CodexRpcPeer.Value(followUp,"prompt")==null,"settled work request should not need continuation");
            }
            else throw new InvalidDataException("Unknown fixture operation "+method);
            Send(new {id=request["id"],result=new {text=answer}});
            return 0;
        }

        static IDictionary<string,object> Tool(string id,string name,object args)
        {
            return Call(id,"tool/call",new {callId=id,name,arguments=Json.Serialize(args)});
        }

        static IDictionary<string,object> Call(string id,string method,object parameters)
        {
            Send(new {id,method,@params=parameters});
            var reply=Json.Deserialize<Dictionary<string,object>>(Console.ReadLine());
            Check(CodexRpcPeer.String(reply,"id")==id,"unexpected response ID");
            return CodexRpcPeer.Object(reply,"result");
        }

        static void Send(object message) { Console.WriteLine(Json.Serialize(message)); }

        sealed class SilentSpeech:IReplySpeech
        {
            public Task SpeakAsync(string reply,PetSettings settings,CancellationToken cancel) { return Task.CompletedTask; }
            public void SetVolume(int volume) { }
            public void Stop() { }
            public void Dispose() { }
        }

        sealed class Approval:IAgentApprovalProvider
        {
            internal readonly TaskCompletionSource<AgentApprovalRequest> Request=new TaskCompletionSource<AgentApprovalRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
            internal readonly TaskCompletionSource<bool> Decision=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            public Task<bool> ApproveAsync(AgentApprovalRequest request)
            {
                Request.TrySetResult(request);
                return Decision.Task;
            }
        }
    }
}

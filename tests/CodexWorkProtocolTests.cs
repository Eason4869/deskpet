using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class CodexWorkProtocolTests
    {
        public static int Main(string[] args)
        {
            if(args.Length==3 && Path.GetFileName(args[0])=="npm-loader.js" && args[1]=="--acp" && args[2]=="--stdio")return AcpFixture();
            if (args.Length > 0 && args[0] == "--acp") return AcpFixture();
            if (args.Length > 0 && args[0] == "--codex-fixture") return Fixture();
            if (args.Length > 0 && args[0] == "--codex-continuation-fixture") return ContinuationFixture();
            try { Run().GetAwaiter().GetResult(); Console.WriteLine("Codex work protocol: passed"); return 0; }
            catch (Exception error) { Console.Error.WriteLine(error); return 1; }
        }

        static int AcpFixture()
        {
            var serializer=new JavaScriptSerializer();
            string line;
            while((line=Console.ReadLine())!=null) {
                var call=serializer.Deserialize<Dictionary<string,object>>(line);
                if(Convert.ToString(call["jsonrpc"])!="2.0") return 3;
                object result=new {};
                switch(Convert.ToString(call["method"])) {
                    case "session/new": result=new {sessionId="test",models=new {currentModelId="fixture",availableModels=new[]{new {modelId="fixture"}}}}; break;
                    case "session/set_model": Thread.Sleep(5000); break;
                    case "session/prompt":
                        string output="fixture reply";
                        if(line.Contains("review-example")) {
                            Console.WriteLine(serializer.Serialize(new {jsonrpc="2.0",id="approval",method="session/request_permission",
                                @params=new {sessionId="test",toolCall=new {toolCallId="tool1",title="Write example",kind="edit",rawInput=new {path="test.txt"}},
                                options=new[]{new {optionId="once",kind="allow_once"},new {optionId="always",kind="allow_always"}}}}));
                            var reply=serializer.Deserialize<Dictionary<string,object>>(Console.ReadLine());
                            var outcome=CodexRpcPeer.Object(CodexRpcPeer.Object(reply,"result"),"outcome");
                            output=CodexRpcPeer.String(outcome,"outcome")+" "+CodexRpcPeer.String(outcome,"optionId");
                        }
                        Console.WriteLine(serializer.Serialize(new {jsonrpc="2.0",method="session/update",@params=new {sessionId="test",update=new {sessionUpdate="agent_message_chunk",content=new {type="text",text=output}}}}));
                        string stop="end_turn";
                        foreach(var reason in new[]{"cancelled","refusal","max_tokens","max_turn_requests","unknown"})
                            if(line.Contains("finish-"+reason))stop=reason;
                        result=line.Contains("finish-missing")?(object)new {}:new {stopReason=stop}; break;
                }
                Console.WriteLine(serializer.Serialize(new {jsonrpc="2.0",id=call["id"],result}));
            }
            return 0;
        }

        sealed class AcpApproval:ICancellableAgentApprovalProvider
        {
            internal bool Allow,Asked;
            public Task<bool> ApproveAsync(AgentApprovalRequest review){throw new Exception("Expected cancellable review");}
            public Task<bool> ApproveAsync(AgentApprovalRequest review,CancellationToken cancel)
            {
                Asked=true;
                if(review.CallId!="tool1" || review.ToolName!="Write example" || !review.Arguments.Contains("test.txt"))
                    throw new Exception("ACP approval omitted operation details");
                return Task.FromResult(Allow);
            }
        }

        static async Task AcpRequests()
        {
            var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"deskpet ACP & fixtures "+Guid.NewGuid().ToString("N")));
            string path=Environment.GetEnvironmentVariable("PATH");
            try {
                var shimDir=Directory.CreateDirectory(Path.Combine(dir.FullName,"npm prefix"));
                var package=Directory.CreateDirectory(Path.Combine(shimDir.FullName,"node_modules","@github","copilot"));
                string loader=Path.Combine(package.FullName,"npm-loader.js");
                File.WriteAllText(loader,"fixture");
                File.WriteAllText(Path.Combine(shimDir.FullName,"copilot.cmd"),"exit /b 99");
                File.Copy(Assembly.GetExecutingAssembly().Location,Path.Combine(shimDir.FullName,"node.exe"));
                Environment.SetEnvironmentVariable("PATH",shimDir.FullName+Path.PathSeparator+path);
                var login=SubscriptionCli.StartInfo("copilot-cli",dir.FullName,true);
                if(login.FileName!=Path.Combine(shimDir.FullName,"node.exe") || login.Arguments!=WindowsCommandRunner.Quote(loader)+" login" || login.UseShellExecute)
                    throw new Exception("npm login entry point");
                var npmModels=await SubscriptionCli.RunAsync(new ConnectionSettings{Protocol="copilot-cli"},null,null,dir.FullName,CancellationToken.None);
                if(npmModels.Count!=1 || npmModels[0]!="fixture")throw new Exception("npm ACP launcher");
                File.Copy(Assembly.GetExecutingAssembly().Location,Path.Combine(dir.FullName,"copilot.exe"));
                Environment.SetEnvironmentVariable("PATH",dir.FullName+Path.PathSeparator+path);
                var settings=new ConnectionSettings{Protocol="copilot-cli",Model="fixture"};
                var models=await SubscriptionCli.RunAsync(settings,null,null,dir.FullName,CancellationToken.None);
                if(models.Count!=1 || models[0]!="fixture") throw new Exception("ACP model discovery");
                var text=await SubscriptionCli.RunAsync(settings,new[]{new ChatMessage("user","hello")},null,dir.FullName,CancellationToken.None);
                if(text[0]!="fixture reply") throw new Exception("ACP prompt");
                foreach(string reason in new[]{"cancelled","refusal","max_tokens","max_turn_requests","unknown","missing"}) {
                    string partial="";
                    try {
                        await SubscriptionCli.RunAsync(settings,new[]{new ChatMessage("user","finish-"+reason)},chunk=>partial+=chunk,dir.FullName,CancellationToken.None);
                        throw new Exception("ACP accepted incomplete reply: "+reason);
                    }
                    catch(OperationCanceledException) {if(reason!="cancelled")throw;}
                    catch(ApiException error) {
                        string expected=reason=="unknown" || reason=="missing"?"acp_invalid_completion":"acp_"+reason;
                        if(reason=="cancelled" || error.Code!=expected)throw;
                    }
                    if(partial!="fixture reply")throw new Exception("Fixture failed to stream partial text before "+reason);
                }
                try {
                    await SubscriptionCli.RunAsync(settings,null,null,dir.FullName,CancellationToken.None,
                        new object[]{new SubscriptionCli.AudioBlock{data="AA=="}});
                    throw new Exception("Unadvertised ACP audio input accepted");
                }
                catch(ApiException error) {if(!error.Message.Contains("ACP"))throw;}
                try {
                    await SubscriptionCli.RunAsync(settings,null,null,dir.FullName,CancellationToken.None,
                        new object[]{new {type="text",text="audio"}},"audio");
                    throw new Exception("Text acknowledged as synthesized audio");
                }
                catch(ApiException error) {if(!error.Message.Contains("audio"))throw;}
                foreach(bool allow in new[]{false,true}) {
                    var review=new AcpApproval{Allow=allow};
                    var result=await SubscriptionCli.RunAsync(settings,new[]{new ChatMessage("user","review-example")},null,dir.FullName,CancellationToken.None,approval:review);
                    if(!review.Asked || result[0]!=(allow?"selected once":"cancelled ")) throw new Exception("ACP permission round trip");
                }
                settings.Model="pending";
                using(var stop=new CancellationTokenSource(400)) {
                    try {await SubscriptionCli.RunAsync(settings,new[]{new ChatMessage("user","cancel")},null,dir.FullName,stop.Token); throw new Exception("ACP cancellation ignored");}
                    catch(OperationCanceledException) {if(!stop.IsCancellationRequested)throw;}
                }
            }
            finally {Environment.SetEnvironmentVariable("PATH",path); dir.Delete(true);}
        }

        static async Task Run()
        {
            await AcpRequests();
            var payload = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(
                "{\"tokenUsage\":{\"last\":{\"totalTokens\":12500},\"total\":{\"totalTokens\":999999},\"modelContextWindow\":258400}}");
            int used, capacity;
            if (!CodexWorkRun.TryReadContextUsage(payload, out used, out capacity) || used != 12500 || capacity != 258400)
                throw new Exception("Work context must use the latest reported tokens and effective window, rather than lifetime usage.");
            var noWindow = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(
                "{\"tokenUsage\":{\"last\":{\"totalTokens\":42},\"modelContextWindow\":null}}");
            if (!CodexWorkRun.TryReadContextUsage(noWindow, out used, out capacity) || used != 42 || capacity != 0 ||
                CodexWorkRun.TryReadContextUsage(new Dictionary<string,object>(), out used, out capacity))
                throw new Exception("Missing capacity preserves measured usage, and missing usage does not become zero.");
            string scratch = Path.Combine(Directory.GetCurrentDirectory(), "work", "codex-protocol-" + Guid.NewGuid().ToString("N"));
            await ResumePreparedWork(scratch);
            var savedDirectory=new CodexWorkBinding{ThreadId="remembered-thread",WorkDirectory=scratch};
            if(!CodexWorkRun.ThreadMatchesDirectory(savedDirectory,scratch+Path.DirectorySeparatorChar)||
                CodexWorkRun.ThreadMatchesDirectory(savedDirectory,Path.Combine(scratch,"other"))||
                CodexWorkRun.ThreadMatchesDirectory(new CodexWorkBinding{ThreadId="legacy-thread"},scratch))
                throw new Exception("Codex resume requires a verified matching work directory and must start fresh after explicit rebinding.");
            var credentials = new CodexAccessLease { AccessToken = "fixture-token-not-secret", ProxyMode = "manual", ProxyAddress = "127.0.0.1:3210" };
            var manual = CodexWorkRun.StartInfo("codex.exe", scratch, scratch, "fixture", credentials, false);
            if (manual.EnvironmentVariables["HTTPS_PROXY"] != "http://127.0.0.1:3210/" ||
                manual.EnvironmentVariables["DESKPET_CODEX_ACCESS_TOKEN"] != credentials.AccessToken ||
                manual.Arguments.Contains(credentials.AccessToken) || !manual.Arguments.Contains("features.shell_tool=false") ||
                !manual.Arguments.Contains("shell_environment_policy.inherit=core") ||
                !manual.Arguments.Contains("shell_environment_policy.ignore_default_excludes=false") ||
                !manual.Arguments.Contains("shell_environment_policy.exclude=['DESKPET_CODEX_ACCESS_TOKEN','HTTP_PROXY','HTTPS_PROXY']"))
                throw new Exception("Manual proxy, runtime-only token and disabled command policy must be enforced together.");
            credentials.ProxyMode = "direct";
            var direct = CodexWorkRun.StartInfo("codex.exe", scratch, scratch, "fixture", credentials, true);
            if (direct.EnvironmentVariables["HTTPS_PROXY"] != null || !direct.Arguments.Contains("features.system_proxy_fallback=false"))
                throw new Exception("Direct connection must not inherit a proxy from the shell.");
            if (!CodexRuntimeLocator.SupportsVersionBanner("codex-cli 0.171.0-alpha.13.2") ||
                CodexRuntimeLocator.SupportsVersionBanner("codex-cli 0.170.0"))
                throw new Exception("The runtime compatibility floor must reject unsupported releases.");
            var provider = new TextProviderSettings { Id = "fixture", Connection = new ConnectionSettings { Protocol = "codex-oauth", OAuthRegistrationId = "trial" }, Models = new List<string> { "fixture-model" } };
            var store = new AgentSessionStore(Path.Combine(scratch, "sessions"));
            var existingModel = new AgentSessionModel("existing", "project", "conversation");
            using (var existing = new ConversationSession(new ApiClient(), new Silent(), () => null))
            {
                existing.ConfigureKernelSession(existingModel, store);
                ChatMessage user;
                var reply = existing.History.BeginTurn("a previously sent native request", "text", out user);
                existing.History.Update(reply.Id, "the native reply", "complete");
                existing.SetCodexBinding(provider, "fixture-model");
                var binding = store.Load("project", "conversation").Codex;
                if (binding.ProviderId != provider.Id || binding.RegistrationId != "trial" || binding.Model != "fixture-model" ||
                    binding.ProjectId != "project" || !String.IsNullOrEmpty(binding.ThreadId) ||
                    existing.History.Messages[0].Id != user.Id)
                    throw new Exception("Switching an existing native conversation must persist Codex selection without replacing its history or inheriting a thread.");

                const string followUp = "continue from the native reply";
                var messages = existing.History.ForRequest("system instructions", followUp);
                using (var workspace = new AgentWorkspace(scratch))
                {
                    var settings = new PetSettings { SaveChatHistory = true };
                    var run = new CodexWorkRun(workspace, existingModel, credentials, null, null,
                        settings, null, null, null);
                    var serializer = new JavaScriptSerializer();
                    for (int i = 0; i < 8; i++)
                    {
                        var pastUser = new ChatMessage("user", "begin-" + i + " " + new string('x', 1350) + " end-" + i);
                        if (i == 0) pastUser.SetAttachments(new[] { ChatAttachment.FromText("decision.txt", "approved scope") });
                        messages.Insert(messages.Count - 1, pastUser);
                        messages.Insert(messages.Count - 1, new ChatMessage("assistant", "reply-" + i));
                    }
                    messages[messages.Count - 1].SetAttachments(new[] { ChatAttachment.FromText("current.txt", "current attachment") });
                    string firstInput = serializer.Serialize(run.BuildInput(followUp, messages, includePriorMessages: true));
                    string resumedInput = serializer.Serialize(run.BuildInput(followUp, messages));
                    if (!firstInput.Contains("user: a previously sent native request") || !firstInput.Contains("assistant: the native reply") ||
                        !firstInput.Contains(new string('x', 1350)) || !firstInput.Contains("decision.txt") || !firstInput.Contains("approved scope") ||
                        !firstInput.Contains(followUp) || resumedInput.Contains("Prior messages") || !resumedInput.Contains(followUp))
                        throw new Exception("A new Codex thread must receive the entire fitting history, while a resumed thread gets only the new request.");

                    string compacted = serializer.Serialize(run.BuildInput(followUp, messages, includePriorMessages: true, modelCapacity: 1024));
                    if (compacted.Contains(new string('x', 1350)) || !compacted.Contains("begin-0") || !compacted.Contains("end-0") ||
                        !compacted.Contains("begin-7") || !compacted.Contains("end-7") || !compacted.Contains(followUp) ||
                        !compacted.Contains("current attachment") || compacted.Length >= 3000)
                        throw new Exception("An oversized transfer must compact old and new history within the budget without clipping the follow-up.");
                }

                existing.SetCodexBinding(null, null);
                if (existing.SubscriptionBinding(true) != null || store.Load("project", "conversation").Codex != null)
                    throw new Exception("The native route must remain selectable until a Codex thread has been created.");
                existing.SetCodexBinding(provider, "fixture-model");

                existingModel.Codex.ThreadId = "original-thread";
                existingModel.Codex.ToolsetVersion = 4;
                existingModel.Codex.WorkDirectory = scratch;
                var otherAccount = provider.Copy();
                otherAccount.Connection.OAuthRegistrationId = "other-account";
                existing.SetCodexBinding(otherAccount, "fixture-model");
                var switched = existing.SubscriptionBinding(true);
                if (switched == null || switched.RegistrationId != "other-account" || !String.IsNullOrEmpty(switched.ThreadId) ||
                    switched.ToolsetVersion != 0 || switched.WorkDirectory != null)
                    throw new Exception("Switching Codex accounts starts a fresh thread without leaking the previous thread.");
                existing.SetCodexBinding(null, null);
                if (existing.SubscriptionBinding(true) != null || store.Load("project", "conversation").Codex != null)
                    throw new Exception("A Codex-bound work conversation can switch directly to ordinary API models.");
                existing.SetCodexBinding(provider, "fixture-model");
                var rebound = existing.SubscriptionBinding(true);
                if (rebound == null || rebound.ProviderId != provider.Id || !String.IsNullOrEmpty(rebound.ThreadId))
                    throw new Exception("Switching from an API model back to Codex starts a fresh thread with the local history.");
            }
            using (var subscribed = new ConversationSession(new ApiClient(), new Silent(), () => null))
            {
                subscribed.ConfigureKernelSession(new AgentSessionModel("subscribed", "project", "conversation-b"), null);
                subscribed.SetCodexBinding(provider, "fixture-model");
                var noApiKey = new PetSettings { AgentEnabled = true };
                noApiKey.Text.BaseUrl = "https://api.openai.com/v1";
                noApiKey.Text.ApiKey = "";
                noApiKey.TextProviders.Add(provider.Copy());
                subscribed.ValidateTextRoute(noApiKey);
                noApiKey.TextProviders.Clear();
                bool removedProviderRejected = false;
                try { subscribed.ValidateTextRoute(noApiKey); }
                catch (ApiException error) { removedProviderRejected = error.Message == TextResources.Get("conversation.modelPicker.choose"); }
                if (!removedProviderRejected) throw new Exception("A removed subscription must prompt for a model before starting a Work request.");
            }
            var started = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--codex-fixture");
            string trace = Path.Combine(scratch, "stdio-fixture-trace.log");
            started.EnvironmentVariables["DESKPET_TEST_CODEX_TRACE"] = trace;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12)))
            using (var peer = new CodexRpcPeer(started))
            {
                var notifications = new List<string>();
                var known = new TaskCompletionSource<bool>();
                var cleared = new TaskCompletionSource<bool>();
                peer.Notification = (method, data) =>
                {
                    notifications.Add(method);
                    if (method == "turn/completed") known.TrySetResult(true);
                };
                peer.ServerRequest = async (method, data, cancel) =>
                {
                    if (method == "item/fileChange/requestApproval") return new { decision = "decline" };
                    if (method == "item/tool/call" && CodexRpcPeer.String(data,"tool") == "deskpet_capture_app")
                    {
                        using (var bitmap = new System.Drawing.Bitmap(16, 12))
                        using (var png = new MemoryStream())
                        {
                            bitmap.SetPixel(5, 4, System.Drawing.Color.CornflowerBlue);
                            bitmap.Save(png, System.Drawing.Imaging.ImageFormat.Png);
                            var frame = AgentImageInspection.Parse("window.png", png.ToArray(), "");
                            return CodexWorkRun.DevelopmentReply(frame.Summary(), true, frame);
                        }
                    }
                    try { await Task.Delay(Timeout.Infinite, cancel).ConfigureAwait(false); }
                    catch (OperationCanceledException) { cleared.TrySetResult(true); }
                    return new { decision = "cancel" };
                };
                try { await CodexWorkRun.InitializeAsync(peer, timeout.Token); }
                catch (Exception error)
                {
                    string details = File.Exists(trace) ? File.ReadAllText(trace) : "The fixture wrote no startup trace.";
                    throw new InvalidOperationException("The fixture did not complete initialize. " + details, error);
                }
                IDictionary<string, object> result;
                try
                {
                    result = await peer.CallAsync("turn/start", new { threadId = "th-a", prompt = "\u4fee\u590d \uc548\ub155 \u3072\u3089\u304c\u306a" }, timeout.Token);
                }
                catch (Exception error) { throw new InvalidOperationException("The fixture did not accept the UTF-8 turn.", error); }
                if (CodexRpcPeer.String(result, "accepted") != "yes") throw new Exception("Reply must match the outgoing request id.");
                using (timeout.Token.Register(() => { known.TrySetCanceled(); cleared.TrySetCanceled(); }))
                    await Task.WhenAll(known.Task, cleared.Task);
                if (String.Join(",", notifications) != "item/started,serverRequest/resolved,turn/completed") throw new Exception("Notifications must be received in wire order.");
            }
        }

        static async Task ResumePreparedWork(string scratch)
        {
            Directory.CreateDirectory(scratch);
            var model=new AgentSessionModel("continue-session","continue-project","continue-conversation");
            var start=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--codex-continuation-fixture") {
                WorkingDirectory=scratch,UseShellExecute=false
            };
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(25)))
            using(var controller=new AgentQuestionController())
            using(var workspace=new AgentWorkspace(scratch))
            using(var peer=new CodexRpcPeer(start))
            {
                workspace.ConfigureDesktopSession();
                workspace.ConfigureWorkCompletion();
                string skills=Path.Combine(scratch,"skills"),fixtureSkill=Path.Combine(skills,"fixture-ref");
                Directory.CreateDirectory(fixtureSkill);
                File.WriteAllText(Path.Combine(fixtureSkill,"SKILL.md"),
                    "---\nname: fixture-ref\ndescription: Trusted fixture skill\n---\nVerifiable fixture skill body.");
                workspace.ConfigureInstructions(true,"",skills);
                if(!new JavaScriptSerializer().Serialize(workspace.DevelopmentToolsForCodex()).Contains("deskpet_load_skill"))
                    throw new Exception("Codex must expose the registered trusted skill loader.");
                var task=new AgentTaskState{Workspace=scratch,Goal="Keep the same work goal"};
                workspace.BeginTask(task);
                int skipped=0;
                controller.Changed+=delegate {
                    foreach(var question in controller.Requests)
                        if(controller.Submit(question.SessionId,question.TaskId,question.CallId,new AgentQuestionAnswer{Skipped=true}))
                            Interlocked.Increment(ref skipped);
                };
                var retries=new List<int>();workspace.ReplyRetrying=retries.Add;
                var run=new CodexWorkRun(workspace,model,new CodexAccessLease(),null,controller,new PetSettings(),_=>{},_=>{},null);
                var inputs=new object[]{new{type="text",text=task.Goal}};
                string text;
                try
                {
                    text=await run.RunPreparedTurnsAsync(peer,"resume-fixture",new CodexWorkBinding{Model="fixture"},
                        inputs,"never",_=>{},cancel.Token);
                }
                catch(Exception error)
                {
                    string trace=Path.Combine(scratch,"continuation-fixture.log");
                    throw new InvalidOperationException(File.Exists(trace)?File.ReadAllText(trace):"Continuation fixture produced no trace.",error);
                }
                if(!text.Trim().EndsWith("DONE",StringComparison.Ordinal)||skipped!=1||
                    workspace.TaskState.Id!=task.Id||workspace.TaskState.ModelRequests!=3||workspace.TaskState.WorkResultStatus!="complete"||
                    String.Join(",",retries)!="1,2")
                    throw new Exception("Codex should continue twice in the original task and complete after a skipped native question.");
            }
            Console.WriteLine("PASS Codex continued twice and returned a skipped question to the original work turn");
        }

        static int ContinuationFixture()
        {
            var encoding=new System.Text.UTF8Encoding(false,true);
            using(var input=new StreamReader(Console.OpenStandardInput(),encoding,false))
            using(var output=new StreamWriter(Console.OpenStandardOutput(),encoding){AutoFlush=true})
                return ExchangeContinuations(input,output);
        }

        static int ExchangeContinuations(TextReader input,TextWriter output)
        {
            var codec=new JavaScriptSerializer();
            const string thread="resume-fixture";
            const string trace="continuation-fixture.log";
            File.AppendAllText(trace,"Started the continuation fixture.\n");
            for(int index=1;index<=3;index++)
            {
                string turn="fixture-turn-"+index;
                string line=input.ReadLine();
                var request=codec.DeserializeObject(line) as IDictionary<string,object>;
                File.AppendAllText(trace,"Turn "+index+" "+CodexRpcPeer.String(request,"method")+" "+line+"\n");
                if(CodexRpcPeer.String(request,"method")!="turn/start"||!codec.Serialize(request).Contains("Keep the same work goal"))return 21;
                if(index==3)output.WriteLine(codec.Serialize(new {method="turn/completed",@params=new{threadId=thread,
                    turn=new{id="fixture-turn-1",status="failed"}}}));
                output.WriteLine(codec.Serialize(new {method="turn/started",@params=new{threadId=thread,turn=new{id=turn}}}));
                output.WriteLine(codec.Serialize(new {id=request["id"],result=new{turn=new{id=turn}}}));
                if(index==3)
                {
                    output.WriteLine(codec.Serialize(new{id="question",method="item/tool/requestUserInput",@params=new{
                        threadId=thread,turnId=turn,itemId="question-item",questions=new[]{new{id="decision",question="Which option?",
                            options=new[]{new{label="A"},new{label="B"}}}}}}));
                    string skipped=input.ReadLine();
                    File.AppendAllText(trace,"Question reply: "+skipped+"\n");
                    if(String.IsNullOrWhiteSpace(skipped)||!skipped.Contains("\"decision\":{\"answers\":[]}"))return 22;
                    output.WriteLine(codec.Serialize(new{id="skill",method="item/tool/call",@params=new{
                        threadId=thread,turnId=turn,callId="skill",tool="deskpet_load_skill",arguments=new{name="fixture-ref"}}}));
                    string skill=input.ReadLine();
                    if(String.IsNullOrWhiteSpace(skill)||!skill.Contains("Verifiable fixture skill body."))return 24;
                    output.WriteLine(codec.Serialize(new{id="result",method="item/tool/call",@params=new{
                        threadId=thread,turnId=turn,callId="result",tool="deskpet_report_work_result",
                        arguments=new{status="complete",kind="answer",summary="Answered"}}}));
                    string result=input.ReadLine();
                    File.AppendAllText(trace,"Result reply: "+result+"\n");
                    if(String.IsNullOrWhiteSpace(result)||!result.Contains("\"success\":true"))return 23;
                }
                output.WriteLine(codec.Serialize(new {method="item/agentMessage/delta",@params=new{threadId=thread,turnId=turn,
                    itemId="answer-"+index,delta=index==3?"DONE":"checking"}}));
                output.WriteLine(codec.Serialize(new {method="turn/completed",@params=new{threadId=thread,turn=new{id=turn,status=index==1?"interrupted":"completed"}}}));
                File.AppendAllText(trace,"Completed fixture turn "+index+"\n");
            }
            return 0;
        }

        static int Fixture()
        {
            string trace = Environment.GetEnvironmentVariable("DESKPET_TEST_CODEX_TRACE");
            Action<string> record = value =>
            {
                if (!String.IsNullOrEmpty(trace)) File.AppendAllText(trace, value + Environment.NewLine);
            };
            record("Started fixture.");
            var encoding = new System.Text.UTF8Encoding(false, true);
            try
            {
                using (var input = new StreamReader(Console.OpenStandardInput(), encoding, false))
                using (var output = new StreamWriter(Console.OpenStandardOutput(), encoding) { AutoFlush = true })
                {
                    record("Opened redirected streams.");
                    return Exchange(input, output, record);
                }
            }
            catch (Exception error)
            {
                record(error.GetType().Name + " " + error.HResult.ToString("x8"));
                return 9;
            }
        }

        static int Exchange(TextReader input, TextWriter output, Action<string> record)
        {
            var codec = new JavaScriptSerializer();
            var first = input.ReadLine();
            record(first == null ? "Initialize reached EOF." : "Read initialize line.");
            var init = (Dictionary<string, object>)codec.DeserializeObject(first);
            var startup = CodexRpcPeer.Object(init, "params");
            if (CodexRpcPeer.String(init, "method") != "initialize" ||
                !Equals(CodexRpcPeer.Value(CodexRpcPeer.Object(startup, "capabilities"), "experimentalApi"), true))
            {
                record("Initialize parameters did not match.");
                return 5;
            }
            output.WriteLine(codec.Serialize(new { id = init["id"], result = new { } }));
            record("Wrote initialize response.");
            var ready = (Dictionary<string, object>)codec.DeserializeObject(input.ReadLine());
            if (CodexRpcPeer.String(ready, "method") != "initialized") return 6;
            var request = (Dictionary<string, object>)codec.DeserializeObject(input.ReadLine());
            var parameters = (Dictionary<string, object>)request["params"];
            if (!Equals(parameters["prompt"], "\u4fee\u590d \uc548\ub155 \u3072\u3089\u304c\u306a")) return 4;
            output.WriteLine(codec.Serialize(new { method = "item/started", @params = new { threadId = "th-a", turnId = "turn-1" } }));
            output.WriteLine(codec.Serialize(new { id = "approval-1", method = "item/fileChange/requestApproval", @params = new { threadId = "th-a" } }));
            output.WriteLine(codec.Serialize(new { id = request["id"], result = new { accepted = "yes" } }));
            var decision = (Dictionary<string, object>)codec.DeserializeObject(input.ReadLine());
            if (!Equals(decision["id"], "approval-1") || !codec.Serialize(decision).Contains("decline")) return 2;
            output.WriteLine(codec.Serialize(new {id="tool-1",method="item/tool/call",@params=new {threadId="th-a",turnId="turn-1",
                callId="fixture-call",tool="deskpet_capture_app",arguments=new {app_handle="fixture"}}}));
            var call = (Dictionary<string,object>)codec.DeserializeObject(input.ReadLine());
            var toolResult = CodexRpcPeer.Object(call,"result");
            var items = CodexRpcPeer.Value(toolResult,"contentItems") as object[];
            if (!Equals(call["id"],"tool-1") || !Equals(CodexRpcPeer.Value(toolResult,"success"),true) || items == null || items.Length != 2 ||
                CodexRpcPeer.String(items[0] as IDictionary<string,object>,"type") != "inputText") return 7;
            var snapshot = items[1] as IDictionary<string,object>;
            const string prefix = "data:image/png;base64,";
            string imageUrl = CodexRpcPeer.String(snapshot,"imageUrl");
            if (CodexRpcPeer.String(snapshot,"type") != "inputImage" || !imageUrl.StartsWith(prefix,StringComparison.Ordinal)) return 8;
            using (var png = new MemoryStream(Convert.FromBase64String(imageUrl.Substring(prefix.Length))))
            using (var bitmap = new System.Drawing.Bitmap(png))
                if (bitmap.Size.Width != 16 || bitmap.Size.Height != 12 || bitmap.GetPixel(5,4).ToArgb() != System.Drawing.Color.CornflowerBlue.ToArgb()) return 9;
            output.WriteLine(codec.Serialize(new { id = "question-2", method = "item/tool/requestUserInput", @params = new { threadId = "th-a" } }));
            output.WriteLine(codec.Serialize(new { method = "serverRequest/resolved", @params = new { requestId = "question-2", threadId = "th-a" } }));
            output.WriteLine(codec.Serialize(new { method = "turn/completed", @params = new { threadId = "th-a", turnId = "turn-1" } }));
            if (input.ReadLine() != null) return 3;
            return 0;
        }

        sealed class Silent : IReplySpeech
        {
            public Task SpeakAsync(string reply, PetSettings settings, CancellationToken cancel) { return Task.FromResult(true); }
            public void SetVolume(int volume) { }
            public void Stop() { }
            public void Dispose() { }
        }
    }
}

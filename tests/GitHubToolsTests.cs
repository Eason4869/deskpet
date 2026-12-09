using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
namespace Dafeiyu.Tests
{
    public static class GitHubToolsTests
    {
        static int checks;static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;Console.WriteLine("PASS "+why);}
        sealed class Handler:HttpMessageHandler
        {
            public readonly List<string> Requests=new List<string>();public string Body="",CiBody;
            public bool RepositoryCreated,PullCreated,FailPullResponse,RejectWrite;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                Requests.Add(request.Method+" "+request.RequestUri+" auth="+(request.Headers.Authorization==null?"none":request.Headers.Authorization.Scheme+" "+request.Headers.Authorization.Parameter));
                string path=request.RequestUri.AbsolutePath;
                if(request.Content!=null)Body=request.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                string json=path.Contains("/contents/")?"{\"type\":\"file\",\"encoding\":\"base64\",\"content\":\"" + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("hello github")) + "\"}":path.Contains("/issues")?"{\"number\":7,\"title\":\"bug\",\"body\":\"body\"}":"{\"ok\":true}";
                if(path=="/user" && request.Headers.UserAgent.Count>0)json="{\"login\":\"fixture-user\"}";
                if(request.Method==HttpMethod.Post && RejectWrite)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                if(path=="/user/repos")
                {
                    RepositoryCreated=true;
                    json="{\"full_name\":\"fixture-user/new-repo\",\"default_branch\":\"main\",\"private\":true,\"html_url\":\"https://example.test/untrusted\"}";
                }
                if(path=="/repos/fixture-user/new-repo")
                {
                    if(!RepositoryCreated)return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                    json="{\"full_name\":\"fixture-user/new-repo\",\"default_branch\":\"main\",\"private\":true}";
                }
                if(path=="/repos/fixture-user/new-repo/git/ref/heads/fixture-change")
                    json="{\"ref\":\"refs/heads/fixture-change\",\"object\":{\"sha\":\""+PinnedCommit+"\"}}";
                if(path=="/repos/fixture-user/new-repo/pulls")
                {
                    string pull="{\"number\":18,\"head\":{\"ref\":\"fixture-change\",\"sha\":\""+PinnedCommit+
                        "\",\"repo\":{\"full_name\":\"fixture-user/new-repo\"}},\"base\":{\"ref\":\"main\",\"repo\":{\"full_name\":\"fixture-user/new-repo\"}}}";
                    if(request.Method==HttpMethod.Post)
                    {
                        PullCreated=true;
                        if(FailPullResponse)throw new HttpRequestException("Lost response after creating PR");
                        json=pull;
                    }
                    else json=PullCreated?"["+pull+"]":"[]";
                }
                if(path=="/repos/fixture/sample")json="{\"full_name\":\"fixture/sample\",\"default_branch\":\"trunk\",\"private\":false}";
                if(path=="/repos/fixture/sample/commits/trunk")json="{\"sha\":\""+PinnedCommit+"\"}";
                if(path=="/repos/fixture/other")json="{\"full_name\":\"fixture/other\",\"default_branch\":\"main\",\"private\":false}";
                if(path=="/repos/fixture/other/commits/main")json="{\"sha\":\""+OtherCommit+"\"}";
                if(path=="/repos/fixture/sample/actions/runs" && CiBody!=null)json=CiBody;
                if(path=="/repos/fixture/sample/pulls")json="{\"number\":17,\"html_url\":\"https://example.test/untrusted\"}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)});
            }
        }
        static ConnectionSettings Config(){return new ConnectionSettings{BaseUrl="https://api.github.com",ApiKey="secret",Protocol="github"};}
        sealed class FailureHandler:HttpMessageHandler
        {
            internal string Mode;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                if(Mode=="network")throw new HttpRequestException("PRIVATE transport details");
                if(Mode=="body")return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new BrokenStream())});
                if(Mode=="timeout")throw new OperationCanceledException();
                if(Mode=="cancel"){token.ThrowIfCancellationRequested();throw new OperationCanceledException(token);}
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden){Content=new StringContent("PRIVATE response body")});
            }
        }
        sealed class BrokenStream:System.IO.Stream
        {
            public override bool CanRead{get{return true;}}public override bool CanWrite{get{return false;}}public override bool CanSeek{get{return false;}}
            public override long Length{get{throw new NotSupportedException();}}public override long Position{get{throw new NotSupportedException();}set{throw new NotSupportedException();}}
            public override void Flush(){}public override void SetLength(long value){throw new NotSupportedException();}public override long Seek(long value,System.IO.SeekOrigin origin){throw new NotSupportedException();}
            public override void Write(byte[] buffer,int offset,int count){throw new NotSupportedException();}
            public override int Read(byte[] buffer,int offset,int count){throw new System.IO.IOException("PRIVATE body details");}
            public override Task<int> ReadAsync(byte[] buffer,int offset,int count,CancellationToken token){throw new System.IO.IOException("PRIVATE body details");}
            public override Task CopyToAsync(System.IO.Stream destination,int bufferSize,CancellationToken token){throw new System.IO.IOException("PRIVATE body details");}
        }
        public static int Main(string[] arguments)
        {
            try
            {
                if(arguments.Length>=2 && arguments.Length<=4 && arguments[0]=="--live-github")
                {
                    bool reconnectOnly=arguments.Length==4 && arguments[3]=="--verify-reconnect";
                    if(arguments.Length==4&&!reconnectOnly)throw new ArgumentException("Integration test mode");
                    LiveGitHubWorkflow(arguments[1],arguments.Length>=3?arguments[2]:null,reconnectOnly);
                    return 0;
                }
                var handler=new Handler();var client=new GitHubClient(new Uri("https://api.github.com"),handler,"openai/codex","secret");
                var read=client.ExecuteAsync("github_read_file",new Dictionary<string,object>{{"path","README.md"}},CancellationToken.None).GetAwaiter().GetResult();
                Check(read.Contains("hello github") && handler.Requests[0].Contains("Bearer secret"),"GitHubReadFile reads repository content with authenticated API");
                var issue=client.ExecuteAsync("github_create_issue",new Dictionary<string,object>{{"title","fix"},{ "body","details"}},CancellationToken.None).GetAwaiter().GetResult();
                Check(issue.Contains("bug") && handler.Requests[1].StartsWith("POST"),"GitHubCreateIssue posts an authenticated issue");
                var web=client.ExecuteAsync("fetch_url",new Dictionary<string,object>{{"url","https://example.test/page"}},CancellationToken.None).GetAwaiter().GetResult();
                Check(web.Length>0 && handler.Requests.Count>=3,"FetchUrl returns bounded readable web text");
                GitHubAppApi();
                OfficialGitHubAppRepositoryAccess();
                RecoverRepositoryFromTask();
                RepositoryToolsInPlanMode();
                MultipleRepositorySources();
                RepositoryCliRoutes();
                CheckCommitCi();
                OfferedProjectRepositoryAssociation().GetAwaiter().GetResult();
                CreateRepositoryWithoutAnExistingBinding();
                AuthenticatedTransportChecksAccountBeforeWriting();
                CredentialManagerChecksAccountBeforeUsingCredential();
                GitHubAccountRequestUsesConfiguredProxy();
                AgentGitHubWorkflow();
                GitHubWriteRecovery();
                AgentPushUsesProjectOrigin();
                GitHubAppWorkspace();
                GitWorkspaceChangesRead();
                foreach(string tool in new[]{"fetch_url","github_read_issue"})foreach(string mode in new[]{"http","network","body","timeout"})
                using(var failing=new GitHubClient(new Uri("https://api.github.com"),new FailureHandler{Mode=mode},"openai/codex","secret"))
                {
                    string result=failing.ExecuteAsync(tool,new Dictionary<string,object>{{"url","https://example.test/page"},{"number",1}},CancellationToken.None).GetAwaiter().GetResult();
                    Check(result.StartsWith("错误：")&&!result.Contains("PRIVATE")&&!result.Contains("secret"),tool+" reports sanitized "+mode+" failure as a tool result");
                }
                using(var writing=new GitHubClient(new Uri("https://api.github.com"),new FailureHandler{Mode="network"},"openai/codex","secret"))
                {
                    bool uncertain=false;try{writing.ExecuteAsync("github_create_issue",new Dictionary<string,object>{{"title","issue"}},CancellationToken.None).GetAwaiter().GetResult();}catch(HttpRequestException){uncertain=true;}
                    Check(uncertain,"write transport failures still require reconciliation rather than inviting duplicate writes");
                }
                using(var stopping=new GitHubClient(new Uri("https://api.github.com"),new FailureHandler{Mode="cancel"},"openai/codex","secret"))
                using(var cancel=new CancellationTokenSource())
                {
                    cancel.Cancel();bool cancelled=false;try{stopping.ExecuteAsync("fetch_url",new Dictionary<string,object>{{"url","https://example.test/page"}},cancel.Token).GetAwaiter().GetResult();}catch(OperationCanceledException){cancelled=true;}
                    Check(cancelled,"explicit cancellation remains cancellation");
                }
                Console.WriteLine("GitHub tools tests: "+checks+" passed");return 0;
            }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
        }

        const string PinnedCommit="0123456789abcdef0123456789abcdef01234567";

        const string OtherCommit="fedcba9876543210fedcba9876543210fedcba98";

        static void MultipleRepositorySources()
        {
            string root=Path.Combine(Path.GetTempPath(),"deskpet-multiple-sources-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using(var workspace=new AgentWorkspace(root,true))
                {
                    var handler=new Handler();
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(new GitHubClient(new Uri(GitHubClient.PublicApi),handler,"global/unrelated",""));
                    workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,null,null,"multiple-sources");
                    workspace.ConfigureDesktopSession();
                    string[] input={"Develop from https://github.com/fixture/sample and https://github.com/fixture/other"};
                    workspace.ConfigureRepositoryTask(input);
                    Func<string,string,string> invoke=(tool,args)=>workspace.ExecuteAsync(tool,args,CancellationToken.None).GetAwaiter().GetResult();
                    Check(TextResources.IsToolError(invoke(AgentRepositoryTools.Resolve,"{}")) &&
                        TextResources.IsToolError(invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/unrelated\"}")) &&
                        handler.Requests.Count==0,"Multiple links require an exact target from the current user's repository scope");
                    Check(invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/sample\"}").Contains(PinnedCommit) &&
                        invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/other\"}").Contains(OtherCommit),
                        "Both source links can be resolved independently");
                    var checkpoint=workspace.TaskState;
                    var serializer=new System.Runtime.Serialization.Json.DataContractJsonSerializer(typeof(AgentTaskState));
                    using(var stream=new MemoryStream())
                    {
                        serializer.WriteObject(stream,checkpoint);
                        stream.Position=0;
                        checkpoint=(AgentTaskState)serializer.ReadObject(stream);
                    }
                    int previousRequests=handler.Requests.Count;
                    workspace.ConfigureRepositoryTask(input,checkpoint);
                    Check(checkpoint.SourcePins.Count==2 &&
                        invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/sample\"}").Contains(PinnedCommit) &&
                        invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/other\"}").Contains(OtherCommit) &&
                        handler.Requests.Count==previousRequests,"Both independently pinned commits survive serialization and resume");
                    string read=invoke(AgentRepositoryTools.Read,"{\"commit\":\""+OtherCommit+"\",\"repo_path\":\"README.md\"}");
                    Check(read.Contains("hello github") && handler.Requests.Last().Contains("/repos/fixture/other/contents/README.md?ref="+OtherCommit),
                        "A pinned read reaches the matching repo and never uses the unrelated global default");
                }
            }
            finally{Directory.Delete(root);}
        }

        static void RepositoryCliRoutes()
        {
            var allows=typeof(GitHubCliTransport).GetMethod("AllowsRequest",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            Func<HttpMethod,string,bool> request=(verb,path)=>(bool)allows.Invoke(null,new object[]{verb,path});
            Check(request(HttpMethod.Get,"/repos/fixture/sample/commits/feature%2Fsource") &&
                !request(HttpMethod.Post,"/repos/fixture/sample/commits/trunk") &&
                !request(HttpMethod.Get,"/repos/fixture/sample/commits/%2e%2e") &&
                request(HttpMethod.Get,"/repos/fixture/sample/actions/runs?head_sha="+PinnedCommit) &&
                !request(HttpMethod.Post,"/repos/fixture/sample/actions/runs"),
                "GitHub CLI transport allows pinned reads and CI queries while rejecting writes and traversal");
        }

        static void CheckCommitCi()
        {
            var handler=new Handler();
            using(var client=new GitHubClient(new Uri("https://api.github.com"),handler,"fixture/sample","secret"))
            {
                Func<string> check=()=>client.CheckRepositoryCiAsync("fixture/sample",PinnedCommit,0,CancellationToken.None).GetAwaiter().GetResult();
                Func<string,string,string> run=(status,conclusion)=>"{\"total_count\":1,\"workflow_runs\":[{\"id\":123,\"workflow_id\":55,\"head_sha\":\""+PinnedCommit+"\",\"name\":\"Windows\",\"status\":\""+status+"\",\"conclusion\":"+conclusion+"}]}";
                handler.CiBody="{\"total_count\":0,\"workflow_runs\":[]}";
                Check(check().Contains("\"status\":\"no_runs\""),"No workflow runs cannot report successful CI");
                handler.CiBody=run("in_progress","null");
                Check(check().Contains("\"status\":\"pending\""),"CI still running is reported as pending");
                handler.CiBody=run("completed","\"failure\"");
                Check(check().Contains("\"status\":\"failed\""),"A failed workflow fails the commit CI check");
                handler.CiBody=run("completed","\"success\"");
                var passed=check();
                Check(passed.Contains("\"status\":\"success\"") && passed.Contains("/actions/runs/123") &&
                    handler.Requests.All(r=>r.Contains("head_sha="+PinnedCommit)),"CI reports workflow results for the exact commit");
                handler.CiBody=handler.CiBody.Replace(PinnedCommit,new string('a',40));
                bool rejected=false;
                try{check();}catch(FormatException){rejected=true;}
                Check(rejected,"Unrelated commit runs cannot verify the requested revision");
            }
        }

        static void RecoverRepositoryFromTask()
        {
            const string repo="fixture/sample";
            Check(AgentRepositoryTools.SelectRepository("global/unrelated",new[]{"Review https://github.com/fixture/sample/tree/trunk", "Review this branch"})==repo,
                "repository selection keeps the user-confirmed repository across later messages");
            Check(AgentRepositoryTools.SelectRepository(repo,new[]{"Compare https://github.com/fixture/sample and https://github.com/fixture/other"})==null,
                "ambiguous user sources cannot silently fall back to the project repository");
            Check(AgentRepositoryTools.SelectRepository("",new[]{"https://github.com/fixture/sample@malicious.test"})=="",
                "user-info or appended host syntax cannot select a repository");
            var handler=new Handler();
            using(var client=new GitHubClient(new Uri(GitHubClient.PublicApi),handler,"global/unrelated","secret"))
            {
                var pin=client.ResolveSourceAsync(repo,"",CancellationToken.None).GetAwaiter().GetResult();
                Check(pin.Repository==repo&&pin.Reference=="trunk"&&pin.Commit==PinnedCommit,"missing ref resolves the authorized repository default branch to an immutable SHA");
                string result=client.ReadPinnedSourceAsync(pin,"README.md",0,20,CancellationToken.None).GetAwaiter().GetResult();
                Check(result.Contains("hello github")&&handler.Requests.Last().Contains("?ref="+PinnedCommit),"source review reads the pinned commit even if the branch advances");
                var commands=new List<string>();
                GitHubAppGit.RunCommand pinned=(directory,arguments,isolated,token)=>{
                    if(!isolated)throw new Exception("Source operation ran with ambient Git configuration.");
                    commands.Add(String.Join(" ",arguments));
                    return new CommandResult{ExitCode=0,Output=arguments[0]=="config"?"https://github.com/fixture/sample.git":PinnedCommit};
                };
                new GitHubAppGit(pinned).CheckoutPinnedSource("fixture",pin,CancellationToken.None);
                Check(commands.Contains("fetch --depth=1 --no-tags --no-recurse-submodules -- https://github.com/fixture/sample.git "+PinnedCommit) &&
                    commands.Contains("checkout --detach "+PinnedCommit),"isolated fetch and checkout both use the authorized remote and exact SHA");
                commands.Clear();
                bool changed=false;
                try
                {
                    new GitHubAppGit((directory,arguments,isolated,token)=>{
                        commands.Add(arguments[0]);
                        return new CommandResult{ExitCode=0,Output=new String('a',40)};
                    }).CheckoutPinnedSource("fixture",pin,CancellationToken.None);
                }
                catch(GitHubAppGitException){changed=true;}
                Check(changed&&!commands.Contains("checkout"),"a remote response with a different SHA is rejected before checkout");
            }
        }

        static void RepositoryToolsInPlanMode()
        {
            if(!WindowsCommandRunner.IsWindowsHost)return;
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"source-plan-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var handler=new Handler();
                using(var workspace=new AgentWorkspace(root,true))
                {
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(new GitHubClient(new Uri(GitHubClient.PublicApi),handler,"global/unrelated",""));
                    workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,null,null,"source-plan");
                    workspace.ConfigureDesktopSession();
                    workspace.ReadOnly=true;
                    workspace.ConfigureRepositoryTask(new[]{"Review https://github.com/fixture/sample"});
                    Check(workspace.AvailableToolNames.Contains(AgentRepositoryTools.Read)&&
                        !workspace.AvailableToolNames.Contains(AgentRepositoryTools.Clone),"plan advertises pinned repository reads while withholding clone");
                    string unrelated=workspace.ExecuteAsync("github_read_file","{\"path\":\"README.md\"}",CancellationToken.None).GetAwaiter().GetResult();
                    Check(!workspace.AvailableToolNames.Contains("github_read_file")&&TextResources.IsToolError(unrelated)&&handler.Requests.Count==0,
                        "the legacy reader cannot fall back to an unrelated configured repository");
                    string pin=workspace.ExecuteAsync(AgentRepositoryTools.Resolve,"{}",CancellationToken.None).GetAwaiter().GetResult();
                    Check(pin.Contains(PinnedCommit),"a read-only work session resolves its repository through native tool dispatch");
                    var checkpoint=workspace.TaskState;
                    int requestsAtCheckpoint=handler.Requests.Count;
                    workspace.ConfigureRepositoryTask(new[]{"Review https://github.com/fixture/other"},checkpoint);
                    string resumed=workspace.ExecuteAsync(AgentRepositoryTools.Resolve,"{}",CancellationToken.None).GetAwaiter().GetResult();
                    Check(checkpoint.SourceRepository=="fixture/sample"&&checkpoint.SourceCommit==PinnedCommit&&
                        resumed.Contains(PinnedCommit)&&handler.Requests.Count==requestsAtCheckpoint,
                        "resuming a task keeps its verified repository and old commit without resolving a mutable ref again");
                    string read=workspace.ExecuteAsync(AgentRepositoryTools.Read,"{\"commit\":\""+PinnedCommit+
                        "\",\"repo_path\":\"README.md\"}",CancellationToken.None).GetAwaiter().GetResult();
                    Check(read.Contains("hello github"),"the plan session can continue from a pinned read when the local workspace is empty");
                    string refused=workspace.ExecuteAsync(AgentRepositoryTools.Clone,"{\"commit\":\""+PinnedCommit+"\"}",CancellationToken.None).GetAwaiter().GetResult();
                    Check(TextResources.IsToolError(refused)&&!Directory.Exists(Path.Combine(root,"deskpet-sources")),"a direct clone request cannot write in plan mode");
                }
            }
            finally{Directory.Delete(root);}
        }

        static async Task OfferedProjectRepositoryAssociation()
        {
            if(!WindowsCommandRunner.IsWindowsHost)return;
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"project-link-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                foreach(int option in new[]{1,0})
                using(var questions=new AgentQuestionController())
                using(var workspace=new AgentWorkspace(root))
                {
                    var handler=new Handler();
                    var model=new AgentSessionModel("session","project","conversation");
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(new GitHubClient(new Uri(GitHubClient.PublicApi),handler,"",""));
                    workspace.ConfigureKernel(AgentPermissionRuntime.DefaultWorkspacePolicy(),null,null,null,"link-task");
                    workspace.AttachKernelSession(model);
                    workspace.ConfigureDesktopSession();
                    workspace.QuestionProvider=questions;
                    string stored=null;
                    workspace.GitHubProjectLinkRequest=async (repository,request,provider,token)=>
                    {
                        Check(repository=="fixture/sample"&&request.SessionId=="session"&&request.TaskId==workspace.TaskState.Id,
                            "verified repository and question are bound to the originating work task");
                        request.Question=repository;
                        request.Options=new[]{"Yes","No"};
                        request.AllowFreeInput=false;
                        var answer=await provider.AskAsync(request,token).ConfigureAwait(false);
                        return answer.OptionIndex==0?(stored=repository):null;
                    };
                    workspace.ConfigureRepositoryTask(new[]{"请把当前项目关联到 fixture/sample"});
                    var resolving=workspace.ExecuteAsync(AgentRepositoryTools.Resolve,"{}",CancellationToken.None);
                    var end=DateTime.UtcNow.AddSeconds(5);
                    while(questions.Requests.Count==0&&!resolving.IsCompleted&&DateTime.UtcNow<end)await Task.Delay(10);
                    Check(questions.Requests.Count==1&&stored==null&&!resolving.IsCompleted,"a verified repository waits for the user to choose");
                    var pending=questions.Requests.Single();
                    Check(questions.Submit(pending.SessionId,pending.TaskId,pending.CallId,new AgentQuestionAnswer{OptionIndex=option}),"fixture submits the explicit option");
                    string reply=await resolving;
                    if(option==0)
                    {
                        Check(stored=="fixture/sample"&&reply.Contains("\"project_repository\":\"fixture/sample\""),
                            "accepted association is returned to the same running turn");
                        string currentRead=await workspace.ExecuteAsync("github_read_file","{\"path\":\"README.md\"}",CancellationToken.None);
                        Check(currentRead.Contains("hello github"),"the original work session can immediately read from the associated repository");
                        Check(!Directory.Exists(Path.Combine(root,".git")),"project association leaves local Git metadata untouched");
                    }
                    else
                    {
                        Check(stored==null&&reply.Contains(PinnedCommit),"declining preserves the read-only repository selection without saving a link");
                        string repeated=await workspace.ExecuteAsync(AgentRepositoryTools.Resolve,"{}",CancellationToken.None);
                        Check(repeated.Contains(PinnedCommit)&&questions.Requests.Count==0,"re-resolving after No does not ask again in the same task");
                    }
                }
            }
            finally { Directory.Delete(root,true); }
        }

        static void CredentialManagerChecksAccountBeforeUsingCredential()
        {
            var handler=new Handler();
            var factory=typeof(GitHubClient).GetMethod("WithCredentialProvider",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            Check(factory!=null,"GitHub accepts a credential obtained from the local credential manager");
            int reads=0;
            Func<CancellationToken,Task<string>> credentialProvider=token=>Task.FromResult("fixture-credential-"+(++reads));
            using(var client=(GitHubClient)factory.Invoke(null,new object[]{"fixture/sample","fixture-user",credentialProvider,handler,null}))
            {
                client.CreateAppPullRequestAsync("Title","Body","feature","main",CancellationToken.None).GetAwaiter().GetResult();
                Check(reads==1&&handler.Requests.SequenceEqual(new[]{"GET https://api.github.com/user auth=Bearer fixture-credential-1",
                    "POST https://api.github.com/repos/fixture/sample/pulls auth=Bearer fixture-credential-1"}),
                    "the verified credential is reused for the HTTP mutation without reselecting the account");
                var push=client.GetPushAuthenticationAsync(CancellationToken.None).GetAwaiter().GetResult();
                Check(push.Login=="fixture-user"&&push.Token=="fixture-credential-2"&&reads==2,
                    "Git HTTPS push receives the same credential whose account was verified");
            }
            handler.Requests.Clear();
            using(var wrong=(GitHubClient)factory.Invoke(null,new object[]{"fixture/sample","another-user",credentialProvider,handler,null}))
            {
                bool rejected=false;
                try{wrong.CreateAppPullRequestAsync("Title","Body","feature","main",CancellationToken.None).GetAwaiter().GetResult();}
                catch(ApiException){rejected=true;}
                Check(rejected&&handler.Requests.Count==1&&handler.Requests[0].StartsWith("GET https://api.github.com/user "),
                    "a mismatched cached account cannot reach the mutation endpoint");
            }
        }

        static void GitHubAppApi()
        {
            var handler=new Handler();
            using(var client=GitHubClient.ForApp("fixture/sample","fixture-token",handler))
            {
                Check(client.GetAuthenticatedLoginAsync(CancellationToken.None).GetAwaiter().GetResult()=="fixture-user" &&
                    handler.Requests[0]=="GET https://api.github.com/user auth=Bearer fixture-token",
                    "GitHub app validates its account against the authenticated user endpoint with a User-Agent");
                Check(client.GetDefaultBranchAsync(CancellationToken.None).GetAwaiter().GetResult()=="trunk" &&
                    handler.Requests[1]=="GET https://api.github.com/repos/fixture/sample auth=Bearer fixture-token",
                    "GitHub app reads the linked repository default branch");
                var page=client.CreateAppPullRequestAsync("Fix tests","Details","feature/check","trunk",CancellationToken.None).GetAwaiter().GetResult();
                var payload=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Dictionary<string,string>>(handler.Body);
                Check(page.AbsoluteUri=="https://github.com/fixture/sample/pull/17" &&
                    handler.Requests[2]=="POST https://api.github.com/repos/fixture/sample/pulls auth=Bearer fixture-token" &&
                    payload["title"]=="Fix tests" && payload["body"]=="Details" && payload["head"]=="feature/check" && payload["base"]=="trunk",
                    "GitHub app sends the confirmed pull request and opens its canonical GitHub URL");
            }
        }

        sealed class OfficialRepositoryHandler : HttpMessageHandler
        {
            internal readonly List<HttpRequestMessage> Requests = new List<HttpRequestMessage>();
            internal bool Revoked;
            internal long UserId = 4294967300L;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Requests.Add(request);
                string path = request.RequestUri.AbsolutePath;
                bool first = request.RequestUri.Query.EndsWith("page=1", StringComparison.Ordinal);
                string json = "{}";
                bool next = false;
                if (path == "/user") json = "{\"login\":\"renamed-user\",\"id\":" + UserId + "}";
                if (path == "/user/installations")
                {
                    json = first ? "{\"installations\":[{\"id\":11},{\"id\":12,\"suspended_at\":\"2026-01-01T00:00:00Z\"}]}" :
                        "{\"installations\":[{\"id\":4294967301}]}";
                    next = first;
                }
                if (path == "/user/installations/11/repositories")
                {
                    json = first ? "{\"repositories\":[{\"full_name\":\"private/selected\"}]}" :
                        "{\"repositories\":[{\"full_name\":\"private/_second\"},{\"full_name\":\"private/.github\"},{\"full_name\":\"private/..\"}]}";
                    next = first;
                }
                if (path == "/user/installations/4294967301/repositories")
                    json = Revoked ? "{\"repositories\":[]}" : "{\"repositories\":[{\"full_name\":\"fixture/sample\"},{\"full_name\":\"Private/Selected\"}]}";
                if (path == "/repos/fixture/sample") json = "{\"full_name\":\"fixture/sample\",\"default_branch\":\"trunk\",\"private\":false}";
                if (path == "/repos/fixture/sample/commits/trunk") json = "{\"sha\":\"" + PinnedCommit + "\"}";
                if (path == "/repos/fixture/sample/pulls") json = "{\"number\":17}";
                if (path == "/search/code") json = "{\"items\":[{\"repository\":{\"full_name\":\"outside/public\"}}]}";
                var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) };
                if (next) response.Headers.TryAddWithoutValidation("Link", "<https://example.test/untrusted>; rel=\"next\"");
                return Task.FromResult(response);
            }
        }

        static void OfficialGitHubAppRepositoryAccess()
        {
            const string appToken = "ghu_fixturetoken";
            const string account = "4294967300";
            const string selected = "fixture/sample";
            var handler = new OfficialRepositoryHandler();
            var token = CancellationToken.None;
            using (var client = GitHubClient.ForOfficialApp(selected, account, cancel => Task.FromResult(appToken), handler))
            {
                Check(client.CanUseAuthenticatedAccount && !client.CanCreateRepository, "the official account can bind an existing repository without enabling repository creation");
                var installed = client.ListInstalledRepositoriesAsync(token).GetAwaiter().GetResult();
                Check(installed.SequenceEqual(new[] { selected, "private/.github", "private/selected", "private/_second" }) && handler.Requests.Count == 6 &&
                    handler.Requests.All(request => request.RequestUri.Host == "api.github.com" && request.Method == HttpMethod.Get &&
                        request.Headers.Authorization.Parameter == appToken), "the official picker uses one scoped token for every installation and repository page");
                var pin = client.ResolveSourceAsync(selected, "", token).GetAwaiter().GetResult();
                Check(!pin.Private && pin.Commit == PinnedCommit && handler.Requests.Last().RequestUri.AbsolutePath.EndsWith("/commits/trunk"),
                    "resolving an authorized public repository pins its commit using the App credential");
                var auth = client.GetPushAuthenticationAsync(token, pin.Repository).GetAwaiter().GetResult();
                var options = new List<string>();
                var environment = new Dictionary<string, string>();
                auth.Configure(options, environment);
                string expectedGitHeader = "Authorization: Basic " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("x-access-token:" + appToken));
                Check(auth.Login == "renamed-user" && auth.Token == appToken && auth.CliExecutable == null &&
                    options.Single().StartsWith("--config-env=http.https://github.com/fixture/sample.git.extraHeader=") &&
                    !options.Any(option => option.Contains(appToken)) && environment.Values.Single() == expectedGitHeader,
                    "Git HTTPS uses the currently verified account, scopes the header to the approved repository and keeps the token out of arguments");
                var git = new GitHubAppGit((directory, args, isolated, cancel) => { throw new Exception("Unapproved checkout used Git."); }, auth);
                bool refused = false;
                try { git.CheckoutPinnedSource("unused", new GitHubSourcePin("outside/public", "trunk", PinnedCommit, false), token); }
                catch (GitHubAppGitException error) { refused = error.Key == "workSummary.gitHub.changed"; }
                Check(refused, "an approved Git credential cannot be used for another checkout");

                int preflightRequests = 0;
                var pull = client.CreateAppPullRequestAsync("Title", "Body", "feature", "trunk", token,
                    () => preflightRequests = handler.Requests.Count).GetAwaiter().GetResult();
                Check(pull.AbsoluteUri == "https://github.com/fixture/sample/pull/17" && handler.Requests.Last().Headers.Authorization.Parameter == appToken &&
                    handler.Requests.Count == preflightRequests + 1,
                    "the pull request POST uses the same signed-in app account as installation checks");
                string search = client.ExecuteAsync("github_search_code", new Dictionary<string, object> { { "query", "query" } }, token).GetAwaiter().GetResult();
                Check(TextResources.IsToolError(search) && !search.Contains("outside/public"), "official code search refuses results from a different repository");

                handler.Requests.Clear();
                handler.Revoked = true;
                bool startedPull = false;
                Check(OfficialRequestRejected(() => client.GetPushAuthenticationAsync(token, pin.Repository).GetAwaiter().GetResult()) &&
                    OfficialRequestRejected(() => client.ConfirmRepositoryAsync(pin.Repository, token).GetAwaiter().GetResult()) &&
                    OfficialRequestRejected(() => client.ResolveSourceAsync(pin.Repository, "", token).GetAwaiter().GetResult()) &&
                    OfficialRequestRejected(() => client.CreateAppPullRequestAsync("Title", "Body", "feature", "trunk", token, () => startedPull = true).GetAwaiter().GetResult()) && !startedPull &&
                    handler.Requests.All(request => !request.RequestUri.AbsolutePath.StartsWith("/repos/")),
                    "revoking an installation stops binding, public source acquisition, push credentials and PRs before a repository endpoint");
                handler.Requests.Clear();
                handler.UserId++;
                Check(OfficialRequestRejected(() => client.ListInstalledRepositoriesAsync(token).GetAwaiter().GetResult()) &&
                    handler.Requests.Single().RequestUri.AbsolutePath == "/user", "official connections use the stable account id and stop before listing another account's installations");
            }

            Check(WorkSummaryRepository.Normalize("https://github.com/private/.github.git") == "private/.github" &&
                AgentRepositoryTools.RepositoriesIn("Review https://github.com/private/_second").Single() == "private/_second" &&
                WorkSummaryRepository.Normalize("https://github.com/private/old/%2e%2e/selected") == "" &&
                WorkSummaryRepository.Normalize("private/..") == "", "repository links accept installed dot or underscore names and reject dot-path traversal");

            var settings = new PetSettings();
            settings.GitHub.Protocol = GitHubClient.OfficialAppProtocol;
            settings.GitHub.BaseUrl = "https://example.test/";
            settings.GitHub.ApiKey = "an-unrelated-legacy-token";
            using (var disconnected = GitHubClient.ForConnection(selected, settings))
            {
                string result = disconnected.ExecuteAsync("github_read_file", new Dictionary<string, object> { { "path", "README.md" } }, token).GetAwaiter().GetResult();
                Check(GitHubClient.UsesOfficialApp(settings) && disconnected.IsOfficialApp && !disconnected.CanUseAuthenticatedAccount &&
                    result.Contains(TextResources.Get("gitHubApp.officialReauthorize")), "a malformed official connection stays signed out instead of inheriting the legacy token or public access");
            }
        }

        static bool OfficialRequestRejected(Action action)
        {
            try { action(); return false; }
            catch (ApiException) { return true; }
        }

        static void CreateRepositoryWithoutAnExistingBinding()
        {
            var handler = new Handler();
            using (var client = GitHubClient.ForApp(null, "fixture-token", handler))
            {
                var arguments = new Dictionary<string, object> { { "name", "new-repo" } };
                string result = client.ExecuteAsync("github_create_repository", arguments, CancellationToken.None).GetAwaiter().GetResult();
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var repository = serializer.Deserialize<Dictionary<string, string>>(result);
                var payload = serializer.Deserialize<Dictionary<string, object>>(handler.Body);
                Check(handler.Requests.SequenceEqual(new[] {
                    "GET https://api.github.com/user auth=Bearer fixture-token",
                    "POST https://api.github.com/user/repos auth=Bearer fixture-token"
                }) && (bool)payload["private"] && (string)payload["name"] == "new-repo",
                    "Repository creation requires the authenticated account and defaults to private without an existing repository binding");
                Check(repository["repository"] == "fixture-user/new-repo" &&
                    repository["url"] == "https://github.com/fixture-user/new-repo" && repository["default_branch"] == "main",
                    "Repository creation returns the canonical repository identity and ignores response URLs");
                arguments["name"] = "another-user/other-repo";
                bool rejected = false;
                try { client.ExecuteAsync("github_create_repository", arguments, CancellationToken.None).GetAwaiter().GetResult(); }
                catch (ArgumentException) { rejected = true; }
                Check(rejected && handler.Requests.Count == 2, "Repository creation rejects cross-account names before contacting GitHub");
            }
        }

        static void AuthenticatedTransportChecksAccountBeforeWriting()
        {
            var factory = typeof(GitHubClient).GetMethod("WithApiTransport",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
            Check(factory != null, "GitHub API accepts a delegated authentication transport");
            var requests = new List<string>();
            string activeLogin = "fixture-user";
            Func<HttpMethod, string, string, CancellationToken, Task<string>> transport = (method, path, json, token) => {
                requests.Add(method + " " + path);
                return Task.FromResult(path == "/user"
                    ? "{\"login\":\"" + activeLogin + "\"}"
                    : "{\"number\":17}");
            };
            using (var client = (GitHubClient)factory.Invoke(null, new object[] { "fixture/sample", "fixture-user", transport }))
            {
                var link = client.CreateAppPullRequestAsync("Title", "Body", "feature", "main", CancellationToken.None).GetAwaiter().GetResult();
                Check(link.AbsoluteUri == "https://github.com/fixture/sample/pull/17" &&
                    requests.SequenceEqual(new[] { "GET /user", "POST /repos/fixture/sample/pulls" }),
                    "A delegated write rechecks the selected account before contacting the mutation endpoint");
                activeLogin = "different-user";
                bool rejected = false;
                try { client.CreateAppPullRequestAsync("Title", "Body", "feature", "main", CancellationToken.None).GetAwaiter().GetResult(); }
                catch (ApiException) { rejected = true; }
                Check(rejected && requests.Count == 3 && requests[2] == "GET /user",
                    "A delegated GitHub write stops before POST when the active account changed");
                rejected = false;
                try { client.GetDefaultBranchAsync(CancellationToken.None).GetAwaiter().GetResult(); }
                catch (ApiException) { rejected = true; }
                Check(rejected && requests.Count == 4 && requests[3] == "GET /user",
                    "A switched CLI account cannot be used for repository reads either");
            }
        }

        sealed class GitHubApproval : IAgentApprovalProvider
        {
            internal bool Allow = true;
            internal Action BeforeReturning;
            internal readonly List<AgentApprovalRequest> Requests = new List<AgentApprovalRequest>();
            public Task<bool> ApproveAsync(AgentApprovalRequest request)
            {
                Requests.Add(request);
                if (BeforeReturning != null) BeforeReturning();
                return Task.FromResult(Allow);
            }
        }

        static void AgentGitHubWorkflow()
        {
            string root = Path.Combine(Path.GetTempPath(), "deskpet-agent-github-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                using (var workspace = new AgentWorkspace(root, true))
                {
                    var handler = new Handler();
                    var approval = new GitHubApproval();
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(GitHubClient.ForApp(null, "fixture-token", handler));
                    var profiles = new AgentProfileRegistry();
                    workspace.ConfigureKernel(profiles.PermissionRuntime("build"), null, approval, null, null);
                    workspace.ConfigureAgentProfile(profiles.Get("build"));
                    workspace.ConfigureDesktopSession();
                    workspace.ConfigureRepositoryTask(new[]{"Create a new GitHub repository and verify its CI"});
                    Func<string, string, string> invoke = (tool, args) =>
                        workspace.ExecuteAsync(tool, args, CancellationToken.None).GetAwaiter().GetResult();
                    Check(workspace.AvailableToolNames.Contains("github_create_repository") &&
                        TextResources.IsToolError(invoke("github_push","{}")) && approval.Requests.Count==0,
                        "An unbound root refuses push before requesting approval while still offering repository creation");
                    string dynamicTools=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(workspace.DevelopmentToolsForCodex());
                    Check(new[]{"github_create_repository","github_push","github_create_pull_request","github_check_ci"}.All(name=>dynamicTools.Contains(AgentDevelopmentTools.CodexPrefix+name)),
                        "Codex work receives repository creation, push, pull request and CI tools");
                    Check(workspace.RepositoryGuidance(false).Contains("prefer DeskPet's built-in github_commit") &&
                        workspace.RepositoryGuidance(true).Contains("prefer DeskPet's built-in deskpet_github_commit") &&
                        workspace.RepositoryGuidance(false).Contains("If the tool is unavailable") &&
                        workspace.RepositoryGuidance(false).Contains("github_login with open_browser=true") &&
                        workspace.RepositoryGuidance(true).Contains("deskpet_github_login with open_browser=true"),
                        "Git commit guidance prefers the approval-aware tool in native and prefixed work sessions");
                    workspace.PlanMode = true;
                    Check(!workspace.RepositoryGuidance(false).Contains("prefer DeskPet's built-in github_commit"),
                        "read-only plans do not receive commit execution guidance");
                    Check(!workspace.AvailableToolNames.Contains("github_create_repository") &&
                        TextResources.IsToolError(invoke("github_create_repository", "{\"name\":\"new-repo\"}")) &&
                        handler.Requests.Count == 0, "Plan mode hides GitHub mutations and refuses direct requests");
                    workspace.PlanMode = false;
                    string created = invoke("github_create_repository", "{\"name\":\"new-repo\"}");
                    Check(created.Contains("fixture-user/new-repo"), "The agent creates a private remote through its authorized API connection");
                    Check(invoke("github_initialize", "{}").Contains("main"), "The agent initializes its own Git worktree");
                    Git(root, "config", "user.name", "GitHub Automation Fixture");
                    Git(root, "config", "user.email", "fixture@example.test");
                    Check(invoke("github_bind", "{\"repository\":\"fixture-user/new-repo\"}").Contains("fixture-user/new-repo"),
                        "The work agent checks repository identity before binding the approved origin");
                    File.WriteAllText(Path.Combine(root, "base.txt"), "base");
                    File.WriteAllText(Path.Combine(root, "keep.txt"), "keep staged");
                    Git(root, "add", "--", "keep.txt");
                    string commit = invoke("github_commit", "{\"paths\":[\"base.txt\"],\"message\":\"Initial step\"}");
                    Check(commit.Contains("commit") && Git(root, "ls-tree", "--name-only", "HEAD").Trim() == "base.txt" &&
                        Git(root, "diff", "--cached", "--name-only").Trim() == "keep.txt",
                        "The agent commits exactly the approved file and preserves unrelated staged content");
                    string commitHeader = Git(root, "log", "-1", "--format=%an <%ae>%n%B").Replace("\r\n", "\n").TrimEnd();
                    Check(commitHeader == "GitHub Automation Fixture <fixture@example.test>\nInitial step\n\n" +
                        "Co-authored-by: DeskPetEbao <366286002+DeskPetEbao@users.noreply.github.com>",
                        "The GitHub commit keeps the user's author identity and records DeskPetEbao once as a co-author");
                    File.WriteAllText(Path.Combine(root, ".gitattributes"), "*.bin filter=lfs\n");
                    File.WriteAllText(Path.Combine(root, "blob.bin"), "filtered data");
                    string head = Git(root, "rev-parse", "HEAD");
                    Check(TextResources.IsToolError(invoke("github_commit", "{\"paths\":[\"blob.bin\"],\"message\":\"Filtered file\"}")) &&
                        Git(root, "rev-parse", "HEAD") == head,
                        "Selected-file commit detects Git filters instead of silently committing unfiltered content");
                    Check(invoke("github_branch", "{\"branch\":\"fixture-change\"}").Contains("fixture-change"),
                        "The agent can prepare a separate branch for a pull request");
                    approval.Allow = false;
                    Check(TextResources.IsToolError(invoke("github_push", "{}")) &&
                        approval.Requests.Last().Resource.Contains("fixture-user/new-repo"),
                        "Push requests specify the approved GitHub destination and cannot run after denial");
                    approval.Allow = true;
                    string pull = invoke("github_create_pull_request",
                        "{\"title\":\"Fixture change\",\"head\":\"fixture-change\",\"base\":\"main\"}");
                    Check(pull.Contains("/pull/18") && handler.Requests.Last().Contains("POST https://api.github.com/repos/fixture-user/new-repo/pulls"),
                        "Creating a branch and opening a pull request use the same verified project repository");
                    string output=Directory.CreateDirectory(Path.Combine(root,"output")).FullName;
                    Check(invoke("github_initialize","{\"path\":\"output\"}").Contains("main"),
                        "An explicitly selected untracked output directory can initialize its own repository");
                    Git(output,"config","user.name","GitHub Automation Fixture");
                    Git(output,"config","user.email","fixture@example.test");
                    File.WriteAllText(Path.Combine(output,"new.txt"),"new project");
                    Git(output,"add","--","new.txt");
                    Git(output,"commit","-qm","Independent project");
                    Git(output,"switch","--detach");
                    Check(invoke("github_branch","{\"path\":\"output\",\"branch\":\"source-edit\"}").Contains("source-edit") &&
                        Git(output,"branch","--show-current").Trim()=="source-edit" &&
                        Git(root,"branch","--show-current").Trim()=="fixture-change",
                        "A detached checkout can branch without switching the surrounding project");
                    string tracked=Directory.CreateDirectory(Path.Combine(root,"tracked")).FullName;
                    File.WriteAllText(Path.Combine(tracked,"tracked.txt"),"parent file");
                    Git(root,"add","--","tracked/tracked.txt");
                    Check(TextResources.IsToolError(invoke("github_initialize","{\"path\":\"tracked\"}")) &&
                        !Directory.Exists(Path.Combine(tracked,".git")),
                        "Git initialization refuses directories that already contain parent-tracked files");
                    Check(approval.Requests.All(request => request.Action == "github_write"),
                        "GitHub automation goes through the workspace write-approval boundary");
                    workspace.ConfigureAgentProfile(profiles.Get("explore"));
                    Check(!workspace.AvailableToolNames.Contains("github_initialize") &&
                        TextResources.IsToolError(invoke("github_login", "{\"open_browser\":false}")),
                        "Subagents cannot invoke the primary work agent's GitHub authorization or Git mutations");
                }
            }
            finally { DeleteGitFixture(root); }
        }

        static void GitHubWriteRecovery()
        {
            string root=Path.Combine(Path.GetTempPath(),"dpr-"+Guid.NewGuid().ToString("N").Substring(0,10));
            Directory.CreateDirectory(root);
            try
            {
                using(var workspace=new AgentWorkspace(root,true))
                {
                    var handler=new Handler();
                    var github=GitHubClient.ForApp(null,"fixture-token",handler);
                    var profiles=new AgentProfileRegistry();
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(github);
                    workspace.ConfigureKernel(profiles.PermissionRuntime("build"),null,new GitHubApproval(),null,null);
                    workspace.ConfigureAgentProfile(profiles.Get("build"));
                    workspace.ConfigureDesktopSession();
                    string[] sources={"Use https://github.com/fixture/sample as the base and https://github.com/fixture/other as a reference"};
                    workspace.ConfigureRepositoryTask(sources);
                    workspace.BeginTask(new AgentTaskState{Workspace=root});
                    Func<string,string,string> invoke=(tool,args)=>workspace.ExecuteAsync(tool,args,CancellationToken.None).GetAwaiter().GetResult();
                    invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/sample\",\"role\":\"primary\"}");
                    invoke(AgentRepositoryTools.Resolve,"{\"repository\":\"fixture/other\",\"role\":\"reference\"}");
                    var snapshot=workspace.TaskState;
                    Check(snapshot.SourcePins.Single(pin=>pin.Role=="primary").Repository=="fixture/sample" &&
                        snapshot.SourcePins.Single(pin=>pin.Role=="reference").Repository=="fixture/other",
                        "verified source roles are stored separately for a multi-repository task");

                    handler.RejectWrite=true;
                    Check(TextResources.IsToolError(invoke("github_create_repository","{\"name\":\"new-repo\"}")) &&
                        workspace.TaskState.GitHubWriteStatus=="auth_required" && !workspace.NeedsReconciliation &&
                        workspace.TaskState.SourcePins.Count==2,"a definite 401 allows continuation without losing verified source steps");
                    handler.RejectWrite=false;
                    Check(invoke("github_create_repository","{\"name\":\"new-repo\"}").Contains("fixture-user/new-repo"),
                        "the failed step can continue after authorization is restored");
                    Check(invoke("github_create_repository","{\"name\":\"new-repo\"}").Contains("\"reused\":true"),
                        "a repository already present at the exact destination is reused");

                    const string pull="{\"repository\":\"fixture-user/new-repo\",\"title\":\"Fixture\",\"head\":\"fixture-change\",\"base\":\"main\"}";
                    handler.FailPullResponse=true;
                    bool ambiguous=false;
                    try{invoke("github_create_pull_request",pull);}catch(HttpRequestException){ambiguous=true;}
                    var task=workspace.TaskState;
                    var review=workspace.ReadReconciliation(task.Id,"",root,"");
                    Check(ambiguous && workspace.NeedsReconciliation && review.Count==1 &&
                        review[0].GitHubWrite.Repository=="fixture-user/new-repo" && review[0].GitHubWrite.Commit==PinnedCommit,
                        "a lost PR response leaves a durable checkpoint for the exact remote branch and commit");
                    var uncertain=review[0];
                    handler.PullCreated=false;
                    Check(github.FindGitHubWriteAsync(uncertain.GitHubWrite,true,CancellationToken.None).GetAwaiter().GetResult()==null &&
                        workspace.ReadReconciliation(task.Id,"",root,"").Count==1,"no matching remote result keeps the uncertain write pending");
                    handler.PullCreated=true;
                    var verified=github.FindGitHubWriteAsync(uncertain.GitHubWrite,true,CancellationToken.None).GetAwaiter().GetResult();
                    workspace.SaveReconciliation(uncertain,"occurred",task.Id,"",root,"",verified);
                    Check(verified.Contains("/pull/18") && workspace.ReadReconciliation(task.Id,"",root,"").Count==0 &&
                        invoke("github_create_pull_request",pull).Contains("\"reused\":true") &&
                        handler.Requests.Count(request=>request.StartsWith("POST")&&request.Contains("/pulls"))==1,
                        "checking remote evidence releases the existing PR and continuation does not create it again");

                    handler.CiBody="{\"total_count\":1,\"workflow_runs\":[{\"id\":123,\"workflow_id\":55,\"head_sha\":\""+PinnedCommit+
                        "\",\"name\":\"Fixture workflow\",\"status\":\"completed\",\"conclusion\":\"success\"}]}";
                    invoke(AgentRepositoryTools.CheckCi,"{\"repository\":\"fixture/sample\",\"commit\":\""+PinnedCommit+"\"}");
                    var ci=workspace.TaskState.GitHubCi;
                    Check(ci.Status=="success" && ci.Commit==PinnedCommit &&
                        ci.Runs.Single().Link(ci.Repository)=="https://github.com/fixture/sample/actions/runs/123",
                        "the task retains expandable CI evidence for the exact commit and trusted workflow URL");
                }
            }
            finally{DeleteGitFixture(root);}
        }

        static void LiveGitHubWorkflow(string account,string existingFixture,bool reconnectOnly)
        {
            if(String.IsNullOrWhiteSpace(account) || !System.Text.RegularExpressions.Regex.IsMatch(account,@"\A[A-Za-z0-9-]+\z"))
                throw new ArgumentException("GitHub test account");
            if(existingFixture!=null && !System.Text.RegularExpressions.Regex.IsMatch(existingFixture,@"\Adeskpet-agent-check-[a-f0-9]{12}\z"))
                throw new ArgumentException("Only an isolated integration repository can be resumed.");
            string unique=existingFixture??"deskpet-agent-check-"+Guid.NewGuid().ToString("N").Substring(0,12);
            string repository=account+"/"+unique,primary="https://github.com/"+repository;
            string root=Path.Combine(Path.GetTempPath(),unique);
            Directory.CreateDirectory(root);
            Console.WriteLine("Fixture workspace "+root);
            Console.WriteLine("Private GitHub fixture "+primary);
            var cli=GitHubCliTransport.Find();
            if(cli==null)throw new InvalidOperationException("GitHub CLI required");
            using(var workspace=new AgentWorkspace(root,true))
            {
                var settings=new PetSettings();
                settings.GitHub.UseProxy=true;
                settings.GitHub.ProxyAddress="http://127.0.0.1:7890";
                string proxy=GitHubClient.ConfiguredProxyAddress(settings.GitHub);
                workspace.ConfigureGitHubAutomation(settings);
                workspace.ConfigureGitHub(GitHubClient.ForCli(null,account,cli,proxy));
                var profiles=new AgentProfileRegistry();
                workspace.ConfigureKernel(profiles.PermissionRuntime("build"),null,new GitHubApproval(),null,null);
                workspace.ConfigureAgentProfile(profiles.Get("build"));
                workspace.ConfigureDesktopSession();
                workspace.ConfigureRepositoryTask(new[]{"Use "+primary+" as the base and https://github.com/octocat/Hello-World as a reference"});
                workspace.BeginTask(new AgentTaskState{Workspace=root,Goal="DeskPet integration fixture: clone, publish, PR, verify CI"});
                Func<string,string,string> invoke=(name,args)=>{
                    using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3)))
                    {
                        string result=workspace.ExecuteAsync(name,args,timeout.Token).GetAwaiter().GetResult();
                        if(TextResources.IsToolError(result))throw new InvalidOperationException(name+" "+result);
                        Console.WriteLine(name+" "+result);
                        return result;
                    }
                };
                var json=new System.Web.Script.Serialization.JavaScriptSerializer();
                if(reconnectOnly)
                {
                    string revision=Git(root,"rev-parse","HEAD").Trim();
                    workspace.ConfigureGitHub(GitHubClient.WithApiTransport(repository,account,
                        (method,path,body,token)=>RejectedGitHubCredentialAsync(cli,proxy,method,path,token)));
                    using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                    {
                        string refused=workspace.ExecuteAsync("github_push","{}",timeout.Token).GetAwaiter().GetResult();
                        string status=workspace.TaskState.GitHubWriteStatus;
                        Check(TextResources.IsToolError(refused)&&status=="auth_required"&&
                            !workspace.NeedsReconciliation,"GitHub rejected the isolated test credential before any push ("+status+", "+refused+")");
                    }
                    var checkpoint=workspace.TaskState;
                    workspace.ConfigureGitHub(GitHubClient.ForCli(repository,account,cli,proxy));
                    workspace.BeginTask(checkpoint);
                    string retry=invoke("github_push","{}");
                    Check(retry.Contains(revision)&&workspace.TaskState.GitHubWriteStatus=="complete",
                        "restoring the GitHub connection resumes the same push at the same commit");
                    return;
                }
                invoke("github_create_repository","{\"name\":\""+unique+"\",\"visibility\":\"private\"}");
                invoke("github_initialize","{}");
                Git(root,"config","user.name","DeskPet integration");
                Git(root,"config","user.email",account+"@users.noreply.github.com");
                invoke("github_bind","{\"repository\":\""+repository+"\"}");
                Directory.CreateDirectory(Path.Combine(root,".github","workflows"));
                File.WriteAllText(Path.Combine(root,".github","workflows","smoke.yml"),
                    "name: DeskPet fixture\non: [push, pull_request]\njobs:\n  smoke:\n    runs-on: ubuntu-latest\n    timeout-minutes: 2\n    steps:\n      - run: echo DeskPet GitHub integration\n",new System.Text.UTF8Encoding(false));
                File.WriteAllText(Path.Combine(root,"README.md"),"# DeskPet GitHub integration fixture\n");
                invoke("github_commit","{\"paths\":[\"README.md\",\".github/workflows/smoke.yml\"],\"message\":\"Seed integration fixture\"}");
                invoke("github_push","{}");
                foreach(var source in new[]{new[]{repository,"primary"},new[]{"octocat/Hello-World","reference"}})
                {
                    string selected=invoke(AgentRepositoryTools.Resolve,"{\"repository\":\""+source[0]+"\",\"role\":\""+source[1]+"\"}");
                    var pinned=json.Deserialize<Dictionary<string,object>>(selected);
                    string checkout=invoke(AgentRepositoryTools.Clone,"{\"repository\":\""+source[0]+"\",\"commit\":\""+pinned["commit"]+"\"}");
                    string local=(string)json.Deserialize<Dictionary<string,object>>(checkout)["local_path"];
                    if(!Directory.Exists(Path.Combine(root,local)))throw new InvalidOperationException("Checkout missing");
                }
                invoke("github_branch","{\"branch\":\"fixture-change\"}");
                File.AppendAllText(Path.Combine(root,"README.md"),"Verified feature branch.\n");
                invoke("github_commit","{\"paths\":[\"README.md\"],\"message\":\"Exercise DeskPet change flow\"}");
                string push=invoke("github_push","{}");
                string commit=(string)json.Deserialize<Dictionary<string,object>>(push)["commit"];
                string request="{\"repository\":\""+repository+"\",\"title\":\"DeskPet integration check\",\"head\":\"fixture-change\",\"base\":\"main\"}";
                var pull=invoke("github_create_pull_request",request);
                var reused=invoke("github_create_pull_request",request);
                if(!reused.Contains("\"reused\":true") ||
                    !Equals(json.Deserialize<Dictionary<string,object>>(pull)["number"],json.Deserialize<Dictionary<string,object>>(reused)["number"]))
                    throw new InvalidOperationException("Pull request was not safely reused");
                for(int check=0;check<5;check++)
                {
                    invoke(AgentRepositoryTools.CheckCi,"{\"repository\":\""+repository+"\",\"commit\":\""+commit+"\",\"wait_seconds\":45}");
                    string status=workspace.TaskState.GitHubCi.Status;
                    if(status=="success"){Console.WriteLine("Live GitHub workflow passed "+primary);return;}
                    if(status=="failed" || status=="incomplete")throw new InvalidOperationException("CI returned "+status);
                }
                throw new InvalidOperationException("GitHub Actions did not finish during the fixture window.");
            }
        }

        static async Task<string> RejectedGitHubCredentialAsync(GitHubCliTransport cli,string proxy,HttpMethod method,string path,CancellationToken token)
        {
            if(method!=HttpMethod.Get || path!="/user")throw new InvalidOperationException("The invalid login fixture can only check account authentication.");
            var start=new ProcessStartInfo(cli.ExecutablePath,"api --hostname github.com --include /user")
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            start.EnvironmentVariables["GH_TOKEN"]="deskpet-intentionally-invalid-fixture-token";
            start.EnvironmentVariables["HTTPS_PROXY"]=proxy;
            start.EnvironmentVariables["GH_PROMPT_DISABLED"]="1";
            using(var process=Process.Start(start))
            using(token.Register(()=>GitHubCliTransport.Stop(process)))
            {
                var stdout=process.StandardOutput.ReadToEndAsync();
                var stderr=process.StandardError.ReadToEndAsync();
                await Task.WhenAll(stdout,stderr).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                string firstLine=stdout.Result.Split('\n').FirstOrDefault();
                if(firstLine!=null && System.Text.RegularExpressions.Regex.IsMatch(firstLine,@"\AHTTP/[^ ]+ 401(?: |$)"))
                    throw GitHubClient.HttpFailure(401);
                throw new InvalidOperationException("The isolated credential probe did not receive HTTP 401.");
            }
        }

        static void AgentPushUsesProjectOrigin()
        {
            string root = Path.Combine(Path.GetTempPath(), "deskpet-agent-push-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Git(root, "init", "-b", "feature/publish");
                Git(root, "config", "user.name", "DeskPet fixture");
                Git(root, "config", "user.email", "deskpet@example.test");
                File.WriteAllText(Path.Combine(root, "push.txt"), "approved bytes");
                Git(root, "add", "--", "push.txt");
                Git(root, "commit", "-qm", "Approved commit");
                string revision = Git(root, "rev-parse", "HEAD").Trim();
                Git(root, "remote", "add", "origin", "https://github.com/fixture/project.git");
                Git(root, "remote", "add", "upstream", "https://github.com/fixture/upstream.git");
                var profiles = new AgentProfileRegistry();
                var approval = new GitHubApproval { Allow = false };
                var handler = new Handler();
                using (var workspace = new AgentWorkspace(root, true))
                {
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureGitHub(GitHubClient.ForApp(null, "fixture-token", handler));
                    workspace.ConfigureKernel(profiles.PermissionRuntime("build"), null, approval, null, null);
                    workspace.ConfigureAgentProfile(profiles.Get("build"));
                    workspace.ConfigureDesktopSession();
                    var tools = workspace.AvailableToolNames.Split(new[] { ", " }, StringSplitOptions.None);
                    Check(tools.Contains("git_push") && tools.Contains("github_push"),
                        "A checked-out project with a GitHub origin exposes push when the optional default repository is empty");
                    workspace.ConfigureGitHub(GitHubClient.ForApp("fixture/default", "fixture-token", handler));
                    Func<string> push = () => workspace.ExecuteAsync("git_push", "{}", CancellationToken.None).GetAwaiter().GetResult();
                    Check(TextResources.IsToolError(push()) && approval.Requests.Count == 1 && handler.Requests.Count == 0 &&
                        approval.Requests[0].Action == "github_write" &&
                        approval.Requests[0].Resource.Contains("github.com/fixture/project") &&
                        approval.Requests[0].Resource.Contains("refs/heads/feature/publish") &&
                        approval.Requests[0].Resource.Contains(revision) &&
                        !approval.Requests[0].Resource.Contains("fixture/default"),
                        "Push approval identifies the actual origin, branch and commit even with a different default repository and an upstream remote");
                    approval.Allow = true;
                    approval.BeforeReturning = () => Git(root, "switch", "-c", "feature/changed");
                    Check(TextResources.IsToolError(push()) && handler.Requests.Count == 0 &&
                        Git(root, "branch", "--show-current").Trim() == "feature/changed",
                        "Changing branches during approval stops before authentication or any push");
                    approval.BeforeReturning = null;
                    var official = new OfficialRepositoryHandler();
                    workspace.ConfigureGitHub(GitHubClient.ForOfficialApp("fixture/sample", "4294967300", ct => Task.FromResult("ghu_fixturetoken"), official));
                    Check(push().Contains(TextResources.Get("gitHubApp.officialRepositoryUnavailable")) &&
                        approval.Requests.Last().Resource.Contains("github.com/fixture/project") && official.Requests.Any() &&
                        official.Requests.All(request => !request.RequestUri.AbsolutePath.StartsWith("/repos/")),
                        "an official Push validates the actual approved origin before executing Git even when the default repository is installed");
                }
                using (var workspace = new AgentWorkspace(root, true))
                {
                    var pushApproval = new GitHubApproval { Allow = false };
                    int signIns = 0;
                    bool completeSignIn = false;
                    workspace.ConfigureGitHubAutomation(new PetSettings());
                    workspace.ConfigureKernel(profiles.PermissionRuntime("build"), null, pushApproval, null, "github-connect-task");
                    workspace.ConfigureAgentProfile(profiles.Get("build"));
                    workspace.AttachKernelSession(new AgentSessionModel("github-connect-session", "", "local-work-test"));
                    workspace.ConfigureDesktopSession();
                    workspace.ConfigureGitHubConnectionRequest((request, cancel) => {
                        Check(request.SessionId == "github-connect-session" && request.TaskId == "github-connect-task" && pushApproval.Requests.Count == 0,
                            "The GitHub device card belongs to the requesting Work session and opens before any push approval");
                        signIns++;
                        return Task.FromResult(completeSignIn ? GitHubClient.ForApp(null, "fixture-token", handler) : null);
                    });
                    workspace.ExecuteAsync("github_login", "{\"open_browser\":false}", CancellationToken.None).GetAwaiter().GetResult();
                    Check(signIns==0,"a GitHub login status probe does not show a device authorization card");
                    pushApproval.Requests.Clear();
                    Check(TextResources.IsToolError(workspace.ExecuteAsync("git_push", "{}", CancellationToken.None).GetAwaiter().GetResult()) &&
                        signIns == 1 && pushApproval.Requests.Count == 0,
                        "Canceling GitHub connection stops before push approval");
                    completeSignIn = true;
                    workspace.ConfigureGitHubConnectionRequest((request, cancel) => {
                        signIns++;
                        return Task.FromResult(GitHubClient.ForApp(null, "fixture-token", handler));
                    });
                    Check(TextResources.IsToolError(workspace.ExecuteAsync("git_push", "{}", CancellationToken.None).GetAwaiter().GetResult()) &&
                        signIns == 2 && pushApproval.Requests.Count == 1 && handler.Requests.Count == 0,
                        "A completed connection continues to the normal push confirmation without automatically pushing");
                }
            }
            finally { DeleteGitFixture(root); }
        }

        static void GitHubAccountRequestUsesConfiguredProxy()
        {
            // The target sits in a reserved documentation subnet. Only the local test proxy can respond.
            const string target = "http://192.0.2.1/";
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                var endpoint = (IPEndPoint)listener.LocalEndpoint;
                var observed = Task.Run(() =>
                {
                    using (var socket = listener.AcceptTcpClient())
                    using (var stream = socket.GetStream())
                    using (var reader = new StreamReader(stream, System.Text.Encoding.ASCII))
                    {
                        socket.ReceiveTimeout = 5000;
                        string first = reader.ReadLine();
                        string line;
                        do { line = reader.ReadLine(); } while (!String.IsNullOrEmpty(line));
                        const string body = "{\"login\":\"proxy-fixture\"}";
                        byte[] response = System.Text.Encoding.ASCII.GetBytes(
                            "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length +
                            "\r\nConnection: close\r\n\r\n" + body);
                        stream.Write(response, 0, response.Length);
                        return first;
                    }
                });
                using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                using (var client = new GitHubClient(new Uri(target), null, "", "fixture-token",
                    proxyAddress: "http://127.0.0.1:" + endpoint.Port))
                {
                    string login = client.GetAuthenticatedLoginAsync(deadline.Token).GetAwaiter().GetResult();
                    Check(login == "proxy-fixture" && observed.GetAwaiter().GetResult() == "GET " + target + "user HTTP/1.1",
                        "GitHub account validation reaches the configured proxy before Git transport");
                }
            }
            finally { listener.Stop(); }
        }

        static void GitHubAppWorkspace()
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "gh-" + Guid.NewGuid().ToString("N"));
            string workspace = Path.Combine(root, "workspace with spaces");
            Directory.CreateDirectory(workspace);
            try
            {
                const string repo = "fixture/sample";
                var cancel = CancellationToken.None;
                Git(workspace, "init", "-b", "feature/app");
                Git(workspace, "config", "user.name", "DeskPet fixture");
                Git(workspace, "config", "user.email", "deskpet@example.test");
                Git(workspace, "remote", "add", "origin", "https://github.com/fixture/sample.git");

                string staged = Path.Combine(workspace, "staged.txt");
                File.WriteAllText(staged, "staged bytes");
                Git(workspace, "add", "--", "staged.txt");
                File.WriteAllText(staged, "unstaged bytes");
                File.WriteAllText(Path.Combine(workspace, "untracked.txt"), "untracked bytes");

                string pushedRef = null, pushedBlob = null;
                var git = new GitHubAppGit((directory, args, isolated, token) => {
                    if (args[0] != "push") return GitHubAppGit.RunWindows(directory, args, isolated, token);
                    Check(isolated && directory != workspace && args[5] == "https://github.com/fixture/sample.git" &&
                        args.Take(5).SequenceEqual(new[] { "push", "--no-verify", "--no-follow-tags", "--no-signed", "--" }),
                        "Push uses the confirmed GitHub URL and only one branch refspec in an isolated Git repository");
                    pushedRef = args[6];
                    pushedBlob = Git(directory, "show", pushedRef.Split(':')[0] + ":staged.txt");
                    return new CommandResult { Output = "", ExitCode = 0 };
                });
                var snapshot = git.Inspect(workspace, repo, GitHubWorkspaceAction.Commit, cancel);
                Check(snapshot.StagedCount == 1 && snapshot.Revision == "", "An unborn branch captures its staged changes before confirmation");
                git.Commit(snapshot, "Fixture says \"hello\" & stays local", cancel);
                Check(Git(workspace, "show", "HEAD:staged.txt") == "staged bytes" &&
                    Git(workspace, "log", "-1", "--format=%s").Trim() == "Fixture says \"hello\" & stays local" &&
                    Git(workspace, "status", "--porcelain").Contains("?? untracked.txt") &&
                    Git(workspace, "status", "--porcelain").Contains(" M staged.txt"),
                    "Local commit uses the staged bytes and preserves other edits with a literally quoted message");

                Git(workspace, "add", "--", "staged.txt");
                snapshot = git.Inspect(workspace, repo, GitHubWorkspaceAction.Commit, cancel);
                File.WriteAllText(staged, "more staged bytes");
                Git(workspace, "add", "--", "staged.txt");
                bool changed = false;
                try { git.Commit(snapshot, "Must not commit", cancel); }
                catch (GitHubAppGitException error) { changed = error.Key == "workSummary.gitHub.changed"; }
                Check(changed && Git(workspace, "rev-parse", "HEAD").Trim() == snapshot.Revision,
                    "Changing the staged snapshot after confirmation rejects the local commit");

                var push = git.Inspect(workspace, repo, GitHubWorkspaceAction.Push, cancel);
                git.Push(push, cancel);
                Check(pushedRef == push.Revision + ":refs/heads/feature/app" && pushedBlob == "staged bytes",
                    "The push transports only the confirmed commit, with an unpushed staged edit left local");

                Git(workspace, "remote", "set-url", "--push", "origin", "git@github.com:fixture/sample.git");
                string usedRemote = null;
                GitHubAppGit.RunCommand observePush = (directory, args, isolated, cancellation) => {
                    if (args[0] != "push") return GitHubAppGit.RunWindows(directory, args, isolated, cancellation);
                    usedRemote = args[5];
                    return new CommandResult { Output = "", ExitCode = 0 };
                };
                var ssh = git.Inspect(workspace, repo, GitHubWorkspaceAction.Push, cancel);
                new GitHubAppGit(observePush).Push(ssh, cancel);
                Check(usedRemote == "ssh://git@github.com/fixture/sample.git",
                    "An SSH origin uses the existing SSH credentials when DeskPet is disconnected");
                var cliAccount = new GitHubPushAuthentication { Login = "fixture-user", CliExecutable = "C:\\GitHub CLI\\gh.exe" };
                new GitHubAppGit(observePush, cliAccount).Push(ssh, cancel);
                Check(usedRemote == "https://github.com/fixture/sample.git" &&
                    Git(workspace, "remote", "get-url", "--push", "origin").Trim() == "git@github.com:fixture/sample.git",
                    "A connected GitHub CLI account can push an SSH-origin project using HTTPS without rewriting its remote");

                Git(workspace, "remote", "set-url", "--push", "origin", "https://github.com/other/sample.git");
                bool wrongRemote = false;
                try { git.Push(push, cancel); }
                catch (GitHubAppGitException error) { wrongRemote = error.Key == "workSummary.gitHub.incompatiblePush"; }
                Check(wrongRemote, "A changed push URL cannot redirect to another repository");
                Check(GitHubAppGit.ResolvePushTarget("git@github.com:fixture/sample.git", repo) == "ssh://git@github.com/fixture/sample.git" &&
                    GitHubAppGit.ResolvePushTarget("https://github.com@host.test/fixture/sample", repo) == null &&
                    GitHubAppGit.ResolvePushTarget("https://fixture-secret@github.com/fixture/sample", repo) == null &&
                    GitHubAppGit.ResolvePushTarget("https://github.com/fixture/sample\nhttps://github.com/fixture/sample", repo) == null,
                    "GitHub push accepts the linked SSH address and rejects a foreign host, embedded token and multiple destinations");

                var next = git.Inspect(workspace, repo, GitHubWorkspaceAction.Commit, cancel);
                git.Commit(next, "Follow-up commit", cancel);
                Check(Git(workspace, "show", "HEAD:staged.txt") == "more staged bytes" && Git(workspace, "rev-parse", "HEAD^").Trim() == next.Revision,
                    "A subsequent staged commit retains the confirmed parent revision");
            }
            finally
            {
                foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    var attributes = File.GetAttributes(file);
                    if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
                }
                Directory.Delete(root, true);
            }
        }

        static void GitWorkspaceChangesRead()
        {
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "git-changes-fixture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var cancel = CancellationToken.None;
                Git(root, "init", "-b", "feature/workspace");
                Git(root, "config", "user.name", "DeskPet fixture");
                Git(root, "config", "user.email", "deskpet@example.test");
                File.WriteAllText(Path.Combine(root, "--file.txt"), "first\nsecond\n");
                Git(root, "add", "--", "--file.txt");
                File.AppendAllText(Path.Combine(root, "--file.txt"), "before first commit\n");
                var unborn = GitWorkspaceChanges.Read(root, false, cancel);
                Check(unborn.Files.Count == 1 && unborn.AddedLines == 3 && unborn.Branch == "feature/workspace",
                    "An unborn branch compares the tracked working copy to the empty tree");

                File.WriteAllText(Path.Combine(root, "old name.txt"), "rename content\n");
                File.WriteAllText(Path.Combine(root, "deleted.txt"), "remove me\n");
                File.WriteAllBytes(Path.Combine(root, "image.bin"), new byte[] { 0, 1, 2 });
                Git(root, "add", "--", ".");
                Git(root, "commit", "-qm", "baseline");
                Git(root, "remote", "add", "origin", "https://example.test/unreachable.git");
                Git(root, "update-ref", "refs/remotes/origin/main", "HEAD");
                Git(root, "branch", "--set-upstream-to=origin/main");
                File.AppendAllText(Path.Combine(root, "--file.txt"), "local commit\n");
                Git(root, "commit", "-qam", "local commit");

                File.AppendAllText(Path.Combine(root, "--file.txt"), "staged edit\n");
                Git(root, "add", "--", "--file.txt");
                File.AppendAllText(Path.Combine(root, "--file.txt"), "unstaged edit\n");
                Git(root, "mv", "old name.txt", "新 name.txt");
                File.Delete(Path.Combine(root, "deleted.txt"));
                File.WriteAllBytes(Path.Combine(root, "image.bin"), new byte[] { 0, 3, 4 });
                File.WriteAllText(Path.Combine(root, "draft.txt"), "untracked text\n");
                byte[] index = File.ReadAllBytes(Path.Combine(root, ".git", "index"));
                Git(root, "config", "diff.external", "false");
                Git(root, "config", "core.fsmonitor", "false");

                var snapshot = GitWorkspaceChanges.Read(root, false, cancel);
                var text = snapshot.Files.Single(file => file.Path == "--file.txt");
                var rename = snapshot.Files.Single(file => file.Status == GitWorkspaceChangeStatus.Renamed);
                Check(snapshot.Branch == "feature/workspace" && snapshot.Upstream == "origin/main" && snapshot.Files.Count == 4 &&
                    snapshot.AddedLines == 2 && snapshot.RemovedLines == 1 && snapshot.SkippedUntrackedCount == 1,
                    "Working-copy summary counts staged and unstaged lines once and lists untracked files separately");
                Check(rename.Path == "新 name.txt" && rename.PreviousPath == "old name.txt" &&
                    snapshot.Files.Single(file => file.Path == "deleted.txt").Status == GitWorkspaceChangeStatus.Deleted &&
                    snapshot.Files.Single(file => file.Path == "image.bin").IsBinary,
                    "Git changes preserve rename paths, deletions, and binary files");
                string diff = GitWorkspaceChanges.GetDiff(snapshot, text, cancel);
                Check(diff.Contains("+staged edit") && diff.Contains("+unstaged edit") && !diff.Contains("+local commit") && !diff.Contains("draft.txt"),
                    "Selecting a literal path returns its combined working-copy patch");
                Check(GitWorkspaceChanges.GetDiff(snapshot, rename, cancel).Contains("rename from old name.txt"),
                    "Selecting a rename shows its original and current paths");

                var upstream = GitWorkspaceChanges.Read(root, true, cancel);
                var upstreamText = upstream.Files.Single(file => file.Path == "--file.txt");
                string upstreamDiff = GitWorkspaceChanges.GetDiff(upstream, upstreamText, cancel);
                Check(upstream.UsesUpstream && upstream.TargetRevision == Git(root, "rev-parse", "HEAD").Trim() &&
                    upstream.Files.Count == 1 && upstream.AddedLines == 1 && upstream.RemovedLines == 0 && upstream.SkippedUntrackedCount == 0 &&
                    upstreamDiff.Contains("+local commit") && !upstreamDiff.Contains("staged edit"),
                    "Upstream comparison reads the two cached commits and excludes staged and unstaged edits");
                Check(index.SequenceEqual(File.ReadAllBytes(Path.Combine(root, ".git", "index"))) && !snapshot.IsTruncated,
                    "Reading Git changes and patches leaves the index intact");
            }
            finally { DeleteGitFixture(root); }
        }

        static void DeleteGitFixture(string root)
        {
            foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var attributes = File.GetAttributes(file);
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
            }
            Directory.Delete(root, true);
        }

        static string Git(string directory, params string[] arguments)
        {
            var options = new[] { "-c", "core.longpaths=true" }.Concat(arguments);
            var info = new ProcessStartInfo("git.exe", String.Join(" ", options.Select(WindowsCommandRunner.Quote))) {
                WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
            };
            using (var process = Process.Start(info))
            {
                string output = process.StandardOutput.ReadToEnd(), error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0) throw new Exception("Git fixture failed: " + error);
                return output;
            }
        }
    }
}

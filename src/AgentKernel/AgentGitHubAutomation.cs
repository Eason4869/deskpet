using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    public sealed partial class AgentWorkspace
    {
        bool githubAutomation, githubLoginStarted, githubHumanApproval, githubUsesCredentialManager, githubOfficialSetupRequired;
        string githubPushProxy;
        Func<AgentQuestionRequest,CancellationToken,Task<GitHubClient>> githubConnectionRequest;
        readonly SemaphoreSlim githubConnectionGate = new SemaphoreSlim(1);

        internal void ConfigureGitHubAutomation(PetSettings settings)
        {
            githubAutomation = WindowsCommandRunner.IsWindowsHost;
            githubUsesCredentialManager=GitHubClient.UsesCredentialManager(settings);
            githubOfficialSetupRequired=settings.GitHub!=null && (settings.GitHub.Protocol=="github" || GitHubClient.UsesOfficialApp(settings)) &&
                GitHubClient.IsPublicEndpoint(settings.GitHub.BaseUrl) && String.IsNullOrEmpty(settings.GitHub.EncryptedKey);
            githubPushProxy = GitHubClient.ConfiguredProxyAddress(settings.GitHub);
            ConfigureGitHub(GitHubClient.ForConnection(settings.GitHubRepository, settings));
        }

        internal void ConfigureGitHubConnectionRequest(Func<AgentQuestionRequest,CancellationToken,Task<GitHubClient>> connect)
        {
            githubConnectionRequest=connect;
            BuildSchemas();
        }

        internal bool CodexGitHubToolAvailable(string name)
        {
            return IsGitHubAutomationTool(name) && githubAutomation && githubHumanApproval && !readOnly && PluginAllows(name);
        }

        static bool OpensGitHubLogin(Dictionary<string,object> args)
        {
            object value;
            return !args.TryGetValue("open_browser",out value) || !(value is bool) || (bool)value;
        }

        async Task<string> ConnectGitHubForInvocationAsync(AgentToolInvocation invocation,Dictionary<string,object> args,CancellationToken token)
        {
            string tool=invocation.ToolName;
            if(githubConnectionRequest==null || !githubOfficialSetupRequired || !GitHubAutomationAvailable(tool) ||
                !(tool=="github_login" && OpensGitHubLogin(args) || tool=="github_create_pull_request" || IsGitHubPushTool(tool)))return null;

            await githubConnectionGate.WaitAsync(token).ConfigureAwait(false);
            try {
                if(github!=null && github.CanUseAuthenticatedAccount)return null;
                if(String.IsNullOrEmpty(invocation.SessionId) || String.IsNullOrEmpty(invocation.TaskId))
                    return GitHubToolError(TextResources.Get("gitHubApp.officialHint"));
                var rule=kernelPermissions.Decide(invocation.Action,invocation.Resource);
                if(kernelPermissions.AccessPolicy!=null)rule=kernelPermissions.AccessPolicy.Decide(invocation,rule);
                if(rule.Effect==AgentPermissionEffect.Deny)return null;
                var client=await githubConnectionRequest(new AgentQuestionRequest {
                    SessionId=invocation.SessionId,TaskId=invocation.TaskId,CallId=invocation.CallId+"-github-connect"
                },token).ConfigureAwait(false);
                if(client==null)return GitHubToolError(TextResources.Get("gitHubApp.officialHint"));
                if(token.IsCancellationRequested) { client.Dispose();token.ThrowIfCancellationRequested(); }
                await gate.WaitAsync().ConfigureAwait(false);
                try { ConfigureGitHub(client); }
                finally { gate.Release(); }
                return null;
            }
            catch(GitHubOfficialAppException error) { return GitHubToolError(error.Message); }
            finally { githubConnectionGate.Release(); }
        }

        internal static bool IsGitHubAutomationTool(string name)
        {
            switch (name)
            {
                case "github_login": case "github_create_repository": case "github_initialize":
                case "github_bind": case "github_branch": case "github_commit": case "git_push": case "github_push": case "github_create_pull_request":
                    return true;
                default: return false;
            }
        }

        bool GitHubAutomationAvailable(string name)
        {
            if (!githubAutomation || !githubHumanApproval || readOnly ||
                (kernelProfile != null && kernelProfile.Mode != "primary")) return false;
            switch (name)
            {
                case "github_create_repository":
                    return github != null && github.CanCreateRepository;
                case "github_bind":
                    return github != null && github.CanUseAuthenticatedAccount;
                case "git_push": case "github_push": case "github_create_pull_request": return github != null;
                default: return true;
            }
        }

        string GitHubToolDirectory(Dictionary<string,object> args)
        {
            string requested=GetString(args,"path",".");
            if(Path.IsPathRooted(requested))throw new ArgumentException();
            string directory=DevelopmentPath(requested);
            try{AgentInstructions.RejectLinks(directory);}
            catch(IOException){throw new GitHubAppGitException("workSummary.gitHub.invalidWorktree");}
            if(!Directory.Exists(directory))throw new ArgumentException();
            return directory;
        }

        string PullRequestRepository(Dictionary<string,object> args,CancellationToken token)
        {
            string supplied=GetString(args,"repository","");
            string repository;
            if(args.ContainsKey("path"))
            {
                repository=new GitHubAgentLocal(GitHubToolDirectory(args)).CurrentRepository(token);
                if(supplied.Length>0 && !String.Equals(repository,WorkSummaryRepository.Normalize(supplied),StringComparison.OrdinalIgnoreCase))
                    throw new GitHubAppGitException("workSummary.gitHub.changed");
            }
            else if(supplied.Length>0)
            {
                lock(repositoryTaskGate)repository=RepositoryForTool("github_create_pull_request",args);
            }
            else repository=github.Repository;
            if(String.IsNullOrEmpty(repository))throw new GitHubAppGitException("workSummary.gitHub.invalidInput");
            return repository;
        }

        static string PullRequestResource(string repository,Dictionary<string,object> args)
        { return "https://github.com/"+repository+" :: "+GetString(args,"head","")+" -> "+GetString(args,"base",""); }

        string GitHubAutomationResource(string name, Dictionary<string, object> args,CancellationToken token)
        {
            if(name=="github_create_pull_request")return PullRequestResource(PullRequestRepository(args,token),args);
            if (name == "github_bind") return "github.com/" + WorkSummaryRepository.Normalize(GetString(args, "repository", "")) + " :: " + GitHubToolDirectory(args);
            if (name == "github_create_repository")
                return "github.com :: " + GetString(args, "name", "") + " (" + GetString(args, "visibility", "private") + ")";
            if (name == "github_login") return "github.com :: " + Root;
            return GitHubToolDirectory(args);
        }

        static bool IsGitHubPushTool(string name) { return name == "git_push" || name == "github_push"; }

        GitHubAppGit.Snapshot InspectGitHubPush(Dictionary<string,object> args,CancellationToken token)
        {
            string directory=GitHubToolDirectory(args);
            string repository = new GitHubAgentLocal(directory).CurrentRepository(token);
            if (repository.Length == 0) throw new GitHubAppGitException("workSummary.gitHub.incompatiblePush");
            return new GitHubAppGit().Inspect(directory, repository, GitHubWorkspaceAction.Push, token);
        }

        static string GitHubPushResource(GitHubAppGit.Snapshot snapshot)
        {
            return snapshot.Remote + " :: refs/heads/" + snapshot.Branch + " @ " + snapshot.Revision + " :: " + snapshot.Directory;
        }

        string PrepareGitHubPush(Dictionary<string,object> args,CancellationToken token,out string resource)
        {
            resource = null;
            try { resource = GitHubPushResource(InspectGitHubPush(args,token)); return null; }
            catch (GitHubAppGitException error) { return GitHubToolError(error.LocalizedMessage()); }
            catch (UnauthorizedAccessException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
            catch (IOException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
            catch (ArgumentException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
        }

        async Task<string> ExecuteGitHubAutomationAsync(string name, Dictionary<string, object> args,
            string authorizedResource, CancellationToken token, Action beforeEffect,Action<GitHubWriteTarget> captureGitHubWrite)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            bool attempted=false;
            GitHubWriteTarget target=null;
            Action<GitHubWriteTarget> capture=value=>{
                target=value;
                if(captureGitHubWrite!=null)captureGitHubWrite(value);
                PublishGitHubWrite(value,"ready");
            };
            Action beginRemote=()=>{
                if(beforeEffect!=null)beforeEffect();
                attempted=true;
            };
            try
            {
                if (!GitHubAutomationAvailable(name) || (!IsGitHubPushTool(name) && GitHubAutomationResource(name,args,token) != authorizedResource))
                    return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));

                var json = new JavaScriptSerializer();
                Action begin = beforeEffect ?? delegate { };
                string directory=GitHubToolDirectory(args);
                bool isProjectRoot=String.Equals(directory,Root,StringComparison.OrdinalIgnoreCase);
                var local = new GitHubAgentLocal(directory, beforeEffect);
                switch (name)
                {
                    case "github_login":
                        return await ConnectGitHubForAgentAsync(local, OpensGitHubLogin(args), token, begin).ConfigureAwait(false);
                    case "github_create_repository":
                        string created=await github.CreateRepositoryAsync(args,token,beginRemote,capture).ConfigureAwait(false);
                        PublishGitHubWrite(target,"complete",created);
                        AllowRepositorySource(GetString(json.Deserialize<Dictionary<string,object>>(created),"repository",""));
                        return created;
                    case "github_create_pull_request":
                        string pullRepository=PullRequestRepository(args,token);
                        if(PullRequestResource(pullRepository,args)!=authorizedResource)
                            return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));
                        string pullRequest=await github.CreateProjectPullRequestAsync(pullRepository,args,token,beginRemote,capture).ConfigureAwait(false);
                        PublishGitHubWrite(target,"complete",pullRequest);
                        AllowRepositorySource(pullRepository);
                        return pullRequest;
                    case "github_initialize":
                        return json.Serialize(new { branch = local.Initialize(GetString(args, "branch", "main"), token,!isProjectRoot) });
                    case "github_bind":
                        string repository = WorkSummaryRepository.Normalize(GetString(args, "repository", ""));
                        if (repository.Length == 0) return GitHubToolError(TextResources.Get("gitHubUpdates.repository.text"));
                        if (isProjectRoot && githubConnected && !String.Equals(github.Repository, repository, StringComparison.OrdinalIgnoreCase))
                            return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));
                        try { await github.ConfirmRepositoryAsync(repository, token).ConfigureAwait(false); }
                        catch (ApiException error)
                        {
                            if (!github.IsOfficialApp) throw;
                            return GitHubToolError(error.Message);
                        }
                        string linked=local.BindOrigin(repository,token);
                        AllowRepositorySource(linked);
                        if(isProjectRoot)
                        {
                            github.UseRepository(linked);
                            githubConnected=true;
                            ConfirmRepositoryUserAnswer(linked,"GitHub repository");
                        }
                        return json.Serialize(new { repository = linked });
                    case "github_branch":
                        return json.Serialize(new { branch = local.CreateBranch(GetString(args, "branch", ""), token) });
                    case "github_commit":
                        object value;
                        var paths = args.TryGetValue("paths", out value) && !(value is string) ? value as IEnumerable : null;
                        if (paths == null) return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidInput"));
                        var selected = paths.Cast<object>().Take(33).Select(path => path as string).ToArray();
                        if (selected.Length > 32) return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidInput"));
                        return json.Serialize(new { commit = local.CommitSelected(selected, GetString(args, "message", ""), token) });
                    case "git_push":
                    case "github_push":
                        var snapshot = InspectGitHubPush(args,token);
                        if (GitHubPushResource(snapshot) != authorizedResource)
                            return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));
                        capture(new GitHubWriteTarget {Tool=name,Repository=snapshot.Repository,Branch=snapshot.Branch,Commit=snapshot.Revision});
                        GitHubPushAuthentication authentication;
                        try { authentication = await github.GetPushAuthenticationAsync(token, snapshot.Repository).ConfigureAwait(false); }
                        catch (ApiException error)
                        {
                            if (!github.IsOfficialApp) throw;
                            PublishGitHubWrite(target,"auth_required");
                            return GitHubToolError(error.Message);
                        }
                        if(githubUsesCredentialManager&&authentication==null)
                        {
                            PublishGitHubWrite(target,"auth_required");
                            return GitHubToolError(TextResources.Get("gitHubApp.gcmCredentialsUnavailable"));
                        }
                        new GitHubAppGit(authentication: authentication, proxyAddress: githubPushProxy).Push(snapshot, token, beginRemote);
                        AllowRepositorySource(snapshot.Repository);
                        string pushed=json.Serialize(new { repository = snapshot.Repository, branch = snapshot.Branch, commit = snapshot.Revision });
                        PublishGitHubWrite(target,"complete",pushed);
                        return pushed;
                    default:
                        return GitHubToolError(TextResources.Get("gitHubClient.executeCoreAsync.text"));
                }
            }
            catch (GitHubAppGitException error)
            {
                if (error.Key == "workSummary.gitHub.pushFailed" && attempted)
                {
                    PublishGitHubWrite(target,"needs_reconciliation");
                    throw new ApiException(error.LocalizedMessage());
                }
                return GitHubToolError(error.LocalizedMessage());
            }
            catch(ApiException error)
            {
                bool auth=error.Code=="github_http_401" || error.Code=="github_http_403" ||
                    error.Code=="gitHubApp.officialReauthorize";
                if((!GitHubWriteTarget.IsRemoteWrite(name) && name!="github_bind") || attempted&&!auth)
                {
                    if(attempted)PublishGitHubWrite(target,"needs_reconciliation");
                    throw;
                }
                PublishGitHubWrite(target,auth?"auth_required":"failed");
                return GitHubToolError(auth && !github.IsOfficialApp?TextResources.Get("workSummary.gitHubProgress.restoreConnection"):error.Message);
            }
            catch(Exception error)
            {
                if(attempted)
                {
                    PublishGitHubWrite(target,"needs_reconciliation");
                    throw;
                }
                if(error is ArgumentException)return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidInput"));
                if(error is UnauthorizedAccessException)return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidWorktree"));
                if(GitHubWriteTarget.IsRemoteWrite(name) &&
                    (error is FormatException || error is System.Net.Http.HttpRequestException || error is IOException))
                {
                    PublishGitHubWrite(target,"failed");
                    if(error is FormatException)return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidInput"));
                    if(error is System.Net.Http.HttpRequestException)return GitHubToolError(TextResources.Get("gitHubClient.executeAsync.text.alternativeA"));
                    return GitHubToolError(TextResources.Get("gitHubClient.executeAsync.text.alternativeB"));
                }
                throw;
            }
            finally { gate.Release(); }
        }

        void PublishGitHubWrite(GitHubWriteTarget target,string status,string result=null)
        {
            if(target==null || !target.IsValid)return;
            EnsureTask();
            lock(taskGate)
            {
                task.GitHubDestination=target.Copy();
                task.GitHubWriteStatus=status;
                task.GitHubWriteResult=result;
            }
            PublishTask();
        }

        async Task<string> ConnectGitHubForAgentAsync(GitHubAgentLocal local, bool openBrowser, CancellationToken token, Action begin)
        {
            string repository = github == null ? "" : github.Repository;
            string origin = local.CurrentRepository(token);
            if (repository.Length == 0) repository = origin;
            if (github != null && (github.IsOfficialApp || github.CanUseAuthenticatedAccount))
            {
                try
                {
                    string login = await github.GetAuthenticatedLoginAsync(token).ConfigureAwait(false);
                    if (github.IsOfficialApp && repository.Length != 0)
                        await github.ConfirmRepositoryAsync(repository, token).ConfigureAwait(false);
                    github.UseRepository(repository);
                    githubConnected = repository.Length != 0;
                    return new JavaScriptSerializer().Serialize(new { status = "connected", login, repository });
                }
                catch (ApiException error) { if (github.IsOfficialApp) return GitHubToolError(error.Message); }
                catch (GitHubOfficialAppException error) { return GitHubToolError(error.Message); }
            }

            if(githubOfficialSetupRequired)
                return new JavaScriptSerializer().Serialize(new {
                    status = "authorization_required", app = "DeskPet GitHub App", message = TextResources.Get("gitHubApp.officialHint")
                });
            if(githubUsesCredentialManager)return GitHubToolError(TextResources.Get("gitHubApp.gcmCredentialsUnavailable"));
            var cli = GitHubCliTransport.Find();
            if (cli == null) return GitHubToolError(TextResources.Get("gitHubApp.cliUnavailable"));
            string account;
            using (var candidate = GitHubClient.ForCli(repository, "", cli, githubPushProxy))
            {
                try { account = await candidate.GetAuthenticatedLoginAsync(token).ConfigureAwait(false); }
                catch (ApiException)
                {
                    if (openBrowser && !githubLoginStarted)
                    {
                        begin();
                        cli.OpenLogin(githubPushProxy);
                        githubLoginStarted = true;
                    }
                    return new JavaScriptSerializer().Serialize(new {
                        status = "authorization_required", message = TextResources.Get("gitHubApp.cliLoginPending")
                    });
                }
            }
            ConfigureGitHub(GitHubClient.ForCli(repository, account, cli, githubPushProxy));
            githubLoginStarted = false;
            return new JavaScriptSerializer().Serialize(new { status = "connected", login = account, repository });
        }

        static string GitHubToolError(string message)
        {
            if(TextResources.IsToolError(message))return message;
            return TextResources.Get("webSearch.errorPrefix") + message;
        }
    }
}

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

        internal bool HasCodexGitHubPush
        {
            get { return githubConnectionRequest!=null && githubAutomation && githubHumanApproval && !readOnly && PluginAllows("git_push"); }
        }

        async Task<string> ConnectGitHubForInvocationAsync(AgentToolInvocation invocation,CancellationToken token)
        {
            if(githubConnectionRequest==null || !githubOfficialSetupRequired ||
                (invocation.ToolName!="github_login" && !IsGitHubPushTool(invocation.ToolName)))return null;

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

        static bool IsGitHubAutomationTool(string name)
        {
            switch (name)
            {
                case "github_login": case "github_create_repository": case "github_initialize":
                case "github_bind": case "github_branch": case "github_commit": case "git_push": case "github_push":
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
                case "git_push": case "github_push": return github != null && HasGitHubPushOrigin();
                default: return true;
            }
        }

        string GitHubAutomationResource(string name, Dictionary<string, object> args)
        {
            if (name == "github_bind") return "github.com/" + WorkSummaryRepository.Normalize(GetString(args, "repository", "")) + " :: " + Root;
            if (name == "github_create_repository")
                return "github.com :: " + GetString(args, "name", "") + " (" + GetString(args, "visibility", "private") + ")";
            if (name == "github_login") return "github.com :: " + Root;
            return Root;
        }

        static bool IsGitHubPushTool(string name) { return name == "git_push" || name == "github_push"; }

        bool HasGitHubPushOrigin()
        {
            try
            {
                var project = WorkSummaryRepository.Read(Root, CancellationToken.None);
                return project != null && project.Repository.Length != 0 && project.Branch.Length != 0;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        GitHubAppGit.Snapshot InspectGitHubPush(CancellationToken token)
        {
            string repository = new GitHubAgentLocal(Root).CurrentRepository(token);
            if (repository.Length == 0) throw new GitHubAppGitException("workSummary.gitHub.incompatiblePush");
            return new GitHubAppGit().Inspect(Root, repository, GitHubWorkspaceAction.Push, token);
        }

        static string GitHubPushResource(GitHubAppGit.Snapshot snapshot)
        {
            return snapshot.Remote + " :: refs/heads/" + snapshot.Branch + " @ " + snapshot.Revision + " :: " + snapshot.Directory;
        }

        string PrepareGitHubPush(CancellationToken token, out string resource)
        {
            resource = null;
            try { resource = GitHubPushResource(InspectGitHubPush(token)); return null; }
            catch (GitHubAppGitException error) { return GitHubToolError(error.LocalizedMessage()); }
            catch (UnauthorizedAccessException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
            catch (IOException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
            catch (ArgumentException) { return GitHubToolError(new GitHubAppGitException("workSummary.gitHub.invalidWorktree").LocalizedMessage()); }
        }

        async Task<string> ExecuteGitHubAutomationAsync(string name, Dictionary<string, object> args,
            string authorizedResource, CancellationToken token, Action beforeEffect)
        {
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (!GitHubAutomationAvailable(name) || (!IsGitHubPushTool(name) && GitHubAutomationResource(name, args) != authorizedResource))
                    return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));

                var json = new JavaScriptSerializer();
                Action begin = beforeEffect ?? delegate { };
                var local = new GitHubAgentLocal(Root, beforeEffect);
                switch (name)
                {
                    case "github_login":
                        object openValue;
                        bool openBrowser = !args.TryGetValue("open_browser", out openValue) || !(openValue is bool) || (bool)openValue;
                        return await ConnectGitHubForAgentAsync(local, openBrowser, token, begin).ConfigureAwait(false);
                    case "github_create_repository":
                        return await github.CreateRepositoryAsync(args, token, beforeEffect).ConfigureAwait(false);
                    case "github_initialize":
                        return json.Serialize(new { branch = local.Initialize(GetString(args, "branch", "main"), token) });
                    case "github_bind":
                        string repository = WorkSummaryRepository.Normalize(GetString(args, "repository", ""));
                        if (repository.Length == 0) return GitHubToolError(TextResources.Get("gitHubUpdates.repository.text"));
                        if (githubConnected && !String.Equals(github.Repository, repository, StringComparison.OrdinalIgnoreCase))
                            return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));
                        try { await github.ConfirmRepositoryAsync(repository, token).ConfigureAwait(false); }
                        catch (ApiException error)
                        {
                            if (!github.IsOfficialApp) throw;
                            return GitHubToolError(error.Message);
                        }
                        github.UseRepository(local.BindOrigin(repository, token));
                        githubConnected = true;
                        ConfirmRepositoryUserAnswer(github.Repository,"GitHub repository");
                        return json.Serialize(new { repository = github.Repository });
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
                        var snapshot = InspectGitHubPush(token);
                        if (GitHubPushResource(snapshot) != authorizedResource)
                            return GitHubToolError(TextResources.Get("workSummary.gitHub.changed"));
                        GitHubPushAuthentication authentication;
                        try { authentication = await github.GetPushAuthenticationAsync(token, snapshot.Repository).ConfigureAwait(false); }
                        catch (ApiException error)
                        {
                            if (!github.IsOfficialApp) throw;
                            return GitHubToolError(error.Message);
                        }
                        if(githubUsesCredentialManager&&authentication==null)
                            return GitHubToolError(TextResources.Get("gitHubApp.gcmCredentialsUnavailable"));
                        new GitHubAppGit(authentication: authentication, proxyAddress: githubPushProxy).Push(snapshot, token, beforeEffect);
                        return json.Serialize(new { repository = snapshot.Repository, branch = snapshot.Branch, commit = snapshot.Revision });
                    default:
                        return GitHubToolError(TextResources.Get("gitHubClient.executeCoreAsync.text"));
                }
            }
            catch (GitHubAppGitException error)
            {
                if (error.Key == "workSummary.gitHub.pushFailed") throw new ApiException(error.LocalizedMessage());
                return GitHubToolError(error.LocalizedMessage());
            }
            catch (ArgumentException) { return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidInput")); }
            catch (UnauthorizedAccessException) { return GitHubToolError(TextResources.Get("workSummary.gitHub.invalidWorktree")); }
            finally { gate.Release(); }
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
            return TextResources.Get("webSearch.errorPrefix") + message;
        }
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu
{
    [DataContract]
    internal sealed class GitHubSourcePin
    {
        [DataMember] internal string Repository {get;private set;}
        [DataMember] internal string Reference {get;private set;}
        [DataMember] internal string Commit {get;private set;}
        [DataMember] internal bool Private {get;private set;}
        [DataMember(EmitDefaultValue=false)] internal string Role {get;private set;}
        [DataMember(EmitDefaultValue=false)] internal string Checkout {get;private set;}

        internal GitHubSourcePin(string repository, string reference, string commit, bool isPrivate, string role=null, string checkout=null)
        {
            Repository=repository; Reference=reference; Commit=commit; Private=isPrivate;
            Role=role; Checkout=checkout;
        }

        internal GitHubSourcePin WithProgress(string role,string checkout)
        {return new GitHubSourcePin(Repository,Reference,Commit,Private,role,checkout);}
    }

    [DataContract]
    internal sealed class GitHubCiRun
    {
        [DataMember] internal string Name {get;private set;}
        [DataMember] internal string Event {get;private set;}
        [DataMember] internal string Status {get;private set;}
        [DataMember] internal string Conclusion {get;private set;}
        [DataMember] internal string Id {get;private set;}

        internal GitHubCiRun(string name,string trigger,string status,string conclusion,string id)
        {Name=name;Event=trigger;Status=status;Conclusion=conclusion;Id=id;}

        internal string Link(string repo)
        {
            if(String.IsNullOrEmpty(repo) || !GitHubUpdates.IsRepositorySlug(repo) || !Regex.IsMatch(Id??"", @"\A[1-9][0-9]{0,18}\z"))return null;
            return "https://github.com/"+repo+"/actions/runs/"+Id;
        }
    }

    [DataContract]
    internal sealed class GitHubCiReport
    {
        [DataMember] internal string Repository {get;private set;}
        [DataMember] internal string Commit {get;private set;}
        [DataMember] internal string Status {get;private set;}
        [DataMember] internal bool Incomplete {get;private set;}
        [DataMember] GitHubCiRun[] runs;
        internal IEnumerable<GitHubCiRun> Runs {get{return runs??new GitHubCiRun[0];}}

        internal GitHubCiReport(string repository,string commit,string status,bool incomplete,GitHubCiRun[] runs)
        {Repository=repository;Commit=commit;Status=status;Incomplete=incomplete;this.runs=runs;}

        internal string ToolResult()
        {
            return new JavaScriptSerializer().Serialize(new {repository=Repository,commit=Commit,status=Status,incomplete=Incomplete,
                runs=Runs.Select(run=>new {name=run.Name,@event=run.Event,status=run.Status,conclusion=run.Conclusion,url=run.Link(Repository)}).ToArray()});
        }
    }

    internal sealed class GitHubClient : IDisposable
    {
        internal const string PublicApi = "https://api.github.com/";
        internal const string CliProtocol = "github-cli";
        internal const string CredentialManagerProtocol = "github-gcm";
        internal const string OfficialAppProtocol = "github-app-device";
        const int MaximumResponseBytes=2*1024*1024,MaximumTextChars=120000;
        readonly Uri apiRoot; readonly HttpClient http;
        readonly string apiToken, expectedLogin, proxyAddress, officialAccountId;
        readonly Func<HttpMethod, string, string, CancellationToken, Task<string>> apiTransport;
        readonly Func<CancellationToken, Task<string>> credentialProvider;
        string repository;
        bool disposed;
        internal string Repository {get{return repository;}}
        internal string CliExecutable { get; private set; }
        internal bool IsOfficialApp { get { return officialAccountId != null; } }
        internal bool CanUseAuthenticatedAccount
        {
            get
            {
                return IsPublicEndpoint(apiRoot.AbsoluteUri) && (IsOfficialApp ? credentialProvider != null :
                    apiToken.Length != 0 || (apiTransport != null || credentialProvider != null) && expectedLogin.Length != 0);
            }
        }
        internal bool CanCreateRepository { get { return !IsOfficialApp && CanUseAuthenticatedAccount; } }
        internal GitHubClient(Uri root,HttpMessageHandler handler,string repository,string token,
            Func<HttpMethod, string, string, CancellationToken, Task<string>> apiTransport = null, string expectedLogin = null,
            string proxyAddress = null, Func<CancellationToken, Task<string>> credentialProvider = null, string officialAccountId = null)
        {
            apiRoot=root??new Uri(PublicApi);this.repository=repository??"";this.apiToken=token??"";
            this.apiTransport = apiTransport;
            this.credentialProvider = credentialProvider;
            this.officialAccountId = officialAccountId;
            this.expectedLogin = expectedLogin ?? "";
            this.proxyAddress = handler == null ? proxyAddress : null;
            http=new HttpClient(handler??new HttpClientHandler{UseProxy=false,AllowAutoRedirect=false}){Timeout=Timeout.InfiniteTimeSpan};
        }
        internal GitHubClient(string repository,ConnectionSettings settings):this(new Uri(String.IsNullOrWhiteSpace(settings==null?null:settings.BaseUrl)?"https://api.github.com/":settings.BaseUrl),null,repository,settings==null?null:settings.ApiKey,proxyAddress:ConfiguredProxyAddress(settings))
        {
        }

        internal static GitHubClient ForApp(string repository, string apiToken, HttpMessageHandler handler = null, string proxyAddress = null)
        {
            return new GitHubClient(new Uri(PublicApi), handler, ApplicationRepository(repository), apiToken, proxyAddress: proxyAddress);
        }

        internal static GitHubClient WithApiTransport(string repository, string expectedLogin,
            Func<HttpMethod, string, string, CancellationToken, Task<string>> transport)
        {
            if (transport == null) throw new ArgumentNullException("transport");
            return new GitHubClient(new Uri(PublicApi), null, ApplicationRepository(repository), null, transport, expectedLogin);
        }

        internal static GitHubClient ForCli(string repository, string expectedLogin, GitHubCliTransport cli, string proxyAddress = null)
        {
            var client = WithApiTransport(repository, expectedLogin,
                (method, path, body, token) => cli.SendAsync(method, path, body, token, proxyAddress));
            client.CliExecutable = cli.ExecutablePath;
            return client;
        }

        internal static GitHubClient WithCredentialProvider(string repository,string expectedLogin,
            Func<CancellationToken,Task<string>> provider,HttpMessageHandler handler=null,string proxyAddress=null)
        {
            if(provider==null)throw new ArgumentNullException("provider");
            return new GitHubClient(new Uri(PublicApi),handler,ApplicationRepository(repository),null,
                expectedLogin:expectedLogin,proxyAddress:proxyAddress,credentialProvider:provider);
        }

        internal static GitHubClient ForCredentialManager(string repository,string expectedLogin,GitHubCredentialManager manager,string proxyAddress)
        {
            return WithCredentialProvider(repository,expectedLogin,token=>manager.GetCredentialAsync(expectedLogin,proxyAddress,token),proxyAddress:proxyAddress);
        }

        internal static GitHubClient ForOfficialApp(string repository, string accountId,
            Func<CancellationToken, Task<string>> provider, HttpMessageHandler handler = null, string proxyAddress = null)
        {
            return new GitHubClient(new Uri(PublicApi), handler, ApplicationRepository(repository), null,
                proxyAddress: proxyAddress, credentialProvider: provider, officialAccountId: accountId ?? "");
        }

        internal static bool UsesOfficialApp(PetSettings settings)
        {
            return settings != null && settings.GitHub != null && settings.GitHub.Protocol == OfficialAppProtocol;
        }

        internal static bool UsesCredentialManager(PetSettings settings)
        {
            return settings!=null&&settings.GitHub!=null&&settings.GitHub.Protocol==CredentialManagerProtocol;
        }

        internal static bool UsesCli(PetSettings settings)
        {
            return settings != null && settings.GitHub != null && settings.GitHub.Protocol == CliProtocol &&
                IsPublicEndpoint(settings.GitHub.BaseUrl) && !String.IsNullOrWhiteSpace(settings.GitHubLocalAccount);
        }

        internal static bool IsPublicEndpoint(string endpoint)
        {
            return String.Equals((endpoint ?? "").TrimEnd('/'), PublicApi.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
        }

        internal static string ConfiguredProxyAddress(ConnectionSettings connection)
        {
            return connection != null && connection.UseProxy ? ProxyConfiguration.Normalize(connection.ProxyAddress) : null;
        }

        internal static GitHubClient ForConnection(string repository, PetSettings settings)
        {
            if (UsesOfficialApp(settings))
            {
                string id = settings.GitHub.OAuthRegistrationId;
                string proxy = ConfiguredProxyAddress(settings.GitHub);
                Func<CancellationToken, Task<string>> provider = null;
                if (IsPublicEndpoint(settings.GitHub.BaseUrl) && !String.IsNullOrEmpty(id) && GitHubOfficialApp.Default.HasAccount(id))
                    provider = token => GitHubOfficialApp.Default.GetTokenAsync(id, proxy, token);
                return ForOfficialApp(repository, id, provider, proxyAddress: proxy);
            }
            if(UsesCredentialManager(settings))
            {
                var manager=GitHubCredentialManager.Find();
                if(manager!=null&&IsPublicEndpoint(settings.GitHub.BaseUrl)&&!String.IsNullOrWhiteSpace(settings.GitHubLocalAccount))
                    return ForCredentialManager(repository,settings.GitHubLocalAccount,manager,ConfiguredProxyAddress(settings.GitHub));
                return ForApp(repository,null);
            }
            if (UsesCli(settings))
            {
                var cli = GitHubCliTransport.Find();
                if (cli != null) return ForCli(repository, settings.GitHubLocalAccount, cli, ConfiguredProxyAddress(settings.GitHub));
                return ForApp(repository, null);
            }
            return new GitHubClient(repository, settings == null ? null : settings.GitHub);
        }

        internal void UseRepository(string value) { repository = ApplicationRepository(value); }

        static string ApplicationRepository(string repository)
        {
            string normalized = repository ?? "";
            if (normalized.Length != 0 && !IsApplicationRepository(normalized))
                throw new ArgumentException(TextResources.Get("gitHubUpdates.repository.text"));
            return normalized;
        }

        static bool IsApplicationRepository(string repository)
        {
            return repository.Length <= 300 && GitHubUpdates.IsRepositorySlug(repository);
        }

        internal async Task<string> GetAuthenticatedLoginAsync(CancellationToken token)
        {
            if (IsOfficialApp) return (await GetOfficialAuthenticationAsync(token).ConfigureAwait(false)).Login;
            string json = await SendJsonAsync(HttpMethod.Get, "/user", null, token).ConfigureAwait(false);
            return ConfirmLogin(ParseObject(json));
        }

        string ConfirmLogin(Dictionary<string, object> user)
        {
            string login = GetString(user, "login", "");
            if (!Regex.IsMatch(login, @"\A[A-Za-z0-9][A-Za-z0-9_-]{0,99}\z")) throw new FormatException();
            if (expectedLogin.Length != 0 && !String.Equals(login, expectedLogin, StringComparison.OrdinalIgnoreCase))
                throw new ApiException(TextResources.Get("gitHubApp.failed"));
            return login;
        }

        internal async Task<GitHubPushAuthentication> GetPushAuthenticationAsync(CancellationToken token, string targetRepository = null)
        {
            if (IsOfficialApp)
                return await AuthorizeOfficialRepositoryAsync(ParseRepository(targetRepository ?? repository), token).ConfigureAwait(false);
            if (!CanUseAuthenticatedAccount) return null;
            if(credentialProvider!=null)
            {
                string credential=await ReadCredentialAsync(token).ConfigureAwait(false);
                string verified=ConfirmLogin(ParseObject(await SendHttpAsync(HttpMethod.Get,"/user",null,credential,token,null).ConfigureAwait(false)));
                return new GitHubPushAuthentication{Login=verified,Token=credential};
            }
            string login = await GetAuthenticatedLoginAsync(token).ConfigureAwait(false);
            return new GitHubPushAuthentication { Login = login, CliExecutable = CliExecutable, Token = apiToken };
        }

        async Task<GitHubPushAuthentication> GetOfficialAuthenticationAsync(CancellationToken token)
        {
            if (!CanUseAuthenticatedAccount) throw new ApiException(TextResources.Get("gitHubApp.officialReauthorize"));
            string credential = await ReadCredentialAsync(token).ConfigureAwait(false);
            string json = await SendHttpAsync(HttpMethod.Get, "/user", null, credential, token, null).ConfigureAwait(false);
            var user = ParseObject(json);
            if (!String.Equals(PositiveId(user), officialAccountId, StringComparison.Ordinal))
                throw new ApiException(TextResources.Get("gitHubApp.officialReauthorize"));
            return new GitHubPushAuthentication { Login = ConfirmLogin(user), Token = credential };
        }

        async Task<GitHubPushAuthentication> AuthorizeOfficialRepositoryAsync(Repo repo, CancellationToken token)
        {
            var authentication = await GetOfficialAuthenticationAsync(token).ConfigureAwait(false);
            var installed = await ReadInstalledRepositoriesAsync(authentication.Token, repo.FullName, token).ConfigureAwait(false);
            if (!installed.Contains(repo.FullName))
                throw new ApiException(TextResources.Get("gitHubApp.officialRepositoryUnavailable"));
            authentication.Repository = repo.FullName;
            return authentication;
        }

        public async Task<string[]> ListInstalledRepositoriesAsync(CancellationToken token)
        {
            if (!IsOfficialApp) throw new InvalidOperationException();
            var authentication = await GetOfficialAuthenticationAsync(token).ConfigureAwait(false);
            var repositories = await ReadInstalledRepositoriesAsync(authentication.Token, null, token).ConfigureAwait(false);
            return repositories.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        async Task<HashSet<string>> ReadInstalledRepositoriesAsync(string credential, string target, CancellationToken token)
        {
            var repositories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var installations = await ReadInstallationPagesAsync("/user/installations", "installations", credential, token).ConfigureAwait(false);
            foreach (var installation in installations)
            {
                object suspended;
                if (installation.TryGetValue("suspended_at", out suspended) && suspended != null) continue;
                string id = PositiveId(installation);
                if (id == null) throw new ApiException(TextResources.Get("gitHubApp.failed"));
                var records = await ReadInstallationPagesAsync("/user/installations/" + id + "/repositories", "repositories", credential, token).ConfigureAwait(false);
                foreach (var record in records)
                {
                    string name = GetString(record, "full_name", "");
                    if (!IsApplicationRepository(name)) continue;
                    repositories.Add(name);
                    if (String.Equals(name, target, StringComparison.OrdinalIgnoreCase)) return repositories;
                }
            }
            return repositories;
        }

        async Task<List<Dictionary<string, object>>> ReadInstallationPagesAsync(string path, string field, string credential, CancellationToken token)
        {
            var result = new List<Dictionary<string, object>>();
            for (int page = 1; ; page++)
            {
                bool hasNext = false;
                string json = await SendHttpAsync(HttpMethod.Get, path + "?per_page=100&page=" + page.ToString(CultureInfo.InvariantCulture),
                    null, credential, token, null, headers =>
                    {
                        IEnumerable<string> links;
                        hasNext = headers.TryGetValues("Link", out links) && links.Any(link => Regex.IsMatch(link, @";\s*rel\s*=\s*""next"""));
                    }).ConfigureAwait(false);
                object value;
                var items = ParseObject(json).TryGetValue(field, out value) ? value as IList : null;
                if (items == null) throw new ApiException(TextResources.Get("gitHubApp.failed"));
                foreach (var raw in items)
                {
                    var item = raw as Dictionary<string, object>;
                    if (item == null) throw new ApiException(TextResources.Get("gitHubApp.failed"));
                    result.Add(item);
                }
                if (!hasNext) return result;
            }
        }

        static string PositiveId(Dictionary<string, object> row)
        {
            object value;
            if (!row.TryGetValue("id", out value) || (!(value is int) && !(value is long))) return null;
            long id = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            return id > 0 ? id.ToString(CultureInfo.InvariantCulture) : null;
        }

        internal async Task ConfirmRepositoryAsync(string value, CancellationToken token)
        {
            var repo = ParseRepository(ApplicationRepository(value));
            string response = await SendRepositoryJsonAsync(repo, HttpMethod.Get, repo.ApiPath, null, token).ConfigureAwait(false);
            if (!String.Equals(GetString(ParseObject(response), "full_name", ""), value, StringComparison.OrdinalIgnoreCase))
                throw new FormatException();
        }

        internal async Task<string> GetDefaultBranchAsync(CancellationToken token)
        {
            var repo = ParseRepository(repository);
            string json = await SendRepositoryJsonAsync(repo, HttpMethod.Get, repo.ApiPath, null, token).ConfigureAwait(false);
            string branch = GetString(ParseObject(json), "default_branch", "");
            if (String.IsNullOrWhiteSpace(branch) || branch.Length > 240 || branch.Any(Char.IsControl)) throw new FormatException();
            return branch;
        }

        internal async Task<GitHubSourcePin> ResolveSourceAsync(string repository, string reference, CancellationToken token)
        {
            RequirePublicSourceEndpoint();
            var repo=ParseRepository(ApplicationRepository(repository));
            var authentication = IsOfficialApp ? await AuthorizeOfficialRepositoryAsync(repo, token).ConfigureAwait(false) : null;
            var metadata=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,repo.ApiPath,null,token,authentication).ConfigureAwait(false));
            object privacy;
            if(!String.Equals(GetString(metadata,"full_name",""),repository,StringComparison.OrdinalIgnoreCase) ||
                !metadata.TryGetValue("private",out privacy) || !(privacy is bool))throw new FormatException();
            if(String.IsNullOrWhiteSpace(reference))reference=GetString(metadata,"default_branch","");
            if(!AgentRepositoryTools.ValidReference(reference))throw new ArgumentException("Invalid Git reference.");
            var revision=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,repo.ApiPath+"/commits/"+Uri.EscapeDataString(reference),null,token,authentication).ConfigureAwait(false));
            string commit=GetString(revision,"sha","");
            if(!AgentRepositoryTools.ValidCommit(commit))throw new FormatException();
            return new GitHubSourcePin(repository,reference,commit.ToLowerInvariant(),(bool)privacy);
        }

        internal async Task<string> ListPinnedSourceAsync(GitHubSourcePin pin, string path, int offset, int limit, CancellationToken token)
        {
            RequirePublicSourceEndpoint();
            var repo=ParseRepository(pin.Repository);
            string response=await ListFilesAsync(repo,path,pin.Commit,token).ConfigureAwait(false);
            var entries=new JavaScriptSerializer{MaxJsonLength=MaximumResponseBytes}.DeserializeObject(response) as System.Collections.IList;
            if(entries==null)throw new FormatException();
            var selected=entries.Cast<Dictionary<string,object>>().Skip(offset).Take(limit)
                .Select(item=>new{path=GetString(item,"path",""),kind=GetString(item,"type","")}).ToArray();
            // Contents API returns at most 1,000 entries for one directory.
            return new JavaScriptSerializer().Serialize(new{repository=pin.Repository,commit=pin.Commit,path,entries=selected,
                next_offset=entries.Count-offset>selected.Length?(int?)(offset+selected.Length):null,server_directory_limit=entries.Count==1000});
        }

        internal async Task<string> ReadPinnedSourceAsync(GitHubSourcePin pin, string path, int offset, int limit, CancellationToken token)
        {
            RequirePublicSourceEndpoint();
            var repo=ParseRepository(pin.Repository);
            string endpoint=repo.ApiPath+"/contents/"+EscapePath(path)+"?ref="+pin.Commit;
            var value=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,endpoint,null,token).ConfigureAwait(false));
            if(GetString(value,"type","")!="file" || GetString(value,"encoding","")!="base64")
                throw new FormatException("The selected entry is not an available text file.");
            string source=new UTF8Encoding(false,true).GetString(Convert.FromBase64String(GetString(value,"content","")));
            if(source.IndexOf('\0')>=0)throw new FormatException("The selected entry is not a UTF-8 text file.");
            var lines=source.Replace("\r\n","\n").Split('\n');
            var excerpt=new List<string>();
            int remaining=MaximumTextChars/4;
            foreach(string line in lines.Skip(offset).Take(limit))
            {
                if(excerpt.Count>0 && line.Length>remaining)break;
                string text=line.Length>remaining?line.Substring(0,remaining):line;
                excerpt.Add(text);
                remaining-=text.Length+1;
                if(remaining<=0)break;
            }
            return new JavaScriptSerializer().Serialize(new{repository=pin.Repository,commit=pin.Commit,path,first_line=offset+1,lines=excerpt,
                next_offset=lines.Length-offset>excerpt.Count?(int?)(offset+excerpt.Count):null,
                line_truncated=excerpt.Count>0&&lines[offset+excerpt.Count-1].Length>excerpt[excerpt.Count-1].Length});
        }

        internal async Task<string> CheckRepositoryCiAsync(string repository,string commit,int waitSeconds,CancellationToken token,
            Action<GitHubCiReport> publish=null)
        {
            RequirePublicSourceEndpoint();
            if(!AgentRepositoryTools.ValidCommit(commit))throw new ArgumentException("A full commit SHA is required.");
            var repo=ParseRepository(ApplicationRepository(repository));
            string path=repo.ApiPath+"/actions/runs?head_sha="+commit+"&per_page=25&exclude_pull_requests=true";
            var clock=System.Diagnostics.Stopwatch.StartNew();
            string lastSignature=null;
            while(true)
            {
                var response=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,path,null,token).ConfigureAwait(false));
                object rows,total;
                if(!response.TryGetValue("workflow_runs",out rows) || !(rows is IList) ||
                    !response.TryGetValue("total_count",out total) || !(total is int) || (int)total<0)
                    throw new FormatException();
                var runs=((IList)rows).Cast<Dictionary<string,object>>().ToArray();
                if(runs.Any(run=>run==null || PositiveId(run)==null || !run.ContainsKey("workflow_id") ||
                    !String.Equals(GetString(run,"head_sha",""),commit,StringComparison.OrdinalIgnoreCase)))
                    throw new FormatException();
                var latest=runs.GroupBy(run=>GetString(run,"event","")+"|"+Convert.ToString(run["workflow_id"],System.Globalization.CultureInfo.InvariantCulture))
                    .Select(group=>group.OrderByDescending(run=>Int64.Parse(PositiveId(run),System.Globalization.CultureInfo.InvariantCulture)).First()).ToArray();
                var checks=latest.Select(run=>new GitHubCiRun(GetString(run,"name",""),GetString(run,"event",""),
                    GetString(run,"status",""),GetString(run,"conclusion",""),PositiveId(run))).ToArray();
                bool incomplete=(int)total>runs.Length;
                string status=checks.Length==0?(incomplete?"incomplete":"no_runs"):
                    checks.Any(check=>check.Status=="completed" && !String.IsNullOrEmpty(check.Conclusion) &&
                        check.Conclusion!="success" && check.Conclusion!="skipped" && check.Conclusion!="neutral")?"failed":
                    checks.Any(check=>check.Status!="completed" || String.IsNullOrEmpty(check.Conclusion))?"pending":
                    incomplete || !checks.Any(check=>check.Conclusion=="success")?"incomplete":"success";
                var report=new GitHubCiReport(repository,commit,status,incomplete,checks);
                string result=report.ToolResult();
                if(result!=lastSignature && publish!=null)publish(report);
                lastSignature=result;
                if((status!="pending" && status!="no_runs") || clock.Elapsed.TotalSeconds>=waitSeconds)
                    return result;
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(5,Math.Max(1,waitSeconds-clock.Elapsed.TotalSeconds))),token).ConfigureAwait(false);
            }
        }

        internal async Task<string> CreateProjectPullRequestAsync(string repository,Dictionary<string,object> args,
            CancellationToken token,Action beforeEffect,Action<GitHubWriteTarget> capture=null)
        {
            RequirePublicSourceEndpoint();
            string head=GetString(args,"head",""), target=GetString(args,"base",""), title=GetString(args,"title","").Trim();
            if(!AgentRepositoryTools.ValidReference(head) || !AgentRepositoryTools.ValidReference(target) ||
                head==target || title.Length==0 || title.Length>200 || title.Any(Char.IsControl))
                throw new ArgumentException(TextResources.Get("workSummary.gitHub.invalidInput"));
            string expectedCommit=null;
            if(capture!=null)
            {
                expectedCommit=await ReadBranchCommitAsync(repository,head,token).ConfigureAwait(false);
                if(expectedCommit==null)throw new ApiException(TextResources.Get("workSummary.gitHub.invalidWorktree"));
                var intent=new GitHubWriteTarget {Tool="github_create_pull_request",Repository=repository,
                    Branch=head,BaseBranch=target,Commit=expectedCommit};
                capture(intent);
                string existing=await FindGitHubWriteAsync(intent,false,token).ConfigureAwait(false);
                if(existing!=null)return existing;
            }
            var result=ParseObject(await ExecuteCoreAsync("github_create_pull_request",args,token,beforeEffect,repository).ConfigureAwait(false));
            int number;
            object value;
            if(result.TryGetValue("number",out value) && value is int && (int)value>0)
                number=(int)value;
            else throw new FormatException();
            var revision=result.TryGetValue("head",out value)?value as Dictionary<string,object>:null;
            string commit=revision==null?null:GetString(revision,"sha","");
            if(!AgentRepositoryTools.ValidCommit(commit))commit=null;
            if(expectedCommit!=null&&!String.Equals(expectedCommit,commit,StringComparison.OrdinalIgnoreCase))
                throw new FormatException();
            return PullRequestResult(repository,number,head,target,commit,false);
        }

        async Task<string> ReadBranchCommitAsync(string repository,string branch,CancellationToken token)
        {
            var repo=ParseRepository(ApplicationRepository(repository));
            if(!AgentRepositoryTools.ValidReference(branch))throw new ArgumentException();
            try
            {
                var result=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,
                    repo.ApiPath+"/git/ref/heads/"+Uri.EscapeDataString(branch),null,token).ConfigureAwait(false));
                object raw;
                if(!String.Equals(GetString(result,"ref",""),"refs/heads/"+branch,StringComparison.Ordinal) ||
                    !result.TryGetValue("object",out raw) || !(raw is Dictionary<string,object>))throw new FormatException();
                string commit=GetString((Dictionary<string,object>)raw,"sha","");
                if(!AgentRepositoryTools.ValidCommit(commit))throw new FormatException();
                return commit.ToLowerInvariant();
            }
            catch(ApiException error){if(error.Code=="github_http_404")return null;throw;}
        }

        internal async Task<string> FindGitHubWriteAsync(GitHubWriteTarget target,bool includeClosed,CancellationToken token)
        {
            RequirePublicSourceEndpoint();
            if(target==null || !target.IsValid)throw new ArgumentException();
            var repo=ParseRepository(ApplicationRepository(target.Repository));
            if(target.Tool=="github_create_repository")
            {
                try
                {
                    var result=ParseObject(await SendRepositoryJsonAsync(repo,HttpMethod.Get,repo.ApiPath,null,token).ConfigureAwait(false));
                    object privacy;
                    string branch=GetString(result,"default_branch","");
                    if(!String.Equals(GetString(result,"full_name",""),target.Repository,StringComparison.OrdinalIgnoreCase) ||
                        !result.TryGetValue("private",out privacy) || !(privacy is bool) ||
                        !AgentRepositoryTools.ValidReference(branch))throw new FormatException();
                    if((bool)privacy!=target.Private.Value)throw new ApiException(TextResources.Get("workSummary.gitHub.changed"));
                    return new JavaScriptSerializer().Serialize(new {repository=target.Repository,url=target.RepositoryPage,default_branch=branch,reused=true});
                }
                catch(ApiException error){if(error.Code=="github_http_404")return null;throw;}
            }
            if(target.Tool=="github_push" || target.Tool=="git_push")
            {
                string revision=await ReadBranchCommitAsync(target.Repository,target.Branch,token).ConfigureAwait(false);
                return String.Equals(revision,target.Commit,StringComparison.OrdinalIgnoreCase)?
                    new JavaScriptSerializer().Serialize(new{repository=target.Repository,branch=target.Branch,commit=target.Commit,reused=true}):null;
            }

            string path=repo.ApiPath+"/pulls?per_page=25&state="+(includeClosed?"all":"open")+
                "&head="+Uri.EscapeDataString(repo.Owner+":"+target.Branch)+"&base="+Uri.EscapeDataString(target.BaseBranch);
            var parsed=new JavaScriptSerializer {MaxJsonLength=MaximumResponseBytes}.DeserializeObject(
                await SendRepositoryJsonAsync(repo,HttpMethod.Get,path,null,token).ConfigureAwait(false)) as IList;
            if(parsed==null)throw new FormatException();
            foreach(var row in parsed.OfType<Dictionary<string,object>>())
            {
                object head,baseBranch,number;
                if(!row.TryGetValue("head",out head) || !row.TryGetValue("base",out baseBranch) ||
                    !row.TryGetValue("number",out number) || !(number is int) || (int)number<=0)continue;
                if(!PullBranchMatches(head,target.Repository,target.Branch,target.Commit) ||
                    !PullBranchMatches(baseBranch,target.Repository,target.BaseBranch,null))continue;
                return PullRequestResult(target.Repository,(int)number,target.Branch,target.BaseBranch,target.Commit,true);
            }
            return null;
        }

        static bool PullBranchMatches(object branch,string repository,string reference,string commit)
        {
            var data=branch as Dictionary<string,object>;
            object remote;
            return data!=null && String.Equals(GetString(data,"ref",""),reference,StringComparison.Ordinal) &&
                (commit==null || String.Equals(GetString(data,"sha",""),commit,StringComparison.OrdinalIgnoreCase)) &&
                data.TryGetValue("repo",out remote) && remote is Dictionary<string,object> &&
                String.Equals(GetString((Dictionary<string,object>)remote,"full_name",""),repository,StringComparison.OrdinalIgnoreCase);
        }

        static string PullRequestResult(string repository,int number,string head,string target,string commit,bool reused)
        {
            return new JavaScriptSerializer().Serialize(new {repository,number,head,@base=target,commit,reused,
                url="https://github.com/"+repository+"/pull/"+number.ToString(CultureInfo.InvariantCulture)});
        }

        internal static ApiException HttpFailure(int status,bool official=false)
        {
            return new ApiException(official && status==401?TextResources.Get("gitHubApp.officialReauthorize"):
                TextResources.Format("gitHubClient.sendJsonAsync.template",status),"github_http_"+status.ToString(CultureInfo.InvariantCulture));
        }

        void RequirePublicSourceEndpoint()
        {
            if(!IsPublicEndpoint(apiRoot.AbsoluteUri))throw new ApiException(TextResources.Get("gitHubApp.failed"));
        }

        internal async Task<Uri> CreateAppPullRequestAsync(string title, string body, string head, string baseBranch, CancellationToken token, Action beforeEffect = null)
        {
            string json = await ExecuteCoreAsync("github_create_pull_request", new Dictionary<string, object> {
                { "title", title }, { "body", body }, { "head", head }, { "base", baseBranch }
            }, token, beforeEffect).ConfigureAwait(false);
            object raw;
            if (!ParseObject(json).TryGetValue("number", out raw) || !(raw is int) || (int)raw <= 0) throw new FormatException();
            return new Uri("https://github.com/" + repository + "/pull/" + ((int)raw).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        static Dictionary<string, object> ParseObject(string json)
        {
            var value = new JavaScriptSerializer { MaxJsonLength = MaximumResponseBytes }.DeserializeObject(json) as Dictionary<string, object>;
            if (value == null) throw new FormatException();
            return value;
        }
        public async Task<string> ExecuteAsync(string name,Dictionary<string,object> args,CancellationToken token)
        {
            // Writes may have reached the server before a transport failure;
            // preserve their existing interruption/reconciliation behavior.
            if(!AgentToolCatalog.IsReadOnly(name))return await ExecuteCoreAsync(name,args,token).ConfigureAwait(false);
            // A remote failure is an observation for the agent, not a failed
            // conversation submission that should be returned to the input queue.
            try{return await ExecuteCoreAsync(name,args,token).ConfigureAwait(false);}
            catch(OperationCanceledException){if(token.IsCancellationRequested)throw;return TextResources.Get("gitHubClient.executeAsync.text");}
            catch(ApiException e){return TextResources.Format("gitHubClient.executeAsync.template",e.Message);}
            catch(HttpRequestException){return TextResources.Get("gitHubClient.executeAsync.text.alternativeA");}
            catch(IOException){return TextResources.Get("gitHubClient.executeAsync.text.alternativeB");}
        }
        async Task<string> ExecuteCoreAsync(string name,Dictionary<string,object> args,CancellationToken token,
            Action beforeEffect = null,string targetRepository = null)
        {
            if(disposed)throw new ObjectDisposedException("GitHubClient");
            args=args??new Dictionary<string,object>();
            if(name=="fetch_url")return await FetchUrlAsync(GetString(args,"url",null),token).ConfigureAwait(false);
            if(name=="github_create_repository")return await CreateRepositoryAsync(args,token).ConfigureAwait(false);
            var repo=ParseRepository(targetRepository??repository);
            if(name=="github_read_file")return await ReadFileAsync(repo,GetString(args,"path",null),GetString(args,"ref",null),token).ConfigureAwait(false);
            if(name=="github_list_files")return await ListFilesAsync(repo,GetString(args,"path",""),GetString(args,"ref",null),token).ConfigureAwait(false);
            if(name=="github_search_code")return await SearchCodeAsync(repo,GetString(args,"query",null),token).ConfigureAwait(false);
            if(name=="github_read_issue")return await SendRepositoryJsonAsync(repo,HttpMethod.Get,repo.ApiPath+"/issues/"+GetInt(args,"number",0,1,1000000),null,token).ConfigureAwait(false);
            if(name=="github_create_issue")return await SendRepositoryJsonAsync(repo,HttpMethod.Post,repo.ApiPath+"/issues",new Dictionary<string,object>{{"title",GetString(args,"title",null)},{"body",GetString(args,"body","")}},token).ConfigureAwait(false);
            if(name=="github_comment")return await SendRepositoryJsonAsync(repo,HttpMethod.Post,repo.ApiPath+"/issues/"+GetInt(args,"number",0,1,1000000)+"/comments",new Dictionary<string,object>{{"body",GetString(args,"body",null)}},token).ConfigureAwait(false);
            if(name=="github_list_pull_requests")return await SendRepositoryJsonAsync(repo,HttpMethod.Get,repo.ApiPath+"/pulls?state="+Uri.EscapeDataString(GetString(args,"state","open")),null,token).ConfigureAwait(false);
            if(name=="github_create_pull_request")
            {
                string head = GetString(args, "head", null), baseBranch = GetString(args, "base", null);
                if (IsOfficialApp && (!AgentRepositoryTools.ValidReference(head) || !AgentRepositoryTools.ValidReference(baseBranch)))
                    throw new ArgumentException(TextResources.Get("workSummary.gitHub.invalidInput"));
                return await SendRepositoryJsonAsync(repo, HttpMethod.Post, repo.ApiPath + "/pulls",
                    new { title = GetString(args, "title", null), body = GetString(args, "body", ""), head, @base = baseBranch }, token, beforeEffect: beforeEffect).ConfigureAwait(false);
            }
            throw new ArgumentException(TextResources.Get("gitHubClient.executeCoreAsync.text"));
        }

        internal async Task<string> CreateRepositoryAsync(Dictionary<string, object> args, CancellationToken token, Action beforeEffect = null,
            Action<GitHubWriteTarget> capture=null)
        {
            string name = GetString(args, "name", "").Trim();
            string visibility = GetString(args, "visibility", "private");
            string description = GetString(args, "description", "");
            if (!Regex.IsMatch(name, @"\A[A-Za-z0-9][A-Za-z0-9_.-]{0,99}\z") ||
                name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ||
                (visibility != "private" && visibility != "public") || description.Length > 350)
                throw new ArgumentException(TextResources.Get("gitHubUpdates.repository.text"));
            if (!CanCreateRepository) throw new ApiException(TextResources.Get("workSummary.gitHub.noToken"));

            string owner = await GetAuthenticatedLoginAsync(token).ConfigureAwait(false);
            string expected = owner + "/" + name;
            bool isPrivate = visibility == "private";
            if(capture!=null)
            {
                var intent=new GitHubWriteTarget {Tool="github_create_repository",Repository=expected,Private=isPrivate};
                capture(intent);
                string existing=await FindGitHubWriteAsync(intent,false,token).ConfigureAwait(false);
                if(existing!=null)return existing;
            }
            string json = await SendJsonAsync(HttpMethod.Post, "/user/repos", new Dictionary<string, object> {
                { "name", name }, { "description", description }, { "private", isPrivate }
            }, token, beforeEffect).ConfigureAwait(false);
            var result = ParseObject(json);
            string fullName = GetString(result, "full_name", "");
            string branch = GetString(result, "default_branch", "");
            object actualPrivacy;
            if (!String.Equals(expected, fullName, StringComparison.OrdinalIgnoreCase) ||
                !result.TryGetValue("private", out actualPrivacy) || !(actualPrivacy is bool) || (bool)actualPrivacy != isPrivate ||
                String.IsNullOrWhiteSpace(branch) || branch.Length > 240 || branch.Any(Char.IsControl))
                throw new FormatException();
            return new JavaScriptSerializer().Serialize(new {
                repository = fullName, url = "https://github.com/" + fullName, default_branch = branch
            });
        }

        async Task<string> ReadFileAsync(Repo repo,string path,string reference,CancellationToken token)
        {
            if(String.IsNullOrWhiteSpace(path))throw new ArgumentException(TextResources.Get("gitHubClient.readFileAsync.text"));
            string url=repo.ApiPath+"/contents/"+EscapePath(path)+(String.IsNullOrWhiteSpace(reference)?"":"?ref="+Uri.EscapeDataString(reference));
            string json=await SendRepositoryJsonAsync(repo,HttpMethod.Get,url,null,token).ConfigureAwait(false);var value=new JavaScriptSerializer{MaxJsonLength=MaximumResponseBytes}.DeserializeObject(json) as Dictionary<string,object>;
            if(value==null)throw new ApiException(TextResources.Get("gitHubClient.readFileAsync.text.alternativeA"));
            object raw;if(!value.TryGetValue("content",out raw) || !(raw is string))return json;
            try{return Encoding.UTF8.GetString(Convert.FromBase64String((string)raw));}catch(FormatException){throw new ApiException(TextResources.Get("gitHubClient.readFileAsync.text.alternativeB"));}
        }
        async Task<string> ListFilesAsync(Repo repo,string path,string reference,CancellationToken token)
        {
            string url=repo.ApiPath+"/contents/"+EscapePath(path)+(String.IsNullOrWhiteSpace(reference)?"":"?ref="+Uri.EscapeDataString(reference));return await SendRepositoryJsonAsync(repo,HttpMethod.Get,url,null,token).ConfigureAwait(false);
        }
        async Task<string> SearchCodeAsync(Repo repo,string query,CancellationToken token)
        {
            if(String.IsNullOrWhiteSpace(query) || Regex.IsMatch(query,@"(?i)\b(repo|org|user|owner)\s*:"))
                throw new ArgumentException(TextResources.Get("gitHubClient.searchCodeAsync.text"));
            string result = await SendRepositoryJsonAsync(repo, HttpMethod.Get, "/search/code?q="+Uri.EscapeDataString(query+" repo:"+repo.FullName), null, token).ConfigureAwait(false);
            if (!IsOfficialApp) return result;
            object items;
            if (!ParseObject(result).TryGetValue("items", out items) || !(items is IList))
                throw new ApiException(TextResources.Get("gitHubApp.failed"));
            foreach (var item in (IList)items)
            {
                object repositoryRecord;
                var row = item as Dictionary<string, object>;
                var found = row != null && row.TryGetValue("repository", out repositoryRecord) ? repositoryRecord as Dictionary<string, object> : null;
                if (found == null || !String.Equals(GetString(found, "full_name", ""), repo.FullName, StringComparison.OrdinalIgnoreCase))
                    throw new ApiException(TextResources.Get("gitHubApp.officialRepositoryUnavailable"));
            }
            return result;
        }
        async Task<string> FetchUrlAsync(string url,CancellationToken token)
        {
            Uri uri;if(!Uri.TryCreate(url,UriKind.Absolute,out uri) || (uri.Scheme!="https" && uri.Scheme!="http"))throw new ArgumentException(TextResources.Get("gitHubClient.fetchUrlAsync.text"));
            if(uri.Host.Equals("localhost",StringComparison.OrdinalIgnoreCase) || uri.Host=="127.0.0.1" || uri.Host=="::1")throw new ArgumentException(TextResources.Get("gitHubClient.fetchUrlAsync.text.alternativeA"));
            using(var request=new HttpRequestMessage(HttpMethod.Get,uri)){using(var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false)){if(!response.IsSuccessStatusCode)throw new ApiException(TextResources.Get("gitHubClient.fetchUrlAsync.text.alternativeB"));using(var memory=new MemoryStream()){await response.Content.CopyToAsync(memory).ConfigureAwait(false);if(memory.Length>MaximumResponseBytes)throw new ApiException(TextResources.Get("gitHubClient.fetchUrlAsync.text.alternativeC"));string text=Encoding.UTF8.GetString(memory.ToArray());text=Regex.Replace(text,"(?is)<script.*?</script>|<style.*?</style>"," ");text=Regex.Replace(text,"<[^>]+>"," ");text=Regex.Replace(text,"\\s+"," ").Trim();return text.Length>MaximumTextChars?TextResources.Format("gitHubClient.fetchUrlAsync.template",text.Substring(0,MaximumTextChars)):text;}}}
        }
        async Task<string> SendRepositoryJsonAsync(Repo repo, HttpMethod method, string path, object payload, CancellationToken token,
            GitHubPushAuthentication authentication = null, Action beforeEffect = null)
        {
            if (!IsOfficialApp) return await SendJsonAsync(method, path, payload, token, beforeEffect).ConfigureAwait(false);
            if (authentication == null) authentication = await AuthorizeOfficialRepositoryAsync(repo, token).ConfigureAwait(false);
            string body = payload == null ? null : new JavaScriptSerializer { MaxJsonLength = MaximumResponseBytes }.Serialize(payload);
            return await SendHttpAsync(method, path, body, authentication.Token, token, beforeEffect).ConfigureAwait(false);
        }

        async Task<string> SendJsonAsync(HttpMethod method,string path,object payload,CancellationToken token, Action beforeEffect = null)
        {
            if (IsOfficialApp) throw new InvalidOperationException();
            string body = payload == null ? null : new JavaScriptSerializer { MaxJsonLength = MaximumResponseBytes }.Serialize(payload);
            if (apiTransport != null)
            {
                if (method != HttpMethod.Get && expectedLogin.Length == 0)
                    throw new ApiException(TextResources.Get("gitHubApp.failed"));
                if (path != "/user" && expectedLogin.Length != 0)
                    await GetAuthenticatedLoginAsync(token).ConfigureAwait(false);
                if (beforeEffect != null) beforeEffect();
                return await apiTransport(method, path, body, token).ConfigureAwait(false);
            }
            string credential=apiToken;
            if(credentialProvider!=null)
            {
                if(method!=HttpMethod.Get&&expectedLogin.Length==0)throw new ApiException(TextResources.Get("gitHubApp.failed"));
                credential=await ReadCredentialAsync(token).ConfigureAwait(false);
                if(path!="/user"&&expectedLogin.Length!=0)
                    ConfirmLogin(ParseObject(await SendHttpAsync(HttpMethod.Get,"/user",null,credential,token,null).ConfigureAwait(false)));
            }
            return await SendHttpAsync(method,path,body,credential,token,beforeEffect).ConfigureAwait(false);
        }

        async Task<string> ReadCredentialAsync(CancellationToken token)
        {
            if(!IsPublicEndpoint(apiRoot.AbsoluteUri))throw new ApiException(TextResources.Get("gitHubApp.failed"));
            string credential;
            try { credential = await credentialProvider(token).ConfigureAwait(false); }
            catch (GitHubOfficialAppException error) { throw new ApiException(error.Message, error.Key); }
            token.ThrowIfCancellationRequested();
            if(String.IsNullOrWhiteSpace(credential))throw new ApiException(IsOfficialApp ? TextResources.Get("gitHubApp.officialReauthorize") : TextResources.Get("gitHubApp.gcmCredentialsUnavailable"));
            return credential;
        }

        async Task<string> SendHttpAsync(HttpMethod method,string path,string body,string credential,CancellationToken token,Action beforeEffect,Action<HttpResponseHeaders> receiveHeaders=null)
        {
            using(var proxy = String.IsNullOrEmpty(proxyAddress) ? null : ProxyConfiguration.CreateHttpClient(proxyAddress, false))
            using(var request=new HttpRequestMessage(method,new Uri(apiRoot,path.TrimStart('/'))))
            {
                if(!String.IsNullOrEmpty(credential))request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",credential);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));request.Headers.Add("X-GitHub-Api-Version","2022-11-28");request.Headers.UserAgent.ParseAdd("DeskPet");
                if(body!=null)request.Content=new StringContent(body,Encoding.UTF8,"application/json");
                if (beforeEffect != null) beforeEffect();
                using(var response=await (proxy ?? http).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                {
                    if(!response.IsSuccessStatusCode)throw HttpFailure((int)response.StatusCode,IsOfficialApp);
                    if (receiveHeaders != null) receiveHeaders(response.Headers);
                    using (var cancelBody = token.Register(response.Dispose))
                    using (var memory = new MemoryStream())
                    {
                        try
                        {
                            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                            {
                                var buffer = new byte[8192];
                                int count;
                                while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                                {
                                    if (memory.Length + count > MaximumResponseBytes) throw new ApiException(TextResources.Get("gitHubClient.sendJsonAsync.text"));
                                    memory.Write(buffer, 0, count);
                                }
                            }
                        }
                        catch (Exception) { token.ThrowIfCancellationRequested(); throw; }
                        token.ThrowIfCancellationRequested();
                        return Encoding.UTF8.GetString(memory.ToArray());
                    }
                }
            }
        }
        static Repo ParseRepository(string value)
        {
            var match=Regex.Match(value??"", @"\A([A-Za-z0-9_-][A-Za-z0-9_.-]*)/([A-Za-z0-9_.-]+)\z");
            if(!match.Success || match.Groups[2].Value=="." || match.Groups[2].Value=="..")
                throw new ArgumentException(TextResources.Get("gitHubClient.parseRepository.text"));
            return new Repo{Owner=match.Groups[1].Value,Name=match.Groups[2].Value};
        }
        static string EscapePath(string path)
        {
            var parts = path.Replace('\\','/').Split('/');
            if (parts.Any(part => part == "." || part == ".." || part.Any(Char.IsControl)))
                throw new ArgumentException(TextResources.Get("gitHubClient.readFileAsync.text"));
            return String.Join("/", parts.Select(Uri.EscapeDataString));
        }
        static string GetString(Dictionary<string,object> args,string key,string fallback){object value;return args.TryGetValue(key,out value)&&value is string?(string)value:fallback;}
        static int GetInt(Dictionary<string,object> args,string key,int fallback,int min,int max){object value;if(!args.TryGetValue(key,out value))return fallback;int number;return Int32.TryParse(Convert.ToString(value),out number)?Math.Max(min,Math.Min(max,number)):fallback;}
        public void Dispose(){if(disposed)return;disposed=true;http.Dispose();}
        sealed class Repo
        {
            public string Owner, Name;
            public string FullName { get { return Owner + "/" + Name; } }
            public string ApiPath { get { return "/repos/" + FullName; } }
        }
    }
}

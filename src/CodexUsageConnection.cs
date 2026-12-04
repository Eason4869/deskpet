using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal static class CodexUsageConnection
    {
        internal static bool HasVerifiableIdentity(CodexRegistration registration)
        {
            Guid workspaceId;
            return TryGetIdentityWorkspace(registration,out workspaceId);
        }

        static bool TryGetIdentityWorkspace(CodexRegistration registration,out Guid workspaceId)
        {
            workspaceId=Guid.Empty;
            return registration!=null && !String.IsNullOrWhiteSpace(registration.IdToken) &&
                !String.IsNullOrWhiteSpace(registration.Email) &&
                Guid.TryParse(CodexOAuth.RegisteredWorkspace(registration),out workspaceId) && workspaceId!=Guid.Empty;
        }

        internal static async Task<AuthorizationUsage> ReadAsync(CodexRegistration registration, ConnectionSettings settings,
            Action<Uri> open, CancellationToken token)
        {
            if (registration==null || String.IsNullOrWhiteSpace(registration.IdToken))
                return new AuthorizationUsage { StatusKey="signedOut" };
            // The Sign in with ChatGPT inference grant is scoped to its documented API.
            // Use an explicitly authorized, separate Codex session for Codex usage.
            Guid workspaceId;
            if (!TryGetIdentityWorkspace(registration,out workspaceId))
                return new AuthorizationUsage { StatusKey="usageIdentityUnavailable" };
            string home=Home(registration);
            if (open==null && !Directory.Exists(home)) return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
            using (var runtime=CodexRuntimeLocator.FindVerified())
            {
                if(runtime==null) return new AuthorizationUsage { StatusKey="codexRuntimeNeeded" };
                Directory.CreateDirectory(home);
                using(var peer=new CodexRpcPeer(Start(runtime.Path,home,workspaceId,settings)))
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(open==null?TimeSpan.FromSeconds(30):TimeSpan.FromMinutes(4));
                    var cancel=deadline.Token;
                    await InitializeAsync(peer,cancel).ConfigureAwait(false);
                    var accountReply=await AccountAsync(peer,cancel).ConfigureAwait(false);
                    var account=CodexRpcPeer.Object(accountReply,"account");
                    if (open!=null && (!SameAccount(account,registration.Email) || !MatchesReportedWorkspace(accountReply,workspaceId)))
                    {
                        await LoginAsync(peer,open,cancel).ConfigureAwait(false);
                        accountReply=await AccountAsync(peer,cancel).ConfigureAwait(false);
                        account=CodexRpcPeer.Object(accountReply,"account");
                    }
                    if (account==null) return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
                    if (!SameAccount(account,registration.Email) || !MatchesReportedWorkspace(accountReply,workspaceId))
                        return new AuthorizationUsage { StatusKey="differentAccount" };
                    var payload=await peer.CallAsync("account/rateLimits/read",new { },cancel).ConfigureAwait(false);
                    string confirmed=CodexRpcPeer.String(payload,"accountId");
                    Guid confirmedId;
                    if(!String.IsNullOrEmpty(confirmed) && (!Guid.TryParse(confirmed,out confirmedId)||confirmedId!=workspaceId))
                        return new AuthorizationUsage { StatusKey="differentAccount" };
                    var result=Parse(payload);
                    result.Plan=CodexRpcPeer.String(account,"planType");
                    return result;
                }
            }
        }

        internal static async Task<bool> DetachAsync(CodexRegistration registration,ConnectionSettings settings,CancellationToken token)
        {
            string home=Home(registration);
            if(!Directory.Exists(home))return true;
            Guid workspace;
            if(!Guid.TryParse(CodexOAuth.RegisteredWorkspace(registration),out workspace))return false;
            try
            {
                using(var runtime=CodexRuntimeLocator.FindVerified())
                {
                    if(runtime==null)return false;
                    using(var peer=new CodexRpcPeer(Start(runtime.Path,home,workspace,settings)))
                    using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        deadline.CancelAfter(TimeSpan.FromSeconds(12));
                        await InitializeAsync(peer,deadline.Token).ConfigureAwait(false);
                        var accountReply=await AccountAsync(peer,deadline.Token).ConfigureAwait(false);
                        if(CodexRpcPeer.Object(accountReply,"account")!=null)
                            await peer.CallAsync("account/logout",new { },deadline.Token).ConfigureAwait(false);
                        return true;
                    }
                }
            }
            catch (Exception) { return false; }
        }

        static string Home(CodexRegistration registration)
        {
            return Path.Combine(AuthorizationAccounts.StorageDirectory,"codex-usage",registration.RegistrationId);
        }
        static ProcessStartInfo Start(string executable,string home,Guid workspace,ConnectionSettings settings)
        {
            string workspaceOption=WindowsCommandRunner.Quote("forced_chatgpt_workspace_id=\""+workspace.ToString("D")+"\"");
            var start=new ProcessStartInfo(executable,
                "app-server --listen stdio:// -c forced_login_method=chatgpt -c cli_auth_credentials_store=keyring -c "+workspaceOption)
                { WorkingDirectory=home,UseShellExecute=false,CreateNoWindow=true };
            start.EnvironmentVariables["CODEX_HOME"]=home;
            foreach(string key in new[] { "OPENAI_API_KEY","CODEX_API_KEY","CODEX_HOME_OVERRIDE" }) start.EnvironmentVariables.Remove(key);
            var mode=CodexOAuth.Mode(settings);
            if(mode=="manual")
            {
                string proxy=ProxyConfiguration.Endpoint(settings.ProxyAddress).AbsoluteUri;
                start.EnvironmentVariables["HTTPS_PROXY"]=start.EnvironmentVariables["HTTP_PROXY"]=proxy;
            }
            else if(mode=="direct")
            {
                start.EnvironmentVariables.Remove("HTTPS_PROXY");
                start.EnvironmentVariables.Remove("HTTP_PROXY");
                start.EnvironmentVariables.Remove("ALL_PROXY");
                start.EnvironmentVariables["NO_PROXY"]="*";
            }
            return start;
        }
        static async Task InitializeAsync(CodexRpcPeer peer,CancellationToken token)
        {
            await peer.CallAsync("initialize",new { clientInfo=new { name="deskpet",title="DeskPet",version=ReleaseInfo.DisplayVersion },
                capabilities=new { experimentalApi=true } },token).ConfigureAwait(false);
            peer.Notify("initialized");
        }

        static Task<IDictionary<string,object>> AccountAsync(CodexRpcPeer peer,CancellationToken token)
        {
            return peer.CallAsync("account/read",new { refreshToken=false },token);
        }

        internal static bool MatchesReportedWorkspace(IDictionary<string,object> accountReply,Guid workspaceId)
        {
            if(accountReply==null || workspaceId==Guid.Empty)return false;
            // Servers that omit workspace routing still enforce the forced workspace passed at startup.
            object value;
            if(!accountReply.TryGetValue("workspaceRouting",out value))return true;
            var routing=value as IDictionary<string,object>;
            Guid reported;
            return Guid.TryParse(CodexRpcPeer.String(routing,"chatgptAccountId"),out reported) && reported==workspaceId;
        }

        static bool SameAccount(IDictionary<string,object> account,string email)
        {
            return CodexRpcPeer.String(account,"type")=="chatgpt" &&
                String.Equals(CodexRpcPeer.String(account,"email"),email,StringComparison.OrdinalIgnoreCase);
        }

        static async Task LoginAsync(CodexRpcPeer peer,Action<Uri> open,CancellationToken token)
        {
            var completion=new TaskCompletionSource<IDictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            peer.Notification=(method,data)=>{if(method=="account/login/completed") completion.TrySetResult(data);};
            var start=await peer.CallAsync("account/login/start",new { type="chatgpt" },token).ConfigureAwait(false);
            Uri uri;
            string id=CodexRpcPeer.String(start,"loginId");
            try
            {
                if (id.Length==0 || !Uri.TryCreate(CodexRpcPeer.String(start,"authUrl"),UriKind.Absolute,out uri) ||
                    uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 || uri.Host!="auth.openai.com")
                    throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                open(uri);
                using (token.Register(()=>completion.TrySetCanceled()))
                {
                    var result=await completion.Task.ConfigureAwait(false);
                    if (!Equals(CodexRpcPeer.Value(result,"success"),true) || CodexRpcPeer.String(result,"loginId")!=id)
                        throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                }
            }
            finally { peer.Notification=null; }
        }

        internal static AuthorizationUsage Parse(IDictionary<string,object> payload)
        {
            var rows=new List<AuthorizationUsageRow>();
            var buckets=CodexRpcPeer.Object(payload,"rateLimitsByLimitId");
            var codexBucket=CodexRpcPeer.Object(buckets,"codex");
            AddBucket(rows,"codex",codexBucket);
            if(rows.Count==0)
            {
                var legacy=CodexRpcPeer.Object(payload,"rateLimits");
                string legacyKey=CodexRpcPeer.String(legacy,"limitId");
                if(legacyKey.Length==0 || legacyKey=="codex" || CodexRpcPeer.Object(buckets,legacyKey)==null)
                    AddBucket(rows,legacyKey.Length==0?"codex":legacyKey,legacy);
            }
            if (buckets!=null)
            {
                foreach(var bucket in buckets.OrderBy(item=>item.Key,StringComparer.Ordinal))
                    if(bucket.Key!="codex")AddBucket(rows,bucket.Key,bucket.Value as IDictionary<string,object>);
            }
            var credits=CodexRpcPeer.Object(payload,"rateLimitResetCredits");
            var count=ReadNumber(CodexRpcPeer.Value(credits,"availableCount"));
            int? cards=count.HasValue && count.Value>=0 && count.Value<=Int32.MaxValue && count.Value==Math.Truncate(count.Value)
                ? (int?)count.Value : null;
            var entries=CodexRpcPeer.Value(credits,"credits") as object[] ?? new object[0];
            var now=DateTimeOffset.UtcNow;
            var firstExpiry=entries.OfType<IDictionary<string,object>>()
                .Where(item=>CodexRpcPeer.String(item,"status")=="available")
                .Select(item=>ReadTime(CodexRpcPeer.Value(item,"expiresAt")))
                .Where(time=>time.HasValue && time.Value>now).OrderBy(time=>time).FirstOrDefault();
            return new AuthorizationUsage { Rows=rows.ToArray(),ResetCards=cards,ResetCardExpiry=cards>0?firstExpiry:null,
                StatusKey=rows.Count==0&&!cards.HasValue?"unknownUsage":!cards.HasValue?"resetCardsUnavailable":null };
        }

        static void AddBucket(List<AuthorizationUsageRow> rows,string key,IDictionary<string,object> bucket)
        {
            string name=CodexRpcPeer.String(bucket,"limitName");
            if(String.IsNullOrEmpty(name)) name=key;
            foreach(string window in new[] { "primary","secondary" })
            {
                var item=CodexRpcPeer.Object(bucket,window);
                var used=ReadNumber(CodexRpcPeer.Value(item,"usedPercent"));
                if (!used.HasValue || used.Value<0 || used.Value>100) continue;
                var minutes=ReadNumber(CodexRpcPeer.Value(item,"windowDurationMins"));
                string label = minutes==null?name:TextResources.Format("authorizationCenter.windowMinutes", name, minutes.Value);
                rows.Add(new AuthorizationUsageRow { Label=label,RemainingPercent=100-used.Value,
                    ResetsAt=ReadTime(CodexRpcPeer.Value(item,"resetsAt")) });
            }
        }

        internal static double? ReadNumber(object value)
        {
            if (!(value is int) && !(value is long) && !(value is double) && !(value is decimal)) return null;
            double number=Convert.ToDouble(value,CultureInfo.InvariantCulture);
            return Double.IsInfinity(number)||Double.IsNaN(number)?(double?)null:number;
        }

        internal static DateTimeOffset? ReadTime(object value)
        {
            DateTimeOffset date;
            if(value is string && DateTimeOffset.TryParse((string)value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out date)) return date;
            var seconds=ReadNumber(value);
            return seconds.HasValue && seconds.Value>0 && seconds.Value<=253402300799L
                ? (DateTimeOffset?)DateTimeOffset.FromUnixTimeSeconds((long)seconds.Value) : null;
        }
    }
}

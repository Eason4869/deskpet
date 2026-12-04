using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal static class CodexUsageConnection
    {
        static readonly string UsageRoot=Path.Combine(AuthorizationAccounts.StorageDirectory,"codex-usage");
        static readonly CodexOAuthStore UsageLocks=new CodexOAuthStore(UsageRoot);

        internal static bool CanConnect(CodexRegistration registration)
        {
            if(registration==null || String.IsNullOrWhiteSpace(registration.IdToken) || String.IsNullOrWhiteSpace(registration.Email))
                return false;
            try
            {
                if(!String.Equals(new MailAddress(registration.Email).Address,registration.Email,StringComparison.OrdinalIgnoreCase))return false;
            }
            catch(FormatException) { return false; }
            Guid workspaceId;
            var workspace=CodexOAuth.RegisteredWorkspace(registration);
            return String.IsNullOrEmpty(workspace) || TryWorkspaceId(workspace,out workspaceId);
        }

        internal static async Task<AuthorizationUsage> ReadAsync(CodexRegistration registration, ConnectionSettings settings,
            Action<Uri> open, CancellationToken token)
        {
            if (registration==null || String.IsNullOrWhiteSpace(registration.IdToken))
                return new AuthorizationUsage { StatusKey="signedOut" };
            if (!CanConnect(registration))
                return new AuthorizationUsage { StatusKey="usageIdentityUnavailable" };
            string home=Home(registration);
            if (open==null && !Directory.Exists(home)) return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
            using(await UsageLocks.LockAsync(registration.RegistrationId,token).ConfigureAwait(false))
            {
                Guid registeredWorkspace;
                TryWorkspaceId(CodexOAuth.RegisteredWorkspace(registration),out registeredWorkspace);
                var pinnedWorkspace=ReadPin(home,registration.RegistrationId);
                if(registeredWorkspace!=Guid.Empty && pinnedWorkspace!=Guid.Empty && registeredWorkspace!=pinnedWorkspace)
                    return new AuthorizationUsage { StatusKey="differentAccount" };
                var expected=registeredWorkspace==Guid.Empty?pinnedWorkspace:registeredWorkspace;
                if(open==null && expected==Guid.Empty)return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
                return await ReadOfficialUsageAsync(registration,settings,home,registeredWorkspace!=Guid.Empty,expected,open,token)
                    .ConfigureAwait(false);
            }
        }

        static async Task<AuthorizationUsage> ReadOfficialUsageAsync(CodexRegistration registration,ConnectionSettings settings,
            string home,bool registeredWorkspace,Guid expected,Action<Uri> open,CancellationToken token)
        {
            // SIWC authorizes inference. The official runtime owns the separate usage login and its credentials.
            using (var runtime=CodexRuntimeLocator.FindVerified())
            {
                if(runtime==null) return new AuthorizationUsage { StatusKey="codexRuntimeNeeded" };
                Directory.CreateDirectory(home);
                using(var peer=new CodexRpcPeer(Start(runtime.Path,home,expected,settings)))
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(open==null?TimeSpan.FromSeconds(30):TimeSpan.FromMinutes(4));
                    var cancel=deadline.Token;
                    await InitializeAsync(peer,cancel).ConfigureAwait(false);
                    bool loginAttempted=false, verified=false;
                    AuthorizationUsage result=null;
                    ExceptionDispatchInfo failure=null;
                    try
                    {
                        result=await ReadSessionAsync(peer,registration,home,registeredWorkspace,expected,open,
                            ()=>loginAttempted=true,()=>verified=true,cancel).ConfigureAwait(false);
                    }
                    catch(Exception error) { failure=ExceptionDispatchInfo.Capture(error); }
                    if(loginAttempted && !verified)
                        await CleanupAsync(peer,"account/logout",new { },TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                    if(failure!=null)failure.Throw();
                    return result;
                }
            }
        }

        static async Task<AuthorizationUsage> ReadSessionAsync(CodexRpcPeer peer,CodexRegistration registration,string home,
            bool registeredWorkspace,Guid expected,Action<Uri> open,Action loginAttempted,Action verified,CancellationToken token)
        {
            bool firstConnection=expected==Guid.Empty;
            var accountReply=await AccountAsync(peer,token).ConfigureAwait(false);
            var selected=firstConnection?Guid.Empty:await VerifyWorkspaceAsync(peer,accountReply,registration.Email,registeredWorkspace,expected,token).ConfigureAwait(false);
            bool prompted=false;
            for(;;)
            {
                if(open!=null && !prompted && selected==Guid.Empty)
                {
                    prompted=true;
                    loginAttempted();
                    if(firstConnection && CodexRpcPeer.Object(accountReply,"account")!=null)
                        await LogoutAsync(peer,token).ConfigureAwait(false);
                    await LoginAsync(peer,open,token).ConfigureAwait(false);
                    accountReply=await AccountAsync(peer,token).ConfigureAwait(false);
                    selected=await VerifyWorkspaceAsync(peer,accountReply,registration.Email,registeredWorkspace,expected,token).ConfigureAwait(false);
                }
                var account=CodexRpcPeer.Object(accountReply,"account");
                if(account==null)return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
                if(selected==Guid.Empty)
                    return new AuthorizationUsage { StatusKey=firstConnection && SameAccount(account,registration.Email)
                        ?"usageIdentityUnavailable":"differentAccount" };
                var result=await ReadVerifiedUsageAsync(peer,registration.Email,registeredWorkspace,selected,token).ConfigureAwait(false);
                if(result.StatusKey=="usageConnectionNeeded" && open!=null && !prompted)
                {
                    selected=Guid.Empty;
                    continue;
                }
                if(result.StatusKey=="usageConnectionNeeded" || result.StatusKey=="differentAccount")return result;
                token.ThrowIfCancellationRequested();
                if(firstConnection)WritePin(home,registration.RegistrationId,selected);
                verified();
                return result;
            }
        }

        static async Task<AuthorizationUsage> ReadVerifiedUsageAsync(CodexRpcPeer peer,string email,bool registeredWorkspace,Guid selected,CancellationToken token)
        {
            IDictionary<string,object> payload;
            for(int attempt=0;;attempt++)
            {
                try { payload=await peer.CallAsync("account/rateLimits/read",new { },token).ConfigureAwait(false);break; }
                catch(ApiException error)
                {
                    if(error.Code==CodexRpcPeer.CodexUsageLoginRequired || (error.Code==CodexRpcPeer.CodexUsageUnauthorized && attempt!=0))
                        return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
                    if(error.Code!=CodexRpcPeer.CodexUsageUnauthorized)throw;
                }
                // Let the official runtime renew its own credentials once after a quota-specific 401.
                var refreshed=await AccountAsync(peer,token,true).ConfigureAwait(false);
                if(CodexRpcPeer.Object(refreshed,"account")==null)return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
                if(await VerifyWorkspaceAsync(peer,refreshed,email,registeredWorkspace,selected,token).ConfigureAwait(false)==Guid.Empty)
                    return new AuthorizationUsage { StatusKey="differentAccount" };
            }
            if(!MatchesUsageWorkspace(payload,selected))return new AuthorizationUsage { StatusKey="differentAccount" };
            // Check the selected owner again before publishing usage.
            var accountReply=await AccountAsync(peer,token).ConfigureAwait(false);
            if(CodexRpcPeer.Object(accountReply,"account")==null)return new AuthorizationUsage { StatusKey="usageConnectionNeeded" };
            if(await VerifyWorkspaceAsync(peer,accountReply,email,registeredWorkspace,selected,token).ConfigureAwait(false)==Guid.Empty)
                return new AuthorizationUsage { StatusKey="differentAccount" };
            var result=Parse(payload);
            result.Plan=CodexRpcPeer.String(CodexRpcPeer.Object(accountReply,"account"),"planType");
            if(!registeredWorkspace)result.CodexUsageWorkspace=selected.ToString("D");
            return result;
        }

        internal static async Task<bool> DetachAsync(CodexRegistration registration,ConnectionSettings settings,CancellationToken token)
        {
            if(registration==null)return true;
            try
            {
                using(await UsageLocks.LockAsync(registration.RegistrationId,token).ConfigureAwait(false))
                {
                    string home=Home(registration);
                    if(!Directory.Exists(home))return true;
                    bool wasPinned=File.Exists(PinPath(home));
                    File.Delete(PinPath(home));
                    using(var runtime=CodexRuntimeLocator.FindVerified())
                    {
                        if(runtime==null)return false;
                        using(var peer=new CodexRpcPeer(Start(runtime.Path,home,Guid.Empty,settings)))
                        using(var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(12)))
                        {
                            await InitializeAsync(peer,deadline.Token).ConfigureAwait(false);
                            if(wasPinned || await HasSavedAccountAsync(peer,deadline.Token).ConfigureAwait(false))
                                await LogoutAsync(peer,deadline.Token).ConfigureAwait(false);
                            return true;
                        }
                    }
                }
            }
            catch(Exception) { token.ThrowIfCancellationRequested(); return false; }
        }

        static string Home(CodexRegistration registration)
        {
            return Path.Combine(UsageRoot,registration.RegistrationId);
        }
        static string PinPath(string home) { return Path.Combine(home,"deskpet-usage-workspace.bin"); }

        static Guid ReadPin(string home,string registrationId)
        {
            byte[] bytes;
            try { bytes=File.ReadAllBytes(PinPath(home)); }
            catch(FileNotFoundException) { return Guid.Empty; }
            catch(DirectoryNotFoundException) { return Guid.Empty; }
            string pin=Encoding.UTF8.GetString(SecretProtection.Unprotect(bytes));
            string prefix=registrationId+"\n";
            Guid workspace;
            if(!pin.StartsWith(prefix,StringComparison.Ordinal) || !TryWorkspaceId(pin.Substring(prefix.Length),out workspace))
                throw new InvalidDataException();
            return workspace;
        }

        static void WritePin(string home,string registrationId,Guid workspace)
        {
            byte[] bytes=SecretProtection.Protect(Encoding.UTF8.GetBytes(registrationId+"\n"+workspace.ToString("D")));
            string temporary=Path.Combine(home,Guid.NewGuid().ToString("N")+".tmp");
            try
            {
                using(var file=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    file.Write(bytes,0,bytes.Length);
                    file.Flush(true);
                }
                AtomicFile.Commit(temporary,PinPath(home));
            }
            finally { if(File.Exists(temporary))File.Delete(temporary); }
        }

        static ProcessStartInfo Start(string executable,string home,Guid workspace,ConnectionSettings settings)
        {
            string workspaceOption=workspace==Guid.Empty?"":" -c "+WindowsCommandRunner.Quote("forced_chatgpt_workspace_id=\""+workspace.ToString("D")+"\"");
            var start=new ProcessStartInfo(executable,
                "app-server --listen stdio:// -c forced_login_method=chatgpt -c cli_auth_credentials_store=keyring"+workspaceOption)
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

        static Task<IDictionary<string,object>> AccountAsync(CodexRpcPeer peer,CancellationToken token,bool refreshToken=false)
        {
            return peer.CallAsync("account/read",new { refreshToken },token);
        }

        static Task<IDictionary<string,object>> LogoutAsync(CodexRpcPeer peer,CancellationToken token)
        {
            return peer.CallAsync("account/logout",new { },token);
        }

        static async Task<bool> HasSavedAccountAsync(CodexRpcPeer peer,CancellationToken token)
        {
            try { return CodexRpcPeer.Object(await AccountAsync(peer,token).ConfigureAwait(false),"account")!=null; }
            catch(ApiException error) { if(error.Code!="codex_rpc_rejected")throw; return true; }
        }

        static async Task<Guid> VerifyWorkspaceAsync(CodexRpcPeer peer,IDictionary<string,object> accountReply,string email,
            bool hasRegisteredWorkspace,Guid expected,CancellationToken token)
        {
            if(!SameAccount(CodexRpcPeer.Object(accountReply,"account"),email))return Guid.Empty;
            if(hasRegisteredWorkspace)return MatchesReportedWorkspace(accountReply,expected)?expected:Guid.Empty;

            IDictionary<string,object> sessions=null;
            if(!accountReply.ContainsKey("workspaceRouting"))
            {
                try { sessions=await peer.CallAsync("accountSession/list",new { refreshWorkspaceMetadata=false },token).ConfigureAwait(false); }
                catch(ApiException error) { if(error.Code!="codex_rpc_rejected")throw; }
            }
            Guid selected;
            return TryGetSelectedWorkspace(accountReply,sessions,email,out selected) && (expected==Guid.Empty || selected==expected)
                ?selected:Guid.Empty;
        }

        internal static bool TryGetSelectedWorkspace(IDictionary<string,object> accountReply,IDictionary<string,object> sessions,
            string email,out Guid workspace)
        {
            workspace=Guid.Empty;
            if(!SameAccount(CodexRpcPeer.Object(accountReply,"account"),email))return false;
            if(accountReply.ContainsKey("workspaceRouting"))
                return TryWorkspaceId(CodexRpcPeer.String(CodexRpcPeer.Object(accountReply,"workspaceRouting"),"chatgptAccountId"),out workspace);

            // Older account replies may omit routing. A selected workspace must belong to the active managed session.
            string sessionId=CodexRpcPeer.String(sessions,"activeSessionId");
            var entries=CodexRpcPeer.Value(sessions,"sessions") as object[];
            if(sessionId.Length==0 || entries==null)return false;
            var active=entries.OfType<IDictionary<string,object>>()
                .Where(entry=>Equals(CodexRpcPeer.Value(entry,"isActive"),true)).Take(2).ToArray();
            if(active.Length!=1 || CodexRpcPeer.String(active[0],"sessionId")!=sessionId ||
                !String.Equals(CodexRpcPeer.String(active[0],"email"),email,StringComparison.OrdinalIgnoreCase))return false;
            string userId=CodexRpcPeer.String(accountReply,"userId");
            if(userId.Length!=0 && CodexRpcPeer.String(active[0],"userId")!=userId)return false;
            return TryWorkspaceId(CodexRpcPeer.String(active[0],"selectedWorkspaceAccountId"),out workspace);
        }

        static bool TryWorkspaceId(string value,out Guid workspace)
        {
            return Guid.TryParse(value,out workspace) && workspace!=Guid.Empty;
        }

        internal static bool MatchesReportedWorkspace(IDictionary<string,object> accountReply,Guid workspaceId)
        {
            if(accountReply==null || workspaceId==Guid.Empty)return false;
            // Servers that omit workspace routing still enforce the forced workspace passed at startup.
            object value;
            if(!accountReply.TryGetValue("workspaceRouting",out value))return true;
            var routing=value as IDictionary<string,object>;
            Guid reported;
            return TryWorkspaceId(CodexRpcPeer.String(routing,"chatgptAccountId"),out reported) && reported==workspaceId;
        }

        internal static bool MatchesUsageWorkspace(IDictionary<string,object> payload,Guid workspace)
        {
            object value=CodexRpcPeer.Value(payload,"accountId");
            Guid reported;
            return workspace!=Guid.Empty && (value==null || (TryWorkspaceId(value as string,out reported) && workspace==reported));
        }

        static bool SameAccount(IDictionary<string,object> account,string email)
        {
            return CodexRpcPeer.String(account,"type")=="chatgpt" &&
                String.Equals(CodexRpcPeer.String(account,"email"),email,StringComparison.OrdinalIgnoreCase);
        }

        static async Task LoginAsync(CodexRpcPeer peer,Action<Uri> open,CancellationToken token)
        {
            var start=await peer.CallAsync("account/login/start",new { type="chatgpt" },token).ConfigureAwait(false);
            string id=CodexRpcPeer.String(start,"loginId");
            var completion=new TaskCompletionSource<IDictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            peer.Notification=(method,data)=>{
                if(method=="account/login/completed" && CodexRpcPeer.String(data,"loginId")==id)completion.TrySetResult(data);
            };
            ExceptionDispatchInfo failure=null;
            try
            {
                Uri uri;
                if (CodexRpcPeer.String(start,"type")!="chatgpt" || id.Length==0 ||
                    !Uri.TryCreate(CodexRpcPeer.String(start,"authUrl"),UriKind.Absolute,out uri) ||
                    uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 || uri.Host!="auth.openai.com")
                    throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                token.ThrowIfCancellationRequested();
                open(uri);
                using (token.Register(()=>completion.TrySetCanceled()))
                {
                    if(await Task.WhenAny(completion.Task,peer.Closed).ConfigureAwait(false)!=completion.Task)
                        throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                    var result=await completion.Task.ConfigureAwait(false);
                    if (!Equals(CodexRpcPeer.Value(result,"success"),true))
                        throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                }
            }
            catch(Exception error) { failure=ExceptionDispatchInfo.Capture(error); }
            finally { peer.Notification=null; }
            if(id.Length!=0 && completion.Task.Status!=TaskStatus.RanToCompletion)
                await CleanupAsync(peer,"account/login/cancel",new { loginId=id },TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            if(failure!=null)failure.Throw();
        }

        static async Task CleanupAsync(CodexRpcPeer peer,string method,object parameters,TimeSpan timeout)
        {
            using(var cleanup=new CancellationTokenSource(timeout))
            {
                try { await peer.CallAsync(method,parameters,cleanup.Token).ConfigureAwait(false); }
                catch(ApiException) { }
                catch(IOException) { }
                catch(OperationCanceledException) { }
            }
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

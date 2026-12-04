using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class AuthorizationAccount
    {
        internal string Id, ProviderId, Label, Plan, AvatarUrl;
        internal bool SignedIn, CanVerifyCodexWorkspace, PlanAllowed = true;
    }

    internal sealed class AuthorizationUsageRow
    {
        internal string Label, Amount;
        internal double? RemainingPercent;
        internal DateTimeOffset? ResetsAt;
    }

    internal sealed class AuthorizationUsage
    {
        internal AuthorizationUsageRow[] Rows = new AuthorizationUsageRow[0];
        internal int? ResetCards;
        internal DateTimeOffset? ResetCardExpiry, RefreshedAt;
        internal string StatusKey, Plan;
        internal bool Stale;
        internal string Status { get { return String.IsNullOrEmpty(StatusKey) ? "" : AuthorizationAccounts.Text(StatusKey); } }
        internal AuthorizationUsage Failure(string key)
        {
            return new AuthorizationUsage { Rows=Rows, ResetCards=ResetCards, ResetCardExpiry=ResetCardExpiry,
                RefreshedAt=RefreshedAt, Plan=Plan, StatusKey=key, Stale=RefreshedAt.HasValue };
        }
    }

    internal sealed class AuthorizationLocalRecord
    {
        public string Id, Protocol, Label, Plan, Identity, AccessToken, RefreshToken, RuntimeProfileId, AvatarUrl;
        public long ExpiresAt;
    }

    internal sealed class AuthorizationDevicePrompt
    {
        internal readonly string Protocol, Code;
        internal readonly Uri VerificationUri;

        internal AuthorizationDevicePrompt(string protocol,string code,Uri verificationUri)
        { Protocol=protocol;Code=code;VerificationUri=verificationUri; }

        internal string Label()
        {
            return Protocol=="grok-cli"?TextResources.Format("authorizationCenter.providerDeviceCode","xAI",Code):
                TextResources.Format("authorizationCenter.deviceCode",Code);
        }
    }

    internal sealed class AuthorizationAccounts
    {
        internal static readonly AuthorizationAccounts Default = new AuthorizationAccounts();
        internal static readonly string[] Protocols = { "codex-oauth", "copilot-cli", DeepSeekHarnessAuth.Protocol, "antigravity-cli", "grok-cli" };
        internal static readonly string StorageDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DafeiyuDeskPet", "subscription-accounts");
        readonly object gate = new object();
        readonly Dictionary<string, AuthorizationUsage> usage = new Dictionary<string, AuthorizationUsage>();
        readonly Dictionary<string, Task<AuthorizationUsage>> refreshing = new Dictionary<string, Task<AuthorizationUsage>>();
        readonly SemaphoreSlim changes = new SemaphoreSlim(1, 1);
        internal event Action Changed;
        internal event Action DeviceCodeChanged;
        internal AuthorizationDevicePrompt DevicePrompt { get; private set; }
        internal string DeviceCode { get { var prompt=DevicePrompt;return prompt==null?null:prompt.Code; } }
        internal void SetDeviceCode(string code,string protocol="copilot-cli",Uri verificationUri=null)
        {
            DevicePrompt=String.IsNullOrEmpty(code)?null:new AuthorizationDevicePrompt(protocol,code,verificationUri);
            var changed=DeviceCodeChanged;
            if(changed!=null)changed();
        }

        internal static string Text(string key)
        {
            switch(key)
            {
                case "title": return TextResources.Get("authorizationCenter.title");
                case "description": return TextResources.Get("authorizationCenter.description");
                case "refreshAll": return TextResources.Get("authorizationCenter.refreshAll");
                case "refresh": return TextResources.Get("authorizationCenter.refresh");
                case "addAccount": return TextResources.Get("authorizationCenter.addAccount");
                case "reauthorize": return TextResources.Get("authorizationCenter.reauthorize");
                case "disconnect": return TextResources.Get("authorizationCenter.disconnect");
                case "openOfficial": return TextResources.Get("authorizationCenter.openOfficial");
                case "connectCodexUsage": return TextResources.Get("authorizationCenter.connectCodexUsage");
                case "signedIn": return TextResources.Get("authorizationCenter.signedIn");
                case "signedOut": return TextResources.Get("authorizationCenter.signedOut");
                case "noAccounts": return TextResources.Get("authorizationCenter.noAccounts");
                case "activeAccount": return TextResources.Get("authorizationCenter.activeAccount");
                case "activeAntigravityProfile": return TextResources.Get("authorizationCenter.activeAntigravityProfile");
                case "staleData": return TextResources.Get("authorizationCenter.staleData");
                case "notBound": return TextResources.Get("authorizationCenter.notBound");
                case "chooseAccount": return TextResources.Get("authorizationCenter.chooseAccount");
                case "manageAccounts": return TextResources.Get("authorizationCenter.manageAccounts");
                case "signInProgress": return TextResources.Get("authorizationCenter.signInProgress");
                case "cancelSignIn": return TextResources.Get("authorizationCenter.cancelSignIn");
                case "unknownUsage": return TextResources.Get("authorizationCenter.unknownUsage");
                case "working": return TextResources.Get("authorizationCenter.working");
                case "noEntitlement": return TextResources.Get("authorizationCenter.noEntitlement");
                case "refreshFailed": return TextResources.Get("authorizationCenter.refreshFailed");
                case "differentAccount": return TextResources.Get("authorizationCenter.differentAccount");
                case "usageIdentityUnavailable": return TextResources.Get("authorizationCenter.usageIdentityUnavailable");
                case "usageConnectionNeeded": return TextResources.Get("authorizationCenter.usageConnectionNeeded");
                case "codexRuntimeNeeded": return TextResources.Get("authorizationCenter.codexRuntimeNeeded");
                case "resetCardsUnavailable": return TextResources.Get("authorizationCenter.resetCardsUnavailable");
                case "runtimeHelp": return TextResources.Get("authorizationCenter.runtimeHelp");
                case "bind": return TextResources.Get("authorizationCenter.bind");
                case "runtime": return TextResources.Get("authorizationCenter.runtime");
                case "copilotRuntime": return TextResources.Get("authorizationCenter.copilotRuntime");
                case "copilotClientMissing": return TextResources.Get("authorizationCenter.copilotClientMissing");
                case "copilotRuntimeMissing": return TextResources.Get("authorizationCenter.copilotRuntimeMissing");
                case "copilotQuota.chat": return TextResources.Get("authorizationCenter.copilotQuota.chat");
                case "copilotQuota.completions": return TextResources.Get("authorizationCenter.copilotQuota.completions");
                case "copilotQuota.premiumInteractions": return TextResources.Get("authorizationCenter.copilotQuota.premiumInteractions");
                default: throw new ArgumentException("key");
            }
        }
        internal static string Name(string protocol)
        {
            var preset = ServicePresets.Subscriptions().FirstOrDefault(item => item.Protocol == protocol);
            return preset == null ? "" : preset.Name;
        }
        internal static string OfficialLabel(string protocol)
        {
            return protocol=="codex-oauth" || protocol==DeepSeekHarnessAuth.Protocol?TextResources.Get("codexOAuth.usage"):Text("openOfficial");
        }
        internal static Uri Help(string protocol)
        {
            switch (protocol)
            {
                case "codex-oauth": return new Uri("https://chatgpt.com/codex/settings/usage");
                case "copilot-cli": return new Uri("https://github.com/settings/billing/usage");
                case DeepSeekHarnessAuth.Protocol: return new Uri("https://platform.deepseek.com/usage");
                case "antigravity-cli": return new Uri("https://antigravity.google/docs/cli/commands/usage/");
                case "grok-cli": return new Uri("https://github.com/xai-org/grok-build/blob/main/crates/codegen/xai-grok-pager/docs/user-guide/02-authentication.md");
                default: throw new ArgumentException("protocol");
            }
        }
        internal static TextProviderSettings DefaultProvider(string protocol)
        {
            var preset = ServicePresets.Subscriptions().Single(item => item.Protocol == protocol);
            return new TextProviderSettings { Id="deskpet-subscription-" + preset.Id, Name=preset.Name, BrandId=preset.BrandId,
                Connection=new ConnectionSettings { Protocol=protocol, BaseUrl=preset.Url } };
        }
        internal static string Owner(TextProviderSettings provider)
        {
            return String.IsNullOrEmpty(provider.Connection.AuthorizationProviderId) ? provider.Id : provider.Connection.AuthorizationProviderId;
        }
        internal static void Bind(TextProviderSettings provider, AuthorizationAccount account)
        {
            provider.Connection.AuthorizationProviderId=account==null ? null : account.ProviderId;
            provider.Connection.OAuthRegistrationId=account==null ? null : account.Id;
        }
        internal AuthorizationAccount[] Accounts(TextProviderSettings provider)
        {
            string protocol = provider.Connection.Protocol;
            if (CodexOAuth.IsCodex(provider.Connection))
            {
                return CodexOAuth.Default.AllAccounts().Select(record => {
                    var entry=new CodexAccountChoice(record);
                    return new AuthorizationAccount { Id=entry.RegistrationId, ProviderId=record.ProviderId, Label=entry.Label,
                        SignedIn=entry.SignedIn, PlanAllowed=entry.PlanAllowed,
                        CanVerifyCodexWorkspace=CodexUsageConnection.HasVerifiableIdentity(record),
                        AvatarUrl=entry.SignedIn?CodexOAuth.RegisteredPicture(record):null };
                }).ToArray();
            }
            return ReadExternal(protocol).Select(record => new AuthorizationAccount {
                Id=record.Id, ProviderId=DefaultProvider(protocol).Id,
                Label=protocol=="antigravity-cli"?Text("activeAntigravityProfile"):record.Label,
                Plan=record.Plan, SignedIn=true,
                AvatarUrl=protocol=="copilot-cli"?AuthorizationAvatar.GitHubProfile(record.Identity,record.AvatarUrl):record.AvatarUrl
            }).ToArray();
        }
        internal async Task<AuthorizationAccount> LoginAsync(TextProviderSettings provider, bool add, Action<Uri> open, CancellationToken token,
            Func<string,Task> copyDeviceCode=null)
        {
            await changes.WaitAsync(token).ConfigureAwait(false);
            AuthorizationAccount result;
            try
            {
                string protocol = provider.Connection.Protocol;
                var selected = provider.Copy();
                if (CodexOAuth.IsCodex(selected.Connection))
                {
                    if (add || String.IsNullOrEmpty(selected.Connection.OAuthRegistrationId)) selected.Id=DefaultProvider(protocol).Id;
                    else selected.Id=Owner(selected);
                    var entry = await CodexOAuth.Default.LoginAsync(selected, add, open, token).ConfigureAwait(false);
                    result = new AuthorizationAccount { Id=entry.RegistrationId, ProviderId=selected.Id, Label=entry.Label,
                        SignedIn=entry.SignedIn, PlanAllowed=entry.PlanAllowed };
                }
                else
                {
                    var old = add ? null : FindExternal(protocol, selected.Connection.OAuthRegistrationId);
                    AuthorizationLocalRecord record;
                    if (protocol == "copilot-cli")
                        record=await AuthorizationCopilot.Default.LoginAsync(selected.Connection, open, token, copyDeviceCode).ConfigureAwait(false);
                    else if (protocol == DeepSeekHarnessAuth.Protocol)
                    {
                        record=await DeepSeekHarnessAuth.Default.LoginAsync(selected.Connection,open,token).ConfigureAwait(false);
                        if(old!=null && !String.IsNullOrEmpty(old.Identity) && old.Identity!=record.Identity)
                        {
                            await DeepSeekHarnessAuth.Default.DisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                            throw new ApiException(Text("differentAccount"));
                        }
                    }
                    else
                    {
                        var fresh=await LoginRuntimeAsync(selected.Connection,old,token,async (code,page)=>{
                            token.ThrowIfCancellationRequested();
                            SetDeviceCode(code,"grok-cli",page);
                            if(copyDeviceCode!=null)
                            {
                                try { await copyDeviceCode(code).ConfigureAwait(false); }
                                catch(Exception) { } // The code and official verification link remain available.
                            }
                        }).ConfigureAwait(false);
                        string id=fresh.Item1;
                        var runtime=fresh.Item2;
                        record = new AuthorizationLocalRecord { Id=id, Label=String.IsNullOrWhiteSpace(runtime.Label) ? Name(protocol) : runtime.Label,
                            Plan=runtime.Plan, Identity=runtime.Identity,RuntimeProfileId=fresh.Item3,AvatarUrl=runtime.AvatarUrl };
                    }
                    if (old!=null && !String.IsNullOrEmpty(old.Identity) && old.Identity!=record.Identity)
                        throw new ApiException(Text("differentAccount"));
                    record.Protocol=protocol;
                    Exception saveError=null;
                    try
                    {
                        if(protocol==DeepSeekHarnessAuth.Protocol)token.ThrowIfCancellationRequested();
                        Save(record);
                    }
                    catch(Exception error) { saveError=error; }
                    if(saveError!=null)
                    {
                        bool storageFailure=saveError is IOException || saveError is UnauthorizedAccessException ||
                            saveError is System.Security.Cryptography.CryptographicException;
                        if(protocol==DeepSeekHarnessAuth.Protocol)
                        {
                            await DeepSeekHarnessAuth.Default.DisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                            if(storageFailure)throw new ApiException(TextResources.Get("codexOAuth.errorStorage"));
                        }
                        if(protocol=="copilot-cli" && storageFailure)throw AuthorizationCopilot.SignInFailure("storage","storage");
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(saveError).Throw();
                    }
                    if (old!=null && protocol=="grok-cli")
                    {
                        try { await SubscriptionCli.LogoutAsync(CliConnection(selected.Connection,RuntimeProfile(old)),token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                        catch (ApiException) { }
                    }
                    result = new AuthorizationAccount { Id=record.Id, ProviderId=DefaultProvider(protocol).Id, Label=record.Label, Plan=record.Plan, SignedIn=true };
                }
            }
            finally
            {
                var prompt=DevicePrompt;
                if(prompt!=null && prompt.Protocol=="grok-cli")SetDeviceCode(null);
                changes.Release();
            }
            Invalidate(result.ProviderId, result.Id);
            var refreshProvider=provider.Copy();
            Bind(refreshProvider,result);
            RefreshAfterLogin(refreshProvider,result.Id);
            return result;
        }
        static async Task<Tuple<string,SubscriptionCli.Account,string>> LoginRuntimeAsync(ConnectionSettings settings,AuthorizationLocalRecord old,CancellationToken token,
            Func<string,Uri,Task> showDevice)
        {
            bool grok=settings.Protocol=="grok-cli";
            string profile=grok?Guid.NewGuid().ToString("N"):"antigravity";
            var isolated=CliConnection(settings,profile);
            var runtime=await SubscriptionCli.LoginAsync(isolated,token,grok?showDevice:null).ConfigureAwait(false);
            if (runtime.Status!=SubscriptionCli.AccountStatus.SignedIn)throw new ApiException(Text("signedOut"));
            if (old!=null && !String.IsNullOrEmpty(old.Identity) && old.Identity!=runtime.Identity)
            {
                if(grok)await SubscriptionCli.LogoutAsync(isolated,token).ConfigureAwait(false);
                throw new ApiException(Text("differentAccount"));
            }
            return Tuple.Create(old==null?profile:old.Id,runtime,profile);
        }
        async void RefreshAfterLogin(TextProviderSettings provider,string id)
        {
            try { await RefreshAsync(provider,id,CancellationToken.None,false).ConfigureAwait(false); }
            catch (ApiException) { }
            catch (IOException) { }
        }
        internal async Task DisconnectAsync(TextProviderSettings provider, string accountId, CancellationToken token)
        {
            var selected = SelectAccount(provider, accountId);
            string protocol=provider.Connection.Protocol;
            bool confirmedDisconnect=true;
            await changes.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (CodexOAuth.IsCodex(selected.Connection))
                {
                    selected.Id=Owner(selected);
                    var registration=CodexOAuth.Default.Registration(selected,accountId);
                    confirmedDisconnect=await CodexUsageConnection.DetachAsync(registration,selected.Connection,token).ConfigureAwait(false);
                    confirmedDisconnect=await CodexOAuth.Default.DisconnectAsync(selected,token).ConfigureAwait(false)&&confirmedDisconnect;
                }
                else
                {
                    var record=FindExternal(protocol,accountId);
                    if (record==null) return;
                    if (protocol=="copilot-cli")
                        await AuthorizationCopilot.Default.DetachAsync(()=>File.Delete(RecordPath(protocol,accountId)),token).ConfigureAwait(false);
                    else if (protocol==DeepSeekHarnessAuth.Protocol)
                    {
                        token.ThrowIfCancellationRequested();
                        File.Delete(RecordPath(protocol,accountId));
                        await DeepSeekHarnessAuth.Default.DisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                    }
                    else
                    {
                        await SubscriptionCli.LogoutAsync(CliConnection(selected.Connection,RuntimeProfile(record)),token).ConfigureAwait(false);
                        File.Delete(RecordPath(protocol,accountId));
                    }
                }
            }
            finally { changes.Release(); }
            Invalidate(Owner(selected),accountId);
            if(!confirmedDisconnect)throw new ApiException(CodexOAuth.Text("localOnly"));
        }
        internal AuthorizationUsage Usage(TextProviderSettings provider, string accountId)
        {
            string key = UsageKey(ResolveOwner(provider,accountId),accountId);
            lock (gate) { AuthorizationUsage entry; return usage.TryGetValue(key,out entry) ? entry : new AuthorizationUsage(); }
        }
        internal Task<AuthorizationUsage> RefreshAsync(TextProviderSettings provider, string accountId, CancellationToken token,bool manualRefresh=false)
        {
            return Refresh(SelectAccount(provider,accountId),null,token,manualRefresh);
        }
        internal Task<AuthorizationUsage> ConnectCodexUsageAsync(TextProviderSettings provider,string accountId,Action<Uri> open,CancellationToken token)
        {
            return Refresh(SelectAccount(provider,accountId),open,token,true);
        }
        Task<AuthorizationUsage> Refresh(TextProviderSettings selected, Action<Uri> open, CancellationToken token, bool manualRefresh)
        {
            token.ThrowIfCancellationRequested();
            string accountId=selected.Connection.OAuthRegistrationId;
            string key=UsageKey(Owner(selected),accountId);
            lock (gate)
            {
                Task<AuthorizationUsage> pending;
                if (refreshing.TryGetValue(key,out pending) && open==null) return pending;
                AuthorizationUsage previous;
                usage.TryGetValue(key,out previous);
                var completion = new TaskCompletionSource<AuthorizationUsage>(TaskCreationOptions.RunContinuationsAsynchronously);
                refreshing[key]=completion.Task;
                Task.Run(async () =>
                {
                    AuthorizationUsage result;
                    try
                    {
                        if(pending!=null)
                        {
                            var last=await pending.ConfigureAwait(false);
                            if(last.RefreshedAt.HasValue)previous=last;
                        }
                        token.ThrowIfCancellationRequested();
                        result=await ReadUsageAsync(selected,open,token,manualRefresh).ConfigureAwait(false);
                        if (result.StatusKey=="refreshFailed") result=(previous??new AuthorizationUsage()).Failure(result.StatusKey);
                        else if (result.Rows.Length!=0||result.ResetCards.HasValue) result.RefreshedAt=DateTimeOffset.UtcNow;
                    }
                    catch (OperationCanceledException) { result=token.IsCancellationRequested?previous??new AuthorizationUsage():
                        (previous??new AuthorizationUsage()).Failure("refreshFailed"); }
                    catch (Exception) { result=(previous??new AuthorizationUsage()).Failure("refreshFailed"); }
                    bool current;
                    lock (gate)
                    {
                        Task<AuthorizationUsage> active;
                        current=refreshing.TryGetValue(key,out active)&&ReferenceEquals(active,completion.Task);
                        if (current) { refreshing.Remove(key); usage[key]=result; }
                    }
                    completion.TrySetResult(result);
                    if(current) NotifyChanged();
                });
                return completion.Task;
            }
        }
        async Task<AuthorizationUsage> ReadUsageAsync(TextProviderSettings selected, Action<Uri> open, CancellationToken token,bool manualRefresh)
        {
            string protocol=selected.Connection.Protocol, id=selected.Connection.OAuthRegistrationId;
            if (CodexOAuth.IsCodex(selected.Connection))
                return await CodexUsageConnection.ReadAsync(CodexOAuth.Default.Registration(selected,id),selected.Connection,open,token).ConfigureAwait(false);
            var record=FindExternal(protocol,id);
            if(record==null) return new AuthorizationUsage { StatusKey="signedOut" };
            if(protocol=="copilot-cli")
                return await AuthorizationCopilot.Default.UsageAsync(selected.Connection,record,token).ConfigureAwait(false);
            if(protocol==DeepSeekHarnessAuth.Protocol)
                return await DeepSeekHarnessAuth.Default.UsageAsync(selected.Connection,record,token).ConfigureAwait(false);
            var result=await SubscriptionCli.ReadAccountAsync(CliConnection(selected.Connection,RuntimeProfile(record)),token,manualRefresh).ConfigureAwait(false);
            if (result.Status==SubscriptionCli.AccountStatus.SignedOut) return new AuthorizationUsage { StatusKey="signedOut" };
            if (!String.IsNullOrEmpty(record.Identity) && result.Identity!=record.Identity) return new AuthorizationUsage { StatusKey="differentAccount" };
            return new AuthorizationUsage { Plan=result.Plan, StatusKey=SubscriptionCliStatus(result), Rows=result.Quota.Select(row=>
                new AuthorizationUsageRow { Label=row.Label, RemainingPercent=row.RemainingPercent, ResetsAt=row.ResetAt }).ToArray() };
        }
        static string SubscriptionCliStatus(SubscriptionCli.Account account)
        {
            switch (account.QuotaStatus.ToString())
            {
                case "Available": return null;
                case "NoEntitlement": return "noEntitlement";
                case "Unavailable": return "refreshFailed";
                default: return "unknownUsage";
            }
        }
        static ConnectionSettings CliConnection(ConnectionSettings connection,string id)
        {
            var copy=connection.Copy();
            if (connection.Protocol=="grok-cli") copy.AccountProviderId=id;
            return copy;
        }
        internal ConnectionSettings RuntimeConnection(ConnectionSettings connection)
        {
            if (String.IsNullOrEmpty(connection.OAuthRegistrationId))
            {
                if(!String.IsNullOrEmpty(connection.AuthorizationProviderId))throw new ApiException(Text("signedOut"));
                return connection;
            }
            var account=FindExternal(connection.Protocol,connection.OAuthRegistrationId);
            if (account==null) throw new ApiException(Text("signedOut"));
            return CliConnection(connection,RuntimeProfile(account));
        }
        internal static string ExpectedRuntimeIdentity(ConnectionSettings connection)
        {
            var account=FindExternal(connection.Protocol,connection.OAuthRegistrationId);
            return account==null?null:account.Identity;
        }
        static string RuntimeProfile(AuthorizationLocalRecord account)
        {
            return String.IsNullOrEmpty(account.RuntimeProfileId)?account.Id:account.RuntimeProfileId;
        }
        TextProviderSettings SelectAccount(TextProviderSettings provider,string accountId)
        {
            var selected=provider.Copy();
            selected.Connection.AuthorizationProviderId=ResolveOwner(provider,accountId);
            selected.Connection.OAuthRegistrationId=accountId;
            return selected;
        }
        string ResolveOwner(TextProviderSettings provider,string accountId)
        {
            if (provider.Connection.OAuthRegistrationId==accountId && !String.IsNullOrEmpty(provider.Connection.AuthorizationProviderId)) return Owner(provider);
            var match=Accounts(provider).FirstOrDefault(account=>account.Id==accountId);
            return match==null?Owner(provider):match.ProviderId;
        }
        static string UsageKey(string owner,string id) { return owner+"\n"+id; }
        void Invalidate(string owner,string id)
        {
            string key=UsageKey(owner,id);
            lock (gate) { refreshing.Remove(key); usage.Remove(key); }
            NotifyChanged();
        }
        void NotifyChanged() { var changed=Changed; if(changed!=null) changed(); }
        internal void BindingChanged() { NotifyChanged(); }

        static string RecordPath(string protocol,string id)
        {
            if (!Protocols.Contains(protocol) || String.IsNullOrEmpty(id)) throw new ArgumentException("account");
            return Path.Combine(StorageDirectory,protocol,CodexOAuthStore.Digest(id)+".bin");
        }
        static AuthorizationLocalRecord[] ReadExternal(string protocol)
        {
            string directory=Path.GetDirectoryName(RecordPath(protocol,"lookup"));
            if (!Directory.Exists(directory)) return new AuthorizationLocalRecord[0];
            return Directory.GetFiles(directory,"*.bin").Select(Read).Where(record=>record.Protocol==protocol).ToArray();
        }
        internal static AuthorizationLocalRecord FindExternal(string protocol,string id)
        {
            if (String.IsNullOrEmpty(id)) return null;
            string path=RecordPath(protocol,id);
            return File.Exists(path)?Read(path):null;
        }

        internal static AuthorizationLocalRecord RequireDeepSeekAccount(ConnectionSettings settings)
        {
            var record=FindExternal(DeepSeekHarnessAuth.Protocol,settings.OAuthRegistrationId);
            if(record==null || String.IsNullOrEmpty(record.AccessToken))throw new ApiException(Text("signedOut"));
            return record;
        }
        static AuthorizationLocalRecord Read(string path)
        {
            byte[] clear=SecretProtection.Unprotect(File.ReadAllBytes(path));
            try
            {
                var record=new JavaScriptSerializer().Deserialize<AuthorizationLocalRecord>(Encoding.UTF8.GetString(clear));
                if (record==null || RecordPath(record.Protocol,record.Id)!=path) throw new InvalidDataException();
                return record;
            }
            finally { Array.Clear(clear,0,clear.Length); }
        }
        internal static void Save(AuthorizationLocalRecord record)
        {
            string path=RecordPath(record.Protocol,record.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            byte[] clear=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(record));
            try { File.WriteAllBytes(temporary,SecretProtection.Protect(clear)); AtomicFile.Commit(temporary,path); }
            finally { Array.Clear(clear,0,clear.Length); if(File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}

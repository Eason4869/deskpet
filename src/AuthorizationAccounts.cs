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
        internal bool SignedIn, CanConnectCodexUsage, PlanAllowed = true;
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
        internal string StatusKey, Plan, CodexUsageWorkspace, ProfileAvatarUrl;
        internal bool Stale, ProfileRead;
        internal string Status { get { return String.IsNullOrEmpty(StatusKey) ? "" : AuthorizationAccounts.Text(StatusKey); } }
        internal AuthorizationUsage Failure(string key)
        {
            return new AuthorizationUsage { Rows=Rows, ResetCards=ResetCards, ResetCardExpiry=ResetCardExpiry,
                RefreshedAt=RefreshedAt, Plan=Plan, CodexUsageWorkspace=CodexUsageWorkspace, StatusKey=key, Stale=RefreshedAt.HasValue };
        }
        internal AuthorizationUsage CompleteRefresh(AuthorizationUsage previous)
        {
            if(StatusKey=="refreshFailed")return (previous??new AuthorizationUsage()).Failure(StatusKey);
            if(Rows.Length!=0 || ResetCards.HasValue)RefreshedAt=DateTimeOffset.UtcNow;
            return this;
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
            return Protocol=="grok-cli" || Protocol==XaiDeviceOAuth.Protocol?TextResources.Format("authorizationCenter.providerDeviceCode","xAI",Code):
                TextResources.Format("authorizationCenter.deviceCode",Code);
        }
    }

    internal sealed class AuthorizationAccounts
    {
        internal static readonly string[] Protocols = { "codex-oauth", "copilot-cli", DeepSeekHarnessAuth.Protocol, "antigravity-cli", XaiDeviceOAuth.Protocol, "grok-cli" };
#if INDEPENDENT_PREVIEW
        internal static readonly string StorageDirectory=Path.Combine(Program.PreviewDataDirectory,"subscription-accounts");
#else
        internal static readonly string StorageDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "DafeiyuDeskPet", "subscription-accounts");
#endif
        internal static readonly AuthorizationAccounts Default = new AuthorizationAccounts(StorageDirectory, DeepSeekHarnessAuth.Default);
        readonly string storageDirectory;
        readonly DeepSeekHarnessAuth harnessAuth;
        readonly object gate = new object();
        readonly Dictionary<string, AuthorizationUsage> usage = new Dictionary<string, AuthorizationUsage>();
        readonly Dictionary<string, Task<AuthorizationUsage>> refreshing = new Dictionary<string, Task<AuthorizationUsage>>();
        readonly SemaphoreSlim changes = new SemaphoreSlim(1, 1);
        readonly SemaphoreSlim xaiChanges = new SemaphoreSlim(1, 1);
        internal event Action Changed;
        internal event Action DeviceCodeChanged;
        internal AuthorizationDevicePrompt DevicePrompt { get; private set; }
        internal string DeviceCode { get { var prompt=DevicePrompt;return prompt==null?null:prompt.Code; } }
        internal AuthorizationAccounts(string storageDirectory,DeepSeekHarnessAuth harnessAuth)
        {
            this.storageDirectory=storageDirectory;
            this.harnessAuth=harnessAuth;
        }
        internal void SetDeviceCode(string code,string protocol="copilot-cli",Uri verificationUri=null)
        {
            DevicePrompt=String.IsNullOrEmpty(code)?null:new AuthorizationDevicePrompt(protocol,code,verificationUri);
            var changed=DeviceCodeChanged;
            if(changed!=null)changed();
        }

        internal static string BetaTooltip() { return TextResources.Get("authorizationCenter.betaTooltip"); }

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
                case XaiDeviceOAuth.Protocol: return new Uri("https://docs.x.ai/");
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
            provider.Connection.SubscriptionAccountDisconnected=false;
        }
        internal static AuthorizationAccount OnlyEligibleAccount(IEnumerable<AuthorizationAccount> accounts)
        {
            var eligible=accounts.Where(account=>account.SignedIn && account.PlanAllowed).Take(2).ToArray();
            return eligible.Length==1 ? eligible[0] : null;
        }
        internal static bool TryBindUnassigned(TextProviderSettings provider,string protocol,AuthorizationAccount account,bool authorized=false)
        {
            if(account==null || !account.SignedIn || !account.PlanAllowed || !NeedsAccount(provider,protocol,authorized))return false;
            Bind(provider,account);
            return true;
        }
        internal static bool NeedsAccount(TextProviderSettings provider,string protocol,bool authorized=false)
        {
            return provider.Connection.Protocol==protocol && String.IsNullOrEmpty(provider.Connection.OAuthRegistrationId) &&
                (authorized || !provider.Connection.SubscriptionAccountDisconnected);
        }
        internal static bool IsBound(TextProviderSettings provider,AuthorizationAccount account)
        {
            return IsBound(provider.Connection,provider.Id,account);
        }
        static bool IsBound(ConnectionSettings connection,string providerId,AuthorizationAccount account)
        {
            if(connection==null || connection.OAuthRegistrationId!=account.Id)return false;
            string owner=connection.AuthorizationProviderId;
            if(String.IsNullOrEmpty(owner))owner=connection.AccountProviderId;
            return (String.IsNullOrEmpty(owner)?providerId:owner)==account.ProviderId;
        }
        internal static bool RemoveBinding(TextProviderSettings provider,string protocol,AuthorizationAccount account)
        {
            if(provider.Connection.Protocol!=protocol || !IsBound(provider,account))return false;
            ClearBinding(provider);
            return true;
        }
        internal static void ClearBinding(TextProviderSettings provider)
        {
            ClearBinding(provider.Connection);
        }
        static void ClearBinding(ConnectionSettings connection)
        {
            connection.AuthorizationProviderId=null;
            connection.OAuthRegistrationId=null;
            connection.SubscriptionAccountDisconnected=true;
        }
        internal static bool RemoveBindings(PetSettings settings,string protocol,AuthorizationAccount account)
        {
            var owners=new HashSet<string>(settings.TextProviders.Where(provider=>provider.Connection.Protocol==protocol && IsBound(provider,account)).Select(provider=>provider.Id));
            bool changed=false;
            Action<ConnectionSettings,string> remove=(connection,id)=>{
                if(IsBound(connection,id,account) && (connection.Protocol==protocol || owners.Contains(connection.AccountProviderId))){
                    ClearBinding(connection);
                    changed=true;
                }
            };
            foreach(var provider in settings.TextProviders)remove(provider.Connection,provider.Id);
            remove(settings.Text,settings.ActiveTextProviderId);
            foreach(var group in settings.AudioProviders.Values)
                if(group!=null && group.Providers!=null)
                    foreach(var provider in group.Providers)remove(provider.Connection,provider.Id);
            ServiceProviderSettings active;
            remove(settings.Transcription,settings.AudioProviders.TryGetValue("asr",out active) && active!=null?active.ActiveProviderId:null);
            remove(settings.Speech,settings.AudioProviders.TryGetValue("speech",out active) && active!=null?active.ActiveProviderId:null);
            remove(settings.Live,settings.AudioProviders.TryGetValue("live",out active) && active!=null?active.ActiveProviderId:null);
            foreach(var provider in settings.ImageProviders)remove(provider.Connection,provider.Id);
            return changed;
        }
        internal static bool HasBindingOutsideRemoval(PetSettings settings,string protocol,AuthorizationAccount account,ISet<string> removedProviders)
        {
            Func<ConnectionSettings,string,bool,bool> keepsBinding=(connection,id,hasModel)=>{
                if(!IsBound(connection,id,account))return false;
                string sharedId=connection.AccountProviderId;
                if(connection.Protocol!=protocol && String.IsNullOrEmpty(sharedId))return false;
                return hasModel || !removedProviders.Contains(String.IsNullOrEmpty(sharedId)?id:sharedId);
            };
            if(settings.TextProviders.Any(provider=>keepsBinding(provider.Connection,provider.Id,provider.Models.Count>0)))return true;
            foreach(var group in new[]{new{Kind="asr",Connection=settings.Transcription},new{Kind="speech",Connection=settings.Speech},new{Kind="live",Connection=settings.Live}}){
                ServiceProviderSettings providers;
                if(settings.AudioProviders.TryGetValue(group.Kind,out providers) && providers!=null && providers.Providers!=null){
                    if(providers.Providers.Any(provider=>keepsBinding(provider.Connection,provider.Id,provider.Models.Count>0)))return true;
                    if(providers.Providers.Any(provider=>provider.Id==providers.ActiveProviderId))continue;
                }
                if(keepsBinding(group.Connection,null,group.Connection!=null && !String.IsNullOrWhiteSpace(group.Connection.Model)))return true;
            }
            return settings.ImageProviders.Any(provider=>keepsBinding(provider.Connection,provider.Id,!String.IsNullOrWhiteSpace(provider.Connection.Model)));
        }
        internal static string LocalDisconnectNotice(string protocol)
        {
            if(protocol==DeepSeekHarnessAuth.Protocol)return TextResources.Get("authorizationCenter.deepseekLocalDisconnect");
            if(protocol=="antigravity-cli")return TextResources.Get("authorizationCenter.antigravityLocalDisconnect");
            return protocol==XaiDeviceOAuth.Protocol?TextResources.Get("authorizationCenter.xaiLocalDisconnect"):CodexOAuth.Text("localOnly");
        }
        internal static bool SameBinding(ConnectionSettings first,ConnectionSettings second)
        {
            return first.AuthorizationProviderId==second.AuthorizationProviderId && first.OAuthRegistrationId==second.OAuthRegistrationId &&
                first.SubscriptionAccountDisconnected==second.SubscriptionAccountDisconnected;
        }
        internal static void CopyBinding(ConnectionSettings destination,ConnectionSettings source)
        {
            destination.AuthorizationProviderId=source.AuthorizationProviderId;
            destination.OAuthRegistrationId=source.OAuthRegistrationId;
            destination.SubscriptionAccountDisconnected=source.SubscriptionAccountDisconnected;
        }
        internal AuthorizationAccount[] Accounts(TextProviderSettings provider)
        {
            bool unreadable;
            return Accounts(provider,out unreadable);
        }
        internal AuthorizationAccount[] Accounts(TextProviderSettings provider,out bool unreadable)
        {
            unreadable=false;
            string protocol = provider.Connection.Protocol;
            if (CodexOAuth.IsCodex(provider.Connection))
            {
                return CodexOAuth.Default.AllAccounts().Select(record => {
                    var entry=new CodexAccountChoice(record);
                    return new AuthorizationAccount { Id=entry.RegistrationId, ProviderId=record.ProviderId, Label=entry.Label,
                        SignedIn=entry.SignedIn, PlanAllowed=entry.PlanAllowed,
                        CanConnectCodexUsage=CodexUsageConnection.CanConnect(record),
                        AvatarUrl=entry.SignedIn?CodexOAuth.RegisteredPicture(record):null };
                }).ToArray();
            }
            return ReadExternal(protocol,out unreadable).Select(record => new AuthorizationAccount {
                Id=record.Id, ProviderId=DefaultProvider(protocol).Id,
                Label=protocol=="antigravity-cli"?Text("activeAntigravityProfile"):record.Label,
                Plan=record.Plan, SignedIn=HasUsableExternalGrant(record),
                AvatarUrl=protocol=="copilot-cli"?AuthorizationAvatar.GitHubProfile(record.Identity,record.AvatarUrl):record.AvatarUrl
            }).ToArray();
        }
        static bool HasUsableExternalGrant(AuthorizationLocalRecord record)
        {
            switch(record.Protocol)
            {
                case DeepSeekHarnessAuth.Protocol: return DeepSeekHarnessAuth.HasGrant(record);
                case "copilot-cli": return AuthorizationCopilot.HasUsableGrant(record);
                default: return true;
            }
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
                else if (protocol==XaiDeviceOAuth.Protocol)
                {
                    var record=await LoginXaiAsync(selected.Connection,add,open,copyDeviceCode,token).ConfigureAwait(false);
                    result=new AuthorizationAccount { Id=record.Id, ProviderId=DefaultProvider(protocol).Id,
                        Label=record.Label, Plan=record.Plan, SignedIn=true };
                }
                else
                {
                    var old = add ? null : FindExternalRecord(protocol, selected.Connection.OAuthRegistrationId);
                    AuthorizationLocalRecord record;
                    if (protocol == "copilot-cli")
                        record=await AuthorizationCopilot.Default.LoginAsync(selected.Connection, open, token, copyDeviceCode).ConfigureAwait(false);
                    else if (protocol == DeepSeekHarnessAuth.Protocol)
                    {
                        record=await harnessAuth.LoginAsync(selected.Connection,open,token).ConfigureAwait(false);
                        if(old!=null && !String.IsNullOrEmpty(old.Identity) && old.Identity!=record.Identity)
                        {
                            await harnessAuth.TryDisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                            throw new ApiException(Text("differentAccount"));
                        }
                    }
                    else
                    {
                        var fresh=await LoginRuntimeAsync(selected.Connection,old,token,
                            (code,page)=>ShowSubscriptionDeviceCodeAsync(protocol,code,page,copyDeviceCode,token)).ConfigureAwait(false);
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
                        SaveExternalRecord(record);
                    }
                    catch(Exception error) { saveError=error; }
                    if(saveError!=null)
                    {
                        bool storageFailure=saveError is IOException || saveError is UnauthorizedAccessException ||
                            saveError is System.Security.Cryptography.CryptographicException;
                        if(protocol==DeepSeekHarnessAuth.Protocol)
                        {
                            await harnessAuth.TryDisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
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
                if(prompt!=null && (prompt.Protocol=="grok-cli" || prompt.Protocol==XaiDeviceOAuth.Protocol))SetDeviceCode(null);
                changes.Release();
            }
            Invalidate(result.ProviderId, result.Id);
            var refreshProvider=provider.Copy();
            Bind(refreshProvider,result);
            RefreshAfterLogin(refreshProvider,result.Id);
            return result;
        }

        async Task<AuthorizationLocalRecord> LoginXaiAsync(ConnectionSettings settings,bool add,Action<Uri> open,
            Func<string,Task> copyDeviceCode,CancellationToken token)
        {
            const string protocol=XaiDeviceOAuth.Protocol;
            AuthorizationLocalRecord old=null;
            if (!add)
            {
                await xaiChanges.WaitAsync(token).ConfigureAwait(false);
                try { old=FindExternalRecord(protocol,settings.OAuthRegistrationId); }
                finally { xaiChanges.Release(); }
            }
            var record=await XaiDeviceOAuth.Default.LoginAsync(settings,open,
                (code,page)=>ShowSubscriptionDeviceCodeAsync(protocol,code,page,copyDeviceCode,token),token).ConfigureAwait(false);

            // Serialize storing or revoking an issued grant with token refresh. The browser can take minutes.
            await xaiChanges.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            try
            {
                if(old!=null && old.Id!=record.Id)
                {
                    await XaiDeviceOAuth.Default.DisconnectAsync(settings,record,CancellationToken.None).ConfigureAwait(false);
                    throw new ApiException(Text("differentAccount"));
                }
                bool replacing=File.Exists(RecordPath(protocol,record.Id));
                Exception saveError=null;
                try
                {
                    token.ThrowIfCancellationRequested();
                    SaveExternalRecord(record);
                }
                catch(Exception error) { saveError=error; }
                if (saveError!=null)
                {
                    if(!replacing)await XaiDeviceOAuth.Default.DisconnectAsync(settings,record,CancellationToken.None).ConfigureAwait(false);
                    if(saveError is IOException || saveError is UnauthorizedAccessException || saveError is System.Security.Cryptography.CryptographicException)
                        throw new ApiException(TextResources.Get("codexOAuth.errorStorage"));
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(saveError).Throw();
                }
            }
            finally { xaiChanges.Release(); }
            return record;
        }

        async Task ShowSubscriptionDeviceCodeAsync(string protocol,string code,Uri page,Func<string,Task> copy,CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            SetDeviceCode(code,protocol,page);
            if(copy==null)return;
            try { await copy(code).ConfigureAwait(false); }
            catch(System.Runtime.InteropServices.ExternalException) { }
            catch(InvalidOperationException) { }
            catch(System.Security.SecurityException) { }
            catch(UnauthorizedAccessException) { }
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
        internal async Task<bool> DisconnectAsync(TextProviderSettings provider, string accountId, CancellationToken token)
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
                    var registration=CodexOAuth.Default.AllAccounts().FirstOrDefault(item=>item.ProviderId==selected.Id && item.RegistrationId==accountId);
                    if(registration!=null)
                    {
                        confirmedDisconnect=await CodexUsageConnection.DetachAsync(registration,selected.Connection,token).ConfigureAwait(false);
                        confirmedDisconnect=await CodexOAuth.Default.DisconnectAsync(selected,token,true).ConfigureAwait(false)&&confirmedDisconnect;
                    }
                }
                else if (protocol==XaiDeviceOAuth.Protocol)
                {
                    await xaiChanges.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        var record=FindExternalRecord(protocol,accountId);
                        token.ThrowIfCancellationRequested();
                        if (record!=null)
                        {
                            File.Delete(RecordPath(protocol,accountId));
                            confirmedDisconnect=await XaiDeviceOAuth.Default.DisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                        }
                    }
                    finally { xaiChanges.Release(); }
                }
                else
                {
                    var record=FindExternalRecord(protocol,accountId);
                    if (record==null) return protocol!=DeepSeekHarnessAuth.Protocol;
                    if (protocol=="copilot-cli")
                        await AuthorizationCopilot.Default.DetachAsync(()=>File.Delete(RecordPath(protocol,accountId)),token).ConfigureAwait(false);
                    else if (protocol==DeepSeekHarnessAuth.Protocol)
                    {
                        token.ThrowIfCancellationRequested();
                        File.Delete(RecordPath(protocol,accountId));
                        confirmedDisconnect=await harnessAuth.TryDisconnectAsync(selected.Connection,record,CancellationToken.None).ConfigureAwait(false);
                    }
                    else
                    {
                        confirmedDisconnect=await SubscriptionCli.LogoutAsync(CliConnection(selected.Connection,RuntimeProfile(record)),token).ConfigureAwait(false);
                        File.Delete(RecordPath(protocol,accountId));
                    }
                }
            }
            finally { changes.Release(); }
            Invalidate(Owner(selected),accountId);
            return confirmedDisconnect;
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
                        result=(await ReadUsageAsync(selected,open,token,manualRefresh).ConfigureAwait(false)).CompleteRefresh(previous);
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
            var record=FindExternalRecord(protocol,id);
            if(record==null) return new AuthorizationUsage { StatusKey="signedOut" };
            if(protocol=="copilot-cli")
                return await AuthorizationCopilot.Default.UsageAsync(selected.Connection,record,token).ConfigureAwait(false);
            if(protocol==XaiDeviceOAuth.Protocol)
            {
                var active=await ReadXaiAccountAsync(selected.Connection,token).ConfigureAwait(false);
                return new AuthorizationUsage { StatusKey=active==null?"signedOut":"unknownUsage" };
            }
            if(protocol==DeepSeekHarnessAuth.Protocol)
            {
                var deepSeek=await harnessAuth.UsageAsync(selected.Connection,record,token).ConfigureAwait(false);
                if(deepSeek.ProfileRead && deepSeek.ProfileAvatarUrl!=record.AvatarUrl)
                    await UpdateDeepSeekAvatarAsync(record,deepSeek.ProfileAvatarUrl,token).ConfigureAwait(false);
                return deepSeek;
            }
            var result=await SubscriptionCli.ReadAccountAsync(CliConnection(selected.Connection,RuntimeProfile(record)),token,manualRefresh).ConfigureAwait(false);
            if (result.Status==SubscriptionCli.AccountStatus.SignedOut) return new AuthorizationUsage { StatusKey="signedOut" };
            if (!String.IsNullOrEmpty(record.Identity) && result.Identity!=record.Identity) return new AuthorizationUsage { StatusKey="differentAccount" };
            return new AuthorizationUsage { Plan=result.Plan, StatusKey=SubscriptionCliStatus(result), Rows=result.Quota.Select(row=>
                new AuthorizationUsageRow { Label=row.Label, RemainingPercent=row.RemainingPercent, ResetsAt=row.ResetAt }).ToArray() };
        }

        internal static async Task<string> GetXaiAccessTokenAsync(ConnectionSettings settings,CancellationToken token)
        {
            var record=await Default.ReadXaiAccountAsync(settings,token).ConfigureAwait(false);
            if(record==null || String.IsNullOrEmpty(record.AccessToken))throw new ApiException(Text("signedOut"));
            return record.AccessToken;
        }

        async Task<AuthorizationLocalRecord> ReadXaiAccountAsync(ConnectionSettings settings,CancellationToken token)
        {
            AuthorizationLocalRecord active;
            bool updated=false;
            await xaiChanges.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var record=FindExternalRecord(XaiDeviceOAuth.Protocol,settings.OAuthRegistrationId);
                if(record==null)return null;
                active=await XaiDeviceOAuth.Default.RefreshAsync(settings,record,token).ConfigureAwait(false);
                if(active==null)
                {
                    File.Delete(RecordPath(record.Protocol,record.Id));
                    updated=true;
                }
                else if(!ReferenceEquals(active,record))
                {
                    SaveExternalRecord(active);
                    updated=true;
                }
            }
            finally { xaiChanges.Release(); }
            if(updated)NotifyChanged();
            return active;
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

        async Task UpdateDeepSeekAvatarAsync(AuthorizationLocalRecord profile,string avatar,CancellationToken token)
        {
            await changes.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var latest=FindExternalRecord(profile.Protocol,profile.Id);
                if(latest==null || latest.Identity!=profile.Identity || latest.AccessToken!=profile.AccessToken)return;
                latest.AvatarUrl=avatar;
                SaveExternalRecord(latest);
            }
            catch(IOException) { }
            catch(UnauthorizedAccessException) { }
            catch(System.Security.Cryptography.CryptographicException) { }
            finally { changes.Release(); }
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
                if(connection.SubscriptionAccountDisconnected || !String.IsNullOrEmpty(connection.AuthorizationProviderId))throw new ApiException(Text("signedOut"));
                return connection;
            }
            var account=FindExternalRecord(connection.Protocol,connection.OAuthRegistrationId);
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

        string RecordPath(string protocol,string id)
        {
            if (!Protocols.Contains(protocol) || String.IsNullOrEmpty(id)) throw new ArgumentException("account");
            return Path.Combine(storageDirectory,protocol,CodexOAuthStore.Digest(id)+".bin");
        }
        List<AuthorizationLocalRecord> ReadExternal(string protocol,out bool unreadable)
        {
            string directory=Path.GetDirectoryName(RecordPath(protocol,"lookup"));
            var records=new List<AuthorizationLocalRecord>();
            unreadable=false;
            string[] paths;
            try { paths=Directory.GetFiles(directory,"*.bin"); }
            catch(DirectoryNotFoundException) { return records; }
            catch(IOException) { unreadable=true;return records; }
            catch(UnauthorizedAccessException) { unreadable=true;return records; }
            foreach(string path in paths)
            {
                try { records.Add(Read(path)); }
                catch(FileNotFoundException) { }
                catch(DirectoryNotFoundException) { }
                catch(IOException) { unreadable=true; }
                catch(UnauthorizedAccessException) { unreadable=true; }
                catch(System.Security.Cryptography.CryptographicException) { unreadable=true; }
                catch(InvalidDataException) { unreadable=true; }
            }
            return records;
        }
        internal static AuthorizationLocalRecord FindExternal(string protocol,string id)
        {
            return Default.FindExternalRecord(protocol,id);
        }
        AuthorizationLocalRecord FindExternalRecord(string protocol,string id)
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
        AuthorizationLocalRecord Read(string path)
        {
            byte[] clear=SecretProtection.Unprotect(File.ReadAllBytes(path));
            try
            {
                AuthorizationLocalRecord record;
                try { record=new JavaScriptSerializer().Deserialize<AuthorizationLocalRecord>(new UTF8Encoding(false,true).GetString(clear)); }
                catch(ArgumentException error) { throw new InvalidDataException(null,error); }
                catch(InvalidOperationException error) { throw new InvalidDataException(null,error); }
#if PORTABLE
                catch(System.Text.Json.JsonException error) { throw new InvalidDataException(null,error); }
#endif
                if (record==null || !Protocols.Contains(record.Protocol) || String.IsNullOrEmpty(record.Id) ||
                    RecordPath(record.Protocol,record.Id)!=path) throw new InvalidDataException();
                return record;
            }
            finally { Array.Clear(clear,0,clear.Length); }
        }
        internal static void Save(AuthorizationLocalRecord record)
        {
            Default.SaveExternalRecord(record);
        }
        void SaveExternalRecord(AuthorizationLocalRecord record)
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

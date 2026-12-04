using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal static partial class SubscriptionCli
    {
        internal enum AccountStatus { Unverified, SignedOut, SignedIn }
        internal enum QuotaState { Available, Unsupported, NoEntitlement, Unavailable }

        internal sealed class Account
        {
            internal readonly AccountStatus Status;
            internal readonly string Identity, Label, Plan, AvatarUrl;
            internal readonly QuotaState QuotaStatus;
            internal readonly IReadOnlyList<QuotaWindow> Quota;

            internal Account(AccountStatus status, QuotaState quotaStatus=QuotaState.Unsupported, string identity=null,
                string label=null, string plan=null, IReadOnlyList<QuotaWindow> quota=null,string avatarUrl=null)
            {
                Status=status;
                QuotaStatus=quotaStatus;
                Identity=identity;
                Label=label;
                Plan=plan;
                AvatarUrl=avatarUrl;
                Quota=quota??new QuotaWindow[0];
            }
        }

        internal sealed class QuotaWindow
        {
            internal readonly string Label;
            internal readonly double? RemainingPercent;
            internal readonly DateTimeOffset? ResetAt;

            internal QuotaWindow(string label,double? remainingPercent,DateTimeOffset? resetAt)
            { Label=label; RemainingPercent=remainingPercent; ResetAt=resetAt; }
        }

        internal static string InstallUrl(string protocol)
        {
            switch (protocol) {
                case "antigravity-cli": return "https://antigravity.google/docs/getting-started?tab=cli";
                case "grok-cli": return "https://x.ai/cli";
                default: return null;
            }
        }

        internal static async Task<Account> LoginAsync(ConnectionSettings settings,CancellationToken cancel,Func<string,Uri,Task> showDevice=null)
        {
            cancel.ThrowIfCancellationRequested();
            if (settings.Protocol=="grok-cli") {
                RequireGrokProfile(settings);
                string action="login";
                if(showDevice!=null) {
                    try {
                        string help=await RunAccountCommandAsync(settings,"login-help",true,cancel).ConfigureAwait(false);
                        if(help.Contains("--device-auth"))action="login-device";
                        else if(help.Contains("--device-code"))action="login-device-code";
                    } catch(ApiException) { cancel.ThrowIfCancellationRequested(); }
                }
                await RunAccountCommandAsync(settings,action,false,cancel,action=="login"?null:showDevice).ConfigureAwait(false);
                var account=await ReadAccountAsync(settings,cancel).ConfigureAwait(false);
                // The browser command confirms login even on versions that omit principal metadata.
                return account.Status==AccountStatus.Unverified?new Account(AccountStatus.SignedIn):account;
            }
            if (settings.Protocol!="antigravity-cli") throw new ArgumentException("Unknown subscription protocol");

            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                lifetime.CancelAfter(TimeSpan.FromMinutes(5));
                try {
                    var token=lifetime.Token;
                    using (var peer=new CodexRpcPeer(ManagedStart(settings,ChatDirectory(),"session"),true)) {
                        var initialized=await InitializeAccountPeer(peer,token).ConfigureAwait(false);
                        var methods=CodexRpcPeer.Value(initialized,"authMethods") as object[] ?? new object[0];
                        const string method="oauth-personal";
                        if (!methods.OfType<IDictionary<string,object>>().Any(item=>CodexRpcPeer.String(item,"id")==method))
                            throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedOperation"),CodexRpcPeer.UnsupportedMethodError);
                        await peer.CallAsync("authenticate",new {methodId=method},token).ConfigureAwait(false);
                        await ConfirmAntigravitySessionAsync(peer,ChatDirectory(),token).ConfigureAwait(false);
                        return new Account(AccountStatus.SignedIn);
                    }
                } catch (OperationCanceledException) {
                    cancel.ThrowIfCancellationRequested();
                    throw new ApiException(TextResources.Get("modelSettings.subscription.timeout"));
                }
            }
        }

        internal static async Task<Account> ReadAccountAsync(ConnectionSettings settings,CancellationToken cancel,bool manualRefresh=false)
        {
            cancel.ThrowIfCancellationRequested();
            string protocol=settings.Protocol;
            if (protocol=="antigravity-cli") {
                if (!manualRefresh) return new Account(AccountStatus.Unverified);
                return await ReadAntigravityQuotaAsync(settings,cancel).ConfigureAwait(false);
            }
            if (protocol!="grok-cli") throw new ArgumentException("Unknown subscription protocol");
            RequireGrokProfile(settings);
            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                lifetime.CancelAfter(TimeSpan.FromSeconds(25));
                string directory=ChatDirectory();
                using (var peer=new CodexRpcPeer(ManagedStart(settings,directory,"session"),true)) {
                    try {
                        var token=lifetime.Token;
                        await InitializeAccountPeer(peer,token).ConfigureAwait(false);
                        return await ReadGrokAccountAsync(peer,token).ConfigureAwait(false);
                    } catch (ApiException error) {
                        if (error.Code==CodexRpcPeer.AuthenticationError) return new Account(AccountStatus.SignedOut);
                        if (error.Code==CodexRpcPeer.UnsupportedMethodError) return new Account(AccountStatus.Unverified);
                        throw;
                    } catch (OperationCanceledException) {
                        cancel.ThrowIfCancellationRequested();
                        throw new ApiException(TextResources.Get("modelSettings.subscription.timeout"));
                    }
                }
            }
        }

        internal static async Task<bool> LogoutAsync(ConnectionSettings settings,CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            // Antigravity's keyring account is shared with the vendor's other applications.
            // Its supported /logout is interactive. The caller can remove its own binding.
            if (settings.Protocol=="antigravity-cli") return false;
            if (settings.Protocol!="grok-cli") throw new ArgumentException("Unknown subscription protocol");
            RequireGrokProfile(settings);
            await RunAccountCommandAsync(settings,"logout",false,cancel).ConfigureAwait(false);
            return true;
        }

        static Task<IDictionary<string,object>> InitializeAccountPeer(CodexRpcPeer peer,CancellationToken token)
        {
            return peer.CallAsync("initialize",new {
                protocolVersion=1,clientCapabilities=new {},
                clientInfo=new {name="deskpet",title="DeskPet",version=ReleaseInfo.DisplayVersion}
            },token);
        }

        static async Task ConfirmAntigravitySessionAsync(CodexRpcPeer peer,string directory,CancellationToken token)
        {
            // A successful session verifies runtime availability for the just-completed browser sign-in.
            var session=await peer.CallAsync("session/new",new {cwd=directory,mcpServers=new object[0]},token).ConfigureAwait(false);
            if (CodexRpcPeer.String(session,"sessionId").Length==0)
                throw new ApiException(TextResources.Get("modelSettings.subscription.noSession"));
        }

        static async Task<Account> ReadAntigravityQuotaAsync(ConnectionSettings settings,CancellationToken token)
        {
            // Only run the standalone read-only subcommand. Older builds may interpret an unknown
            // positional command as initial prompt text instead of a quota lookup.
            var versionOutput=await RunAccountCommandAsync(settings,"version",true,token).ConfigureAwait(false);
            var match=Regex.Match(versionOutput,@"(?<![\d.])\d+\.\d+\.\d+(?![\d.-])",RegexOptions.CultureInvariant);
            Version version;
            if (!match.Success || !Version.TryParse(match.Value,out version) || version<new Version(1,5,22))
                return new Account(AccountStatus.Unverified);

            var result=await RunAccountCommandAsync(settings,"usage",true,token).ConfigureAwait(false);
            return AntigravityQuota(result);
        }

        internal static Account AntigravityQuota(string json)
        {
            IDictionary<string,object> payload;
            try {
                payload=new JavaScriptSerializer {MaxJsonLength=CodexRpcPeer.MaximumJsonLength}.DeserializeObject(json) as IDictionary<string,object>;
            } catch (ArgumentException) { return new Account(AccountStatus.Unverified,QuotaState.Unavailable); }
            catch (InvalidOperationException) { return new Account(AccountStatus.Unverified,QuotaState.Unavailable); }
            var command=CodexRpcPeer.Object(payload,"command");
            if (CodexRpcPeer.String(payload,"status")!="SUCCESS" || QuotaNumber(CodexRpcPeer.Value(payload,"num_turns"))!=0 ||
                CodexRpcPeer.String(command,"name")!="usage")
                return new Account(AccountStatus.Unverified,QuotaState.Unavailable);

            // The product has one shared current Antigravity profile. Both this command and
            // ACP model calls use the same vendor worker and its active local account.
            var data=CodexRpcPeer.Object(command,"data");
            var groups=CodexRpcPeer.Value(data,"groups") as object[] ?? new object[0];
            var windows=new List<QuotaWindow>();
            foreach (var group in groups.OfType<IDictionary<string,object>>()) {
                string name=CodexRpcPeer.String(group,"name");
                var buckets=CodexRpcPeer.Value(group,"buckets") as object[] ?? new object[0];
                foreach (var bucket in buckets.OfType<IDictionary<string,object>>()) {
                    double? fraction=QuotaNumber(CodexRpcPeer.Value(bucket,"remaining_fraction"));
                    string window=CodexRpcPeer.String(bucket,"name");
                    if (fraction==null || fraction<0 || fraction>1 || window.Length==0) continue;
                    windows.Add(new QuotaWindow(name.Length==0?window:name+" · "+window,100*fraction.Value,
                        QuotaTime(CodexRpcPeer.String(bucket,"reset_time"))));
                }
            }
            return new Account(AccountStatus.SignedIn,windows.Count==0?QuotaState.Unsupported:QuotaState.Available,quota:windows);
        }

        static async Task<Account> ReadGrokAccountAsync(CodexRpcPeer peer,CancellationToken token)
        {
            var profile=await peer.CallAsync("_x.ai/auth/info",new {},token).ConfigureAwait(false);
            if (GrokIdentity(profile)==null) return GrokAccount(profile,profile,null);
            IDictionary<string,object> billing=null;
            QuotaState failure=QuotaState.Unsupported;
            try {
                billing=await peer.CallAsync("_x.ai/billing",new {},token).ConfigureAwait(false);
            } catch (ApiException error) {
                if (error.Code==CodexRpcPeer.AuthenticationError) throw;
                failure=error.Code==CodexRpcPeer.UnsupportedMethodError?QuotaState.Unsupported:QuotaState.Unavailable;
            }
            var current=await peer.CallAsync("_x.ai/auth/info",new {},token).ConfigureAwait(false);
            return GrokAccount(profile,current,billing,failure);
        }

        internal static Account GrokAccount(IDictionary<string,object> profile,IDictionary<string,object> current,
            IDictionary<string,object> billing,QuotaState missingQuota=QuotaState.Unsupported)
        {
            string email=CodexRpcPeer.String(profile,"email");
            string identity=GrokIdentity(profile);
            if (identity==null) {
                if (profile!=null && email.Length==0 && CodexRpcPeer.String(profile,"methodId").Length==0 && profile.ContainsKey("methodId"))
                    return new Account(AccountStatus.SignedOut);
                return new Account(AccountStatus.Unverified);
            }
            if (!MatchesGrokAccount(current,identity)) return new Account(AccountStatus.Unverified);

            string avatar=CodexRpcPeer.String(current,"profileImageUrl");
            string plan=CodexRpcPeer.String(billing,"subscriptionTier");
            var config=CodexRpcPeer.Object(billing,"config");
            var period=CodexRpcPeer.Object(config,"currentPeriod");
            double? used=QuotaNumber(CodexRpcPeer.Value(config,"creditUsagePercent"));
            string reset=CodexRpcPeer.String(period,"end");
            string bucket=CodexRpcPeer.String(period,"type");
            if (used==null) {
                double? legacyLimit=GrokCents(config,"monthlyLimit");
                double? legacyUsed=GrokCents(config,"used");
                if (legacyLimit==0) return new Account(AccountStatus.SignedIn,QuotaState.NoEntitlement,identity,email,plan,avatarUrl:avatar);
                if (legacyLimit>0 && legacyUsed>=0) {
                    used=legacyUsed/legacyLimit*100;
                    if (bucket.Length==0) bucket="USAGE_PERIOD_TYPE_MONTHLY";
                    if (reset.Length==0) reset=CodexRpcPeer.String(config,"billingPeriodEnd");
                }
            }
            if (used==null || used<0) return new Account(AccountStatus.SignedIn,missingQuota,identity,email,plan,avatarUrl:avatar);
            return new Account(AccountStatus.SignedIn,QuotaState.Available,identity,email,plan,
                new[]{new QuotaWindow(bucket,Math.Max(0,100-used.Value),QuotaTime(reset))},avatar);
        }

        static DateTimeOffset? QuotaTime(string value)
        {
            DateTimeOffset parsed;
            return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out parsed)?parsed:(DateTimeOffset?)null;
        }

        internal static bool MatchesGrokAccount(IDictionary<string,object> profile,string identity)
        { return !String.IsNullOrEmpty(identity) && GrokIdentity(profile)==identity; }

        static string GrokIdentity(IDictionary<string,object> profile)
        {
            string principal=CodexRpcPeer.String(profile,"principalId");
            if (principal.Length==0) return null;
            string[] fields={principal,CodexRpcPeer.String(profile,"principalType"),CodexRpcPeer.String(profile,"teamId"),CodexRpcPeer.String(profile,"organizationId")};
            string identity=string.Concat(fields.Select(item=>item.Length.ToString(CultureInfo.InvariantCulture)+":"+item));
            using (var hash=SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-","");
        }

        static double? QuotaNumber(object value)
        {
            if (!(value is int||value is long||value is double||value is decimal)) return null;
            double number=Convert.ToDouble(value,CultureInfo.InvariantCulture);
            return Double.IsNaN(number)||Double.IsInfinity(number)?(double?)null:number;
        }

        static double? GrokCents(IDictionary<string,object> config,string name)
        {
            var cents=CodexRpcPeer.Object(config,name);
            if (cents==null) return null;
            return cents.ContainsKey("val")?QuotaNumber(CodexRpcPeer.Value(cents,"val")):0;
        }

        static void RequireGrokProfile(ConnectionSettings settings)
        {
            Guid owner;
            if (!Guid.TryParse(settings.AccountProviderId,out owner)||owner==Guid.Empty)
                throw new ApiException(TextResources.Get("modelSettings.subscription.invalidAccount"));
        }

        internal sealed class GrokDeviceOutput
        {
            static readonly Regex CodeFormat=new Regex(@"\A[A-Z0-9]{4,8}-[A-Z0-9]{4,8}\z",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
            static readonly Regex ColorEscape=new Regex(@"\x1B\[[0-9;]*m");
            Uri verification;
            bool reported;

            internal bool Read(string output,out string code,out Uri page)
            {
                code=null;page=null;
                if(reported || String.IsNullOrEmpty(output) || output.Length>2048)return false;
                string line=ColorEscape.Replace(output,"").Trim();
                Uri url;
                if(Uri.TryCreate(line,UriKind.Absolute,out url)) {
                    if(url.Scheme!="https" || !url.IsDefaultPort || url.UserInfo.Length!=0 || url.Fragment.Length!=0 ||
                        (url.Host!="accounts.x.ai" && url.Host!="auth.x.ai") || url.AbsolutePath!="/oauth2/device")return false;
                    const string prefix="?user_code=";
                    if(url.Query.Length==0) { verification=url;return false; }
                    if(!url.Query.StartsWith(prefix,StringComparison.Ordinal))return false;
                    line=url.Query.Substring(prefix.Length);
                    verification=CodeFormat.IsMatch(line)?url:null;
                }
                if(verification==null || !CodeFormat.IsMatch(line))return false;
                page=verification;
                code=line;
                reported=true;
                return true;
            }
        }

        static async Task<string> RunAccountCommandAsync(ConnectionSettings settings,string action,bool capture,CancellationToken cancel,
            Func<string,Uri,Task> showDevice=null)
        {
            using (var lifetime=CancellationTokenSource.CreateLinkedTokenSource(cancel)) {
                lifetime.CancelAfter(action=="login" || showDevice!=null?TimeSpan.FromMinutes(5):TimeSpan.FromSeconds(25));
                var start=ManagedStart(settings,ChatDirectory(),action);
                start.CreateNoWindow=true;
                start.RedirectStandardInput=true;
                start.RedirectStandardOutput=true;
                start.RedirectStandardError=true;
                if (capture) start.StandardOutputEncoding=new UTF8Encoding(false);
                using (var process=new Process {StartInfo=start,EnableRaisingEvents=true}) {
                    var exited=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var cancelled=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    process.Exited+=delegate {exited.TrySetResult(true);};
                    if(showDevice!=null) {
                        var prompt=new GrokDeviceOutput();
                        process.ErrorDataReceived+=async delegate(object sender,DataReceivedEventArgs line) {
                            string code;Uri page;
                            if(lifetime.IsCancellationRequested || !prompt.Read(line.Data,out code,out page))return;
                            try { await showDevice(code,page).ConfigureAwait(false); }
                            catch(OperationCanceledException) { }
                        };
                    }
                    lifetime.Token.ThrowIfCancellationRequested();
                    if (!process.Start()) throw new ApiException(TextResources.Get("modelSettings.subscription.requestRejected"));
                    process.StandardInput.Close();
                    if (!capture) process.BeginOutputReadLine();
                    var output=capture?ReadAccountOutputAsync(process.StandardOutput):Task.FromResult("");
                    process.BeginErrorReadLine();
                    using (lifetime.Token.Register(()=>cancelled.TrySetResult(true))) {
                        try {
                            var done=Task.WhenAll(exited.Task,output);
                            await Task.WhenAny(done,cancelled.Task).ConfigureAwait(false);
                            lifetime.Token.ThrowIfCancellationRequested();
                            await done.ConfigureAwait(false);
                            if (process.ExitCode!=0) throw new ApiException(TextResources.Get("modelSettings.subscription.requestRejected"));
                            return await output.ConfigureAwait(false);
                        } catch (OperationCanceledException) {
                            StopAccountCommand(process,settings.Protocol=="grok-cli" && action.StartsWith("login",StringComparison.Ordinal));
                            cancel.ThrowIfCancellationRequested();
                            throw new ApiException(TextResources.Get("modelSettings.subscription.timeout"));
                        }
                    }
                }
            }
        }

        static void StopAccountCommand(Process process,bool stopTree)
        {
            try {
                if(process.HasExited)return;
                if(stopTree) {
#if PORTABLE
                    process.Kill(entireProcessTree:true);
                    return;
#else
                    // The official npm launcher delegates login to a child process.
                    try {
                        using(var taskkill=Process.Start(new ProcessStartInfo {
                            FileName=Path.Combine(Environment.SystemDirectory,"taskkill.exe"),
                            Arguments="/PID "+process.Id.ToString(CultureInfo.InvariantCulture)+" /T /F",
                            UseShellExecute=false,CreateNoWindow=true
                        })) {
                            if(taskkill!=null)taskkill.WaitForExit(2000);
                        }
                    } catch(System.ComponentModel.Win32Exception) { }
#endif
                }
                if(!process.HasExited)process.Kill();
            } catch(InvalidOperationException) { }
            catch(System.ComponentModel.Win32Exception) { }
        }

        static async Task<string> ReadAccountOutputAsync(TextReader reader)
        {
            var output=new StringBuilder();
            var block=new char[4096];
            int count;
            while ((count=await reader.ReadAsync(block,0,block.Length).ConfigureAwait(false))>0) {
                if (output.Length<=CodexRpcPeer.MaximumJsonLength) output.Append(block,0,count);
            }
            if (output.Length>CodexRpcPeer.MaximumJsonLength) throw new ApiException(TextResources.Get("modelSettings.subscription.replyTooLarge"));
            return output.ToString();
        }
    }
}

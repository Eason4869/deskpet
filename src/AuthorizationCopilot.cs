using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal sealed class AuthorizationCopilot
    {
        internal static readonly AuthorizationCopilot Default=new AuthorizationCopilot();
        const string OAuth="https://github.com/login/";
        const string GitHubUser="https://api.github.com/user";
        const string DeviceGrant="urn:ietf:params:oauth:grant-type:device_code";
        const string DeskPetClientId="Ov23li2l9Pqxnfomu6nH";

        internal static bool IsBound(ConnectionSettings settings)
        {
            return settings!=null && settings.Protocol=="copilot-cli" && !String.IsNullOrEmpty(settings.OAuthRegistrationId);
        }

        internal async Task<AuthorizationLocalRecord> LoginAsync(ConnectionSettings settings,Action<Uri> open,CancellationToken token)
        {
            string clientId=ClientId();
            using(var http=Http(settings))
            {
                var device=await PostAsync(http,"device/code",new Dictionary<string,string>{{"client_id",clientId}},token).ConfigureAwait(false);
                string code=CodexOAuth.Str(device,"device_code"), userCode=CodexOAuth.Str(device,"user_code");
                double? expires=CodexUsageConnection.ReadNumber(CodexOAuth.Field(device,"expires_in"));
                double? interval=CodexUsageConnection.ReadNumber(CodexOAuth.Field(device,"interval"));
                if (String.IsNullOrEmpty(code) || !Regex.IsMatch(userCode,@"\A[A-Z0-9-]{6,20}\z") || !expires.HasValue ||
                    expires.Value<=0 || CodexOAuth.Str(device,"verification_uri")!="https://github.com/login/device")
                    throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    deadline.CancelAfter(TimeSpan.FromSeconds(Math.Min(900,expires.Value)));
                    AuthorizationAccounts.Default.SetDeviceCode(userCode);
                    try
                    {
                        open(new Uri("https://github.com/login/device"));
                        var grant=await PollAsync(http,clientId,code,Math.Max(5,interval??5),deadline.Token).ConfigureAwait(false);
                        string access=CodexOAuth.Str(grant,"access_token");
                        using(var request=new HttpRequestMessage(HttpMethod.Get,GitHubUser))
                        {
                            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",access);
                            var identity=await SendAsync(http,request,deadline.Token).ConfigureAwait(false);
                            double? id=CodexUsageConnection.ReadNumber(CodexOAuth.Field(identity,"id"));
                            string login=CodexOAuth.Str(identity,"login");
                            if(!id.HasValue || id.Value<=0 || String.IsNullOrEmpty(login))
                                throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                            string stable=id.Value.ToString("0",System.Globalization.CultureInfo.InvariantCulture);
                            var expiry=CodexUsageConnection.ReadNumber(CodexOAuth.Field(grant,"expires_in"));
                            return new AuthorizationLocalRecord { Id=stable,Identity=stable,Label=login,AccessToken=access,
                                RefreshToken=CodexOAuth.Str(grant,"refresh_token"),
                                ExpiresAt=expiry.HasValue?DateTimeOffset.UtcNow.ToUnixTimeSeconds()+(long)expiry.Value:0 };
                        }
                    }
                    finally { AuthorizationAccounts.Default.SetDeviceCode(null); }
                }
            }
        }

        static async Task<Dictionary<string,object>> PollAsync(HttpClient http,string clientId,string code,double interval,CancellationToken token)
        {
            while(true)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(interval,90)),token).ConfigureAwait(false);
                var reply=await PostAsync(http,"oauth/access_token",new Dictionary<string,string> {
                    {"client_id",clientId},{"device_code",code},{"grant_type",DeviceGrant}
                },token).ConfigureAwait(false);
                if(!String.IsNullOrEmpty(CodexOAuth.Str(reply,"access_token")))return reply;
                string error=CodexOAuth.Str(reply,"error");
                if(error=="slow_down")interval+=5;
                else if(error!="authorization_pending")throw new ApiException(AuthorizationAccounts.Text("signedOut"));
            }
        }

        readonly SemaphoreSlim renew=new SemaphoreSlim(1,1);
        async Task<string> TokenAsync(ConnectionSettings settings,AuthorizationLocalRecord supplied,CancellationToken token)
        {
            if(supplied==null)throw new ApiException(AuthorizationAccounts.Text("signedOut"));
            await renew.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var record=AuthorizationAccounts.FindExternal("copilot-cli",supplied.Id);
                if(record==null)throw new ApiException(AuthorizationAccounts.Text("signedOut"));
                if(record.ExpiresAt==0 || record.ExpiresAt>DateTimeOffset.UtcNow.ToUnixTimeSeconds()+90)return record.AccessToken;
                if (String.IsNullOrEmpty(record.RefreshToken)) throw new ApiException(AuthorizationAccounts.Text("signedOut"));
                Dictionary<string,object> reply;
                using(var http=Http(settings))
                    reply=await PostAsync(http,"oauth/access_token",new Dictionary<string,string>{{"client_id",ClientId()},
                        {"refresh_token",record.RefreshToken},{"grant_type","refresh_token"}},token).ConfigureAwait(false);
                var expires=CodexUsageConnection.ReadNumber(CodexOAuth.Field(reply,"expires_in"));
                string access=CodexOAuth.Str(reply,"access_token"), refresh=CodexOAuth.Str(reply,"refresh_token");
                if(String.IsNullOrEmpty(access)||String.IsNullOrEmpty(refresh)||!expires.HasValue||expires.Value<=0)
                    throw new ApiException(AuthorizationAccounts.Text("signedOut"));
                record.AccessToken=access;record.RefreshToken=refresh;
                record.ExpiresAt=DateTimeOffset.UtcNow.ToUnixTimeSeconds()+(long)expires.Value;
                if(AuthorizationAccounts.FindExternal("copilot-cli",record.Id)==null)throw new ApiException(AuthorizationAccounts.Text("signedOut"));
                AuthorizationAccounts.Save(record);
                return access;
            }
            finally { renew.Release(); }
        }

        internal async Task DetachAsync(Action remove,CancellationToken token)
        {
            await renew.WaitAsync(token).ConfigureAwait(false);
            try { remove(); }
            finally { renew.Release(); }
        }

        internal async Task<IList<string>> ModelsAsync(ConnectionSettings settings,CancellationToken token)
        {
            var reply=await RequestAsync(settings,AuthorizationAccounts.FindExternal("copilot-cli",settings.OAuthRegistrationId),
                "models",null,null,token).ConfigureAwait(false);
            var models=CodexRpcPeer.Value(reply,"models") as object[] ?? new object[0];
            return models.OfType<string>().Where(value=>!String.IsNullOrWhiteSpace(value)).Distinct().ToArray();
        }

        internal async Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,Action<string> delta,CancellationToken token)
        {
            if(messages.Any(message=>ChatAttachment.Snapshot(message.Attachments).Count!=0))
                throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedAttachment"));
            var system=String.Join("\n\n",messages.Where(message=>message.Role=="system").Select(message=>message.Content));
            var prompt=String.Join("\n\n",messages.Where(message=>message.Role!="system").Select(message=>
                message.Role+"\n"+message.Content));
            var reply=await RequestAsync(settings,AuthorizationAccounts.FindExternal("copilot-cli",settings.OAuthRegistrationId),
                "chat",new { model=settings.Model, system, prompt },delta,token).ConfigureAwait(false);
            return CodexRpcPeer.String(reply,"text");
        }

        internal async Task<AuthorizationUsage> UsageAsync(ConnectionSettings settings,AuthorizationLocalRecord account,CancellationToken token)
        {
            var reply=await RequestAsync(settings,account,"quota",null,null,token).ConfigureAwait(false);
            var snapshots=CodexRpcPeer.Object(reply,"quotaSnapshots");
            var rows=new List<AuthorizationUsageRow>();
            if(snapshots!=null)foreach(var pair in snapshots)
            {
                var quota=pair.Value as IDictionary<string,object>;
                var remaining=CodexUsageConnection.ReadNumber(CodexRpcPeer.Value(quota,"remainingPercentage"));
                if(remaining==null || remaining<0 || remaining>100)continue;
                string label=pair.Key;
                if (label=="premium_interactions") label=AuthorizationAccounts.Text("copilotQuota.premiumInteractions");
                else if (label=="chat" || label=="completions") label=AuthorizationAccounts.Text("copilotQuota."+label);
                rows.Add(new AuthorizationUsageRow {Label=label,RemainingPercent=remaining,
                    ResetsAt=CodexUsageConnection.ReadTime(CodexRpcPeer.Value(quota,"resetDate"))});
            }
            return new AuthorizationUsage { Rows=rows.ToArray(),StatusKey=rows.Count==0?"unknownUsage":null };
        }

        async Task<IDictionary<string,object>> RequestAsync(ConnectionSettings settings,AuthorizationLocalRecord account,string method,
            object input,Action<string> delta,CancellationToken token)
        {
            string executable=await Task.Run(new Func<string>(FindRuntime),token).ConfigureAwait(false);
            if(!File.Exists(executable))throw new ApiException(AuthorizationAccounts.Text("copilotRuntimeMissing"));
            string access=await TokenAsync(settings,account,token).ConfigureAwait(false);
            string working=Path.Combine(AuthorizationAccounts.StorageDirectory,"copilot-runtime");
            Directory.CreateDirectory(working);
            var start=new ProcessStartInfo(executable){ UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=working };
            if(settings.UseProxy)start.EnvironmentVariables["HTTP_PROXY"]=start.EnvironmentVariables["HTTPS_PROXY"]=
                ProxyConfiguration.Endpoint(settings.ProxyAddress).AbsoluteUri;
            start.EnvironmentVariables["COPILOT_HOME"]=working;
            using(var peer=new CodexRpcPeer(start,true))
            {
                if(delta!=null)peer.Notification=(name,data)=>{if(name=="delta")delta(CodexRpcPeer.String(data,"text"));};
                return await peer.CallAsync(method,new { access, input, working },token).ConfigureAwait(false);
            }
        }

        static readonly object runtimeGate=new object();
        static string verifiedRuntime;
        static string FindRuntime()
        {
            string name=WindowsCommandRunner.IsWindowsHost?"DeskPet.CopilotBridge.exe":"DeskPet.CopilotBridge";
            string installed=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","copilot",name);
            if(File.Exists(installed))return installed;
            lock(runtimeGate)
            {
                if(verifiedRuntime!=null && File.Exists(verifiedRuntime))return verifiedRuntime;
                using(var stream=typeof(AuthorizationCopilot).Assembly.GetManifestResourceStream("Dafeiyu.CopilotRuntimeArchive"))
                {
                    if(stream==null)return installed;
                    string digest;
                    using(var sha=System.Security.Cryptography.SHA256.Create())
                        digest=BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
                    stream.Position=0;
                    string parent=Path.Combine(AuthorizationAccounts.StorageDirectory,"copilot-bundles");
                    string target=Path.Combine(parent,digest);
                    Directory.CreateDirectory(parent);
                    string temporary=Path.Combine(parent,Guid.NewGuid().ToString("N"));
                    using(var archive=new ZipArchive(stream,ZipArchiveMode.Read,true))
                    {
                        var entry=archive.GetEntry(name);
                        if(entry==null)throw new InvalidDataException();
                        if(!File.Exists(Path.Combine(target,name)))
                        {
                            try
                            {
                                Directory.CreateDirectory(temporary);
                                string root=Path.GetFullPath(temporary)+Path.DirectorySeparatorChar;
                                foreach(var file in archive.Entries)
                                {
                                    if(String.IsNullOrEmpty(file.Name))continue;
                                    string path=Path.GetFullPath(Path.Combine(temporary,file.FullName));
                                    if(!path.StartsWith(root,StringComparison.Ordinal))throw new InvalidDataException();
                                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                                    using(var input=file.Open())
                                    using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                                        input.CopyTo(output);
                                }
                                try { Directory.Move(temporary,target); }
                                catch(IOException) { if(!File.Exists(Path.Combine(target,name)))throw; }
                            }
                            finally { if(Directory.Exists(temporary))Directory.Delete(temporary,true); }
                        }
                        using(var sha=System.Security.Cryptography.SHA256.Create())
                        using(var expected=entry.Open())
                        using(var actual=File.OpenRead(Path.Combine(target,name)))
                            if(!sha.ComputeHash(expected).SequenceEqual(sha.ComputeHash(actual)))throw new InvalidDataException();
                    }
                    verifiedRuntime=Path.Combine(target,name);
                    return verifiedRuntime;
                }
            }
        }

        static string ClientId()
        {
            string value;
            using(var stream=typeof(AuthorizationCopilot).Assembly.GetManifestResourceStream("Dafeiyu.CopilotOAuthClient"))
            using(var reader=stream==null?null:new StreamReader(stream))
                value=reader==null?Environment.GetEnvironmentVariable("DESKPET_COPILOT_CLIENT_ID"):reader.ReadToEnd();
            value=String.IsNullOrWhiteSpace(value)?DeskPetClientId:value.Trim();
            if(!Regex.IsMatch(value,@"\A[A-Za-z0-9.]{10,100}\z"))throw new ApiException(AuthorizationAccounts.Text("copilotClientMissing"));
            return value;
        }

        static HttpClient Http(ConnectionSettings settings)
        {
            var handler=new HttpClientHandler { AllowAutoRedirect=false };
            if(settings.UseProxy)handler.Proxy=new System.Net.WebProxy(ProxyConfiguration.Endpoint(settings.ProxyAddress));
            var http=new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(25) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("DeskPet/"+ReleaseInfo.DisplayVersion);
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return http;
        }
        static async Task<Dictionary<string,object>> PostAsync(HttpClient http,string route,Dictionary<string,string> content,CancellationToken token)
        {
            using(var request=new HttpRequestMessage(HttpMethod.Post,OAuth+route){ Content=new FormUrlEncodedContent(content) })
                return await SendAsync(http,request,token).ConfigureAwait(false);
        }
        static async Task<Dictionary<string,object>> SendAsync(HttpClient http,HttpRequestMessage request,CancellationToken token)
        {
            using(var response=await http.SendAsync(request,token).ConfigureAwait(false))
            {
                if(!response.IsSuccessStatusCode)throw new ApiException(AuthorizationAccounts.Text("refreshFailed"));
                return CodexOAuth.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
    }
}

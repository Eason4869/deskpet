using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed partial class CodexOAuth
    {
        internal const string Protocol="codex-oauth", Issuer="https://auth.openai.com", Resource="https://api.openai.com/v1";
        internal const string PlanScope="chatgpt.tokens.use.direct", UsageUrl="https://chatgpt.com/settings/usage";
        internal static readonly CodexOAuth Default=new CodexOAuth(new CodexOAuthStore(Path.Combine(
#if INDEPENDENT_PREVIEW
            Program.PreviewDataDirectory,"codex-oauth")),CreateClient);
#else
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DafeiyuDeskPet","codex-oauth")),CreateClient);
#endif
        readonly CodexOAuthStore store;
        readonly Func<ConnectionSettings,HttpClient> clientFactory;
        readonly TimeSpan loginTimeout;
        internal CodexOAuth(CodexOAuthStore store,Func<ConnectionSettings,HttpClient> clientFactory,TimeSpan? loginTimeout=null)
        { this.store=store; this.clientFactory=clientFactory; this.loginTimeout=loginTimeout??TimeSpan.FromMinutes(5); }
        internal static string Text(string key)
        {
            switch(key) {
                case "picker": return TextResources.Get("codexOAuth.picker");
                case "subscription": return TextResources.Get("codexOAuth.subscription");
                case "modes": return TextResources.Get("codexOAuth.modes");
                case "proxyLabel": return TextResources.Get("codexOAuth.proxyLabel");
                case "system": return TextResources.Get("codexOAuth.system");
                case "manual": return TextResources.Get("codexOAuth.manual");
                case "direct": return TextResources.Get("codexOAuth.direct");
                case "manualHelp": return TextResources.Get("codexOAuth.manualHelp");
                case "systemHelp": return TextResources.Get("codexOAuth.systemHelp");
                case "account": return TextResources.Get("codexOAuth.account");
                case "workspace": return TextResources.Get("codexOAuth.workspace");
                case "probeButton": return TextResources.Get("codexOAuth.probeButton");
                case "login": return TextResources.Get("codexOAuth.login");
                case "switch": return TextResources.Get("codexOAuth.switch");
                case "reopen": return TextResources.Get("codexOAuth.reopen");
                case "cancel": return TextResources.Get("codexOAuth.cancel");
                case "disconnectButton": return TextResources.Get("codexOAuth.disconnectButton");
                case "disconnectConfirm": return TextResources.Get("codexOAuth.disconnectConfirm");
                case "models": return TextResources.Get("codexOAuth.models");
                case "loadModels": return TextResources.Get("codexOAuth.loadModels");
                case "test": return TextResources.Get("codexOAuth.test");
                case "usage": return TextResources.Get("codexOAuth.usage");
                case "probing": return TextResources.Get("codexOAuth.probing");
                case "probeOK": return TextResources.Get("codexOAuth.probeOK");
                case "loading": return TextResources.Get("codexOAuth.loading");
                case "modelsOK": return TextResources.Get("codexOAuth.modelsOK");
                case "testing": return TextResources.Get("codexOAuth.testing");
                case "testOK": return TextResources.Get("codexOAuth.testOK");
                case "authorizing": return TextResources.Get("codexOAuth.authorizing");
                case "signedOut": return TextResources.Get("codexOAuth.signedOut");
                case "localOnly": return TextResources.Get("codexOAuth.localOnly");
                case "cancelled": return TextResources.Get("codexOAuth.cancelled");
                case "Reauthorize": return TextResources.Get("codexOAuth.errorReauthorize");
                case "PlanPermission": return TextResources.Get("codexOAuth.errorPlanPermission");
                case "UsageLimit": return TextResources.Get("codexOAuth.errorUsageLimit");
                case "Network": return TextResources.Get("codexOAuth.errorNetwork");
                case "Proxy": return TextResources.Get("codexOAuth.errorProxy");
                case "InvalidResponse": return TextResources.Get("codexOAuth.errorInvalidResponse");
                case "Callback": return TextResources.Get("codexOAuth.errorCallback");
                case "Timeout": return TextResources.Get("codexOAuth.errorTimeout");
                case "Browser": return TextResources.Get("codexOAuth.errorBrowser");
                case "Storage": return TextResources.Get("codexOAuth.errorStorage");
                case "credentials": return TextResources.Get("codexOAuth.credentials");
                case "settings": return TextResources.Get("codexOAuth.settings");
                case "response": return TextResources.Get("codexOAuth.response");
                case "refresh": return TextResources.Get("codexOAuth.refresh");
                case "scope": return TextResources.Get("codexOAuth.scope");
                case "exchange": return TextResources.Get("codexOAuth.exchange");
                case "identity": return TextResources.Get("codexOAuth.identity");
                case "callback": return TextResources.Get("codexOAuth.callback");
                case "probe": return TextResources.Get("codexOAuth.probe");
                case "inference": return TextResources.Get("codexOAuth.inference");
                case "disconnect": return TextResources.Get("codexOAuth.disconnect");
                case "browserComplete": return TextResources.Get("codexOAuth.browserComplete");
                case "remove": return TextResources.Get("codexOAuth.remove");
                case "removeConfirm": return TextResources.Get("codexOAuth.removeConfirm");
                default: throw new ArgumentOutOfRangeException("key");
            }
        }
        internal static bool IsCodex(ConnectionSettings config) { return config!=null && config.Protocol==Protocol; }
        internal static string Mode(ConnectionSettings config)
        {
            string value=config.OAuthProxyMode;
            if(String.IsNullOrEmpty(value)||value=="system")return "system";
            if(value=="direct"||value=="manual")return value;
            throw new CodexOAuthException(CodexOAuthError.Proxy,"settings");
        }
        internal static HttpClient CreateClient(ConnectionSettings config)
        {
            string mode=Mode(config);
            var handler=new HttpClientHandler {AllowAutoRedirect=false,UseCookies=false,UseProxy=mode!="direct"};
            if(mode=="manual")handler.Proxy=new WebProxy(ProxyConfiguration.Endpoint(config.ProxyAddress),false);
            // With Proxy unset, HttpClientHandler honors the framework's default/system proxy.
            return new HttpClient(handler) { Timeout=TimeSpan.FromSeconds(45),MaxResponseContentBufferSize=2*1024*1024 };
        }
        internal static long Now { get { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); } }
        internal static Dictionary<string,object> Parse(string value)
        {
            try {
                var parsed=new JavaScriptSerializer { MaxJsonLength=2*1024*1024, RecursionLimit=40 }.DeserializeObject(value) as Dictionary<string,object>;
                if(parsed!=null)return parsed;
            } catch(ArgumentException) {} catch(InvalidOperationException) {}
            throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"response");
        }
        internal static object Field(Dictionary<string,object> obj,string key)
        { object value; return obj!=null&&obj.TryGetValue(key,out value)?value:null; }
        internal static string Str(Dictionary<string,object> obj,string key) { return Field(obj,key) as string ?? ""; }
        static long Number(Dictionary<string,object> obj,string key)
        { var value=Field(obj,key); return value is int?(int)value:value is long?(long)value:0; }
        internal static TextProviderSettings Account(ConnectionSettings connection)
        {
            if(connection==null || string.IsNullOrWhiteSpace(connection.AccountProviderId))
                throw new ApiException(Text("account"));
            return new TextProviderSettings{Id=connection.AccountProviderId,Connection=connection};
        }

        internal static Task AuthorizeMediaAsync(ConnectionSettings settings,HttpRequestMessage request,CancellationToken token)
        {return Default.SignMediaAsync(settings,request,token);}

        internal async Task SignMediaAsync(ConnectionSettings settings,HttpRequestMessage request,CancellationToken token)
        {
            var uri=request.RequestUri;
            if(uri==null || !uri.IsAbsoluteUri || uri.Scheme!="https" || uri.Host!="api.openai.com" || !uri.IsDefaultPort ||
                request.Method!=HttpMethod.Post || uri.Query.Length!=0 || uri.Fragment.Length!=0 || uri.UserInfo.Length!=0 || !(uri.AbsolutePath=="/v1/images/generations" || uri.AbsolutePath=="/v1/images/edits" ||
                uri.AbsolutePath=="/v1/audio/speech" || uri.AbsolutePath=="/v1/audio/transcriptions" || uri.AbsolutePath=="/v1/realtime/client_secrets"))
                throw new ApiException(TextResources.Get("modelSettings.subscription.officialEndpoint"));
            var lease=await LeaseAsync(Account(settings),settings.OAuthRegistrationId,token).ConfigureAwait(false);
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",lease.AccessToken);
        }

        internal static Task<CodexAccessLease> AcquireAsync(TextProviderSettings savedProvider,string expectedRegistrationId,CancellationToken cancel)
        { return Default.LeaseAsync(savedProvider,expectedRegistrationId,cancel); }
        internal async Task<CodexAccessLease> LeaseAsync(TextProviderSettings provider,string expected,CancellationToken token)
        {
            if(provider==null||!IsCodex(provider.Connection)||String.IsNullOrEmpty(expected)||provider.Connection.OAuthRegistrationId!=expected)
                throw new CodexOAuthException(CodexOAuthError.Reauthorize,"credentials");
            var config=provider.Connection.Copy();
            using(await store.LockAsync(expected,token).ConfigureAwait(false)) {
                var record=store.Read(AuthorizationAccounts.Owner(provider),expected);
                RequireScope(record.Scope);
                if(String.IsNullOrEmpty(record.AccessToken))throw new CodexOAuthException(CodexOAuthError.Reauthorize,"credentials");
                if(record.Expires<=Now+120 && Now>=record.EarliestRefresh) {
                    using(var client=clientFactory(config)) {
                        Dictionary<string,object> replacement;
                        try {
                            replacement=await TokenAsync(client,config,new Dictionary<string,string> {
                                {"grant_type","refresh_token"},{"refresh_token",record.RefreshToken},{"client_id",record.ClientId},{"resource",Resource}
                            },"refresh",token).ConfigureAwait(false);
                        } catch(CodexOAuthException e) {
                            if(e.Kind==CodexOAuthError.Reauthorize) { ClearTokens(record); store.Save(record); }
                            throw;
                        }
                        ApplyTokens(record,replacement,true);
                        store.Save(record);
                        RequireScope(record.Scope);
                    }
                }
                if(record.Expires<=Now)throw new CodexOAuthException(CodexOAuthError.Reauthorize,"refresh");
                string mode=Mode(config);
                return new CodexAccessLease { AccessToken=record.AccessToken, ExpiresUtc=DateTimeOffset.FromUnixTimeSeconds(record.Expires).UtcDateTime,
                    ProxyMode=mode, ProxyAddress=mode=="manual"?ProxyConfiguration.Endpoint(config.ProxyAddress).AbsoluteUri:"" };
            }
        }
        static void RequireScope(string scope)
        {
            if(!(scope??"").Split(' ').Contains(PlanScope))throw new CodexOAuthException(CodexOAuthError.PlanPermission,"scope");
        }
        internal static void ApplyTokens(CodexRegistration record,Dictionary<string,object> reply,bool refresh)
        {
            string access=Str(reply,"access_token"),renew=Str(reply,"refresh_token"),scope=Str(reply,"scope");
            long life=Number(reply,"expires_in");
            if(String.IsNullOrWhiteSpace(access)||String.IsNullOrWhiteSpace(renew)||access.Any(Char.IsWhiteSpace)||
                !String.Equals(Str(reply,"token_type"),"Bearer",StringComparison.OrdinalIgnoreCase)||life<=0||life>24*3600)
                throw new CodexOAuthException(CodexOAuthError.InvalidResponse,refresh?"refresh":"exchange");
            record.AccessToken=access; record.RefreshToken=renew; record.Expires=Now+life;
            record.EarliestRefresh=Number(reply,"earliest_refresh_at");
            if(!refresh||Field(reply,"scope")!=null)record.Scope=scope;
        }
        static void ClearTokens(CodexRegistration record)
        { record.AccessToken=record.RefreshToken=record.IdToken=""; record.Expires=0; }
        static async Task<Dictionary<string,object>> TokenAsync(HttpClient client,ConnectionSettings config,Dictionary<string,string> form,string stage,CancellationToken token)
        {
            using(var req=new HttpRequestMessage(HttpMethod.Post,Issuer+"/api/accounts/oauth/token") {Content=new FormUrlEncodedContent(form)})
            using(var res=await SendAsync(client,req,config,stage,token).ConfigureAwait(false))
                return Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
        }
        static CodexOAuthException Failure(string stage,int status,string code)
        {
            if(code=="subscription_sharing_usage_limit_exceeded")return new CodexOAuthException(CodexOAuthError.UsageLimit,stage);
            if(status==407)return new CodexOAuthException(CodexOAuthError.Proxy,stage);
            if(status==401||new[]{"invalid_grant","invalid_refresh_token","token_expired","refresh_token_expired","refresh_token_invalidated","refresh_token_reused"}.Contains(code))
                return new CodexOAuthException(CodexOAuthError.Reauthorize,stage);
            if(status==403||code=="access_denied")return new CodexOAuthException(CodexOAuthError.PlanPermission,stage);
            return new CodexOAuthException(status>=429?CodexOAuthError.Network:CodexOAuthError.InvalidResponse,stage);
        }
        static async Task<HttpResponseMessage> SendAsync(HttpClient client,HttpRequestMessage req,ConnectionSettings config,string stage,CancellationToken token,bool stream=false)
        {
            try {
                var res=await client.SendAsync(req,stream?HttpCompletionOption.ResponseHeadersRead:HttpCompletionOption.ResponseContentRead,token).ConfigureAwait(false);
                if(res.IsSuccessStatusCode)return res;
                using(res) {
                    string code="";
                    if((res.Content.Headers.ContentLength??0)<65536) {
                        try {
                            var body=Parse(await ReadErrorAsync(res,token).ConfigureAwait(false));
                            code=Field(body,"error") as string ?? Str(Field(body,"error") as Dictionary<string,object>,"code");
                        } catch(CodexOAuthException) {}
                    }
                    throw Failure(stage,(int)res.StatusCode,code);
                }
            } catch(OperationCanceledException) { token.ThrowIfCancellationRequested(); throw new CodexOAuthException(CodexOAuthError.Timeout,stage); }
            catch(HttpRequestException) { throw new CodexOAuthException(Mode(config)=="manual"?CodexOAuthError.Proxy:CodexOAuthError.Network,stage); }
        }
        static async Task<string> ReadErrorAsync(HttpResponseMessage res,CancellationToken token)
        {
            using(token.Register(res.Dispose))
            using(var body=await res.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using(var buffer=new MemoryStream()) {
                var bytes=new byte[4096];
                int read;
                while(buffer.Length<65536 && (read=await body.ReadAsync(bytes,0,bytes.Length,token).ConfigureAwait(false))>0)
                    buffer.Write(bytes,0,read);
                return Encoding.UTF8.GetString(buffer.ToArray());
            }
        }
        internal async Task ProbeAsync(ConnectionSettings config,CancellationToken token)
        {
            using(var client=clientFactory(config))
            using(var req=new HttpRequestMessage(HttpMethod.Get,Issuer+"/.well-known/openid-configuration"))
            using(var res=await SendAsync(client,req,config,"probe",token).ConfigureAwait(false)) {
                if(Str(Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false)),"issuer")!=Issuer)
                    throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"probe");
            }
        }
        internal async Task<List<KeyValuePair<string,string>>> ModelsAsync(TextProviderSettings provider,CancellationToken token,Dictionary<string,int> capacities=null)
        {
            var config=provider.Connection;
            var lease=await LeaseAsync(provider,config.OAuthRegistrationId,token).ConfigureAwait(false);
            using(var client=clientFactory(config))
            using(var req=new HttpRequestMessage(HttpMethod.Get,Resource+"/models")) {
                req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",lease.AccessToken);
                using(var res=await SendAsync(client,req,config,"models",token).ConfigureAwait(false)) {
                    var catalog=Parse(await res.Content.ReadAsStringAsync().ConfigureAwait(false));
                    var rows=Field(catalog,"models") as object[];
                    bool standard=rows==null;
                    if(standard)rows=Field(catalog,"data") as object[];
                    if(rows==null)throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"models");
                    var models=new List<KeyValuePair<string,string>>(); var seen=new HashSet<string>();
                    foreach(var item in rows) {
                        var row=item as Dictionary<string,object>; string slug=Str(row,standard?"id":"slug");
                        if((standard||Str(row,"visibility")=="list") && slug.Length>0 && slug.Length<=256 && seen.Add(slug))
                        {
                            models.Add(new KeyValuePair<string,string>(slug,Str(row,"display_name")));
                            int capacity=ModelContextCapacity.Read(row);
                            if(capacities!=null&&capacity>0)capacities[slug]=capacity;
                        }
                    }
                    return models;
                }
            }
        }
        internal Task TestInferenceAsync(TextProviderSettings provider,string model,CancellationToken token)
        {
            return ChatAsync(provider,model,new[]{new ChatMessage("user","Reply OK.")},null,token);
        }

        static object ResponseInput(ChatMessage message)
        {
            if(message.Role!="user"||message.Attachments==null||message.Attachments.Count==0)
                return new { role=message.Role, content=message.Content };
            var parts=new List<object>();
            if(!String.IsNullOrWhiteSpace(message.Content))
                parts.Add(new { type="input_text", text=message.Content });
            foreach(var attachment in ChatAttachment.Snapshot(message.Attachments))
            {
                if(attachment.MediaType=="text/plain")
                    parts.Add(new { type="input_text", text="["+attachment.Name+"]\n"+attachment.Text });
                else if(attachment.IsImage)
                    parts.Add(new { type="input_image", image_url="data:"+attachment.MediaType+";base64,"+attachment.Data, detail="auto" });
                else
                    parts.Add(new { type="input_file", filename=attachment.Name, file_data="data:"+attachment.MediaType+";base64,"+attachment.Data });
            }
            return new { role=message.Role, content=parts };
        }

        internal async Task<string> ChatAsync(TextProviderSettings provider,string model,IList<ChatMessage> messages,
            Action<string> onDelta,CancellationToken token,Action<int> onInputTokens=null)
        {
            if(String.IsNullOrWhiteSpace(model))throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"models");
            var config=provider.Connection;
            var lease=await LeaseAsync(provider,config.OAuthRegistrationId,token).ConfigureAwait(false);
            using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(token))
            using(var client=clientFactory(config))
            using(var req=new HttpRequestMessage(HttpMethod.Post,Resource+"/responses")) {
                client.Timeout=Timeout.InfiniteTimeSpan;
                req.Headers.Authorization=new AuthenticationHeaderValue("Bearer",lease.AccessToken);
                var input=messages.Where(message=>message.Role=="user"||message.Role=="assistant").Select(ResponseInput).ToArray();
                string instructions=String.Join("\n\n",messages.Where(message=>message.Role=="system").Select(message=>message.Content));
                var data=new Dictionary<string,object>{{"model",model},{"instructions",instructions},{"input",input},{"store",false},{"stream",true}};
                ThinkingStrengthSetting.ApplyResponses(config,data);
                req.Content=new StringContent(new JavaScriptSerializer { MaxJsonLength=32*1024*1024 }.Serialize(data),Encoding.UTF8,"application/json");
                try
                {
                using(var res=await SendAsync(client,req,config,"inference",deadline.Token,true).ConfigureAwait(false))
                using(var registration=deadline.Token.Register(res.Dispose))
                using(var reader=new StreamReader(await res.Content.ReadAsStreamAsync().ConfigureAwait(false))) {
                    string line; var dataLines=new StringBuilder(); var answer=new StringBuilder();
                    while((line=await reader.ReadLineAsync().ConfigureAwait(false))!=null) {
                        deadline.Token.ThrowIfCancellationRequested();
                        if(line.StartsWith("data:",StringComparison.Ordinal)) {
                            if(dataLines.Length+line.Length>2*1024*1024)break;
                            dataLines.AppendLine(line.Substring(5).TrimStart());
                        } else if(line.Length==0 && dataLines.Length!=0) {
                            var evt=Parse(dataLines.ToString()); dataLines.Clear();
                            string type=Str(evt,"type");
                            if(type=="response.output_text.delta"||type=="response.refusal.delta")
                            {
                                string delta=Str(evt,"delta");
                                if(delta.Length+answer.Length>2*1024*1024)break;
                                answer.Append(delta);
                                if(delta.Length>0&&onDelta!=null)onDelta(delta);
                            }
                            if(type=="response.completed")
                            {
                                if(answer.Length==0)break;
                                var response=Field(evt,"response") as Dictionary<string,object>;
                                var usage=Field(response,"usage") as Dictionary<string,object>;
                                int tokens;
                                if(onInputTokens!=null&&ContextUsageSnapshot.TryReadCount(Field(usage,"input_tokens"),out tokens))
                                    onInputTokens(tokens);
                                return answer.ToString();
                            }
                            if(type=="response.failed"||type=="response.incomplete"||type=="error") {
                                var response=Field(evt,"response") as Dictionary<string,object>;
                                string code=Str(Field(response??evt,"error") as Dictionary<string,object>,"code");
                                throw Failure("inference",400,code.Length==0?Str(evt,"code"):code);
                            }
                        }
                    }
                    throw new CodexOAuthException(CodexOAuthError.InvalidResponse,"inference");
                }
                }
                catch(Exception error)
                {
                    if(!deadline.IsCancellationRequested ||
                        !(error is IOException || error is ObjectDisposedException || error is OperationCanceledException ||
                          error is CodexOAuthException))throw;
                    token.ThrowIfCancellationRequested();
                    throw new CodexOAuthException(CodexOAuthError.Timeout,"inference");
                }
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class CodexOAuthTests
    {
        static void Check(bool value, string description)
        {
            if (!value) throw new Exception(description);
            Console.WriteLine("PASS " + description);
        }

        sealed class CopilotLoginFixture : HttpMessageHandler
        {
            internal int Polls, Profiles;
            internal HttpStatusCode? ProfileFailure;
            internal string ProfileJson="{\"id\":123,\"login\":\"fixture-login\"}";

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                var status=HttpStatusCode.OK;
                string json;
                switch(request.RequestUri.AbsolutePath)
                {
                    case "/login/device/code":
                        json="{\"device_code\":\"fixture-device\",\"user_code\":\"TEST-1234\",\"expires_in\":900,\"interval\":5,\"verification_uri\":\"https://github.com/login/device\"}";
                        break;
                    case "/login/oauth/access_token":
                        Polls++;
                        if(Polls==1)status=HttpStatusCode.BadGateway;
                        json=Polls==2?"{\"error\":\"authorization_pending\"}":"{\"access_token\":\"fixture-access\"}";
                        break;
                    case "/user":
                        Check(request.Headers.Authorization.Parameter=="fixture-access","profile request uses the completed device grant");
                        Profiles++;
                        status=ProfileFailure??(Profiles==1?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK);
                        json=ProfileJson;
                        break;
                    default: throw new Exception("Unexpected GitHub login request");
                }
                return Task.FromResult(new HttpResponseMessage(status){Content=new StringContent(json)});
            }
        }

        static async Task CopilotLoginAsync()
        {
            using(var server=new CopilotLoginFixture())
            {
                var copilot=new AuthorizationCopilot(_=>new HttpClient(server,false),(_,token)=>Task.CompletedTask);
                int copies=0;
                var record=await copilot.LoginAsync(new ConnectionSettings(),uri=>{
                    Check(copies==1 && uri.AbsoluteUri=="https://github.com/login/device","copy is attempted once before opening GitHub");
                },CancellationToken.None,code=>{
                    Check(code=="TEST-1234" && AuthorizationAccounts.Default.DeviceCode==code,"displayed user code is copied");
                    copies++;
                    throw new InvalidOperationException("Fixture clipboard unavailable");
                });
                Check(record.Id=="123" && record.Label=="fixture-login" && server.Polls==3 && server.Profiles==2,
                    "clipboard failure and transient GitHub responses do not prevent verified sign-in");
                Check(AuthorizationAccounts.Default.DeviceCode==null,"completed sign-in clears the displayed code");
                server.ProfileFailure=HttpStatusCode.Forbidden;
                try {
                    await copilot.LoginAsync(new ConnectionSettings(),_=>{},CancellationToken.None);
                    throw new Exception("Expected profile HTTP 403");
                }
                catch(ApiException error) {
                    Check(error.Code=="copilot-sign-in-identity" && error.Message.Contains("403"),"identity failure identifies GitHub sign-in and the HTTP status");
                }
                server.ProfileFailure=null;
                server.ProfileJson="<html>Unexpected profile response</html>";
                try {
                    await copilot.LoginAsync(new ConnectionSettings(),_=>{},CancellationToken.None);
                    throw new Exception("Expected invalid profile response");
                }
                catch(ApiException error) {
                    Check(error.Code=="copilot-sign-in-identity","invalid profile content identifies the GitHub identity stage");
                }
            }
        }

        static async Task Reject(Func<Task> run,CodexOAuthError kind)
        {
            try { await run(); } catch(CodexOAuthException e) { Check(e.Kind==kind,"reject "+kind); return; }
            throw new Exception("Expected failure "+kind);
        }
        sealed class IssuerFixture : HttpMessageHandler
        {
            internal readonly RSACryptoServiceProvider Key=new RSACryptoServiceProvider(2048,new CspParameters(24){Flags=CspProviderFlags.CreateEphemeralKey});
            internal readonly JavaScriptSerializer Json=new JavaScriptSerializer();
            internal Dictionary<string,string> Query;
            internal string NonceOverride,Scope=CodexOAuth.PlanScope,Subject="fixture-sub",StateOverride,Event="response.completed";
            internal int Exchanges,Refreshes,Requests;
            internal long Lifetime=3600;
            internal int IdLifetime=90;
            internal string Audience="oaiapp_fixture";
            internal bool BadSignature;
            internal Task Browser;
            internal string FirstHost;
            internal Dictionary<string,object> LastResponseRequest;
            internal static Dictionary<string,string> Fields(string query)
            {
                return query.TrimStart('?').Split('&').Select(s=>s.Split(new[]{'='},2)).ToDictionary(p=>WebUtility.UrlDecode(p[0]),p=>WebUtility.UrlDecode(p[1]));
            }
            internal void Open(Uri uri)
            {
                Query=Fields(uri.Query);Check(uri.GetLeftPart(UriPartial.Path)==CodexOAuth.Issuer+"/api/accounts/authorize","pinned authorization endpoint");
                if(FirstHost==null)FirstHost=Query["ext_agent_host_id"];
                Check(FirstHost==Query["ext_agent_host_id"],"stable host ID");
                var callback=new Uri(Query["redirect_uri"]); Check(callback.Host=="127.0.0.1"&&callback.AbsolutePath=="/auth/callback","loopback callback bound before browser");
                Browser=Task.Run(async ()=>{
                    using(var client=new HttpClient(new HttpClientHandler{UseProxy=false})){
                        try {using(await client.GetAsync(callback+"?code=fake&client_id=oaiapp_fixture&state="+(StateOverride??Query["state"]))){}}
                        catch(HttpRequestException) { }
                    }
                });
            }
            internal string Jwt()
            {
                string header=CodexOAuth.Base64Url(Encoding.UTF8.GetBytes(Json.Serialize(new{kid="test",alg="RS256"})));
                string claims=CodexOAuth.Base64Url(Encoding.UTF8.GetBytes(Json.Serialize(new {iss=CodexOAuth.Issuer,aud=Audience,sub=Subject,exp=CodexOAuth.Now+IdLifetime,iat=CodexOAuth.Now,nonce=NonceOverride??Query["nonce"],email="fixture@example.invalid"})));
                string part=header+"."+claims;
                var signature=Key.SignData(Encoding.ASCII.GetBytes(part),"SHA256");if(BadSignature)signature[0]^=1;
                return part+"."+CodexOAuth.Base64Url(signature);
            }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
            {
                Interlocked.Increment(ref Requests);
                string route=req.RequestUri.AbsolutePath;object result;
                if(route=="/api/accounts/oauth/token") {
                    var fields=Fields(await req.Content.ReadAsStringAsync());
                    Check(fields["client_id"]=="oaiapp_fixture"&&fields["resource"]==CodexOAuth.Resource,"issued client and resource for exchange");
                    if(fields["grant_type"]=="refresh_token") {
                        Check(fields["refresh_token"]=="fake-renew-1"&&!fields.ContainsKey("scope"),"rotating grant used once");
                        Interlocked.Increment(ref Refreshes); await Task.Delay(40,token);
                    } else {
                        Interlocked.Increment(ref Exchanges);
                        Check(fields["redirect_uri"]==Query["redirect_uri"],"callback URI matches exchange");
                        using(var hash=SHA256.Create())Check(CodexOAuth.Base64Url(hash.ComputeHash(Encoding.ASCII.GetBytes(fields["code_verifier"])))==Query["code_challenge"],"PKCE S256 matches verifier");
                    }
                    result=new {access_token="fake-access",refresh_token=Refreshes==0?"fake-renew-1":"fake-renew-2",token_type="Bearer",expires_in=Refreshes==0?Lifetime:3600,scope=Scope,id_token=Jwt()};
                } else if(route=="/.well-known/jwks.json") {
                    var key=Key.ExportParameters(false);
                    result=new { keys=new[]{new { kid="test", kty="RSA", n=CodexOAuth.Base64Url(key.Modulus), e=CodexOAuth.Base64Url(key.Exponent) }}};
                } else if(route=="/v1/models"){
                    Check(req.Headers.Authorization.Parameter=="fake-access","catalog uses scoped lease");
                    result=new { models=new[]{new {slug="second",display_name="Second",visibility="list",context_window=500000},new {slug="hidden",display_name="Hidden",visibility="hide",context_window=500000},new {slug="first",display_name="First",visibility="list",context_window=0}}};
                } else if(route=="/v1/responses"){
                    var body=CodexOAuth.Parse(await req.Content.ReadAsStringAsync());
                    LastResponseRequest=body;
                    Check((bool)body["stream"]&&!(bool)body["store"]&&body["input"] is object[],"subscription streaming request shape");
                    string content="data: {\"type\":\"response.output_text.delta\",\"delta\":\"OK\"}\n\n";
                    if(Event!=null)content+="data: "+Json.Serialize(new {type=Event,response=new{error=new{code="subscription_sharing_usage_limit_exceeded"},usage=new{input_tokens=1379,output_tokens=25}}})+"\n\n";
                    return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(content,Encoding.UTF8,"text/event-stream")};
                } else if(route=="/.well-known/openid-configuration")result=new{issuer=CodexOAuth.Issuer,revocation_endpoint=CodexOAuth.Issuer+"/revoke"};
                else if(route=="/revoke"){Check(Fields(await req.Content.ReadAsStringAsync())["token_type_hint"]=="refresh_token","revokes refresh token");result=new{};}
                else throw new Exception("Unrecognized fixture request route");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Serialize(result),Encoding.UTF8,"application/json")};
            }
        }
        static async Task ExerciseAsync()
        {
            var folder=Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"deskpet-codex-"+Guid.NewGuid().ToString("N")));
            var store=new CodexOAuthStore(folder.FullName);var server=new IssuerFixture();
            var provider=new TextProviderSettings {BrandId="codex",Connection=new ConnectionSettings{Protocol=CodexOAuth.Protocol}};
            var auth=new CodexOAuth(store,c=>new HttpClient(server,false));
            var token=CancellationToken.None;
            try {
                await DefaultProxyRoutingAsync();
                await ProxyAsync(store);
                var shortLogin=new CodexOAuth(store,c=>new HttpClient(server,false),TimeSpan.FromMilliseconds(100));
                await Reject(()=>shortLogin.LoginAsync(provider,true,uri=>{},token),CodexOAuthError.Timeout);
                Check(server.Exchanges==0,"missing callback never exchanges a code");
                server.StateOverride="wrong";
                await Reject(()=>auth.LoginAsync(provider,true,server.Open,token),CodexOAuthError.Callback);
                Check(server.Exchanges==0,"state failure precedes token exchange");
                server.StateOverride=null;server.NonceOverride="wrong";
                await Reject(()=>auth.LoginAsync(provider,true,server.Open,token),CodexOAuthError.InvalidResponse);
                server.NonceOverride=null; server.Lifetime=10;
                server.IdLifetime=-5;
                await Reject(()=>auth.LoginAsync(provider,true,server.Open,token),CodexOAuthError.InvalidResponse);
                server.IdLifetime=90;server.Audience="other-client";
                await Reject(()=>auth.LoginAsync(provider,true,server.Open,token),CodexOAuthError.InvalidResponse);
                server.Audience="oaiapp_fixture";server.BadSignature=true;
                await Reject(()=>auth.LoginAsync(provider,true,server.Open,token),CodexOAuthError.InvalidResponse);
                server.BadSignature=false;
                var authorized=await auth.LoginAsync(provider,true,server.Open,token);provider.Connection.OAuthRegistrationId=authorized.RegistrationId;
                Check(server.Query["client_id"]=="dynamic_agent_client","new registration uses dynamic client");
                Check(!Encoding.UTF8.GetString(File.ReadAllBytes(folder.GetFiles("*.bin").Single().FullName)).Contains("fake-renew"),"credentials are protected at rest");
                var leases=await Task.WhenAll(Enumerable.Range(0,5).Select(n=>auth.LeaseAsync(provider,authorized.RegistrationId,token)));
                Check(server.Refreshes==1&&leases.All(l=>l.AccessToken=="fake-access"),"concurrent refresh rotates only once");
                provider.Connection.AccountProviderId=provider.Id;
                foreach(string path in new[]{"audio/speech","audio/transcriptions","images/generations","images/edits","realtime/client_secrets"})
                    using(var media=new HttpRequestMessage(HttpMethod.Post,CodexOAuth.Resource+"/"+path)) {
                        await auth.SignMediaAsync(provider.Connection,media,token);
                        Check(media.Headers.Authorization!=null && media.Headers.Authorization.Parameter=="fake-access","scoped media authorization");
                    }
                foreach(string address in new[]{"https://example.invalid/v1/audio/speech","https://api.openai.com:444/v1/audio/speech",
                    "https://api.openai.com/v1/audio/speech?redirect=bad","https://api.openai.com/v1/other"})
                    using(var media=new HttpRequestMessage(HttpMethod.Post,address)) {
                        try {await auth.SignMediaAsync(provider.Connection,media,token); throw new Exception("Untrusted media request accepted");}
                        catch(ApiException) {Check(media.Headers.Authorization==null,"untrusted media request has no bearer token");}
                    }
                var windows=new Dictionary<string,int>();
                var models=await auth.ModelsAsync(provider,token,windows);Check(models.Select(m=>m.Key).SequenceEqual(new[]{"second","first"}),"model catalog preserves visible server ordering");
                Check(windows.Count==1&&windows["second"]==500000,"catalog records capacity only for visible models with valid metadata");
                provider.ModelContextWindows=windows;
                await auth.TestInferenceAsync(provider,"second",token);
                await ChatSessionAsync(auth,server,provider);
                server.Event=null;await Reject(()=>auth.TestInferenceAsync(provider,"second",token),CodexOAuthError.InvalidResponse);
                server.Event="response.failed";await Reject(()=>auth.TestInferenceAsync(provider,"second",token),CodexOAuthError.UsageLimit);
                var wrongProvider=provider.Copy();wrongProvider.Id="different";
                await Reject(()=>auth.LeaseAsync(wrongProvider,authorized.RegistrationId,token),CodexOAuthError.Reauthorize);
                await Reject(()=>auth.LeaseAsync(provider,"different",token),CodexOAuthError.Reauthorize);
                server.Subject="other";
                await Reject(()=>auth.LoginAsync(provider,false,server.Open,token),CodexOAuthError.InvalidResponse);
                Check(server.Query["client_id"]=="oaiapp_fixture"&&!server.Query.ContainsKey("agent_name_hint"),"reauthorization uses exact saved client");
                server.Subject="fixture-sub";server.Scope="openid";
                await Reject(()=>auth.LoginAsync(provider,false,server.Open,token),CodexOAuthError.PlanPermission);
                Check((await auth.LeaseAsync(provider,authorized.RegistrationId,token)).AccessToken=="fake-access","rejected reauthorization preserves previous grant");
                var other=provider.Copy();other.Id="another-provider";other.Connection.OAuthRegistrationId=null;
                var limited=await auth.LoginAsync(other,true,server.Open,token);other.Connection.OAuthRegistrationId=limited.RegistrationId;
                await Reject(()=>auth.LeaseAsync(other,limited.RegistrationId,token),CodexOAuthError.PlanPermission);
                using(var cancel=new CancellationTokenSource()) {
                    Uri callback=null;int previous=server.Exchanges;
                    try { await auth.LoginAsync(provider,true,uri=>{callback=new Uri(IssuerFixture.Fields(uri.Query)["redirect_uri"]);cancel.Cancel();},cancel.Token);throw new Exception("Missing cancellation"); }
                    catch(OperationCanceledException){}
                    using(var http=new HttpClient(new HttpClientHandler{UseProxy=false})) {
                        try {using(await http.GetAsync(callback)){}throw new Exception("Canceled listener remained reachable");}
                        catch(HttpRequestException){}
                    }
                    Check(server.Exchanges==previous,"late callback cannot exchange canceled code");
                }
                Check(await auth.DisconnectAsync(provider,token),"revocation confirmed");
                await Reject(()=>auth.LeaseAsync(provider,authorized.RegistrationId,token),CodexOAuthError.Reauthorize);
            } finally {server.Key.Dispose();folder.Delete(true);}
        }

        sealed class NoNativeChat : IConversationApi,IReplySpeech
        {
            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken token){throw new Exception("Unexpected API-key chat request");}
            public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] wav,CancellationToken token){throw new Exception("Unexpected transcription");}
            public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string content,CancellationToken token){throw new Exception("Unexpected speech synthesis");}
            public Task SpeakAsync(string reply,PetSettings settings,CancellationToken token){throw new Exception("Unexpected speech playback");}
            public void SetVolume(int volume){}
            public void Stop(){}
            public void Dispose(){}
        }

        static async Task ChatSessionAsync(CodexOAuth auth,IssuerFixture server,TextProviderSettings provider)
        {
            provider.Models.Add("second");
            var settings=new PetSettings { AgentEnabled=false,ReadReplies=false,SystemPrompt="Fixture companion" };
            settings.TextProviders.Add(provider);
            var offline=new NoNativeChat();
            using(var session=new ConversationSession(offline,offline,()=>null,null))
            {
                session.SubscriptionService=auth;
                var kernel=new AgentSessionModel("chat","unassigned","chat");
                session.ConfigureKernelSession(kernel,null);
                session.History.Commit("Earlier question","Earlier reply");
                session.SetCodexChatBinding(provider,"second");
                await session.SendTextAsync("继续聊天",settings,"Fixture",attachments:new[]{ChatAttachment.FromText("notes.txt","fixture notes")});
                var reply=session.History.Messages.Last();
                var body=server.LastResponseRequest;
                var inputs=((object[])body["input"]).Cast<Dictionary<string,object>>().ToList();
                var parts=((object[])inputs.Last()["content"]).Cast<Dictionary<string,object>>().ToList();
                Check(reply.Status=="complete"&&reply.Content=="OK"&&!reply.WorkMode&&session.CurrentAgentTask==null,
                    "subscription reaches chat through the normal session without an API key or a work runtime");
                Check((string)body["model"]=="second"&&((string)body["instructions"]).Contains("Fixture companion")&&
                    inputs.Any(item=>(string)item["role"]=="assistant"&&Equals(item["content"],"Earlier reply"))&&
                    parts.Any(part=>((string)part["text"]).Contains("fixture notes"))&&!body.ContainsKey("tools"),
                    "subscription chat sends the selected model, role history, attachments and companion instructions");
                Check(kernel.Codex==null,"chat selection leaves the work binding untouched");
                var usage=session.CurrentContextUsage;
                Check(usage!=null&&usage.Reported&&usage.Model=="second"&&usage.Tokens==1379&&usage.Capacity==500000,
                    "the subscription chat publishes its own reported input usage and model capacity");
                session.SetCodexChatBinding(null,null);
                Check(session.SubscriptionBinding(false)==null,"ordinary providers can be selected again in an existing chat");
            }
        }
        sealed class FixedProxy : IWebProxy
        {
            readonly Uri address;
            internal FixedProxy(Uri address) { this.address=address; }
            public ICredentials Credentials { get; set; }
            public Uri GetProxy(Uri destination) { return address; }
            public bool IsBypassed(Uri host) { return false; }
        }
        static async Task ReplyRouteAsync(System.Net.Sockets.TcpListener listener,string body,CancellationToken cancel)
        {
            try {
                using(var socket=await listener.AcceptTcpClientAsync())
                using(cancel.Register(socket.Close))
                using(var stream=socket.GetStream())
                using(var reader=new StreamReader(stream,Encoding.ASCII)) {
                    string line;int length=0;
                    while((line=await reader.ReadLineAsync())!=null && line.Length!=0) {
                        length+=line.Length;if(length>16384)throw new IOException("Fixture request too large");
                    }
                    byte[] response=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: "+body.Length+"\r\n\r\n"+body);
                    await stream.WriteAsync(response,0,response.Length,cancel);
                }
            } catch(System.Net.Sockets.SocketException) { if(!cancel.IsCancellationRequested)throw; }
            catch(ObjectDisposedException) { if(!cancel.IsCancellationRequested)throw; }
        }
        static async Task DefaultProxyRoutingAsync()
        {
            var origin=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
            var proxy=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);
            var previous=WebRequest.DefaultWebProxy;
            origin.Start();proxy.Start();
            using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(10))) {
                var originReply=ReplyRouteAsync(origin,"origin",stop.Token);
                var proxyReply=ReplyRouteAsync(proxy,"default-proxy",stop.Token);
                try {
                    WebRequest.DefaultWebProxy=new FixedProxy(new Uri("http://127.0.0.1:"+((IPEndPoint)proxy.LocalEndpoint).Port));
                    string target="http://127.0.0.1:"+((IPEndPoint)origin.LocalEndpoint).Port+"/routing";
                    using(var client=CodexOAuth.CreateClient(new ConnectionSettings{OAuthProxyMode="system"}))
                    using(var response=await client.GetAsync("http://deskpet-proxy-fixture.invalid/routing",stop.Token))
                        Check(await response.Content.ReadAsStringAsync()=="default-proxy","system mode honors the framework default proxy route");
                    using(var client=CodexOAuth.CreateClient(new ConnectionSettings{OAuthProxyMode="direct"}))
                    using(var response=await client.GetAsync(target,stop.Token))
                        Check(await response.Content.ReadAsStringAsync()=="origin","direct mode bypasses the framework default proxy");
                } finally {
                    WebRequest.DefaultWebProxy=previous;
                    stop.Cancel();origin.Stop();proxy.Stop();
                    if(!Task.WaitAll(new[]{originReply,proxyReply},5000))throw new TimeoutException("Proxy fixture cleanup timed out");
                }
            }
        }
        static async Task ProxyAsync(CodexOAuthStore store)
        {
            var proxy=new System.Net.Sockets.TcpListener(IPAddress.Loopback,0);proxy.Start();
            try {
                string address="127.0.0.1:"+((IPEndPoint)proxy.LocalEndpoint).Port;
                var manual=new ConnectionSettings {OAuthProxyMode="manual",ProxyAddress=address};
                var route=new CodexOAuth(store,CodexOAuth.CreateClient);
                using(var stop=new CancellationTokenSource(TimeSpan.FromSeconds(8))) {
                    var reply=Task.Run(async ()=>{
                        using(var client=await proxy.AcceptTcpClientAsync())
                        using(var stream=client.GetStream()) {
                            var buffer=new byte[8192];int length=await stream.ReadAsync(buffer,0,buffer.Length,stop.Token);
                            Check(Encoding.ASCII.GetString(buffer,0,length).StartsWith("CONNECT auth.openai.com:443 "),"manual probe uses configured HTTP proxy");
                            byte[] refusal=Encoding.ASCII.GetBytes("HTTP/1.1 407 Proxy Authentication Required\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
                            await stream.WriteAsync(refusal,0,refusal.Length,stop.Token);
                        }
                    });
                    await Reject(()=>route.ProbeAsync(manual,stop.Token),CodexOAuthError.Proxy);
                    await reply;
                }
                proxy.Stop();
                await Reject(()=>route.ProbeAsync(manual,CancellationToken.None),CodexOAuthError.Proxy);
            } finally {proxy.Stop();}
        }
        const string UsageWorkspace="ec1cb58a-9081-418b-8286-0a8f58c0ace8";
        const string UsageEmail="fixture@example.invalid";

        static int UsageFixture(string scenario)
        {
            const string endpoint="failed to fetch codex rate limits: GET https://chatgpt.com/backend-api/wham/usage failed: ";
            var serializer=new JavaScriptSerializer();
            bool renewed=false,connected=false;
            int reads=0;
            string line;
            while((line=Console.ReadLine())!=null)
            {
                var request=serializer.Deserialize<Dictionary<string,object>>(line);
                var id=CodexRpcPeer.Value(request,"id");
                object result=null,error=null;
                switch(CodexRpcPeer.String(request,"method"))
                {
                    case "account/read":
                        if(Equals(CodexRpcPeer.Value(CodexRpcPeer.Object(request,"params"),"refreshToken"),true))
                        {
                            if(renewed || scenario=="direct" || scenario=="forbidden" || scenario=="unlinked")return 2;
                            renewed=true;
                        }
                        result=new { account=new { type="chatgpt",email=UsageEmail,planType="plus" },
                            workspaceRouting=new { chatgptAccountId=renewed && scenario=="replaced"?Guid.Empty.ToString():UsageWorkspace } };
                        break;
                    case "account/rateLimits/read":
                        reads++;
                        if(scenario=="unlinked")error=new { code=-32600,message="chatgpt authentication required to read rate limits" };
                        else if(scenario=="forbidden")error=new { code=-32603,message=endpoint+"403 Forbidden; body=failed: 401 Unauthorized (fixture details)" };
                        else if(scenario!="direct" && !connected && (!renewed || scenario=="permanent" || scenario=="reconnect"))
                            error=new { code=-32603,message=endpoint+"401 Unauthorized; body=fixture details" };
                        else if(reads>1 && scenario=="replaced")return 3;
                        else result=new { accountId=UsageWorkspace,rateLimits=new { primary=new { usedPercent=27,windowDurationMins=300,resetsAt=1893456000 } },
                            rateLimitResetCredits=new { availableCount=2 } };
                        break;
                    case "account/login/start":
                        if(scenario!="reconnect" || !renewed || reads!=2)return 4;
                        result=new { type="chatgpt",loginId="fixture-login",authUrl="https://auth.openai.com/fixture" };
                        break;
                    case "fixture/browser-opened":
                        connected=true;
                        Console.WriteLine(serializer.Serialize(new { method="account/login/completed",@params=new { loginId="fixture-login",success=true } }));
                        continue;
                    default: return 5;
                }
                Console.WriteLine(serializer.Serialize(error==null?(object)new { id,result }:new { id,error }));
            }
            return 0;
        }

        static async Task<AuthorizationUsage> UsageFromFixture(string scenario)
        {
            var start=new ProcessStartInfo(typeof(CodexOAuthTests).Assembly.Location,"--codex-usage-fixture "+scenario)
                { UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetTempPath() };
            using(var peer=new CodexRpcPeer(start))
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5)))
            {
                var method=typeof(CodexUsageConnection).GetMethod("ReadSessionAsync",BindingFlags.Static|BindingFlags.NonPublic);
                var registration=new CodexRegistration { Email=UsageEmail };
                Action<Uri> open=scenario=="reconnect"?(Action<Uri>)(uri=>peer.Notify("fixture/browser-opened")):null;
                return await (Task<AuthorizationUsage>)method.Invoke(null,new object[]{peer,registration,Path.GetTempPath(),true,
                    Guid.Parse(UsageWorkspace),open,(Action)(()=>{}),(Action)(()=>{}),timeout.Token});
            }
        }

        static async Task UsageRefreshAsync()
        {
            var direct=await UsageFromFixture("direct");
            Check(direct.StatusKey==null && direct.Rows.Single().RemainingPercent==73 && direct.ResetCards==2,
                "Codex quota reads the verified workspace directly");
            direct.RefreshedAt=DateTimeOffset.UtcNow.AddHours(-1);
            var failed=direct.Failure("refreshFailed");
            Check(failed.Stale && failed.RefreshedAt==direct.RefreshedAt,"a failed Codex refresh preserves the last quota as stale");
            var recovered=(await UsageFromFixture("expired")).CompleteRefresh(failed);
            Check(recovered.StatusKey==null && !recovered.Stale && recovered.RefreshedAt>failed.RefreshedAt &&
                recovered.Rows.Single().RemainingPercent==73 && recovered.ResetCards==2,
                "Codex quota renews an expired token and replaces a failed cached refresh with fresh quota");
            var reconnected=await UsageFromFixture("reconnect");
            Check(reconnected.StatusKey==null && reconnected.Rows.Single().RemainingPercent==73,
                "an explicit reconnect opens the official login and updates verified quota");
            foreach(string scenario in new[]{"unlinked","permanent"})
                Check((await UsageFromFixture(scenario)).StatusKey=="usageConnectionNeeded",
                    "Codex quota requests the separate login after "+scenario);
            Check((await UsageFromFixture("replaced")).StatusKey=="differentAccount","Codex quota rejects a changed workspace after renewal");
            try { await UsageFromFixture("forbidden"); throw new Exception("Codex accepted a forbidden usage request"); }
            catch(ApiException error) { Check(error.Code=="codex_rpc_rejected" && !error.Message.Contains("fixture details"),"Codex keeps other RPC failures generic and private"); }
        }

        sealed class PendingHarnessLogin : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                const string init="{\"authorize_id\":\"fixture-authorize\",\"authorize_url\":\"https://platform.deepseek.com/dsh/authorize\",\"expires_in\":60}";
                var path=request.RequestUri.AbsolutePath;
                if(path!="/auth-api/v0/dsh/auth_init" && path!="/auth-api/v0/dsh/auth_cancel")throw new Exception("Unexpected Harness request");
                string data=path.EndsWith("auth_init",StringComparison.Ordinal)?init:"{}";
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content=new StringContent(
                    "{\"code\":0,\"data\":{\"biz_code\":0,\"biz_data\":"+data+"}}") });
            }
        }

        static void WriteAccountFixture(string root,AuthorizationLocalRecord record)
        {
            string directory=Directory.CreateDirectory(Path.Combine(root,record.Protocol)).FullName;
            byte[] clear=Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(record));
            File.WriteAllBytes(Path.Combine(directory,CodexOAuthStore.Digest(record.Id)+".bin"),SecretProtection.Protect(clear));
        }

        static async Task SubscriptionAccountChangesAsync()
        {
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"auth-fixture-"+Guid.NewGuid().ToString("N"));
            const string variable="DESKPET_XAI_OAUTH_CLIENT_ID", clientId="deskpet-review-fixture", subject="xai-subject";
            string previousClient=Environment.GetEnvironmentVariable(variable);
            try
            {
                var auth=new AuthorizationAccounts(root,new DeepSeekHarnessAuth(_=>new HttpClient(new PendingHarnessLogin()),()=>"fixture-device"));
                const string antigravity="antigravity-cli";
                WriteAccountFixture(root,new AuthorizationLocalRecord { Protocol=antigravity,Id="antigravity",Label="fixture" });
                var provider=AuthorizationAccounts.DefaultProvider(antigravity);
                Check(!await auth.DisconnectAsync(provider,"antigravity",CancellationToken.None) && auth.Accounts(provider).Length==0 &&
                    AuthorizationAccounts.LocalDisconnectNotice(antigravity).Contains("Antigravity"),
                    "Antigravity detaches the local record and reports the shared sign-in accurately");

                Environment.SetEnvironmentVariable(variable,clientId);
                string xaiId=CodexOAuthStore.Digest(clientId+"\n"+subject);
                WriteAccountFixture(root,new AuthorizationLocalRecord { Protocol=XaiDeviceOAuth.Protocol,Id=xaiId,Identity=subject,
                    AccessToken="fixture-token",ExpiresAt=DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds() });
                using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(10)))
                {
                    var opened=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    var signIn=auth.LoginAsync(AuthorizationAccounts.DefaultProvider(DeepSeekHarnessAuth.Protocol),true,
                        _=>opened.TrySetResult(true),cancel.Token);
                    try
                    {
                        Check(await Task.WhenAny(opened.Task,signIn)==opened.Task,"synthetic Harness login opens its browser prompt");
                        using(var refresh=new CancellationTokenSource(TimeSpan.FromSeconds(2)))
                        {
                            var usage=await auth.RefreshAsync(AuthorizationAccounts.DefaultProvider(XaiDeviceOAuth.Protocol),xaiId,refresh.Token);
                            Check(usage.StatusKey=="unknownUsage" && !signIn.IsCompleted,"existing xAI grant works during an unrelated browser login");
                        }
                    }
                    finally
                    {
                        cancel.Cancel();
                    }
                    try { await signIn; }
                    catch(OperationCanceledException) { }
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable,previousClient);
                if(Directory.Exists(root))Directory.Delete(root,true);
            }
        }

        [STAThread] public static int Main(string[] args)
        {
            if(args.Length==2 && args[0]=="--codex-usage-fixture")return UsageFixture(args[1]);
            try
            {
                var native = new TextProviderSettings { Name="OpenAI", Connection=new ConnectionSettings { BaseUrl="https://api.openai.com/v1", Model="native" } };
                var subscription = new TextProviderSettings { BrandId="codex", Name="Codex", Connection=new ConnectionSettings { Protocol="codex-oauth", Model="subscription" } };
                var settings = new PetSettings { Text=native.Connection.Copy(), ActiveTextProviderId=native.Id };
                settings.TextProviders.Add(native);
                settings.TextProviders.Add(subscription);
                settings.EnsureTextProviders();
                Check(subscription.BrandId=="codex","Codex brand survives normalization");
                Check(settings.SelectTextModel(subscription.Id,"subscription") && settings.ActiveTextProviderId==subscription.Id && settings.Text.AccountProviderId==subscription.Id,"subscription selection applies its owning provider");
                var registered = new AuthorizationAccount { Id="fixture-registration", ProviderId="auth-owner", Label="fixture", SignedIn=true };
                AuthorizationAccounts.Bind(subscription,registered);
                Check(subscription.Connection.AccountProviderId==subscription.Id && subscription.Connection.AuthorizationProviderId==registered.ProviderId &&
                    subscription.Copy().Connection.OAuthRegistrationId==registered.Id,"authorization storage owner is separate from the model route");
                var otherSubscription=subscription.Connection.Copy();
                otherSubscription.OAuthRegistrationId="other-registration";
                var sameCatalog=typeof(TextProviderEditor).GetMethod("SameCatalog",BindingFlags.Static|BindingFlags.NonPublic);
                Check(!(bool)sameCatalog.Invoke(null,new object[] { subscription.Connection,otherSubscription }),
                    "switching the account invalidates the cached model catalog");
                var usage=CodexUsageConnection.Parse(CodexOAuth.Parse("{\"rateLimits\":{\"primary\":{\"usedPercent\":100,\"windowDurationMins\":300}},\"rateLimitResetCredits\":{\"availableCount\":0}}"));
                Check(usage.Rows.Single().RemainingPercent==0 && usage.ResetCards==0,"zero remaining allowance and zero reset cards are actual values");
                var partialBuckets=CodexUsageConnection.Parse(CodexOAuth.Parse("{\"rateLimits\":{\"primary\":{\"usedPercent\":25}},"+
                    "\"rateLimitsByLimitId\":{\"codex\":{\"primary\":null},\"other\":{\"primary\":{\"usedPercent\":60}}}}"));
                Check(partialBuckets.Rows.Select(row=>row.RemainingPercent).SequenceEqual(new double?[] {75,40}),
                    "an incomplete multi-bucket response preserves the primary Codex quota and other returned quotas");
                Check(CodexUsageConnection.Parse(CodexOAuth.Parse("{}")).ResetCards==null,"missing reset cards are unknown");
                var cards=CodexUsageConnection.Parse(CodexOAuth.Parse("{\"rateLimitResetCredits\":{\"availableCount\":2,\"credits\":["+
                    "{\"status\":\"redeemed\",\"expiresAt\":\"2090-01-01T00:00:00Z\"},"+
                    "{\"status\":\"available\",\"expiresAt\":\"2090-02-01T00:00:00Z\"}]}}"));
                Check(cards.ResetCards==2&&cards.ResetCardExpiry.Value.Month==2,"reset card expiry uses available cards while count remains authoritative");
                var workspace=Guid.NewGuid();
                var codexRecord=new CodexRegistration{IdToken="fixture",Email="fixture@example.com",
                    RegistrationId=CodexOAuthStore.Digest(Guid.NewGuid().ToString("D"))};
                Check(CodexUsageConnection.ReadAsync(codexRecord,new ConnectionSettings(),null,CancellationToken.None)
                    .GetAwaiter().GetResult().StatusKey=="usageConnectionNeeded",
                    "a signed-in registration without a workspace awaits an explicit Codex usage connection");
                Check(CodexUsageConnection.CanConnect(codexRecord),"a verified SIWC email can connect to Codex without an SIWC workspace");
                var modernAccount=CodexOAuth.Parse("{\"account\":{\"type\":\"chatgpt\",\"email\":\"FIXTURE@example.com\"},"+
                    "\"workspaceRouting\":{\"chatgptAccountId\":\""+workspace.ToString("B").ToUpperInvariant()+"\"}}");
                Guid selectedWorkspace;
                Check(CodexUsageConnection.TryGetSelectedWorkspace(modernAccount,null,codexRecord.Email,out selectedWorkspace) && selectedWorkspace==workspace,
                    "first Codex usage login verifies the email and resolves the selected workspace");
                Check(!CodexUsageConnection.TryGetSelectedWorkspace(modernAccount,null,"different@example.com",out selectedWorkspace),
                    "an otherwise valid Codex workspace cannot be linked to a different email");
                var oldAccount=CodexOAuth.Parse("{\"account\":{\"type\":\"chatgpt\",\"email\":\"fixture@example.com\"}}");
                Check(!CodexUsageConnection.TryGetSelectedWorkspace(oldAccount,null,codexRecord.Email,out selectedWorkspace),
                    "an older account response alone has no selected workspace to link");
                var activeSession=CodexOAuth.Parse("{\"activeSessionId\":\"active-fixture\",\"sessions\":["+
                    "{\"sessionId\":\"inactive-fixture\",\"email\":\"fixture@example.com\",\"isActive\":false,\"selectedWorkspaceAccountId\":\""+Guid.NewGuid()+"\"},"+
                    "{\"sessionId\":\"active-fixture\",\"email\":\"fixture@example.com\",\"isActive\":true,\"selectedWorkspaceAccountId\":\""+workspace+"\"}]}");
                Check(CodexUsageConnection.TryGetSelectedWorkspace(oldAccount,activeSession,codexRecord.Email,out selectedWorkspace) && selectedWorkspace==workspace,
                    "older account replies can use the official active session's selected workspace when available");
                oldAccount["workspaceRouting"]=null;
                Check(!CodexUsageConnection.TryGetSelectedWorkspace(oldAccount,activeSession,codexRecord.Email,out selectedWorkspace),
                    "an explicit null workspace on modern runtimes cannot be replaced by a compatibility response");
                codexRecord.WorkspaceId=workspace.ToString("D");
                Check(CodexUsageConnection.CanConnect(codexRecord),"registration with a known SIWC workspace can connect to Codex usage");
                codexRecord.WorkspaceId="unrecognized-workspace";
                Check(!CodexUsageConnection.CanConnect(codexRecord),"a malformed registered workspace cannot be replaced by connecting another workspace");
                Check(CodexUsageConnection.MatchesReportedWorkspace(CodexOAuth.Parse("{}"),workspace),"legacy app server relies on the forced workspace");
                Check(!CodexUsageConnection.MatchesReportedWorkspace(CodexOAuth.Parse("{\"workspaceRouting\":null}"),workspace),
                    "an explicit missing workspace from a modern runtime cannot be used for quota");
                Check(CodexUsageConnection.MatchesReportedWorkspace(
                    CodexOAuth.Parse("{\"workspaceRouting\":{\"chatgptAccountId\":\""+workspace+"\"}}"),workspace),"reported workspace matches the registered workspace");
                Check(!CodexUsageConnection.MatchesReportedWorkspace(
                    CodexOAuth.Parse("{\"workspaceRouting\":{\"chatgptAccountId\":\""+Guid.NewGuid()+"\"}}"),workspace),"a different reported workspace prevents usage access");
                Check(CodexUsageConnection.MatchesUsageWorkspace(CodexOAuth.Parse("{}"),workspace),
                    "historical quota data can use the independently confirmed workspace without a snapshot account ID");
                Check(!CodexUsageConnection.MatchesUsageWorkspace(CodexOAuth.Parse("{\"accountId\":\""+Guid.NewGuid()+"\"}"),workspace),
                    "a quota snapshot tagged for another workspace is never accepted");
                UsageRefreshAsync().GetAwaiter().GetResult();
                Uri avatar;
                Check(AuthorizationAvatar.GitHubProfile("123",null)=="https://avatars.githubusercontent.com/u/123?s=80",
                    "an existing Copilot credential can display the public avatar for its verified numeric account");
                Check(AuthorizationAvatar.GitHubProfile("123","https://avatars.githubusercontent.com/u/456?v=4")==
                    "https://avatars.githubusercontent.com/u/123?s=80","a reported GitHub avatar for another account is ignored");
                Check(!AuthorizationAvatar.TryGetUri("copilot-cli","http://avatars.githubusercontent.com/u/123",out avatar) &&
                    !AuthorizationAvatar.TryGetUri("codex-oauth","https://127.0.0.1/avatar",out avatar) &&
                    AuthorizationAvatar.TryGetUri("codex-oauth","https://lh3.googleusercontent.com/avatar",out avatar),
                    "account avatars use approved HTTPS profile-image origins");
                var grokPrompt=new SubscriptionCli.GrokDeviceOutput();
                string grokUserCode;Uri grokPage;
                Check(!grokPrompt.Read("https://accounts.x.ai.evil/oauth2/device?user_code=TEST-1234",out grokUserCode,out grokPage) &&
                    !grokPrompt.Read("https://auth.x.ai/oauth2/device?user_code=TEST-1234&next=evil",out grokUserCode,out grokPage),
                    "Grok device prompts reject third-party hosts and unexpected query parameters");
                Check(grokPrompt.Read("  https://accounts.x.ai/oauth2/device?user_code=TEST-1234",out grokUserCode,out grokPage) &&
                    grokUserCode=="TEST-1234" && grokPage.Host=="accounts.x.ai" &&
                    !grokPrompt.Read("TEST-1234",out grokUserCode,out grokPage),
                    "Grok complete links publish and copy the one-time code once");
                var grokSplit=new SubscriptionCli.GrokDeviceOutput();
                Check(!grokSplit.Read("https://auth.x.ai/oauth2/device",out grokUserCode,out grokPage) &&
                    grokSplit.Read("  TEST-1234",out grokUserCode,out grokPage) && grokUserCode=="TEST-1234" &&
                    grokPage.Host=="auth.x.ai","Grok runtimes can return a separate verification URL and device code");
                CopilotLoginAsync().GetAwaiter().GetResult();
                ExerciseAsync().GetAwaiter().GetResult();
                SubscriptionAccountChangesAsync().GetAwaiter().GetResult();
                return 0;
            }
            catch(Exception error) { Console.Error.WriteLine(error.GetType().Name+" "+error.Message+" "+error.StackTrace); return 1; }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class ProviderProtocolTests
    {
        static void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
        static ConnectionSettings Config(string url,string protocol){return new ConnectionSettings{BaseUrl=url,Model="test",Protocol=protocol,ApiKey="fixture"};}
        public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("ProviderProtocolTests passed");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
        static async Task Run()
        {
            GrokQuotaContract();
            AntigravityQuotaContract();
            await XaiDeviceContract();
            using(var fixture=new ApiTests.Fixture("{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"role\":\"assistant\",\"content\":[{\"type\":\"output_text\",\"text\":\"response works\"}]}]}"))
            using(var api=new ApiClient()){
                var text=await api.ChatAsync(Config(fixture.Url+"/v1","responses"),new[]{new ChatMessage("system","follow rules"),new ChatMessage("user","hello")},CancellationToken.None);
                await fixture.Done;
                Check(text=="response works","Responses reply parsed");
                Check(fixture.Headers.StartsWith("POST /v1/responses "),"Responses endpoint used");
                var body=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(fixture.Body);
                Check(body.ContainsKey("input")&&!body.ContainsKey("messages"),"Responses input schema");
            }
            int observedInput=0;
            using(var scope=UsageTracking.BeginScope("chat",null,null,value=>observedInput=value))
            using(var fixture=new ApiTests.Fixture("{\"usageMetadata\":{\"promptTokenCount\":7,\"candidatesTokenCount\":3,\"totalTokenCount\":10},\"candidates\":[{\"finishReason\":\"STOP\",\"content\":{\"parts\":[{\"text\":\"gemini works\"}]}}]}"))
            using(var api=new ApiClient()){
                var text=await api.ChatAsync(Config(fixture.Url+"/v1beta","gemini"),new[]{new ChatMessage("user","hello")},CancellationToken.None);
                await fixture.Done;
                Check(text=="gemini works","Gemini native reply parsed");
                Check(observedInput==7,"Gemini usage calibrates context input tokens");
                Check(fixture.Headers.StartsWith("POST /v1beta/models/test:generateContent "),"Gemini model endpoint");
                Check(fixture.Headers.Contains("x-goog-api-key: fixture")&&!fixture.Headers.Contains("Bearer fixture"),"Gemini authentication header");
            }
            foreach(bool complete in new[]{true,false}){
                string frame="data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"stream works\"}]}}]}\n\n";
                if(complete)frame+="data: {\"candidates\":[{\"finishReason\":\"STOP\"}]}\n\n";
                using(var fixture=new ApiTests.Fixture(System.Text.Encoding.UTF8.GetBytes(frame),"text/event-stream"))
                using(var api=new ApiClient()){
                    string delta="";bool failed=false;
                    try{var text=await api.ChatStreamAsync(Config(fixture.Url+"/v1beta","gemini"),new[]{new ChatMessage("user","hello")},part=>delta+=part,CancellationToken.None);Check(complete&&text=="stream works","Gemini complete streaming response");}
                    catch(ApiException){failed=true;}
                    Check(complete?!failed:failed,"Gemini truncated stream is rejected");
                    Check(delta=="stream works","Gemini text deltas are received before completion");
                }
            }
            using(var fixture=new ApiTests.Fixture("{\"candidates\":[{\"finishReason\":\"SAFETY\",\"content\":{\"parts\":[{\"text\":\"partial\"}]}}]}"))
            using(var api=new ApiClient()){
                bool failed=false;try{await api.ChatAsync(Config(fixture.Url,"gemini"),new[]{new ChatMessage("user","hello")},CancellationToken.None);}catch(ApiException){failed=true;}
                Check(failed,"Gemini safety stop does not become a successful reply");
            }
            var metadata=new JavaScriptSerializer().DeserializeObject("{\"input_modalities\":[\"text\",\"image\",\"audio\"],\"supported_parameters\":[\"tools\"]}") as Dictionary<string,object>;
            var capabilities=ModelCapabilitySetting.Read(metadata);
            Check(capabilities.Text==CapabilitySupport.Supported&&capabilities.Images==CapabilitySupport.Supported&&capabilities.Audio==CapabilitySupport.Supported&&capabilities.Tools==CapabilitySupport.Supported,"Catalog modalities and supported parameters infer capabilities");
            var unknown=ModelCapabilitySetting.Read(new Dictionary<string,object>());
            Check(unknown.Text==CapabilitySupport.Unknown&&unknown.Audio==CapabilitySupport.Unknown&&unknown.Tools==CapabilitySupport.Unknown,"Missing metadata preserves automatic unknown capability");
            var existing=new[]{new TextProviderSettings{Name="MiMo"},new TextProviderSettings{Name="MiMo_2"}};
            Check(ProviderIdentity.UniqueName("mimo",existing)=="mimo_3","Duplicate provider suffix is case-insensitive");
            Check(ProviderIdentity.UniqueName("Independent",existing)=="Independent","Custom provider name is retained");
            Check(ServicePresets.For("text").Any(p=>p.Id=="deepseek-responses"&&p.Protocol=="responses"),"Responses preset has an independent protocol");
            Check(ServicePresets.For("text").Any(p=>p.Id=="anthropic-compatible"&&p.Protocol=="anthropic"),"Anthropic-compatible custom provider preset");
            using(var fixture=new ApiTests.Fixture("{\"models\":[{\"name\":\"models/gemini-test\",\"inputTokenLimit\":262144,\"supportedGenerationMethods\":[\"generateContent\"]}]}"))
            using(var api=new ApiClient()){
                var capacities=new Dictionary<string,int>();var models=await api.ListModelsAsync(Config(fixture.Url+"/v1beta","gemini"),CancellationToken.None,capacities);
                Check(models.SequenceEqual(new[]{"gemini-test"})&&capacities["gemini-test"]==262144,"Gemini model catalog and context metadata");
            }
        }

        static async Task XaiDeviceContract()
        {
            const string clientId = "ba1b60f5-dedf-48fa-96a0-3f26eb05f226";
            const string device = "{\"device_code\":\"fixture-device\",\"user_code\":\"TEST-DVCE\"," +
                "\"verification_uri\":\"https://accounts.x.ai/oauth2/device\",\"expires_in\":600,\"interval\":2}";
            const string expectedPage = "https://accounts.x.ai/oauth2/device?user_code=TEST-DVCE";
            var settings = new ConnectionSettings { BaseUrl = "https://example.invalid", Protocol = XaiDeviceOAuth.Protocol, Model = "fixture" };
            Check(ApiClient.ChatPath(settings)=="responses" && ApiClient.Endpoint(settings,"responses").AbsoluteUri=="https://api.x.ai/v1/responses" &&
                ApiClient.Endpoint(settings,"models").AbsoluteUri=="https://api.x.ai/v1/models", "xAI subscription requests always target the official address");
            var cli = new SubscriptionCli.GrokDeviceOutput();
            string code;
            Uri page;
            Check(!cli.Read("https://accounts.x.ai/oauth2/device",out code,out page) &&
                cli.Read("TEST-DVCE",out code,out page) && page.AbsoluteUri==expectedPage,
                "Grok Build completes the verification link when the CLI returns the URL and code separately");

            using (var server = new XaiDeviceFixture())
            {
                var delays = new List<double>();
                var events = new List<string>();
                var xai = new XaiDeviceOAuth(_=>new HttpClient(server,false),()=>clientId,
                    (delay,token)=>{delays.Add(delay.TotalSeconds);return Task.CompletedTask;});
                server.Add("device/code", device, "client_id=" + clientId);
                server.Add("token", "{\"error\":\"authorization_pending\"}", "device_code=fixture-device", HttpStatusCode.BadRequest);
                server.Add("token", "{\"error\":\"slow_down\"}", "device_code=fixture-device", HttpStatusCode.BadRequest);
                server.Add("token", "{\"access_token\":\"fixture.access\",\"refresh_token\":\"fixture-refresh\",\"token_type\":\"Bearer\",\"expires_in\":3600}", "device_code=fixture-device");
                server.Add("userinfo", "{\"sub\":\"fixture-sub\",\"email\":\"xai@example.invalid\"}", bearer:"fixture.access");
                var account = await xai.LoginAsync(settings, uri=>events.Add(uri.AbsoluteUri),
                    (fresh,uri)=>{events.Add(fresh);return Task.CompletedTask;}, CancellationToken.None);
                Check(events.SequenceEqual(new[]{"TEST-DVCE",expectedPage}) && delays.SequenceEqual(new double[]{2,2,7}),
                    "Native xAI sign-in shows and opens the fresh device code and honors polling intervals");
                Check(account.Identity=="fixture-sub" && account.Label=="xai@example.invalid",
                    "Native xAI sign-in verifies the account from official UserInfo");
                account.ExpiresAt = 1;
                server.Add("token", "{\"access_token\":\"rotated.access\",\"refresh_token\":\"rotated-refresh\",\"token_type\":\"Bearer\",\"expires_in\":3600}",
                    "refresh_token=fixture-refresh");
                var refreshed = await xai.RefreshAsync(settings,account,CancellationToken.None);
                Check(refreshed.Identity==account.Identity && refreshed.Id==account.Id && refreshed.RefreshToken=="rotated-refresh",
                    "Native xAI refresh rotates the token for the verified account");
                server.Add("revoke", "", "token=rotated-refresh");
                Check(await xai.DisconnectAsync(settings,refreshed,CancellationToken.None), "Native xAI disconnect revokes the refreshed grant");

                string nextDevice = device.Replace("fixture-device", "next-device").Replace("TEST-DVCE", "TEST-NEXT").Replace("\"expires_in\"",
                    "\"verification_uri_complete\":\"https://accounts.x.ai/oauth2/device?user_code=TEST-NEXT\",\"expires_in\"");
                server.Add("device/code", nextDevice, "client_id=" + clientId);
                server.Add("token", "{\"error\":\"access_denied\"}", "device_code=next-device", HttpStatusCode.BadRequest);
                string nextPage = null;
                try { await xai.LoginAsync(settings, uri=>nextPage=uri.AbsoluteUri, null, CancellationToken.None); }
                catch (ApiException) { }
                Check(nextPage=="https://accounts.x.ai/oauth2/device?user_code=TEST-NEXT",
                    "A second xAI login opens its own server-provided complete device link");

                server.Add("device/code", device.Replace("\"expires_in\"", "\"verification_uri_complete\":\"https://accounts.x.ai.evil/oauth2/device?user_code=TEST-DVCE\",\"expires_in\""),
                    "client_id=" + clientId);
                bool rejected = false, opened = false;
                try { await xai.LoginAsync(settings, _=>opened=true, null, CancellationToken.None); }
                catch (ApiException) { rejected = true; }
                Check(rejected && !opened && server.Pending==0, "Native xAI sign-in rejects an untrusted verification URL before opening a browser");
            }
        }

        sealed class XaiDeviceFixture : HttpMessageHandler
        {
            readonly Queue<Func<HttpRequestMessage,HttpResponseMessage>> replies = new Queue<Func<HttpRequestMessage,HttpResponseMessage>>();
            internal int Pending { get { return replies.Count; } }

            internal void Add(string path,string json,string form=null,HttpStatusCode status=HttpStatusCode.OK,string bearer=null)
            {
                replies.Enqueue(request=> {
                    if (request.RequestUri.AbsoluteUri!="https://auth.x.ai/oauth2/"+path ||
                        (form!=null && !request.Content.ReadAsStringAsync().GetAwaiter().GetResult().Contains(form)) ||
                        (bearer!=null && request.Headers.Authorization.Parameter!=bearer))
                        throw new Exception("Unexpected OAuth request for "+path);
                    return new HttpResponseMessage(status) {Content=new StringContent(json)};
                });
            }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (replies.Count==0) throw new Exception("Unexpected request to xAI.");
                return Task.FromResult(replies.Dequeue()(request));
            }
        }

        static void GrokQuotaContract()
        {
            var json = new JavaScriptSerializer();
            var profile = json.Deserialize<Dictionary<string,object>>("{\"methodId\":\"oauth\",\"principalId\":\"person-a\",\"teamId\":\"team-a\",\"email\":\"a@example.test\"}");
            var otherTeam = json.Deserialize<Dictionary<string,object>>("{\"methodId\":\"oauth\",\"principalId\":\"person-a\",\"teamId\":\"team-b\",\"email\":\"a@example.test\"}");
            var exhausted = json.Deserialize<Dictionary<string,object>>("{\"subscriptionTier\":\"SuperGrok\",\"config\":{\"creditUsagePercent\":100,\"currentPeriod\":{\"type\":\"USAGE_PERIOD_TYPE_WEEKLY\",\"end\":\"2026-12-11T12:00:00Z\"}}}");
            var legacy = json.Deserialize<Dictionary<string,object>>("{\"config\":{\"monthlyLimit\":{\"val\":2000},\"used\":{},\"billingPeriodEnd\":\"2027-01-01T00:00:00Z\"}}");
            var missing = json.Deserialize<Dictionary<string,object>>("{\"config\":{\"monthlyLimit\":{\"val\":2000}}}");

            var account = SubscriptionCli.GrokAccount(profile, profile, exhausted);
            Check(account.Status == SubscriptionCli.AccountStatus.SignedIn && account.Plan == "SuperGrok", "Grok reads the confirmed account and subscription tier");
            Check(SubscriptionCli.MatchesGrokAccount(profile,account.Identity) && !SubscriptionCli.MatchesGrokAccount(otherTeam,account.Identity),
                "A bound Grok session requires the original principal and team");
            Check(account.Quota[0].RemainingPercent == 0 && account.Quota[0].ResetAt == new DateTimeOffset(2026,12,11,12,0,0,TimeSpan.Zero),
                "Exhausted Grok quota preserves zero and explicit cycle timestamp");
            account = SubscriptionCli.GrokAccount(profile, profile, legacy);
            Check(account.Quota[0].RemainingPercent == 100, "Legacy Grok zero-valued cents may omit the proto scalar");
            account = SubscriptionCli.GrokAccount(profile, profile, missing);
            Check(account.Quota.Count == 0 && account.QuotaStatus == SubscriptionCli.QuotaState.Unsupported, "Grok missing usage omits quota instead of reporting zero usage");
            account = SubscriptionCli.GrokAccount(profile, otherTeam, exhausted);
            Check(account.Status == SubscriptionCli.AccountStatus.Unverified && account.Quota.Count == 0, "Grok suppresses quota if the workspace changes during refresh");
            var ambiguous = new Dictionary<string,object> { { "email", "a@example.test" } };
            account = SubscriptionCli.GrokAccount(ambiguous, ambiguous, exhausted);
            Check(account.Status == SubscriptionCli.AccountStatus.Unverified && account.Quota.Count == 0, "Grok requires a stable vendor principal for quota matching");
        }

        static void AntigravityQuotaContract()
        {
            const string result="{\"status\":\"SUCCESS\",\"num_turns\":0,\"command\":{\"name\":\"usage\",\"data\":{\"groups\":[{\"name\":\"Gemini\",\"buckets\":[{\"name\":\"Weekly\",\"remaining_fraction\":0,\"reset_time\":\"2026-12-11T12:00:00Z\"},{\"name\":\"5 hours\",\"remaining_fraction\":0.75},{\"name\":\"Unknown\"}]}]}}}";
            var account=SubscriptionCli.AntigravityQuota(result);
            Check(account.Quota.Count==2 && account.Quota[0].Label=="Gemini · Weekly" && account.Quota[0].RemainingPercent==0 && account.Quota[1].RemainingPercent==75,
                "Antigravity model quota distinguishes drained, available and missing buckets");
            Check(account.Identity==null && account.Quota[0].ResetAt==new DateTimeOffset(2026,12,11,12,0,0,TimeSpan.Zero),
                "Antigravity reports the current local profile without inventing a named identity");
            account=SubscriptionCli.AntigravityQuota(result.Replace("\"num_turns\":0","\"num_turns\":1"));
            Check(account.Quota.Count==0 && account.QuotaStatus==SubscriptionCli.QuotaState.Unavailable, "Antigravity rejects a model-turn result as quota data");
        }
    }
}


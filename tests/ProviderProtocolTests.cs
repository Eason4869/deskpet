using System;
using System.Collections.Generic;
using System.Linq;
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


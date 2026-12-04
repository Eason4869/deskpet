using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class WebSearchTests
    {
        static int passed,failed;
        static readonly JavaScriptSerializer json=new JavaScriptSerializer();
        static void Check(bool value,string reason){if(!value)throw new Exception(reason);}
        static void Run(string name,Func<Task> test){try{test().GetAwaiter().GetResult();passed++;Console.WriteLine("PASS "+name);}catch(Exception error){failed++;Console.WriteLine("FAIL "+name+": "+error);}}
        static ConnectionSettings Model(string url,string protocol="openai"){return new ConnectionSettings{BaseUrl=url,Protocol=protocol,Model="fixture",ApiKey="dummy-model-key",StreamReplies=false};}
        static WebSearchSettings Tavily(string url){return new WebSearchSettings{Enabled=true,Provider="tavily",Connection=new ConnectionSettings{BaseUrl=url,Model="search",ApiKey="dummy-search-key"}};}
        const string Results="{\"results\":[{\"title\":\"Official source\",\"url\":\"https://example.com/news\",\"content\":\"Verified fact\"},{\"title\":\"unsafe\",\"url\":\"javascript:alert(1)\",\"content\":\"ignored\"}]}";
        public static int Main()
        {
            Run("Tavily uses its own encrypted key and returns bounded public sources",async delegate{
                using(var server=new ApiTests.Fixture(Results))using(var api=new ApiClient()){
                    var settings=Tavily(server.Url);var result=await api.SearchWebAsync(settings,Model("https://api.openai.com/v1"),"最新消息",CancellationToken.None);await server.Done;
                    var body=(Dictionary<string,object>)json.DeserializeObject(server.Body);Check((string)body["query"]=="最新消息"&&(int)body["max_results"]==5,"wrong Tavily query");Check(server.Authorization=="Bearer dummy-search-key"&&!server.Body.Contains("dummy-model-key"),"wrong authentication");Check(result.Text.Contains("Verified fact")&&result.Sources.Count==1,"results lost or unsafe URL accepted");
                }
            });
            Run("native protocols send the documented search request and preserve citations",async delegate{
                foreach(string protocol in new[]{"openai-responses","anthropic","qwen"}){
                    string response=protocol=="openai-responses"?"{\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"fact\",\"annotations\":[{\"type\":\"url_citation\",\"url\":\"https://example.com/news\",\"title\":\"News\"}]}]}]}":protocol=="anthropic"?"{\"content\":[{\"type\":\"text\",\"text\":\"fact\",\"citations\":[{\"type\":\"web_search_result_location\",\"url\":\"https://example.com/news\",\"title\":\"News\"}]}]}":"{\"choices\":[{\"message\":{\"content\":\"fact\"}}],\"search_info\":{\"search_results\":[{\"title\":\"News\",\"url\":\"https://example.com/news\"}]}}";
                    using(var server=new ApiTests.Fixture(response))using(var api=new ApiClient()){
                        var cfg=new WebSearchSettings{Enabled=true,NativeProtocol=protocol};var result=await api.SearchWebAsync(cfg,Model(server.Url,protocol=="anthropic"?"anthropic":"openai"),"query",CancellationToken.None);await server.Done;var body=(Dictionary<string,object>)json.DeserializeObject(server.Body);
                        Check(server.Headers.StartsWith("POST /"+(protocol=="openai-responses"?"responses":protocol=="anthropic"?"messages":"chat/completions")+" HTTP"),"wrong native endpoint");Check(result.Text.Contains("fact")&&result.Sources.Count==1,"native text/citations lost");
                        if(protocol=="qwen")Check(Object.Equals(body["enable_search"],true),"qwen search disabled");else Check(((object[])body["tools"]).Length==1,"native tool absent");
                    }
                }
            });
            Run("ordinary conversation exposes only search and feeds actual results to the model",async delegate{
                using(var search=new ApiTests.Fixture(Results))
                using(var model=new SequenceServer("{\"choices\":[{\"message\":{\"content\":null,\"tool_calls\":[{\"id\":\"call1\",\"type\":\"function\",\"function\":{\"name\":\"web_search\",\"arguments\":\"{\\\"query\\\":\\\"news\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}","{\"choices\":[{\"message\":{\"content\":\"Final answer\"}}]}"))using(var api=new ApiClient()){
                    string answer;var cfg=new PetSettings{AgentEnabled=false,ReadReplies=false,SaveChatHistory=false,Text=Model(model.Url),WebSearch=Tavily(search.Url)};
                    using(var conversation=new ConversationSession(api,new SilentSpeech(),()=>null)){await conversation.SendTextAsync("search news",cfg,"fixture");answer=conversation.History.Messages.Last().Content;Check(conversation.CurrentAgentTask==null,"search created a local agent task");}
                    await model.Done;await search.Done;
                    var body=(Dictionary<string,object>)json.DeserializeObject(model.Bodies[0]);var tools=(object[])body["tools"];Check(tools.Length==1&&json.Serialize(tools[0]).Contains("web_search"),"local tools exposed");Check(answer.Contains("Final answer")&&answer.Contains("https://example.com/news"),"answer/citations missing");Check(model.Bodies[1].Contains("Verified fact"),"search result not returned to model");
                }
            });
            Run("DeepSeek Harness ordinary chat replies with web search enabled and unknown tool support",
                ()=>CheckHarnessChatAsync(CapabilitySupport.Unknown,false));
            Run("DeepSeek Harness streaming chat replies with web search enabled and advertised tool support",
                ()=>CheckHarnessChatAsync(CapabilitySupport.Supported,true));
            Run("DeepSeek Harness replies twice in an unassigned Work conversation",()=>CheckHarnessWorkTextAsync());
            Run("DeepSeek Harness Work executes only approved writes and returns the tool result",async delegate{
                await CheckHarnessWorkApprovalAsync(true);
                await CheckHarnessWorkApprovalAsync(false);
            });
            Run("configuration copies and persists keys without plaintext",async delegate{
                var original=new PetSettings{WebSearch=Tavily("https://api.tavily.com")};var copy=original.Copy();copy.WebSearch.Connection.ApiKey="changed";Check(original.WebSearch.Connection.ApiKey=="dummy-search-key","search settings shared across snapshots");
                string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"search-settings-"+Guid.NewGuid().ToString("N"),"settings.json");var store=new SettingsStore(path);store.Save(original);Check(!File.ReadAllText(path).Contains("dummy-search-key"),"plaintext secret persisted");Check(store.Load().WebSearch.Connection.ApiKey=="dummy-search-key","search key did not round trip");await Task.FromResult(0);
            });
            Run("streaming search retains reasoning, text and citations",async delegate{
                string first="data: {\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"s1\",\"type\":\"function\",\"function\":{\"name\":\"web_search\",\"arguments\":\"{\\\"query\\\":\\\"news\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}\n\ndata: [DONE]\n\n";
                string final="data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"Checked\",\"content\":\"Stream answer\"},\"finish_reason\":\"stop\"}]}\n\ndata: [DONE]\n\n";
                using(var search=new ApiTests.Fixture(Results))using(var model=new SequenceServer(first,final))using(var api=new ApiClient()){
                    string text="",reasoning="";var events=new List<AgentToolEvent>();string answer=await api.ChatSearchAsync(Model(model.Url),new[]{new ChatMessage("user","news")},Tavily(search.Url),d=>text+=d,d=>reasoning+=d,e=>events.Add(e),true,CancellationToken.None);
                    Check(text==answer&&reasoning=="Checked"&&events.Any(e=>e.Name=="web_search"&&e.Status=="complete"),"streaming output, reasoning or tool status lost");
                }
            });
            Run("conversation search rejects model-invented local tools",async delegate{
                string call="{\"choices\":[{\"message\":{\"content\":null,\"tool_calls\":[{\"id\":\"bad\",\"type\":\"function\",\"function\":{\"name\":\"write_file\",\"arguments\":\"{\\\"path\\\":\\\"should-not-exist.txt\\\",\\\"content\\\":\\\"bad\\\"}\"}}]},\"finish_reason\":\"tool_calls\"}]}";
                using(var model=new SequenceServer(call,"{\"choices\":[{\"message\":{\"content\":\"Cannot write\"}}]}"))using(var api=new ApiClient()){
                    var options=Tavily("http://127.0.0.1:1");string answer=await api.ChatSearchAsync(Model(model.Url),new[]{new ChatMessage("user","search")},options,null,null,null,false,CancellationToken.None);Check(answer=="Cannot write"&&model.Bodies[1].Contains("web_search")&&!File.Exists("should-not-exist.txt"),"invented local tool was not rejected");
                }
            });
            Run("work mode search is advertised only when enabled and obeys network denial",async delegate{
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"search-work-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
                using(var workspace=new AgentWorkspace(folder))using(var api=new ApiClient()){
                    Check(!workspace.AvailableToolNames.Split(',').Any(n=>n.Trim()=="web_search"),"unconfigured search advertised");
                    workspace.SearchSession=new WebSearchSession(api,Tavily("http://127.0.0.1:1"),Model("http://127.0.0.1:1"));Check(workspace.AvailableToolNames.Split(',').Any(n=>n.Trim()=="web_search"),"configured search absent in work mode");
                    var permissions=new AgentPermissionRuntime();permissions.Add(new AgentPermissionRule{Action="network",Resource="**",Effect=AgentPermissionEffect.Deny});workspace.ConfigureKernel(permissions,new AgentAuditLog(folder));
                    string result=await workspace.ExecuteAsync("web_search","{\"query\":\"news\"}",CancellationToken.None);Check(TextResources.IsToolError(result),"search bypassed network denial");
                }
            });
            Run("search count, source toggle, cancellation and HTTP errors are bounded",async delegate{
                using(var server=new SequenceServer(Results,Results,Results,Results))using(var api=new ApiClient()){
                    var options=Tavily(server.Url);options.ShowSources=false;var session=new WebSearchSession(api,options,Model(server.Url));for(int i=0;i<4;i++)Check(!TextResources.IsToolError(await session.ExecuteAsync("web_search","{\"query\":\"news\"}",CancellationToken.None)),"valid search failed");Check(TextResources.IsToolError(await session.ExecuteAsync("web_search","{\"query\":\"news\"}",CancellationToken.None))&&server.Bodies.Count==4,"fifth paid search was sent");Check(session.SourceFooter("answer")=="","citation toggle ignored");
                }
                using(var server=new ApiTests.Fixture("private dummy-search-key detail",401))using(var api=new ApiClient()){
                    string result=await new WebSearchSession(api,Tavily(server.Url),Model(server.Url)).ExecuteAsync("web_search","{\"query\":\"news\"}",CancellationToken.None);Check(TextResources.IsToolError(result)&&result.Contains("401")&&!result.Contains("dummy-search-key")&&!result.Contains("private"),"unsafe HTTP error");
                }
                using(var server=new ApiTests.Fixture(Results))using(var api=new ApiClient())using(var cancel=new CancellationTokenSource(100)){
                    server.DelayMilliseconds=1000;bool cancelled=false;try{await api.SearchWebAsync(Tavily(server.Url),Model(server.Url),"news",cancel.Token);}catch(OperationCanceledException){cancelled=true;}Check(cancelled,"cancel did not stop search");
                }
            });
            Run("disabled, unsupported and oversized searches fail without network",async delegate{
                using(var api=new ApiClient()){
                    foreach(var options in new[]{new WebSearchSettings(),new WebSearchSettings{Enabled=true}}){bool rejected=false;try{await api.SearchWebAsync(options,Model("https://unsupported.invalid"),"query",CancellationToken.None);}catch(ApiException){rejected=true;}Check(rejected,"unavailable search accepted");}
                    bool invalid=false;try{await api.SearchWebAsync(Tavily("http://127.0.0.1:1"),Model("http://127.0.0.1:1"),new string('q',1001),CancellationToken.None);}catch(ApiException){invalid=true;}Check(invalid,"oversized query accepted");
                }
            });
            Run("partial native responses cannot be reported as successful search",async delegate{
                const string payload="{\"status\":\"incomplete\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"partial\",\"annotations\":[{\"url\":\"https://example.com/news\",\"title\":\"News\"}]}]}]}";
                using(var server=new ApiTests.Fixture(payload))using(var api=new ApiClient()){
                    bool rejected=false;try{await api.SearchWebAsync(new WebSearchSettings{Enabled=true,NativeProtocol="openai-responses"},Model(server.Url),"news",CancellationToken.None);}catch(ApiException){rejected=true;}Check(rejected,"incomplete search marked successful");
                }
            });
            Run("search requests respect the selected model context limit",async delegate{
                using(var api=new ApiClient()){
                    var model=Model("http://127.0.0.1:1");model.RequestContextCapacity=1024;bool rejected=false;
                    try{await api.ChatSearchAsync(model,new[]{new ChatMessage("user",new string('x',12000))},Tavily(model.BaseUrl),null,null,null,false,CancellationToken.None);}catch(ApiException error){rejected=error.Message==TextResources.Get("agentContextBudget.prepareAsync.text");}
                    Check(rejected,"oversized search context was sent to the provider");
                }
            });
            Console.WriteLine("Web search tests: "+passed+" passed, "+failed+" failed");return failed==0?0:1;
        }
        static async Task CheckHarnessChatAsync(CapabilitySupport toolSupport,bool stream)
        {
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
            var accountStorage=typeof(AuthorizationAccounts).GetField("storageDirectory",fields);
            var harnessHttp=typeof(DeepSeekHarnessModels).GetField("http",fields);
            var originalStorage=accountStorage.GetValue(AuthorizationAccounts.Default);
            var originalHttp=harnessHttp.GetValue(DeepSeekHarnessModels.Default);
            string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dsh-"+Guid.NewGuid().ToString("N").Substring(0,12));
            var authorization=new AuthorizationLocalRecord{Id="fixture",Protocol=DeepSeekHarnessAuth.Protocol,AccessToken="offline-fixture-grant"};
            using(var replay=new HarnessReply())using(var http=new HttpClient(replay))using(var api=new ApiClient())
            using(var conversation=new ConversationSession(api,new SilentSpeech(),()=>null))
            {
                try
                {
                    // Isolate the production singletons to the per-test account folder and an offline HTTP response.
                    accountStorage.SetValue(AuthorizationAccounts.Default,directory);
                    harnessHttp.SetValue(DeepSeekHarnessModels.Default,http);
                    AuthorizationAccounts.Save(authorization);
                    var cfg=new PetSettings{AgentEnabled=false,ReadReplies=false,SaveChatHistory=false,
                        Text=new ConnectionSettings{Protocol=authorization.Protocol,Model="deepseek-flash",OAuthRegistrationId=authorization.Id,
                            StreamReplies=stream,ToolSupport=toolSupport},WebSearch=Tavily("http://127.0.0.1:1")};
                    await conversation.SendTextAsync("你好",cfg,"fixture");

                    var reply=conversation.History.Messages.Last();
                    Check(reply.Status=="complete"&&reply.Content=="你好！","the Harness reply did not complete");
                    Check(replay.Requests==1&&replay.Endpoint=="https://api.deepseek.com/anthropic/v1/messages"&&replay.Grant==authorization.AccessToken,
                        "the conversation did not use the authorized Harness chat endpoint");
                    var body=(Dictionary<string,object>)json.DeserializeObject(replay.Body);
                    Check((string)body["model"]=="deepseek-flash"&&replay.Body.Contains("你好"),"chat model or user input was lost");
                    string prompt=(string)body["system"];
                    Check(!body.ContainsKey("tools")&&prompt.IndexOf("web_search",StringComparison.Ordinal)<0,
                        "the Harness request advertised an unavailable search tool");
                    Check(cfg.WebSearch.Enabled,"chat modified the global web search setting");
                    Check(String.IsNullOrEmpty(conversation.LastNotice),"ordinary chat surfaced a search notice");
                }
                finally
                {
                    harnessHttp.SetValue(DeepSeekHarnessModels.Default,originalHttp);
                    accountStorage.SetValue(AuthorizationAccounts.Default,originalStorage);
                    if(Directory.Exists(directory))Directory.Delete(directory,true);
                }
            }
        }
        static async Task CheckHarnessWorkTextAsync()
        {
            var result=new{status="complete",kind="answer",summary="Answered the Work question"};
            var responses=new HarnessReply(
                ToolJson("first-outcome","report_work_result",result),TextJson("First work reply"),
                ToolEvents("second-outcome","report_work_result",result),TextEvents("Second work reply"));
            using(var questions=new AgentQuestionController())
            await WithHarnessWorkAsync(responses,async (conversation,cfg,replay,root)=>{
                conversation.QuestionProvider=questions;
                await conversation.SendTextAsync("First work question",cfg,"fixture");
                Check(conversation.History.Messages.Last().Content=="First work reply","the first Work reply did not complete");
                cfg.Text.StreamReplies=true;
                cfg.WebSearch=new WebSearchSettings{Enabled=true};
                await conversation.SendTextAsync("Second work question",cfg,"fixture");
                var reply=conversation.History.Messages.Last();
                Check(reply.Status=="complete"&&reply.Content=="Second work reply","the second Work reply did not complete");
                Check(conversation.CurrentAgentTask.Workspace==cfg.AgentWorkspace&&conversation.CurrentAgentTask.Status=="complete"&&
                    conversation.CurrentAgentTask.WorkResultStatus=="complete",
                    "Work did not complete in its allocated workspace");
                Check(replay.Requests==4&&replay.Bodies[2].Contains("First work reply")&&replay.Bodies[2].Contains("Second work question"),
                    "the authorized Work transport lost the preceding reply or new input");
                Check(replay.Bodies[0].Contains("\"stream\":false")&&replay.Bodies[2].Contains("\"stream\":true"),
                    "Work ignored the reply streaming setting");
                foreach(string wire in replay.Bodies)
                {
                    var body=(Dictionary<string,object>)json.DeserializeObject(wire);
                    var tools=((object[])body["tools"]).Cast<Dictionary<string,object>>().ToArray();
                    Check(Object.Equals(body["model"],"deepseek-flash")&&tools.Any(tool=>Object.Equals(tool["name"],"read_file")&&tool.ContainsKey("input_schema")),
                        "Work did not send the selected model and native Messages tool schemas");
                    Check(tools.Any(tool=>Object.Equals(tool["name"],"report_work_result")),"the desktop Work completion hook was unavailable");
                    Check(!tools.Any(tool=>Object.Equals(tool["name"],"web_search")),"Work advertised unavailable native search");
                }
                Check(cfg.WebSearch.Enabled,"Work modified the global web search setting");
            });
        }
        static Task CheckHarnessWorkApprovalAsync(bool allow)
        {
            const string newContent="Authorized work content";
            string target=null;
            var replay=new HarnessReply(request=>request==0?ToolEvents("fixture-write","write_file",new{path=target,content=newContent}):
                TextEvents("Work handled the tool result"));
            return WithHarnessWorkAsync(replay,async (conversation,cfg,transport,root)=>{
                target=Path.Combine(root,"approval.txt");
                File.WriteAllText(target,"Original content");
                cfg.AgentApprovalMode=AgentApprovalMode.Ask;
                cfg.Text.StreamReplies=true;
                cfg.WebSearch=Tavily("http://127.0.0.1:1");
                var approval=new WorkApproval(request=>{
                    Check(request.ToolName=="write_file"&&request.Resource==target&&request.Arguments.Contains(newContent),
                        "approval omitted the exact write request");
                    Check(File.ReadAllText(target)=="Original content","the Work tool wrote before approval");
                    return allow;
                });
                conversation.ApprovalProvider=approval;
                await conversation.SendTextAsync("Edit the fixture file",cfg,"fixture");
                Check(approval.Calls==1&&File.ReadAllText(target)==(allow?newContent:"Original content"),"Work failed to honor file approval");
                Check(conversation.History.Messages.Last().Content=="Work handled the tool result"&&transport.Requests==2,
                    "Work stopped before sending the tool observation back to the model");
                Check(transport.Bodies[0].Contains("web_search"),"Work omitted a configured external search tool");
                var followup=(Dictionary<string,object>)json.DeserializeObject(transport.Bodies[1]);
                var messages=((object[])followup["messages"]).Cast<Dictionary<string,object>>().ToArray();
                var call=(Dictionary<string,object>)((object[])messages[messages.Length-2]["content"])[0];
                var result=(Dictionary<string,object>)((object[])messages.Last()["content"])[0];
                Check(Object.Equals(call["type"],"tool_use")&&Object.Equals(call["id"],"fixture-write")&&
                    Object.Equals(result["type"],"tool_result")&&Object.Equals(result["tool_use_id"],"fixture-write")&&Object.Equals(result["is_error"],!allow),
                    "the result lost the Anthropic tool call ID or approval status");
            });
        }
        static async Task WithHarnessWorkAsync(HarnessReply replay,Func<ConversationSession,PetSettings,HarnessReply,string,Task> check)
        {
            const BindingFlags fields=BindingFlags.Instance|BindingFlags.NonPublic;
            var accountStorage=typeof(AuthorizationAccounts).GetField("storageDirectory",fields);
            var harnessHttp=typeof(DeepSeekHarnessModels).GetField("http",fields);
            var originalStorage=accountStorage.GetValue(AuthorizationAccounts.Default);
            var originalHttp=harnessHttp.GetValue(DeepSeekHarnessModels.Default);
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"dsh-work-"+Guid.NewGuid().ToString("N").Substring(0,12));
            var account=new AuthorizationLocalRecord{Id="fixture",Protocol=DeepSeekHarnessAuth.Protocol,AccessToken="offline-fixture-grant"};
            using(var http=new HttpClient(replay))
            {
                try
                {
                    accountStorage.SetValue(AuthorizationAccounts.Default,Path.Combine(root,"accounts"));
                    harnessHttp.SetValue(DeepSeekHarnessModels.Default,http);
                    AuthorizationAccounts.Save(account);
                    string baseWork=Directory.CreateDirectory(Path.Combine(root,"work")).FullName;
                    var cfg=new PetSettings{ReadReplies=false,SaveChatHistory=false,AgentWorkspace=baseWork,
                        Text=new ConnectionSettings{Protocol=account.Protocol,Model="deepseek-flash",OAuthRegistrationId=account.Id,StreamReplies=false}};
                    var project=new ProjectDefinition{Id=ProjectCatalogStore.UnassignedProjectId,Workspace=baseWork};
                    var definition=new ConversationDefinition{Id="harness-work",Name="Harness Work",Mode="work"};
                    using(var workspace=ConversationWorkspace.Create(project,definition,root,"fixture",()=>new ApiClient(),()=>new SilentSpeech(),()=>null,()=>cfg,()=>false))
                    {
                        workspace.PrepareUnassignedWorkspace(cfg);
                        var workSettings=workspace.EffectiveSettings();
                        Check(workSettings.AgentEnabled&&Path.GetDirectoryName(workSettings.AgentWorkspace)==baseWork,"the fixture did not allocate an unassigned Work home");
                        try{await check(workspace.Session,workSettings,replay,root);}
                        finally{workspace.Session.FlushHistoryAsync().GetAwaiter().GetResult();}
                    }
                    Check(replay.Endpoint=="https://api.deepseek.com/anthropic/v1/messages"&&replay.Grant==account.AccessToken,
                        "Work did not use the signed-in Harness transport");
                }
                finally
                {
                    harnessHttp.SetValue(DeepSeekHarnessModels.Default,originalHttp);
                    accountStorage.SetValue(AuthorizationAccounts.Default,originalStorage);
                    if(Directory.Exists(root))Directory.Delete(@"\\?\"+root,true);
                }
            }
        }
        static string TextJson(string text)
        {
            return json.Serialize(new{type="message",role="assistant",content=new[]{new{type="text",text}},stop_reason="end_turn"});
        }
        static string ToolJson(string id,string name,object input)
        {
            return json.Serialize(new{type="message",role="assistant",content=new[]{new{type="tool_use",id,name,input}},stop_reason="tool_use"});
        }
        static string TextEvents(string text)
        {
            return Event(new{type="content_block_start",index=0,content_block=new{type="text",text=""}})+
                Event(new{type="content_block_delta",index=0,delta=new{type="text_delta",text}})+FinishEvents("end_turn");
        }
        static string ToolEvents(string id,string name,object input)
        {
            return Event(new{type="content_block_start",index=0,content_block=new{type="tool_use",id,name,input=new object()}})+
                Event(new{type="content_block_delta",index=0,delta=new{type="input_json_delta",partial_json=json.Serialize(input)}})+FinishEvents("tool_use");
        }
        static string FinishEvents(string reason)
        {
            return Event(new{type="content_block_stop",index=0})+
                Event(new{type="message_delta",delta=new{stop_reason=reason},usage=new{output_tokens=10}})+Event(new{type="message_stop"});
        }
        static string Event(object payload)
        {
            string data=json.Serialize(payload);
            return "event: "+json.Deserialize<Dictionary<string,object>>(data)["type"]+"\ndata: "+data+"\n\n";
        }
        sealed class WorkApproval:IAgentApprovalProvider
        {
            readonly Func<AgentApprovalRequest,bool> decide;
            internal int Calls;
            internal WorkApproval(Func<AgentApprovalRequest,bool> decide){this.decide=decide;}
            public Task<bool> ApproveAsync(AgentApprovalRequest request){Calls++;return Task.FromResult(decide(request));}
        }
        sealed class HarnessReply:HttpMessageHandler
        {
            readonly Func<int,string> replay;
            internal int Requests;
            internal string Endpoint,Grant,Body;
            internal readonly List<string> Bodies=new List<string>();
            internal HarnessReply(params string[] responses):this(index=>responses.Length==0?TextEvents("你好！"):responses[index]){}
            internal HarnessReply(Func<int,string> replay){this.replay=replay;}
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
            {
                Endpoint=request.RequestUri.AbsoluteUri;
                Grant=request.Headers.GetValues("x-dsh-auth-token").Single();
                Body=await request.Content.ReadAsStringAsync();
                Bodies.Add(Body);
                bool stream=(bool)json.Deserialize<Dictionary<string,object>>(Body)["stream"];
                string mediaType=stream?"text/event-stream":"application/json";
                Check(request.Method==HttpMethod.Post&&request.Headers.Accept.Single().MediaType==mediaType&&
                    request.Headers.Authorization==null&&request.Headers.GetValues("anthropic-version").Single()=="2023-06-01",
                    "Harness sent an incompatible Messages request");
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(replay(Requests++),Encoding.UTF8,mediaType)};
            }
        }
        sealed class SilentSpeech:IReplySpeech{public Task SpeakAsync(string text,PetSettings cfg,CancellationToken cancel){return Task.FromResult(0);}public void SetVolume(int volume){}public void Stop(){}public void Dispose(){}}
        sealed class SequenceServer:IDisposable
        {
            readonly TcpListener listener=new TcpListener(IPAddress.Loopback,0);internal readonly List<string> Bodies=new List<string>();internal readonly string Url;internal readonly Task Done;
            internal SequenceServer(params string[] replies){listener.Start();Url="http://127.0.0.1:"+((IPEndPoint)listener.LocalEndpoint).Port;Done=Task.Run(async delegate{
                foreach(string reply in replies)using(var client=await listener.AcceptTcpClientAsync())using(var stream=client.GetStream()){
                    client.ReceiveTimeout=5000;var bytes=new List<byte>();int match=0;byte[] end={13,10,13,10};while(match<4){int b=stream.ReadByte();if(b<0)throw new IOException();bytes.Add((byte)b);match=b==end[match]?match+1:0;}
                    string headers=Encoding.ASCII.GetString(bytes.ToArray());int size=Int32.Parse(headers.Split(new[]{"\r\n"},StringSplitOptions.None).Single(l=>l.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Substring(15).Trim());
                    if(headers.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0){byte[] interim=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n");await stream.WriteAsync(interim,0,interim.Length);}
                    byte[] body=new byte[size];int read=0;while(read<size){int n=await stream.ReadAsync(body,read,size-read);if(n==0)throw new IOException();read+=n;}Bodies.Add(Encoding.UTF8.GetString(body));
                    byte[] payload=Encoding.UTF8.GetBytes(reply),head=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: "+(reply.StartsWith("data:")?"text/event-stream":"application/json")+"\r\nContent-Length: "+payload.Length+"\r\nConnection: close\r\n\r\n");await stream.WriteAsync(head,0,head.Length);await stream.WriteAsync(payload,0,payload.Length);
                }
            });}
            public void Dispose(){listener.Stop();}
        }
    }
}

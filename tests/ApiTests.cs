using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu.Tests
{
    public static class ApiTests
    {
        private static int passed, failed;
        public static int Main()
        {
            Run("attachments and reasoning use separate protocol fields in JSON and streaming fallback",async delegate {
                string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"attachment-api-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
                string note=Path.Combine(directory,"中文说明.txt"),image=Path.Combine(directory,"图片.png"),pdf=Path.Combine(directory,"文档.pdf");
                string workbook = Path.Combine(directory, "workbook.xlsx");
                File.WriteAllText(note,"文件里的中文",new UTF8Encoding(false));File.WriteAllBytes(image,Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+j5XcAAAAASUVORK5CYII="));File.WriteAllText(pdf,"%PDF-1.4\nfixture");
                File.WriteAllBytes(workbook, DocumentFormats.WriteDocumentBytes(workbook, "Name\tCount\nPear\t12.5", CancellationToken.None));
                var message=new ChatMessage("user","请检查附件");message.SetAttachments(new[]{ChatAttachment.Read(note),ChatAttachment.Read(image),ChatAttachment.Read(pdf),ChatAttachment.Read(workbook)});message.SetReasoning("never replay reasoning",1000);File.Delete(note);
                foreach(bool anthropic in new[]{false,true})foreach(bool stream in new[]{false,true})
                {
                    string response=anthropic?"{\"content\":[{\"type\":\"thinking\",\"thinking\":\"核对条件\"},{\"type\":\"text\",\"text\":\"完成\"}]}":"{\"choices\":[{\"message\":{\"reasoning_content\":\"核对条件\",\"content\":\"完成\"}}]}";
                    using(var server=new Fixture(response))using(var api=new ApiClient())
                    {
                        var cfg=Connection(server.Url,"test");cfg.Protocol=anthropic?"anthropic":"auto";string thoughts="",answer="";
                        Equal("完成",await api.ChatWithReasoningAsync(cfg,new[]{message},d=>answer+=d,d=>thoughts+=d,stream,CancellationToken.None));await server.Done;Equal("核对条件",thoughts);Equal(stream?"完成":"",answer);
                        Assert(!server.Body.Contains("never replay reasoning") && server.Body.Contains("文件里的中文"),"attachment text missing or reasoning replayed");
                        int pear = server.Body.IndexOf("Pear", StringComparison.Ordinal);
                        Assert(pear >= 0 && pear == server.Body.LastIndexOf("Pear", StringComparison.Ordinal), "XLSX final row must appear once in the model request");
                        var body=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(server.Body);var input=(Dictionary<string,object>)((object[])body["messages"])[0];var parts=(object[])input["content"];
                        Equal("text",((Dictionary<string,object>)parts[0])["type"]);Equal(anthropic?"image":"image_url",((Dictionary<string,object>)parts[1])["type"]);Equal(anthropic?"document":"file",((Dictionary<string,object>)parts[2])["type"]);
                        Equal(stream,body["stream"]);
                    }
                }
            });
            Run("MiMo sends documented thinking control and default requests have no timeout",async delegate {
                var mimo=new ConnectionSettings{Model="mimo-v2.6-pro",Protocol="mimo",ThinkingStrength="ultra"};
                var enabled=(Dictionary<string,object>)ApiClient.PlainRequestBody(mimo,new object[0],"",false)["thinking"];Equal("enabled",enabled["type"]);
                var request=ApiClient.PlainRequestBody(mimo,new object[0],"",false);Assert(!request.ContainsKey("reasoning_effort"),"MiMo chat requests must not rely on an undocumented effort field");
                mimo.ThinkingStrength="none";
                var disabled=(Dictionary<string,object>)ApiClient.PlainRequestBody(mimo,new object[0],"",false)["thinking"];Equal("disabled",disabled["type"]);
                var other=new ConnectionSettings{Model="gpt-test",Protocol="openai",ThinkingStrength="high"};var otherBody=ApiClient.PlainRequestBody(other,new object[0],"",false);Assert(!otherBody.ContainsKey("thinking"),"OpenAI chat requests use reasoning_effort instead of the MiMo toggle");Equal("high",otherBody["reasoning_effort"]);
                var preset=new ConnectionSettings{Model="mimo-v2.6-flash",Protocol="openai",BaseUrl="https://api.xiaomimimo.com/v1",ThinkingStrength="high"};
                Assert(ThinkingStrengthSetting.Supports(preset),"MiMo preset configured as OpenAI-compatible must expose thinking controls");
                var presetBody=ApiClient.PlainRequestBody(preset,new object[0],"",false);Equal("enabled",((Dictionary<string,object>)presetBody["thinking"])["type"]);
                var tokenPlan=new ConnectionSettings{Model="mimo-v2.6-pro",Protocol="openai",BaseUrl="https://token-plan-cn.xiaomimimo.com/v1",ThinkingStrength="none"};
                Assert(ThinkingStrengthSetting.Supports(tokenPlan),"Xiaomi Token Plan must expose thinking controls");
                Equal("disabled",((Dictionary<string,object>)ApiClient.PlainRequestBody(tokenPlan,new object[0],"",false)["thinking"])["type"]);
                Assert(ThinkingStrengthSetting.Supports(new ConnectionSettings{Model="mimo-v2.6-flash",Protocol="anthropic",BaseUrl="https://api.xiaomimimo.com/anthropic"}),"every model exposes thinking strength regardless of protocol");
                Assert(ThinkingStrengthSetting.Supports(new ConnectionSettings{Model="gpt-test",Protocol="openai",BaseUrl="https://api.openai.com/v1"}),"non-MiMo OpenAI providers also expose thinking controls");
                Equal("low,medium,high",String.Join(",",ThinkingStrengthSetting.Values("")));
                Equal("none,low,high,ultra",ThinkingStrengthSetting.FromLevels(4));
                Equal("none,low,ultra",ThinkingStrengthSetting.NormalizeOptions("ultra,low,none"));
                Equal("low",ThinkingStrengthSetting.Toggle("low,medium",ThinkingStrengthSetting.Medium));
                Equal("low,medium,ultra",ThinkingStrengthSetting.Toggle("low,medium",ThinkingStrengthSetting.Ultra));
                Equal("none",ThinkingStrengthSetting.Normalize("low","none,medium,high"));
                Equal("high",ThinkingStrengthSetting.Normalize("ultra","none,medium,high"));
                Equal("medium",ThinkingStrengthSetting.Normalize("low","medium,high"));
                Equal("none,low,medium,high,ultra",ThinkingStrengthSetting.FromLevels(5));
                var migrated=new PetSettings{ThinkingStrengthLevels=5,ThinkingStrengthOptions=null};migrated.Normalize();Equal("none,low,medium,high,ultra",migrated.ThinkingStrengthOptions);Equal(5,migrated.ThinkingStrengthLevels);
                var custom=new PetSettings();custom.ThinkingStrengthOptions="ultra,low";custom.Normalize();Equal("low,ultra",custom.ThinkingStrengthOptions);Equal("low",custom.ThinkingStrength);
                custom.Text=new ConnectionSettings{Model="mimo-v2.6-pro",Protocol="mimo"};custom.EnsureTextProviders();Equal(custom.ThinkingStrength,custom.Text.ThinkingStrength);
                using(var server=new Fixture("{\"choices\":[{\"message\":{\"content\":\"好\"}}]}"))using(var api=new ApiClient())
                {
                    var cfg=Connection(server.Url+"/v1","mimo-v2.6-pro");cfg.Protocol="mimo";cfg.ThinkingStrength="none";
                    Equal("好",await api.ChatAsync(cfg,new[]{new ChatMessage("user","你好")},CancellationToken.None));await server.Done;
                    var json=(Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(server.Body);
                    Equal("disabled",((Dictionary<string,object>)json["thinking"])["type"]);
                    Assert(!json.ContainsKey("reasoning_effort"),"wire request must not carry an undocumented effort field");
                }
                using(var api=new ApiClient()){var timeout=typeof(ApiClient).GetField("requestTimeout",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);Equal(Timeout.InfiniteTimeSpan,(TimeSpan)timeout.GetValue(api));}
                await Task.FromResult(0);
            });
            Run("All models map thinking strength to their protocol parameters",async delegate {
                var openai=new ConnectionSettings{Model="chat-latest",Protocol="openai",BaseUrl="https://api.openai.com/v1",ThinkingStrength="high"};
                Equal("high",ApiClient.PlainRequestBody(openai,new object[0],"",false)["reasoning_effort"]);
                openai.ThinkingStrength="none";Equal("none",ApiClient.PlainRequestBody(openai,new object[0],"",false)["reasoning_effort"]);
                openai.ThinkingStrength="ultra";Equal("xhigh",ApiClient.PlainRequestBody(openai,new object[0],"",false)["reasoning_effort"]);
                var generic=new ConnectionSettings{Model="qwen3-max",Protocol="openai",BaseUrl="https://dashscope.aliyuncs.com/compatible-mode/v1",ThinkingStrength="high"};
                Equal("high",ApiClient.PlainRequestBody(generic,new object[0],"",false)["reasoning_effort"]);
                generic.ThinkingStrength="ultra";Equal("high",ApiClient.PlainRequestBody(generic,new object[0],"",false)["reasoning_effort"]);
                var deepseek=new ConnectionSettings{Model="deepseek-flash",Protocol="openai",BaseUrl="https://api.deepseek.com/v1",ThinkingStrength="ultra"};
                var deepBody=ApiClient.PlainRequestBody(deepseek,new object[0],"",false);
                Equal("enabled",((Dictionary<string,object>)deepBody["thinking"])["type"]);Equal("max",deepBody["reasoning_effort"]);
                deepseek.ThinkingStrength="none";deepBody=ApiClient.PlainRequestBody(deepseek,new object[0],"",false);
                Equal("disabled",((Dictionary<string,object>)deepBody["thinking"])["type"]);Assert(!deepBody.ContainsKey("reasoning_effort"),"DeepSeek none omits reasoning_effort");
                var anthropic=new ConnectionSettings{Model="claude-test",Protocol="anthropic",BaseUrl="https://api.anthropic.com/v1",ContextWindowTokens=128000,ThinkingStrength="high"};
                var anthropicBody=ApiClient.PlainRequestBody(anthropic,new object[0],"",false);
                var thinking=(Dictionary<string,object>)anthropicBody["thinking"];Equal("enabled",thinking["type"]);
                int budget=(int)thinking["budget_tokens"],maxTokens=(int)anthropicBody["max_tokens"];Assert(budget>=1024 && budget<maxTokens,"Anthropic budget fits beneath max_tokens");
                anthropic.ThinkingStrength="none";Equal("disabled",((Dictionary<string,object>)ApiClient.PlainRequestBody(anthropic,new object[0],"",false)["thinking"])["type"]);
                var harness=new ConnectionSettings{Model="deepseek-flash",Protocol=DeepSeekHarnessAuth.Protocol,BaseUrl="https://api.deepseek.com",ThinkingStrength="high"};
                var harnessBody=new Dictionary<string,object>();ThinkingStrengthSetting.ApplyAnthropic(harness,harnessBody);
                Equal("enabled",((Dictionary<string,object>)harnessBody["thinking"])["type"]);Equal("high",((Dictionary<string,object>)harnessBody["output_config"])["effort"]);
                var responses=new ConnectionSettings{Model="gpt-6.1-sol",Protocol="responses",BaseUrl="https://api.openai.com/v1",ThinkingStrength="ultra"};
                var responsesBody=new Dictionary<string,object>();ThinkingStrengthSetting.ApplyResponses(responses,responsesBody);
                Equal("xhigh",((Dictionary<string,object>)responsesBody["reasoning"])["effort"]);
                var mimoResponses=new ConnectionSettings{Model="mimo-v2.6-pro",Protocol="responses",BaseUrl="https://api.xiaomimimo.com/v1",ThinkingStrength="ultra"};
                var mimoBody=new Dictionary<string,object>();ThinkingStrengthSetting.ApplyResponses(mimoResponses,mimoBody);
                Equal("high",((Dictionary<string,object>)mimoBody["reasoning"])["effort"]);
                var gemini3=new ConnectionSettings{Model="gemini-3.8-flash",Protocol="gemini",BaseUrl="https://generativelanguage.googleapis.com/v1beta",ThinkingStrength="high"};
                var geminiBody=new Dictionary<string,object>();ThinkingStrengthSetting.ApplyGemini(gemini3,geminiBody);
                Equal("high",((Dictionary<string,object>)((Dictionary<string,object>)geminiBody["generationConfig"])["thinkingConfig"])["thinkingLevel"]);
                var gemini25=new ConnectionSettings{Model="gemini-2.5-flash",Protocol="gemini",BaseUrl="https://generativelanguage.googleapis.com/v1beta",ThinkingStrength="low"};
                var legacyBody=new Dictionary<string,object>();ThinkingStrengthSetting.ApplyGemini(gemini25,legacyBody);
                Equal(1024,((Dictionary<string,object>)((Dictionary<string,object>)legacyBody["generationConfig"])["thinkingConfig"])["thinkingBudget"]);
                Assert(ThinkingStrengthSetting.Supports(new ConnectionSettings{Model="fixture",Protocol="openai"}),"every model exposes thinking strength");
                Equal("max",ThinkingStrengthSetting.MatchOption(new[]{"low","high","max"},"ultra"));
                Equal("low",ThinkingStrengthSetting.MatchOption(new[]{"low","high"},"low"));
                await Task.FromResult(0);
            });
            Run("attachment validation rejects bad formats limits and invalid encoding",async delegate {
                string directory=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"attachment-validation-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
                foreach(string name in new[]{"bad.png","bad.exe","bad.txt","huge.txt"})
                {
                    string path=Path.Combine(directory,name);File.WriteAllBytes(path,name=="huge.txt"?new byte[ChatAttachment.MaximumBytes+1]:new byte[]{255,0,1});
                    bool rejected=false;try{ChatAttachment.Read(path);}catch(ApiException){rejected=true;}Assert(rejected,"invalid file accepted: "+name);
                }
                string valid=Path.Combine(directory,"ok.txt");File.WriteAllText(valid,"ok");var file=ChatAttachment.Read(valid);bool tooMany=false;try{ChatAttachment.Snapshot(new[]{file,file,file,file,file});}catch(ApiException){tooMany=true;}Assert(tooMany,"five files accepted");
                string word=Path.Combine(directory,"测试.docx");using(var zip=System.IO.Compression.ZipFile.Open(word,System.IO.Compression.ZipArchiveMode.Create))using(var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open()))writer.Write("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:p><w:r><w:t>Word 中文内容</w:t></w:r></w:p></w:document>");
                Assert(ChatAttachment.Read(word).Text.Contains("Word 中文内容"),"DOCX text missing");await Task.FromResult(0);
            });
            Run("model listing uses GET without requiring a selected model and preserves endpoint prefixes",async delegate {
                using(var server=new Fixture("{\"data\":[{\"id\":\" z-model \"},{\"id\":\"a-model\"},{\"id\":\"a-model\"},{\"id\":\"\"},{\"id\":12}]}"))using(var api=new ApiClient())
                {var cfg=Connection(server.Url+"/v1/chat/completions","");var result=await api.ListModelsAsync(cfg,CancellationToken.None);await server.Done;Equal("GET /v1/models HTTP/1.1",server.Headers.Split(new[]{"\r\n"},StringSplitOptions.None)[0]);Equal("Bearer dummy-key",server.Authorization);Equal("",server.Body);Equal(2,result.Count);Equal("a-model",result[0]);Equal("z-model",result[1]);Equal("",cfg.Model);}
            });
            Run("Anthropic model catalog uses its own authentication and version headers",async delegate {
                using(var server=new Fixture("{\"data\":[{\"id\":\"claude-test\"}],\"has_more\":false}"))using(var api=new ApiClient())
                {var cfg=Connection(server.Url+"/v1/messages","");cfg.Protocol="anthropic";var result=await api.ListModelsAsync(cfg,CancellationToken.None);await server.Done;Equal("claude-test",result[0]);Assert(server.Headers.Contains("x-api-key: dummy-key") && server.Headers.Contains("anthropic-version: 2023-06-01") && server.Authorization==null,"wrong model catalog authentication");}
            });
            Run("model catalog errors do not leak server response details",async delegate {
                using(var server=new Fixture("private provider message and dummy-key",401))using(var api=new ApiClient())
                {try{await api.ListModelsAsync(Connection(server.Url,""),CancellationToken.None);throw new Exception("unauthorized model catalog accepted");}catch(ApiException e){Assert(e.Message.Contains("401") && !e.Message.Contains("private") && !e.Message.Contains("dummy-key"),"unsafe model catalog error");}}
            });
            Run("incompatible model catalog and invalid pagination are rejected safely",async delegate {
                foreach(string json in new[]{"{\"private\":\"dummy-key\"}","{\"data\":[],\"has_more\":true}"})
                using(var server=new Fixture(json))using(var api=new ApiClient())
                {try{await api.ListModelsAsync(Connection(server.Url,""),CancellationToken.None);throw new Exception("malformed catalog accepted");}catch(ApiException e){Assert(!e.Message.Contains("dummy-key") && e.Message.Contains("模型列表"),"unsafe malformed catalog error");}}
            });
            Run("model catalog fetch is cancellable while waiting for the response",async delegate {
                using(var server=new Fixture("{\"data\":[]}"))using(var api=new ApiClient())using(var cancel=new CancellationTokenSource(100))
                {server.DelayMilliseconds=2000;try{await api.ListModelsAsync(Connection(server.Url,""),cancel.Token);throw new Exception("model catalog cancellation ignored");}catch(OperationCanceledException){}}
            });
            Run("proxy toggle actually routes HTTP through the selected local proxy",async delegate {
                using(var proxy=new Fixture("",502))using(var api=new ApiClient(TimeSpan.FromSeconds(5)))
                {var cfg=Connection("https://proxy-test.invalid/v1","chat");cfg.UseProxy=true;cfg.ProxyAddress=proxy.Url;try{await api.ChatAsync(cfg,Messages(),CancellationToken.None);throw new Exception("fixture's rejected CONNECT accepted");}catch(ApiException){}await proxy.Done;Equal("proxy-test.invalid:443",proxy.Path);Assert(proxy.Headers.StartsWith("CONNECT ") && proxy.Authorization==null,"HTTPS did not reach the proxy tunnel or leaked auth before TLS");}
            });
            Run("Anthropic separates system, authenticates and collects text blocks",async delegate {
                using(var server=new Fixture("{\"content\":[{\"type\":\"thinking\",\"thinking\":\"private\"},{\"type\":\"text\",\"text\":\"你好\"},{\"type\":\"text\",\"text\":\"世界\"}]}"))using(var api=new ApiClient())
                {var cfg=Connection(server.Url+"/v1","claude-test");cfg.Protocol="anthropic";string result=await api.ChatAsync(cfg,new List<ChatMessage>{new ChatMessage("system","角色"),new ChatMessage("user","测试")},CancellationToken.None);await server.Done;Equal("你好世界",result);Equal("/v1/messages",server.Path);Assert(server.Headers.Contains("x-api-key: dummy-key") && server.Headers.Contains("anthropic-version: 2023-06-01") && server.Authorization==null,"wrong Anthropic authentication");var body=new JavaScriptSerializer().DeserializeObject(server.Body) as Dictionary<string,object>;Equal("角色",body["system"]);Equal(1,((object[])body["messages"]).Length);Assert((int)body["max_tokens"]>0,"missing token limit");}
            });
            Run("MiMo ASR uses chat audio input and reads assistant text",async delegate {
                byte[] wav=WaveData.EncodePcm(new byte[16000]);using(var server=new Fixture("{\"choices\":[{\"message\":{\"content\":\"测试语音\"}}]}"))using(var api=new ApiClient())
                {var cfg=Connection(server.Url+"/v1","mimo-v2.5-asr");string result=await api.TranscribeAsync(cfg,wav,CancellationToken.None);await server.Done;Equal("测试语音",result);Equal("/v1/chat/completions",server.Path);
                var json=new JavaScriptSerializer().DeserializeObject(server.Body) as Dictionary<string,object>;var input=(Dictionary<string,object>)((object[])((Dictionary<string,object>)((object[])json["messages"])[0])["content"])[0];var audio=(Dictionary<string,object>)input["input_audio"];Equal("input_audio",(string)input["type"]);Equal("data:audio/wav;base64,"+Convert.ToBase64String(wav),(string)audio["data"]);}
            });
            Run("MiMo TTS uses assistant text, named voice and base64 WAV",async delegate {
                byte[] wav=WaveData.EncodePcm(new byte[16000]);string json="{\"choices\":[{\"message\":{\"audio\":{\"data\":\""+Convert.ToBase64String(wav)+"\"}}}]}";
                using(var server=new Fixture(json))using(var api=new ApiClient()) {byte[] reply=await api.SpeechAsync(Connection(server.Url+"/v1","mimo-v2.5-tts"),"苏打","你好",CancellationToken.None);await server.Done;Equal(wav.Length,reply.Length);Equal("/v1/chat/completions",server.Path);Assert(server.Body.Contains("assistant") && server.Body.Contains("苏打") && server.Body.Contains("你好") && !server.Body.Contains("response_format"),"wrong MiMo synthesis shape");}
            });
            Run("null transcription response has an actionable error",async delegate {
                using(var server=new Fixture("null"))using(var api=new ApiClient()){try{await api.TranscribeAsync(Connection(server.Url,"stt-test"),WaveData.EncodePcm(new byte[16000]),CancellationToken.None);throw new Exception("null accepted");}catch(ApiException e){Assert(e.Message.Contains("识别"),"missing transcription context");}}
            });
            Run("DeepSeek ASR sends only the WAV file to the tools endpoint", async delegate {
                using (var server = new Fixture("{\"text\":\" 录音转写 \",\"duration_ms\":500}"))
                using (var api = new ApiClient())
                {
                    var settings = Connection(server.Url + "/v1/tools/asr", "deepseek-asr");
                    settings.Protocol = "deepseek-audio";
                    var transcript = await api.TranscribeAsync(settings, WaveData.EncodePcm(new byte[16000]), CancellationToken.None);
                    await server.Done;
                    Equal("录音转写", transcript);
                    Equal("/v1/tools/asr", server.Path);
                    Equal("Bearer dummy-key", server.Authorization);
                    Assert(server.ContentType.StartsWith("multipart/form-data") && server.Body.Contains("name=file")
                        && server.Body.Contains("RIFF") && !server.Body.Contains("deepseek-asr")
                        && !server.Body.Contains("response_format"), "wrong DeepSeek transcription body");
                }
            });
            Run("DeepSeek TTS requests a voice and returns a playable 24 kHz WAV", async delegate {
                foreach (var voice in new[] { "", "tide" })
                using (var server = new Fixture(new byte[] { 0, 0, 255, 127 }, "audio/pcm"))
                using (var api = new ApiClient())
                {
                    var settings = Connection(server.Url + "/v1", "deepseek-tts");
                    settings.Protocol = "deepseek-audio";
                    var wave = await api.SpeechAsync(settings, voice, "你好", CancellationToken.None);
                    await server.Done;
                    Equal("/v1/tools/tts", server.Path);
                    Equal("Bearer dummy-key", server.Authorization);
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(server.Body);
                    Equal(4, body.Count);
                    Equal("你好", body["text"]);
                    Equal(voice.Length == 0 ? "stella" : voice, body["voice_id"]);
                    Equal("pcm", body["format"]);
                    Equal(true, body["filter_markdown"]);
                    Assert(WaveData.IsWave(wave) && wave.Length == 48 && wave[46] == 255, "missing PCM samples");
                    Equal(24000, BitConverter.ToInt32(wave, 24));
                    Equal(4, BitConverter.ToInt32(wave, 40));
                }
            });
            Run("text request keeps custom prefix, Unicode and authorization", async delegate {
                using (var server = new Fixture("{\"choices\":[{\"message\":{\"content\":\"你好，我是大肥鱼。\"}}]}"))
                using (var api = new ApiClient())
                {
                    var settings = Connection(server.Url + "/custom/v1", "chat-test");
                    string answer = await api.ChatAsync(settings, new List<ChatMessage> { new ChatMessage("system", "角色"), new ChatMessage("user", "你好") }, CancellationToken.None);
                    Equal("你好，我是大肥鱼。", answer); await server.Done;
                    Equal("/custom/v1/chat/completions", server.Path); Equal("Bearer dummy-key", server.Authorization);
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(server.Body);
                    Equal("chat-test", (string)body["model"]);
                    var messages = (System.Collections.ArrayList)body["messages"];
                    Equal("你好", (string)((Dictionary<string, object>)messages[1])["content"]);
                }
            });
            Run("full endpoint does not get appended twice", async delegate {
                using (var server = new Fixture("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}"))
                using (var api = new ApiClient())
                {
                    await api.ChatAsync(Connection(server.Url + "/v1/chat/completions", "chat"), new List<ChatMessage> { new ChatMessage("user", "hello") }, CancellationToken.None);
                    await server.Done; Equal("/v1/chat/completions", server.Path);
                }
            });
            Run("recognition sends WAV multipart to its own service", async delegate {
                byte[] wav = WaveData.EncodePcm(new byte[16000]);
                using (var server = new Fixture("{\"text\":\"今天想聊设计\"}"))
                using (var api = new ApiClient())
                {
                    string text = await api.TranscribeAsync(Connection(server.Url + "/voice", "stt-test"), wav, CancellationToken.None);
                    Equal("今天想聊设计", text); await server.Done;
                    Equal("/voice/audio/transcriptions", server.Path);
                    Assert(server.ContentType.StartsWith("multipart/form-data"), "not multipart");
                    Assert(server.Body.Contains("stt-test") && server.Body.Contains("speech.wav") && server.Body.Contains("RIFF"), "missing model or actual audio");
                }
            });
            Run("cloud speech requests WAV and validates returned audio", async delegate {
                byte[] wav = WaveData.EncodePcm(new byte[16000]);
                using (var server = new Fixture(wav, "audio/wav"))
                using (var api = new ApiClient())
                {
                    byte[] result = await api.SpeechAsync(Connection(server.Url + "/v1", "tts-test"), "voice-test", "你好", CancellationToken.None);
                    Equal(wav.Length, result.Length); await server.Done;
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(server.Body);
                    Equal("wav", (string)body["response_format"]); Equal("voice-test", (string)body["voice"]); Equal("你好", (string)body["input"]);
                }
            });
            Run("unauthorized response never exposes provider secrets", async delegate {
                using (var server = new Fixture("{\"error\":\"dummy-key private provider details\"}", 401))
                using (var api = new ApiClient())
                {
                    try { await api.ChatAsync(Connection(server.Url, "chat"), Messages(), CancellationToken.None); throw new Exception("401 accepted"); }
                    catch (ApiException e) { Assert(e.Message.Contains("401") && !e.Message.Contains("dummy-key") && !e.Message.Contains("private"), "unsafe error text"); }
                }
            });
            Run("unknown streaming HTTP 400 is not reported as a streaming configuration error", async delegate {
                foreach(var parameter in new[]{"tools","stream_options.include_usage"})
                using(var server=new Fixture("{\"error\":{\"type\":\"invalid_request_error\",\"param\":\""+parameter+"\",\"message\":\"PRIVATE-DETAIL\"}}",400))
                using(var api=new ApiClient())
                {
                    try { await api.ChatStreamAsync(Connection(server.Url,"chat"),Messages(),_=>{},CancellationToken.None); throw new Exception("400 accepted"); }
                    catch(ApiException error)
                    {
                        string streamHint=TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeD");
                        Assert(error.Message.Contains("400")&&!error.Message.Contains("PRIVATE-DETAIL")&&
                            error.Message.Contains(streamHint)==parameter.StartsWith("stream",StringComparison.Ordinal),
                            "streaming advice must reflect the rejected request parameter without leaking the provider body");
                    }
                }
            });
            Run("redirect is rejected instead of forwarding a key", async delegate {
                using (var server = new Fixture("", 302))
                using (var api = new ApiClient())
                {
                    server.ExtraHeader = "Location: https://example.com/collect\r\n";
                    try { await api.ChatAsync(Connection(server.Url, "chat"), Messages(), CancellationToken.None); throw new Exception("redirect accepted"); }
                    catch (ApiException e) { Assert(e.Message.Contains("302"), "wrong redirect error"); }
                }
            });
            Run("malformed model reply fails clearly", async delegate {
                using (var server = new Fixture("{\"choices\":[]}"))
                using (var api = new ApiClient())
                {
                    try { await api.ChatAsync(Connection(server.Url, "chat"), Messages(), CancellationToken.None); throw new Exception("empty reply accepted"); }
                    catch (ApiException) { }
                }
            });
            Run("cancel interrupts an in-flight HTTP request", async delegate {
                using (var server = new Fixture("{\"choices\":[]}"))
                using (var api = new ApiClient())
                using (var cancel = new CancellationTokenSource())
                {
                    server.DelayMilliseconds = 1200; cancel.CancelAfter(120);
                    try { await api.ChatAsync(Connection(server.Url, "chat"), Messages(), cancel.Token); throw new Exception("cancel ignored"); }
                    catch (OperationCanceledException) { }
                }
            });
            Run("remote plaintext and credential URLs are refused", async delegate {
                using (var api = new ApiClient())
                {
                    foreach (string url in new[] { "http://example.com/v1", "https://user:pass@example.com/v1", "https://example.com/v1?key=secret" })
                    {
                        try { await api.ChatAsync(Connection(url, "chat"), Messages(), CancellationToken.None); throw new Exception("unsafe endpoint accepted"); }
                        catch (ApiException) { }
                    }
                }
            });
            Run("timeout includes an unfinished response body",async delegate {
                using(var server=new Fixture("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}"))
                using(var api=new ApiClient(TimeSpan.FromMilliseconds(180)))
                {
                    server.DelayBodyMilliseconds=3000; var watch=System.Diagnostics.Stopwatch.StartNew();
                    try{await api.ChatAsync(Connection(server.Url,"chat"),Messages(),CancellationToken.None);throw new Exception("body timeout ignored");}
                    catch(ApiException e){Assert(e.Message.Contains("超时"),"timeout message: "+e.Message);Assert(watch.ElapsedMilliseconds<1500,"response body lasted "+watch.ElapsedMilliseconds+" ms");}
                }
            });
            Run("cancel closes a body read after response headers arrive",async delegate {
                using(var server=new Fixture("{\"choices\":[{\"message\":{\"content\":\"ok\"}}]}"))
                using(var api=new ApiClient()) using(var cancel=new CancellationTokenSource())
                {
                    server.DelayBodyMilliseconds=3000; var task=api.ChatAsync(Connection(server.Url,"chat"),Messages(),cancel.Token);
                    await server.HeadersSent; var watch=System.Diagnostics.Stopwatch.StartNew(); cancel.Cancel();
                    try{await task;throw new Exception("cancel ignored");}catch(OperationCanceledException){Assert(watch.ElapsedMilliseconds<1500,"cancel waited for stalled body");}
                }
            });
            Run("PCM encoding has valid lengths and 16k mono format", async delegate {
                byte[] pcm = { 1, 2, 3, 4 }; byte[] wav = WaveData.EncodePcm(pcm);
                Equal(48, wav.Length); Equal(40, BitConverter.ToInt32(wav, 4)); Equal(16000, BitConverter.ToInt32(wav, 24));
                Equal((short)1, BitConverter.ToInt16(wav, 22)); Equal((short)16, BitConverter.ToInt16(wav, 34)); Equal((byte)1, wav[44]);
                Assert(WaveData.IsWave(wav), "invalid WAV");
                await Task.FromResult(0);
            });
            Console.WriteLine("API tests: " + passed + " passed, " + failed + " failed"); return failed == 0 ? 0 : 1;
        }
        private static List<ChatMessage> Messages() { return new List<ChatMessage> { new ChatMessage("user", "hello") }; }
        private static ConnectionSettings Connection(string url, string model) { return new ConnectionSettings { BaseUrl = url, Model = model, ApiKey = "dummy-key" }; }
        private static void Run(string name, Func<Task> test)
        {
            try { test().GetAwaiter().GetResult(); passed++; Console.WriteLine("PASS " + name); }
            catch (Exception e) { failed++; Console.WriteLine("FAIL " + name + ": " + e.Message); }
        }
        private static void Assert(bool value, string reason) { if (!value) throw new Exception(reason); }
        private static void Equal<T>(T expected, T actual) { if (!Object.Equals(expected, actual)) throw new Exception("Expected " + expected + ", got " + actual); }

        internal sealed class Fixture : IDisposable
        {
            private readonly TcpListener listener;
            private readonly byte[] reply;
            private readonly string replyType;
            private readonly int status;
            public string Url, Path, Body, Authorization, ContentType,Headers;
            public string ExtraHeader = "";
            public int DelayMilliseconds;
            public int DelayBodyMilliseconds;
            internal Func<string,Task> BeforeResponse;
            private readonly TaskCompletionSource<bool> headersSent=new TaskCompletionSource<bool>();
            public Task HeadersSent { get {return headersSent.Task;} }
            public Task Done;
            public Fixture(string json, int statusCode = 200, IPAddress bindAddress=null) : this(Encoding.UTF8.GetBytes(json), "application/json", statusCode,bindAddress) { }
            public Fixture(byte[] bytes, string mime, int statusCode = 200, IPAddress bindAddress=null, int requests=1)
            {
                reply = bytes; replyType = mime; status = statusCode;
                listener = new TcpListener(bindAddress??IPAddress.Loopback, 0); listener.Start();
                Url = "http://"+(bindAddress??IPAddress.Loopback).ToString()+":" + ((IPEndPoint)listener.LocalEndpoint).Port;
                Done = Task.Run(async delegate { for(int index=0;index<requests;index++)await Serve(); });
            }
            private async Task Serve()
            {
                try
                {
                    using (TcpClient client = await listener.AcceptTcpClientAsync())
                    using (NetworkStream stream = client.GetStream())
                    {
                        client.ReceiveTimeout = 4000; client.SendTimeout = 4000;
                        var headerBytes = new MemoryStream(); int matched = 0;
                        byte[] terminal = { 13, 10, 13, 10 };
                        while (matched < 4 && headerBytes.Length < 32768)
                        {
                            int next = stream.ReadByte(); if (next < 0) throw new IOException("Request ended.");
                            headerBytes.WriteByte((byte)next); matched = next == terminal[matched] ? matched + 1 : 0;
                        }
                        string headers = Encoding.ASCII.GetString(headerBytes.ToArray());
                        Headers=headers;
                        string[] lines = headers.Split(new[] { "\r\n" }, StringSplitOptions.None); Path = lines[0].Split(' ')[1];
                        int length = 0;
                        foreach (string line in lines)
                        {
                            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) length = Int32.Parse(line.Substring(15).Trim());
                            if (line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)) Authorization = line.Substring(14).Trim();
                            if (line.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)) ContentType = line.Substring(13).Trim();
                        }
                        if (headers.IndexOf("100-continue", StringComparison.OrdinalIgnoreCase) >= 0)
                        { byte[] interim = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); await stream.WriteAsync(interim, 0, interim.Length); }
                        byte[] body = new byte[length]; int read = 0;
                        while (read < length) { int count = await stream.ReadAsync(body, read, length - read); if (count == 0) break; read += count; }
                        Body = Encoding.UTF8.GetString(body);
                        if(BeforeResponse!=null)await BeforeResponse(Body);
                        if (DelayMilliseconds > 0) await Task.Delay(DelayMilliseconds);
                        byte[] response = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " Test\r\nContent-Type: " + replyType + "\r\nContent-Length: " + reply.Length + "\r\nConnection: close\r\n" + ExtraHeader + "\r\n");
                        await stream.WriteAsync(response, 0, response.Length); headersSent.TrySetResult(true);
                        if(DelayBodyMilliseconds>0) await Task.Delay(DelayBodyMilliseconds);
                        await stream.WriteAsync(reply, 0, reply.Length);
                    }
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
                catch (SocketException) { }
            }
            public void Dispose() { listener.Stop(); }
        }
    }
}

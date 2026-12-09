using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu.Tests
{
    public static class LiveTests
    {
        static int passed;
        public static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("Live tests: "+passed+" passed");return 0;}catch(Exception e){Console.WriteLine("FAIL Live: "+e.Message);return 1;}}
        static async Task Run()
        {
            Check(AudioLevel.Pcm16(null)==0 && AudioLevel.Pcm16(new byte[100])==0,"silence and absent PCM do not animate");
            Check(Math.Abs(AudioLevel.Pcm16(new byte[]{0,32,0,224})-.75)<.001,"signed 16-bit amplitude uses RMS across both polarities");
            Check(AudioLevel.Pcm16(new byte[]{0,128})==1,"loud PCM is safely bounded");
            var socket=new FakeSocket();var mic=new FakeMic();var speaker=new FakeOutput();var session=new GeminiLiveSession(()=>socket,()=>mic,()=>speaker);
            string user="",reply="";session.TurnCompleted+=(a,b)=>{user=a;reply=b;};
            var cfg=new PetSettings();cfg.Live.ApiKey="dummy-key";socket.Push("{\"setupComplete\":{}}");await session.StartAsync(cfg,"E包人格");
            var setup=(Dictionary<string,object>)((Dictionary<string,object>)new JavaScriptSerializer().DeserializeObject(socket.Sent[0]))["setup"];
            Check(((string)setup["model"]).StartsWith("models/") && socket.Sent[0].Contains("E包人格") && socket.Sent[0].Contains("inputAudioTranscription") && socket.Sent[0].Contains("speechConfig"),"Live setup includes persona, voice and transcriptions");
            Check(mic.Started && session.IsActive,"microphone starts after setup acknowledgement");
            mic.Emit(new byte[]{1,2,3,4});Check(session.InputLevel>0,"captured PCM drives microphone meter");await Task.Delay(380);Check(session.InputLevel==0,"stale microphone sample decays to silence");await Eventually(()=>socket.Sent.Count==2);Check(socket.Sent[1].Contains("audio/pcm;rate=16000") && socket.Sent[1].Contains("AQIDBA=="),"raw 16k PCM is sent to realtimeInput");
            socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"你好\"},\"outputTranscription\":{\"text\":\"在呢\"},\"modelTurn\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"audio/pcm;rate=24000\",\"data\":\"AQIDBA==\"}}]}}}");
            await Eventually(()=>speaker.Chunks==1);Check(speaker.Rate==24000 && speaker.Volume==50,"returned 24k PCM is played at saved volume");
            session.SetVolume(20);Check(speaker.Volume==20,"Live volume changes immediately");
            socket.Push("{\"serverContent\":{\"turnComplete\":true}}");await Eventually(()=>reply.Length>0);Check(user=="你好" && reply=="在呢","Live turn commits input and output subtitles together");
            socket.Push("{\"serverContent\":{\"interrupted\":true}}");await Eventually(()=>speaker.Interruptions>0);Check(speaker.Interruptions==1,"barge-in clears queued playback");
            await session.StopAsync();Check(session.InputLevel==0 && session.OutputLevel==0,"stopping clears audio meters");Check(!session.IsActive && mic.Disposed && speaker.Disposed && socket.Disposed,"stop releases socket, microphone and speaker");session.Dispose();
            await CheckSpokenHangup(cfg);
            await CheckSemanticHangup(cfg);
            socket=new FakeSocket();mic=new FakeMic();speaker=new FakeOutput();session=new GeminiLiveSession(()=>socket,()=>mic,()=>speaker);socket.Push("{\"setupComplete\":{}}");await session.StartAsync(cfg,"角色");
            speaker.ReportFailure("Live 输出设备没有播放进展。");await Eventually(()=>!session.IsActive);
            Check(session.Status=="Live 输出设备没有播放进展。" && mic.Disposed && speaker.Disposed,"asynchronous output failure ends the call with its device error and releases the microphone");session.Dispose();
            socket=new FakeSocket();mic=new FakeMic();speaker=new FakeOutput();session=new GeminiLiveSession(()=>socket,()=>mic,()=>speaker);socket.Push("{\"error\":{\"code\":401,\"message\":\"dummy-key provider private details\"}}");
            try{await session.StartAsync(cfg,"角色");throw new Exception("server failure accepted");}catch(ApiException e){Check(!e.Message.Contains("dummy-key") && !e.Message.Contains("private") && e.Message.Contains("Live"),"Live service error is actionable without leaking response details");}
            await session.StopAsync();Check(!mic.Started && socket.Disposed,"failed setup never starts a microphone");Check(session.SuccessfulConnections==0,"failed setup cannot mark guide connection test passed");session.Dispose();
            foreach(string protocol in new[]{"openai-realtime","grok-realtime","qwen-realtime","doubao-realtime"})
            using(var server=new WebSocketFixture(false,protocol=="doubao-realtime"?"doubao":"realtime"))
            {
                mic=new FakeMic();speaker=new FakeOutput();session=new GeminiLiveSession(()=>new GeminiLiveSocket(),()=>mic,()=>speaker);
                var local=new PetSettings{Live=new ConnectionSettings{BaseUrl=server.Url,Model="local-fixture",Protocol=protocol,ApiKey="fixture-only"},LiveVoice="fixture-voice"};
                await session.StartAsync(local,"local");mic.Emit(new byte[]{1,2,3,4});await Eventually(()=>speaker.Chunks==1);
                Check(server.Setup.Contains(protocol=="doubao-realtime"?"session.create":"session.update") && server.Setup.Contains("fixture-voice") && server.Audio.Contains("input_audio_buffer.append") && server.Bearer,"authenticated realtime WebSocket setup, input and playback: "+protocol);
                if(protocol=="qwen-realtime")Check(server.Setup.Contains("input_audio_transcription") && server.Setup.Contains("qwen3-asr-flash-realtime"),"Qwen enables final user transcription in the WebSocket setup");
                await session.StopAsync();session.Dispose();
            }
            foreach(bool binary in new[]{false,true})
            using(var server=new WebSocketFixture(binary))
            {
                mic=new FakeMic();speaker=new FakeOutput();session=new GeminiLiveSession(()=>new GeminiLiveSocket(),()=>mic,()=>speaker);
                var local=new PetSettings();local.Live=new ConnectionSettings{BaseUrl=server.Url,Model="live-test",ApiKey="dummy-key"};string output="";session.TurnCompleted+=(a,b)=>output=b;
                await session.StartAsync(local,"真实握手角色");mic.Emit(new byte[]{1,2,3,4});await Eventually(()=>output=="真实 WS 回复");
                Check(server.Setup.Contains("真实握手角色") && server.Audio.Contains("audio/pcm;rate=16000") && speaker.Chunks==1,"actual WebSocket "+(binary?"binary":"text")+" JSON, UTF-8 fragments and bidirectional PCM work");await session.StopAsync();Check(mic.Disposed && speaker.Disposed,"actual WebSocket cancellation frees audio devices");session.Dispose();
            }
            foreach(string ending in new[]{"interrupted","stopped"})
            using(var server=new WebSocketFixture(false,ending))
            using(var conversation=new ConversationSession(new NoopApi(),new NoopSpeech(),()=>null))
            {
                conversation.SelectPersona("e-bao");mic=new FakeMic();speaker=new FakeOutput();session=new GeminiLiveSession(()=>new GeminiLiveSocket(),()=>mic,()=>speaker);
                // The legacy event must mean a successful pair to existing consumers.
                int completed=0;session.TurnCompleted+=(a,b)=>completed++;
                session.TurnCommitted+=(a,b,status)=>conversation.AddLiveTurn("e-bao",a,b,status);
                var local=new PetSettings {Live=new ConnectionSettings{BaseUrl=server.Url,Model="live-test",ApiKey="dummy-key"}};
                await session.StartAsync(local,"部分回复角色");mic.Emit(new byte[]{1,2,3,4});await Eventually(()=>speaker.Chunks==1);
                if(ending=="interrupted")await Eventually(()=>speaker.Interruptions==1);
                await session.StopAsync();Check(completed==0 && conversation.History.ForRequest("","next").Count==1,"actual WebSocket "+ending+" partial is never advertised as a successful legacy turn");
                Check(conversation.History.Messages.Count==2 && conversation.History.Messages[1].Content=="真实 WS 回复" && conversation.History.Messages[1].Status==(ending=="interrupted"?"interrupted":"cancelled") && conversation.History.Messages[1].Source=="live","actual WebSocket "+ending+" subtitles retain their incomplete status in history exactly once");session.Dispose();
            }
            foreach(string url in new[]{"ws://example.com/live","wss://user:pass@example.com/live","wss://example.com/live?key=secret"})
            {try{GeminiLiveSocket.Endpoint(new ConnectionSettings{BaseUrl=url,Model="live",ApiKey="dummy-key"});throw new Exception("unsafe Live URL accepted");}catch(ApiException){passed++;}}
        }
        static async Task CheckSpokenHangup(PetSettings settings)
        {
            foreach(string phrase in new[]{"退出", "退下", "再见！", "我先挂了。", "掛了", "拜拜"})
            {
                var socket=new FakeSocket();var mic=new FakeMic();var speaker=new FakeOutput();
                using(var session=new GeminiLiveSession(()=>socket,()=>mic,()=>speaker))
                {
                    int completed=0;session.TurnCompleted+=(u,r)=>Interlocked.Increment(ref completed);
                    socket.Push("{\"setupComplete\":{}}");await session.StartAsync(settings,"fixture");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"退出\"}}}");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"登录怎么操作\"},\"outputTranscription\":{\"text\":\"再见\"},\"turnComplete\":true}}");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"别挂了\"},\"turnComplete\":true}}");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"挂了？\"},\"turnComplete\":true}}");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"‘再见’\"},\"turnComplete\":true}}");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"退出\"},\"interrupted\":true}}");
                    await Eventually(()=>Volatile.Read(ref completed)==4 && speaker.Interruptions>0);
                    Check(session.IsActive,"Gemini ignores partial, quoted, negative, questioning, interrupted and assistant commands");
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\""+phrase.Substring(0,1)+"\"}}}");
                    speaker.HasPendingAudio=true;
                    socket.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\""+phrase.Substring(1)+"\"},\"modelTurn\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"audio/pcm;rate=24000\",\"data\":\"AQIDBA==\"}}]},\"turnComplete\":true}}");
                    await Eventually(()=>speaker.Chunks==1);
                    Check(session.IsActive && socket.Sent[0].Contains("short spoken farewell"),"Gemini queues a farewell in character before hanging up");
                    speaker.HasPendingAudio=false;
                    await Eventually(()=>!session.IsActive);
                    Check(mic.Disposed && socket.Disposed && speaker.Disposed,"Gemini finishes and releases devices for "+phrase);
                }
            }
            var realtime=new FakeSocket();var capture=new FakeMic();var output=new FakeOutput();
            var cfg=settings.Copy();cfg.Live=new ConnectionSettings{BaseUrl="ws://127.0.0.1/live",Model="fixture",Protocol="openai-realtime"};
            using(var session=new GeminiLiveSession(()=>realtime,()=>capture,()=>output))
            {
                realtime.Push("{\"type\":\"session.updated\"}");await session.StartAsync(cfg,"fixture");
                realtime.Push("{\"type\":\"input_audio_buffer.speech_started\",\"item_id\":\"new\"}");
                realtime.Push("{\"type\":\"conversation.item.input_audio_transcription.completed\",\"item_id\":\"old\",\"transcript\":\"退下\"}");
                realtime.Push("{\"type\":\"conversation.item.input_audio_transcription.delta\",\"item_id\":\"new\",\"delta\":\"退下\"}");
                realtime.Push("{\"type\":\"response.output_audio_transcript.done\",\"transcript\":\"再见\"}");
                realtime.Push("{\"type\":\"response.output_audio.delta\",\"delta\":\"AQIDBA==\"}");
                await Eventually(()=>output.Chunks==1);Check(session.IsActive,"Realtime ignores assistant, streaming and stale transcripts");
                realtime.Push("{\"type\":\"conversation.item.input_audio_transcription.completed\",\"item_id\":\"new\",\"transcript\":\"挂了\"}");
                output.HasPendingAudio=true;
                realtime.Push("{\"type\":\"response.output_audio.delta\",\"delta\":\"AQIDBA==\"}");
                realtime.Push("{\"type\":\"response.done\",\"response\":{\"status\":\"completed\"}}");
                await Eventually(()=>output.Chunks==2);Check(session.IsActive,"Realtime keeps the call open during farewell playback");
                int sent=realtime.Sent.Count;capture.Emit(new byte[]{1,2,3,4});await Task.Delay(60);
                Check(realtime.Sent.Count==sent,"farewell playback cannot feed the microphone back into the call");
                output.HasPendingAudio=false;
                await Eventually(()=>!session.IsActive);Check(capture.Disposed && output.Disposed,"Realtime hangs up after the farewell drains");
            }
            var delayed=new FakeSocket();var delayedOutput=new FakeOutput();
            using(var session=new GeminiLiveSession(()=>delayed,()=>new FakeMic(),()=>delayedOutput))
            {
                int completed=0;session.TurnCompleted+=(u,r)=>Interlocked.Increment(ref completed);
                delayed.Push("{\"setupComplete\":{}}");await session.StartAsync(settings,"fixture");
                delayed.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"再见\",\"finished\":false},\"turnComplete\":true}}");
                await Eventually(()=>Volatile.Read(ref completed)==1);
                Check(session.IsActive,"a completed Gemini reply cannot finalize an explicitly unfinished user transcript");
                delayed.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"！\",\"finished\":true}}}");
                await Eventually(()=>!session.IsActive);Check(delayedOutput.Disposed,"a late final Gemini transcript can hang up after the reply is already complete");
            }
            var late=new FakeSocket();var lateOutput=new FakeOutput();
            using(var session=new GeminiLiveSession(()=>late,()=>new FakeMic(),()=>lateOutput))
            {
                late.Push("{\"setupComplete\":{}}");await session.StartAsync(settings,"fixture");
                late.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"退出\"}}}");
                late.Push("{\"serverContent\":{\"turnComplete\":true}}");
                late.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"登录怎么做\"}}}");
                await Task.Delay(530);Check(session.IsActive,"an unmarked late transcript prefix never hangs up by itself");
                late.Push("{\"serverContent\":{\"turnComplete\":true}}");
                late.Push("{\"serverContent\":{\"turnComplete\":true}}");
                late.Push("{\"serverContent\":{\"inputTranscription\":{\"text\":\"再见\"}}}");
                await Eventually(()=>!session.IsActive);Check(lateOutput.Disposed,"Gemini accepts an unmarked standalone transcript after the reply completes");
            }
            var silent=new FakeSocket();var silentMic=new FakeMic();
            using(var session=new GeminiLiveSession(()=>silent,()=>silentMic,()=>new FakeOutput()))
            {
                silent.Push("{\"type\":\"session.updated\"}");await session.StartAsync(cfg,"fixture");
                silent.Push("{\"type\":\"conversation.item.input_audio_transcription.completed\",\"transcript\":\"退出\"}");
                await Eventually(()=>!session.IsActive,450);
                Check(silentMic.Disposed,"a silent Realtime provider cannot keep a requested call open indefinitely");
            }
            var closing=new FakeSocket();var buffered=new FakeOutput{HasPendingAudio=true};
            using(var session=new GeminiLiveSession(()=>closing,()=>new FakeMic(),()=>buffered))
            {
                closing.Push("{\"type\":\"session.updated\"}");await session.StartAsync(cfg,"fixture");
                closing.Push("{\"type\":\"conversation.item.input_audio_transcription.completed\",\"transcript\":\"退出\"}");
                closing.Push("{\"type\":\"response.output_audio.delta\",\"delta\":\"AQIDBA==\"}");closing.Push(null);
                await Eventually(()=>buffered.Chunks==1);
                await Task.Delay(80);Check(session.IsActive,"closing the transport early still leaves time to play buffered farewell audio");
                buffered.HasPendingAudio=false;await Eventually(()=>!session.IsActive);
            }
            var doubao=new FakeSocket();var doubaoOutput=new FakeOutput();var doubaoSettings=cfg.Copy();doubaoSettings.Live.Protocol="doubao-realtime";
            using(var session=new GeminiLiveSession(()=>doubao,()=>new FakeMic(),()=>doubaoOutput))
            {
                doubao.Push("{\"type\":\"session.created\"}");await session.StartAsync(doubaoSettings,"fixture");
                doubao.Push("{\"type\":\"conversation.item.input_audio_transcription.completed\",\"transcript\":\"再见\"}");
                await Eventually(()=>doubao.Sent.Count==2);Check(doubao.Sent[1].Contains("input_audio_mute.commit"),"Doubao receives the mute control while preparing the farewell");
                doubao.Push("{\"type\":\"response.audio.delta\",\"delta\":\"AQIDBA==\"}");
                doubao.Push("{\"type\":\"response.done\"}");
                await Eventually(()=>doubao.Sent.Count==3);Check(doubaoOutput.Chunks==1 && doubao.Sent[2].Contains("session.close"),"Doubao receives a close control after farewell audio");
                doubao.Push("{\"type\":\"session.closed\"}");await Eventually(()=>!session.IsActive);
            }
        }
        static string Event(object message){return new JavaScriptSerializer().Serialize(message);}
        static async Task CheckSemanticHangup(PetSettings settings)
        {
            const string farewell="今天的线上碰头就到这里吧，改天接着聊";
            const string keepTalking="先别挂，我还有一个问题";
            foreach(bool realtime in new[]{false,true})
            {
                var cfg=settings.Copy();cfg.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1/v1",Model="intent-fixture"};
                if(realtime)cfg.Live=new ConnectionSettings{BaseUrl="ws://127.0.0.1/live",Model="fixture",Protocol="openai-realtime"};
                var socket=new FakeSocket();var speaker=new FakeOutput{HasPendingAudio=true};var classifier=new IntentApi();
                using(var session=new GeminiLiveSession(()=>socket,()=>new FakeMic(),()=>speaker,intentApi:()=>classifier))
                {
                    socket.Push(realtime?"{\"type\":\"session.updated\"}":"{\"setupComplete\":{}}");await session.StartAsync(cfg,"fixture");
                    Action<string> speech=text=>socket.Push(realtime?Event(new {type="conversation.item.input_audio_transcription.completed",transcript=text}):
                        Event(new {serverContent=new {inputTranscription=new {text=text,finished=true}}}));
                    speech(keepTalking);await Eventually(()=>classifier.Calls==1);classifier.Result.TrySetResult("CONTINUE");
                    speech("你刚才说的是‘再见’吗？");
                    await Task.Delay(70);Check(session.IsActive && classifier.Calls==1,"an explicit question or quotation cannot trigger semantic hangup");
                    speech(farewell);await Eventually(()=>classifier.Calls==2);
                    Check(classifier.Text==farewell && classifier.Model=="intent-fixture","semantic hangup uses only the final user utterance on the configured text model");
                    classifier.Result.TrySetResult("HANG_UP");
                    socket.Push(realtime?"{\"type\":\"response.output_audio.delta\",\"delta\":\"AQIDBA==\"}":"{\"serverContent\":{\"modelTurn\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"audio/pcm;rate=24000\",\"data\":\"AQIDBA==\"}}]}}}");
                    socket.Push(realtime?"{\"type\":\"response.done\"}":"{\"serverContent\":{\"turnComplete\":true}}");
                    await Eventually(()=>speaker.Chunks==1);Check(session.IsActive,"semantic farewell keeps the playback buffer alive");
                    speaker.HasPendingAudio=false;await Eventually(()=>!session.IsActive);
                    Check(speaker.Disposed,"a natural closing line hangs up after playback on "+(realtime?"Realtime":"Gemini"));
                }
            }
            var continued=settings.Copy();continued.Live=new ConnectionSettings{BaseUrl="ws://127.0.0.1/live",Model="fixture",Protocol="openai-realtime"};
            continued.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1/v1",Model="intent-fixture"};
            var renewedSocket=new FakeSocket();var renewedApi=new IntentApi();var renewedSpeaker=new FakeOutput();
            using(var session=new GeminiLiveSession(()=>renewedSocket,()=>new FakeMic(),()=>renewedSpeaker,intentApi:()=>renewedApi))
            {
                renewedSocket.Push("{\"type\":\"session.updated\"}");await session.StartAsync(continued,"fixture");
                renewedSocket.Push(Event(new {type="conversation.item.input_audio_transcription.completed",transcript=farewell,item_id="old"}));
                await Eventually(()=>renewedApi.Calls==1);var previous=renewedApi.Result;
                renewedSocket.Push("{\"type\":\"input_audio_buffer.speech_started\",\"item_id\":\"new\"}");
                await Eventually(()=>renewedSpeaker.Interruptions==1);
                previous.TrySetResult("HANG_UP");await Task.Delay(80);
                Check(session.IsActive,"a late positive decision cannot end newer user speech");
                await session.StopAsync();
            }
        }
        sealed class IntentApi:IConversationApi
        {
            public int Calls;public string Text,Model;public TaskCompletionSource<string> Result;
            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken token)
            {
                if(messages.Count!=2 || messages[0].Role!="system" || messages[1].Role!="user")throw new Exception("intent input includes context outside its single utterance");
                Text=messages[1].Content;Model=settings.Model;Result=new TaskCompletionSource<string>();Interlocked.Increment(ref Calls);return Result.Task;
            }
            public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] audio,CancellationToken token){throw new NotSupportedException();}
            public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string text,CancellationToken token){throw new NotSupportedException();}
            public void Dispose(){}
        }
        static async Task Eventually(Func<bool> test,int checks=100){for(int i=0;i<checks;i++){if(test())return;await Task.Delay(20);}throw new Exception("event timed out");}
        static void Check(bool yes,string description){if(!yes)throw new Exception(description);passed++;Console.WriteLine("PASS "+description);}
        sealed class FakeSocket : ILiveSocket
        {
            readonly Queue<string> received=new Queue<string>();readonly SemaphoreSlim ready=new SemaphoreSlim(0);public readonly List<string> Sent=new List<string>();public bool Disposed;
            public void Push(string value){lock(received)received.Enqueue(value);ready.Release();}
            public Task ConnectAsync(ConnectionSettings cfg,CancellationToken token){return Task.FromResult(0);}
            public Task SendTextAsync(string text,CancellationToken token){lock(Sent)Sent.Add(text);return Task.FromResult(0);}
            public async Task<string> ReceiveTextAsync(CancellationToken token){await ready.WaitAsync(token);lock(received){var message=received.Dequeue();if(message==null)throw new ApiException("Fixture transport closed");return message;}}
            public void Abort(){} public void Dispose(){Disposed=true;}
        }
        sealed class FakeMic : IPcmMicrophone
        {public event Action<byte[]> PcmAvailable;public event Action<string> Failed{add{}remove{}}public bool Started,Disposed;public void Start(){Started=true;}public void Emit(byte[] bytes){PcmAvailable(bytes);}public void Dispose(){Disposed=true;}}
        sealed class FakeOutput : IGuardedLiveAudioOutput,ILiveAudioFailureSource
        {public event Action<string> Failed;public void ReportFailure(string message){if(Failed!=null)Failed(message);}public int Chunks,Rate,Volume,Interruptions;public bool Disposed;volatile bool pending;public bool HasPendingAudio{get{return pending;}set{pending=value;}}public bool TryEnqueue(byte[] bytes,int rate,Func<bool> permit){if(permit!=null&&!permit())return false;Enqueue(bytes,rate);return true;}public void Enqueue(byte[] bytes,int rate){Rate=rate;Interlocked.Increment(ref Chunks);}public void Interrupt(){Interruptions++;}public void SetVolume(int value){Volume=value;}public void Dispose(){Disposed=true;}}
        sealed class NoopApi:IConversationApi
        {
            public Task<string> ChatAsync(ConnectionSettings c,IList<ChatMessage> messages,CancellationToken token){return Task.FromResult("unused");}
            public Task<string> TranscribeAsync(ConnectionSettings c,byte[] wav,CancellationToken token){return Task.FromResult("unused");}
            public Task<byte[]> SpeechAsync(ConnectionSettings c,string voice,string text,CancellationToken token){return Task.FromResult(new byte[0]);}
            public void Dispose(){}
        }
        sealed class NoopSpeech:IReplySpeech
        {public Task SpeakAsync(string reply,PetSettings settings,CancellationToken token){return Task.FromResult(0);}public void SetVolume(int volume){}public void Stop(){}public void Dispose(){} }
        internal sealed class WebSocketFixture : IDisposable
        {
            readonly System.Net.Sockets.TcpListener listener;System.Net.Sockets.TcpClient client;public string Url,Setup,Audio;public bool Bearer;readonly Task work;readonly int opcode;readonly string ending;
            public WebSocketFixture(bool binary=false,string terminal="complete"){ending=terminal;opcode=binary?2:1;listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();Url="ws://127.0.0.1:"+((System.Net.IPEndPoint)listener.LocalEndpoint).Port+"/live";work=Task.Run((Func<Task>)Serve);}
            async Task Serve()
            {
                try
                {
                    client=await listener.AcceptTcpClientAsync();client.ReceiveTimeout=4000;using(var stream=client.GetStream())
                    {
                        var bytes=new System.IO.MemoryStream();int marker=0;byte[] end={13,10,13,10};while(marker<4){int next=stream.ReadByte();if(next<0 || bytes.Length>32768)throw new System.IO.IOException();bytes.WriteByte((byte)next);marker=next==end[marker]?marker+1:0;}
                        string headers=System.Text.Encoding.ASCII.GetString(bytes.ToArray());Bearer=headers.IndexOf(ending=="doubao"?"X-Api-Key: fixture-only":"Authorization: Bearer fixture-only",StringComparison.OrdinalIgnoreCase)>=0;string key="";foreach(string line in headers.Split(new[]{"\r\n"},StringSplitOptions.None))if(line.StartsWith("Sec-WebSocket-Key:",StringComparison.OrdinalIgnoreCase))key=line.Substring(18).Trim();
                        string accept;using(var sha=System.Security.Cryptography.SHA1.Create())accept=Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(key+"258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                        byte[] response=System.Text.Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: "+accept+"\r\n\r\n");await stream.WriteAsync(response,0,response.Length);Setup=await ReadFrame(stream);
                        byte[] setup=System.Text.Encoding.UTF8.GetBytes(ending=="doubao"?"{\"type\":\"session.created\"}":ending=="realtime"?"{\"type\":\"session.updated\"}":"{\"setupComplete\":{},\"note\":\"鱼\"}");int split=setup.Length-(opcode==2?4:3);await Frame(stream,opcode,false,setup,0,split);await Frame(stream,0,true,setup,split,setup.Length-split);
                        Audio=await ReadFrame(stream);string body="{\"serverContent\":{\"inputTranscription\":{\"text\":\"真实麦克风输入\"},\"outputTranscription\":{\"text\":\"真实 WS 回复\"},\"modelTurn\":{\"parts\":[{\"inlineData\":{\"mimeType\":\"audio/pcm;rate=24000\",\"data\":\"AQIDBA==\"}}]}"+(ending=="complete"?",\"turnComplete\":true":"")+"}}";if(ending=="realtime"||ending=="doubao")body="{\"type\":\"response.output_audio.delta\",\"delta\":\"AQIDBA==\"}";byte[] turn=System.Text.Encoding.UTF8.GetBytes(body);await Frame(stream,opcode,true,turn,0,turn.Length);
                        if(ending=="interrupted"){byte[] interrupt=System.Text.Encoding.UTF8.GetBytes("{\"serverContent\":{\"interrupted\":true}}");await Frame(stream,opcode,true,interrupt,0,interrupt.Length);}
                        byte[] buffer=new byte[8192];while(await stream.ReadAsync(buffer,0,buffer.Length)>0){}
                    }
                }
                catch(System.IO.IOException){}catch(System.Net.Sockets.SocketException){}catch(ObjectDisposedException){}
            }
            static async Task<string> ReadFrame(System.IO.Stream stream)
            {
                byte[] first=await Read(stream,2);int length=first[1]&127;if(length==126){var ext=await Read(stream,2);length=ext[0]*256+ext[1];}if(length>65535)throw new System.IO.IOException();bool masked=(first[1]&128)!=0;byte[] mask=masked?await Read(stream,4):new byte[4];byte[] body=await Read(stream,length);if(masked)for(int i=0;i<body.Length;i++)body[i]^=mask[i%4];return System.Text.Encoding.UTF8.GetString(body);
            }
            static async Task<byte[]> Read(System.IO.Stream stream,int length){byte[] bytes=new byte[length];int offset=0;while(offset<length){int count=await stream.ReadAsync(bytes,offset,length-offset);if(count==0)throw new System.IO.IOException();offset+=count;}return bytes;}
            static async Task Frame(System.IO.Stream stream,int opcode,bool final,byte[] bytes,int offset,int length){var header=length<126?new byte[]{(byte)(opcode|(final?128:0)),(byte)length}:new byte[]{(byte)(opcode|(final?128:0)),126,(byte)(length>>8),(byte)length};await stream.WriteAsync(header,0,header.Length);await stream.WriteAsync(bytes,offset,length);}
            public void Dispose(){listener.Stop();if(client!=null)client.Close();}
        }
    }
}

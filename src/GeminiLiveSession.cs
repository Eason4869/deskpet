using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu
{
    public interface ILiveSocket : IDisposable
    {
        Task ConnectAsync(ConnectionSettings settings,CancellationToken token);
        Task SendTextAsync(string text,CancellationToken token);
        Task<string> ReceiveTextAsync(CancellationToken token);
        void Abort();
    }
    public sealed class GeminiLiveSocket : ILiveSocket
    {
        readonly ClientWebSocket socket=new ClientWebSocket(); readonly SemaphoreSlim sendGate=new SemaphoreSlim(1,1);
        public static Uri Endpoint(ConnectionSettings settings)
        {
            Uri uri;
            if(settings==null || String.IsNullOrWhiteSpace(settings.Model) || !Uri.TryCreate(settings.BaseUrl,UriKind.Absolute,out uri) || !(uri.Scheme=="wss" || (uri.Scheme=="ws" && uri.IsLoopback)) || uri.UserInfo.Length>0 || uri.Query.Length>0 || uri.Fragment.Length>0) throw new ApiException(TextResources.Get("geminiLiveSession.endpoint.text"));
            string key=settings.ApiKey;if(key.Length==0 && !uri.IsLoopback)throw new ApiException(TextResources.Get("geminiLiveSession.endpoint.text.alternativeA"));
            if(key.IndexOfAny(new[]{'\r','\n'})>=0)throw new ApiException(TextResources.Get("geminiLiveSession.endpoint.text.alternativeB"));
            if(settings.Protocol=="doubao-realtime")return uri;
            if(Realtime(settings.Protocol))return new UriBuilder(uri){Query="model="+Uri.EscapeDataString(settings.Model)}.Uri;
            return new Uri(uri.AbsoluteUri+(key.Length==0 ? "" : "?key="+Uri.EscapeDataString(key)));
        }
        internal static bool Realtime(string protocol){return protocol=="openai-realtime" || protocol=="qwen-realtime" || protocol=="grok-realtime" || protocol=="doubao-realtime";}
        public async Task ConnectAsync(ConnectionSettings settings,CancellationToken token)
        {if(Realtime(settings.Protocol)&&settings.ApiKey.Length>0)socket.Options.SetRequestHeader(settings.Protocol=="doubao-realtime"?"X-Api-Key":"Authorization",settings.Protocol=="doubao-realtime"?settings.ApiKey:"Bearer "+settings.ApiKey);socket.Options.Proxy=settings.UseProxy ? new WebProxy(ProxyConfiguration.Endpoint(settings.ProxyAddress),false) : null;socket.Options.KeepAliveInterval=TimeSpan.FromSeconds(20);await socket.ConnectAsync(Endpoint(settings),token).ConfigureAwait(false);}
        public async Task SendTextAsync(string text,CancellationToken token)
        {
            await sendGate.WaitAsync(token).ConfigureAwait(false);
            try{byte[] bytes=Encoding.UTF8.GetBytes(text);await socket.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,token).ConfigureAwait(false);}finally{sendGate.Release();}
        }
        public async Task<string> ReceiveTextAsync(CancellationToken token)
        {
            using(var message=new MemoryStream())
            {
                byte[] buffer=new byte[8192];WebSocketReceiveResult result;
                // Gemini sends JSON in binary WebSocket messages as well as text messages.
                // Assemble all fragments before decoding UTF-8; PCM remains base64 inside JSON.
                do{result=await socket.ReceiveAsync(new ArraySegment<byte>(buffer),token).ConfigureAwait(false);if(result.MessageType==WebSocketMessageType.Close)throw new ApiException(TextResources.Get("geminiLiveSession.receiveTextAsync.text"));if((result.MessageType!=WebSocketMessageType.Text && result.MessageType!=WebSocketMessageType.Binary) || message.Length+result.Count>2*1024*1024)throw new ApiException(TextResources.Get("geminiLiveSession.receiveTextAsync.text.alternativeA"));message.Write(buffer,0,result.Count);}while(!result.EndOfMessage);
                return Encoding.UTF8.GetString(message.ToArray());
            }
        }
        public void Abort(){socket.Abort();} public void Dispose(){socket.Dispose();sendGate.Dispose();}
    }
    public sealed class GeminiLiveSession : IDisposable
    {
        public Dafeiyu.Maintenance.DataMaintenanceGate Maintenance {get;private set;}
        readonly Func<ILiveSocket> sockets;readonly Func<IPcmMicrophone> microphones;readonly Func<ILiveAudioOutput> speakers;readonly object gate=new object();
        readonly Func<IConversationApi> createIntentApi;
        CancellationTokenSource cancellation;ILiveSocket socket;IPcmMicrophone microphone;ILiveAudioOutput speaker;Task running;TaskCompletionSource<bool> configured;bool disposed;int volume;
        int successfulConnections;bool closeDoubao;TaskCompletionSource<bool> remoteClosed;
        internal int SuccessfulConnections {get{return Volatile.Read(ref successfulConnections);}}
        public bool IsActive {get{lock(gate)return running!=null;}} string rawStatus;LocalizedMessage localizedStatus;
        public string Status {get{var status=localizedStatus;return status==null?rawStatus:status.Value;}private set{rawStatus=value;localizedStatus=null;}}
        public event Action StateChanged;public event Action<string,string> PartialTranscript;public event Action<string,string> TurnCompleted;
        public event Action EndedByVoice;
        public event Action<string,string,string> TurnCommitted;
        public Func<string> RelationshipCompanion {get;set;}
        public event Action<RelationshipLiveTurn> LogicalTurnCommitted;
        double inputLevel;long inputAt;
        public double InputLevel {get{return DateTime.UtcNow.Ticks-Interlocked.Read(ref inputAt)>TimeSpan.TicksPerSecond/3?0:Volatile.Read(ref inputLevel);}}
        public double OutputLevel {get{lock(gate){var meter=speaker as IAudioLevelSource;return meter==null?0:meter.AudioLevel;}}}
#if !PORTABLE
        public GeminiLiveSession() : this(null){}
        public GeminiLiveSession(Dafeiyu.Maintenance.DataMaintenanceGate maintenance) : this(()=>new GeminiLiveSocket(),()=>new AudioRecorder(true),()=>new PcmOutput(),maintenance){}
#endif
        public GeminiLiveSession(Func<ILiveSocket> transport,Func<IPcmMicrophone> capture,Func<ILiveAudioOutput> output,Dafeiyu.Maintenance.DataMaintenanceGate maintenance=null,Func<IConversationApi> intentApi=null)
        {
            Maintenance=maintenance??new Dafeiyu.Maintenance.DataMaintenanceGate();
            sockets=transport;microphones=capture;speakers=output;createIntentApi=intentApi??(()=>new ApiClient(TimeSpan.FromSeconds(5)));
            SetStatus(TextResources.Message("geminiLiveSession.geminiLiveSession.status"));
        }
        internal static bool HasConfiguredModel(ConnectionSettings connection)
        {
            if(connection==null || String.IsNullOrWhiteSpace(connection.Model) || connection.SubscriptionAccountDisconnected ||
                (connection.Protocol??"").EndsWith("-cli",StringComparison.Ordinal))return false;
#if !PORTABLE
            if(CodexOAuth.IsCodex(connection))return !String.IsNullOrEmpty(connection.OAuthRegistrationId);
#endif
            try{GeminiLiveSocket.Endpoint(connection);return true;}
            catch(ApiException){return false;}
        }
        public async Task StartAsync(PetSettings settings,string persona)
        {
            var language=LanguageRequestScope.Capture();
            settings=settings.Copy();
            if((settings.Live.Protocol??"").EndsWith("-cli",StringComparison.Ordinal))throw new ApiException(TextResources.Get("modelSettings.media.cliMic"));
#if !PORTABLE
            if(CodexOAuth.IsCodex(settings.Live))await PrepareSubscriptionLive(settings.Live).ConfigureAwait(false);
#endif
            GeminiLiveSocket.Endpoint(settings.Live);
            lock(gate)
            {
                if(disposed)throw new ObjectDisposedException("GeminiLiveSession");if(running!=null)throw new InvalidOperationException(TextResources.Get("geminiLiveSession.startAsync.text"));
                var admission=Maintenance.EnterActivity();try{
                cancellation=new CancellationTokenSource();configured=new TaskCompletionSource<bool>();remoteClosed=new TaskCompletionSource<bool>();closeDoubao=settings.Live.Protocol=="doubao-realtime";volume=settings.Volume;
                var snapshot=settings.Copy();string prompt=ReplyLanguagePolicy.Apply(PersonaProfiles.LocalizeDefaultPrompt(persona,language)+
                    "\nIn this live voice call, recognize when the caller is personally ending this call, including informal, indirect, and culturally natural ways of saying they are leaving. Give one short spoken farewell in your own persona and do not ask a follow-up question. A quoted goodbye, question, interrupted sentence, or discussion about ending something else is ordinary conversation.",language);
                running=Task.Run(async()=>{try{await Run(snapshot,prompt,cancellation.Token).ConfigureAwait(false);}finally{admission.Dispose();}});
                }catch{admission.Dispose();throw;}
            }
            Task timeout=Task.Delay(TimeSpan.FromSeconds(25));Task first=await Task.WhenAny(configured.Task,timeout);
            if(first==timeout){await StopAsync();throw new ApiException(TextResources.Get("geminiLiveSession.startAsync.text.alternativeA"));}
            Exception failure=null;try{await configured.Task;}catch(Exception e){failure=e;}
            if(failure!=null){await StopAsync();throw failure;}
        }
        void SetStatus(LocalizedMessage status){localizedStatus=status;rawStatus=null;if(!disposed&&StateChanged!=null)StateChanged();}
        void SetStatus(string status){Status=status;if(!disposed && StateChanged!=null)StateChanged();}
        static string Json(object value){return new JavaScriptSerializer{MaxJsonLength=2*1024*1024}.Serialize(value);}
#if !PORTABLE
        static async Task PrepareSubscriptionLive(ConnectionSettings connection)
        {
            var payload=Json(new {session=new {type="realtime",model=connection.Model}});
            using(var cancel=new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            using(var http=CodexOAuth.CreateClient(connection))
            using(var message=new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Post,"https://api.openai.com/v1/realtime/client_secrets")){
                message.Content=new System.Net.Http.StringContent(payload,Encoding.UTF8,"application/json");
                await CodexOAuth.AuthorizeMediaAsync(connection,message,cancel.Token).ConfigureAwait(false);
                using(var response=await http.SendAsync(message,cancel.Token).ConfigureAwait(false)){
                    if(!response.IsSuccessStatusCode)throw new ApiException(TextResources.Format("modelSettings.media.authFailed",(int)response.StatusCode));
                    var data=CodexOAuth.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));var secret=Value(data,"value");
                    if(String.IsNullOrWhiteSpace(secret))throw new ApiException(TextResources.Get("modelSettings.media.missingSecret"));
                    connection.Protocol="openai-realtime";connection.BaseUrl="wss://api.openai.com/v1/realtime";connection.ApiKey=secret;
                }
            }
        }
#endif
        static string Value(Dictionary<string,object> values,string key){object raw;return values.TryGetValue(key,out raw)?raw as string??"":"";}
        static readonly HashSet<string> HangupPhrases=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "退出","退出通话","退出通話","退下","再见","再見","拜拜","挂了","掛了","我挂了","我掛了",
            "我先挂了","我先掛了","那我先挂了","那我先掛了","挂断","掛斷","挂断通话","掛斷通話","结束通话","結束通話",
            "bye","goodbye","hang up","end the call"
        };
        static bool IsHangup(string text)
        {
            // Only a complete, standalone command qualifies. Retain question marks and quotes.
            return HangupPhrases.Contains(text.Trim().TrimEnd('.','!','。','！').TrimEnd());
        }
        sealed class GeminiHangupInput
        {
            readonly Func<string,bool> isCandidate;
            string text="";
            bool awaitingFinalTranscript;
            long replyCompletedAt,lateTextAt;
            internal GeminiHangupInput(Func<string,bool> isCandidate){this.isCandidate=isCandidate;}
            static long Now {get{return System.Diagnostics.Stopwatch.GetTimestamp();}}
            static double SecondsSince(long timestamp){return (Now-timestamp)/(double)System.Diagnostics.Stopwatch.Frequency;}
            bool RecentReply {get{return replyCompletedAt!=0&&SecondsSince(replyCompletedAt)<2;}}
            internal string Observe(Dictionary<string,object> content,bool interrupted,bool replyComplete,out bool farewellComplete)
            {
                farewellComplete=false;
                if(interrupted){Reset();return null;}
                if(replyCompletedAt!=0 && !awaitingFinalTranscript && (!RecentReply ||
                    content.ContainsKey("interimInputTranscription") || content.ContainsKey("modelTurn")))Reset();
                object raw,finished;
                if(content.TryGetValue("inputTranscription",out raw))
                {
                    var data=raw as Dictionary<string,object>;
                    if(data!=null)
                    {
                        text+=Value(data,"text");
                        if(text.Length>50000)throw new ApiException(TextResources.Get("geminiLiveSession.transcript.text"));
                        if(data.TryGetValue("finished",out finished) && finished is bool)
                        {
                            if((bool)finished){farewellComplete=replyComplete||RecentReply;return TakeTranscript();}
                            awaitingFinalTranscript=true;
                        }
                        if(RecentReply&&!awaitingFinalTranscript)lateTextAt=Now;
                    }
                }
                if(!replyComplete)return null;
                // A reply may finish before the input transcription arrives.
                if(awaitingFinalTranscript || text.Length==0){replyCompletedAt=Now;return null;}
                if(isCandidate(text)){replyCompletedAt=lateTextAt=Now;return null;}
                Reset();return null;
            }
            internal bool TryLateCommandDelay(long lastAudibleInput,out TimeSpan delay)
            {
                delay=TimeSpan.Zero;
                if(lateTextAt==0 || awaitingFinalTranscript || !RecentReply || lastAudibleInput>replyCompletedAt || !isCandidate(text))return false;
                // Gemini can send input after turnComplete. Leave time for additional words
                // and abandon this inference when the caller starts speaking again.
                delay=TimeSpan.FromSeconds(Math.Max(0,.45-SecondsSince(lateTextAt)));
                return true;
            }
            internal string TakeTranscript(){string utterance=text;Reset();return utterance;}
            void Reset(){text="";awaitingFinalTranscript=false;replyCompletedAt=lateTextAt=0;}
        }
        static object RealtimeSetup(PetSettings settings,string persona)
        {
            string protocol=settings.Live.Protocol;
            string voice=settings.ModelVoice("live");
            var session=new Dictionary<string,object>{{"instructions",persona}};
            if(protocol=="doubao-realtime"){
                session["model"]=settings.Live.Model;
                var output=new Dictionary<string,object>{{"format",new {type="pcm_s16le",rate=24000}}};
                if(!String.IsNullOrWhiteSpace(voice))output["voice"]=voice;
                session["audio"]=new {input=new {format=new {type="pcm",rate=16000}},output=output};
                return new {type="session.create",session=session};
            }
            if(protocol=="qwen-realtime"){
                session["modalities"]=new[]{"text","audio"};session["voice"]=voice;
                session["turn_detection"]=new {type="server_vad"};
                session["input_audio_transcription"]=new {model="qwen3-asr-flash-realtime"};
            }else{
                bool openai=protocol=="openai-realtime";
                var input=new Dictionary<string,object>{{"format",new {type="audio/pcm",rate=openai?24000:16000}}};
                var output=new Dictionary<string,object>{{"format",new {type="audio/pcm",rate=24000}}};
                if(openai){session["type"]="realtime";output["voice"]=voice;input["turn_detection"]=new {type="server_vad"};input["transcription"]=new {model="whisper-1"};}
                else{session["voice"]=voice;session["turn_detection"]=new {type="server_vad"};}
                session["audio"]=new {input=input,output=output};
            }
            return new {type="session.update",session=session};
        }
        static byte[] Pcm24k(byte[] pcm)
        {
            int count=pcm.Length/2;var output=new byte[count*3/2*2];
            for(int i=0;i<output.Length/2;i++){
                int index=i*2/3, fraction=i*2%3;
                int a=BitConverter.ToInt16(pcm,index*2),b=BitConverter.ToInt16(pcm,Math.Min(count-1,index+1)*2);
                int sample=(a*(3-fraction)+b*fraction)/3;
                output[i*2]=(byte)sample;output[i*2+1]=(byte)(sample>>8);
            }
            return output;
        }
        async Task Run(PetSettings settings,string persona,CancellationToken token)
        {
            Task sending=null;var queue=new BlockingCollection<byte[]>(32);string user="",reply="",logicalTurnId=null,companionId=null;
            bool endedByVoice=false;int muteMicrophone=0;long lastAudibleInput=0;
            var farewellDeadline=CancellationTokenSource.CreateLinkedTokenSource(token);
            var intent=new LiveHangupIntent(settings.Text,createIntentApi,token);
            Func<bool,Task<bool>> startFarewell=async delegate(bool replyComplete)
            {
                endedByVoice=true;
                Volatile.Write(ref muteMicrophone,1);
                if(replyComplete)return true;
                farewellDeadline.CancelAfter(TimeSpan.FromSeconds(6));
                if(settings.Live.Protocol=="doubao-realtime")
                {
                    try{await socket.SendTextAsync(Json(new {type="input_audio_mute.commit"}),farewellDeadline.Token).ConfigureAwait(false);}
                    catch(WebSocketException){return true;}
                    catch(OperationCanceledException){token.ThrowIfCancellationRequested();return true;}
                }
                return false;
            };
            try
            {
                SetStatus(TextResources.Message("geminiLiveSession.run.setStatus"));socket=sockets();
                using(var connect=CancellationTokenSource.CreateLinkedTokenSource(token)){connect.CancelAfter(TimeSpan.FromSeconds(20));await socket.ConnectAsync(settings.Live,connect.Token).ConfigureAwait(false);}
                string model=settings.Live.Model.StartsWith("models/",StringComparison.Ordinal) ? settings.Live.Model : "models/"+settings.Live.Model;
                bool realtime=GeminiLiveSocket.Realtime(settings.Live.Protocol);
                if(realtime)await socket.SendTextAsync(Json(RealtimeSetup(settings,persona)),token).ConfigureAwait(false);
                else await socket.SendTextAsync(Json(new {setup=new {model=model,generationConfig=new {responseModalities=new[]{"AUDIO"},speechConfig=new {voiceConfig=new {prebuiltVoiceConfig=new {voiceName=settings.ModelVoice("live")}}}},systemInstruction=new {parts=new[]{new {text=persona}}},inputAudioTranscription=new {},outputAudioTranscription=new {}}}),token).ConfigureAwait(false);
                bool ready=false;string latestSpeechItem="";
                bool realtimeAudioReceived=false,realtimeReplyCompleted=false;
                var geminiHangup=new GeminiHangupInput(text=>IsHangup(text)||intent.CanClassify(text));
                Task<string> incoming=null;
                while(!token.IsCancellationRequested)
                {
                    string message;
                    try
                    {
                        if(incoming==null)incoming=socket.ReceiveTextAsync(farewellDeadline.Token);
                        if(intent.Pending!=null && await Task.WhenAny(incoming,intent.Pending).ConfigureAwait(false)!=incoming && !incoming.IsCompleted)
                        {
                            bool hangup=await intent.Pending.ConfigureAwait(false);
                            bool farewellReady=intent.ReplyComplete;
                            intent.Clear();
                            if(hangup && !token.IsCancellationRequested &&
                                await startFarewell(farewellReady).ConfigureAwait(false))
                            {
                                ObserveLateReceive(incoming);
                                break;
                            }
                        }
                        TimeSpan lateDelay;
                        if(!realtime && !endedByVoice && geminiHangup.TryLateCommandDelay(Interlocked.Read(ref lastAudibleInput),out lateDelay) &&
                            await Task.WhenAny(incoming,Task.Delay(lateDelay,token)).ConfigureAwait(false)!=incoming &&
                            !incoming.IsCompleted && !token.IsCancellationRequested && geminiHangup.TryLateCommandDelay(Interlocked.Read(ref lastAudibleInput),out lateDelay))
                        {
                            string utterance=geminiHangup.TakeTranscript();
                            if(IsHangup(utterance))
                            {
                                await startFarewell(true).ConfigureAwait(false);
                                ObserveLateReceive(incoming);
                                break;
                            }
                            intent.Start(utterance,true);
                            continue;
                        }
                        message=await incoming.ConfigureAwait(false);
                        incoming=null;
                    }
                    catch(OperationCanceledException){if(endedByVoice&&!token.IsCancellationRequested)break;throw;}
                    catch(ApiException){if(endedByVoice&&!token.IsCancellationRequested)break;throw;}
                    catch(WebSocketException){if(endedByVoice&&!token.IsCancellationRequested)break;throw;}
                    token.ThrowIfCancellationRequested();
                    var json=new JavaScriptSerializer{MaxJsonLength=2*1024*1024}.DeserializeObject(message) as Dictionary<string,object>;
                    if(json==null)throw new ApiException(TextResources.Get("geminiLiveSession.run.text"));
                    if(realtime){
                        string type=Value(json,"type");
                        if(type=="session.closed"){remoteClosed.TrySetResult(true);break;}
                        if(type=="error"){object detail;json.TryGetValue("error",out detail);var error=detail as Dictionary<string,object>;string code=error==null?"":Value(error,"code");if(!String.IsNullOrEmpty(settings.Live.ApiKey)&&code.Contains(settings.Live.ApiKey))code="";throw new ApiException(TextResources.Format("modelSettings.media.liveRejected",System.Text.RegularExpressions.Regex.Replace(code,"[^a-zA-Z0-9_.-]","")).TrimEnd());}
                        if(type=="session.updated" || settings.Live.Protocol=="doubao-realtime" && type=="session.created")json["setupComplete"]=true;
                        else if(ready){
                            if(type=="response.audio.delta" || type=="response.output_audio.delta"){speaker.Enqueue(Convert.FromBase64String(Value(json,"delta")),24000);realtimeAudioReceived=true;}
                            if(type=="input_audio_buffer.speech_started" && !endedByVoice){intent.Clear();speaker.Interrupt();latestSpeechItem=Value(json,"item_id");realtimeAudioReceived=realtimeReplyCompleted=false;}
                            if(type=="conversation.item.input_audio_transcription.completed" && !endedByVoice){
                                string item=Value(json,"item_id");
                                string transcript=Value(json,"transcript");
                                if(latestSpeechItem.Length==0 || item.Length==0 || item==latestSpeechItem){
                                    intent.Clear();
                                    if(IsHangup(transcript)){
                                        if(await startFarewell(realtimeReplyCompleted).ConfigureAwait(false))break;
                                        continue;
                                    }
                                    intent.Start(transcript,realtimeReplyCompleted);
                                    user=transcript;if(logicalTurnId==null){logicalTurnId="live-"+Guid.NewGuid().ToString("N");companionId=RelationshipCompanion==null?null:RelationshipCompanion();}
                                }
                            }
                            if(type=="response.audio_transcript.done" || type=="response.output_audio_transcript.done")reply=Value(json,"transcript");
                            if(type=="response.done"){object rawResponse;json.TryGetValue("response",out rawResponse);var response=rawResponse as Dictionary<string,object>;
                                string state=response==null?"":Value(response,"status");bool completeReply=state==""||state=="completed";
                                if(endedByVoice){if(completeReply)break;continue;}
                                if(completeReply && intent.Pending!=null)intent.ReplyComplete=true;
                                realtimeReplyCompleted=completeReply&&realtimeAudioReceived;realtimeAudioReceived=false;
                                Commit(user,reply,completeReply?"complete":state,logicalTurnId,companionId);user=reply="";logicalTurnId=companionId=null;}
                            continue;
                        }
                    }
                    if(json.ContainsKey("error"))throw new ApiException(TextResources.Get("geminiLiveSession.run.text.alternativeA"));
                    if(json.ContainsKey("setupComplete") && !ready)
                    {
                        ready=true;speaker=speakers();speaker.SetVolume(volume);microphone=microphones();
                        var failures=speaker as ILiveAudioFailureSource;
                        if(failures!=null)failures.Failed+=delegate(string failure){if(token.IsCancellationRequested)return;SetStatus(failure);cancellation.Cancel();socket.Abort();};
                        microphone.PcmAvailable+=delegate(byte[] bytes){
                            if(token.IsCancellationRequested || Volatile.Read(ref muteMicrophone)!=0)return;
                            double level=AudioLevel.Pcm16(bytes);
                            if(level>.025)Interlocked.Exchange(ref lastAudibleInput,System.Diagnostics.Stopwatch.GetTimestamp());
                            Volatile.Write(ref inputLevel,level);Interlocked.Exchange(ref inputAt,DateTime.UtcNow.Ticks);
                            if(!queue.TryAdd(bytes)){SetStatus(TextResources.Message("geminiLiveSession.run.setStatus.alternativeA"));cancellation.Cancel();socket.Abort();}
                        };
                        microphone.Failed+=delegate(string failure){SetStatus(failure);cancellation.Cancel();socket.Abort();};
                        sending=Task.Run(async delegate {try{foreach(byte[] bytes in queue.GetConsumingEnumerable(token)){if(Volatile.Read(ref muteMicrophone)!=0)continue;await socket.SendTextAsync(realtime?Json(new {type="input_audio_buffer.append",audio=Convert.ToBase64String(settings.Live.Protocol=="openai-realtime"?Pcm24k(bytes):bytes)}):Json(new {realtimeInput=new {audio=new {data=Convert.ToBase64String(bytes),mimeType="audio/pcm;rate=16000"}}}),token).ConfigureAwait(false);}}catch(OperationCanceledException){}catch(Exception){SetStatus(TextResources.Message("geminiLiveSession.run.setStatus.alternativeB"));cancellation.Cancel();socket.Abort();}});
                        microphone.Start();Interlocked.Increment(ref successfulConnections);SetStatus(TextResources.Message("geminiLiveSession.run.setStatus.alternativeC"));configured.TrySetResult(true);
                    }
                    object raw;if(!json.TryGetValue("serverContent",out raw))continue;
                    if(!ready)throw new ApiException(TextResources.Get("geminiLiveSession.run.text.alternativeB"));
                    var content=(Dictionary<string,object>)raw;
                    bool interrupted=content.ContainsKey("interrupted") && Object.Equals(content["interrupted"],true);
                    if(!endedByVoice && (interrupted || content.ContainsKey("interimInputTranscription") || content.ContainsKey("inputTranscription")))intent.Clear();
                    if(logicalTurnId==null && content.ContainsKey("inputTranscription")){logicalTurnId="live-"+Guid.NewGuid().ToString("N");companionId=RelationshipCompanion==null?null:RelationshipCompanion();}
                    user=Transcript(content,"inputTranscription",user,"user");reply=Transcript(content,"outputTranscription",reply,"assistant");
                    bool complete=!interrupted && content.ContainsKey("turnComplete") && Object.Equals(content["turnComplete"],true);
                    bool replyComplete=complete && (!content.ContainsKey("waitingForInput") || !Object.Equals(content["waitingForInput"],true)) && Value(content,"interactionStatus")!="IN_PROGRESS";
                    if(interrupted){speaker.Interrupt();Commit(user,reply,"interrupted",logicalTurnId,companionId);user=reply="";logicalTurnId=companionId=null;}
                    if(!interrupted && content.TryGetValue("modelTurn",out raw))
                    {
                        var turn=(Dictionary<string,object>)raw;object parts;
                        if(turn.TryGetValue("parts",out parts))foreach(object item in (object[])parts)
                        {
                            var part=(Dictionary<string,object>)item;object inline;
                            if(part.TryGetValue("inlineData",out inline))
                            {
                                var audio=(Dictionary<string,object>)inline;string mime=audio["mimeType"] as string;int rate=24000;
                                if(mime==null || !mime.StartsWith("audio/pcm",StringComparison.OrdinalIgnoreCase))throw new ApiException(TextResources.Get("geminiLiveSession.run.text.alternativeC"));
                                int marker=mime.IndexOf("rate=",StringComparison.OrdinalIgnoreCase);if(marker>=0 && !Int32.TryParse(mime.Substring(marker+5).Split(';')[0],out rate))throw new ApiException(TextResources.Get("geminiLiveSession.run.text.alternativeD"));
                                speaker.Enqueue(Convert.FromBase64String((string)audio["data"]),rate);
                            }
                        }
                    }
                    bool farewellComplete;
                    if(!endedByVoice){
                        string utterance=geminiHangup.Observe(content,interrupted,replyComplete,out farewellComplete);
                        if(!String.IsNullOrWhiteSpace(utterance)){
                            if(IsHangup(utterance)){
                                if(await startFarewell(farewellComplete).ConfigureAwait(false))break;
                            }else intent.Start(utterance,farewellComplete);
                        }
                        if(replyComplete && intent.Pending!=null)intent.ReplyComplete=true;
                    }
                    if(endedByVoice){if(replyComplete)break;continue;}
                    if(complete){
                        Commit(user,reply,"complete",logicalTurnId,companionId);user=reply="";logicalTurnId=companionId=null;SetStatus(TextResources.Message("geminiLiveSession.run.setStatus.alternativeC"));
                    }
                }
                if(endedByVoice){
                    await WaitForFarewellPlaybackAsync(speaker as IGuardedLiveAudioOutput,token).ConfigureAwait(false);
                    if(settings.Live.Protocol=="doubao-realtime")await CloseDoubaoFromReceiveLoop(token).ConfigureAwait(false);
                }
            }
            catch(OperationCanceledException){configured.TrySetCanceled();}
            catch(Exception e)
            {
                if(token.IsCancellationRequested)configured.TrySetCanceled();
                else{string safe=e is ApiException || e is InvalidOperationException ? e.Message : TextResources.Get("geminiLiveSession.run.invalidOperationExceptionEMessage");SetStatus(safe);configured.TrySetException(new ApiException(safe));}
            }
            finally
            {
                if(token.IsCancellationRequested)endedByVoice=false;
                if(!endedByVoice)Commit(user,reply,token.IsCancellationRequested?"cancelled":"error",logicalTurnId,companionId);
                if(cancellation!=null)cancellation.Cancel();if(socket!=null)socket.Abort();
                intent.Dispose();
                farewellDeadline.Dispose();
                // Dispose the native recorder off its callback thread before completing its queue.
                if(microphone!=null)microphone.Dispose();queue.CompleteAdding();
            }
            if(sending!=null)await sending.ConfigureAwait(false);queue.Dispose();
            try
            {
                if(speaker!=null)speaker.Dispose();if(socket!=null)socket.Dispose();
            }
            finally
            {
                lock(gate){
                    if(endedByVoice){localizedStatus=TextResources.Message("geminiLiveSession.stopAsync.setStatus");rawStatus=null;}
                    running=null;microphone=null;speaker=null;socket=null;Volatile.Write(ref inputLevel,0);if(cancellation!=null)cancellation.Dispose();cancellation=null;
                }
                if(!disposed && StateChanged!=null)StateChanged();
                if(endedByVoice && !disposed && EndedByVoice!=null)EndedByVoice();
            }
        }
        static void ObserveLateReceive(Task incoming)
        {
            incoming.ContinueWith(t=>{var observed=t.Exception;},CancellationToken.None,TaskContinuationOptions.OnlyOnFaulted,TaskScheduler.Default);
        }
        static async Task WaitForFarewellPlaybackAsync(IGuardedLiveAudioOutput output,CancellationToken token)
        {
            if(output==null)return;
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            while(output.HasPendingAudio && elapsed.Elapsed.TotalSeconds<8)
                await Task.Delay(30,token).ConfigureAwait(false);
        }
        async Task CloseDoubaoFromReceiveLoop(CancellationToken token)
        {
            if(remoteClosed.Task.IsCompleted)return;
            bool send;lock(gate){send=closeDoubao;closeDoubao=false;}
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                timeout.CancelAfter(800);
                try
                {
                    if(send)await socket.SendTextAsync(Json(new {type="session.close"}),timeout.Token).ConfigureAwait(false);
                    while(!timeout.IsCancellationRequested)
                    {
                        string message=await socket.ReceiveTextAsync(timeout.Token).ConfigureAwait(false);
                        var payload=new JavaScriptSerializer{MaxJsonLength=2*1024*1024}.DeserializeObject(message) as Dictionary<string,object>;
                        if(payload!=null && Value(payload,"type")=="session.closed"){remoteClosed.TrySetResult(true);return;}
                    }
                }
                catch(OperationCanceledException){}catch(WebSocketException){}catch(ApiException){}catch(ObjectDisposedException){}
            }
        }
        string Transcript(Dictionary<string,object> content,string field,string current,string role)
        {
            object raw;if(!content.TryGetValue(field,out raw))return current;var data=(Dictionary<string,object>)raw;object text;
            if(data.TryGetValue("text",out text) && text is string){current+=(string)text;if(current.Length>50000)throw new ApiException(TextResources.Get("geminiLiveSession.transcript.text"));if(!disposed && PartialTranscript!=null)PartialTranscript(role,current);}return current;
        }
        void Commit(string user,string reply,string status,string logicalTurnId,string companionId)
        {
            if(disposed || (user.Length==0 && reply.Length==0))return;
            if(TurnCommitted!=null)TurnCommitted(user,reply,status);
            if(LogicalTurnCommitted!=null)LogicalTurnCommitted(new RelationshipLiveTurn{User=user,Reply=reply,Status=status,LogicalTurnId=logicalTurnId,CompanionId=companionId,CompletedTime=RelationshipTime.Current()});
            // Existing consumers receive only successful turns; incomplete subtitles use the status event.
            if(status=="complete" && TurnCompleted!=null)TurnCompleted(user,reply);
        }
        public void SetVolume(int value){lock(gate){volume=Math.Max(0,Math.Min(100,value));if(speaker!=null)speaker.SetVolume(volume);}}
        public async Task StopAsync()
        {
            Task task;ILiveSocket closing=null;Task acknowledged=null;
            lock(gate){task=running;if(task==null)return;if(closeDoubao&&configured.Task.Status==TaskStatus.RanToCompletion){closing=socket;acknowledged=remoteClosed.Task;closeDoubao=false;}}
            if(closing!=null)try{using(var timeout=new CancellationTokenSource(TimeSpan.FromMilliseconds(800))){
                await closing.SendTextAsync(Json(new {type="session.close"}),timeout.Token).ConfigureAwait(false);
                await Task.WhenAny(acknowledged,Task.Delay(600)).ConfigureAwait(false);
            }}catch(OperationCanceledException){}catch(WebSocketException){}catch(ObjectDisposedException){}
            lock(gate){if(running==task && cancellation!=null){cancellation.Cancel();if(socket!=null)socket.Abort();}}
            await task.ConfigureAwait(false);SetStatus(TextResources.Message("geminiLiveSession.stopAsync.setStatus"));
        }
        public void Dispose(){lock(gate){if(disposed)return;disposed=true;if(cancellation!=null)cancellation.Cancel();if(socket!=null)socket.Abort();}}
    }
}

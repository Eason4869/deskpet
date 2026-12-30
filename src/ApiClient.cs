using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    public sealed class ApiException : Exception
    {
        public string Code {get;private set;}
        public ApiException(string safeMessage) : this(safeMessage,"") { }
        public ApiException(string safeMessage,string code) : base(safeMessage) { Code=code??""; }
    }
    public interface IConversationApi : IDisposable
    {
        Task<string> ChatAsync(ConnectionSettings settings, IList<ChatMessage> messages, CancellationToken cancel);
        Task<string> TranscribeAsync(ConnectionSettings settings, byte[] wav, CancellationToken cancel);
        Task<byte[]> SpeechAsync(ConnectionSettings settings, string voice, string text, CancellationToken cancel);
    }
    public interface IStreamingConversationApi
    {
        Task<string> ChatStreamAsync(ConnectionSettings settings, IList<ChatMessage> messages, Action<string> onDelta, CancellationToken cancel);
    }
    public interface IReasoningConversationApi
    {
        Task<string> ChatWithReasoningAsync(ConnectionSettings settings,IList<ChatMessage> messages,Action<string> onDelta,Action<string> onReasoning,bool stream,CancellationToken cancel);
    }
    public sealed partial class ApiClient : IConversationApi, IStreamingConversationApi, IReasoningConversationApi
    {
        private readonly HttpClient http;
        private readonly TimeSpan requestTimeout;
        private const int MaxJsonBytes = 2 * 1024 * 1024;
        public ApiClient() : this(Timeout.InfiniteTimeSpan) { }
        public ApiClient(TimeSpan timeout)
        {
            if(timeout!=Timeout.InfiniteTimeSpan && timeout<=TimeSpan.Zero) throw new ArgumentOutOfRangeException("timeout");
            requestTimeout=timeout;
#if !PORTABLE
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
#endif
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy=false });
            http.Timeout = Timeout.InfiniteTimeSpan;
        }
        public static bool IsMiMo(ConnectionSettings settings) { return settings.Protocol=="mimo" || ((String.IsNullOrEmpty(settings.Protocol) || settings.Protocol=="auto") && (settings.Model ?? "").StartsWith("mimo-",StringComparison.OrdinalIgnoreCase)); }
        public const string DeepSeekAudioProtocol = "deepseek-audio";
        public const string DeepSeekAsrModel = "deepseek-asr";
        public const string DeepSeekSpeechModel = "deepseek-tts";
        public static string ChatPath(ConnectionSettings settings) { return ResponsesProtocol(settings)?"responses":settings.Protocol=="anthropic" ? "messages" : "chat/completions"; }
        public static string AsrPath(ConnectionSettings settings) { return settings.Protocol == DeepSeekAudioProtocol ? "tools/asr" : IsMiMo(settings) ? "chat/completions" : "audio/transcriptions"; }
        public static string SpeechPath(ConnectionSettings settings) { return settings.Protocol == DeepSeekAudioProtocol ? "tools/tts" : IsMiMo(settings) ? "chat/completions" : "audio/speech"; }
        public static Uri Endpoint(ConnectionSettings settings, string suffix)
        {
            if (settings == null || String.IsNullOrWhiteSpace(settings.Model)) throw new ApiException(TextResources.Get("apiClient.endpoint.text"));
            if (settings.Protocol == XaiDeviceOAuth.Protocol)
            {
                if (suffix != "models" && suffix != "responses") throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedHttp"));
                return new Uri(XaiDeviceOAuth.Resource + "/" + suffix);
            }
            Uri uri;
            if (!Uri.TryCreate((settings.BaseUrl ?? "").Trim(), UriKind.Absolute, out uri) ||
                !(uri.Scheme == "https" || (uri.Scheme == "http" && IsLocalService(uri))) ||
                uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
                throw new ApiException(TextResources.Get("apiClient.endpoint.text.alternativeA"));
            string address = uri.AbsoluteUri.TrimEnd('/');
            foreach(string known in new[]{"chat/completions","audio/transcriptions","audio/speech","messages","responses","tools/asr","tools/tts"})
                if(address.EndsWith("/"+known,StringComparison.OrdinalIgnoreCase)) { address=address.Substring(0,address.Length-known.Length-1); break; }
            if (settings.Protocol == DeepSeekAudioProtocol && uri.Host == "api.deepseek.com"
                && address == uri.GetLeftPart(UriPartial.Authority)) address += "/v1";
            if (!address.EndsWith("/" + suffix, StringComparison.OrdinalIgnoreCase)) address += "/" + suffix;
            return new Uri(address);
        }
        internal static bool IsLocalService(Uri uri)
        {
            if(uri.IsLoopback)return true;
            IPAddress address;if(!IPAddress.TryParse(uri.DnsSafeHost,out address))return false;
            if(address.IsIPv4MappedToIPv6)address=address.MapToIPv4();
            byte[] bytes=address.GetAddressBytes();
            if(address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork)
                return bytes[0]==10 || bytes[0]==172&&bytes[1]>=16&&bytes[1]<=31 || bytes[0]==192&&bytes[1]==168 || bytes[0]==169&&bytes[1]==254 || bytes[0]==100&&bytes[1]>=64&&bytes[1]<=127;
            return address.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6&&((bytes[0]&0xfe)==0xfc||address.IsIPv6LinkLocal);
        }
        private static string SubscriptionChatDirectory(ConnectionSettings settings)
        {
#if PORTABLE
            // The Avalonia client has no earlier ambient CLI account to migrate.
            if(string.IsNullOrEmpty(settings.OAuthRegistrationId))
                throw new ApiException(AuthorizationAccounts.Text("signedOut"));
#endif
            return SubscriptionCli.ChatDirectory();
        }
        public static void ValidateConnection(ConnectionSettings settings,string suffix)
        {
            if (settings != null && settings.Protocol == XaiDeviceOAuth.Protocol)
            {
                Endpoint(settings, suffix);
                if (String.IsNullOrEmpty(settings.OAuthRegistrationId)) throw new ApiException(AuthorizationAccounts.Text("signedOut"));
                return;
            }
            if(settings!=null && (SubscriptionCli.IsCli(settings.Protocol) || CodexOAuth.IsCodex(settings) || settings.Protocol==DeepSeekHarnessAuth.Protocol)) {
                if(string.IsNullOrWhiteSpace(settings.Model)) throw new ApiException(TextResources.Get("apiClient.endpoint.text"));
                if(CodexOAuth.IsCodex(settings) && string.IsNullOrEmpty(settings.OAuthRegistrationId)) throw new ApiException(TextResources.Get("codexWork.connect"));
                if(settings.Protocol==DeepSeekHarnessAuth.Protocol)AuthorizationAccounts.RequireDeepSeekAccount(settings);
                return;
            }
            Uri endpoint=Endpoint(settings,suffix); string key=settings.ApiKey;
            if(key.Length==0 && !IsLocalService(endpoint)) throw new ApiException(TextResources.Get("apiClient.validateConnection.text"));
            if(key.IndexOfAny(new char[]{'\r','\n'})>=0) throw new ApiException(TextResources.Get("apiClient.validateConnection.text.alternativeA"));
        }
        private static HttpRequestMessage Request(ConnectionSettings settings, string suffix, HttpContent content)
        {
            ValidateConnection(settings,suffix);
            if(CodexOAuth.IsCodex(settings) && (suffix=="audio/transcriptions" || suffix=="audio/speech"))
                return new HttpRequestMessage(HttpMethod.Post,CodexOAuth.Resource+"/"+suffix){Content=content};
            if(SubscriptionCli.IsCli(settings.Protocol) || CodexOAuth.IsCodex(settings) || settings.Protocol==DeepSeekHarnessAuth.Protocol)
                throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedHttp"));
            Uri endpoint = Endpoint(settings, suffix);
            bool xaiOAuth = settings.Protocol == XaiDeviceOAuth.Protocol;
            string key = xaiOAuth ? "" : settings.ApiKey;
            if (!xaiOAuth && key.Length == 0 && !IsLocalService(endpoint)) throw new ApiException(TextResources.Get("apiClient.request.text"));
            var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            if(settings.Protocol=="anthropic")
            { if(key.Length>0) request.Headers.Add("x-api-key",key); request.Headers.Add("anthropic-version","2023-06-01"); }
            else if(settings.Protocol=="gemini"){if(key.Length>0)request.Headers.Add("x-goog-api-key",key);}
            else if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content = content; return request;
        }
        private static StringContent Json(object value)
        {
            return new StringContent(new JavaScriptSerializer { MaxJsonLength = 32*1024*1024 }.Serialize(value), Encoding.UTF8, "application/json");
        }
        public async Task<IList<string>> ListModelsAsync(ConnectionSettings settings,CancellationToken cancel,Dictionary<string,int> contextWindows=null,Dictionary<string,ModelCapabilitySetting> capabilities=null)
        {
            if (settings.Protocol == DeepSeekAudioProtocol)
            {
                // These tools have fixed capabilities. DeepSeek's models endpoint lists chat models.
                cancel.ThrowIfCancellationRequested();
                return settings.Model == DeepSeekAsrModel || settings.Model == DeepSeekSpeechModel
                    ? new[] { settings.Model } : new string[0];
            }
            if(CodexOAuth.IsCodex(settings)) {
                var subscriptionModels=await CodexOAuth.Default.ModelsAsync(CodexOAuth.Account(settings),cancel,contextWindows).ConfigureAwait(false);
                return subscriptionModels.ConvertAll(pair=>pair.Key);
            }
            if(settings.Protocol==DeepSeekHarnessAuth.Protocol)
                return await DeepSeekHarnessModels.Default.ModelsAsync(settings,AuthorizationAccounts.RequireDeepSeekAccount(settings),cancel).ConfigureAwait(false);
            if(AuthorizationCopilot.IsBound(settings)) return await AuthorizationCopilot.Default.ModelsAsync(settings,cancel).ConfigureAwait(false);
            if(SubscriptionCli.IsCli(settings.Protocol)) return await SubscriptionCli.RunAsync(settings,null,null,SubscriptionChatDirectory(settings),cancel).ConfigureAwait(false);

            if(settings.Protocol=="gemini")return await ListGeminiModelsAsync(settings,cancel,contextWindows,capabilities).ConfigureAwait(false);
            // Listing models must work before the user has selected a model.
            var probe=settings.Copy();probe.Model="model-catalog";
            var models=new SortedSet<string>(StringComparer.Ordinal);var cursors=new HashSet<string>();string after=null;
            using(var bounded=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                bounded.CancelAfter(requestTimeout);
                try
                {
                    for(int page=0;page<10;page++)
                    {
                        using(var request=Request(probe,"models",null))
                        {
                            request.Method=HttpMethod.Get;
                            if(after!=null)request.RequestUri=new Uri(request.RequestUri.AbsoluteUri+"?after_id="+Uri.EscapeDataString(after));
                            byte[] bytes=await SendAsync(probe,request,MaxJsonBytes,bounded.Token).ConfigureAwait(false);
                            try
                            {
                                var json=ObjectJson(bytes);object raw;
                                if(!json.TryGetValue("data",out raw) || !(raw is object[]))throw new FormatException();
                                foreach(object entry in (object[])raw)
                                {
                                    var item=entry as Dictionary<string,object>;object value;
                                    if(item==null || !item.TryGetValue("id",out value) || !(value is string))continue;
                                    string id=((string)value).Trim();
                                    if(id.Length==0 || id.Length>256 || id.IndexOfAny(new[]{'\r','\n','\t'})>=0)continue;
                                    if(contextWindows!=null){int capacity=ModelContextCapacity.Read(item);if(capacity>0)contextWindows[id]=capacity;}
                                    if(capabilities!=null)capabilities[id]=ModelCapabilitySetting.Read(item);
                                    models.Add(id);if(models.Count>=1000)return new List<string>(models);
                                }
                                if(!json.TryGetValue("has_more",out raw) || !Object.Equals(raw,true))return new List<string>(models);
                                if(!json.TryGetValue("last_id",out raw) || !(raw is string) || String.IsNullOrWhiteSpace((string)raw) || !cursors.Add((string)raw))throw new FormatException();
                                after=(string)raw;
                            }
                            catch(Exception e){if(!Malformed(e))throw;throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text"));}
                        }
                    }
                    throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text.alternativeA"));
                }
                catch(OperationCanceledException){if(cancel.IsCancellationRequested)throw;throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text.alternativeB"));}
            }
        }
        internal static Dictionary<string,object> PlainRequestBody(ConnectionSettings settings,IList<object> messages,string system,bool stream)
        {
            var body=new Dictionary<string,object>{{"model",settings.Model},{"messages",messages},{"stream",stream}};
            if(stream && settings.Protocol!="anthropic")body["stream_options"]=new {include_usage=true};
            if(settings.Protocol=="anthropic"){body["system"]=system;body["max_tokens"]=AgentContextPolicy.Resolve(ModelContextCapacity.Budget(settings,settings.RequestContextCapacity>0?settings.RequestContextCapacity:8192)).OutputReserve;ThinkingStrengthSetting.ApplyAnthropic(settings,body);}
            else ThinkingStrengthSetting.ApplyChatCompletions(settings,body);
            return body;
        }
        public async Task<string> ChatAsync(ConnectionSettings settings, IList<ChatMessage> messages, CancellationToken cancel)
        { return await ChatReplyAsync(settings,messages,null,cancel).ConfigureAwait(false); }
        public Task<string> ChatWithReasoningAsync(ConnectionSettings settings,IList<ChatMessage> messages,Action<string> onDelta,Action<string> onReasoning,bool stream,CancellationToken cancel)
        { return stream?ReadChatStreamAsync(settings,messages,onDelta,cancel,onReasoning):ChatReplyAsync(settings,messages,onReasoning,cancel); }
        private async Task<string> ChatReplyAsync(ConnectionSettings settings, IList<ChatMessage> messages, Action<string> onReasoning, CancellationToken cancel)
        {
            if(ExtendedProtocol(settings))return await ExtendedChatAsync(settings,messages,null,onReasoning,false,cancel).ConfigureAwait(false);
            if(CodexOAuth.IsCodex(settings)) return await CodexOAuth.Default.ChatAsync(CodexOAuth.Account(settings),settings.Model,messages,null,cancel).ConfigureAwait(false);
            if(settings.Protocol==DeepSeekHarnessAuth.Protocol)
                return await DeepSeekHarnessModels.Default.ChatAsync(settings,AuthorizationAccounts.RequireDeepSeekAccount(settings),messages,null,cancel).ConfigureAwait(false);
            if(AuthorizationCopilot.IsBound(settings)) return await AuthorizationCopilot.Default.ChatAsync(settings,messages,null,cancel).ConfigureAwait(false);
            if(SubscriptionCli.IsCli(settings.Protocol)) return (await SubscriptionCli.RunAsync(settings,messages,null,SubscriptionChatDirectory(settings),cancel).ConfigureAwait(false))[0];

            var serialized = new List<object>();
            string system=""; bool anthropic=settings.Protocol=="anthropic";
            foreach (ChatMessage message in messages)
            { if(anthropic && message.Role=="system") system+=message.Content+"\n"; else serialized.Add(new { role=message.Role,content=ChatAttachment.Content(message,anthropic) }); }
            object body=PlainRequestBody(settings,serialized,system.Trim(),false);
            if(!AgentContextBudget.FitsWireBytes(body))throw new ApiException(TextResources.Get("apiClient.chatReplyAsync.text"));
            using (var request = Request(settings, ChatPath(settings), Json(body)))
            using(var usage=UsageTracking.BeginRequest(settings,cancel))
            {
                byte[] bytes = await SendAsync(settings,request, MaxJsonBytes, cancel).ConfigureAwait(false);
                string result=ParseChatReply(bytes, anthropic,onReasoning);usage.Complete();return result;
            }
        }
        internal static string ParseChatReply(byte[] bytes, bool anthropic,Action<string> onReasoning=null)
        {
            try
            {
                var json = ObjectJson(bytes); UsageTracking.Observe(json,anthropic);string content;var reasoning=new StringBuilder();
                if(anthropic)
                {
                    var text = new StringBuilder();
                    foreach(object block in (object[])json["content"])
                    { var item = (Dictionary<string,object>)block; if((item["type"] as string) == "text") text.Append(item["text"] as string);else if((item["type"] as string)=="thinking")reasoning.Append(item["thinking"] as string); }
                    content = text.ToString();
                }
                else {var message=ChoiceMessage(json);content=message["content"] as string;object value;if(message.TryGetValue("reasoning_content",out value) || message.TryGetValue("reasoning",out value))reasoning.Append(value as string);}
                if(String.IsNullOrWhiteSpace(content))
                    throw new ApiException(TextResources.Get("apiClient.parseChatReply.text"),"reply_incomplete");
                if(content.Length > 50000) throw new FormatException();
                if(reasoning.Length>50000)throw new FormatException();
                if(onReasoning!=null && reasoning.Length>0)onReasoning(reasoning.ToString());
                return content.Trim();
            }
            catch(Exception e)
            {
                if(!Malformed(e)) throw;
                throw new ApiException(TextResources.Get("apiClient.parseChatReply.text"));
            }
        }
        public async Task<string> ChatStreamAsync(ConnectionSettings settings, IList<ChatMessage> messages, Action<string> onDelta, CancellationToken cancel)
        { return await ReadChatStreamAsync(settings,messages,onDelta,cancel,null).ConfigureAwait(false); }
        private async Task<string> ReadChatStreamAsync(ConnectionSettings settings, IList<ChatMessage> messages, Action<string> onDelta, CancellationToken cancel,Action<string> onReasoning)
        {
            if(ExtendedProtocol(settings))return await ExtendedChatAsync(settings,messages,onDelta,onReasoning,true,cancel).ConfigureAwait(false);
            if(CodexOAuth.IsCodex(settings)) return await CodexOAuth.Default.ChatAsync(CodexOAuth.Account(settings),settings.Model,messages,onDelta,cancel).ConfigureAwait(false);
            if(settings.Protocol==DeepSeekHarnessAuth.Protocol)
                return await DeepSeekHarnessModels.Default.ChatAsync(settings,AuthorizationAccounts.RequireDeepSeekAccount(settings),messages,onDelta,cancel).ConfigureAwait(false);
            if(AuthorizationCopilot.IsBound(settings)) return await AuthorizationCopilot.Default.ChatAsync(settings,messages,onDelta,cancel).ConfigureAwait(false);
            if(SubscriptionCli.IsCli(settings.Protocol)) return (await SubscriptionCli.RunAsync(settings,messages,onDelta,SubscriptionChatDirectory(settings),cancel).ConfigureAwait(false))[0];

            var serialized = new List<object>(); string system = ""; bool anthropic = settings.Protocol == "anthropic";
            foreach(ChatMessage message in messages)
            { if(anthropic && message.Role == "system") system += message.Content + "\n"; else serialized.Add(new { role = message.Role, content = ChatAttachment.Content(message,anthropic) }); }
            object body=PlainRequestBody(settings,serialized,system.Trim(),true);
            if(!AgentContextBudget.FitsWireBytes(body))throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text"));
            using(var request = Request(settings, ChatPath(settings), Json(body)))
            using(var usage=UsageTracking.BeginRequest(settings,cancel))
            using(var proxyHttp = settings.UseProxy ? ProxyConfiguration.CreateHttpClient(settings.ProxyAddress, false) : null)
            using(var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                request.Headers.Accept.Clear(); request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
                bounded.CancelAfter(requestTimeout); CancellationToken token = bounded.Token;
                try
                {
                    using(var response = await (proxyHttp ?? http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                    using(token.Register(response.Dispose))
                    {
                        await CheckResponseAsync(response, true, token).ConfigureAwait(false);
                        if(response.Content.Headers.ContentLength > MaxJsonBytes) throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text.alternativeA"));
                        using(Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {string result=await ChatStream.ReadAsync(stream, anthropic, onDelta, token, MaxJsonBytes,onReasoning).ConfigureAwait(false);usage.Complete();return result;}
                    }
                }
                catch(OperationCanceledException)
                { if(cancel.IsCancellationRequested) throw; throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text.alternativeB"),"timeout"); }
                catch(Exception e)
                {
                    if(!(e is HttpRequestException || e is IOException || e is ObjectDisposedException)) throw;
                    if(cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                    if(token.IsCancellationRequested) throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text.alternativeB"),"timeout");
                    throw new ApiException(e is HttpRequestException ? (settings.UseProxy ? TextResources.Get("apiClient.readChatStreamAsync.text.alternativeC") : TextResources.Get("apiClient.readChatStreamAsync.text.alternativeD")) : TextResources.Get("apiClient.readChatStreamAsync.text.alternativeE"),"transient");
                }
            }
        }
        private static async Task CheckResponseAsync(HttpResponseMessage response, bool streaming, CancellationToken cancel)
        {
            if(response.IsSuccessStatusCode) return;
            int code = (int)response.StatusCode;
            string detail = code == 401 || code == 403 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming") :
                code == 429 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeA") :
                code >= 300 && code < 400 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeB") :
                code == 404 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeC") :
                TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeE");
            // Read only a bounded structured failure. Raw provider bodies never become exception text.
            string semantic=code==408||code==502||code==503||code==504?"transient":"";
            if((code==400 || code==422) && response.Content!=null && (!response.Content.Headers.ContentLength.HasValue || response.Content.Headers.ContentLength<=16384) && response.Content.Headers.ContentType!=null && response.Content.Headers.ContentType.MediaType=="application/json")
            {
                using(var stream=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using(var data=new MemoryStream())
                {
                    var block=new byte[1024];int read;
                    while(data.Length<=16384 && (read=await stream.ReadAsync(block,0,block.Length,cancel).ConfigureAwait(false))>0)data.Write(block,0,read);
                    if(data.Length<=16384)try
                    {
                        var json=ObjectJson(data.ToArray());object raw,errorCode,errorType,message,parameter;
                        var error=json.TryGetValue("error",out raw)?raw as Dictionary<string,object>:null;
                        if(error!=null){error.TryGetValue("code",out errorCode);error.TryGetValue("type",out errorType);error.TryGetValue("message",out message);
                            error.TryGetValue("param",out parameter);
                            string field=parameter as string??"";
                            if(streaming && (field=="stream" || field=="stream_options" || field.StartsWith("stream_options.",StringComparison.Ordinal)))
                                detail=TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeD");
                            string text=message as string??"";
                            if((errorCode as string)=="image_unsupported" || (errorCode as string)=="vision_not_supported" ||
                                ((errorType as string)=="invalid_request_error" && (text.IndexOf("does not support image inputs",StringComparison.OrdinalIgnoreCase)>=0 || text.IndexOf("image input is not supported",StringComparison.OrdinalIgnoreCase)>=0 || text.IndexOf("image_url is only supported by certain models",StringComparison.OrdinalIgnoreCase)>=0)))semantic="image-unsupported";
                        }
                    }catch(Exception error){if(!Malformed(error))throw;}
                }
            }
            throw new ApiException(TextResources.Format("apiClient.checkResponse.template",code,detail),semantic);
        }
        public async Task<string> TranscribeAsync(ConnectionSettings settings, byte[] wav, CancellationToken cancel)
        {
            if (!WaveData.IsWave(wav)) throw new ApiException(TextResources.Get("apiClient.transcribeAsync.text"));
            bool deepSeek = settings.Protocol == DeepSeekAudioProtocol;
            if(wav.Length>10*1024*1024) throw new ApiException(TextResources.Get("apiClient.transcribeAsync.text.alternativeA"));
            if(AuthorizationCopilot.IsBound(settings)) throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedHttp"));
            if(SubscriptionCli.IsCli(settings.Protocol)) {
                var prompt=new object[]{new {type="text",text="Transcribe the attached recording. Return only its transcript."},new SubscriptionCli.AudioBlock{data=Convert.ToBase64String(wav)}};
                return RecognizedText((await SubscriptionCli.RunAsync(settings,null,null,SubscriptionChatDirectory(settings),cancel,prompt).ConfigureAwait(false))[0]);
            }
            if(IsMiMo(settings))
            {
                using(var request=Request(settings,"chat/completions",Json(new {model=settings.Model,messages=new[]{new {role="user",content=new[]{new {type="input_audio",input_audio=new {data="data:audio/wav;base64,"+Convert.ToBase64String(wav)}}}}},asr_options=new {language="auto"},stream=false})))
                {
                    byte[] bytes=await SendAsync(settings,request,MaxJsonBytes,cancel).ConfigureAwait(false);
                    try { return RecognizedText(ChoiceMessage(ObjectJson(bytes))["content"] as string); }
                    catch(Exception e) { if(!Malformed(e)) throw; throw new ApiException(TextResources.Get("apiClient.transcribeAsync.text.alternativeB")); }
                }
            }
            using (var multipart = new MultipartFormDataContent())
            {
                if (!deepSeek)
                {
                    multipart.Add(new StringContent(settings.Model ?? ""), "model");
                    multipart.Add(new StringContent("json"), "response_format");
                }
                var file = new ByteArrayContent(wav); file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                multipart.Add(file, "file", "speech.wav");
                using (var request = Request(settings, AsrPath(settings), multipart))
                {
                    byte[] bytes = await SendAsync(settings,request, MaxJsonBytes, cancel).ConfigureAwait(false);
                    try
                    {
                        return RecognizedText(ObjectJson(bytes)["text"] as string);
                    }
                    catch (Exception e)
                    {
                        if (!Malformed(e)) throw;
                        throw new ApiException(TextResources.Get("apiClient.transcribeAsync.text.alternativeC"));
                    }
                }
            }
        }
        public async Task<byte[]> SpeechAsync(ConnectionSettings settings, string voice, string text, CancellationToken cancel)
        {
            bool deepSeek = settings.Protocol == DeepSeekAudioProtocol;
            if (!deepSeek && String.IsNullOrWhiteSpace(voice)) throw new ApiException(TextResources.Get("apiClient.speechAsync.text"));
            if(AuthorizationCopilot.IsBound(settings)) throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedHttp"));
            if(SubscriptionCli.IsCli(settings.Protocol)) {
                var prompt=new object[]{new {type="text",text="Return the following passage as WAV audio using voice "+voice+":\n"+text}};
                var reply=await SubscriptionCli.RunAsync(settings,null,null,SubscriptionChatDirectory(settings),cancel,prompt,"audio").ConfigureAwait(false);
                try {var bytes=Convert.FromBase64String(reply[0]);if(WaveData.IsWave(bytes))return bytes;}
                catch(FormatException) {}
                throw new ApiException(TextResources.Get("apiClient.speechAsync.text.alternativeB"));
            }
            if(IsMiMo(settings))
            {
                using(var request=Request(settings,"chat/completions",Json(new {model=settings.Model,messages=new[]{new {role="assistant",content=text}},audio=new {format="wav",voice=voice.Trim()},stream=false})))
                {
                    byte[] bytes=await SendAsync(settings,request,32*1024*1024,cancel).ConfigureAwait(false);
                    try
                    {
                        var audio=(Dictionary<string,object>)ChoiceMessage(ObjectJson(bytes))["audio"];
                        string data=audio["data"] as string; if(String.IsNullOrEmpty(data) || data.Length>28*1024*1024) throw new FormatException();
                        byte[] wav=Convert.FromBase64String(data); if(!WaveData.IsWave(wav) || wav.Length>20*1024*1024) throw new FormatException(); return wav;
                    }
                    catch(Exception e) { if(!Malformed(e)) throw; throw new ApiException(TextResources.Get("apiClient.speechAsync.text.alternativeA")); }
                }
            }
            if (deepSeek)
            {
                var voiceId = String.IsNullOrWhiteSpace(voice) ? "stella" : voice.Trim();
                using (var request = Request(settings, SpeechPath(settings),
                    Json(new { text = text, voice_id = voiceId, format = "pcm", filter_markdown = true })))
                {
                    request.Headers.Accept.Clear();
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("audio/pcm"));
                    byte[] pcm = await SendAsync(settings, request, 20 * 1024 * 1024, cancel, "audio/pcm").ConfigureAwait(false);
                    if (pcm.Length == 0 || pcm.Length % 2 != 0) throw new ApiException(TextResources.Get("apiClient.speechAsync.text.alternativeB"));
                    return WaveData.EncodePcm(pcm, 24000);
                }
            }
            using (var request = Request(settings, SpeechPath(settings), Json(new { model = settings.Model, voice = voice.Trim(), input = text, response_format = "wav" })))
            {
                request.Headers.Accept.Clear();
                byte[] bytes = await SendAsync(settings,request, 20 * 1024 * 1024, cancel).ConfigureAwait(false);
                if (!WaveData.IsWave(bytes)) throw new ApiException(TextResources.Get("apiClient.speechAsync.text.alternativeB"));
                return bytes;
            }
        }
        private static Dictionary<string, object> ObjectJson(byte[] bytes)
        {
            var result=new JavaScriptSerializer { MaxJsonLength = 32*1024*1024 }.DeserializeObject(Encoding.UTF8.GetString(bytes)) as Dictionary<string,object>;
            if(result==null) throw new FormatException(); return result;
        }
        private static Dictionary<string,object> ChoiceMessage(Dictionary<string,object> json)
        { return (Dictionary<string,object>)((Dictionary<string,object>)((object[])json["choices"])[0])["message"]; }
        private static string RecognizedText(string text) { if(String.IsNullOrWhiteSpace(text) || text.Length>8000) throw new FormatException(); return text.Trim(); }
        private static bool Malformed(Exception e) { return e is ArgumentException || e is InvalidCastException || e is KeyNotFoundException || e is FormatException || e is IndexOutOfRangeException || e is NullReferenceException; }
        static async Task AuthorizeXaiAsync(ConnectionSettings settings, HttpRequestMessage request, CancellationToken token)
        {
            string resource = request.RequestUri.GetLeftPart(UriPartial.Path);
            if (resource != XaiDeviceOAuth.Resource + "/responses" && resource != XaiDeviceOAuth.Resource + "/models")
                throw new ApiException(TextResources.Get("modelSettings.subscription.officialEndpoint"));
            string access = await AuthorizationAccounts.GetXaiAccessTokenAsync(settings, token).ConfigureAwait(false);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        }
        private async Task<byte[]> SendAsync(ConnectionSettings settings,HttpRequestMessage request, int maximum, CancellationToken cancel, string mediaType = null)
        {
            if(CodexOAuth.IsCodex(settings))
                await CodexOAuth.AuthorizeMediaAsync(settings,request,cancel).ConfigureAwait(false);
            else if (settings.Protocol == XaiDeviceOAuth.Protocol)
                await AuthorizeXaiAsync(settings, request, cancel).ConfigureAwait(false);
            using(var proxyHttp=CodexOAuth.IsCodex(settings)?CodexOAuth.CreateClient(settings):settings.UseProxy?ProxyConfiguration.CreateHttpClient(settings.ProxyAddress,false):null)
            using(var bounded=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
            bounded.CancelAfter(requestTimeout); CancellationToken token=bounded.Token;
            try
            {
                using (HttpResponseMessage response = await (proxyHttp ?? http).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
                using(token.Register(response.Dispose))
                {
                    await CheckResponseAsync(response, false, token).ConfigureAwait(false);
                    if (mediaType != null && !String.Equals(mediaType,
                        response.Content.Headers.ContentType == null ? null : response.Content.Headers.ContentType.MediaType,
                        StringComparison.OrdinalIgnoreCase))
                        throw new ApiException(TextResources.Get("apiClient.speechAsync.text.alternativeB"));
                    if (response.Content.Headers.ContentLength > maximum) throw new ApiException(TextResources.Get("apiClient.sendAsync.text"));
                    using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var buffer = new MemoryStream())
                    {
                        byte[] block = new byte[8192]; int read;
                        while ((read = await stream.ReadAsync(block, 0, block.Length, token).ConfigureAwait(false)) > 0)
                        {
                            if (buffer.Length + read > maximum) throw new ApiException(TextResources.Get("apiClient.sendAsync.text"));
                            buffer.Write(block, 0, read);
                        }
                        token.ThrowIfCancellationRequested(); return buffer.ToArray();
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (cancel.IsCancellationRequested) throw;
                throw new ApiException(TextResources.Get("apiClient.sendAsync.text.alternativeA"),"timeout");
            }
            catch (Exception e)
            {
                if(!(e is HttpRequestException || e is IOException || e is ObjectDisposedException)) throw;
                if(cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                if(token.IsCancellationRequested) throw new ApiException(TextResources.Get("apiClient.sendAsync.text.alternativeA"),"timeout");
                throw new ApiException(e is HttpRequestException ? (settings.UseProxy ? TextResources.Get("apiClient.sendAsync.text.alternativeB") : TextResources.Get("apiClient.sendAsync.text.alternativeC")) : TextResources.Get("apiClient.sendAsync.text.alternativeD"),"transient");
            }
            }
        }
        public void Dispose() { http.Dispose(); }
    }
}

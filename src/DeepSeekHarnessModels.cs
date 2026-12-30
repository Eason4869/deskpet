using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal sealed class DeepSeekHarnessModels
    {
        // DeepSeek Harness account transport at upstream revision 841f76d3 (0.2.3-alpha.3).
        private static readonly Uri ModelsEndpoint = new Uri("https://api.deepseek.com/models");
        private static readonly Uri MessagesEndpoint = new Uri("https://api.deepseek.com/anthropic/v1/messages");
        private static readonly Regex SemanticVersion = new Regex(@"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)(?:-([0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*))?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?\z", RegexOptions.CultureInvariant);
        private static readonly Match SupportedVersion = SemanticVersion.Match("0.2.3-alpha.3");
        private static readonly Guid AnonymousUserId = Guid.NewGuid();
        private const int MaximumResponseBytes = 2 * 1024 * 1024;
        private const int MaximumOutputTokens = 8192;
        internal static readonly DeepSeekHarnessModels Default = new DeepSeekHarnessModels(
            new HttpClient(new HttpClientHandler { AllowAutoRedirect=false, UseProxy=false }) { Timeout=Timeout.InfiniteTimeSpan });

        private readonly HttpClient http;

        internal DeepSeekHarnessModels(HttpClient http) { this.http=http; }

        internal Task<IList<string>> ModelsAsync(ConnectionSettings settings, AuthorizationLocalRecord account, CancellationToken cancel)
        {
            return SendAsync(settings,account,ModelsEndpoint,null,false,TimeSpan.FromSeconds(5),ReadModelsAsync,cancel);
        }

        internal async Task<string> ChatAsync(ConnectionSettings settings, AuthorizationLocalRecord account,
            IList<ChatMessage> messages, Action<string> delta, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if(String.IsNullOrWhiteSpace(settings.Model)) throw new ApiException(TextResources.Get("apiClient.endpoint.text"));
            var history = new List<object>();
            var system = new List<string>();
            foreach(ChatMessage message in messages)
            {
                if(message.Role=="system") system.Add(message.Content);
                else history.Add(new { role=message.Role, content=ChatAttachment.Content(message,true) });
            }
            var payload = new Dictionary<string,object> {
                { "model",settings.Model }, { "messages",history }, { "stream",true }, { "max_tokens",MaximumOutputTokens }
            };
            ThinkingStrengthSetting.ApplyAnthropic(settings,payload);
            string prompt = String.Join("\n\n",system).Trim();
            if(prompt.Length>0) payload["system"]=prompt;
            if(!AgentContextBudget.FitsWireBytes(payload)) throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text"));

            using(var usage=UsageTracking.BeginRequest(settings,cancel))
            using(var content=new StringContent(new JavaScriptSerializer { MaxJsonLength=32*1024*1024 }.Serialize(payload),Encoding.UTF8,"application/json"))
            {
                string reply = await SendMessagesAsync(settings,account,content,true,
                    (stream,token)=>ChatStream.ReadAsync(stream,true,delta,token,MaximumResponseBytes),cancel).ConfigureAwait(false);
                usage.Complete();
                return reply;
            }
        }

        internal Task<T> SendMessagesAsync<T>(ConnectionSettings settings, AuthorizationLocalRecord account,
            HttpContent content, bool stream, Func<Stream,CancellationToken,Task<T>> read, CancellationToken cancel)
        {
            return SendAsync(settings,account,MessagesEndpoint,content,stream,Timeout.InfiniteTimeSpan,read,cancel);
        }

        private async Task<T> SendAsync<T>(ConnectionSettings settings, AuthorizationLocalRecord account, Uri endpoint,
            HttpContent content, bool streamResponse, TimeSpan timeout, Func<Stream,CancellationToken,Task<T>> read, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            string grant = account==null ? null : account.AccessToken;
            if(account==null || account.Protocol!=DeepSeekHarnessAuth.Protocol || String.IsNullOrEmpty(grant) ||
                grant.StartsWith("dsh_mock_",StringComparison.Ordinal) || grant.Any(character=>character<'!' || character>'~'))
                throw new ApiException(TextResources.Get("authorizationCenter.signedOut"));

            bool messages = content!=null;
            using(var request = new HttpRequestMessage(messages ? HttpMethod.Post : HttpMethod.Get,endpoint))
            using(var proxy = settings.UseProxy ? ProxyConfiguration.CreateHttpClient(settings.ProxyAddress,false) : null)
            using(var bounded = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                request.Headers.Add("x-dsh-auth-token",grant);
                request.Headers.UserAgent.ParseAdd("DeskPet/"+ReleaseInfo.DisplayVersion+" (+"+ReleaseInfo.RepositoryUrl+")");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(streamResponse ? "text/event-stream" : "application/json"));
                if(messages)
                {
                    request.Headers.Add("anthropic-version","2023-06-01");
                    request.Headers.Add("x-deepseek-harness-user-id",AnonymousUserId.ToString("D"));
                    request.Content = content;
                }
                bounded.CancelAfter(timeout);
                CancellationToken token = bounded.Token;
                try
                {
                    using(var response = await (proxy ?? http).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false))
                    using(token.Register(response.Dispose))
                    {
                        if(!response.IsSuccessStatusCode) throw ResponseError((int)response.StatusCode);
                        if(response.Content==null || response.Content.Headers.ContentLength>MaximumResponseBytes)
                            throw new ApiException(messages ? TextResources.Get("apiClient.readChatStreamAsync.text.alternativeA") :
                                TextResources.Get("apiClient.listModelsAsync.text"));
                        using(var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        {
                            T result = await read(stream,token).ConfigureAwait(false);
                            token.ThrowIfCancellationRequested();
                            return result;
                        }
                    }
                }
                catch(Exception error)
                {
                    if(!(error is OperationCanceledException || error is HttpRequestException || error is IOException || error is ObjectDisposedException)) throw;
                    cancel.ThrowIfCancellationRequested();
                    if(token.IsCancellationRequested || error is OperationCanceledException)
                        throw new ApiException(messages ? TextResources.Get("apiClient.readChatStreamAsync.text.alternativeB") :
                            TextResources.Get("apiClient.listModelsAsync.text.alternativeB"),"timeout");
                    throw new ApiException(settings.UseProxy ? TextResources.Get("apiClient.readChatStreamAsync.text.alternativeC") :
                        TextResources.Get("apiClient.readChatStreamAsync.text.alternativeD"),"transient");
                }
            }
        }

        private static async Task<IList<string>> ReadModelsAsync(Stream stream, CancellationToken token)
        {
            using(var data = new MemoryStream())
            {
                var buffer = new byte[8192];
                int count;
                while((count=await stream.ReadAsync(buffer,0,buffer.Length,token).ConfigureAwait(false))!=0)
                {
                    if(data.Length+count>MaximumResponseBytes) throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text"));
                    data.Write(buffer,0,count);
                }
                object[] rows;
                try
                {
                    string json = new UTF8Encoding(false,true).GetString(data.GetBuffer(),0,(int)data.Length);
                    var parsed = new JavaScriptSerializer { MaxJsonLength=MaximumResponseBytes }.DeserializeObject(json.TrimStart('\uFEFF'));
                    rows = Field(parsed,"data") as object[];
                }
                catch(ArgumentException) { throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text")); }
                catch(InvalidOperationException) { throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text")); }
                if(rows==null) throw new ApiException(TextResources.Get("apiClient.listModelsAsync.text"));

                var models = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach(object model in rows)
                {
                    token.ThrowIfCancellationRequested();
                    string id = Field(model,"id") as string;
                    if(String.IsNullOrWhiteSpace(id) || id.Length>256 || id.Any(Char.IsControl) || id!=id.Trim() || !seen.Add(id)) continue;
                    if(!SupportsMessages(model) || !CompatibleClient(model,id)) continue;
                    models.Add(id);
                    if(models.Count>=1000) break;
                }
                return models;
            }
        }

        private static bool SupportsMessages(object model)
        {
            if(!(Field(Field(model,"api_capabilities"),"anthropic_messages") is IDictionary<string,object>)) return false;
            var attributes = (IDictionary<string,object>)model;
            return SupportsModalities(attributes,"output_modalities","text") && SupportsModalities(attributes,"input_modalities","text","image");
        }

        private static bool SupportsModalities(IDictionary<string,object> model, string name, params string[] supported)
        {
            object value;
            if(!model.TryGetValue(name,out value)) return true;
            var modalities = value as object[];
            return modalities!=null && modalities.Any(modality=>supported.Contains(modality as string));
        }

        private static bool CompatibleClient(object model, string id)
        {
            bool bundled = IsBundledModel(id);
            object requirements;
            if(!((IDictionary<string,object>)model).TryGetValue("client_requirements",out requirements)) return bundled;
            var clients = requirements as IDictionary<string,object>;
            if(clients==null) return false;
            object requirement;
            if(!clients.TryGetValue("deepseek-harness",out requirement)) return bundled;
            var client = requirement as IDictionary<string,object>;
            if(client==null) return false;
            object minimum;
            if(!client.TryGetValue("min_version",out minimum)) return bundled;
            string version = minimum as string;
            if(String.IsNullOrEmpty(version) || version.Length>64) return false;
            var required = SemanticVersion.Match(version);
            return required.Success && !required.Groups[4].Value.Split('.').Any(part=>part.Length>1 && part[0]=='0' && part.All(Char.IsDigit)) &&
                CompareVersions(required,SupportedVersion)<=0;
        }

        internal static bool IsBundledModel(string id){return id=="deepseek-flash" || id=="deepseek-v4-pro";}

        private static int CompareVersions(Match left, Match right)
        {
            for(int index=1;index<=3;index++)
            {
                int comparison=CompareNumbers(left.Groups[index].Value,right.Groups[index].Value);
                if(comparison!=0) return comparison;
            }
            if(!left.Groups[4].Success || !right.Groups[4].Success)
                return right.Groups[4].Success.CompareTo(left.Groups[4].Success);
            string[] a = left.Groups[4].Value.Split('.'), b = right.Groups[4].Value.Split('.');
            for(int index=0;index<Math.Min(a.Length,b.Length);index++)
            {
                bool aNumeric=a[index].All(Char.IsDigit), bNumeric=b[index].All(Char.IsDigit);
                int comparison = aNumeric && bNumeric ? CompareNumbers(a[index],b[index]) :
                    aNumeric!=bNumeric ? bNumeric.CompareTo(aNumeric) : String.CompareOrdinal(a[index],b[index]);
                if(comparison!=0) return comparison;
            }
            return a.Length.CompareTo(b.Length);
        }

        private static int CompareNumbers(string a, string b)
        {
            int length = a.Length.CompareTo(b.Length);
            return length==0 ? String.CompareOrdinal(a,b) : length;
        }

        private static object Field(object json, string name)
        {
            var fields = json as IDictionary<string,object>;
            object value;
            return fields!=null && fields.TryGetValue(name,out value) ? value : null;
        }

        private static ApiException ResponseError(int status)
        {
            string detail = status==401 || status==403 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming") :
                status==429 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeA") :
                status>=300 && status<400 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeB") :
                status==404 ? TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeC") : TextResources.Get("apiClient.checkResponse.codeCodeStreaming.alternativeE");
            string code = status==408 || status==502 || status==503 || status==504 ? "transient" : "";
            return new ApiException(TextResources.Format("apiClient.checkResponse.template",status,detail),code);
        }
    }
}

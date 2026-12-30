using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
namespace Dafeiyu
{
    public sealed partial class ApiClient
    {
        static bool ResponsesProtocol(ConnectionSettings settings){return settings.Protocol=="responses"||settings.Protocol==XaiDeviceOAuth.Protocol;}
        static bool ExtendedProtocol(ConnectionSettings settings){return ResponsesProtocol(settings)||settings.Protocol=="gemini";}
        async Task<string> ExtendedChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,Action<string> delta,Action<string> reasoning,bool stream,CancellationToken cancel)
        {
            if(ResponsesProtocol(settings)){
                var history=messages.Select(m=>(object)new{role=m.Role,content=ChatAttachment.Content(m,false)}).ToList();
                var body=new AgentResponsesHistory().Body(settings,history,new object[0],stream);
                using(var request=Request(settings,"responses",Json(body)))
                using(var usage=UsageTracking.BeginRequest(settings,cancel)){
                    AgentReply reply;
                    if(stream)reply=await ReadAgentStreamResponseAsync(settings,request,false,delta,reasoning,cancel,true).ConfigureAwait(false);
                    else {reply=ParseAgentResponses(await SendAsync(settings,request,MaxJsonBytes,cancel).ConfigureAwait(false));if(reasoning!=null&&!String.IsNullOrEmpty(reply.Reasoning))reasoning(reply.Reasoning);}
                    if(reply.Calls.Count>0)throw AgentInvalid();
                    usage.Complete();return reply.Text;
                }
            }
            var contents=new List<object>();var system=new StringBuilder();
            foreach(var message in messages){
                if(message.Role=="system"){system.AppendLine(message.Content);continue;}
                var parts=new List<object>{new{text=message.Content??""}};
                foreach(var attachment in ChatAttachment.Snapshot(message.Attachments)){
                    if(attachment.MediaType=="text/plain")parts.Add(new{text=attachment.Text??""});
                    else parts.Add(new{inlineData=new{mimeType=attachment.MediaType,data=attachment.Data}});
                }
                contents.Add(new{role=message.Role=="assistant"?"model":"user",parts=parts});
            }
            var payload=new Dictionary<string,object>{{"contents",contents}};
            if(system.Length>0)payload["systemInstruction"]=new{parts=new[]{new{text=system.ToString().Trim()}}};
            ThinkingStrengthSetting.ApplyGemini(settings,payload);
            string model=settings.Model.StartsWith("models/",StringComparison.Ordinal)?settings.Model.Substring(7):settings.Model;
            string suffix="models/"+Uri.EscapeDataString(model)+(stream?":streamGenerateContent":":generateContent");
            using(var request=Request(settings,suffix,Json(payload)))
            using(var usage=UsageTracking.BeginRequest(settings,cancel)){
                string text;
                if(stream){
                    request.RequestUri=new Uri(request.RequestUri.AbsoluteUri+"?alt=sse");
                    text=await ReadGeminiStreamAsync(settings,request,delta,reasoning,cancel).ConfigureAwait(false);
                }else text=GeminiText(ObjectJson(await SendAsync(settings,request,MaxJsonBytes,cancel).ConfigureAwait(false)),reasoning,true);
                if(String.IsNullOrWhiteSpace(text))throw AgentInvalid();
                usage.Complete();return text;
            }
        }
        static long ObserveGeminiUsage(Dictionary<string,object> root)
        {
            var usage=ResponsesField(root,"usageMetadata") as Dictionary<string,object>;
            if(usage==null)return 0;
            long total=AgentNumber(usage,"totalTokenCount");
            var normalized=new Dictionary<string,object>{
                {"prompt_tokens",AgentNumber(usage,"promptTokenCount")},
                {"completion_tokens",AgentNumber(usage,"candidatesTokenCount")+AgentNumber(usage,"thoughtsTokenCount")},
                {"total_tokens",total},
                {"prompt_tokens_details",new Dictionary<string,object>{{"cached_tokens",AgentNumber(usage,"cachedContentTokenCount")}}},
                {"completion_tokens_details",new Dictionary<string,object>{{"reasoning_tokens",AgentNumber(usage,"thoughtsTokenCount")}}}
            };
            UsageTracking.Observe(new Dictionary<string,object>{{"usage",normalized}},false);
            return total;
        }
        static string GeminiText(Dictionary<string,object> root,Action<string> reasoning,bool requireCompletion=false)
        {
            ObserveGeminiUsage(root);
            var output=new StringBuilder();object value;
            var candidates=root.TryGetValue("candidates",out value)?value as object[]:null;
            if(candidates==null||candidates.Length==0)return "";
            var candidate=candidates[0] as Dictionary<string,object>;
            string finish=candidate!=null&&candidate.TryGetValue("finishReason",out value)?value as string:null;
            if(!String.IsNullOrEmpty(finish)&&finish!="STOP"||requireCompletion&&finish!="STOP")throw AgentInvalid();
            var content=candidate!=null&&candidate.TryGetValue("content",out value)?value as Dictionary<string,object>:null;
            var parts=content!=null&&content.TryGetValue("parts",out value)?value as object[]:null;
            foreach(var raw in parts??new object[0]){
                var part=raw as Dictionary<string,object>;if(part==null)continue;
                string text=part.TryGetValue("text",out value)?value as string:null;if(text==null)continue;
                if(part.TryGetValue("thought",out value)&&Object.Equals(value,true)){if(reasoning!=null)reasoning(text);}
                else output.Append(text);
            }
            if(output.Length>50000)throw AgentInvalid();return output.ToString();
        }
        async Task<string> ReadGeminiStreamAsync(ConnectionSettings settings,HttpRequestMessage request,Action<string> delta,Action<string> reasoning,CancellationToken cancel)
        {
            using(var proxy=settings.UseProxy?ProxyConfiguration.CreateHttpClient(settings.ProxyAddress,false):null)
            using(var bounded=CancellationTokenSource.CreateLinkedTokenSource(cancel)){
                bounded.CancelAfter(requestTimeout);
                try{
                    using(var response=await (settings.UseProxy?proxy:http).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,bounded.Token).ConfigureAwait(false))
                    using(bounded.Token.Register(response.Dispose)){
                        await CheckResponseAsync(response,true,bounded.Token).ConfigureAwait(false);
                        using(var input=await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using(var reader=new StreamReader(input,new UTF8Encoding(false,true))){
                            string line;int bytes=0;bool completed=false;var text=new StringBuilder();
                            while((line=await reader.ReadLineAsync().ConfigureAwait(false))!=null){
                                bounded.Token.ThrowIfCancellationRequested();bytes+=Encoding.UTF8.GetByteCount(line);if(bytes>MaxJsonBytes)throw AgentInvalid();
                                if(!line.StartsWith("data:",StringComparison.Ordinal))continue;
                                var item=ObjectJson(Encoding.UTF8.GetBytes(line.Substring(5).Trim()));
                                string fragment=GeminiText(item,reasoning);
                                object entries;
                                var candidates=item.TryGetValue("candidates",out entries)?entries as object[]:null;
                                if(candidates!=null&&candidates.Length>0){
                                    var candidate=candidates[0] as Dictionary<string,object>;object finish;
                                    if(candidate!=null&&candidate.TryGetValue("finishReason",out finish)&&Object.Equals(finish,"STOP"))completed=true;
                                }
                                text.Append(fragment);if(text.Length>50000)throw AgentInvalid();if(delta!=null&&fragment.Length>0)delta(fragment);
                            }
                            if(!completed)throw AgentInvalid();
                            return text.ToString();
                        }
                    }
                }catch(OperationCanceledException){if(cancel.IsCancellationRequested)throw;throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text.alternativeB"));}
                catch(Exception e){if(cancel.IsCancellationRequested)throw new OperationCanceledException(cancel);if(e is HttpRequestException||e is IOException||e is ObjectDisposedException)throw new ApiException(TextResources.Get("apiClient.readChatStreamAsync.text.alternativeD"));throw;}
            }
        }
        async Task<IList<string>> ListGeminiModelsAsync(ConnectionSettings settings,CancellationToken cancel,Dictionary<string,int> capacities,Dictionary<string,ModelCapabilitySetting> capabilities)
        {
            var probe=settings.Copy();probe.Model="catalog";string pageToken=null;
            var seen=new HashSet<string>();var models=new SortedSet<string>(StringComparer.Ordinal);
            for(int page=0;page<10;page++){
                using(var request=Request(probe,"models",null)){
                    request.Method=HttpMethod.Get;
                    if(pageToken!=null)request.RequestUri=new Uri(request.RequestUri.AbsoluteUri+"?pageToken="+Uri.EscapeDataString(pageToken));
                    var data=ObjectJson(await SendAsync(probe,request,MaxJsonBytes,cancel).ConfigureAwait(false));object raw;
                    var entries=data.TryGetValue("models",out raw)?raw as object[]:null;if(entries==null)throw AgentInvalid();
                    foreach(var entry in entries){
                        var row=entry as Dictionary<string,object>;if(row==null)continue;
                        string name=row.TryGetValue("name",out raw)?raw as string:null;
                        if(String.IsNullOrEmpty(name)||name.Length>256)continue;
                        string id=name.StartsWith("models/",StringComparison.Ordinal)?name.Substring(7):name;models.Add(id);
                        int capacity;if(capacities!=null&&row.TryGetValue("inputTokenLimit",out raw)&&Int32.TryParse(Convert.ToString(raw),out capacity)&&capacity>0)capacities[id]=capacity;
                        if(capabilities!=null)capabilities[id]=ModelCapabilitySetting.Read(row);
                    }
                    pageToken=data.TryGetValue("nextPageToken",out raw)?raw as string:null;
                    if(String.IsNullOrEmpty(pageToken))return models.ToList();if(!seen.Add(pageToken))throw AgentInvalid();
                }
            }
            throw AgentInvalid();
        }
    }
}


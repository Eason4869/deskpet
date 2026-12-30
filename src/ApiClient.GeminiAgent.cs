using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    public sealed partial class ApiClient
    {
        static string GeminiAgentPath(string model)
        {
            if(string.IsNullOrWhiteSpace(model))throw AgentInvalid();
            string name=model.StartsWith("models/",StringComparison.Ordinal)?model.Substring(7):model;
            return "models/"+Uri.EscapeDataString(name)+":generateContent";
        }

        static Dictionary<string,object> GeminiAgentBody(ConnectionSettings settings,IList<object> history,object[] tools)
        {
            var system=new List<object>();
            var contents=new List<object>();
            var callNames=new Dictionary<string,string>();
            var remoteIds=new Dictionary<string,string>();
            List<object> results=null;
            foreach(var entry in history)
            {
                var message=ResponsesFields(entry);
                var role=AgentString(message,"role");
                var content=ResponsesField(message,"content");
                if(role=="system") {system.Add(new {text=(string)content});continue;}
                if(role=="tool") {
                    string id=AgentString(message,"tool_call_id"), name;
                    if(!callNames.TryGetValue(id,out name))throw AgentInvalid();
                    var response=new Dictionary<string,object>{{"name",name},{"response",new {output=content}}};
                    if(remoteIds.ContainsKey(id))response["id"]=remoteIds[id];
                    if(results==null){results=new List<object>();contents.Add(new {role="user",parts=results});}
                    results.Add(new {functionResponse=response});
                    continue;
                }
                results=null;
                if(role!="user" && role!="assistant") throw AgentInvalid();
                var original=ResponsesField(message,"geminiParts") as object[];
                if(original!=null) {
                    var calls=(object[])message["tool_calls"];
                    int count=0;
                    foreach(var raw in original) {
                        var call=ResponsesField(ResponsesFields(raw),"functionCall") as Dictionary<string,object>;
                        if(call==null)continue;
                        var local=AgentString(ResponsesFields(calls[count++]),"id");
                        callNames[local]=AgentString(call,"name");
                        var remote=AgentString(call,"id");if(!string.IsNullOrEmpty(remote))remoteIds[local]=remote;
                    }
                }
                contents.Add(new {role=role=="assistant"?"model":"user",parts=original??GeminiContentParts(content)});
            }
            var body=new Dictionary<string,object>{{"contents",contents}};
            if(system.Count>0)body["systemInstruction"]=new {parts=system};
            if(tools.Length>0)body["tools"]=new[]{new {functionDeclarations=tools.Select(item=>{
                var declaration=ResponsesFields(ResponsesField(ResponsesFields(item),"function"));
                return new {name=AgentString(declaration,"name"),description=AgentString(declaration,"description"),parametersJsonSchema=ResponsesField(declaration,"parameters")};
            }).ToArray()}};
            ThinkingStrengthSetting.ApplyGemini(settings,body);
            return body;
        }

        static object[] GeminiContentParts(object content)
        {
            var result=new List<object>();
            foreach(var block in ResponseInputContent(content)) {
                var part=ResponsesFields(block);
                var kind=AgentString(part,"type");
                if(kind=="input_text"){result.Add(new {text=AgentString(part,"text")});continue;}
                string data=AgentString(part,kind=="input_image"?"image_url":"file_data");
                int split=data==null?-1:data.IndexOf(";base64,",StringComparison.Ordinal);
                if(split<=5 || !data.StartsWith("data:",StringComparison.Ordinal))throw AgentInvalid();
                result.Add(new {inlineData=new {mimeType=data.Substring(5,split-5),data=data.Substring(split+8)}});
            }
            return result.ToArray();
        }

        static AgentReply ParseGeminiAgent(byte[] bytes,object[] advertised)
        {
            var root=ObjectJson(bytes);
            var candidates=ResponsesField(root,"candidates") as object[];
            if(candidates==null||candidates.Length==0)throw AgentInvalid();
            var candidate=ResponsesFields(candidates[0]);
            if(AgentString(candidate,"finishReason")!="STOP")throw AgentInvalid();
            var parts=ResponsesField(ResponsesFields(ResponsesField(candidate,"content")),"parts") as object[];
            if(parts==null)throw AgentInvalid();
            var allowed=new HashSet<string>(advertised.Select(t=>AgentString(ResponsesFields(ResponsesField(ResponsesFields(t),"function")),"name")),StringComparer.Ordinal);
            var reply=new AgentReply();var text=new StringBuilder();var thinking=new StringBuilder();
            foreach(var raw in parts) {
                var part=ResponsesFields(raw);
                var call=ResponsesField(part,"functionCall") as Dictionary<string,object>;
                if(call!=null){
                    var item=new AgentCall{Id=AgentString(call,"id")??Guid.NewGuid().ToString("N"),Name=AgentString(call,"name")};
                    if(!allowed.Contains(item.Name))throw AgentInvalid();
                    var args=ResponsesField(call,"args")??new Dictionary<string,object>();
                    item.Arguments.Append(new JavaScriptSerializer().Serialize(args));reply.Calls.Add(item);
                }
                else (Equals(ResponsesField(part,"thought"),true)?thinking:text).Append(AgentString(part,"text"));
            }
            reply.Text=text.ToString();reply.Reasoning=thinking.ToString();reply.Stop=reply.Calls.Count==0?"stop":"tool_calls";
            AgentValidateCalls(reply,false);
            if(reply.Calls.Count==0 && string.IsNullOrWhiteSpace(reply.Text))throw AgentInvalid();
            reply.Message=new Dictionary<string,object>{{"role","assistant"},{"content",reply.Text},{"geminiParts",parts},{"tool_calls",reply.Calls.Select(c=>c.OpenAI()).ToArray()}};
            reply.Tokens=ObserveGeminiUsage(root);
            return reply;
        }
    }
}

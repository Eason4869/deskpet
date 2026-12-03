using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal static class SubscriptionCli
    {
        internal static string ChatDirectory()
        {
            return Directory.CreateDirectory(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DafeiyuDeskPet","cli-chat")).FullName;
        }

        internal static bool IsCli(string protocol)
        {
            return protocol=="copilot-cli" || protocol=="antigravity-cli" || protocol=="grok-cli";
        }

        internal static void LaunchLogin(ConnectionSettings settings)
        {
            var start=StartInfo(settings.Protocol,ChatDirectory(),true);
            start.CreateNoWindow=false;
            start.WindowStyle=ProcessWindowStyle.Normal;
            ConfigureAccount(start,settings);
            using(Process.Start(start)) {}
        }

        static void ConfigureAccount(ProcessStartInfo start,ConnectionSettings settings)
        {
            Guid owner;
            if(settings.Protocol=="grok-cli" && !string.IsNullOrEmpty(settings.AccountProviderId)) {
                if(!Guid.TryParse(settings.AccountProviderId,out owner))throw new ApiException(TextResources.Get("modelSettings.subscription.invalidAccount"));
                var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DafeiyuDeskPet","grok-accounts",owner.ToString("N"));
                start.EnvironmentVariables["GROK_HOME"]=Directory.CreateDirectory(dir).FullName;
            }
            if(settings.UseProxy) {
                string address=ProxyConfiguration.Endpoint(settings.ProxyAddress).AbsoluteUri;
                start.EnvironmentVariables["HTTP_PROXY"]=address;
                start.EnvironmentVariables["HTTPS_PROXY"]=address;
            }
        }

        internal static ProcessStartInfo StartInfo(string protocol, string workspace,bool login=false)
        {
            string name,args,package=null,entry=null;
            switch(protocol)
            {
                case "copilot-cli": name="copilot"; args=login?"login":"--acp --stdio"; package="@github/copilot"; entry="npm-loader.js"; break;
                case "antigravity-cli": name="agy"; args=login?"acp --login":"acp"; break;
                case "grok-cli": name="grok"; args=login?"login":"agent stdio"; package="@xai-official/grok"; entry="bin/grok"; break;
                default: throw new ArgumentException("Unknown subscription protocol");
            }
            // Only absolute Windows PATH entries. Never execute the npm batch shim.
            var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
                .Select(d=>d.Trim().Trim('"')).Where(d=>d.Length>=3 && char.IsLetter(d[0]) && d[1]==':' &&
                d[2]=='\\' && d.IndexOfAny(Path.GetInvalidPathChars())<0).ToList();
            if(protocol=="antigravity-cli")dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"agy","bin"));
            foreach(var dir in dirs)
            {
                var exe=Path.Combine(dir,name+".exe");
                if(File.Exists(exe)) return new ProcessStartInfo(exe,args){WorkingDirectory=workspace,UseShellExecute=false};
                if(package==null || !File.Exists(Path.Combine(dir,name+".cmd")))continue;
                string script=Path.GetFullPath(Path.Combine(dir,"node_modules",package,entry));
                if(!File.Exists(script))continue;
                // npm puts node beside its shim on bundled installs, otherwise uses PATH.
                string node=Path.Combine(dir,"node.exe");
                if(!File.Exists(node))node=dirs.Select(d=>Path.Combine(d,"node.exe")).FirstOrDefault(File.Exists);
                if(node!=null)return new ProcessStartInfo(node,WindowsCommandRunner.Quote(script)+" "+args){WorkingDirectory=workspace,UseShellExecute=false};
            }
            throw new ApiException(TextResources.Format("modelSettings.subscription.cliMissing",name));
        }
        internal sealed class AudioBlock
        {
            public string type {get{return "audio";}}
            public string mimeType {get{return "audio/wav";}}
            public string data {get;set;}
        }

        static object[] Prompt(IList<ChatMessage> messages)
        {
            var blocks=new List<object>();
            foreach(var message in messages) {
                blocks.Add(new {type="text",text=message.Role+"\n"+message.Content});
                foreach(var item in ChatAttachment.Snapshot(message.Attachments)) {
                    if(item.MediaType=="text/plain") blocks.Add(new {type="text",text=item.Name+"\n"+item.Text});
                    else if(item.IsImage) blocks.Add(new {type="image",mimeType=item.MediaType,data=item.Data});
                    else throw new ApiException(TextResources.Get("modelSettings.subscription.unsupportedAttachment"));
                }
            }
            return blocks.ToArray();
        }

        static IEnumerable<string> ConfigModels(IDictionary<string,object> config)
        {
            var options=CodexRpcPeer.Value(config,"options") as object[] ?? new object[0];
            foreach(var option in options.OfType<IDictionary<string,object>>()) {
                string value=CodexRpcPeer.String(option,"value");
                if(value.Length>0) yield return value;
                else foreach(string grouped in ConfigModels(option)) yield return grouped;
            }
        }

        internal static async Task<IList<string>> RunAsync(ConnectionSettings settings, IList<ChatMessage> messages,
            Action<string> delta, string workspace, CancellationToken cancel, object[] mediaPrompt=null, string outputType="text", ICancellableAgentApprovalProvider approval=null,string taskId=null)
        {
            cancel.ThrowIfCancellationRequested();
            var start=StartInfo(settings.Protocol,workspace);
            // StartStdioRaw supplies the Windows runtime environment. The official CLI
            // should use its own signed-in account, never ambient API keys or PATs.
            start.EnvironmentVariables.Clear();
            ConfigureAccount(start,settings);
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(var peer=new CodexRpcPeer(start,true))
            {
                timeout.CancelAfter(TimeSpan.FromMinutes(2));
                var token=timeout.Token;
                try {
                    var initialized=await peer.CallAsync("initialize",new {protocolVersion=1,clientCapabilities=new {}},token).ConfigureAwait(false);
                    if(mediaPrompt!=null && mediaPrompt.Any(block=>block is AudioBlock)) {
                        var capabilities=CodexRpcPeer.Object(CodexRpcPeer.Object(initialized,"agentCapabilities"),"promptCapabilities");
                        if(!object.Equals(CodexRpcPeer.Value(capabilities,"audio"),true)) throw new ApiException(TextResources.Get("modelSettings.subscription.noAudio"));
                    }
                    var session=await peer.CallAsync("session/new",new {cwd=workspace,mcpServers=new object[0]},token).ConfigureAwait(false);
                    var id=CodexRpcPeer.String(session,"sessionId");
                    if(id.Length==0) throw new ApiException(TextResources.Get("modelSettings.subscription.noSession"));
                    var models=CodexRpcPeer.Object(session,"models");
                    var configs=CodexRpcPeer.Value(session,"configOptions") as object[] ?? new object[0];
                    var modelConfig=configs.OfType<IDictionary<string,object>>().FirstOrDefault(option=>
                        CodexRpcPeer.String(option,"category")=="model" || CodexRpcPeer.String(option,"id")=="model");
                    if(messages==null && mediaPrompt==null && modelConfig!=null) {
                        return ConfigModels(modelConfig).Distinct().ToList();
                    }
                    if(messages==null && mediaPrompt==null) {
                        var list=CodexRpcPeer.Value(models,"availableModels") as object[] ?? new object[0];
                        return list.Select(item=>CodexRpcPeer.String(item as IDictionary<string,object>,"modelId")).Where(x=>x.Length>0).ToList();
                    }
                    if(modelConfig!=null && !string.IsNullOrWhiteSpace(settings.Model)) {
                        if(settings.Model!=CodexRpcPeer.String(modelConfig,"currentValue"))
                            await peer.CallAsync("session/set_config_option",new {sessionId=id,configId=CodexRpcPeer.String(modelConfig,"id"),value=settings.Model},token).ConfigureAwait(false);
                    }
                    else if(!string.IsNullOrWhiteSpace(settings.Model) && settings.Model!=CodexRpcPeer.String(models,"currentModelId"))
                        await peer.CallAsync("session/set_model",new {sessionId=id,modelId=settings.Model},token).ConfigureAwait(false);
                    var response=new StringBuilder();
                    peer.Notification=(method,data)=>{
                        if(method!="session/update" || CodexRpcPeer.String(data,"sessionId")!=id) return;
                        var update=CodexRpcPeer.Object(data,"update");
                        if(CodexRpcPeer.String(update,"sessionUpdate")!="agent_message_chunk") return;
                        var content=CodexRpcPeer.Object(update,"content");
                        if(CodexRpcPeer.String(content,"type")!=outputType)return;
                        string part=CodexRpcPeer.String(content,outputType=="text"?"text":"data");
                        if(part.Length > CodexRpcPeer.MaximumJsonLength-response.Length) throw new ApiException(TextResources.Get("modelSettings.subscription.replyTooLarge"));
                        response.Append(part);
                        if(delta!=null) delta(part);
                    };
                    peer.ServerRequest=async (method,data,requestToken)=>{
                        if(method!="session/request_permission")throw new NotSupportedException();
                        var tool=CodexRpcPeer.Object(data,"toolCall");
                        var options=CodexRpcPeer.Value(data,"options") as object[] ?? new object[0];
                        var once=options.OfType<IDictionary<string,object>>().FirstOrDefault(o=>CodexRpcPeer.String(o,"kind")=="allow_once");
                        string optionId=CodexRpcPeer.String(once,"optionId");
                        if(approval!=null && id==CodexRpcPeer.String(data,"sessionId") && optionId.Length>0 && tool!=null) {
                            var review=new AgentApprovalRequest {Id=Guid.NewGuid().ToString("N"),Action=CodexRpcPeer.String(tool,"kind"),
                                TaskId=taskId,CallId=CodexRpcPeer.String(tool,"toolCallId"),ToolName=CodexRpcPeer.String(tool,"title"),Risk="manual",
                                Resource=workspace,Arguments=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(CodexRpcPeer.Value(tool,"rawInput")),
                                IsolationDescription=settings.Protocol,ReviewReason=TextResources.Get("modelSettings.subscription.toolPermission")};
                            using(var pending=CancellationTokenSource.CreateLinkedTokenSource(token,requestToken))
                                if(await approval.ApproveAsync(review,pending.Token).ConfigureAwait(false))
                                    return (object)new {outcome=new {outcome="selected",optionId}};
                        }
                        return (object)new {outcome=new {outcome="cancelled"}};
                    };
                    var result=await peer.CallAsync("session/prompt",new {sessionId=id,prompt=mediaPrompt??Prompt(messages)},token).ConfigureAwait(false);
                    string reason=CodexRpcPeer.String(result,"stopReason");
                    switch(reason) {
                        case "end_turn": break;
                        case "cancelled": throw new OperationCanceledException(TextResources.Get("modelSettings.subscription.cancelled"));
                        case "refusal": throw new ApiException(TextResources.Get("modelSettings.subscription.refusal"),"acp_refusal");
                        case "max_tokens": throw new ApiException(TextResources.Get("modelSettings.subscription.tokenLimit"),"acp_max_tokens");
                        case "max_turn_requests": throw new ApiException(TextResources.Get("modelSettings.subscription.requestLimit"),"acp_max_turn_requests");
                        default: throw new ApiException(TextResources.Get("modelSettings.subscription.invalidStop"),"acp_invalid_completion");
                    }
                    if(response.Length==0) throw new ApiException(TextResources.Format("modelSettings.subscription.missingContent",outputType));
                    return new[]{response.ToString()};
                }
                catch(OperationCanceledException) {cancel.ThrowIfCancellationRequested(); if(!timeout.IsCancellationRequested)throw; throw new ApiException(TextResources.Get("modelSettings.subscription.timeout"));}
            }
        }
    }
}

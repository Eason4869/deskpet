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
    internal static partial class SubscriptionCli
    {
#if INDEPENDENT_PREVIEW
        static readonly string AccountDirectory=Program.PreviewDataDirectory;
#else
        static readonly string AccountDirectory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DafeiyuDeskPet");
#endif
        internal static string ChatDirectory()
        {
            return Directory.CreateDirectory(Path.Combine(AccountDirectory,"cli-chat")).FullName;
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
                var dir=Path.Combine(AccountDirectory,"grok-accounts",owner.ToString("N"));
#if PORTABLE
                if (!OperatingSystem.IsWindows())
                    Directory.CreateDirectory(dir,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
                else
#endif
                    Directory.CreateDirectory(dir);
                start.EnvironmentVariables["GROK_HOME"]=dir;
            }
            if(settings.UseProxy) {
                string address=ProxyConfiguration.Endpoint(settings.ProxyAddress).AbsoluteUri;
                start.EnvironmentVariables["HTTP_PROXY"]=address;
                start.EnvironmentVariables["HTTPS_PROXY"]=address;
            }
        }

        internal static ProcessStartInfo StartInfo(string protocol, string workspace,bool login=false)
        { return StartInfo(protocol,workspace,login?"login":"session"); }

        static ProcessStartInfo StartInfo(string protocol, string workspace,string action)
        {
            string name,args,package=null,entry=null;
            switch(protocol)
            {
                case "copilot-cli": name="copilot"; args=action=="login"?"login":"--acp --stdio"; package="@github/copilot"; entry="npm-loader.js"; break;
                case "antigravity-cli":
                    name="agy";
                    switch (action) {
                        case "login": args="acp --login"; break;
                        case "version": args="--version"; break;
                        case "usage": args="usage --output-format json"; break;
                        default: args="acp --sandbox"; break;
                    }
                    break;
                case "grok-cli":
                    name="grok";package="@xai-official/grok";entry="bin/grok";
                    switch(action) {
                        case "login": args="login";break;
                        case "login-help": args="login --help";break;
                        case "login-device": args="login --device-auth";break;
                        case "login-device-code": args="login --device-code";break;
                        case "logout": args="logout";break;
                        default: args="agent stdio";break;
                    }
                    break;
                default: throw new ArgumentException("Unknown subscription protocol");
            }
            bool windows=WindowsCommandRunner.IsWindowsHost;
            // Only absolute PATH entries. Never execute the Windows npm batch shim.
            var dirs=(Environment.GetEnvironmentVariable("PATH")??"").Split(Path.PathSeparator)
                .Select(d=>d.Trim().Trim('"')).Where(d=>d.IndexOfAny(Path.GetInvalidPathChars())<0 &&
                (windows?d.Length>=3 && char.IsLetter(d[0]) && d[1]==':' && d[2]=='\\':d.StartsWith("/",StringComparison.Ordinal))).ToList();
            if(windows && protocol=="antigravity-cli")
                dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"agy","bin"));
            if(!windows) {
                string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if(home.StartsWith("/",StringComparison.Ordinal)) {
                    dirs.Add(Path.Combine(home,".local","bin"));
                    if(protocol=="antigravity-cli")dirs.Add(Path.Combine(home,".antigravity","bin"));
                    if(protocol=="grok-cli")dirs.Add(Path.Combine(home,".grok","bin"));
                }
                dirs.Add("/opt/homebrew/bin");
                dirs.Add("/usr/local/bin");
            }
            foreach(var dir in dirs)
            {
                var exe=Path.Combine(dir,name+(windows?".exe":""));
                if(File.Exists(exe)) return new ProcessStartInfo(exe,args){WorkingDirectory=workspace,UseShellExecute=false};
                if(!windows)continue;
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

        static ProcessStartInfo ManagedStart(ConnectionSettings settings,string workspace,string action)
        {
            var start=StartInfo(settings.Protocol,workspace,action);
            start.EnvironmentVariables.Clear();
            var runtimeKeys=WindowsCommandRunner.IsWindowsHost
                ?new[]{"SystemRoot","WINDIR","PATH","PATHEXT","TEMP","TMP","LOCALAPPDATA","APPDATA","USERPROFILE","ProgramFiles","ProgramData"}
                :new[]{"HOME","PATH","TMPDIR","USER","LOGNAME","LANG","LC_CTYPE","XDG_CONFIG_HOME","XDG_DATA_HOME","XDG_CACHE_HOME"};
            foreach(var key in runtimeKeys) {
                string value=Environment.GetEnvironmentVariable(key);
                if(!String.IsNullOrEmpty(value))start.EnvironmentVariables[key]=value;
            }
            ConfigureAccount(start,settings);
            return start;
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
#if INDEPENDENT_PREVIEW
            if(string.IsNullOrEmpty(settings.OAuthRegistrationId))throw new ApiException(AuthorizationAccounts.Text("signedOut"));
#endif
            settings=AuthorizationAccounts.Default.RuntimeConnection(settings);
            string expectedGrok=settings.Protocol=="grok-cli"?AuthorizationAccounts.ExpectedRuntimeIdentity(settings):null;
            var start=ManagedStart(settings,workspace,"session");
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancel))
            using(var peer=new CodexRpcPeer(start,true))
            {
                var token=timeout.Token;
                try {
                    var initialized=await peer.CallAsync("initialize",new {protocolVersion=1,clientCapabilities=new {}},token).ConfigureAwait(false);
                    if (!String.IsNullOrEmpty(expectedGrok)) {
                        var profile=await peer.CallAsync("_x.ai/auth/info",new {},token).ConfigureAwait(false);
                        if (!MatchesGrokAccount(profile,expectedGrok)) throw new ApiException(AuthorizationAccounts.Text("differentAccount"));
                    }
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
                    var effortOption=configs.OfType<IDictionary<string,object>>().FirstOrDefault(option=>
                    {
                        string optionId=CodexRpcPeer.String(option,"id").ToLowerInvariant();
                        string optionCategory=CodexRpcPeer.String(option,"category").ToLowerInvariant();
                        return optionId.Contains("reason") || optionId.Contains("effort") || optionCategory.Contains("reason") || optionCategory.Contains("thought");
                    });
                    if(effortOption!=null)
                    {
                        var effortValues=(CodexRpcPeer.Value(effortOption,"options") as object[] ?? new object[0]).OfType<IDictionary<string,object>>().Select(entry=>CodexRpcPeer.String(entry,"value"));
                        string effort=ThinkingStrengthSetting.MatchOption(effortValues,settings.ThinkingStrength);
                        if(effort.Length>0 && effort!=CodexRpcPeer.String(effortOption,"currentValue"))
                            await peer.CallAsync("session/set_config_option",new {sessionId=id,configId=CodexRpcPeer.String(effortOption,"id"),value=effort},token).ConfigureAwait(false);
                    }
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

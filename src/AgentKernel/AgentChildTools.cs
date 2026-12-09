using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
namespace Dafeiyu
{
    public sealed partial class AgentWorkspace
    {
        AgentSubagentRunner childWorkers;int childToolCalls;
        internal int LocalSubagentMask
        {
            get
            {
                if(childWorkers==null)return 0;
                return (childWorkers.SupportsLocal(LocalSubagent.CodexId)?128:0) |
                    (childWorkers.SupportsLocal(LocalSubagent.ClaudeId)?256:0);
            }
        }
        internal static bool IsChildTool(string name)
        {return name=="spawn_subagent"||name==LocalSubagent.SpawnTool||name==LocalSubagent.ApplyTool||name=="get_subagent"||name=="wait_subagents"||name=="interrupt_subagent";}
        public int ChildToolBudget {get;set;}
        internal async Task StopChildWorkersAsync()
        {
            if(childWorkers==null)return;
            try { await childWorkers.StopAsync().ConfigureAwait(false); }
            finally { if(childWorkers.List().Length!=0)PublishChildren(); }
        }
        internal void ConfigureWorkers(Func<IAgentConversationApi> factory,ConnectionSettings model,IEnumerable<LocalSubagent> locals=null)
        {
            if(factory==null||subagentScheduler==null)return;
            childWorkers=new AgentSubagentRunner(this,subagentScheduler,factory,model,locals);childWorkers.Changed+=PublishChildren;
            kernelPermissions.Add(new AgentPermissionRule{Action="subagent",Resource="**",Effect=AgentPermissionEffect.Allow});
            dynamicTools.Add(new AgentToolDefinition{Name="get_subagent",Description=TextResources.Get("agentChildTools.configureWorkers.description"),ReadOnly=true,Properties=new Dictionary<string,object>{{"id",new{type="string"}}},Required=new[]{"id"}});
            dynamicTools.Add(new AgentToolDefinition{Name="wait_subagents",Description=TextResources.Get("agentChildTools.configureWorkers.description.alternativeA"),ReadOnly=true,Properties=new Dictionary<string,object>{{"ids",new{type="array",items=new{type="string"},maxItems=64}},{"timeout_seconds",new{type="integer"}}},Required=new[]{"ids"}});
            if(LocalSubagentMask!=0)dynamicTools.Add(new AgentToolDefinition
            {
                Name=LocalSubagent.SpawnTool,
                Description="Schedule an enabled local subagent for independent review, analysis, planning, or a scoped edit proposal. " +
                    "Use the named reviewer when requested. Otherwise choose one when independent analysis would help. Use a separate call for each reviewer.",
                ReadOnly=true,
                Properties=new Dictionary<string,object>
                {
                    {"profile",new{type="string",@enum=childWorkers.LocalProfiles}},
                    {"input",new{type="string",description="Independent task and any specific diff or evidence",maxLength=12000}},
                    {"paths",new{type="array",description="Explicit project-relative files. Required in edit mode and limits eligible writes.",items=new{type="string"},maxItems=4}},
                    {"mode",new{type="string",@enum=new[]{"review","edit"},description="Defaults to review. Use edit to request file changes for your review."}}
                },
                Required=new[]{"profile","input"}
            });
            if(LocalSubagentMask!=0)dynamicTools.Add(new AgentToolDefinition
            {
                Name=LocalSubagent.ApplyTool,
                Description="After inspecting the finished subagent's proposed replacement text, apply one approved file. " +
                    "Use only paths the user task authorizes. A changed base file is rejected.",
                ReadOnly=false,
                Properties=new Dictionary<string,object>{{"id",new{type="string"}},{"path",new{type="string"}}},
                Required=new[]{"id","path"}
            });
            BuildSchemas();
        }
        internal string LocalSubagentGuidance(bool codex)
        {
            if(LocalSubagentMask==0||!PluginAllows(LocalSubagent.SpawnTool))return "";
            string prefix=codex?AgentDevelopmentTools.CodexPrefix:"";
            return "\n\nLocal review plugins enabled: "+String.Join(", ",childWorkers.LocalProfiles)+". " +
                "When the user asks to involve Codex or Claude Code, call "+prefix+LocalSubagent.SpawnTool+
                " with profile codex or claude-code respectively. For both, schedule both independently. " +
                "If a requested profile is unavailable, tell the user which plugin to enable. " +
                "You may also delegate automatically when an independent review, analysis, plan, or scoped edit would help. " +
                "Include only relevant instructions and project-relative evidence. Use "+prefix+
                "wait_subagents for the actual results and synthesize the findings into your work." +
                (readOnly?"":" To delegate an authorized edit, set mode=edit and provide the exact files. Review the returned edits for scope, correctness, and unrelated content. " +
                    "After review, apply each approved file using "+prefix+LocalSubagent.ApplyTool+
                    ". Verify the resulting files with your normal project tools. Re-review any conflict against the current file.");
        }
        void PublishChildren(){EnsureTask();lock(taskGate){task.Children=childWorkers.List().ToList();task.ChildEstimatedTotalTokens=task.Children.Sum(c=>c.EstimatedTotalTokens);}PublishTask();}
        async Task<string> ExecuteChildToolAsync(string name,Dictionary<string,object> args,AgentToolInvocation invocation,Action beforeEffect,CancellationToken cancel)
        {
            if(childWorkers==null)throw new InvalidOperationException(TextResources.Get("agentChildTools.executeChildToolAsync.text"));object result;
            if(name=="spawn_subagent"){
                string profile=GetString(args,"profile","explore");if(profile!="explore")throw new UnauthorizedAccessException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeA"));
                result=ChildToolResult(childWorkers.Spawn(kernelTaskId,GetString(args,"input",null)));PublishChildren();
            }else if(name==LocalSubagent.SpawnTool)result=ChildToolResult(await SpawnLocalAsync(args,cancel).ConfigureAwait(false));
            else if(name==LocalSubagent.ApplyTool)return await ApplyLocalEditAsync(args,invocation,beforeEffect,cancel).ConfigureAwait(false);
            else if(name=="interrupt_subagent"){result=new{stopped=childWorkers.Interrupt(GetString(args,"id",null))};PublishChildren();}
            else if(name=="get_subagent"){string id=GetString(args,"id",null);var child=childWorkers.List().SingleOrDefault(c=>c.Id==id);if(child==null)throw new UnauthorizedAccessException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeB"));result=ChildToolResult(child);}
            else{object raw;if(!args.TryGetValue("ids",out raw)||!(raw is object[]))throw new ArgumentException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeC"));var ids=((object[])raw).Select(v=>v as string).ToArray();var workers=await childWorkers.WaitAsync(ids,GetInt(args,"timeout_seconds",10,0,30),cancel).ConfigureAwait(false);result=workers.Select(ChildToolResult).ToArray();}
            PublishChildren();return new JavaScriptSerializer{MaxJsonLength=1024*1024}.Serialize(result);
        }

        static object ChildToolResult(AgentChildResult child)
        {
            return new {child.Id,child.Status,child.Input,child.Result,child.Source,child.ProfileId,child.ToolCalls,child.EstimatedTokens,
                child.ModelRequests,child.EstimatedTotalTokens,edits=child.ProposedEdits==null?null:
                    child.ProposedEdits.Select(edit=>new {path=edit.Path,content=edit.Content}).ToArray()};
        }

        async Task<AgentChildResult> SpawnLocalAsync(Dictionary<string,object> args,CancellationToken cancel)
        {
            string profile=GetString(args,"profile",null),input=GetString(args,"input",null);
            if(!childWorkers.SupportsLocal(profile))throw new UnauthorizedAccessException(TextResources.Get("localSubagents.disabled"));
            if(String.IsNullOrWhiteSpace(input)||input.Length>12000)throw new ArgumentException(TextResources.Get("agentSubagentRunner.spawn.text"));
            string mode=GetString(args,"mode","review");
            bool edit=mode=="edit";
            if(edit&&readOnly)throw new UnauthorizedAccessException(TextResources.Get("agentWorkspace.executeAuthorizedAsync.text.alternativeF"));
            if(!edit&&mode!="review")throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
            var editScope=edit?new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase):null;
            object raw;
            var sources=new List<object>();
            if(args.TryGetValue("paths",out raw))
            {
                var paths=raw as object[];
                if(paths==null||paths.Length>4||paths.Any(value=>String.IsNullOrWhiteSpace(value as string)||((string)value).Length>1024))
                    throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
                int available=LocalSubagentEdit.TextLimit;
                foreach(string requested in paths.Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(!edit&&available<2)break;
                    if(System.IO.Path.IsPathRooted(requested))throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
                    string path=DevelopmentPath(requested);
                    var invocation=new AgentToolInvocation("read_file",new Dictionary<string,object>{{"path",path}},
                        new AgentToolExecutionContext{TaskId=kernelTaskId,CallId="local-evidence-"+Guid.NewGuid().ToString("N"),ProjectId=Root},path);
                    var admission=await new AgentAuthorizationService(kernelPermissions,kernelApproval).AuthorizeAsync(invocation,cancel).ConfigureAwait(false);
                    if(admission.Effect!=AgentPermissionEffect.Allow)throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
                    string relative=Relative(path);
                    if(edit)
                    {
                        if(editScope.ContainsKey(relative))continue;
                        if(DocumentFormats.IsDocument(path)||System.IO.Directory.Exists(path))
                            throw new ArgumentException(TextResources.Get("workDevice.development.invalidTarget"));
                        using(LockDirectories(System.IO.Path.GetDirectoryName(path),false))
                        {
                            bool exists=System.IO.File.Exists(path);
                            byte[] contents=exists?ReadBytes(path,cancel,LocalSubagentEdit.TextLimit):new byte[0];
                            string evidence=DecodeText(contents);
                            if(evidence.Length>available)throw new ApiException(TextResources.Get("workDevice.development.invalidArguments"));
                            available-=evidence.Length;
                            editScope.Add(relative,exists?ContentHash(contents):"");
                            sources.Add(new {path=relative,text=evidence,exists});
                        }
                    }
                    else
                    {
                        string evidence=AgentChildResult.Limit(ReadFile(path,0,200,cancel),available);
                        available-=evidence.Length;
                        sources.Add(new {path=relative,text=evidence});
                    }
                }
            }
            if(edit&&editScope.Count==0)throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
            cancel.ThrowIfCancellationRequested();
            string payload=new JavaScriptSerializer().Serialize(new {task=input,mode,files=sources,output=edit?LocalSubagentEdit.OutputInstruction:null});
            return childWorkers.Spawn(kernelTaskId,input,profile,payload,editScope);
        }

        async Task<string> ApplyLocalEditAsync(Dictionary<string,object> args,AgentToolInvocation parent,Action beforeEffect,CancellationToken cancel)
        {
            if(readOnly||!PluginAllows("write_file"))throw new UnauthorizedAccessException(TextResources.Get("agentWorkspace.executeAuthorizedAsync.text.alternativeF"));
            string id=GetString(args,"id",null),requested=GetString(args,"path",null);
            var edit=childWorkers.ProposedEdit(id,requested);
            if(edit==null)throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
            string path=DevelopmentPath(edit.Path);
            var invocation=new AgentToolInvocation("write_file",new Dictionary<string,object>{{"path",path},{"content",edit.Content}},
                new AgentToolExecutionContext{TaskId=parent.TaskId,CallId=parent.CallId,SessionId=parent.SessionId,ProjectId=parent.ProjectId,AgentId=parent.AgentId},path);
            var admission=await new AgentAuthorizationService(kernelPermissions,kernelApproval).AuthorizeAsync(invocation,cancel).ConfigureAwait(false);
            if(admission.Effect!=AgentPermissionEffect.Allow)throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
            cancel.ThrowIfCancellationRequested();
            if(beforeEffect!=null)beforeEffect();
            return WriteFile(path,edit.Content,cancel,expectedHash:edit.ExpectedHash);
        }
    }
}

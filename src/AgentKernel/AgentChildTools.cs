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
        {return name=="spawn_subagent"||name==LocalSubagent.SpawnTool||name=="get_subagent"||name=="wait_subagents"||name=="interrupt_subagent";}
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
                Description="Schedule an enabled local subagent for independent read-only review, analysis, or planning. " +
                    "Use the named reviewer when requested. Otherwise choose one when independent analysis would help. Use a separate call for each reviewer.",
                ReadOnly=true,
                Properties=new Dictionary<string,object>
                {
                    {"profile",new{type="string",@enum=childWorkers.LocalProfiles}},
                    {"input",new{type="string",description="Independent task and any specific diff or evidence",maxLength=12000}},
                    {"paths",new{type="array",description="Optional explicitly selected project-relative files",items=new{type="string"},maxItems=4}}
                },
                Required=new[]{"profile","input"}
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
                "You may also delegate automatically when an independent review, analysis, or planning task would help. " +
                "Include only relevant instructions and project-relative evidence. Use "+prefix+
                "wait_subagents for the actual results and synthesize the findings into your work.";
        }
        void PublishChildren(){EnsureTask();lock(taskGate){task.Children=childWorkers.List().ToList();task.ChildEstimatedTotalTokens=task.Children.Sum(c=>c.EstimatedTotalTokens);}PublishTask();}
        async Task<string> ExecuteChildToolAsync(string name,Dictionary<string,object> args,CancellationToken cancel)
        {
            if(childWorkers==null)throw new InvalidOperationException(TextResources.Get("agentChildTools.executeChildToolAsync.text"));object result;
            if(name=="spawn_subagent"){
                string profile=GetString(args,"profile","explore");if(profile!="explore")throw new UnauthorizedAccessException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeA"));
                result=ChildToolResult(childWorkers.Spawn(kernelTaskId,GetString(args,"input",null)));PublishChildren();
            }else if(name==LocalSubagent.SpawnTool)result=ChildToolResult(await SpawnLocalAsync(args,cancel).ConfigureAwait(false));
            else if(name=="interrupt_subagent"){result=new{stopped=childWorkers.Interrupt(GetString(args,"id",null))};PublishChildren();}
            else if(name=="get_subagent"){string id=GetString(args,"id",null);var child=childWorkers.List().SingleOrDefault(c=>c.Id==id);if(child==null)throw new UnauthorizedAccessException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeB"));result=ChildToolResult(child);}
            else{object raw;if(!args.TryGetValue("ids",out raw)||!(raw is object[]))throw new ArgumentException(TextResources.Get("agentChildTools.executeChildToolAsync.text.alternativeC"));var ids=((object[])raw).Select(v=>v as string).ToArray();var workers=await childWorkers.WaitAsync(ids,GetInt(args,"timeout_seconds",10,0,30),cancel).ConfigureAwait(false);result=workers.Select(ChildToolResult).ToArray();}
            PublishChildren();return new JavaScriptSerializer{MaxJsonLength=1024*1024}.Serialize(result);
        }

        static object ChildToolResult(AgentChildResult child)
        {
            return new {child.Id,child.Status,child.Input,child.Result,child.Source,child.ProfileId,child.ToolCalls,child.EstimatedTokens,
                child.ModelRequests,child.EstimatedTotalTokens};
        }

        async Task<AgentChildResult> SpawnLocalAsync(Dictionary<string,object> args,CancellationToken cancel)
        {
            string profile=GetString(args,"profile",null),input=GetString(args,"input",null);
            if(!childWorkers.SupportsLocal(profile))throw new UnauthorizedAccessException(TextResources.Get("localSubagents.disabled"));
            if(String.IsNullOrWhiteSpace(input)||input.Length>12000)throw new ArgumentException(TextResources.Get("agentSubagentRunner.spawn.text"));
            object raw;
            var sources=new List<object>();
            if(args.TryGetValue("paths",out raw))
            {
                var paths=raw as object[];
                if(paths==null||paths.Length>4||paths.Any(value=>String.IsNullOrWhiteSpace(value as string)||((string)value).Length>1024))
                    throw new ArgumentException(TextResources.Get("workDevice.development.invalidArguments"));
                int available=24000;
                foreach(string requested in paths.Cast<string>().Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    cancel.ThrowIfCancellationRequested();
                    if(available<2)break;
                    if(System.IO.Path.IsPathRooted(requested))throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
                    string path=DevelopmentPath(requested);
                    var invocation=new AgentToolInvocation("read_file",new Dictionary<string,object>{{"path",path}},
                        new AgentToolExecutionContext{TaskId=kernelTaskId,CallId="local-evidence-"+Guid.NewGuid().ToString("N"),ProjectId=Root},path);
                    var admission=await new AgentAuthorizationService(kernelPermissions,kernelApproval).AuthorizeAsync(invocation,cancel).ConfigureAwait(false);
                    if(admission.Effect!=AgentPermissionEffect.Allow)throw new UnauthorizedAccessException(TextResources.Get("workDevice.development.invalidTarget"));
                    string evidence=AgentChildResult.Limit(ReadFile(path,0,200,cancel),available);
                    available-=evidence.Length;
                    sources.Add(new {path=Relative(path),text=evidence});
                }
            }
            cancel.ThrowIfCancellationRequested();
            string payload=new JavaScriptSerializer().Serialize(new {task=input,files=sources});
            return childWorkers.Spawn(kernelTaskId,input,profile,payload);
        }
    }
}

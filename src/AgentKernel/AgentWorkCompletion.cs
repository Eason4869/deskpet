using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Dafeiyu
{
    internal static class AgentWorkCompletion
    {
        internal const string Tool = "report_work_result";
        internal const string InterruptedCode = "work_incomplete";
        internal const int MaximumContinuations = 5;
        internal static bool IsReplyInterruption(ApiException error)
        { return error.Code=="transient" || error.Code=="timeout" || error.Code=="reply_incomplete"; }

        internal static Task RetryDelayAsync(int attempt,CancellationToken cancel)
        { return Task.Delay(400*attempt,cancel); }

        internal static AgentToolDefinition Definition()
        {
            return new AgentToolDefinition {
                Name=Tool, ReadOnly=true,
                Description="Record the outcome before ending the current DeskPet work task. Use blocked only for a specific prerequisite outside the current authorization or capability.",
                Properties=new Dictionary<string,object>{
                    {"status",new{type="string",@enum=new[]{"complete","continue","blocked"}}},
                    {"kind",new{type="string",@enum=new[]{"answer","plan","delivery"}}},
                    {"summary",new{type="string",maxLength=1200}},
                    {"artifacts",new{type="array",items=new{type="string"},maxItems=16}}
                },
                Required=new[]{"status","kind","summary"}
            };
        }
    }

    public sealed partial class AgentWorkspace
    {
        bool workCompletionEnabled;
        int workContinuations;
        internal Action<int> ReplyRetrying { get; set; }

        internal async Task<bool> RetryWorkReplyAsync(CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if(!TryBeginWorkReplyRetry())return false;
            await AgentWorkCompletion.RetryDelayAsync(workContinuations,cancel).ConfigureAwait(false);
            return true;
        }

        bool TryBeginWorkReplyRetry()
        {
            if(workContinuations>=AgentWorkCompletion.MaximumContinuations)return false;
            ++workContinuations;
            var notify=ReplyRetrying;
            if(notify!=null)notify(workContinuations);
            return true;
        }

        internal async Task<string> WorkContinuationAsync(CancellationToken cancel,string providerIssue=null)
        {
            cancel.ThrowIfCancellationRequested();
            var continuation=WorkContinuation(providerIssue);
            if(continuation!=null)
                await AgentWorkCompletion.RetryDelayAsync(workContinuations,cancel).ConfigureAwait(false);
            return continuation;
        }
        string workResultKind;
        string[] workResultArtifacts = new string[0];

        internal bool HasWorkCompletion
        {
            get { return workCompletionEnabled && !disposed && pluginRequest==null &&
                (kernelProfile==null || kernelProfile.Mode=="primary"); }
        }

        internal void ConfigureWorkCompletion()
        {
            if(workCompletionEnabled)return;
            workCompletionEnabled=true;
            dynamicTools.Add(AgentWorkCompletion.Definition());
            BuildSchemas();
        }

        internal string WorkExecutionGuidance(bool codex)
        {
            if(!codex && providerCapabilities!=null&&!providerCapabilities.SupportsTools)return "";
            string delegation=LocalSubagentGuidance(codex);
            if(!HasWorkCompletion)return delegation;
            string prefix=codex?AgentDevelopmentTools.CodexPrefix:"";
            return "\n\nOwn the current work request through delivery. Use tool evidence to diagnose a failure and change the input or approach before retrying. " +
                "Inspect alternate in-scope paths or tools and finish any independent work before reporting a blocker. " +
                "When the user requests questions or a material choice cannot be inferred safely, call "+prefix+"ask_user and continue the original task after the answer. " +
                "A skipped response or empty native answers array means the user did not answer. Do not repeat the same question immediately. When can_continue_without_answer is false or missing, preserve the unresolved decision and continue independent work. " +
                "Use the existing approval or sign-in flow for permissions. If asked only for a plan, deliver the plan without executing it. " +
                "Before your final reply call "+prefix+AgentWorkCompletion.Tool+" with the outcome and a brief summary in the user's language. " +
                "Use delivery for a requested action or artifact, answer for an explanatory or research response, and plan for a requested plan. " +
                "Report actual verified workspace artifact paths when applicable. Do not call incomplete work complete just because a tool or model turn has finished."+delegation;
        }

        internal string RecordWorkResult(Dictionary<string,object> args)
        {
            if(!HasWorkCompletion)return DevelopmentError("The work result tool is unavailable.");
            string status=GetString(args,"status","");
            string kind=GetString(args,"kind","");
            string summary=GetString(args,"summary","").Trim();
            if((status!="complete"&&status!="continue"&&status!="blocked") ||
                (kind!="answer"&&kind!="plan"&&kind!="delivery") || summary.Length==0 || summary.Length>1200)
                return DevelopmentError("Provide a valid work status, kind and summary.");

            var artifacts=new List<string>();
            object raw;
            if(args.TryGetValue("artifacts",out raw))
            {
                var paths=raw as IEnumerable;
                if(paths==null||raw is string)return DevelopmentError("Provide workspace-relative artifact paths as an array.");
                foreach(var value in paths)
                {
                    var path=value as string;
                    if(String.IsNullOrWhiteSpace(path)||path.Length>512||Path.IsPathRooted(path)||artifacts.Count>=16)
                        return DevelopmentError("Provide up to 16 workspace-relative artifact paths.");
                    artifacts.Add(path);
                }
            }
            EnsureTask();
            lock(taskGate)
            {
                task.WorkResultStatus=status;
                task.WorkResultSummary=summary;
                workResultKind=kind;
                workResultArtifacts=artifacts.ToArray();
            }
            PublishTask();
            return "{\"recorded\":true}";
        }

        internal string WorkContinuation(string providerIssue=null)
        {
            if(!HasWorkCompletion)return null;
            if(NeedsReconciliation)throw new ApiException(TextResources.Get("workTaskStatus.reconciliation"));
            var state=TaskState;
            if(state==null)return null;
            string reason=providerIssue??IncompleteWorkReason(state);
            if(reason==null)return null;
            if(!TryBeginWorkReplyRetry())
            {
                const string MissingDecision="Work is incomplete. Use the saved task progress to continue once the blocker is resolved.";
                string notice=String.IsNullOrWhiteSpace(state.WorkResultSummary)?MissingDecision:state.WorkResultSummary;
                throw new ApiException(notice,AgentWorkCompletion.InterruptedCode);
            }
            lock(taskGate)
            {
                task.WorkResultStatus="continue";
                task.WorkResultSummary=reason;
            }
            PublishTask();
            const string Guidance="Resume the SAME user task. Use the recorded progress and tool results as data. " +
                "Take the next feasible action, change approach after a failure, or ask an actionable question if a user decision is essential. " +
                "Do not repeat steps that already succeeded. Record and verify the work result before finishing.";
            return Guidance+"\nReason: "+reason+"\n"+state.CheckpointText();
        }

        string IncompleteWorkReason(AgentTaskState state)
        {
            if(state.WorkResultStatus=="blocked")
                return "Review this reported blocker and attempt any remaining authorized alternatives: "+state.WorkResultSummary;
            if(state.WorkResultStatus!="complete")
                return state.WorkResultStatus=="continue"&&!String.IsNullOrWhiteSpace(state.WorkResultSummary)
                    ?state.WorkResultSummary:"No work result was recorded.";
            if(!readOnly && workResultKind!="plan" && state.Plan.Any(step=>step.Status!="complete"&&step.Status!="completed"))
                return "The work plan still has unfinished steps. Recheck them and update the actual progress.";
            foreach(var group in state.Tools.Where(item=>item.Name=="build_project"||item.Name=="test_project").GroupBy(item=>item.Name))
                if(group.Last().Status=="error")
                    return "The latest "+group.Key+" call failed. Inspect its result and attempt a different approach or a focused verification.";
            if(workResultArtifacts.Any(path=>!WorkArtifactExists(path)))
                return "A reported artifact is missing, inaccessible or outside the workspace.";
            if(workResultKind=="delivery" && workResultArtifacts.Length==0 && state.Changes.Count==0 &&
                !AgentDeliveryRecord.FromTask(state).Any(record=>record.ExitCode==0&&!record.NotRun&&!record.TimedOut&&!record.Cancelled) &&
                !state.Tools.Any(item=>item.Status=="complete"&&IsWorkDeliveryTool(state,item)))
                return "The reported delivery has no supporting tool or artifact evidence.";
            return null;
        }

        static bool IsWorkDeliveryTool(AgentTaskState state,AgentToolEvent item)
        {
            string name=item.Name;
            if(name==AgentPluginDraftTool.Name)
            {
                string output;
                if(!state.Outputs.TryGetValue(item.Id,out output))return false;
                try
                {
                    var value=new JavaScriptSerializer().DeserializeObject(output) as Dictionary<string,object>;
                    return value!=null&&GetString(value,"status","")=="awaiting_install_confirmation";
                }
                catch(ArgumentException){return false;}
                catch(InvalidOperationException){return false;}
            }
            return name=="generate_image"||name=="launch_app"||
                name=="build_project"||name=="test_project"||name=="git_commit"||
                name.StartsWith("github_",StringComparison.Ordinal)&&AgentPermissionRuntime.ActionForTool(name)=="github_write";
        }

        bool WorkArtifactExists(string relative)
        {
            try
            {
                string path=Resolve(relative);
                AgentInstructions.RequireWithin(Root,path);
                return File.Exists(path);
            }
            catch(ArgumentException){return false;}
            catch(IOException){return false;}
            catch(UnauthorizedAccessException){return false;}
        }
    }
}

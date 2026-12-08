using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    internal sealed class AgentReconciliationItem
    {
        internal readonly string ExecutionId,SessionId,ProjectId,TaskId,CallId,Tool,State,Judgment,Target,RemoteEvidence,RecordName,Backend;
        internal readonly bool Background;
        internal readonly GitHubWriteTarget GitHubWrite;
        internal readonly KeyValuePair<string,string>[] Before;
        readonly string payloadHash;

        internal AgentReconciliationItem(AgentRunRecord record,string recordName,bool background)
        {
            ExecutionId=record.ExecutionId;SessionId=record.SessionId;ProjectId=record.ProjectId;TaskId=record.TaskId;
            CallId=record.CallId;Tool=record.ToolName;State=record.State;Judgment=record.Judgment;
            Target=record.TargetSummary;RemoteEvidence=SafeRemote(record.RemoteEvidence);RecordName=recordName;Background=background;
            payloadHash=record.PayloadHash;Backend=record.Backend??"deskpet";
            GitHubWrite=record.GitHubWrite!=null && record.GitHubWrite.IsValid && record.GitHubWrite.Tool==record.ToolName?
                record.GitHubWrite.Copy():null;
            Before=(record.BeforeHashes??new Dictionary<string,string>()).ToArray();
        }

        internal bool Matches(AgentRunRecord record)
        {
            return record.ExecutionId==ExecutionId && record.SessionId==SessionId && record.ProjectId==ProjectId &&
                record.TaskId==TaskId && record.CallId==CallId && record.ToolName==Tool && record.PayloadHash==payloadHash && (record.Backend??"deskpet")==Backend;
        }

        static string SafeRemote(string candidate)
        {
            return candidate!=null && Regex.IsMatch(candidate,@"\Ahttps://github\.com/[A-Za-z0-9-]+/[A-Za-z0-9_.-]+(?:/issues/[1-9][0-9]*)?\z") &&
                !candidate.Split('/').Any(segment=>segment=="."||segment=="..") ? candidate:null;
        }

        internal static string ExternalTarget(string tool,string value)
        {
            if(String.IsNullOrEmpty(value))return null;
            if(tool=="codex.commandExecution"||tool=="commandExecution"||tool=="exec_command"||tool=="start_job")
            {
                string executable=value.TrimStart().Split(' ','\t','\r','\n').FirstOrDefault();
                return new[]{"dotnet","git","npm","pnpm","yarn","python","python3","cargo","cmake","ctest","go","pwsh","powershell","make"}.Contains(executable,StringComparer.OrdinalIgnoreCase)?executable:null;
            }
            if(tool!="fileChange"&&tool!="codex.fileChange"&&tool!="write_file"&&tool!="edit_file"&&tool!="restore_file")return null;
            var leaf=value.Split('/','\\').Last();
            return leaf.Length>0&&leaf.Length<=120&&!AgentAccessPolicy.SensitiveText(leaf)&&
                !Regex.IsMatch(leaf,@"(?i)(?:sk-|gh[pousr]_|github_pat_|[0-9a-z]{32,})")&&leaf.All(c=>Char.IsLetterOrDigit(c)||" ._-()".Contains(c))?leaf:null;
        }

        internal static void CaptureTarget(AgentRunRecord record,AgentToolInvocation invocation,string repository)
        {
            var args=invocation.ReadArguments();
            object value;
            switch(invocation.ToolName)
            {
                case "write_file":case "edit_file":case "restore_file":
                    if(args.TryGetValue("path",out value))record.TargetSummary=ExternalTarget(invocation.ToolName,value as string);
                    break;
                case "exec_command":case "start_job":
                    if(args.TryGetValue("command",out value))record.TargetSummary=ExternalTarget(invocation.ToolName,value as string);
                    break;
                case "stop_job":
                    if(args.TryGetValue("id",out value)&&value is string&&Regex.IsMatch((string)value,@"\A[0-9a-f]{32}\z"))
                        record.TargetSummary=(string)value;
                    break;
                case "send_mail":
                    if(args.TryGetValue("provider",out value)&&AgentMailTools.IsProvider(value as string))
                        record.TargetSummary=(string)value;
                    break;
                case "github_bind":
                    repository=args.TryGetValue("repository",out value)?value as string:null;
                    goto case "github_create_issue";
                case "github_create_issue":case "github_create_pull_request":case "github_comment":
                    if(repository==null)break;
                    string remote=SafeRemote("https://github.com/"+repository);
                    if(remote==null)break;
                    int issue;
                    if(invocation.ToolName=="github_comment"&&args.TryGetValue("number",out value)&&Int32.TryParse(Convert.ToString(value,CultureInfo.InvariantCulture),out issue)&&issue>0)
                        remote+="/issues/"+issue.ToString(CultureInfo.InvariantCulture);
                    record.RemoteEvidence=remote;
                    record.TargetSummary=remote.Substring("https://github.com/".Length);
                    break;
            }
        }
    }

    public sealed partial class AgentWorkspace
    {
        internal List<AgentReconciliationItem> ReadReconciliation(string task,string session,string project,string conversation)
        {
            var items=OpenRunJournal(RunJournalPath(Root)).ReadItems(task,session,project);
            items.AddRange(OpenRunJournal(JobRunJournalPath(Root)).ReadItems(task,conversation,project,true));
            return items.OrderBy(item=>item.ExecutionId,StringComparer.Ordinal).ToList();
        }

        internal void SaveReconciliation(AgentReconciliationItem item,string decision,string task,string session,string project,string conversation,
            string verifiedResult=null)
        {
            if(item.TaskId!=task||item.ProjectId!=project||item.SessionId!=(item.Background?conversation:session))
                throw AgentRunJournal.OwnershipError();
            OpenRunJournal(item.Background?JobRunJournalPath(Root):RunJournalPath(Root)).SaveJudgment(item,decision,verifiedResult);
        }

        internal string ReviewFileHash(string recordedPath)
        {
            string path=Resolve(recordedPath);
            try
            {
                using(LockDirectories(Path.GetDirectoryName(path),false))
                    return ContentHash(ReadBytes(path,CancellationToken.None,DocumentFormats.MaxDocumentBytes));
            }
            catch(FileNotFoundException){return null;}
            catch(DirectoryNotFoundException){return null;}
        }

        internal AgentChangePreview ReviewDiff(AgentTaskState state,string path)
        {
            ImportChanges(state.Changes.Where(change=>String.Equals(change.Path,path,StringComparison.OrdinalIgnoreCase)));
            return PreviewChange(path,CancellationToken.None);
        }
    }

    public sealed partial class ConversationSession
    {
        Task pendingReviewInspection=Task.FromResult(true);
        long reconciliationRevision;
        internal long ReconciliationRevision { get { return Interlocked.Read(ref reconciliationRevision); } }

        async Task ResumeAfterInspectionAsync(PetSettings settings,string name,string id,Task inspection)
        {
            await inspection.ConfigureAwait(false);
            var current=CurrentAgentTask;
            if(current==null||current.Id!=id)throw AgentRunJournal.OwnershipError();
            await ResumeAgentTaskAsync(settings,name).ConfigureAwait(false);
        }

        static AgentWorkspace ReviewWorkspace(AgentTaskState state,PetSettings settings)
        {
            bool restrict=settings.AgentApprovalMode==AgentApprovalMode.Legacy&&!settings.AgentFullAccess;
            return new AgentWorkspace(state.Workspace,restrict);
        }

        async Task InspectLoadedReviewAsync(string persona,AgentTaskState loaded,PetSettings settings)
        {
            string status="interrupted",message=loaded.Notice;
            try
            {
                using(Maintenance.EnterActivity())
                {
                    var kernel=KernelSession;
                    bool pending=await Task.Run(()=> {
                        using(var workspace=ReviewWorkspace(loaded,settings))
                            return workspace.ReadReconciliation(loaded.Id,kernel==null?"":kernel.SessionId,kernel==null?workspace.Root:kernel.ProjectId,kernel==null?"":kernel.ConversationId).Count>0;
                    }).ConfigureAwait(false);
                    if(pending)status="needs_reconciliation";
                }
            }
            catch(Exception error){status="needs_reconciliation";message=error.Message;}
            lock(gate)
            {
                AgentTaskState current;
                if(disposed||!agentTasks.TryGetValue(persona,out current)||!Object.ReferenceEquals(current,loaded))return;
                current.Status=status;current.Notice=message;
            }
            var changed=AgentTaskChanged;if(changed!=null)changed();
        }

        void CheckReviewTask(AgentTaskState expected,PetSettings settings,bool allowReleased=true)
        {
            ValidateTaskProject(expected,settings);
            var current=CurrentAgentTask;
            if(current==null||current.Id!=expected.Id||current.PersonaId!=expected.PersonaId||
                (current.Status!="needs_reconciliation"&&(!allowReleased||current.Status!="interrupted"))||!String.Equals(current.Workspace,expected.Workspace,StringComparison.OrdinalIgnoreCase))
                throw AgentRunJournal.OwnershipError();
        }

        internal async Task<List<AgentReconciliationItem>> ReadAgentReconciliationAsync(PetSettings settings,AgentTaskState task)
        {
            using(Maintenance.EnterActivity())
            {
                CheckReviewTask(task,settings);
                var kernel=KernelSession;
                var result=await Task.Run(()=> {
                    using(var workspace=ReviewWorkspace(task,settings))
                        return workspace.ReadReconciliation(task.Id,kernel==null?"":kernel.SessionId,kernel==null?workspace.Root:kernel.ProjectId,kernel==null?"":kernel.ConversationId);
                }).ConfigureAwait(false);
                CheckReviewTask(task,settings);
                return result;
            }
        }

        internal async Task<int?> VerifyGitHubReconciliationAsync(PetSettings settings,AgentTaskState expected,AgentReconciliationItem item)
        {
            if(item==null || item.GitHubWrite==null || item.TaskId!=expected.Id)throw AgentRunJournal.OwnershipError();
            string result;
            using(Maintenance.EnterActivity())
            {
                CheckReviewTask(expected,settings,false);
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45)))
                using(var client=GitHubClient.ForConnection(item.GitHubWrite.Repository,settings))
                    result=await client.FindGitHubWriteAsync(item.GitHubWrite,true,timeout.Token).ConfigureAwait(false);
                CheckReviewTask(expected,settings,false);
            }
            if(result==null)return null;
            return await SaveAgentJudgmentAsync(settings,expected,item,"occurred",false,result).ConfigureAwait(false);
        }

        internal async Task<int> SaveAgentJudgmentAsync(PetSettings settings,AgentTaskState expected,AgentReconciliationItem item,string decision,bool end=false,
            string verifiedResult=null)
        {
            var op=Begin(settings,ConversationStage.Thinking,()=>CheckReviewTask(expected,settings,!end));
            try
            {
                var kernel=KernelSession;
                int remaining=end?0:await Task.Run(()=> {
                    using(var workspace=ReviewWorkspace(expected,settings))
                    {
                        string session=kernel==null?"":kernel.SessionId,project=kernel==null?workspace.Root:kernel.ProjectId,conversation=kernel==null?"":kernel.ConversationId;
                        if(item!=null)workspace.SaveReconciliation(item,decision,expected.Id,session,project,conversation,verifiedResult);
                        return workspace.ReadReconciliation(expected.Id,session,project,conversation).Count;
                    }
                }).ConfigureAwait(false);
                CheckReviewTask(expected,settings);
                if(remaining==0||end||verifiedResult!=null)
                {
                    var state=CurrentAgentTask;
                    if(remaining==0||end)
                    {
                        state.Status=end?"review_ended":"interrupted";
                        state.Notice=end?TextResources.Get("reconciliation.ended"):TextResources.Get("agentExecutionReconciliation.acknowledgeAgentExecutionsAsync.stateNotice");
                    }
                    if(verifiedResult!=null)
                    {
                        state.GitHubDestination=item.GitHubWrite.Copy();
                        state.GitHubWriteStatus="complete";
                        state.GitHubWriteResult=verifiedResult;
                    }
                    if(taskStore!=null)
                    {
                        await taskStore.SaveAsync(state).ConfigureAwait(false);
                        if(taskStore.HasWarning(state.PersonaId,state.Workspace))throw new IOException(taskStore.Warning);
                    }
                    lock(gate)
                    {
                        agentTasks[op.PersonaId]=state;
                        op.History.UpdateAgentTaskSummary(state);
                        Save(op.PersonaId,op.History);
                    }
                    await FlushHistoryAsync().ConfigureAwait(false);
                }
                Interlocked.Increment(ref reconciliationRevision);
                var changed=AgentTaskChanged;if(changed!=null)changed();
                return remaining;
            }
            finally{End(op);}
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    internal sealed partial class AgentTaskPanel
    {
        internal void OpenReconciliation()
        {
            var task=session.CurrentAgentTask;
            if(task==null||task.Status!="needs_reconciliation")return;
            var boundKernel=session.KernelSession;
            Func<PetSettings> settings=delegate{
                if(!Object.ReferenceEquals(boundKernel,session.KernelSession))throw AgentRunJournal.OwnershipError();
                if(ReconciliationOwnerCurrent!=null&&!ReconciliationOwnerCurrent())throw AgentRunJournal.OwnershipError();
                var cfg=pet.ConversationSettings(session);
                var current=session.CurrentAgentTask;
                if(current==null||current.Id!=task.Id||current.PersonaId!=task.PersonaId||
                    !String.Equals(Path.GetFullPath(cfg.AgentWorkspace),Path.GetFullPath(task.Workspace),StringComparison.OrdinalIgnoreCase))
                    throw AgentRunJournal.OwnershipError();
                return cfg;
            };
            var pane=new AgentReconciliationPane(()=>session.ReadAgentReconciliationAsync(settings(),task),
                (item,decision)=>session.SaveAgentJudgmentAsync(settings(),task,item,decision),
                ()=>session.SaveAgentJudgmentAsync(settings(),task,null,null,true),
                async delegate{
                    var cfg=settings();
                    var current=session.CurrentAgentTask;
                    if(current.Status!="interrupted"||!session.CanResumeAgentTask(current))throw AgentRunJournal.OwnershipError();
                    bool unpause=!queue.IsPaused;queue.Hold();
                    try{await session.ResumeAgentTaskAsync(cfg,pet.Skin.Name);}
                    finally{if(unpause)queue.Resume();}
                },
                item=>ReconciliationEvidence(task,item,settings()),
                ()=>session.SaveAgentJudgmentAsync(settings(),task,null,null),
                item=>session.VerifyGitHubReconciliationAsync(settings(),task,item));
            var navigate=OpenDetailRequested;
            if(navigate!=null)navigate(TextResources.Get("reconciliation.title"),pane);
            else
            {
                var host=new Window();Ui.Window(host,TextResources.Get("reconciliation.title"),640,520);
                DialogUi.ApplyTitled(host,pane,true);host.Show();
            }
        }

        async Task<FrameworkElement> ReconciliationEvidence(AgentTaskState task,AgentReconciliationItem item,PetSettings settings)
        {
            var content=new StackPanel();
            if(item.Tool=="send_mail")
                content.Children.Add(LocalizedUi.Text(()=>TextResources.Get("mailSend.error.unknown"),12,Ui.Muted));
            var activity=task.Tools.FirstOrDefault(tool=>tool.Id==item.CallId&&tool.Name==item.Tool);
            if(activity!=null)
                content.Children.Add(Ui.Text(TextResources.Format("reconciliation.checkpoint",activity.Name,activity.Status,activity.ElapsedMilliseconds),12,Ui.Muted));
            var change=task.Changes.FirstOrDefault(file=>file.Status!="restored"&&(file.RecordedEventId==item.ExecutionId||item.Before.Any(hash=>
                String.Equals(hash.Key,file.Path,StringComparison.OrdinalIgnoreCase))));
            if(item.Before.Length>0&&(item.Tool=="write_file"||item.Tool=="restore_file"||item.Tool=="edit_file"))
            {
                bool restrict=settings.AgentApprovalMode==AgentApprovalMode.Legacy&&!settings.AgentFullAccess;
                foreach(var before in item.Before)
                {
                    string current=await Task.Run(()=>{using(var work=new AgentWorkspace(task.Workspace,restrict))return work.ReviewFileHash(before.Key);});
                    content.Children.Add(LocalizedUi.Text(()=>current==null?TextResources.Get("reconciliation.fileMissing"):TextResources.Format("reconciliation.currentHash",current),12,Ui.Muted));
                }
            }
            if(change!=null)
            {
                bool restrict=settings.AgentApprovalMode==AgentApprovalMode.Legacy&&!settings.AgentFullAccess;
                var diff=await Task.Run(()=>{using(var workspace=new AgentWorkspace(task.Workspace,restrict))return workspace.ReviewDiff(task,change.Path);});
                content.Children.Add(AgentChangePreviewContent.Create(diff));
            }
            if(item.Background)
            {
                var service=pet.AgentJobs;
                if(service!=null&&await service.InitializeAsync()&&service.Manager!=null)
                {
                    var manager=service.Manager;
                    var job=manager.ListAll().FirstOrDefault(candidate=>candidate.Owner.ProjectId==item.ProjectId&&
                        candidate.Owner.ConversationId==item.SessionId&&candidate.Owner.AgentId=="primary"&&
                        (item.Tool=="stop_job"?candidate.Id==item.Target:candidate.SourceTaskId==item.TaskId&&candidate.SourceCallId==item.CallId));
                    if(job!=null)
                    {
                        var log=await manager.GetAsync(job.Owner,job.Id,null,16384,CancellationToken.None);
                        content.Children.Add(Ui.Text(job.Id+" · "+AgentJobUiText.State(job.State),12));
                        content.Children.Add(ReadOnly(String.Concat(log.Records.Select(record=>record.Text))));
                    }
                }
            }
            if(content.Children.Count==0&&item.RemoteEvidence==null)
                content.Children.Add(LocalizedUi.Text(()=>TextResources.Get("reconciliation.journalOnly"),12,Ui.Muted));
            return content;
        }
    }
}

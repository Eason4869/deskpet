using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    public sealed partial class ChatWindow
    {
        internal sealed partial class WorkSummaryOverview
        {
            StackPanel gitHubProgress,gitHubSources,ciRuns;
            TextBlock gitHubDestination,gitHubRevision,ciHeading;
            Button retryGitHub;
            Expander ciCard;
            AgentTaskState displayedGitHubTask;
            GitHubCiReport displayedCi;
            string sourceSignature;

            void AddGitHubProgress()
            {
                gitHubProgress=new StackPanel {Name="GitHubWorkProgress",Margin=new Thickness(6,4,6,0)};
                gitHubSources=new StackPanel {Name="GitHubWorkSources"};
                gitHubDestination=Label("",12,Ui.Ink);
                gitHubDestination.Name="GitHubWorkDestination";
                gitHubDestination.TextWrapping=TextWrapping.Wrap;
                gitHubRevision=Label("",11,Ui.Muted);
                gitHubRevision.Name="GitHubWorkRevision";
                gitHubRevision.TextWrapping=TextWrapping.Wrap;
                retryGitHub=LocalizedUi.Button(()=>TextResources.Get("workTaskStatus.resume"));
                retryGitHub.Name="ResumeGitHubStep";
                retryGitHub.HorizontalAlignment=HorizontalAlignment.Left;
                retryGitHub.Click+=delegate{ResumeGitHubStep();};

                ciHeading=Label("",12,Ui.Ink);
                ciHeading.Name="GitHubCiStatus";
                ciRuns=new StackPanel {Margin=new Thickness(2,4,0,0)};
                ciCard=new Expander {Name="GitHubCiCard",Header=ciHeading,Content=ciRuns,Margin=new Thickness(0,4,0,0)};
                ChatUi.ProcessExpander(ciCard);
                foreach(UIElement section in new UIElement[]{gitHubSources,gitHubDestination,gitHubRevision,retryGitHub,ciCard})
                    gitHubProgress.Children.Add(section);
                gitSection.Children.Add(gitHubProgress);
            }

            void RefreshGitHubProgress(AgentTaskState task)
            {
                displayedGitHubTask=task;
                var sources=(task==null||task.SourcePins==null?new GitHubSourcePin[0]:task.SourcePins.ToArray())
                    .Where(source=>source!=null).OrderBy(source=>source.Role=="primary"?0:1)
                    .ThenBy(source=>source.Repository,StringComparer.OrdinalIgnoreCase).ToArray();
                string signature=String.Join("\\n",sources.Select(source=>source.Repository+"|"+source.Role+"|"+source.Commit+"|"+source.Checkout));
                if(signature!=sourceSignature)
                {
                    sourceSignature=signature;
                    gitHubSources.Children.Clear();
                    foreach(var source in sources)
                    {
                        var row=LocalizedUi.Text(()=>FormatGitHubSource(source),12,Ui.Muted);
                        row.Name="GitHubWorkSource";
                        row.TextWrapping=TextWrapping.Wrap;
                        row.ToolTip=source.Commit;
                        gitHubSources.Children.Add(row);
                    }
                }

                var target=task==null?null:task.GitHubDestination;
                bool hasDestination=target!=null&&target.IsValid;
                gitHubDestination.Visibility=hasDestination?Visibility.Visible:Visibility.Collapsed;
                gitHubRevision.Visibility=hasDestination&&!String.IsNullOrEmpty(target.Commit)?Visibility.Visible:Visibility.Collapsed;
                if(hasDestination)
                {
                    LocalizedUi.Set(gitHubDestination,"Text",()=>TextResources.Format("workSummary.gitHubProgress.destination",target.Repository));
                    gitHubRevision.Text=target.Branch+" @ "+target.Commit;
                }

                retryGitHub.Visibility=hasDestination && !conversation.IsBusy && conversation.CanResumeAgentTask(task) &&
                    (task.GitHubWriteStatus=="auth_required" || task.GitHubWriteStatus=="failed")?Visibility.Visible:Visibility.Collapsed;
                if(retryGitHub.Visibility==Visibility.Visible && task.GitHubWriteStatus=="auth_required")
                    LocalizedUi.Tooltip(retryGitHub,()=>TextResources.Get("workSummary.gitHubProgress.restoreConnection"));

                var ci=task==null?null:task.GitHubCi;
                ciCard.Visibility=ci==null?Visibility.Collapsed:Visibility.Visible;
                if(!ReferenceEquals(displayedCi,ci))
                {
                    bool sameCommit=displayedCi!=null && ci!=null && displayedCi.Commit==ci.Commit && displayedCi.Repository==ci.Repository;
                    if(!sameCommit)ciCard.IsExpanded=false;
                    displayedCi=ci;
                    ciRuns.Children.Clear();
                    if(ci!=null)RenderGitHubCi(ci);
                }
                gitHubProgress.Visibility=sources.Length>0||hasDestination||ci!=null?Visibility.Visible:Visibility.Collapsed;
            }

            static string FormatGitHubSource(GitHubSourcePin source)
            {
                string label=source.Role=="primary"?TextResources.Format("workSummary.gitHubProgress.primary",source.Repository):
                    source.Role=="reference"?TextResources.Format("workSummary.gitHubProgress.reference",source.Repository):
                    TextResources.Format("workSummary.gitHubProgress.source",source.Repository);
                return String.IsNullOrEmpty(source.Checkout)?label:label+" · "+source.Checkout;
            }

            void RenderGitHubCi(GitHubCiReport ci)
            {
                LocalizedUi.Set(ciHeading,"Text",()=> "CI · "+GitHubCiStatus(ci.Status));
                var revision=Label(ci.Repository+" @ "+ci.Commit,11,Ui.Muted);
                revision.TextWrapping=TextWrapping.Wrap;
                revision.ToolTip=ci.Commit;
                ciRuns.Children.Add(revision);
                foreach(var run in ci.Runs)
                {
                    string link=run.Link(ci.Repository);
                    string name=WorkTaskMarker.Excerpt(run.Name,120);
                    var row=LocalizedUi.Button(()=>name+" · "+GitHubCiRunStatus(run));
                    row.Name="GitHubCiWorkflow";
                    row.HorizontalAlignment=HorizontalAlignment.Left;
                    row.Margin=new Thickness(0,3,0,0);
                    row.IsEnabled=!String.IsNullOrEmpty(link);
                    LocalizedUi.Tooltip(row,()=>TextResources.Get("workSummary.gitHubProgress.logs"));
                    if(link!=null)row.Click+=delegate{if(IsCurrent)MarkdownLinkMenu.OpenExternally(new Uri(link));};
                    ciRuns.Children.Add(row);
                }
                if(ci.Incomplete && ci.Status!="incomplete")
                    ciRuns.Children.Add(LocalizedUi.Text(()=>TextResources.Get("workSummary.gitHubProgress.incomplete"),11,Ui.Muted));
            }

            static string GitHubCiStatus(string status)
            {
                switch(status)
                {
                    case "success":return TextResources.Get("workSummary.gitHubProgress.passed");
                    case "failed":return TextResources.Get("workSummary.gitHubProgress.failed");
                    case "pending":return TextResources.Get("workSummary.gitHubProgress.running");
                    case "no_runs":return TextResources.Get("workSummary.gitHubProgress.noRuns");
                    default:return TextResources.Get("workSummary.gitHubProgress.incomplete");
                }
            }

            static string GitHubCiRunStatus(GitHubCiRun run)
            {
                if(run.Status=="queued"||run.Status=="requested"||run.Status=="waiting"||run.Status=="pending")
                    return TextResources.Get("workSummary.gitHubProgress.queued");
                if(run.Status!="completed"||String.IsNullOrEmpty(run.Conclusion))return GitHubCiStatus("pending");
                if(run.Conclusion=="skipped"||run.Conclusion=="neutral")return TextResources.Get("scheduledTasks.skipped");
                if(run.Conclusion=="cancelled")return MessagePresentation.Status("cancelled");
                return GitHubCiStatus(run.Conclusion=="success"?"success":"failed");
            }

            void ResumeGitHubStep()
            {
                var current=conversation.CurrentAgentTask;
                if(!IsCurrent||conversation.IsBusy||current==null||displayedGitHubTask==null||current.Id!=displayedGitHubTask.Id||
                    !conversation.CanResumeAgentTask(current)||(current.GitHubWriteStatus!="auth_required"&&current.GitHubWriteStatus!="failed"))return;
                owner.CloseTransientSummary();
                owner.ResumeWorkTask(conversation);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dafeiyu
{
    internal sealed class AgentReconciliationPane : ContentControl
    {
        readonly Func<Task<List<AgentReconciliationItem>>> read;
        readonly Func<AgentReconciliationItem,string,Task<int>> save;
        readonly Func<Task> finish,resume,sync;
        readonly Func<AgentReconciliationItem,Task<FrameworkElement>> evidence;
        readonly Func<AgentReconciliationItem,Task<int?>> verifyGitHub;
        readonly StackPanel rows=new StackPanel();
        readonly ScrollViewer scroll;
        readonly TextBlock notice=Ui.Text("",12,Ui.Muted);
        readonly Button retry;
        readonly DockPanel page=new DockPanel{Margin=new Thickness(12)};
        AgentReconciliationItem selected;
        bool busy,initialized;
        int initialCount;
        readonly Button endTask;

        internal AgentReconciliationPane(Func<Task<List<AgentReconciliationItem>>> read,Func<AgentReconciliationItem,string,Task<int>> save,
            Func<Task> finish,Func<Task> resume,Func<AgentReconciliationItem,Task<FrameworkElement>> evidence,Func<Task> sync,
            Func<AgentReconciliationItem,Task<int?>> verifyGitHub=null)
        {
            this.read=read;this.save=save;this.finish=finish;this.resume=resume;this.evidence=evidence;this.sync=sync;this.verifyGitHub=verifyGitHub;
            Name="AgentReconciliationPane";
            var status=new StackPanel();status.Children.Add(notice);
            retry=ActionButton(()=>TextResources.Get("reconciliation.retry"),"RetryReconciliation",Reload);
            retry.Visibility=Visibility.Collapsed;status.Children.Add(retry);
            endTask=ActionButton(()=>TextResources.Get("reconciliation.end"),"EndReconciliationTask",async delegate{
                await finish();rows.Children.Clear();notice.Text=TextResources.Get("reconciliation.ended");endTask.Visibility=Visibility.Collapsed;
            });
            endTask.Visibility=Visibility.Collapsed;status.Children.Add(endTask);DockPanel.SetDock(status,Dock.Top);page.Children.Add(status);
            scroll=Ui.Scroll(rows);page.Children.Add(scroll);Content=page;
            Loaded+=async delegate{
                if(initialized)return;initialized=true;
                if(SystemParameters.ClientAreaAnimation&&!ImageGenerationMotion.SystemReducedMotion)
                {
                    var move=new TranslateTransform();RenderTransform=move;
                    move.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(8,0,TimeSpan.FromMilliseconds(180)));
                    BeginAnimation(OpacityProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(180)));
                }
                await Run(Reload);
            };
        }

        Button ActionButton(Func<string> label,string name,Func<Task> action)
        {
            var button=LocalizedUi.Button(label);button.Name=name;button.Margin=new Thickness(0,4,6,4);
            button.HorizontalAlignment=HorizontalAlignment.Left;
            button.Click+=async delegate{await Run(action);};return button;
        }

        async Task Run(Func<Task> action)
        {
            if(busy)return;busy=true;IsEnabled=false;notice.Text="";retry.Visibility=Visibility.Collapsed;
            try{await action();}
            catch(Exception error){notice.Text=error.Message;retry.Visibility=Visibility.Visible;if(finish!=null)endTask.Visibility=Visibility.Visible;Content=page;}
            finally{busy=false;IsEnabled=true;}
        }

        async Task Reload()
        {
            var items=await read();
            initialCount=Math.Max(items.Count,initialCount);
            if(items.Count==0){if(sync!=null)await sync();Ready();return;}
            rows.Children.Clear();
            rows.Children.Add(LocalizedUi.Text(()=>TextResources.Format("reconciliation.progress",initialCount-items.Count,initialCount),13,Ui.Ink));
            selected=items.FirstOrDefault(item=>selected!=null&&selected.Background==item.Background&&selected.RecordName==item.RecordName)??items[0];
            foreach(var item in items)AddRow(item);
            endTask.Visibility=finish==null?Visibility.Collapsed:Visibility.Visible;
        }

        void Ready()
        {
            endTask.Visibility=Visibility.Collapsed;rows.Children.Clear();notice.Text=TextResources.Get("reconciliation.ready");
            if(resume!=null)rows.Children.Add(ActionButton(()=>TextResources.Get("agentTaskPanel.refresh.small.alternativeE"),"ContinueReviewedTask",async delegate{
                await resume();rows.Children.Clear();
            }));
        }

        void AddRow(AgentReconciliationItem item)
        {
            var fields=new StackPanel{Margin=new Thickness(4)};
            var label=item.Tool+(String.IsNullOrEmpty(item.Target)?"":" · "+item.Target);
            var section=new Expander{Header=Ui.Text(label,13),Content=fields,IsExpanded=Object.ReferenceEquals(item,selected)};
            ChatUi.ProcessExpander(section);section.Expanded+=delegate{selected=item;};rows.Children.Add(section);
            fields.Children.Add(LocalizedUi.Text(()=>item.State=="prepared"?TextResources.Get("reconciliation.prepared"):
                item.State=="started"?TextResources.Get("reconciliation.started"):TextResources.Get("reconciliation.unresolved"),12,Ui.Muted));
            Button evidenceButton=null;
            evidenceButton=ActionButton(()=>TextResources.Get("reconciliation.evidence"),"OpenReconciliationEvidence",async delegate{
                selected=item;
                FrameworkElement more=null;
                try{if(evidence!=null)more=await evidence(item);}
                catch(Exception error){more=Ui.Text(error.Message,12,Ui.Muted);}
                var details=new StackPanel{Margin=new Thickness(12)};
                var back=ActionButton(()=>TextResources.Get("reconciliation.back"),"BackToReconciliation",delegate{
                    Content=page;return Task.FromResult(true);
                });
                details.Children.Add(back);
                details.Children.Add(Ui.Text(label,14));
                details.Children.Add(Ui.Text(TextResources.Format("reconciliation.execution",item.ExecutionId),12,Ui.Muted));
                foreach(var entry in item.Before)
                    details.Children.Add(Ui.Text(TextResources.Format("reconciliation.beforeHash",AgentReconciliationItem.ExternalTarget("write_file",entry.Key)??item.Tool,entry.Value),12,Ui.Muted));
                if(more!=null)details.Children.Add(more);
                if(item.RemoteEvidence!=null)details.Children.Add(ActionButton(()=>TextResources.Get("reconciliation.remote"),"OpenRecordedRemote",delegate{
                    MarkdownLinkMenu.OpenExternally(new Uri(item.RemoteEvidence));return Task.FromResult(true);
                }));
                double offset=scroll.VerticalOffset;
                back.Click+=delegate{scroll.Dispatcher.BeginInvoke(new Action(delegate{evidenceButton.Focus();scroll.ScrollToVerticalOffset(offset);}));};
                Content=Ui.Scroll(details);back.Focus();
            });
            fields.Children.Add(evidenceButton);
            if(item.GitHubWrite!=null && verifyGitHub!=null)
                fields.Children.Add(ActionButton(()=>TextResources.Get("workSummary.gitHubProgress.verify"),"VerifyGitHubReconciliation",async delegate{
                    selected=item;
                    int? remaining=await verifyGitHub(item);
                    if(remaining==0)Ready();
                    else if(remaining.HasValue)await Reload();
                    else notice.Text=TextResources.Get("workSummary.gitHubProgress.unconfirmed");
                }));
            var decisions=new ComboBox{Name="ReconciliationJudgment",MinWidth=140,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,4)};
            decisions.Items.Add(LocalizedUi.With(new ComboBoxItem{Tag="occurred"},"Content",()=>TextResources.Get("reconciliation.occurred")));
            decisions.Items.Add(LocalizedUi.With(new ComboBoxItem{Tag="absent"},"Content",()=>TextResources.Get("reconciliation.absent")));
            decisions.Items.Add(LocalizedUi.With(new ComboBoxItem{Tag="unknown"},"Content",()=>TextResources.Get("reconciliation.unknown")));
            decisions.SelectedIndex=item.Judgment=="unknown"?2:-1;
            fields.Children.Add(decisions);
            var commit=ActionButton(()=>TextResources.Get("reconciliation.save"),"SaveReconciliationJudgment",async delegate{
                string decision=(string)((ComboBoxItem)decisions.SelectedItem).Tag;
                selected=item;
                int remaining=await save(item,decision);
                if(remaining==0)Ready();
                else{await Reload();if(decision=="unknown")notice.Text=TextResources.Get("reconciliation.unknownSaved");}
            });
            commit.IsEnabled=decisions.SelectedItem!=null;
            decisions.SelectionChanged+=delegate{commit.IsEnabled=decisions.SelectedItem!=null;};fields.Children.Add(commit);
        }
    }
}

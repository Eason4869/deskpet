using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dafeiyu
{
    internal sealed class WorkTaskStatus : Border
    {
        readonly Grid layout = new Grid();
        readonly TextBlock title, status;
        readonly Button action;
        readonly StackPanel indicator;
        readonly Border dot;
        Action invoke;
        string change = "";
        bool narrow;

        internal WorkTaskStatus()
        {
            Name = "WorkTaskStatus";
            Padding = new Thickness(12, 5, 7, 5);
            Margin = new Thickness(0, 0, 0, 7);
            CornerRadius = new CornerRadius(10);
            BorderThickness = new Thickness(1);
            BorderBrush = Ui.Line;
            Background = ThemeManager.Brush("#F7F8FA", "#191F2A");
            Child = layout;
            Visibility = Visibility.Collapsed;
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 36 });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            title = Label(13, AgentUi.Ink);
            title.FontWeight = FontWeights.SemiBold;
            title.Margin = new Thickness(0, 0, 12, 0);
            layout.Children.Add(title);
            dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            status = Label(12, AgentUi.Muted);
            indicator = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            indicator.Children.Add(dot);
            indicator.Children.Add(status);
            layout.Children.Add(indicator);

            action = Ui.Button("");
            action.Name = "WorkTaskAction";
            action.MinWidth = 0;
            action.Padding = new Thickness(9, 4, 9, 4);
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Click += delegate { var current = invoke; if (current != null) current(); };
            layout.Children.Add(action);
            ArrangeStatus(false);
            SizeChanged += delegate { if (narrow != (ActualWidth < 535)) ArrangeStatus(ActualWidth < 535); };
        }

        static TextBlock Label(double size, Brush brush)
        {
            return new TextBlock { FontSize = size, Foreground = brush, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        void ArrangeStatus(bool compact)
        {
            narrow = compact;
            layout.RowDefinitions[0].MinHeight = compact ? 22 : 36;
            Grid.SetColumnSpan(title, compact ? 3 : 1);
            Grid.SetRow(indicator, compact ? 1 : 0);
            Grid.SetColumn(indicator, compact ? 0 : 1);
            Grid.SetColumnSpan(indicator, compact ? 2 : 1);
            Grid.SetRow(action, compact ? 1 : 0);
            Grid.SetColumn(action, 2);
        }

        internal void Present(string identity, string heading, string state, string actionText, bool attention, bool completed, Action execute)
        {
            if (String.IsNullOrEmpty(identity))
            {
                Visibility = Visibility.Collapsed;
                invoke = null;
                change = "";
                return;
            }
            string next = identity + "\n" + state;
            if (Visibility == Visibility.Visible && next != change && SystemParameters.ClientAreaAnimation)
                indicator.BeginAnimation(OpacityProperty, new DoubleAnimation(0.50, 1, TimeSpan.FromMilliseconds(120)) { FillBehavior = FillBehavior.Stop });
            change = next;
            title.Text = heading;
            title.ToolTip = heading;
            status.Text = state;
            dot.Background = attention ? ThemeManager.Brush("#A65D14", "#E6AA68") : completed ? ThemeManager.Brush("#227443", "#77CCA3") : Ui.Blue;
            action.Content = actionText;
            action.IsEnabled = execute != null;
            invoke = execute;
            Visibility = Visibility.Visible;
        }

        internal void OpenPending()
        {
            if (Visibility == Visibility.Visible && invoke != null) invoke();
        }
    }

    public sealed partial class ChatWindow
    {
        readonly WorkTaskStatus workTaskStatus = new WorkTaskStatus();
        AgentApprovalController statusApprovals;
        AgentQuestionController statusQuestions;
        string reconciliationStamp;
        int? reconciliationCount;

        void BindWorkStatus()
        {
            statusApprovals = session.ApprovalProvider as AgentApprovalController;
            statusQuestions = pet.QuestionController;
            if (statusApprovals != null) statusApprovals.Changed += RefreshWorkStatus;
            if (statusQuestions != null) statusQuestions.Changed += RefreshWorkStatus;
        }

        void UnbindWorkStatus()
        {
            if (statusApprovals != null) statusApprovals.Changed -= RefreshWorkStatus;
            if (statusQuestions != null) statusQuestions.Changed -= RefreshWorkStatus;
            statusApprovals = null;
            statusQuestions = null;
            reconciliationStamp = null;
            reconciliationCount = null;
        }

        void RefreshWorkStatus()
        {
            if (closed) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RefreshWorkStatus)); return; }
            var source = session;
            var task = source.CurrentAgentTask;
            if (!WorkEntry || task == null)
            {
                workTaskStatus.Present(null, null, null, null, false, false, null);
                return;
            }

            var approval = statusApprovals == null ? null : statusApprovals.Requests.FirstOrDefault(item =>
                AgentApprovalSurface.Matches(source, item.Request) && (String.IsNullOrEmpty(item.Request.TaskId) || item.Request.TaskId == task.Id));
            var question = statusQuestions == null ? null : statusQuestions.Requests.FirstOrDefault(item => AgentQuestionSurface.Matches(source, item));
            bool attention = true;
            string state, action;
            Action open;
            if (approval != null)
            {
                state = TextResources.Get("workTaskStatus.waitingApproval");
                action = TextResources.Get("workTaskStatus.openApproval");
                open = () => composer.FocusPendingApproval();
            }
            else if (question != null)
            {
                state = TextResources.Get("workTaskStatus.waitingAnswer");
                action = TextResources.Get("workTaskStatus.answer");
                open = () =>
                {
                    if (questionSurface != null)
                    {
                        questionSurface.BringIntoView();
                        questionSurface.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
                    }
                };
            }
            else if (task.Status == "needs_reconciliation")
            {
                CheckReconciliationCount(source, task);
                state = reconciliationCount.HasValue && reconciliationCount.Value > 0
                    ? TextResources.Format("workTaskStatus.reconciliationCount", reconciliationCount.Value)
                    : TextResources.Get("workTaskStatus.reconciliation");
                action = TextResources.Get("workTaskStatus.reconcile");
                open = () => taskPanel.OpenReconciliation();
            }
            else if (!source.IsBusy && source.CodexIssue.Length > 0)
            {
                bool limited = source.CodexIssue == "limit";
                state = limited ? TextResources.Get("codexWork.limit") : TextResources.Get("codexWork.connect");
                action = limited ? TextResources.Get("codexWork.usage") : TextResources.Get("codexWork.connectAction");
                open = limited ? (Action)CodexWorkUsage.Open : () => pet.ShowSettings(true);
            }
            else if (task.Status == "interrupted" && !source.IsBusy && source.CanResumeAgentTask(task))
            {
                state = AgentTaskProgressText.Status(task);
                action = TextResources.Get("workTaskStatus.resume");
                open = () => ResumeWorkTask(source);
            }
            else
            {
                attention = false;
                state = AgentTaskProgressText.Status(task);
                if (task.Status == "running" && task.Plan != null && task.Plan.Count > 0)
                    state = TextResources.Format("workTaskStatus.progress", state, task.Plan.Count(step => step.Status == "complete"), task.Plan.Count);
                var reply = source.History.Messages.LastOrDefault(message => message.Role == "assistant" && message.AgentTaskId == task.Id);
                bool delivery = reply != null && reply.Status != "pending" &&
                    (reply.ChangeSummary != null && reply.ChangeSummary.HasDelivery || ReplyFileReference.Parse(reply.Content, task.Workspace).Count > 0);
                action = delivery ? TextResources.Get("workTaskStatus.delivery") : TextResources.Get("workTaskStatus.details");
                open = delivery ? (Action)(() => { if (!ShowTaskDelivery(task.Id)) OpenSummaryTab(); }) :
                    () => { if (AgentChangeSummaryData.FromTask(task).RecordedFileCount > 0) OpenTaskChanges(task); else OpenSummaryTab(); };
            }
            workTaskStatus.Present(task.Id, task.Goal, state, action, attention, task.Status == "complete", () =>
            {
                var current = session.CurrentAgentTask;
                if (ReferenceEquals(source, session) && current != null && current.Id == task.Id) open();
            });
        }

        internal void OpenPendingWork(string taskId)
        {
            var current = session.CurrentAgentTask;
            if (current == null || current.Id != taskId) return;
            RefreshWorkStatus();
            workTaskStatus.OpenPending();
        }

        async void CheckReconciliationCount(ConversationSession source, AgentTaskState task)
        {
            string stamp = task.Id + ":" + task.UpdatedUtc.Ticks + ":" + source.ReconciliationRevision;
            if (reconciliationStamp == stamp) return;
            reconciliationStamp = stamp;
            reconciliationCount = null;
            try
            {
                var items = await source.ReadAgentReconciliationAsync(TaskSettings(), task);
                if (closed || !ReferenceEquals(source, session) || reconciliationStamp != stamp) return;
                reconciliationCount = items.Count;
                RefreshWorkStatus();
            }
            catch (Exception error)
            {
                if (!(error is ApiException || error is System.IO.IOException || error is InvalidOperationException || error is UnauthorizedAccessException)) throw;
            }
        }

        async void ResumeWorkTask(ConversationSession source)
        {
            var ownerQueue = queue;
            bool resumeQueue = !ownerQueue.IsPaused;
            ownerQueue.Hold();
            try { await source.ResumeAgentTaskAsync(TaskSettings(), pet.Skin.Name); }
            catch (Exception error) { if (ReferenceEquals(source, session)) ShowError(error); }
            finally { if (resumeQueue) ownerQueue.Resume(); }
        }
    }
}

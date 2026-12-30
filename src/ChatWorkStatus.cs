using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Threading;
using System.Windows.Media;

namespace Dafeiyu
{
    public sealed partial class ChatWindow
    {
        readonly WorkTaskStatus workTaskStatus = new WorkTaskStatus();
        IList<WorkTaskMarker> taskMarkers = new List<WorkTaskMarker>();
        DispatcherTimer taskJump;
        double? taskJumpDestination;
        AgentApprovalController statusApprovals;
        AgentQuestionController statusQuestions;
        string reconciliationStamp;
        int? reconciliationCount;

        void ObserveQuestionVisibility()
        {
            Activated+=delegate{RefreshQuestionNavigation();};
            Deactivated+=delegate{RefreshQuestionNavigation();};
            StateChanged+=delegate{RefreshQuestionNavigation();};
            questionSurface.IsVisibleChanged+=delegate{RefreshQuestionNavigation();};
            questionSurface.ExpansionChanged+=delegate{
                questionSurface.RefreshReplyAnchors(session,rendered);
                RefreshQuestionNavigation();
            };
            questionSurface.RefreshReplyAnchors(session,rendered);
        }

        void RefreshQuestionNavigation(){if(navigation!=null)navigation.Refresh();}

        internal bool IsShowingQuestion(AgentQuestionRequest request)
        {
            return IsActive&&WindowState!=WindowState.Minimized&&questionSurface!=null&&
                CanAnswerQuestion(request)&&questionSurface.IsShowing(request);
        }

        internal void FocusQuestion(AgentQuestionRequest request)
        {
            if(!CanAnswerQuestion(request))return;
            ShowHomePage(false);
            Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate{
                if(!closed&&CanAnswerQuestion(request)&&questionSurface!=null)questionSurface.FocusQuestion(request);
            }));
        }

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
            StopTaskJump();
            taskMarkers = new List<WorkTaskMarker>();
            workTaskStatus.Reset();
        }

        void RefreshWorkStatus()
        {
            if (closed) return;
            if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(new Action(RefreshWorkStatus)); return; }
            if (reloading) return;
            bool work = WorkEntry;
            scroll.Margin = work ? new Thickness(34, 0, -18, 0) : new Thickness(0, 0, -18, 0);
            var source = session;
            if (!work)
            {
                taskMarkers = new List<WorkTaskMarker>();
                workTaskStatus.Present(false, taskMarkers, null, null);
                return;
            }
            var task = source.CurrentAgentTask;
            var history = source.History.Messages;
            taskMarkers = WorkTaskMarker.FromHistory(history);
            foreach (var item in taskMarkers)
            {
                var marker = item;
                marker.Jump = () => JumpToTask(source, marker);
                marker.Open = () =>
                {
                    if (ReferenceEquals(source, session) && !ShowTaskDelivery(marker.Id))
                        JumpToTask(source, marker);
                };
            }
            if (task == null)
            {
                workTaskStatus.Present(true, taskMarkers, null, null);
                RefreshTaskMarkerSelection();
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
                open = () => FocusQuestion(question);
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
                var reply = history.LastOrDefault(message => message.Role == "assistant" && message.AgentTaskId == task.Id);
                bool delivery = reply != null && reply.Status != "pending" &&
                    (reply.ChangeSummary != null && reply.ChangeSummary.HasDelivery || ReplyFileReference.Parse(reply.Content, task.Workspace).Count > 0);
                action = delivery ? TextResources.Get("workTaskStatus.delivery") : TextResources.Get("workTaskStatus.details");
                open = delivery ? (Action)(() => { if (!ShowTaskDelivery(task.Id)) OpenSummaryTab(); }) :
                    () => { if (AgentChangeSummaryData.FromTask(task).RecordedFileCount > 0) OpenTaskChanges(task); else OpenSummaryTab(); };
            }
            var live = taskMarkers.FirstOrDefault(marker => marker.Id == task.Id);
            Action openCurrent = () =>
            {
                var current = session.CurrentAgentTask;
                if (ReferenceEquals(source, session) && current != null && current.Id == task.Id) open();
            };
            if (live != null)
            {
                if (!String.IsNullOrEmpty(task.Goal)) live.Title = WorkTaskMarker.Excerpt(task.Goal, 112);
                if (String.IsNullOrEmpty(live.Detail))
                {
                    var step = task.Plan == null ? null : task.Plan.FirstOrDefault(item => item.Status == "running");
                    var latest = task.Tools == null ? null : task.Tools.LastOrDefault();
                    live.Detail = WorkTaskMarker.Excerpt(step != null ? step.Text : latest != null ? latest.Summary : task.Notice, 300);
                }
                live.Status = state;
                live.Attention = attention || task.Status == "error";
                live.Complete = task.Status == "complete";
                live.ActionLabel = action;
                live.Open = openCurrent;
            }
            workTaskStatus.Present(true, taskMarkers, task.Id, openCurrent);
            RefreshTaskMarkerSelection();
        }

        void InitializeWorkTaskRail()
        {
            taskJump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            Grid.SetRow(workTaskStatus, 1);
            Panel.SetZIndex(workTaskStatus, 4);
            messageArea.Children.Add(workTaskStatus);
            scroll.ScrollChanged += delegate { RefreshTaskMarkerSelection(); };
            scroll.SizeChanged += delegate { workTaskStatus.Fit(scroll.ActualHeight); };
            scroll.PreviewMouseWheel += delegate { StopTaskJump(); };
            scroll.PreviewMouseDown += delegate { StopTaskJump(); };
        }

        EventHandler taskJumpTick;
        void StopTaskJump()
        {
            if (taskJump != null)
            {
                taskJump.Stop();
                if (taskJumpTick != null) taskJump.Tick -= taskJumpTick;
            }
            taskJumpTick = null;
            taskJumpDestination = null;
        }

        void JumpToTask(ConversationSession source, WorkTaskMarker marker)
        {
            if (closed || !ReferenceEquals(source, session) || String.IsNullOrEmpty(marker.Anchor)) return;
            StopTaskJump();
            if (filePreview != null && filePreview.HasConversation) filePreview.SelectConversation();
            ChatMessageView view;
            if (!rendered.TryGetValue(marker.Anchor, out view))
            {
                var history = source.History.Messages;
                var target = history.FirstOrDefault(message => message.Id == marker.Anchor);
                if (target == null) return;
                visibleTurns = Math.Max(visibleTurns, history.SkipWhile(message => message.TurnId != target.TurnId).Select(message => message.TurnId).Distinct().Count());
                ReloadHistory(false);
                if (!rendered.TryGetValue(marker.Anchor, out view)) return;
            }
            UpdateLayout();
            double start = scroll.VerticalOffset;
            double end = Math.Min(scroll.ScrollableHeight, Math.Max(0, start + view.TranslatePoint(new Point(), scroll).Y - 20));
            taskJumpDestination = end;
            workTaskStatus.SelectTask(marker.Id);
            if (!SystemParameters.ClientAreaAnimation || Math.Abs(end - start) < 3)
            {
                scroll.ScrollToVerticalOffset(end);
                return;
            }
            var clock = Stopwatch.StartNew();
            taskJumpTick = delegate
            {
                if (closed || !ReferenceEquals(source, session)) { StopTaskJump(); return; }
                double progress = SystemParameters.ClientAreaAnimation ? Math.Min(1, clock.Elapsed.TotalMilliseconds / 245) : 1;
                scroll.ScrollToVerticalOffset(start + (end - start) * (1 - Math.Pow(1 - progress, 3)));
                if (progress < 1) return;
                taskJump.Stop();
                taskJump.Tick -= taskJumpTick;
                taskJumpTick = null;
            };
            taskJump.Tick += taskJumpTick;
            taskJump.Start();
        }

        void RefreshTaskMarkerSelection()
        {
            if (reloading || taskMarkers.Count == 0 || taskJump.IsEnabled) return;
            if (taskJumpDestination.HasValue && Math.Abs(scroll.VerticalOffset - taskJumpDestination.Value) < 3) return;
            taskJumpDestination = null;
            WorkTaskMarker selected = null;
            foreach (var marker in taskMarkers)
            {
                ChatMessageView view;
                if (marker.Anchor == null || !rendered.TryGetValue(marker.Anchor, out view) || !view.IsVisible) continue;
                if (selected == null || view.TranslatePoint(new Point(), scroll).Y <= scroll.ViewportHeight * .42) selected = marker;
            }
            workTaskStatus.SelectTask((selected ?? taskMarkers.Last()).Id);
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
                if (!(error is ApiException || error is ArgumentException || error is System.IO.IOException || error is InvalidOperationException || error is UnauthorizedAccessException)) throw;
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

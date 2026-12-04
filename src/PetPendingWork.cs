using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        internal void OpenPendingQuestion(AgentQuestionRequest request)
        {
            if(request==null||workspaces==null||!QuestionController.Requests.Any(item=>
                item.SessionId==request.SessionId&&item.TaskId==request.TaskId&&item.CallId==request.CallId))return;
            var workspace=workspaces.OpenWorkspaces.FirstOrDefault(owner=>AgentQuestionSurface.Matches(owner.Session,request));
            if(workspace==null)return;
            if(quick!=null&&quick.IsVisible)quick.Hide();
            ShowChat();
            if(chat==null||!chat.IsVisible)return;
            chat.SwitchWorkspace(workspace);
            chat.FocusQuestion(request);
        }

        void AddPendingWorkMenu(ContextMenu menu)
        {
            var pending = LocalizedUi.With(new MenuItem { Name = "PendingWork" }, "Header", () => TextResources.Get("workTaskStatus.pendingDesktop"));
            menu.Items.Add(pending);
            menu.Opened += delegate
            {
                pending.Items.Clear();
                var open = workspaces == null ? new ConversationWorkspace[0] : workspaces.OpenWorkspaces;
                foreach (var workspace in open)
                {
                    var task = workspace.Session.CurrentAgentTask;
                    if (task == null || !HasPendingWork(workspace.Session, task)) continue;
                    var item = new MenuItem { Header = new TextBlock { Text = task.Goal, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis }, ToolTip = workspace.Definition.Name };
                    string id = task.Id;
                    item.Click += delegate
                    {
                        var current = workspace.Session.CurrentAgentTask;
                        if (current == null || current.Id != id || !HasPendingWork(workspace.Session, current) ||
                            workspaces == null || !workspaces.OpenWorkspaces.Contains(workspace)) return;
                        if (quick != null && quick.IsVisible) quick.Hide();
                        ShowChat();
                        if (chat != null && chat.IsVisible)
                        {
                            chat.SwitchWorkspace(workspace);
                            chat.OpenPendingWork(id);
                        }
                    };
                    pending.Items.Add(item);
                }
                pending.Visibility = pending.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            };
        }

        bool HasPendingWork(ConversationSession session, AgentTaskState task)
        {
            if (task.Status == "needs_reconciliation") return true;
            var controller = session.ApprovalProvider as AgentApprovalController;
            return controller != null && controller.Requests.Any(item => AgentApprovalSurface.Matches(session, item.Request) &&
                (String.IsNullOrEmpty(item.Request.TaskId) || item.Request.TaskId == task.Id)) ||
                QuestionController.Requests.Any(request => AgentQuestionSurface.Matches(session, request));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        readonly Dictionary<Tuple<string,string,string>, Window> pendingQuestionWindows =
            new Dictionary<Tuple<string,string,string>, Window>();

        readonly Dictionary<AgentApprovalController.Pending,AgentApprovalController> unsentApprovalNotices =
            new Dictionary<AgentApprovalController.Pending,AgentApprovalController>();
        readonly HashSet<Tuple<string,string,string>> announcedQuestions = new HashSet<Tuple<string,string,string>>();
        bool unsentQuestionNotices;

        internal void NotifyPendingApproval(AgentApprovalController controller,AgentApprovalController.Pending item)
        {
            var request=item.Request;
            PlayNotificationCue(NotificationCue.Review,"approval:"+request.SessionId+":"+request.TaskId+":"+request.CallId+":"+request.Id);
            unsentApprovalNotices.Add(item,controller);
            RefreshPendingWorkNotices();
        }

        void ShowPendingApprovalNotice(AgentApprovalController controller,AgentApprovalController.Pending item)
        {
            var request=item.Request;
            var workspace=FindPendingWorkspace(session=>AgentApprovalSurface.Matches(session,request));
            ShowBackgroundChatNotice(
                ()=>TextResources.Get("workTaskStatus.waitingApproval"),
                ()=>workspace==null?"":workspace.Definition.Name,
                ()=>TextResources.Get("projectSidebar.conversationMenu.header.alternativeB"),
                ()=>{if(controller.Requests.Contains(item))OpenPendingWorkspace(workspace);},
                ()=>TextResources.Get("workTaskStatus.openApproval"),
                ()=>{if(!closing)AgentApprovalSurface.ShowStandalone(controller,item,this);},
                ()=>controller.Requests.Contains(item));
        }

        void ObservePendingQuestions(AgentQuestionController controller)
        {
            controller.Changed+=delegate
            {
                if(closing||Dispatcher.HasShutdownStarted)return;
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if(closing)return;
                    var requests=controller.Requests;
                    announcedQuestions.IntersectWith(requests.Select(PendingQuestionKey));
                    unsentQuestionNotices=requests.Any(request=>!announcedQuestions.Contains(PendingQuestionKey(request)));
                    RefreshPendingWorkNotices();
                }));
            };
        }

        void RefreshPendingWorkNotices()
        {
            if(unsentApprovalNotices.Count==0&&!unsentQuestionNotices)return;
            foreach(var item in unsentApprovalNotices.Keys.Where(item=>item.Result.Task.IsCompleted).ToArray())
                unsentApprovalNotices.Remove(item);
            if(!BackgroundChatNotificationAllowed())return;
            foreach(var entry in unsentApprovalNotices.ToArray())
            {
                unsentApprovalNotices.Remove(entry.Key);
                ShowPendingApprovalNotice(entry.Value,entry.Key);
            }
            if(!unsentQuestionNotices)return;
            unsentQuestionNotices=false;
            var controller=QuestionController;
            foreach(var request in controller.Requests)
            {
                if(!announcedQuestions.Add(PendingQuestionKey(request)))continue;
                var current=request;
                var workspace=FindPendingWorkspace(session=>AgentQuestionSurface.Matches(session,current));
                ShowBackgroundChatNotice(
                    ()=>TextResources.Get("workTaskStatus.waitingAnswer"),
                    ()=>workspace==null?"":workspace.Definition.Name,
                    ()=>TextResources.Get("projectSidebar.conversationMenu.header.alternativeB"),
                    ()=>OpenPendingQuestion(current),
                    ()=>TextResources.Get("workTaskStatus.answer"),
                    ()=>ShowPendingQuestionWindow(controller,current),
                    ()=>controller.Requests.Any(item=>PendingQuestionKey(item).Equals(PendingQuestionKey(current))));
            }
        }

        static Tuple<string,string,string> PendingQuestionKey(AgentQuestionRequest request)
        {return Tuple.Create(request.SessionId,request.TaskId,request.CallId);}

        void ShowPendingQuestionWindow(AgentQuestionController controller,AgentQuestionRequest request)
        {
            var key=PendingQuestionKey(request);
            Func<AgentQuestionRequest,bool> matches=item=>key.Equals(PendingQuestionKey(item));
            if(closing||!controller.Requests.Any(matches))return;
            Window window;
            if(pendingQuestionWindows.TryGetValue(key,out window)){window.Activate();return;}

            window=new Window{Name="BackgroundAgentQuestionWindow",WindowStartupLocation=WindowStartupLocation.CenterScreen};
            LocalizedUi.Window(window,()=>TextResources.Get("workTaskStatus.waitingAnswer"),520,420);
            window.SizeToContent=SizeToContent.Height;
            var question=new AgentQuestionSurface(controller,matches){Margin=new Thickness(16)};
            DialogUi.Apply(window,question);
            window.Owner=null;
            window.WindowStartupLocation=WindowStartupLocation.CenterScreen;
            pendingQuestionWindows.Add(key,window);

            Action closeIfResolved=delegate
            {
                if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(delegate
                {
                    if(window.IsVisible&&!controller.Requests.Any(matches))window.Close();
                }));
            };
            EventHandler applicationClosed=delegate{window.Close();};
            controller.Changed+=closeIfResolved;
            Closed+=applicationClosed;
            window.Closed+=delegate
            {
                Closed-=applicationClosed;
                controller.Changed-=closeIfResolved;
                pendingQuestionWindows.Remove(key);
                question.Dispose();
            };
            question.ExpansionChanged+=delegate
            {
                if(window.IsVisible&&!question.HasExpandedQuestion)
                    Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{if(window.IsVisible)window.Close();}));
            };
            window.Show();
            question.FocusQuestion(request);
            closeIfResolved();
        }

        ConversationWorkspace FindPendingWorkspace(Func<ConversationSession,bool> accepts)
        {return workspaces==null?null:workspaces.OpenWorkspaces.FirstOrDefault(workspace=>accepts(workspace.Session));}

        void OpenPendingWorkspace(ConversationWorkspace workspace)
        {
            if(closing)return;
            if(quick!=null&&quick.IsVisible)quick.Hide();
            ShowChat();
            if(chat!=null&&chat.IsVisible&&workspace!=null&&workspaces.OpenWorkspaces.Contains(workspace))
                chat.SwitchWorkspace(workspace);
        }

        internal void OpenPendingQuestion(AgentQuestionRequest request)
        {
            if(request==null||workspaces==null||!QuestionController.Requests.Any(item=>
                item.SessionId==request.SessionId&&item.TaskId==request.TaskId&&item.CallId==request.CallId))return;
            var workspace=FindPendingWorkspace(session=>AgentQuestionSurface.Matches(session,request));
            if(workspace==null)return;
            Window popup;
            if(pendingQuestionWindows.TryGetValue(PendingQuestionKey(request),out popup))popup.Close();
            OpenPendingWorkspace(workspace);
            if(chat!=null&&chat.IsVisible&&chat.ConversationId==workspace.Id)chat.FocusQuestion(request);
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

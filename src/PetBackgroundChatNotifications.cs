using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        sealed class BackgroundChatNotice
        {
            internal Func<string> Title,Summary,ActionLabel,SecondaryActionLabel;
            internal Action Open,SecondaryAction;
            internal Func<bool> IsRelevant;
        }
        readonly Queue<BackgroundChatNotice> backgroundChatNotices=new Queue<BackgroundChatNotice>();
        GreetingBubbleWindow backgroundChatBubble;
        TrayNotificationWindow backgroundChatTray;
        BackgroundChatNotice backgroundChatNotice;

        static Window ForegroundWpfWindow()
        {
            var application=Application.Current;
            return application==null?null:application.Windows.OfType<Window>().FirstOrDefault(window=>window.IsActive&&WindowInUse(window));
        }

        static Window ForegroundChatWindow(Window window)
        {
            while(window!=null)
            {
                if((window is ChatWindow||window is QuickChatWindow)&&WindowInUse(window))return window;
                window=window.Owner;
            }
            return null;
        }

        string FocusedConversationId(Window foreground)
        {
            var full=foreground as ChatWindow;
            if(full!=null)return full.CurrentPage=="home"?full.ConversationId:null;
            if(ReferenceEquals(foreground,quick))return quickWorkspace==null?null:quickWorkspace.Id;
            var reply=proactiveReplies.Values.FirstOrDefault(binding=>ReferenceEquals(binding.Quick,foreground));
            return reply==null||reply.Workspace==null?null:reply.Workspace.Id;
        }

        bool BackgroundChatNotificationAllowed()
        {
            if(closing||uninstallPreparing||Dispatcher.HasShutdownStarted||Settings.QuietMode)return false;
            var foreground=ForegroundWpfWindow();
            if(foreground==null)return true;
            if(foreground.Name=="AgentApprovalWindow"||foreground.Name=="BackgroundAgentQuestionWindow")return false;
            return ForegroundChatWindow(foreground)==null;
        }

        internal void ShowBackgroundChatNotice(Func<string> title,Func<string> summary,Func<string> actionLabel,Action open,
            Func<string> secondaryActionLabel=null,Action secondaryAction=null,Func<bool> isRelevant=null)
        {
            if(Dispatcher.HasShutdownStarted)return;
            if(!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(()=>ShowBackgroundChatNotice(title,summary,actionLabel,open,secondaryActionLabel,secondaryAction,isRelevant)));
                return;
            }
            if(!BackgroundChatNotificationAllowed())return;
            backgroundChatNotices.Enqueue(new BackgroundChatNotice{Title=title,Summary=summary,ActionLabel=actionLabel,Open=open,
                SecondaryActionLabel=secondaryActionLabel,SecondaryAction=secondaryAction,IsRelevant=isRelevant});
            ShowNextBackgroundChatNotice();
        }

        void ShowNextBackgroundChatNotice()
        {
            if(backgroundChatNotice!=null||backgroundChatNotices.Count==0||!BackgroundChatNotificationAllowed())return;
            while(backgroundChatNotices.Count>0)
            {
                var notice=backgroundChatNotices.Dequeue();
                if(notice.IsRelevant!=null&&!notice.IsRelevant())continue;
                PresentBackgroundChatNotice(notice);
                return;
            }
        }

        void PresentBackgroundChatNotice(BackgroundChatNotice notice)
        {
            backgroundChatNotice=notice;
            if(!IsPetVisible)
            {
                var trayCard=ShowTrayNotification(notice.Title,notice.Summary,notice.ActionLabel,notice.Open,
                    notice.SecondaryActionLabel,notice.SecondaryAction);
                backgroundChatTray=trayCard;
                if(trayCard==null){FinishBackgroundChatNotice();return;}
                trayCard.Closed+=delegate
                {
                    if(!ReferenceEquals(backgroundChatTray,trayCard))return;
                    backgroundChatTray=null;
                    FinishBackgroundChatNotice();
                };
                return;
            }

            if(greeting!=null&&greeting.IsVisible)greeting.Hide();
            if(backgroundChatBubble==null)
            {
                var bubble=new GreetingBubbleWindow(this,true){Name="BackgroundChatNotice"};
                backgroundChatBubble=bubble;
                bubble.IsVisibleChanged+=delegate{if(!bubble.IsVisible)FinishBackgroundChatNotice();};
                bubble.Closed+=delegate{backgroundChatBubble=null;};
            }
            backgroundChatBubble.ShowNotice(notice.Title,notice.Summary,notice.ActionLabel,notice.Open,
                notice.SecondaryActionLabel,notice.SecondaryAction);
        }

        void FinishBackgroundChatNotice()
        {
            if(backgroundChatNotice==null)return;
            backgroundChatNotice=null;
            if(backgroundChatNotices.Count>0&&!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(new Action(ShowNextBackgroundChatNotice));
        }

        void RefreshBackgroundChatNoticePlacement()
        {
            if(backgroundChatNotice==null){ShowNextBackgroundChatNotice();return;}
            if(backgroundChatBubble==null||!backgroundChatBubble.IsVisible)return;
            if(IsPetVisible){backgroundChatBubble.FollowPet();return;}

            var notice=backgroundChatNotice;
            backgroundChatNotice=null;
            backgroundChatBubble.Hide();
            if(BackgroundChatNotificationAllowed())PresentBackgroundChatNotice(notice);
            else if(notice.IsRelevant!=null)backgroundChatNotices.Enqueue(notice);
        }

        void CloseBackgroundChatNotice()
        {
            backgroundChatNotices.Clear();
            backgroundChatNotice=null;
            if(backgroundChatBubble!=null)backgroundChatBubble.Close();
            if(backgroundChatTray!=null)backgroundChatTray.Close();
        }

        bool RouteChatCompletion(ConversationDefinition conversation,Func<string> title,Func<string> summary,Func<string> actionLabel,Action open)
        {
            var foreground=ForegroundChatWindow(ForegroundWpfWindow());
            bool changed=false;
            if(conversation!=null)
            {
                bool unread=foreground==null?!IsConversationVisible(conversation.Id):FocusedConversationId(foreground)!=conversation.Id;
                changed=conversation.HasUnreadCompletion!=unread;
                conversation.HasUnreadCompletion=unread;
            }
            if(foreground==null)ShowBackgroundChatNotice(title,summary,actionLabel,open);
            return changed;
        }

        bool RouteConversationReplyCompletion(ConversationDefinition conversation,ChatMessage reply,ConversationSession session,Action open=null)
        {
            string id=conversation.Id;
            return RouteChatCompletion(conversation,()=>TextResources.Get("completionNotification.conversationTitle"),
                ()=>{
                    var task=String.IsNullOrEmpty(reply.AgentTaskId)?null:session.CurrentAgentTask;
                    string text=task!=null&&task.Id==reply.AgentTaskId&&!String.IsNullOrWhiteSpace(task.WorkResultSummary)
                        ?task.WorkResultSummary:reply.Content;
                    var summary=BackgroundChatSummary(text);
                    return summary.Length==0?TextResources.Get("completionNotification.conversationFallback"):summary;
                },
                ()=>TextResources.Get("projectSidebar.conversationMenu.header.alternativeB"),open??(()=>OpenCompletedConversation(id)));
        }

        internal static string BackgroundChatSummary(string content)
        {
            const int maximumLength=140;
            string text=Regex.Replace(content??"",@"\s+"," ").Trim();
            int[] elements=StringInfo.ParseCombiningCharacters(text);
            if(elements.Length<=maximumLength)return text;
            return text.Substring(0,elements[maximumLength]).TrimEnd()+"\u2026";
        }

        void OpenCompletedConversation(string id)
        {
            if(closing)return;
            var catalog=Projects;
            var conversation=ProjectCatalogStore.AllConversations(catalog).FirstOrDefault(item=>item.Id==id&&!item.Archived);
            if(conversation==null)return;
            var project=catalog.Projects.FirstOrDefault(item=>item.Conversations.Contains(conversation))??
                (catalog.QuickConversations.Contains(conversation)?ProjectCatalogStore.QuickProject(catalog,Settings):ProjectCatalogStore.UnassignedProject(catalog,Settings));
            if(!project.Archived)OpenProjectConversation(project,conversation);
        }

        void SaveConversationCompletionState()
        {
            try{ProjectStore.Save(Projects);}catch(Exception){Notice=TextResources.Get("petWindow.watchConversationTitle.notice");}
            NotifyProjectsChanged();
        }
    }
}

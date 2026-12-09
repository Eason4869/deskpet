using System;
using System.Collections.Generic;
using System.Linq;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        readonly Dictionary<ConversationWorkspace,List<SideChatPane>> detachedSideChats=
            new Dictionary<ConversationWorkspace,List<SideChatPane>>();

        internal bool KeepDetachedSideChats(ConversationWorkspace workspace,SideChatPane[] chats)
        {
            if(closing||workspace==null||workspace.IsDisposed)return false;
            lock(detachedSideChats)
            {
                if(detachedSideChats.Count==0)Workspaces.StateChanged+=PruneDetachedSideChats;
                List<SideChatPane> retained;
                if(!detachedSideChats.TryGetValue(workspace,out retained))
                    detachedSideChats.Add(workspace,retained=new List<SideChatPane>());
                retained.AddRange(chats);
            }
            return true;
        }

        internal SideChatPane[] TakeDetachedSideChats(ConversationWorkspace workspace)
        {
            if(workspace==null)return new SideChatPane[0];
            lock(detachedSideChats)
            {
                List<SideChatPane> retained;
                if(!detachedSideChats.TryGetValue(workspace,out retained))return new SideChatPane[0];
                detachedSideChats.Remove(workspace);
                if(detachedSideChats.Count==0)Workspaces.StateChanged-=PruneDetachedSideChats;
                return retained.ToArray();
            }
        }

        bool HasDetachedSideChats(ConversationWorkspace workspace)
        {
            lock(detachedSideChats)return workspace!=null&&detachedSideChats.ContainsKey(workspace);
        }

        ConversationSession[] DetachedSideSessions()
        {
            lock(detachedSideChats)return detachedSideChats.Values.SelectMany(chats=>chats).Select(chat=>chat.Session).ToArray();
        }

        internal void SideChatReplyCompleted(ConversationWorkspace workspace,SideChatPane pane,ChatMessage reply)
        {
            if(Dispatcher.HasShutdownStarted)return;
            if(!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(()=>SideChatReplyCompleted(workspace,pane,reply)));
                return;
            }
            if(closing||pane.IsDisposed||!CanRestoreConversation(workspace))return;

            var parent=ProjectCatalogStore.AllConversations(Projects).FirstOrDefault(item=>item.Id==workspace.Id);
            if(parent!=null&&parent.Archived)return;
            bool changed=RouteConversationReplyCompletion(parent??workspace.Definition,reply,pane.Session,
                ()=>OpenCompletedSideChat(workspace,pane));
            if(changed&&parent!=null)SaveConversationCompletionState();
        }

        void OpenCompletedSideChat(ConversationWorkspace workspace,SideChatPane pane)
        {
            if(closing||pane.IsDisposed||!CanRestoreConversation(workspace))return;
            var parent=ProjectCatalogStore.AllConversations(Projects).FirstOrDefault(item=>item.Id==workspace.Id);
            if(parent!=null&&parent.Archived)return;
            var window=MountAppWindow(workspace);
            window.ShowHomePage();
            window.OpenSummarySideChat(pane);
            ShowAppWindow(window);
            if(parent!=null&&parent.HasUnreadCompletion)
            {
                parent.HasUnreadCompletion=false;
                SaveConversationCompletionState();
            }
        }

        void PruneDetachedSideChats()
        {
            if(closing||Dispatcher.HasShutdownStarted)return;
            if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(PruneDetachedSideChats));return;}
            ConversationWorkspace[] expired;
            lock(detachedSideChats)expired=detachedSideChats.Keys.Where(workspace=>workspace.IsDisposed).ToArray();
            foreach(var workspace in expired)
                foreach(var chat in TakeDetachedSideChats(workspace))chat.Dispose();
        }

        void DisposeDetachedSideChats()
        {
            ConversationWorkspace[] remaining;
            lock(detachedSideChats)remaining=detachedSideChats.Keys.ToArray();
            foreach(var workspace in remaining)
                foreach(var chat in TakeDetachedSideChats(workspace))chat.Dispose();
        }
    }
}

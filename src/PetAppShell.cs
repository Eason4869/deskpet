using System;
using System.IO;
using System.Linq;
using System.Windows;
namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        UsageStore usageStats;
        internal UsageStore UsageStats {get{return usageStats??(usageStats=new UsageStore(Path.Combine(Store.DirectoryPath,"usage")));}}
        void InitializeUsageTracking(){try{UsageTracking.Initialize(UsageStats);}catch(Exception error){if(!(error is IOException||error is UnauthorizedAccessException))throw;Notice=TextResources.Get("petAppShell.initializeUsageTracking.notice");}}
        ConversationWorkspace detachedMainWorkspace;

        internal ChatWindow EnsureAppWindow(){return MountAppWindow();}

        ChatWindow MountAppWindow(ConversationWorkspace requested=null)
        {
            if(chat!=null)
            {
                if(requested!=null)chat.SwitchWorkspace(requested);
                return chat;
            }

            var previous=detachedMainWorkspace;
            detachedMainWorkspace=null;
            var window=Application.Current==null?null:Application.Current.Windows.OfType<ChatWindow>()
                .FirstOrDefault(candidate=>candidate.OwnsPet(this)&&!IsProactiveWindow(candidate));
            if(window==null)
            {
                var workspace=requested??(CanRestoreConversation(previous)?previous:CreateDraftConversation(null,Settings.AgentEnabled));
                window=new ChatWindow(this,workspace);
            }
            else if(requested!=null)window.SwitchWorkspace(requested);
            chat=window;
            window.Closed+=delegate
            {
                if(!ReferenceEquals(chat,window))return;
                chat=null;
                if(preferences!=null){preferences.Dispose();preferences=null;}
                if(closing||workspaces==null)return;

                // The workspace manager owns conversations across window lifetimes.
                var workspace=workspaces.OpenWorkspaces.FirstOrDefault(item=>item.Id==window.ConversationId);
                if(HasBackgroundConversationWork(workspace)||HasDetachedSideChats(workspace))detachedMainWorkspace=workspace;
            };
            return window;
        }

        bool CanRestoreConversation(ConversationWorkspace workspace)
        {
            return workspace!=null&&!workspace.IsDisposed&&workspaces!=null&&workspaces.OpenWorkspaces.Contains(workspace)&&
                ProjectCatalogStore.VisibleForPet(workspace.Definition,Skin.Id);
        }

        static bool HasBackgroundConversationWork(ConversationWorkspace workspace)
        {
            if(workspace==null||workspace.IsDisposed)return false;
            var session=workspace.Session;
            var queue=workspace.Queue;
            return (session!=null&&(session.IsBusy||session.NeedsExecutionReconciliation))||
                (queue!=null&&(queue.IsRunning||queue.HasPending));
        }
        void MarkConversationRead(string id)
        {
            if(String.IsNullOrEmpty(id))return;
            var conversation=ProjectCatalogStore.AllConversations(Projects)
                .FirstOrDefault(item=>item.Id==id&&item.HasUnreadCompletion);
            if(conversation==null)return;
            conversation.HasUnreadCompletion=false;
            SaveConversationCompletionState();
        }

        internal void ShowAppWindow(ChatWindow window){if(!window.IsVisible)window.Show();if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;window.Activate();}
        internal void ShowMcpPage(bool edit=false){var window=EnsureAppWindow();window.ShowMcpPage(edit);ShowAppWindow(window);}
        internal void NewShellConversation(){NewActiveConversation();}
        internal void ReleaseSettingsPage(SettingsPage page){if(page!=null&&ReferenceEquals(preferences,page)){preferences=null;CancelPendingGreeting();}}
    }
    public sealed partial class ChatWindow
    {
        internal bool OwnsPet(PetWindow value){return ReferenceEquals(pet,value);}
        internal bool ShowsConversationHome {get{return shellPage=="home"&&conversationSurface.IsVisible;}}
    }
}

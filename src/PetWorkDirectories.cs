using System;
using System.Linq;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        internal bool EditConversationWorkDirectory(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null||conversation==null||conversation.Archived||conversation.Mode=="chat"||project.IsQuickChatDefault)return false;
            var open=Workspaces.OpenWorkspaces.FirstOrDefault(item=>item.Id==conversation.Id);
            if(open!=null&&(open.Session.IsBusy||open.Queue.IsRunning)){
                ShowWorkDirectoryBusy();return false;
            }
            bool unassigned=project.Id==ProjectCatalogStore.UnassignedProjectId;
            string previousPath=conversation.WorkDirectory;
            string previousAllocated=conversation.UnassignedWorkspace;
            string displayPath=previousPath??(unassigned?previousAllocated:project.Workspace);
            var dialog=new WorkConversationDirectoryDialog(conversation.Name,displayPath,previousPath,
                unassigned?null:ProjectCatalogStore.WorkDirectories(project),unassigned);
            if(chat!=null&&chat.IsVisible)dialog.Owner=chat;
            if(dialog.ShowDialog()!=true)return false;
            if(!dialog.WasEdited)return false;
            try {
                using(Workspaces.BeginProjectConfigurationAsync(project.Id,true).GetAwaiter().GetResult()){
                    if(!TryChangeWorkBindings(new[]{project.Id},conversation.Id,delegate{
                        ProjectCatalogStore.SetConversationWorkDirectory(project,conversation,dialog.SelectedDirectory);
                        if(open!=null&&open.IsDraft)return;
                        if(unassigned&&String.IsNullOrEmpty(dialog.SelectedDirectory))
                            ConversationWorkspace.PrepareStandaloneWorkDirectory(conversation,Settings);
                        ProjectStore.Save(Projects);
                    })){
                        ShowWorkDirectoryBusy();return false;
                    }
                }
            } catch(Exception error) {
                conversation.WorkDirectory=previousPath;
                conversation.UnassignedWorkspace=previousAllocated;
                ShowProjectSaveError(error);return false;
            }
            if(open!=null)open.EffectiveSettings();
            NotifyProjectsChanged();RefreshChatAppearance();
            return true;
        }

        internal void EditDefaultWorkDirectory()
        {
            string current=Settings.AgentWorkspace;
            var dialog=new WorkConversationDirectoryDialog("",current,current,null,true,true);
            if(chat!=null&&chat.IsVisible)dialog.Owner=chat;
            if(dialog.ShowDialog()!=true||!dialog.WasEdited)return;
            if(Workspaces.AllOwnedWorkspaces.Any(workspace=>workspace.ProjectId==ProjectCatalogStore.UnassignedProjectId&&
                workspace.EffectiveSettings().AgentEnabled&&(workspace.Session.IsBusy||workspace.Queue.IsRunning))){
                ShowWorkDirectoryBusy();return;
            }
            try {
                string selected=dialog.SelectedDirectory;
                string path=String.IsNullOrEmpty(selected)?new PetSettings().AgentWorkspace:WorkSettingsPanel.ValidateDirectory(selected,!Settings.AgentFullAccess);
                bool saved=false;
                using(Workspaces.BeginProjectConfigurationAsync(ProjectCatalogStore.UnassignedProjectId,true).GetAwaiter().GetResult()){
                    if(!TryChangeWorkBindings(new[]{ProjectCatalogStore.UnassignedProjectId},null,()=>saved=CommitSettingsNow(settings=>settings.AgentWorkspace=path))){
                        ShowWorkDirectoryBusy();return;
                    }
                }
                if(!saved)return;
                foreach(var workspace in Workspaces.OpenWorkspaces.Where(item=>item.ProjectId==ProjectCatalogStore.UnassignedProjectId))workspace.EffectiveSettings();
                NotifyProjectsChanged();RefreshChatAppearance();
            } catch(Exception error){ShowProjectSaveError(error);}
        }

        void ShowWorkDirectoryBusy()
        {
            DialogUi.Alert(TextResources.Get("workDirectories.inUse"),()=>TextResources.Get("workDirectories.title"));
        }
    }
}

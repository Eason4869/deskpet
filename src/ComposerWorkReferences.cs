using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace Dafeiyu
{
    internal sealed class ComposerWorkReference
    {
        internal WorkToolReference Tool;
        internal string Title, Icon, Skill, PluginId, PluginGeneration, ActionId;
    }

    internal sealed partial class ConversationComposer
    {
        static FrameworkElement ReferenceIcon(string icon,System.Windows.Media.Brush brush,double size)
        {
            return icon=="mcp"||icon=="image"||icon=="book"||icon=="help"?
                ShellIcons.Image(icon,brush,size):
                UiIcons.Image(icon,brush);
        }

        void AddWorkReferenceItems()
        {
            if(conversationOnly||!(host is ChatWindow))return;
            var settings=WorkSettings;
            if(!settings.AgentEnabled)return;

            bool codex=CodexSelection()!=null;
            bool apiTools=!codex&&AgentCapabilityResolver.Resolve(settings,null).SupportsTools;
            if(codex||apiTools)
            {
                string skills=TextResources.Get("conversationComposer.buildSlashItems.group");
                try
                {
                    foreach(var skill in ReadComposerSkills(settings))
                        AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.Skill,Title=skill.Name,Skill=skill.Name,Icon="book"},
                            skill.Description,skills,"book");
                }
                catch(Exception error)
                {
                    if(!(error is IOException||error is UnauthorizedAccessException||error is ArgumentException||error is InvalidOperationException))throw;
                    LocalizedUi.Set(status,"Text",()=>TextResources.Format("conversationComposer.buildSlashItems.statusEMessage",error.Message));
                }
            }

            if(apiTools&&!settings.AgentPlanMode&&!String.IsNullOrWhiteSpace(settings.AgentWorkspace))
            {
                string plugins=TextResources.Get("plugins.tab");
                foreach(var plugin in pet.Plugins.List().Where(p=>p.Enabled&&p.Manifest!=null))
                    foreach(var action in (plugin.Manifest.DeskPet.actions??new PluginAction[0]).Where(a=>a.input=="request"))
                    {
                        var reference=new ComposerWorkReference{Title=action.title,Icon="mcp",PluginId=plugin.Id,
                            PluginGeneration=plugin.Generation,ActionId=action.id};
                        AddWorkReference(reference,String.IsNullOrWhiteSpace(action.description)?plugin.Name:action.description,plugins,"mcp");
                    }
            }

            string tools=TextResources.Get("blankPreviewPage.blankPreviewPage.text");
            if(ReferenceAvailable(WorkToolReference.PluginCreator,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.PluginCreator,Title=TextResources.Get("plugins.work.tool"),Icon="mcp"},
                    TextResources.Get("workReference.pluginHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.AskUser,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.AskUser,Title=TextResources.Get("workReference.ask"),Icon="help"},
                    TextResources.Get("workReference.askHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.FindFiles,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.FindFiles,Title=TextResources.Get("workReference.find"),Icon="search"},
                    TextResources.Get("workReference.findHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.ReadRepository,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.ReadRepository,Title=TextResources.Get("workReference.repository"),Icon="github"},
                    TextResources.Get("workReference.repositoryHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.BuildProject,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.BuildProject,Title=TextResources.Get("workReference.build"),Icon="terminal"},
                    TextResources.Get("workReference.buildHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.TestProject,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.TestProject,Title=TextResources.Get("workReference.test"),Icon="list"},
                    TextResources.Get("workReference.testHint"),tools,"settings");
            if(ReferenceAvailable(WorkToolReference.GenerateImage,settings,codex,apiTools))
                AddWorkReference(new ComposerWorkReference{Tool=WorkToolReference.GenerateImage,Title=TextResources.Get("imageWorkspacePage.imageWorkspacePage.text.alternativeK"),Icon="image"},
                    TextResources.Get("workReference.imageHint"),tools,"settings");
        }

        static IList<AgentSkillInfo> ReadComposerSkills(PetSettings settings)
        {
            var project=settings.AgentTrustProjectInstructions&&!String.IsNullOrWhiteSpace(settings.AgentWorkspace)?
                new[]{Path.Combine(settings.AgentWorkspace,".agents","skills"),settings.AgentSkillsDirectory}:new string[0];
            var managed=String.IsNullOrWhiteSpace(ManagedSkillLibrary.ActiveDirectory)?new AgentSkillInfo[0]:
                new ManagedSkillLibrary(ManagedSkillLibrary.ActiveDirectory).List().Where(skill=>skill.Enabled)
                    .Select(skill=>new AgentSkillInfo{Name=skill.Name,Description=skill.Description,Directory=skill.Directory}).ToArray();
            return new AgentSkills(project,managed).Catalog;
        }

        bool ReferenceAvailable(WorkToolReference tool,PetSettings settings,bool codex,bool apiTools)
        {
            if(!settings.AgentEnabled||conversationOnly)return false;
            if(tool==WorkToolReference.PluginCreator)return !settings.AgentPlanMode;
            if(!codex&&!apiTools)return false;
            if(tool==WorkToolReference.AskUser)return session.QuestionProvider!=null;
            if(tool==WorkToolReference.Skill)return true;
            if(String.IsNullOrWhiteSpace(settings.AgentWorkspace))return false;
            if(tool==WorkToolReference.FindFiles||tool==WorkToolReference.ReadRepository)return true;
            if(settings.AgentPlanMode)return false;
            if(tool==WorkToolReference.BuildProject||tool==WorkToolReference.TestProject)return session.ApprovalProvider!=null;
            if(tool==WorkToolReference.GenerateImage)
            {
                var provider=settings.SelectedImageProvider();
                return !codex&&session.ImageTasks!=null&&session.ImageStore!=null&&provider!=null&&provider.Connection!=null&&
                    !String.IsNullOrWhiteSpace(provider.Connection.BaseUrl)&&!String.IsNullOrWhiteSpace(provider.Connection.Model);
            }
            return false;
        }

        void AddWorkReference(ComposerWorkReference reference,string hint,string group,string groupIcon)
        {
            triggerItems.Add(new TriggerItem{Title=reference.Title,Hint=hint,Icon=reference.Icon,Group=group,GroupIcon=groupIcon,
                Action=()=>{
                    if(session.IsPluginAuthoring&&reference.Tool!=WorkToolReference.PluginCreator)RemovePluginAuthoringReference();
                    session.DraftWorkReference=reference;
                    input.SetInlinePrefix(reference.Title,reference.Icon);
                    input.Focus();
                }});
        }

        PluginActionRequest PrepareWorkReference(ComposerWorkReference reference, string text)
        {
            var settings=WorkSettings;
            bool codex=CodexSelection()!=null;
            bool apiTools=!codex&&AgentCapabilityResolver.Resolve(settings,null).SupportsTools;
            if(reference.PluginId!=null)
            {
                if(!settings.AgentEnabled||settings.AgentPlanMode||!apiTools||conversationOnly)
                    throw new InvalidOperationException(TextResources.Get("workReference.unavailable"));
                var pluginRequest=PluginActionRuntime.Prepare(pet.Plugins,reference.PluginId,reference.ActionId,session.ImageConversationId,
                    settings.AgentWorkspace,text);
                if(pluginRequest.Generation!=reference.PluginGeneration)
                    throw new InvalidOperationException(TextResources.Get("workReference.unavailable"));
                return pluginRequest;
            }
            if(!ReferenceAvailable(reference.Tool,settings,codex,apiTools)||
                reference.Tool==WorkToolReference.Skill&&!ReadComposerSkills(settings).Any(skill=>skill.Name==reference.Skill))
                throw new InvalidOperationException(TextResources.Get("workReference.unavailable"));
            return null;
        }
    }
}

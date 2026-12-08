using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dafeiyu
{
    public sealed partial class ProjectCatalogStore
    {
        static readonly FieldInfo[] configurationFields=("Name Workspace Goal GitHubRepositoryLink FullAccess BackupFiles PlanMode ApprovalMode SandboxEnabled SandboxReadDirectories TrustProjectInstructions GlobalInstructions SkillsDirectory TerminalPolicy CommandTimeoutSeconds BackgroundJobTimeoutSeconds ContextTokenLimit").Split(' ').Select(name=>typeof(ProjectDefinition).GetField(name)).ToArray();
        static readonly object configurationGate=new object();
        static readonly Dictionary<string,List<ProjectConfigurationPublication>> configurationPublications=new Dictionary<string,List<ProjectConfigurationPublication>>(Path.DirectorySeparatorChar=='\\'?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal);
        internal Action BeforeConfigurationWrite=null,BeforeConfigurationCommit=null,BeforeConfigurationPublication=null;

        // Publish the primary and additional paths as one ordered value. A stale
        // host cannot replace just the primary out of a newer directory list.
        static object ConfigurationValue(ProjectDefinition project,FieldInfo field)
        {return field.Name=="Workspace"?(object)WorkDirectories(project).ToArray():field.GetValue(project);}

        static bool SameConfigurationValue(object first,object second)
        {
            var directories=first as string[];
            return directories==null?Object.Equals(first,second):directories.SequenceEqual((string[])second,WorkDirectoryComparer);
        }

        static void SetConfigurationValue(ProjectDefinition project,FieldInfo field,object value)
        {
            if(field.Name=="Workspace")PublishWorkDirectories(project,(string[])value);
            else field.SetValue(project,value);
        }

        internal sealed class ConfigurationChange
        {internal FieldInfo Field;internal object Original,Current;}
        internal sealed class ProjectConfigurationPublication:IDisposable
        {
            readonly string path;internal readonly string ProjectId;internal readonly ConfigurationChange[] Changes;
            bool removed,disposed;
            internal ProjectConfigurationPublication(string path,string id,ConfigurationChange[] changes){this.path=path;ProjectId=id;Changes=changes;}
            internal void Merge(ProjectCatalog candidate)
            {
                var project=candidate.Projects.FirstOrDefault(p=>p.Id==ProjectId);if(project==null)return;
                foreach(var change in Changes)
                    if(SameConfigurationValue(ConfigurationValue(project,change.Field),change.Original))SetConfigurationValue(project,change.Field,change.Current);
            }
            internal void Observe(ProjectCatalog committed)
            {
                var project=committed.Projects.FirstOrDefault(p=>p.Id==ProjectId);removed=project==null;
                if(project!=null)foreach(var change in Changes)change.Current=ConfigurationValue(project,change.Field);
            }
            internal void Publish(ProjectDefinition target)
            {
                lock(configurationGate){if(disposed)throw new ObjectDisposedException("ProjectConfigurationPublication");if(target.Id!=ProjectId)throw new ArgumentException("Project identity changed.");if(!removed)foreach(var change in Changes)SetConfigurationValue(target,change.Field,change.Current);}
            }
            public void Dispose()
            {
                lock(configurationGate){if(disposed)return;disposed=true;List<ProjectConfigurationPublication> list;if(configurationPublications.TryGetValue(path,out list)){list.Remove(this);if(list.Count==0)configurationPublications.Remove(path);}}
            }
        }
        internal static ProjectDefinition ConfigurationSnapshot(ProjectDefinition source)
        {var result=new ProjectDefinition{Id=source.Id};foreach(var field in configurationFields)SetConfigurationValue(result,field,ConfigurationValue(source,field));return result;}
        // Only detached configuration intent crosses the worker boundary. Never queue
        // a whole catalog captured before concurrent chats/renames/sidebar edits.
        internal Task<ProjectConfigurationPublication> SaveProjectConfigurationAsync(ProjectDefinition original,ProjectDefinition edited)
        {
            return SaveProjectConfigurationAsync(original,edited,null,CancellationToken.None);
        }

        internal Task<ProjectConfigurationPublication> SaveProjectRepositoryLinkAsync(ProjectDefinition original,
            string conversationId,string repository,CancellationToken cancel)
        {
            repository=WorkSummaryRepository.Normalize(repository);
            if(repository.Length==0)throw new ArgumentException(TextResources.Get("gitHubUpdates.repository.text"));
            var edited=ConfigurationSnapshot(original);
            edited.GitHubRepositoryLink=repository;
            return SaveProjectConfigurationAsync(original,edited,current=>{
                bool ownsConversation=current.Conversations.Any(conversation=>conversation.Id==conversationId &&
                    (String.IsNullOrEmpty(conversation.Mode)||conversation.Mode=="work"));
                if(current.Archived || !ownsConversation || (!String.IsNullOrWhiteSpace(current.GitHubRepositoryLink) &&
                    !String.Equals(WorkSummaryRepository.Normalize(current.GitHubRepositoryLink),repository,StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException(TextResources.Get("workSummary.gitHub.changed"));
            },cancel);
        }

        Task<ProjectConfigurationPublication> SaveProjectConfigurationAsync(ProjectDefinition original,ProjectDefinition edited,
            Action<ProjectDefinition> validate,CancellationToken cancel)
        {
            if(original==null||edited==null||original.Id!=edited.Id)throw new ArgumentException("Project identity changed.");
            var changes=configurationFields.Select(field=>new ConfigurationChange{Field=field,Original=ConfigurationValue(original,field),Current=ConfigurationValue(edited,field)})
                .Where(change=>!SameConfigurationValue(change.Original,change.Current)).ToArray();
            var publication=new ProjectConfigurationPublication(path,original.Id,changes);
            return Task.Run(delegate{
                cancel.ThrowIfCancellationRequested();
                if(BeforeConfigurationWrite!=null)BeforeConfigurationWrite();
                string temporary=path+".configuration-"+Guid.NewGuid().ToString("N")+".tmp";bool committed=false;
                try{
                    lock(gate){
                        if(readFailed)throw new IOException(TextResources.Get("projectCatalog.save.text"));
                        using(var writeLease=new FileStream(path+".write.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                            lock(configurationGate){List<ProjectConfigurationPublication> active;if(configurationPublications.TryGetValue(path,out active)&&active.Any(p=>p.ProjectId==publication.ProjectId))throw new IOException(TextResources.Get("dataMaintenance.busy"));}
                            ProjectCatalog latest;
                            try{using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))latest=(ProjectCatalog)new DataContractJsonSerializer(typeof(ProjectCatalog)).ReadObject(stream);NormalizeDefaults(latest);Validate(latest);}
                            catch{readFailed=true;throw;}
                            var project=latest.Projects.FirstOrDefault(p=>p.Id==publication.ProjectId);if(project==null)throw new InvalidOperationException("Project no longer exists.");
                            cancel.ThrowIfCancellationRequested();
                            if(validate!=null)validate(project);
                            foreach(var change in changes)SetConfigurationValue(project,change.Field,change.Current);
                            NormalizeDefaults(latest);Validate(latest);if(BeforeSave!=null)BeforeSave(latest);
                            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){new DataContractJsonSerializer(typeof(ProjectCatalog)).WriteObject(stream,latest);stream.Flush(true);}
                            if(BeforeConfigurationCommit!=null)BeforeConfigurationCommit();
                            cancel.ThrowIfCancellationRequested();
                            AtomicFile.Commit(temporary,path);
                            lock(configurationGate){List<ProjectConfigurationPublication> list;if(!configurationPublications.TryGetValue(path,out list))configurationPublications[path]=list=new List<ProjectConfigurationPublication>();publication.Observe(latest);list.Add(publication);}
                            committed=true;if(AfterSave!=null)AfterSave(latest);
                        }
                    }
                    if(BeforeConfigurationPublication!=null)BeforeConfigurationPublication();return publication;
                }catch{publication.Dispose();throw;}
                finally{if(!committed&&File.Exists(temporary))File.Delete(temporary);}
            });
        }
        internal static void PreserveImageDescriptionOverrides(ProjectCatalog current,ProjectCatalog candidate)
        {
            candidate.LegacyImageDescriptionOverrides=current.LegacyImageDescriptionOverrides.ToDictionary(pair=>pair.Key,pair=>pair.Value.Copy());
            var existing=AllConversations(current).ToDictionary(conversation=>conversation.Id);
            foreach(var conversation in AllConversations(candidate)){ConversationDefinition saved;if(existing.TryGetValue(conversation.Id,out saved))conversation.ImageDescriptionOverride=saved.ImageDescriptionOverride==null?null:saved.ImageDescriptionOverride.Copy();}
        }
        internal static void PreserveConversationWorkOptions(ProjectCatalog current,ProjectCatalog candidate)
        {
            var existing=AllConversations(current).ToDictionary(conversation=>conversation.Id);
            foreach(var conversation in AllConversations(candidate))
            {
                ConversationDefinition saved;
                if(existing.TryGetValue(conversation.Id,out saved))conversation.WorkOptions=saved.WorkOptions;
            }
        }

        internal void SaveConversationWorkOptions(string conversationId,ConversationWorkOptions value)
        {
            SaveSelectionChanges(latest=>
            {
                var target=AllConversations(latest).SingleOrDefault(conversation=>conversation.Id==conversationId);
                if(target==null||(!String.IsNullOrEmpty(target.Mode)&&target.Mode!="work")||latest.QuickConversations.Contains(target))
                    throw new InvalidOperationException(TextResources.Get("petWindow.prepareConversationSubmission.text"));
                target.WorkOptions=value;
            });
        }

        // Change only selection fields while holding the same writer lease as catalog saves.
        public void SaveImageDescriptionOverride(string personaId,string conversationId,ImageDescriptionOverride value)
        {
            if(String.IsNullOrEmpty(personaId)==String.IsNullOrEmpty(conversationId))throw new ArgumentException("Specify exactly one selection owner.");
            var selection=value==null?null:value.Copy();if(selection!=null)selection.Normalize();
            SaveSelectionChanges(latest=>{
                if(!String.IsNullOrEmpty(personaId)){if(selection==null||selection.Mode=="inherit")latest.RemoveLegacyImageDescriptionOverride(personaId);else latest.LegacyImageDescriptionOverrides[personaId]=selection.Copy();}
                else{var target=AllConversations(latest).SingleOrDefault(c=>c.Id==conversationId);if(target==null)throw new InvalidOperationException("Conversation no longer exists.");target.ImageDescriptionOverride=selection==null||selection.Mode=="inherit"?null:selection.Copy();}
            });
        }
        public void ClearImageDescriptionOverrides(){SaveSelectionChanges(latest=>latest.ClearImageDescriptionOverrides());}
        void SaveSelectionChanges(Action<ProjectCatalog> change)
        {
            string temporary=path+".conversation-options-"+Guid.NewGuid().ToString("N")+".tmp";bool committed=false;
            try{lock(gate){if(readFailed)throw new IOException(TextResources.Get("projectCatalog.save.text"));Directory.CreateDirectory(Path.GetDirectoryName(path));
                using(var lease=new FileStream(path+".write.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                    ProjectCatalog latest;if(File.Exists(path)){using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))latest=(ProjectCatalog)new DataContractJsonSerializer(typeof(ProjectCatalog)).ReadObject(stream);}else latest=new ProjectCatalog();
                    NormalizeDefaults(latest);Validate(latest);MergeUnpublishedConfigurations(latest);if(BeforeSave!=null)BeforeSave(latest);change(latest);
                    Validate(latest);using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){new DataContractJsonSerializer(typeof(ProjectCatalog)).WriteObject(stream,latest);stream.Flush(true);}AtomicFile.Commit(temporary,path);committed=true;ObservePublishedConfigurations(latest);if(AfterSave!=null)AfterSave(latest);
                }}
            }finally{if(!committed&&File.Exists(temporary))File.Delete(temporary);}
        }
        void MergeUnpublishedConfigurations(ProjectCatalog candidate)
        {lock(configurationGate){List<ProjectConfigurationPublication> list;if(configurationPublications.TryGetValue(path,out list))foreach(var publication in list)publication.Merge(candidate);}}
        void ObservePublishedConfigurations(ProjectCatalog committed)
        {lock(configurationGate){List<ProjectConfigurationPublication> list;if(configurationPublications.TryGetValue(path,out list))foreach(var publication in list)publication.Observe(committed);}}
    }
}

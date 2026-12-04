using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
namespace Dafeiyu
{
    [DataContract]
    internal sealed class ConversationWorkOptions
    {
        internal const string PausedGoalMode="goal-paused";
        [DataMember(EmitDefaultValue=false)] internal string Mode {get;private set;}
        [DataMember(EmitDefaultValue=false)] internal string Goal {get;private set;}
        [DataMember(EmitDefaultValue=false)] internal string GoalRevision {get;private set;}
        [DataMember(EmitDefaultValue=false)] internal bool GoalPaused {get;private set;}

        internal ConversationWorkOptions(string mode,string goal,string goalRevision=null,bool goalPaused=false)
        {
            Mode=mode;
            Goal=goal;
            GoalRevision=goalRevision;
            GoalPaused=goalPaused;
            Normalize();
        }

        [OnDeserialized] void AfterDeserialize(StreamingContext context){Normalize();}

        void Normalize()
        {
            Goal=(Goal??"").Trim();
            if(Goal.Length>4000)Goal=Goal.Substring(0,Char.IsHighSurrogate(Goal[3999])?3999:4000);
            if(Mode==PausedGoalMode)GoalPaused=true;
            if(Goal.Length==0)GoalPaused=false;
            if(Mode!=null&&Mode!="plan"&&Mode!="goal")Mode="off";
        }

        internal ConversationWorkOptions WithMode(string mode)
        {
            return new ConversationWorkOptions(mode,Goal,GoalRevision,GoalPaused);
        }

        internal ConversationWorkOptions WithGoalPaused(bool paused)
        {
            return new ConversationWorkOptions(Mode,Goal,GoalRevision,paused);
        }

        internal ConversationWorkOptions WithGoal(string goal)
        {
            var next=new ConversationWorkOptions(Mode,goal,GoalRevision,GoalPaused);
            if(next.Goal!=Goal)next.GoalRevision=Guid.NewGuid().ToString("N");
            return next;
        }

        internal string Apply(PetSettings settings,bool allowWork)
        {
            string mode=allowWork?(Mode??(settings.AgentPlanMode?"plan":"off")):"off";
            if(mode=="goal"&&GoalPaused)mode="off";
            settings.AgentPlanMode=mode=="plan";
            settings.AgentGoal=mode=="goal"?Goal??"":"";
            return mode=="plan"||mode=="goal"?mode:"";
        }
    }

    [DataContract] public sealed class ConversationDefinition
    {
        [DataMember] public string Id="",Name=TextResources.Get("projectCatalog.id.name"),Status="idle";[DataMember] public bool NameEdited,Archived,HasUnreadCompletion,Pinned;
        [DataMember] public string Mode="work",PetId="";
        [DataMember(EmitDefaultValue=false)] internal volatile ConversationWorkOptions WorkOptions;
        [DataMember(EmitDefaultValue=false)] internal bool UseDeepSeekWeb;
        [DataMember(EmitDefaultValue=false)] public string Origin;
        [DataMember(EmitDefaultValue=false)] internal string UnassignedWorkspace;
        [DataMember(EmitDefaultValue=false)] public string WorkDirectory;
        [DataMember] public ImageDescriptionOverride ImageDescriptionOverride;
        [DataMember] public string SectionId="";
        [DataMember] public bool HasPermissionOverride,SandboxEnabled;[DataMember] public AgentApprovalMode ApprovalMode;
        [DataMember] public long CreatedUtcTicks,LastOpenedUtcTicks;
        public ConversationDefinition Copy(){var copy=(ConversationDefinition)MemberwiseClone();copy.ImageDescriptionOverride=ImageDescriptionOverride==null?null:ImageDescriptionOverride.Copy();return copy;}
    }
    [DataContract] public sealed class ProjectDefinition
    {
        [DataMember] public string Id="",Name="",Workspace="",Goal="",SectionId="projects";
        [DataMember(EmitDefaultValue=false)] public List<string> AdditionalWorkDirectories;
        [DataMember(EmitDefaultValue=false)] public string GitHubRepositoryLink;
        [DataMember] public bool IsQuickChatDefault,Pinned;
        [DataMember] public bool FullAccess=true,BackupFiles=true,PlanMode=false,CommandsEnabled=false;
        [DataMember] public string CommandRecipes="[]";
        [DataMember] public AgentTerminalPolicy TerminalPolicy;
        [DataMember] public AgentApprovalMode ApprovalMode=AgentApprovalMode.Auto;[DataMember] public bool SandboxEnabled=true;[DataMember] public string SandboxReadDirectories;
        [DataMember] public bool TrustProjectInstructions;
        [DataMember] public string GlobalInstructions="",SkillsDirectory="";
        [DataMember] public int CommandTimeoutSeconds=120,ContextTokenLimit=32768;
        [DataMember] public int BackgroundJobTimeoutSeconds=1800;
        [DataMember] public long LastOpenedUtcTicks;[DataMember] public bool Archived;
        [DataMember] public List<ConversationDefinition> Conversations=new List<ConversationDefinition>();
        [OnDeserializing] void BeforeDeserialize(StreamingContext context){ApprovalMode=AgentApprovalMode.Legacy;SandboxEnabled=false;BackgroundJobTimeoutSeconds=1800;}
        public ProjectDefinition Copy()
        {
            var copy=(ProjectDefinition)MemberwiseClone();
            copy.Conversations=(Conversations??new List<ConversationDefinition>()).Select(c=>c.Copy()).ToList();
            copy.AdditionalWorkDirectories=AdditionalWorkDirectories==null?null:new List<string>(AdditionalWorkDirectories);
            return copy;
        }
    }
    [DataContract] public sealed class SidebarSection
    {
        [DataMember] public string Mode="work";
        [DataMember] public string Id="",Name="";
        public SidebarSection Copy(){return (SidebarSection)MemberwiseClone();}
    }
    [DataContract] public sealed class ProjectCatalog
    {
        [DataMember] public Dictionary<string,ImageDescriptionOverride> LegacyImageDescriptionOverrides=new Dictionary<string,ImageDescriptionOverride>();
        public void RemoveLegacyImageDescriptionOverride(string personaId){if(LegacyImageDescriptionOverrides!=null)LegacyImageDescriptionOverrides.Remove(personaId??"");}
        public void ClearImageDescriptionOverrides()
        {
            if(LegacyImageDescriptionOverrides!=null)LegacyImageDescriptionOverrides.Clear();
            foreach(var conversation in (Projects??new List<ProjectDefinition>()).Where(p=>p!=null).SelectMany(p=>p.Conversations??new List<ConversationDefinition>()).Concat(UnassignedConversations??new List<ConversationDefinition>()).Concat(QuickConversations??new List<ConversationDefinition>()))if(conversation!=null)conversation.ImageDescriptionOverride=null;
        }
        Dictionary<string,bool> sidebarExpansion,sidebarSectionExpansion;
        internal Dictionary<string,bool> SidebarSectionExpansion {get{return sidebarSectionExpansion??(sidebarSectionExpansion=new Dictionary<string,bool>());}}
        internal Dictionary<string,bool> SidebarExpansion {get{return sidebarExpansion??(sidebarExpansion=new Dictionary<string,bool>());}}
        [DataMember] public int Version=1,OwnershipVersion=1;
        [DataMember] public bool LegacyRootImported;
        [DataMember] public string ActiveProjectId="";
        [DataMember] public List<ProjectDefinition> Projects=new List<ProjectDefinition>();
        [DataMember] public List<ConversationDefinition> UnassignedConversations=new List<ConversationDefinition>();
        [DataMember] public List<ConversationDefinition> QuickConversations=new List<ConversationDefinition>();
        [DataMember] public Dictionary<string,List<string>> SidebarConversationOrder=new Dictionary<string,List<string>>();
        [DataMember] public Dictionary<string,string> SidebarSectionLabels=new Dictionary<string,string>();
        [DataMember] public bool RecentIncludeProjects=true;
        [DataMember] public bool RecentShowProjectConversations;
        [DataMember] public List<SidebarSection> Sections=new List<SidebarSection>{new SidebarSection{Id="projects",Name=TextResources.Get("projectCatalog.sections.name")}};
        public ProjectCatalog Copy(){var copy=new ProjectCatalog{Version=Version,OwnershipVersion=OwnershipVersion,LegacyRootImported=LegacyRootImported,ActiveProjectId=ActiveProjectId,RecentIncludeProjects=RecentIncludeProjects,RecentShowProjectConversations=RecentShowProjectConversations};copy.LegacyImageDescriptionOverrides=(LegacyImageDescriptionOverrides??new Dictionary<string,ImageDescriptionOverride>()).Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>p.Value.Copy());copy.Projects=(Projects??new List<ProjectDefinition>()).Select(p=>p.Copy()).ToList();copy.Sections=(Sections??new List<SidebarSection>()).Select(s=>s.Copy()).ToList();copy.UnassignedConversations=(UnassignedConversations??new List<ConversationDefinition>()).Select(c=>c.Copy()).ToList();copy.QuickConversations=(QuickConversations??new List<ConversationDefinition>()).Select(c=>c.Copy()).ToList();copy.SidebarConversationOrder=(SidebarConversationOrder??new Dictionary<string,List<string>>()).ToDictionary(x=>x.Key,x=>new List<string>(x.Value??new List<string>()));copy.SidebarSectionLabels=new Dictionary<string,string>(SidebarSectionLabels??new Dictionary<string,string>());return copy;}
    }
    public sealed partial class ProjectCatalogStore
    {
        public const string UnassignedProjectId="unassigned",QuickProjectId="quick",DefaultChatSectionId="default_chat";
        static readonly StringComparer WorkDirectoryComparer=Path.DirectorySeparatorChar=='\\'?StringComparer.OrdinalIgnoreCase:StringComparer.Ordinal;

        public static IList<string> WorkDirectories(ProjectDefinition project)
        {
            if(project==null)throw new ArgumentNullException("project");
            // Older builds trimmed the trailing separator of a Windows volume root.
            string primary=project.Workspace;
            if(Path.DirectorySeparatorChar=='\\'&&primary!=null&&primary.Length==2&&Char.IsLetter(primary[0])&&primary[1]==':')primary+="\\";
            return new[]{primary}.Concat(project.AdditionalWorkDirectories??Enumerable.Empty<string>())
                .Where(directory=>!String.IsNullOrWhiteSpace(directory)).Select(NormalizeWorkDirectory)
                .Distinct(WorkDirectoryComparer).ToList().AsReadOnly();
        }

        public static void SetWorkDirectories(ProjectDefinition project,IEnumerable<string> directories)
        {
            if(project==null)throw new ArgumentNullException("project");
            if(directories==null)throw new ArgumentNullException("directories");
            var roots=directories.Select(directory=>ValidateSelectedWorkDirectory(directory,!project.FullAccess))
                .Distinct(WorkDirectoryComparer).ToArray();
            if(roots.Length==0)throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text.alternativeA"));
            PublishWorkDirectories(project,roots);
        }

        static void PublishWorkDirectories(ProjectDefinition project,IList<string> directories)
        {
            project.Workspace=directories.Count==0?"":directories[0];
            project.AdditionalWorkDirectories=directories.Count<=1?null:directories.Skip(1).ToList();
        }

        public static void SetConversationWorkDirectory(ProjectDefinition project,ConversationDefinition conversation,string directory)
        {
            if(project==null)throw new ArgumentNullException("project");
            if(conversation==null)throw new ArgumentNullException("conversation");
            if(project.Id==QuickProjectId||(!String.IsNullOrEmpty(conversation.Mode)&&conversation.Mode!="work"))
                throw new InvalidOperationException(TextResources.Get("agent.work.notAvailable"));
            conversation.WorkDirectory=String.IsNullOrWhiteSpace(directory)?null:ValidateSelectedWorkDirectory(directory,!project.FullAccess);
            if(project.Id==UnassignedProjectId)conversation.UnassignedWorkspace=null;
        }

        static string ValidateSelectedWorkDirectory(string directory,bool restrictToRoot)
        {
            string full=NormalizeWorkDirectory(directory);
            if(!Directory.Exists(full)||(restrictToRoot&&WorkDirectoryComparer.Equals(full,Path.GetPathRoot(full))))
                throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text.alternativeA"));
            AgentInstructions.RejectLinks(full);
            if(Environment.OSVersion.Platform==PlatformID.Win32NT)
                using(var workspace=new AgentWorkspace(full,restrictToRoot)){return workspace.Root;}
            return full;
        }

        static string NormalizeWorkDirectory(string directory)
        {
            string root=String.IsNullOrWhiteSpace(directory)?null:Path.GetPathRoot(directory);
            if(String.IsNullOrEmpty(root)||(Path.DirectorySeparatorChar=='\\'&&(root.Length<3||root.EndsWith(":",StringComparison.Ordinal))))
                throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text.alternativeA"));
            string full=Path.GetFullPath(directory);
            string volume=Path.GetPathRoot(full);
            string trimmed=full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            return WorkDirectoryComparer.Equals(trimmed,volume.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar))?volume:trimmed;
        }

        internal static bool SameWorkDirectory(string first,string second)
        {
            if(String.IsNullOrWhiteSpace(first)||String.IsNullOrWhiteSpace(second))return false;
            try{return WorkDirectoryComparer.Equals(NormalizeWorkDirectory(first),NormalizeWorkDirectory(second));}
            catch(ArgumentException){return false;}
            catch(NotSupportedException){return false;}
            catch(PathTooLongException){return false;}
        }

        public static ProjectDefinition QuickProject(ProjectCatalog catalog,PetSettings settings=null){var result=UnassignedProject(catalog,settings);result.Id=QuickProjectId;result.Name=TextResources.Get("projectCatalog.quickProject.resultName");result.Conversations=catalog.QuickConversations;return result;}
        public static ProjectDefinition UnassignedProject(ProjectCatalog catalog,PetSettings settings=null)
        {
            return new ProjectDefinition{Id=UnassignedProjectId,Name=TextResources.Get("projectCatalog.unassignedProject.name"),Workspace=settings==null?AppDomain.CurrentDomain.BaseDirectory:settings.AgentWorkspace,FullAccess=settings!=null&&settings.AgentFullAccess,BackupFiles=settings==null||settings.AgentBackupFiles,PlanMode=settings!=null&&settings.AgentPlanMode,Goal=settings==null?"":settings.AgentGoal,TerminalPolicy=settings==null?AgentTerminalPolicy.Disabled:settings.AgentTerminalPolicy,ApprovalMode=settings==null?AgentApprovalMode.Legacy:settings.AgentApprovalMode,SandboxEnabled=settings!=null&&settings.AgentSandboxEnabled,SandboxReadDirectories=settings==null?"":settings.AgentSandboxReadDirectories,TrustProjectInstructions=settings!=null&&settings.AgentTrustProjectInstructions,GlobalInstructions=settings==null?"":settings.AgentGlobalInstructions,SkillsDirectory=settings==null?"":settings.AgentSkillsDirectory,CommandTimeoutSeconds=settings==null?120:settings.AgentCommandTimeoutSeconds,BackgroundJobTimeoutSeconds=settings==null?1800:settings.AgentBackgroundJobTimeoutSeconds,ContextTokenLimit=settings==null?32768:settings.AgentContextTokenLimit,Conversations=catalog.UnassignedConversations};
        }
        public static ProjectDefinition FindProject(ProjectCatalog catalog,string id,PetSettings settings=null){return id==QuickProjectId?QuickProject(catalog,settings):id==UnassignedProjectId?UnassignedProject(catalog,settings):catalog.Projects.SingleOrDefault(p=>p.Id==id);}
        readonly string path;readonly object gate=new object();bool readFailed;
        internal void PreserveAfterReadFailure(){lock(gate)readFailed=true;}
        public ProjectCatalogStore(string filePath){path=Path.GetFullPath(filePath);}
        public ProjectCatalog Load()
        {
            lock(gate)
            {
                try{if(!File.Exists(path)){readFailed=false;return new ProjectCatalog();}
                ProjectCatalog catalog;using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))catalog=(ProjectCatalog)new DataContractJsonSerializer(typeof(ProjectCatalog)).ReadObject(stream);
                NormalizeDefaults(catalog);Validate(catalog);RestoreRelocatedUnassignedWorkspaces(catalog);foreach(var conversation in catalog.Projects.SelectMany(p=>p.Conversations).Concat(catalog.UnassignedConversations).Concat(catalog.QuickConversations))if(conversation.Status=="running")conversation.Status="idle";readFailed=false;return catalog;}catch{readFailed=true;throw;}
            }
        }
        static void RestoreRelocatedUnassignedWorkspaces(ProjectCatalog catalog)
        {
            var assignedPaths=catalog.UnassignedConversations.Select(c=>c.UnassignedWorkspace)
                .Concat(catalog.Projects.SelectMany(WorkDirectories)).Concat(AllConversations(catalog).Select(c=>c.WorkDirectory));
            var assigned=new HashSet<string>(assignedPaths.Where(p=>!String.IsNullOrEmpty(p)).Select(p=>p.TrimEnd('\\','/')),WorkDirectoryComparer);
            var candidates=catalog.UnassignedConversations
                .Where(c=>c.Mode=="work"&&String.IsNullOrEmpty(c.WorkDirectory)&&!String.IsNullOrEmpty(c.UnassignedWorkspace))
                .Select(c=>new{Conversation=c,Path=ConversationWorkspace.RelocatedDefaultWorkspace(c.UnassignedWorkspace,allocatedConversation:true)})
                .Where(item=>item.Path!=item.Conversation.UnassignedWorkspace&&!assigned.Contains(item.Path))
                .GroupBy(item=>item.Path,WorkDirectoryComparer);
            // Multiple previous bindings can lead to the same directory after a move.
            // Recover only when the directory belongs to one eligible conversation.
            foreach(var group in candidates)
                if(group.Count()==1)group.Single().Conversation.UnassignedWorkspace=group.Key;
        }
        internal Action<ProjectCatalog> BeforeSave,AfterSave;
        internal static string WorkBindingSignature(ProjectCatalog catalog)
        {
            var parts=new List<string>();
            parts.Add(catalog.Projects.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach(var project in catalog.Projects.OrderBy(p=>p.Id,StringComparer.Ordinal))
            {
                parts.Add(project.Id);
                var directories=WorkDirectories(project);
                parts.Add(directories.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                parts.AddRange(directories);
                parts.Add(project.Conversations.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
                foreach(var conversation in project.Conversations.OrderBy(c=>c.Id,StringComparer.Ordinal)){
                    parts.Add(conversation.Id);parts.Add(conversation.Mode);parts.Add(conversation.WorkDirectory);
                }
            }
            foreach(var conversation in catalog.UnassignedConversations.Where(c=>c.Mode=="work"||String.IsNullOrEmpty(c.Mode)).OrderBy(c=>c.Id,StringComparer.Ordinal)){
                parts.Add(conversation.Id);parts.Add(conversation.UnassignedWorkspace);parts.Add(conversation.WorkDirectory);
            }
            parts.Add(catalog.OwnershipVersion.ToString());parts.Add(catalog.LegacyRootImported.ToString());
            // Length-prefix each field so untrusted names cannot collide with separators.
            return String.Concat(parts.Select(value=>(value??"").Length+":"+(value??"")));
        }
        public void Save(ProjectCatalog catalog)
        {
            if(catalog==null)throw new ArgumentNullException("catalog");NormalizeDefaults(catalog);Validate(catalog);var copy=catalog.Copy();string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            lock(gate)
            {
                if(readFailed)throw new IOException(TextResources.Get("projectCatalog.save.text"));Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Do not wait on another UI host. Recheck its binding snapshot while
                // holding the same short writer lease used through atomic replace.
                using(var writeLease=new FileStream(path+".write.lock",FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                {
                    MergeUnpublishedConfigurations(copy);Validate(copy);
                    if(BeforeSave!=null)BeforeSave(copy);
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){new DataContractJsonSerializer(typeof(ProjectCatalog)).WriteObject(stream,copy);}
                    AtomicFile.Commit(temp,path);ObservePublishedConfigurations(copy);if(AfterSave!=null)AfterSave(copy);
                }
            }
        }

        public static ProjectDefinition CreateProject(ProjectCatalog catalog,string name,string workspace,string sectionId="projects")
        {
            if(catalog==null)throw new ArgumentNullException("catalog");name=(name??"").Trim();if(name.Length<1 || name.Length>80)throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text"));
            if(String.IsNullOrWhiteSpace(workspace) || !Path.IsPathRooted(workspace) || !Directory.Exists(workspace))throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text.alternativeA"));
            NormalizeDefaults(catalog);if(!catalog.Sections.Any(s=>s.Id==sectionId&&s.Mode=="work"))throw new ArgumentException(TextResources.Get("projectCatalog.createProject.text.alternativeB"));
            var project=new ProjectDefinition{Id=Guid.NewGuid().ToString("N"),Name=name,SectionId=sectionId,Workspace=Path.GetFullPath(workspace).TrimEnd('\\','/'),LastOpenedUtcTicks=DateTime.UtcNow.Ticks};
            project.Conversations.Add(new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name=TextResources.Get("projectCatalog.createProject.name"),Status="active",CreatedUtcTicks=DateTime.UtcNow.Ticks,LastOpenedUtcTicks=DateTime.UtcNow.Ticks});
            catalog.Projects.Add(project);catalog.ActiveProjectId=project.Id;Validate(catalog);return project;
        }
        public static ConversationDefinition CreateConversation(ProjectCatalog catalog,string projectId,string name)
        {
            var project=catalog==null?null:FindProject(catalog,projectId);if(project==null)throw new ArgumentException(TextResources.Get("projectCatalog.createConversation.text"));
            name=String.IsNullOrWhiteSpace(name)?TextResources.Get("projectCatalog.createConversation.nameStringIsNullOrWhiteSpace"):name.Trim();if(name.Length>80)throw new ArgumentException(TextResources.Get("projectCatalog.createConversation.text.alternativeA"));
            var conversation=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name=name,CreatedUtcTicks=DateTime.UtcNow.Ticks,LastOpenedUtcTicks=DateTime.UtcNow.Ticks};
            if(projectId==QuickProjectId)conversation.Mode="quick";project.Conversations.Add(conversation);project.LastOpenedUtcTicks=conversation.LastOpenedUtcTicks;catalog.ActiveProjectId=project.Id==QuickProjectId||project.Id==UnassignedProjectId?"":project.Id;return conversation;
        }
        // Moves a conversation to another project. The conversation keeps its Id so
        // its history and queue stay attached; only the owning project changes.
        public static ConversationDefinition MoveConversation(ProjectCatalog catalog,string fromProjectId,string toProjectId,string conversationId)
        {
            if(catalog==null)throw new ArgumentNullException("catalog");
            var projects=catalog.Projects??new List<ProjectDefinition>();
            var from=FindProject(catalog,fromProjectId);var to=FindProject(catalog,toProjectId);
            if(from==null || to==null)throw new ArgumentException(TextResources.Get("projectCatalog.moveConversation.text"));
            if(ReferenceEquals(from,to))throw new ArgumentException(TextResources.Get("projectCatalog.moveConversation.text.alternativeA"));
            var conversation=(from.Conversations??new List<ConversationDefinition>()).SingleOrDefault(c=>c.Id==conversationId);
            if(conversation==null)throw new ArgumentException(TextResources.Get("projectCatalog.moveConversation.text.alternativeB"));
            if((to.Conversations??new List<ConversationDefinition>()).Any(c=>c.Id==conversationId))throw new ArgumentException(TextResources.Get("projectCatalog.moveConversation.text.alternativeC"));
            if(conversation.Mode!="work" && to.Id!=QuickProjectId)throw new InvalidOperationException(TextResources.Get("projectCatalog.moveConversation.text.alternativeD"));if(conversation.Mode=="work" && to.Id==QuickProjectId)throw new InvalidOperationException(TextResources.Get("projectCatalog.moveConversation.text.alternativeE"));
            from.Conversations.Remove(conversation);
            if(to.Conversations==null)to.Conversations=new List<ConversationDefinition>();
            conversation.LastOpenedUtcTicks=DateTime.UtcNow.Ticks;
            to.Conversations.Add(conversation);to.LastOpenedUtcTicks=conversation.LastOpenedUtcTicks;
            catalog.ActiveProjectId=to.Id==UnassignedProjectId||to.Id==QuickProjectId?"":to.Id;Validate(catalog);return conversation;
        }
        public static ProjectCatalog MigrateLegacy(PetSettings settings)
        {
            return new ProjectCatalog();
        }
        public static SidebarSection CreateSection(ProjectCatalog catalog,string name,string mode="work")
        {
            NormalizeDefaults(catalog);if(mode!="chat"&&mode!="work")throw new ArgumentException(TextResources.Get("projectCatalog.createSection.text"));name=SectionName(name);var section=new SidebarSection{Id=Guid.NewGuid().ToString("N"),Name=name,Mode=mode};catalog.Sections.Add(section);return section;
        }
        public static void RenameSection(ProjectCatalog catalog,string id,string name)
        {
            NormalizeDefaults(catalog);var section=catalog.Sections.SingleOrDefault(s=>s.Id==id);if(section==null)throw new ArgumentException(TextResources.Get("projectCatalog.renameSection.text"));section.Name=SectionName(name);
        }
        static string SectionName(string name){name=(name??"").Trim();if(name.Length<1 || name.Length>40)throw new ArgumentException(TextResources.Get("projectCatalog.sectionName.text"));return name;}
        public static ProjectDefinition EnsureQuickChatProject(ProjectCatalog catalog,PetSettings settings)
        {
            NormalizeDefaults(catalog);return QuickProject(catalog,settings);
        }
        internal static void NormalizeDefaults(ProjectCatalog catalog)
        {
            if(catalog==null || catalog.Projects==null)throw new SerializationException();
            foreach(var project in catalog.Projects){
                if(project==null)continue;
                project.BackgroundJobTimeoutSeconds=Math.Max(1,Math.Min(28800,project.BackgroundJobTimeoutSeconds));
                if(!String.IsNullOrWhiteSpace(project.Workspace))PublishWorkDirectories(project,WorkDirectories(project));
            }
            if(catalog.Sections==null){catalog.Sections=new List<SidebarSection>();catalog.RecentIncludeProjects=true;}
            if(catalog.UnassignedConversations==null)catalog.UnassignedConversations=new List<ConversationDefinition>();
            if(catalog.QuickConversations==null)catalog.QuickConversations=new List<ConversationDefinition>();
            if(catalog.SidebarConversationOrder==null)catalog.SidebarConversationOrder=new Dictionary<string,List<string>>();
            if(catalog.SidebarSectionLabels==null)catalog.SidebarSectionLabels=new Dictionary<string,string>();
            catalog.LegacyImageDescriptionOverrides=(catalog.LegacyImageDescriptionOverrides??new Dictionary<string,ImageDescriptionOverride>()).Where(p=>p.Value!=null).ToDictionary(p=>p.Key,p=>{var copy=p.Value.Copy();copy.Normalize();return copy;});
            foreach(var conversation in catalog.Projects.Where(p=>p!=null).SelectMany(p=>p.Conversations??new List<ConversationDefinition>()).Concat(catalog.UnassignedConversations).Concat(catalog.QuickConversations)){
                if(conversation==null)continue;
                if(conversation.ImageDescriptionOverride!=null)conversation.ImageDescriptionOverride.Normalize();
                conversation.WorkDirectory=String.IsNullOrWhiteSpace(conversation.WorkDirectory)?null:NormalizeWorkDirectory(conversation.WorkDirectory);
            }
            foreach(var section in catalog.Sections)if(section!=null&&String.IsNullOrEmpty(section.Mode))section.Mode="work";
            if(!catalog.Sections.Any(s=>s!=null&&s.Id==DefaultChatSectionId))catalog.Sections.Add(new SidebarSection{Id=DefaultChatSectionId,Name=TextResources.Get("projectCatalog.normalizeDefaults.name"),Mode="chat"});
            // Full-window chats were previously stored beside quick-window chats.
            // Stable IDs keep history and queue files in their original locations.
            foreach(var chat in catalog.QuickConversations.Where(c=>c!=null&&c.Mode=="chat").ToArray()){catalog.QuickConversations.Remove(chat);if(!catalog.UnassignedConversations.Any(c=>c.Id==chat.Id))catalog.UnassignedConversations.Add(chat);}
            foreach(var chat in catalog.UnassignedConversations.Where(c=>c!=null&&c.Mode=="chat"))if(!catalog.Sections.Any(s=>s!=null&&s.Mode=="chat"&&s.Id==chat.SectionId))chat.SectionId=DefaultChatSectionId;
            catalog.Sections.RemoveAll(section=>section!=null&&section.Id=="chat");if(!catalog.Sections.Any(section=>section!=null&&section.Id=="projects"))catalog.Sections.Insert(0,new SidebarSection{Id="projects",Name=TextResources.Get("projectCatalog.normalizeDefaults.name.alternativeA")});
            foreach(var project in catalog.Projects.ToArray())if(project!=null){if(project.IsQuickChatDefault){foreach(var conversation in project.Conversations??new List<ConversationDefinition>()){if(!catalog.QuickConversations.Any(c=>c.Id==conversation.Id)){conversation.Mode="legacy-quick";catalog.QuickConversations.Add(conversation);}}catalog.Projects.Remove(project);if(catalog.ActiveProjectId==project.Id)catalog.ActiveProjectId="";}else if(!catalog.Sections.Any(s=>s!=null&&s.Id==project.SectionId&&s.Mode=="work"))project.SectionId="projects";}
        }        static void Validate(ProjectCatalog catalog)
        {
            if(catalog==null || catalog.Version!=1 || catalog.Projects==null)throw new SerializationException();
            if(catalog.Sections==null || catalog.Sections.Any(s=>s==null || String.IsNullOrWhiteSpace(s.Id) || String.IsNullOrWhiteSpace(s.Name) || s.Name.Length>40) || catalog.Sections.Select(s=>s.Id).Distinct(StringComparer.Ordinal).Count()!=catalog.Sections.Count)throw new SerializationException();
            var ids=new HashSet<string>(StringComparer.Ordinal);var conversationIds=new HashSet<string>(StringComparer.Ordinal);
            foreach(var project in catalog.Projects)
            {
                if(project==null || String.IsNullOrWhiteSpace(project.Id) || !ids.Add(project.Id) || String.IsNullOrWhiteSpace(project.Name) || project.Name.Length>80 || String.IsNullOrWhiteSpace(project.Workspace) || !Path.IsPathRooted(project.Workspace))throw new SerializationException();
                if(project.Conversations==null || !catalog.Sections.Any(s=>s.Id==project.SectionId&&s.Mode=="work"))throw new SerializationException();
                foreach(var chat in project.Conversations)ValidateConversation(chat,conversationIds);
            }
            if(catalog.UnassignedConversations==null)throw new SerializationException();foreach(var chat in catalog.UnassignedConversations)ValidateConversation(chat,conversationIds);foreach(var chat in catalog.QuickConversations)ValidateConversation(chat,conversationIds);
            if(!String.IsNullOrEmpty(catalog.ActiveProjectId) && !catalog.Projects.Any(p=>p.Id==catalog.ActiveProjectId))throw new SerializationException();
        }
        static void ValidateConversation(ConversationDefinition chat,HashSet<string> ids){if(chat==null || String.IsNullOrWhiteSpace(chat.Id) || !ids.Add(chat.Id) || String.IsNullOrWhiteSpace(chat.Name) || chat.Name.Length>80)throw new SerializationException();}
    }
}

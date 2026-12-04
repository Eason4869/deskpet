using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace Dafeiyu
{
    public sealed class ConversationWorkspace : IDisposable
    {
        internal const string DeepSeekWebTopicFileName = "deepseek-web-topic.json";
        Func<bool> saveHistory;Func<PetSettings> settings;ProjectDefinition project;bool disposed;volatile bool persistenceAdmitted=true;
        internal void AdmitPersistence(){persistenceAdmitted=true;}
        internal bool PersistenceAdmitted {get{return persistenceAdmitted;}}
        public string Id {get;private set;}
        public string ProjectId {get;private set;}
        public string Name {get;private set;}public string ProjectWorkspace {get;private set;}
        public string DataDirectory {get;private set;}
        public ConversationSession Session {get;private set;}public AgentSessionModel KernelSession {get{return Session.KernelSession;}}
        internal ProjectDefinition Project {get{return project;}}
        internal bool UiObserved;
        internal bool IsDisposed {get{return disposed;}}
        internal bool IsDraft;internal Action DraftProjectChanged;internal string DraftOwner;internal ConversationDefinition Definition;
        internal bool UsesDeepSeekWeb { get { return Definition.UseDeepSeekWeb; } }
        static readonly ConversationWorkOptions InheritedWorkOptions=new ConversationWorkOptions(null,"");
        ComposerDraftStore draftWorkStore;
        string draftWorkScope;

        internal void BindDraftWorkOptions(ComposerDraftStore store,string role,Func<string,bool> isPromoted)
        {
            if(Definition.Mode!="work"||ProjectId==ProjectCatalogStore.QuickProjectId)return;
            draftWorkStore=store;
            draftWorkScope=ComposerDraftStore.Scope(role,"work-options",ProjectId,Definition.SectionId);
            Definition.WorkOptions=null;
            string saved=store.Get(draftWorkScope);
            if(String.IsNullOrEmpty(saved))return;
            try
            {
                var value=new JavaScriptSerializer().Deserialize<Dictionary<string,string>>(saved);
                string owner,mode,goal,revision,pausedText;
                if(value==null||!value.TryGetValue("owner",out owner)||!value.TryGetValue("mode",out mode)||!value.TryGetValue("goal",out goal))return;
                value.TryGetValue("goalRevision",out revision);
                value.TryGetValue("goalPaused",out pausedText);
                bool paused;
                Boolean.TryParse(pausedText,out paused);
                if(isPromoted==null||!isPromoted(owner))Definition.WorkOptions=new ConversationWorkOptions(mode,goal,revision,paused);
            }
            catch(ArgumentException) { }
            catch(InvalidOperationException) { }
        }

        internal void SaveDraftWorkOptions(ConversationWorkOptions options)
        {
            if(!IsDraft||draftWorkStore==null)throw new InvalidOperationException(TextResources.Get("petWindow.prepareConversationSubmission.text"));
            var payload=options==null?"":new JavaScriptSerializer().Serialize(new Dictionary<string,string>{
                {"owner",Id},{"mode",options.Mode},{"goal",options.Goal},{"goalRevision",options.GoalRevision},{"goalPaused",options.GoalPaused.ToString()}});
            draftWorkStore.SaveNow(draftWorkScope,payload);
            Definition.WorkOptions=options;
        }

        internal void FinishDraftWorkOptions()
        {
            if(draftWorkStore==null)return;
            draftWorkStore.Set(draftWorkScope,"");
            draftWorkStore.Flush();
            draftWorkStore=null;
        }
        AgentJobApplicationService jobServices;
        internal void ConfigureJobServices(AgentJobApplicationService services)
        {
            jobServices=services;
            Session.ConfigureJobServices(GetJobManagerAsync,()=>new AgentJobOwner(ProjectId,Id,"primary"));
        }
        internal Task<AgentJobManager> GetJobManagerAsync(System.Threading.CancellationToken token)
        {
            if(jobServices==null||IsDraft||disposed||Definition.Mode!="work"||ProjectId==ProjectCatalogStore.UnassignedProjectId||ProjectId==ProjectCatalogStore.QuickProjectId)
                return Task.FromResult<AgentJobManager>(null);
            return jobServices.GetManagerAsync(token);
        }
        internal void ConfigureJobs(AgentJobManager manager)
        {
            if(IsDraft||disposed||Definition.Mode!="work"||ProjectId==ProjectCatalogStore.UnassignedProjectId||ProjectId==ProjectCatalogStore.QuickProjectId)throw new InvalidOperationException("job_workspace_required");
            Session.ConfigureJobs(manager,new AgentJobOwner(ProjectId,Id,"primary"));
        }
        bool localAgentSupported=true;
        public bool LocalAgentSupported {get{return localAgentSupported;}set{localAgentSupported=value;}}
        public ConversationQueue Queue {get;private set;}
        ConversationWorkspace(){}
        public static ConversationWorkspace Create(ProjectDefinition project,ConversationDefinition conversation,string dataRoot,string personaId,Func<IConversationApi> apiFactory,Func<IReplySpeech> speechFactory,Func<IAudioRecorder> recorderFactory,Func<PetSettings> settings,Func<bool> saveHistory,Func<PetSettings> settingsOverride=null,Dafeiyu.Maintenance.DataMaintenanceGate maintenance=null,bool transient=false,Func<bool> ownerAllowed=null,Func<string> requestName=null)
        {
            maintenance=maintenance??new Dafeiyu.Maintenance.DataMaintenanceGate();using(maintenance.EnterActivity()){
            if(project==null || conversation==null)throw new ArgumentNullException("project");
            if(String.IsNullOrWhiteSpace(project.Id) || String.IsNullOrWhiteSpace(conversation.Id))throw new ArgumentException(TextResources.Get("conversationWorkspace.create.text"));
            if(apiFactory==null || speechFactory==null || recorderFactory==null || settings==null)throw new ArgumentNullException("factories");
            var workspace=new ConversationWorkspace{Id=conversation.Id,ProjectId=project.Id,Name=conversation.Name,ProjectWorkspace=ChooseWorkDirectory(project,conversation,project.Workspace),project=project,Definition=conversation,settings=settingsOverride??settings,persistenceAdmitted=!transient};
            workspace.saveHistory=delegate{return workspace.persistenceAdmitted && (saveHistory==null || saveHistory());};
            workspace.DataDirectory=transient?TransientDataDirectory(dataRoot,conversation.Id):ResolveDataDirectory(dataRoot,conversation.Id);
            if(!transient)Directory.CreateDirectory(workspace.DataDirectory);
            workspace.Session=new ConversationSession(apiFactory(),speechFactory(),recorderFactory,new HistoryStore(Path.Combine(workspace.DataDirectory,"history")),workspace.saveHistory,conversation.Id,maintenance);
            workspace.Session.ConfigureDeepSeekWeb(()=>workspace.UsesDeepSeekWeb,null);
            workspace.Session.AttachmentDataRoot=dataRoot;
            workspace.Session.AttachmentOwnerId=conversation.Id;
#if !PORTABLE
            workspace.Session.GoalOptions=()=>conversation.WorkOptions;
#endif
            workspace.Session.SelectPersona(conversation.Mode=="work"?"work":String.IsNullOrEmpty(conversation.PetId)?personaId??"":conversation.PetId);
            var kernelStore=new AgentSessionStore(Path.Combine(workspace.DataDirectory,"kernel-sessions"));AgentSessionModel model=null;
            try{if(workspace.saveHistory())model=kernelStore.Load(project.Id,conversation.Id);else if(!transient)kernelStore.Clear();}
            catch(Exception e){if(!AgentSessionStore.StorageError(e))throw;workspace.Session.ReportKernelWarning(TextResources.Get("conversationWorkspace.create.workspaceSessionReportKernelWarning"));}
            if(model==null)model=new AgentSessionModel(conversation.Id,project.Id,conversation.Id);
            if(model.RecoveryState=="running")model.RecoveryState="interrupted";
            workspace.Session.ConfigureKernelSession(model,kernelStore);
            workspace.Queue=new ConversationQueue(workspace.Session,workspace.EffectiveSettings,requestName??delegate{return conversation.Name;},
                Path.Combine(workspace.DataDirectory,"queued-messages.json"),()=>workspace.persistenceAdmitted,ownerAllowed,workspace.Session.GoalOptions);
            return workspace;
        }
        }
#if !PORTABLE
        private DeepSeekWebTopic webTopic;
        private bool webTopicLoaded;

        internal async Task<string> ReadDeepSeekWebTitleAsync(DeepSeekWebAccount account)
        {
            try
            {
                var topic = CurrentDeepSeekWebTopic();
                if (topic == null) return "";
                string title = await account.ReadTopicTitleAsync(topic.ProfileId,topic.Topic);
                var current = CurrentDeepSeekWebTopic();
                return current != null && current.ProfileId == topic.ProfileId && current.Topic == topic.Topic ? title : "";
            }
            catch (ApiException) { return ""; }
        }

        private DeepSeekWebTopic CurrentDeepSeekWebTopic()
        { return webTopicLoaded ? webTopic : saveHistory() ? ReadDeepSeekWebTopic() : null; }

        internal void ValidateDeepSeekWebContinuation(DeepSeekWebAccount account)
        {
            var topic=CurrentDeepSeekWebTopic();
            if(topic!=null)account.RequireCurrentTopicProfile(topic.ProfileId);
        }

        internal void ConfigureDeepSeekWeb(DeepSeekWebAccount account)
        {
            if (account == null || (Definition.Mode != "chat" && Definition.Mode != "quick")) return;
            Session.ConfigureDeepSeekWeb(()=>UsesDeepSeekWeb,async (turn, update, cancel)=>
            {
                if (!webTopicLoaded)
                {
                    webTopic = CurrentDeepSeekWebTopic();
                    webTopicLoaded = true;
                }
                if (webTopic == null && Session.History.Messages.Any(message=>message.Role=="assistant" && message.Status=="complete"))
                    throw new ApiException(TextResources.Get("deepSeekWeb.newTopic"));
                var binding=webTopic;
                string fingerprint;
                string prompt=turn.ForSite(binding==null?null:binding.PersonaFingerprint,out fingerprint);
                var result = await account.SendAsync(binding==null?null:binding.ProfileId,
                    binding==null?null:binding.Topic,prompt,update,cancel,
                    (profileId,topic)=>RememberDeepSeekWebTopic(profileId,topic,fingerprint)).ConfigureAwait(false);
                if (String.IsNullOrEmpty(result.ProfileId) || String.IsNullOrEmpty(result.Topic))
                    throw new ApiException(TextResources.Get("deepSeekWeb.unconfirmed"));
                RememberDeepSeekWebTopic(result.ProfileId,result.Topic,fingerprint);
                return result.Text;
            },ResetDeepSeekWebTopic);
        }

        private void ResetDeepSeekWebTopic(bool removeFile)
        {
            webTopic = null;
            webTopicLoaded = true;
            if (removeFile && File.Exists(DeepSeekWebTopicPath)) File.Delete(DeepSeekWebTopicPath);
        }

        private void RememberDeepSeekWebTopic(string profileId,string topic,string personaFingerprint)
        {
            if (String.IsNullOrEmpty(profileId) || String.IsNullOrEmpty(topic) ||
                (webTopic!=null && webTopic.ProfileId==profileId && webTopic.Topic==topic &&
                    webTopic.PersonaFingerprint==personaFingerprint)) return;
            webTopic = new DeepSeekWebTopic { ProfileId=profileId, Topic=topic, PersonaFingerprint=personaFingerprint };
            if (saveHistory()) SaveDeepSeekWebTopic(webTopic);
        }

        private sealed class DeepSeekWebTopic
        {
            public string ProfileId { get; set; }
            public string Topic { get; set; }
            public string PersonaFingerprint { get; set; }
        }

        private string DeepSeekWebTopicPath { get { return Path.Combine(DataDirectory,DeepSeekWebTopicFileName); } }

        private DeepSeekWebTopic ReadDeepSeekWebTopic()
        {
            var file = new FileInfo(DeepSeekWebTopicPath);
            if (!file.Exists) return null;
            try
            {
                if (file.Length > 4096) throw new InvalidDataException();
                var value = new JavaScriptSerializer().Deserialize<DeepSeekWebTopic>(File.ReadAllText(file.FullName));
                if (value == null || String.IsNullOrEmpty(value.ProfileId) || String.IsNullOrEmpty(value.Topic)) throw new InvalidDataException();
                return value;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is InvalidDataException || error is UnauthorizedAccessException ||
                    error is ArgumentException || error is InvalidOperationException)) throw;
                throw new ApiException(TextResources.Get("deepSeekWeb.newTopic"));
            }
        }

        private void SaveDeepSeekWebTopic(DeepSeekWebTopic value)
        {
            string destination = DeepSeekWebTopicPath;
            string temporary = destination+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                File.WriteAllText(temporary,new JavaScriptSerializer().Serialize(value),new System.Text.UTF8Encoding(false));
                AtomicFile.Commit(temporary,destination);
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                Session.ReportKernelWarning(TextResources.Get("deepSeekWeb.unavailable"));
            }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
#endif
        // Rebinds an open workspace to another project after a drag-and-drop move.
        public void FollowProject(ProjectDefinition project)
        {
            if(project==null)return;
            bool changed=project.Id!=ProjectId;
            if(changed&&(Session.IsBusy||Queue.IsRunning))throw new InvalidOperationException(TextResources.Get("conversationWorkspace.followProject.text"));
            this.project=project;
            ProjectId=project.Id;
            ProjectWorkspace=ChooseWorkDirectory(project,Definition,project.Workspace);
            KernelSession.ProjectId=project.Id;
            if(changed&&IsDraft&&DraftProjectChanged!=null)DraftProjectChanged();
        }
        public PetSettings EffectiveSettings()
        {
            string mode;
            return EffectiveSettings(out mode);
        }

        internal bool SupportsWorkOptions { get { return EffectiveSettings().AgentEnabled&&ProjectId!=ProjectCatalogStore.QuickProjectId; } }

        internal string WorkMode
        {
            get { string mode;EffectiveSettings(out mode);return mode; }
        }

        PetSettings EffectiveSettings(out string workMode)
        {
            var cfg=settings().Copy();
            cfg.ImageDescriptionOverride=Definition.ImageDescriptionOverride==null?null:Definition.ImageDescriptionOverride.Copy();
            cfg.GitHubRepository="";
            if(project.Id!=ProjectCatalogStore.UnassignedProjectId && project.Id!=ProjectCatalogStore.QuickProjectId){
                cfg.AgentWorkspace=project.Workspace;cfg.AgentFullAccess=project.FullAccess;cfg.AgentBackupFiles=project.BackupFiles;cfg.AgentPlanMode=project.PlanMode;
                cfg.GitHubRepository=WorkSummaryRepository.Normalize(project.GitHubRepositoryLink);
#if PORTABLE
                cfg.AgentGoal=project.Goal;
#endif
                cfg.AgentCommandTimeoutSeconds=project.CommandTimeoutSeconds;cfg.AgentBackgroundJobTimeoutSeconds=project.BackgroundJobTimeoutSeconds;cfg.AgentTerminalPolicy=project.TerminalPolicy;
                cfg.AgentSandboxReadDirectories=project.SandboxReadDirectories;cfg.AgentApprovalMode=project.ApprovalMode;cfg.AgentSandboxEnabled=project.SandboxEnabled;
                cfg.AgentTrustProjectInstructions=project.TrustProjectInstructions;cfg.AgentGlobalInstructions=project.GlobalInstructions;cfg.AgentSkillsDirectory=project.SkillsDirectory;cfg.AgentContextTokenLimit=project.ContextTokenLimit;
            }
            if(!String.IsNullOrEmpty(Definition.Mode))cfg.AgentEnabled=Definition.Mode=="work";
            if(cfg.AgentEnabled)cfg.AgentWorkspace=ChooseWorkDirectory(project,Definition,cfg.AgentWorkspace);
            if(Definition.HasPermissionOverride){cfg.AgentApprovalMode=Definition.ApprovalMode;cfg.AgentSandboxEnabled=Definition.SandboxEnabled;}
            if(!localAgentSupported)cfg.AgentEnabled=false;
            bool allowWork=cfg.AgentEnabled&&ProjectId!=ProjectCatalogStore.QuickProjectId;
#if PORTABLE
            // The Avalonia composer still exposes the project-level work settings.
            workMode=allowWork?(cfg.AgentPlanMode?"plan":String.IsNullOrWhiteSpace(cfg.AgentGoal)?"":"goal"):InheritedWorkOptions.Apply(cfg,false);
#else
            workMode=(Definition.WorkOptions??InheritedWorkOptions).Apply(cfg,allowWork);
#endif
            ProjectWorkspace=cfg.AgentWorkspace;return cfg;
        }

        internal void PrepareUnassignedWorkspace(PetSettings settings)
        {
            if(ProjectId==ProjectCatalogStore.UnassignedProjectId&&Definition.Mode=="work")PrepareStandaloneWorkDirectory(Definition,settings);
        }

        static string ChooseWorkDirectory(ProjectDefinition project,ConversationDefinition conversation,string fallback)
        {
            if(project.Id==ProjectCatalogStore.QuickProjectId||(!String.IsNullOrEmpty(conversation.Mode)&&conversation.Mode!="work"))return fallback;
            if(!String.IsNullOrEmpty(conversation.WorkDirectory))return conversation.WorkDirectory;
            if(project.Id==ProjectCatalogStore.UnassignedProjectId&&!String.IsNullOrEmpty(conversation.UnassignedWorkspace))
                return conversation.UnassignedWorkspace;
            return fallback;
        }

        internal static void PrepareStandaloneWorkDirectory(ConversationDefinition conversation,PetSettings settings)
        {
            if((!String.IsNullOrEmpty(conversation.Mode)&&conversation.Mode!="work")||
                !String.IsNullOrEmpty(conversation.WorkDirectory)||!String.IsNullOrEmpty(conversation.UnassignedWorkspace))return;
            string root=ConversationSession.EnsureDefaultWorkDirectory(settings.AgentWorkspace);
            for(var directory=new DirectoryInfo(root);directory!=null;directory=directory.Parent)
                if((directory.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException(TextResources.Get("conversationSession.openAgentWorkspace.text.alternativeA"));
            string date=DateTime.Today.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);
            string path=Path.Combine(root,date);
            for(int next=2;Directory.Exists(path)||File.Exists(path);next++)
                path=Path.Combine(root,date+"-"+next.ToString(CultureInfo.InvariantCulture));
            Directory.CreateDirectory(path);
            conversation.UnassignedWorkspace=path;
        }

        internal static string RelocatedDefaultWorkspace(string storedPath,bool allocatedConversation)
        {
            try
            {
                if(!Path.IsPathRooted(storedPath))return storedPath;
                string full=Path.GetFullPath(storedPath).TrimEnd('\\','/');
                var currentInstallation=new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\','/'));
                var previousDefault=new DirectoryInfo(allocatedConversation?Path.GetDirectoryName(full):full);
                var previousData=previousDefault.Parent;
                var previousInstallation=previousData==null?null:previousData.Parent;
                if(previousInstallation==null||previousInstallation.Parent==null||currentInstallation.Parent==null||
                    !String.Equals(previousInstallation.Parent.FullName,currentInstallation.Parent.FullName,StringComparison.OrdinalIgnoreCase)||
                    String.Equals(previousInstallation.FullName,currentInstallation.FullName,StringComparison.OrdinalIgnoreCase)||
                    !String.Equals(previousDefault.Name,"agent-workspace",StringComparison.OrdinalIgnoreCase)||
                    !String.Equals(previousData.Name,"data",StringComparison.OrdinalIgnoreCase))return storedPath;

                // Portable and installed packages used different stock directory names.
                // A live sibling remains a separate installation with its own workspace.
                var product=previousInstallation.Name;
                if(!String.Equals(product,"DafeiyuDeskPet",StringComparison.OrdinalIgnoreCase)&&
                    !String.Equals(product,"EbaoDeskPet",StringComparison.OrdinalIgnoreCase))return storedPath;
                try{File.GetAttributes(previousInstallation.FullName);return storedPath;}
                catch(FileNotFoundException){}
                catch(DirectoryNotFoundException){}

                string target=Path.Combine(currentInstallation.FullName,"data","agent-workspace");
                if(allocatedConversation)
                {
                    string folder=Path.GetFileName(full);
                    if(!IsAllocatedWorkFolder(folder))return storedPath;
                    target=Path.Combine(target,folder);
                    if(!Directory.Exists(target))return storedPath;
                }
                AgentInstructions.RejectLinks(target);
                return target;
            }
            catch(Exception error)
            {
                if(!(error is ArgumentException||error is NotSupportedException||error is IOException||error is UnauthorizedAccessException))throw;
                return storedPath;
            }
        }

        static bool IsAllocatedWorkFolder(string folder)
        {
            DateTime date;
            if(folder.Length<10||!DateTime.TryParseExact(folder.Substring(0,10),"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out date))return false;
            int index;
            return folder.Length==10||folder[10]=='-'&&Int32.TryParse(folder.Substring(11),NumberStyles.None,CultureInfo.InvariantCulture,out index)&&index>=2;
        }
        static string TransientDataDirectory(string dataRoot,string conversationId)
        {
            if(String.IsNullOrWhiteSpace(conversationId) || conversationId.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || conversationId=="." || conversationId=="..")throw new ArgumentException(TextResources.Get("conversationWorkspace.resolveDataDirectory.text"));
            string target=Path.GetFullPath(Path.Combine(dataRoot,"conversations",conversationId));
            if(Directory.Exists(target) || File.Exists(target))throw new IOException(TextResources.Get("conversationWorkspace.resolveDataDirectory.text.alternativeA"));
            return target;
        }
        internal static string ResolveDataDirectory(string dataRoot,string conversationId)
        {
            if(String.IsNullOrWhiteSpace(conversationId) || conversationId.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || conversationId=="." || conversationId=="..")throw new ArgumentException(TextResources.Get("conversationWorkspace.resolveDataDirectory.text"));
            string target=Path.GetFullPath(Path.Combine(dataRoot,"conversations",conversationId));bool targetExists=Directory.Exists(target);if(targetExists&&Directory.Exists(Path.Combine(target,"history")))return target;
            string projects=Path.Combine(dataRoot,"projects");if(!Directory.Exists(projects))return target;
            var sources=new System.Collections.Generic.List<string>();
            foreach(string directory in Directory.EnumerateDirectories(projects)){string source=Path.Combine(directory,"chats",conversationId);if(Directory.Exists(source))sources.Add(source);}
            if(targetExists)
            {
                if(!Directory.Exists(Path.Combine(target,"history"))&&sources.Any(source=>Directory.Exists(Path.Combine(source,"history"))))throw new IOException(TextResources.Get("conversationWorkspace.resolveDataDirectory.text.alternativeA"));
                return target;
            }
            if(sources.Count>1)throw new IOException(TextResources.Get("conversationWorkspace.resolveDataDirectory.text.alternativeB"));
            if(sources.Count==1){Directory.CreateDirectory(Path.GetDirectoryName(target));Directory.Move(sources[0],target);}return target;
        }
        public async Task CloseAsync()
        {
            if(disposed)return;
            Session.FlushDraft();
            await Queue.PauseAsync().ConfigureAwait(false);
            await Session.StopAsync().ConfigureAwait(false);
            await Session.SaveHistoryForCloseAsync().ConfigureAwait(false);
            if(saveHistory()&&(!String.IsNullOrEmpty(Session.HistoryWarning)||!String.IsNullOrEmpty(Session.AgentTaskWarning)))throw new IOException(TextResources.Get("conversationWorkspace.closeAsync.text"));
            Dispose();
        }
        public void Dispose()
        {
            if(disposed)return;disposed=true;
            if(Queue!=null){Queue.Dispose();Queue=null;}
            if(Session!=null){Session.Dispose();Session=null;}
        }
    }
}

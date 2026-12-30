using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Dafeiyu
{
    public sealed partial class PetWindow : Window
    {
        private SpriteAtlas atlas;
        private InteractionAtlas interactionAtlas;
        private readonly InteractionAnimation interaction=new InteractionAnimation();
        private readonly AdditionalInteractions additionalInteractions=new AdditionalInteractions();
        private DropReaction dropReaction;
        private bool dragDisplaced;
        private IdleSleepSchedule idleSleep;
        private int interactionRevision;
        private bool originalInteraction;
        private bool originalAction;
        private readonly DropMotion dropMotion=new DropMotion();
        public IHolidayHoverActionProvider HolidayHoverActions {get;set;}
        private readonly DispatcherTimer clickTimer;
        private bool pendingHeadClick;
        private string fallbackInteraction="";
        private readonly HolidayPetImage image;
        private readonly DispatcherTimer timer;
        private readonly Stopwatch watch=Stopwatch.StartNew();
        private readonly EventWaitHandle wake;
        private readonly Random random=new Random();
        private readonly Forms.NotifyIcon tray;
        private readonly System.Drawing.Icon trayIcon;
        private readonly TrayContextMenu trayMenu;
        private SettingsPage preferences;
        private OnboardingWindow guide;
        string guideInteraction="";bool guidePaused,guideWheelOpened;
        GuideFocusScope guideMenuScope;
        internal event Action<string> GuideInteractionCompleted;
        bool GuideActive {get{return guide!=null && guide.IsVisible;}}
        internal void SetGuideInteraction(string action)
        {
            if(guideInteraction=="double-click" && quick!=null){quick.SetGuidePreview(false);quick.Hide();}
            if(guideInteraction.Length>0){if(ContextMenu!=null)ContextMenu.IsOpen=false;if(palette!=null)palette.Close();SetPaused(guidePaused);if(handle!=IntPtr.Zero)DesktopInterop.SetClickThrough(handle,Settings.ClickThrough || !petDisplayed);}
            guideInteraction=action??"";guideWheelOpened=false;
            if(guideInteraction.Length>0){guidePaused=Paused;SetPaused(false);RestorePet(false);if(handle!=IntPtr.Zero)DesktopInterop.SetClickThrough(handle,false);}
        }
        internal void NotifyGuideInteraction(string action)
        {
            if(!GuideActive)return;if(action=="wheel-open"){guideWheelOpened=true;return;}
            if(guideInteraction==action && (action!="wheel" || guideWheelOpened) && GuideInteractionCompleted!=null)GuideInteractionCompleted(action);
        }
        internal Task<bool> BeginGuideMediaPreviewAsync(string kind)
        {
            string lesson=kind+".test";
            if(!GuideActive || !Settings.OnboardingVerifiedLessons.Contains(lesson))return Task.FromResult(true);
            return PersistSettingsAsync(draft=>{draft.OnboardingVerifiedLessons.Remove(lesson);draft.OnboardingCompletedLessons.Remove(lesson);});
        }
        internal bool GuideAllowsMediaPreview(string kind){return !GuideActive || guide.CurrentLessonId==kind+".test";}
        internal void SetGuideLock(bool active){trayMenu.Enabled=!active;if(active && quick!=null)quick.Hide();}
        internal bool GuideWorkspacePractice;
        internal bool GuideIsRunning {get{return GuideActive;}}
        bool ReturnToGuide(){if(!GuideActive||GuideWorkspacePractice)return false;if(guide.WindowState==WindowState.Minimized)guide.WindowState=WindowState.Normal;guide.Activate();return true;}

        private ActionPaletteWindow palette;
        private ChatWindow chat;
        private LiveCallView call;
        private ConversationSession conversation;
        private ConversationQueue inputQueue;private ProjectCatalog projectCatalog;private ProjectDefinition editingProject;private ProjectCatalogStore projectCatalogStore;private ConversationWorkspaceManager workspaces;private readonly HashSet<string> titleGenerationStarted=new HashSet<string>();private ConversationWorkspace quickWorkspace;internal event Action ProjectsChanged;
        private DictationSession dictation;
        public DictationSession Dictation{get{if(dictation==null){dictation=new DictationSession(new ApiClient(),()=>new AudioRecorder(),()=>Settings,DataMaintenance);dictation.Changed+=ConversationChanged;}return dictation;}}
        public bool DictationActive{get{return dictation!=null && dictation.IsBusy;}}
        public ConversationQueue InputQueue
        {
            get
            {
                if(inputQueue==null){inputQueue=new ConversationQueue(Conversation,()=>ConversationSettings(Conversation),()=>Skin.Name,Path.Combine(Store.DirectoryPath,"queued-messages.json"));inputQueue.Changed+=delegate{if(!closing)Dispatcher.BeginInvoke(new Action(ConversationChanged));};}
                return inputQueue;
            }
        }
        bool HasQueuedMessages {get{return ((inputQueue!=null || File.Exists(Path.Combine(Store.DirectoryPath,"queued-messages.json"))) && InputQueue.HasPending) || (workspaces!=null&&workspaces.OpenWorkspaces.Any(w=>w.Queue.HasPending));}}
        private QuickChatWindow quick;
        private GreetingBubbleWindow greeting;
        private GreetingSchedule greetingSchedule;
        private double lastGreetingProbe;
        private CancellationTokenSource greetingRequest;
        private int greetingGeneration;
        private bool greetingPreview;
        private CompanionMemory companionMemory;
        private readonly Dictionary<string,List<string>> recentGreetings=new Dictionary<string,List<string>>();
        internal GreetingService GreetingGenerator=new GreetingService();
        private bool sessionLocked;
        private UpdateCoordinator updates;
        private UpdateNoticeWindow updateNotice;
        public bool IsUpdating {get{return updates!=null && updates.IsApplying;}}
        IEnumerable<ConversationSession> ConversationSessions {get{if(conversation!=null)yield return conversation;if(workspaces!=null)foreach(var workspace in workspaces.AllOwnedWorkspaces){var session=workspace.Session;if(session!=null&&!Object.ReferenceEquals(session,conversation))yield return session;}foreach(var side in DetachedSideSessions())yield return side;}}
        public bool HasHistorySaveWarning {get{return ConversationSessions.Any(session=>(Settings.SaveChatHistory&&!String.IsNullOrEmpty(session.HistoryWarning))||!String.IsNullOrEmpty(session.AgentTaskWarning));}}
        public string PendingSaveWarning {get{var session=ConversationSessions.FirstOrDefault(s=>!String.IsNullOrEmpty(s.AgentTaskWarning));return session!=null?session.AgentTaskWarning:TextResources.Get("petWindow.pendingSaveWarning.text");}}
        public UpdateCoordinator Updates {get{return updates ?? (updates=new UpdateCoordinator(this));}}
        public bool CanApplyUpdate(bool manual)
        {
            return !DataMaintenance.IsMaintenanceActive && !closing && !HasActiveAgentJobs && (mcpConnections==null||!mcpConnections.Status.Any(s=>s.State=="connecting")) && !dragging && !DictationActive && (call==null || !call.IsVisible) && !LiveActive && !HasHistorySaveWarning && !HasQueuedMessages && (inputQueue==null || !inputQueue.IsRunning) && (conversation==null || !conversation.IsBusy) && (workspaces==null || !workspaces.Busy) && !sessionLocked && (ContextMenu==null || !ContextMenu.IsOpen) && (trayMenu==null || !trayMenu.Visible) &&
                (chat==null || (!chat.HasDraft && !chat.HasUnsavedMcpEdits && (manual || !chat.IsVisible))) && (quick==null || (!quick.HasDraft && (manual || !quick.IsVisible))) &&
                (preferences==null || (!preferences.HasUnsavedEdits && (manual || !preferences.IsVisible))) && (guide==null || !guide.IsVisible) && (palette==null || !palette.IsVisible) && !DesktopInterop.ForegroundIsFullScreen();
        }
        public async Task PrepareUpdateAsync()
        {
            if(conversation!=null)await conversation.FlushHistoryAsync();if(workspaces!=null)await workspaces.SaveAllAsync();
            if(HasHistorySaveWarning)throw new InvalidOperationException(PendingSaveWarning);
            SavePosition();
            try{Store.Save(Settings);}
            catch(Exception error){if(!(error is IOException || error is UnauthorizedAccessException))throw;throw new InvalidOperationException(TextResources.Get("petWindow.prepareUpdateAsync.text"),error);}
        }
        private GeminiLiveSession live;
        private string liveSkinId;

        private readonly VisibilityPolicy visibility=new VisibilityPolicy();
        private HotkeyRegistry hotkeys;
        private MenuItem quietItem,clickThroughItem;
        private bool exitPrepared;
        public string HotkeyWarning {get;private set;}
        public bool UserVisible {get{return visibility.UserVisible;}}
        public bool AutoHidden {get{return visibility.AutoHidden;}}
        private bool petDisplayed=true;
        public bool IsPetVisible {get{return IsVisible && petDisplayed;}}
        public RelationshipRuntime Relationships {get;private set;}
        public RelationshipService RelationshipService {get{return Relationships.Service;}}
        public string RelationshipCompanionId {get{return RelationshipIdentity.Resolve(Store.DirectoryPath,Skin.PickerKey,Skin.IsOfficial?Skin.BuiltinCharacterId:null,Skin.Id);}}
        public RelationshipPackContent RelationshipPack {get{return Skin.Manifest==null?null:Skin.Manifest.Relationship;}}
        public void RecordVisit(){Relationships.EnqueueVisit(RelationshipCompanionId,true);}
        private MenuItem visibilityItem;
        private IntPtr handle;
        private bool dragging,moved,closing,walking;
        private double manualActionUntil;
        private Point dragStart,windowStart,lastCursor;
        private double previousTick,lastCursorMove,nextWalk=90,walkTarget;
        private double nextRender;
        private readonly GazeController gaze=new GazeController();
        private readonly HoverInteraction hover=new HoverInteraction();
        private bool gazeActive;
        private int shownRow=-1,shownCol=-1;
        private bool shownMirrored;
        private bool shownSupplemental;
        private Point shownOffset;
        private SmoothMotion motion;
        private SkinDefinition motionSkin;
        private MotionClip shownMotion;
        private int shownSample=-1;
        private double shownWidth,shownHeight;
        public AnimationPlayer Animation { get; private set; }
        public PetSettings Settings { get; private set; }
        public SettingsStore Store { get; private set; }
        public SkinCatalog Catalog { get; private set; }
        public SkinDefinition Skin { get; private set; }
        public bool Paused { get; private set; }
        public bool IsSleeping {get{return interaction.IsSleeping;}}
        public string Notice { get; private set; }
        public ProjectDefinition CurrentEditingProject {get{return editingProject;}}
        public ProjectCatalog Projects
        {
            get
            {
                if(projectCatalog==null)
                {
                    projectCatalogStore=new ProjectCatalogStore(Path.Combine(Store.DirectoryPath,"projects.json"));
                    try{projectCatalog=projectCatalogStore.Load();ConfigureCatalogBindingGuard();if(AgentJobs.InitializeAsync().IsCompleted&&AgentJobs.Manager!=null)CompleteProjectOwnership();}
                    catch(Exception){projectCatalogStore.PreserveAfterReadFailure();if(projectCatalog==null)projectCatalog=new ProjectCatalog();Notice=TextResources.Get("petWindow.projects.notice");}
                }
                return projectCatalog;
            }
        }
        void CompleteProjectOwnership()
        {
            if(projectCatalog==null||closing)return;IDisposable admission;if(!DataMaintenance.TryEnterActivity(out admission))return;
            using(admission){try
            {
                AgentJobs.EnsureWritable();
                var upgraded=ProjectCatalogStore.UpgradeOwnership(projectCatalog,Store.DirectoryPath,Catalog.Skins.Select(s=>s.Id).Concat(Settings.PersonaOverrides.Keys).Concat(Settings.VoiceProfiles.Keys),Skin.Id);
                if(!Object.ReferenceEquals(upgraded,projectCatalog)){projectCatalogStore.Save(upgraded);RestoreProjectCatalog(upgraded);NotifyProjectsChanged();}
            }
            catch(Exception){projectCatalogStore.PreserveAfterReadFailure();Notice=TextResources.Get("petWindow.projects.notice");}}
        }
        void ConfigureCatalogBindingGuard()
        {
            string baseline=ProjectCatalogStore.WorkBindingSignature(projectCatalog);
            projectCatalogStore.BeforeSave=catalog=>
            {
                string path=Path.Combine(Store.DirectoryPath,"projects.json");
                var persisted=File.Exists(path)?new ProjectCatalogStore(path).Load():new ProjectCatalog();
                if(ProjectCatalogStore.WorkBindingSignature(persisted)!=baseline)throw new IOException(TextResources.Get("agent.jobs.ui.bindingChanged"));
                ProjectCatalogStore.PreserveImageDescriptionOverrides(persisted,catalog);
                ProjectCatalogStore.PreserveConversationWorkOptions(persisted,catalog);
                if(ProjectCatalogStore.WorkBindingSignature(catalog)!=baseline)try{AgentJobs.EnsureWritable();}catch(Exception error){throw new IOException(AgentJobUiText.Error(error),error);}
            };
            projectCatalogStore.AfterSave=catalog=>baseline=ProjectCatalogStore.WorkBindingSignature(catalog);
        }
        public ProjectCatalogStore ProjectStore {get{if(projectCatalogStore==null){var ignored=Projects;}return projectCatalogStore;}}
        DeepSeekWebAccount deepSeekWeb;
        bool deepSeekWebSubmissionPending;
        internal DeepSeekWebAccount DeepSeekWeb {get{return deepSeekWeb??(deepSeekWeb=new DeepSeekWebAccount(Store.DirectoryPath,()=>Settings.DeepSeekWebEnabled));}}
        public ConversationWorkspaceManager Workspaces
        {
            get
            {
                if(workspaces==null){workspaces=new ConversationWorkspaceManager(Store.DirectoryPath,Skin.Id,delegate{return new ApiClient();},delegate{return new SpeechOutput(new ApiClient(),Path.Combine(Store.DirectoryPath,"audio-cache"),Dispatcher);},delegate{return new AudioRecorder();},delegate{return Settings;},delegate{return Settings.SaveChatHistory;},DataMaintenance);workspaces.DeepSeekWebAccount=DeepSeekWeb;workspaces.Relationships=Relationships;workspaces.RelationshipCompanion=()=>RelationshipCompanionId;workspaces.JobServices=AgentJobs;workspaces.ApprovalProvider=new AgentApprovalController(this);workspaces.QuestionProvider=QuestionController;workspaces.CanAutoReadReply=CanAutoReadReply;workspaces.GitHubConnectionRequest=(request,cancel)=>GitHubAppConnection.ConnectFromWorkAsync(this,request,cancel);
                    workspaces.GitHubProjectLinkRequest=LinkWorkGitHubRepositoryAsync;
                    workspaces.ImageStore=ImageStore;workspaces.ImageClient=ImageClient;workspaces.ImageTasks=ImageTasks;workspaces.ImageUsage=ImageUsage;workspaces.McpConnections=McpConnections;workspaces.StateChanged+=ConversationChanged;}
                return workspaces;
            }
        }
        public ConversationSession Conversation
        {
            get
            {
                if(conversation==null)
                {
                    var api=new ApiClient();var voice=new SpeechOutput(api,Path.Combine(Store.DirectoryPath,"audio-cache"),Dispatcher);
                    conversation=new ConversationSession(api,voice,delegate {return new AudioRecorder();},new HistoryStore(Path.Combine(Store.DirectoryPath,"history")),delegate {return Settings.SaveChatHistory;},maintenance:DataMaintenance);conversation.CanAutoReadReply=CanAutoReadReply;conversation.AttachmentDataRoot=Store.DirectoryPath;conversation.ConfigureRelationships(Relationships,()=>RelationshipCompanionId);conversation.ApprovalProvider=new AgentApprovalController(this);ConfigureImageServices(conversation);conversation.McpConnections=McpConnections;conversation.SelectPersona(Skin.Id);conversation.StateChanged+=ConversationChanged;conversation.HistoryChanged+=ConversationMemoryChanged;
                }
                return conversation;
            }
        }
        public bool LiveActive {get{return live!=null && live.IsActive;}}
        public bool DialogueBusy {get{return DataMaintenance.IsMaintenanceActive || IsUpdating || LiveActive || (inputQueue!=null && inputQueue.IsRunning) || (conversation!=null && conversation.IsBusy) || (workspaces!=null && workspaces.Busy);}}
        public GeminiLiveSession Live
        {
            get
            {
                if(live==null)
                {
                    live=new GeminiLiveSession(DataMaintenance);live.StateChanged+=delegate {if(!closing)Dispatcher.BeginInvoke(new Action(ConversationChanged));};
                    live.RelationshipCompanion=()=>RelationshipCompanionId;
                    live.LogicalTurnCommitted+=delegate(RelationshipLiveTurn turn){string id=liveSkinId;Action commit=delegate {if(!exitPrepared)Conversation.AddLiveTurn(id,turn.User,turn.Reply,turn.Status,turn.LogicalTurnId,turn.CompanionId,true,turn.CompletedTime);};if(Dispatcher.CheckAccess())commit();else if(!Dispatcher.HasShutdownStarted)Dispatcher.Invoke(commit);};
                }
                return live;
            }
        }
        public void ShowLiveCall(){ShowChat();ShowLiveCall(chat);}
        public void ShowLiveCall(Window origin)
        {
            if(closing || IsUpdating || ReturnToGuide())return;
            if(call!=null){call.Activate();return;}
            if(origin==null)return;
            if(DictationActive){Notice=TextResources.Get("petWindow.showLiveCall.notice");return;}
            if(DialogueBusy && !LiveActive){Notice=TextResources.Get("petWindow.showLiveCall.notice.alternativeA");return;}
            if(origin is ChatWindow && quick!=null)quick.Hide();
            CancelInteraction();call=new LiveCallView(this,origin);call.Closed+=delegate {call=null;};call.Show();
        }
        public async Task StartLiveAsync()
        {if(DialogueBusy)throw new InvalidOperationException(TextResources.Get("petWindow.startLiveAsync.text"));liveSkinId=Skin.Id;string companion=RelationshipCompanionId,prompt=Settings.SystemPrompt.Replace("{pet_name}",Skin.Name);var snapshot=Settings.Copy();var context=await Task.Run(()=>Relationships.StageContext(companion));if(companion!=RelationshipCompanionId)return;await Live.StartAsync(snapshot,prompt+"\n"+context);}
        public async Task StopDialogueAsync(){if(inputQueue!=null)await inputQueue.PauseAsync();if(live!=null)await live.StopAsync();if(conversation!=null)await conversation.StopAsync();}

        public PetWindow(SpriteAtlas source,PetSettings settings,SettingsStore store,EventWaitHandle wakeSignal)
        {
            atlas=source; Settings=settings; Store=store;InitializeObservation();Relationships=new RelationshipRuntime(Store.DirectoryPath,action=>{if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(action);},DataMaintenance); wake=wakeSignal; InitializeAgentJobs(); Settings.Normalize();ThemeManager.Apply(Settings.ThemeMode);ManagedSkillLibrary.ActiveDirectory=System.IO.Path.Combine(Store.DirectoryPath,"skills");InitializeUsageTracking();
            idleSleep=new IdleSleepSchedule(watch.Elapsed.TotalSeconds,random.NextDouble);
            nextWalk=WanderSchedule.Next(watch.Elapsed.TotalSeconds,random.NextDouble());
            Catalog=new SkinCatalog(store.DirectoryPath);Catalog.CompanionRemoved+=OfficialCompanionHidden;
            string savedCompanionKey=Settings.SelectedCompanionKey;bool companionFallback=false;
            Settings.PendingOfficialCompanionId="";
            Skin=Catalog.FindPicker(Settings.SelectedCompanionKey)??Catalog.Skins.FirstOrDefault(s=>s.Id==Settings.SkinId)??Catalog.EmbeddedFallback();
            if(String.IsNullOrEmpty(savedCompanionKey))savedCompanionKey=Skin.PickerKey;
            Skin=RestoreCachedStartupCompanion(Skin);
            if(Skin.IsPlaceholder){companionFallback=true;Settings.PendingOfficialCompanionId="";PersonaProfiles.SaveVoices(Settings);if(!String.IsNullOrWhiteSpace(Settings.SystemPrompt)&&Settings.PersonaProfileVersion>0)Settings.PersonaOverrides[Settings.SkinId]=Settings.SystemPrompt;Skin=Catalog.EmbeddedFallback();}
            try { if(Skin.Bundle!=null)Task.Run(()=>PrepareDefault(Skin)).GetAwaiter().GetResult();atlas=Skin.Load(); }
            catch {companionFallback=true;if(Skin.IsOfficial)Settings.PendingOfficialCompanionId="";Skin=Catalog.EmbeddedFallback();atlas=source??Skin.Load();Notice=TextResources.Get("petWindow.petWindow.notice");}
            WpfPreparedCompanion.Prepared+=PreparedCompanionFrame;WpfPreparedCompanion.DefaultFailed+=DefaultCompanionFailed;WpfPreparedCompanion.Activate(Skin);interactionAtlas=InteractionAtlas.LoadForSkin(Skin);interaction.Configure(Skin);
            PersonaProfiles.Activate(Settings,Skin.Id,Skin.SystemPrompt,Skin.VoiceRecommendations,Skin.BuiltinCharacterId);ProactiveCompanionChanged(Skin.Id);Settings.SelectedCompanionKey=companionFallback&&!String.IsNullOrEmpty(savedCompanionKey)?savedCompanionKey:Skin.PickerKey;Animation=Skin.CreateAnimation(atlas.FrameMultiplier);
            ResetGreetingSchedule();
            Microsoft.Win32.SystemEvents.SessionSwitch+=SessionChanged;
            Microsoft.Win32.SystemEvents.TimeChanged+=HolidayTimeChanged;
            LocalizedUi.Set(this,"Title",()=>(TextResources.Format("petWindow.petWindow.titleSkinName",Skin.DisplayName)));Icon=Ui.ApplicationIcon();Ui.PrepareWindowResources(this); AllowsTransparency=true; WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize; Background=Brushes.Transparent; ShowInTaskbar=false;
            ShowActivated=false; Focusable=false; Topmost=Settings.Topmost;
            ApplyScaleGeometry(false);
            image=new HolidayPetImage { Stretch=Stretch.Fill,Cursor=Cursors.Hand };
            clickTimer=new DispatcherTimer(DispatcherPriority.Input) {Interval=TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime)};
            clickTimer.Tick+=delegate {clickTimer.Stop();if(!closing && IsPetVisible && !Paused && !dragging && !IsUpdating){PlayUserInteraction(pendingHeadClick ? "petting" : "poked");NotifyGuideInteraction("click");}};
            RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality); Content=image;
            image.MouseLeftButtonDown+=BeginDrag; image.MouseMove+=Drag; image.MouseLeftButtonUp+=EndDrag;
            image.PreviewMouseDown+=delegate(object sender,MouseButtonEventArgs args){if(args.ChangedButton==MouseButton.Middle){args.Handled=true;if(!dragging)ShowActionPalette();}};
            image.LostMouseCapture+=delegate { if(dragging) { dragging=false; walking=false; CancelInteraction(); SavePosition(); UpdateFrame(); } };
            ContextMenu=CreateMenu();
            ContextMenuOpening+=delegate(object sender,ContextMenuEventArgs args)
            {
                if(!GuideActive)return;
                if(guideInteraction!="menu"){args.Handled=true;return;}
                // Establish the guide's foreground ownership before WPF captures
                // the mouse. Activating either window after opening drops capture.
                guide.Activate();
            };
            ContextMenu.Opened+=delegate{if(GuideActive){guideMenuScope=GuideFocusScope.BlockMenuActions(ContextMenu);NotifyGuideInteraction("menu");}};
            ContextMenu.Closed+=delegate{if(guideMenuScope!=null){guideMenuScope.Dispose();guideMenuScope=null;}};
            LocationChanged+=delegate {if(quick!=null && quick.IsVisible)quick.FollowPet();if(greeting!=null && greeting.IsVisible)greeting.FollowPet();if(updateNotice!=null && updateNotice.IsVisible)updateNotice.FollowPet();RefreshBackgroundChatNoticePlacement();};
            SourceInitialized+=delegate
            {
                handle=new WindowInteropHelper(this).Handle;
                DesktopInterop.MarkInstallerMainWindow(handle);
                HwndSource.FromHwnd(handle).AddHook(WindowMessage);
                DesktopInterop.MakeToolWindow(handle);DesktopInterop.SetClickThrough(handle,Settings.ClickThrough || !petDisplayed);
                hotkeys=new HotkeyRegistry(handle);
                foreach(var pair in Settings.Hotkeys.Where(p=>ShortcutCatalog.All.Any(d=>d.Global&&d.Id==p.Key))){string error;if(!hotkeys.TryBind(pair.Key,pair.Value,out error))HotkeyWarning=Notice=error+"（"+pair.Value+"）";}
            };
            Loaded+=delegate
            {
                if(Settings.X.HasValue && Settings.Y.HasValue) DesktopInterop.Move(handle,new Point(Settings.X.Value,Settings.Y.Value));
                else ReturnHome();
                DesktopInterop.ClampWindow(handle); lastCursor=DesktopInterop.Cursor(); previousTick=watch.Elapsed.TotalSeconds;
                if(visibilityMist.Active)PollVisibility();
                UpdateFrame(); timer.Start();RestoreImChannels();StartCloudSync();
            };
            using(Stream stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Dafeiyu.Icon")) trayIcon=(System.Drawing.Icon)new System.Drawing.Icon(stream).Clone();
            trayMenu=new TrayContextMenu();
            visibilityItem=LocalizedUi.With(new MenuItem{Header=TextResources.Get("petWindow.petWindow.header"),Name="TrayVisibility",Icon=UiIcons.Image("pet-visible",Ui.Muted),IsCheckable=true,IsChecked=true},"Header",()=>(TextResources.Get("petWindow.petWindow.header")));visibilityItem.Click+=delegate {Dispatcher.BeginInvoke(new Action(delegate {if(visibility.UserVisible)HidePet();else RestorePet();}));};trayMenu.Items.Add(visibilityItem);
            quietItem=LocalizedUi.With(new MenuItem{Header=TextResources.Get("petWindow.petWindow.header.alternativeA"),Name="TrayQuietMode",Icon=UiIcons.Image("quiet",Ui.Muted),IsCheckable=true,IsChecked=Settings.QuietMode},"Header",()=>(TextResources.Get("petWindow.petWindow.header.alternativeA")));quietItem.Click+=delegate {Dispatcher.BeginInvoke(new Action(delegate {SetQuietMode(!Settings.QuietMode);}));};trayMenu.Items.Add(quietItem);
            clickThroughItem=LocalizedUi.With(new MenuItem{Header=TextResources.Get("petWindow.petWindow.header.alternativeB"),Name="TrayClickThrough",Icon=UiIcons.Image("pointer",Ui.Muted),IsCheckable=true,IsChecked=Settings.ClickThrough},"Header",()=>(TextResources.Get("petWindow.petWindow.header.alternativeB")));clickThroughItem.Click+=delegate {Dispatcher.BeginInvoke(new Action(delegate {SetClickThrough(!Settings.ClickThrough);}));};trayMenu.Items.Add(clickThroughItem);
            trayMenu.Opening+=delegate {visibilityItem.IsChecked=visibility.UserVisible;quietItem.IsChecked=Settings.QuietMode;clickThroughItem.IsChecked=Settings.ClickThrough;};
            AddTray(()=> (TextResources.Get("petWindow.petWindow.addTray")),ShowQuickChat,"TrayQuickChat","chat");AddTray(()=> (TextResources.Get("petWindow.petWindow.addTray.alternativeA")),ShowChat,"TrayFullChat","full-view");AddTray(()=> (TextResources.Get("petWindow.petWindow.addTray.alternativeB")),ShowSettings,"TraySettings","settings");
            var replyLast=LocalizedUi.With(new MenuItem{Name="TrayReplyLast",Header=TextResources.Get("desktopObservation.replyLast"),Icon=UiIcons.Image("chat",Ui.Muted)},"Header",()=>TextResources.Get("desktopObservation.replyLast"));replyLast.Click+=delegate{OpenProactiveReply(LastProactiveEvent());};trayMenu.Opening+=delegate{replyLast.IsEnabled=HasLastProactiveEvent();};trayMenu.Items.Add(replyLast);
            AddTray(()=> (TextResources.Get("petWindow.petWindow.addTray.alternativeC")),ReturnHome,"TrayReturnHome","back");
            trayMenu.Items.Add(new Separator());AddTray(()=> (TextResources.Get("petWindow.petWindow.addTray.alternativeD")),Close,"TrayExit","close");
            tray=LocalizedUi.With(new Forms.NotifyIcon { Icon=trayIcon,Text=TextResources.Format("petWindow.petWindow.skinName",Skin.DisplayName),Visible=true },"Text",()=>(TextResources.Format("petWindow.petWindow.skinName",Skin.DisplayName)));tray.BalloonTipClicked+=OpenImageTaskNotification;
            tray.MouseUp+=delegate(object sender,Forms.MouseEventArgs args){if(args.Button==Forms.MouseButtons.Right)Dispatcher.BeginInvoke(new Action(ShowTrayMenu));};
            tray.MouseDoubleClick+=delegate(object sender,Forms.MouseEventArgs args){if(args.Button==Forms.MouseButtons.Left)HandleTrayDoubleClick();};
            timer=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(250) };
            InitializeRelationshipFeedback();InitializeHoliday();InitializeHolidayKeepsakes();if(Skin.OfficialInstallation!=null||Skin.Bundle!=null)MergeOfficialHoliday(Skin);timer.Tick+=Tick; Closing+=OnClosing; UpdateFrame();
            IsVisibleChanged+=delegate
            {
                if(!IsVisible){FinishVisibilityMist();FinishCompanionSwitchMist();}
                if(!IsPetVisible)operationGestures.VisibilityGesture();
                Relationships.InvalidateFeedback();RefreshRendering();RefreshBackgroundChatNoticePlacement();
                if(IsPetVisible)Relationships.EnqueueVisit(RelationshipCompanionId,true);
            };
            InitializeScheduledTasks();
            Microsoft.Win32.SystemEvents.PowerModeChanged+=PowerChanged;
        }
        private void RefreshRendering()
        {
            CompositionTarget.Rendering-=RenderFrame;
            if(IsVisible && (petDisplayed || visibilityMist.Active) && !closing) { previousTick=watch.Elapsed.TotalSeconds;nextRender=previousTick;CompositionTarget.Rendering+=RenderFrame; }
            else CancelInteraction();
        }
        private void AddTray(System.Func<string> text,Action action,string name,string icon)
        {var item=LocalizedUi.With(new MenuItem{Header=text(),Name=name,Icon=UiIcons.Image(icon,Ui.Muted)},"Header",()=> (text()));item.Click+=delegate {Dispatcher.BeginInvoke(action);};trayMenu.Items.Add(item);}
        internal void ShowTrayMenu(){if(!closing&&trayMenu.Enabled)trayMenu.ShowMenu();}
        internal void HandleTrayDoubleClick()
        {Dispatcher.BeginInvoke(new Action(delegate{if(closing||IsUpdating||!trayMenu.Enabled||ReturnToGuide())return;RestorePet();ShowChat();}));}
        private ContextMenu CreateMenu()
        {
            var menu=ChatUi.Menu();
            // When a settings/chat/guide window already owns foreground focus,
            // activating the pet-owned popup makes Windows restore that window
            // and WPF drops mouse capture. Keep the existing foreground owner;
            // normal popup capture still dismisses the menu on an outside click.
            menu.StaysOpen=false;menu.Opened+=delegate {Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(delegate {if(menu.IsOpen && !GuideActive && !DesktopInterop.ForegroundBelongsToPet())DesktopInterop.ForegroundMenu(menu);}));};
            AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu"),ShowQuickChat);AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu.alternativeA"),ShowChat); var appearance=LocalizedUi.With(new MenuItem{Header=TextResources.Get("petWindow.createMenu.header"),Name="QuickAppearanceMenu"},"Header",()=>(TextResources.Get("petWindow.createMenu.header")));menu.Items.Add(appearance);
            menu.Opened+=delegate{RefreshAppearanceMenu(appearance);};RefreshAppearanceMenu(appearance);AddPendingWorkMenu(menu);
            AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu.alternativeB"),ShowSettings);
            var replyLast=LocalizedUi.With(new MenuItem{Name="ReplyLastGreeting",Header=TextResources.Get("desktopObservation.replyLast")},"Header",()=>TextResources.Get("desktopObservation.replyLast"));replyLast.Click+=delegate{OpenProactiveReply(LastProactiveEvent());};menu.Opened+=delegate{replyLast.IsEnabled=HasLastProactiveEvent();};menu.Items.Add(replyLast);menu.Items.Add(new Separator());
            var actions=LocalizedUi.With(new MenuItem { Header=TextResources.Get("petWindow.createMenu.header.alternativeA") },"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeA")));
            for(int i=0;i<AnimationPlayer.States.Length;i++)
            {
                int labelIndex=i;string state=AnimationPlayer.States[i]; var item=LocalizedUi.With(new MenuItem { Header=AnimationPlayer.Labels[i] },"Header",()=>AnimationPlayer.Labels[labelIndex]);
                item.Click+=delegate { PlayUserAction(state,state=="jumping" ? .7 : 2); }; actions.Items.Add(item);
            }
            menu.Items.Add(actions);
            var interactions=LocalizedUi.With(new MenuItem {Header=TextResources.Get("petWindow.createMenu.header.alternativeB")},"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeB")));
            AddInteractionMenu(interactions,()=>TextResources.Get("petWindow.createMenu.addInteractionMenu"),"petting");AddInteractionMenu(interactions,()=>TextResources.Get("petWindow.createMenu.addInteractionMenu.alternativeA"),"poked");AddInteractionMenu(interactions,()=>TextResources.Get("petWindow.createMenu.addInteractionMenu.alternativeB"),"feeding");
            var sleep=LocalizedUi.With(new MenuItem {Header=TextResources.Get("petWindow.createMenu.header.alternativeC")},"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeC")));sleep.Click+=delegate {PlayUserInteraction(interaction.IsSleeping ? "wake" : "sleeping");};interactions.Items.Add(sleep);
            var firstSkill=new MenuItem{Header=Skin.SpecialAction};firstSkill.Click+=delegate{PlayUserInteraction("special");};interactions.Items.Add(firstSkill);
            var extraSkill=new MenuItem();extraSkill.Click+=delegate{PlayUserInteraction("special2");};interactions.Items.Add(extraSkill);menu.Items.Add(interactions);
            menu.Opened+=delegate{RecordPetInteraction();firstSkill.Header=Skin.SpecialAction;extraSkill.Header=AdditionalInteractions.SpecialName(Skin);extraSkill.Visibility=AdditionalInteractions.Has(Skin,"special2")?Visibility.Visible:Visibility.Collapsed;};
            menu.Opened+=delegate {CancelPendingClick();LocalizedUi.Set(sleep,"Header",()=>(interaction.IsSleeping ? TextResources.Get("petWindow.createMenu.headerInteractionIsSleeping") : TextResources.Get("petWindow.createMenu.headerInteractionIsSleeping.alternativeA")));interactions.IsEnabled=!IsUpdating;};
            var pause=LocalizedUi.With(new MenuItem { Header=TextResources.Get("petWindow.createMenu.header.alternativeD"),IsCheckable=true },"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeD")));
            pause.Click+=delegate { SetPaused(pause.IsChecked); }; menu.Items.Add(pause);
            var follow=LocalizedUi.With(new MenuItem { Header=TextResources.Get("petWindow.createMenu.header.alternativeE"),IsCheckable=true },"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeE")));
            follow.Click+=delegate { Settings.FollowCursor=follow.IsChecked; ApplySettings(); }; menu.Items.Add(follow);
            var wander=LocalizedUi.With(new MenuItem { Header=TextResources.Get("petWindow.createMenu.header.alternativeF"),IsCheckable=true },"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeF")));
            wander.Click+=delegate { Settings.Wander=wander.IsChecked; ApplySettings(); }; menu.Items.Add(wander);
            var top=LocalizedUi.With(new MenuItem { Header=TextResources.Get("petWindow.createMenu.header.alternativeG"),IsCheckable=true },"Header",()=>(TextResources.Get("petWindow.createMenu.header.alternativeG")));
            top.Click+=delegate { Settings.Topmost=top.IsChecked; ApplySettings(); }; menu.Items.Add(top);
            menu.Opened+=delegate { pause.IsChecked=Paused; follow.IsChecked=Settings.FollowCursor; wander.IsChecked=Settings.Wander; top.IsChecked=Settings.Topmost; };
            menu.Items.Add(new Separator()); AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu.alternativeC"),ReturnHome); AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu.alternativeD"),HidePet); AddMenu(menu,()=>TextResources.Get("petWindow.createMenu.addMenu.alternativeE"),Close);
            return menu;
        }
        private void RefreshAppearanceMenu(MenuItem menu)
        {
            menu.Items.Clear();
            foreach(var skin in Catalog.Skins)
            {
                SkinDefinition selected=skin;
                var item=LocalizedUi.With(new MenuItem{Header=skin.DisplayName,IsCheckable=true,IsChecked=skin.PickerKey==Skin.PickerKey,IsEnabled=!DialogueBusy && (preferences==null || !preferences.HasUnsavedEdits),Tag=skin.PickerKey},"Header",()=>(skin.DisplayName));
                item.Icon=new Image{Source=SkinCatalog.GetAvatar(skin),Width=28,Height=28,Stretch=Stretch.Uniform,Clip=new RectangleGeometry(new Rect(0,0,28,28),5.6,5.6)};
                item.Click+=async delegate{await RequestSkinAsync(selected,CompanionSelectionOrigin.PassiveMenu,null);foreach(MenuItem entry in menu.Items)entry.IsChecked=(string)entry.Tag==Skin.PickerKey;};menu.Items.Add(item);
            }
        }
        private static void AddMenu(ContextMenu menu,Func<string> text,Action action)
        { var item=LocalizedUi.With(new MenuItem { Header=text() },"Header",text); item.Click+=delegate { action(); }; menu.Items.Add(item); }
        private void AddInteractionMenu(MenuItem menu,Func<string> text,string action)
        {var item=LocalizedUi.With(new MenuItem {Header=text()},"Header",text);item.Click+=delegate {PlayUserInteraction(action);};menu.Items.Add(item);}
        private void Tick(object sender,EventArgs args)
        {
            ProbeKeepsakeFrame();
            if(closing) return;
            TryStartOfficialStartup();TryApplyDeferredOfficial();RetireOfficialSources();
            if(wake!=null && wake.WaitOne(0)) { RestorePet(); ShowSettings(); }
            double now=watch.Elapsed.TotalSeconds;
            RefreshHoliday();
            PollVisibility();
            ConversationChanged();
            if(now-lastGreetingProbe>=1)
            {
                lastGreetingProbe=now;
                ProbeGreetings(DateTime.UtcNow,DesktopInterop.ForegroundIsFullScreen(handle));
                ProbeAutoSleep(now,DesktopInterop.UserIdleSeconds());
            }
        }
        private void ProbeGreetings(DateTime now,bool fullscreen)
        {
            bool allowed=GreetingAllowed(fullscreen,false);
            bool wasObservationPreview=ObservationGreetingPreviewActive;
            if(greetingRequest!=null && !GreetingAllowed(fullscreen,greetingPreview))CancelPendingGreeting();
            if(fullscreen && greeting!=null && greeting.IsVisible)greeting.Hide();
            if(wasObservationPreview)return;
            if(greetingSchedule.TryTake(now,allowed && greetingRequest==null))ShowGreeting();
        }
        private void RecordPetInteraction(){InvalidateObservation();if(idleSleep!=null)idleSleep.Touch(watch.Elapsed.TotalSeconds);}
        internal bool ProbeAutoSleep(double now,double systemIdle)
        {
            bool allowed=!closing && IsPetVisible && !Paused && !dragging && !walking && !interaction.Active && !HolidayPlaying && !holidayTransition.Active && Animation.State=="idle" &&
                !DialogueBusy && !DictationActive && !HasQueuedMessages && !GuideActive && !sessionLocked &&
                !clickTimer.IsEnabled && (ContextMenu==null || !ContextMenu.IsOpen) && !trayMenu.Visible && (palette==null || !palette.IsVisible) &&
                !WindowInUse(quick) && !WindowInUse(chat) && !WindowInUse(preferences==null?null:preferences.HostWindow) && (updates==null || !updates.HasRestartCountdown) && greetingRequest==null;
            if(!idleSleep.TrySleep(now,systemIdle,allowed,Settings.AutoSleepEnabled))return false;
            StartInteraction("sleeping");return true;
        }
        private bool GreetingAllowed(bool fullscreen,bool preview)
        {
            return !closing && !Settings.QuietMode && (preview || Settings.GreetingEnabled) && (preview || !RelationshipNoticeVisible) && IsPetVisible && !Paused && !dragging && !walking && !interaction.Active && !HolidayPlaying && !holidayTransition.Active && !clickTimer.IsEnabled && !sessionLocked && !DialogueBusy && !DictationActive && !HasQueuedMessages && (!GuideActive || (preview && guide.TargetName=="GreetingEnabled")) && (updates==null || !updates.HasRestartCountdown) &&
                (ContextMenu==null || !ContextMenu.IsOpen) && !trayMenu.Visible && (palette==null || !palette.IsVisible) &&
                !ProactiveWindowsVisible() && !WindowInUse(quick) && (!WindowInUse(chat) || (preview && preferences!=null && Object.ReferenceEquals(preferences.HostWindow,chat))) && (preview || !WindowInUse(preferences==null?null:preferences.HostWindow)) && !fullscreen;
        }
        private static bool WindowInUse(Window window){return window!=null && window.IsVisible && window.WindowState!=WindowState.Minimized;}
        private void RenderFrame(object sender,EventArgs args)
        {
            if(closing || !IsVisible || (!petDisplayed && !visibilityMist.Active))return;
            double now=watch.Elapsed.TotalSeconds;
            if(now+.002<nextRender) return;
            // Fixed deadlines avoid falling to 48 Hz on a 144 Hz monitor.
            nextRender+=(Math.Floor(Math.Max(0,now-nextRender)*60)+1)/60;
            double delta=Math.Min(.2,Math.Max(0,now-previousTick)); previousTick=now;
            if(visibilityMist.Active)AdvanceVisibilityMist(delta);
            if(companionSwitchMist.Active)
            {
                if(CanAnimateCompanionSwitch){companionSwitchMist.Advance(delta);image.InvalidateVisual();}
                else FinishCompanionSwitchMist();
            }
            if(!petDisplayed)return;
            if((HolidayPlaying || holidayTransition.Active) && !HolidayCanAnimate)CancelHolidayEffects();
            if(Paused) return;
            if(HolidayPlaying)UpdateHover(DesktopInterop.Cursor());
            if(AdvanceHoliday(delta))return;
            if(quick!=null && quick.IsVisible)quick.FollowPet();
            Point cursor=DesktopInterop.Cursor(); if((cursor-lastCursor).Length>2) { lastCursor=cursor; lastCursorMove=now; }
            int beforeHover=interactionRevision;
            UpdateHover(cursor);
            bool manuallyRunning=AdvanceManualRun(delta);
            if(!manuallyRunning && !dragging && !interaction.Active && guideInteraction.Length==0) Wander(delta,now,cursor);
            if(dropMotion.Active)
            {
                dropMotion.Advance(Math.Min(delta,.125));var dropBounds=DesktopInterop.Bounds(handle);
                DesktopInterop.Move(handle,new Point(dropBounds.Left,dropMotion.Position));
                if(!dropMotion.Active)SavePosition();
            }
            bool interacting=interaction.Active;
            // New eight-pose actions must show every pose even if a UI frame is late.
            interaction.Advance(beforeHover!=interactionRevision?0:HolidayActionDelta(interaction.Name,originalInteraction,AdditionalInteractions.Has(Skin,interaction.Name)?Math.Min(delta,.125):delta));
            if(interacting && !interaction.Active){fallbackInteraction="";Animation.Play("idle",0);ConversationChanged();nextWalk=WanderSchedule.Next(now,random.NextDouble());}
            Animation.Advance(beforeHover!=interactionRevision?0:HolidayActionDelta(Animation.State,originalAction,AdditionalInteractions.Has(Skin,Animation.State)?Math.Min(delta,.125):delta)); UpdateFrame(delta);
        }
        internal void UpdateHover(Point cursor)
        {
            if(handle==IntPtr.Zero || shownRow<0 || shownCol<0)return;
            Rect bounds=DesktopInterop.Bounds(handle);bool inside=bounds.Contains(cursor),solid=false;
            if(!inside && Holidays!=null)Holidays.LeaveHover();
            if(inside && bounds.Width>0 && bounds.Height>0)
            {
                int width=shownMotion!=null?shownMotion.Width:shownSupplemental?interactionAtlas.FrameWidth:atlas.CellWidth,height=shownMotion!=null?shownMotion.Height:shownSupplemental?interactionAtlas.FrameHeight:atlas.CellHeight;
                int x=(int)Math.Floor((cursor.X-bounds.Left)/bounds.Width*width-shownOffset.X*width/480),y=(int)Math.Floor((cursor.Y-bounds.Top)/bounds.Height*height-shownOffset.Y*height/520);if(shownMirrored)x=width-1-x;
                solid=(shownMotion!=null?shownMotion.AlphaAt(shownSample,x,y):shownSupplemental?interactionAtlas.AlphaAt(shownRow,shownCol,x,y):atlas.AlphaAt(shownRow,shownCol,x,y))>=24;
            }
            bool allowed=!Paused && !dragging && !walking && !interaction.Active && !ObservationGreetingPreviewOwnsMotion && !HolidayPlaying && !holidayTransition.Active && !IsUpdating && !GuideActive && !Settings.ClickThrough && !clickTimer.IsEnabled && (Animation.State=="idle" || DialogueBusy) && (ContextMenu==null || !ContextMenu.IsOpen) && (palette==null || !palette.IsVisible);
            if(hover.Update(solid && DesktopInterop.IsWindowAtPoint(handle,cursor),inside,allowed))
            {
                if(TryHolidayHover()){nextWalk=WanderSchedule.Next(watch.Elapsed.TotalSeconds,random.NextDouble());return;}
                var choices=HoverActions.Choices(Skin,HolidayHoverActions,DateTime.Now);
                choices[random.Next(choices.Count)].Play(this);nextWalk=WanderSchedule.Next(watch.Elapsed.TotalSeconds,random.NextDouble());
            }
        }
        private void Wander(double delta,double now,Point cursor)
        {
            if(interaction.Active || ObservationGreetingPreviewOwnsMotion)return;
            if(Settings.QuietMode || Settings.LockPosition){if(walking){walking=false;Animation.Play("idle",0);SavePosition();}return;}
            if(DialogueBusy || (quick!=null && quick.IsVisible)) return;
            if(!Settings.Wander && walking) { walking=false; Animation.Play("idle",0); SavePosition(); }
            if(walking)
            {
                Rect bounds=DesktopInterop.Bounds(handle),area=DesktopInterop.WorkArea(handle);
                walkTarget=PetMath.ClampPosition(walkTarget,bounds.Top,bounds.Width,bounds.Height,area).X;
                double dx=walkTarget-bounds.Left;
                double step=70*delta*Settings.Scale;
                if(Math.Abs(dx)<=step) { DesktopInterop.Move(handle,new Point(walkTarget,bounds.Top)); walking=false; Animation.Play("idle",0); SavePosition(); nextWalk=WanderSchedule.Next(now,random.NextDouble()); }
                else DesktopInterop.Move(handle,new Point(bounds.Left+Math.Sign(dx)*step,bounds.Top));
                return;
            }
            if(Settings.Wander && Animation.State=="idle" && now>=nextWalk && !IsMouseOver && (preferences==null || !preferences.IsVisible))
            {
                Rect bounds=DesktopInterop.Bounds(handle),area=DesktopInterop.WorkArea(handle);
                double desired=bounds.Left+(random.Next(2)==0 ? -1 : 1)*(80+random.Next(120));
                walkTarget=PetMath.ClampPosition(desired,bounds.Top,bounds.Width,bounds.Height,area).X;
                if(Math.Abs(walkTarget-bounds.Left)>10) {DismissGreeting();walking=true; Animation.Play(walkTarget>bounds.Left ? "running-right" : "running-left",0); }
                nextWalk=WanderSchedule.Next(now,random.NextDouble());
            }
        }
        private void UpdateFrame(double delta=0)
        {
            if(holidayAssets!=null && TryHolidayFrame())return;
            var extra=additionalInteractions.Get(Skin,interaction.Active?interaction.Name+(originalInteraction?"-original":""):Animation.State+(originalAction && AdditionalInteractions.HasOriginal(Skin,Animation.State)?"-original":""));
            if(extra!=null)
            {
                int sample=extra.Sample(interaction.Active?interaction.Elapsed:Animation.Elapsed);
                if(shownMotion==extra && shownSample==sample && shownWidth==Width && shownHeight==Height)return;
                WpfPreparedCompanion.PinFrame(extra);shownMotion=extra;shownSample=sample;shownRow=interaction.Active?interaction.Row:Animation.Row;shownCol=sample;shownSupplemental=interaction.Active;
                shownMirrored=false;shownOffset=new Point();shownWidth=Width;shownHeight=Height;gazeActive=false;
                image.RenderTransform=Transform.Identity;image.Source=extra.Frame(sample);return;
            }
            bool supplemental=interaction.Active && (interactionAtlas!=null || Skin.Illustrated);
            if(interaction.Active && !supplemental && fallbackInteraction!=interaction.Name)
            {
                fallbackInteraction=interaction.Name;
                string fallback=fallbackInteraction=="poked" ? "failed" : fallbackInteraction=="happy" || fallbackInteraction=="special" || fallbackInteraction=="landing" ? "jumping" : fallbackInteraction=="lifted" || fallbackInteraction=="sleeping" ? "waiting" : "waving";
                Animation.Play(fallback,0);
            }
            int row=Animation.Row,col=Animation.Frame;
            if(supplemental){row=interaction.Row;col=interaction.Frame;gazeActive=false;}
            else if(!interaction.Active && !Paused && !dragging && !walking && !hover.Active && Settings.FollowCursor && Animation.State=="idle" && handle!=IntPtr.Zero && watch.Elapsed.TotalSeconds-lastCursorMove<1.4)
            {
                Rect bounds=DesktopInterop.Bounds(handle); Point cursor=DesktopInterop.Cursor();
                double dx=cursor.X-(bounds.X+bounds.Width*.5),dy=cursor.Y-(bounds.Y+bounds.Height*.4);
                if(!gazeActive) { gaze.Reset(8); gazeActive=true; }
                int exact=PetMath.LookDirection(dx,dy);if(exact>=0)gaze.Reset(exact);
                int direction=gaze.Frame(atlas.FrameMultiplier),columns=8*atlas.FrameMultiplier;
                row=9+direction/columns; col=direction%columns;
            }
            else gazeActive=false;
            // Quiet sidecars follow the gaze decision above and are already aligned.
            // Other built-in actions retain their legacy atlas offsets and cadence.
            if(row<9 && (Skin.Illustrated || !supplemental && row==0 && AdditionalInteractions.Quiet(Skin,"idle",true)!=null)) {
                if(motion==null || !ReferenceEquals(motionSkin,Skin)){motion=new SmoothMotion(Skin);motionSkin=Skin;}
                var clip=motion.Get(supplemental?11+row:row);
                if(clip!=null) {
                    int sample=clip.Sample(supplemental?interaction.Elapsed:Animation.Elapsed);
                    if(shownMotion==clip && shownSample==sample && shownWidth==Width && shownHeight==Height)return;
                    WpfPreparedCompanion.PinFrame(clip);shownMotion=clip;shownSample=sample;shownRow=row;shownCol=col;shownSupplemental=supplemental;
                    shownMirrored=false;shownOffset=new Point();shownWidth=Width;shownHeight=Height;
                    image.RenderTransform=Transform.Identity;image.Source=clip.Frame(sample);return;
                }
            }
            bool wasMotion=shownMotion!=null;WpfPreparedCompanion.PinFrame(null);shownMotion=null;shownSample=-1;
            bool mirrored=!supplemental && Skin.MirrorsAction(row);
            if(!supplemental){col=Skin.ActionFrame(row,col);row=Skin.ActionRow(row);}
            if(!wasMotion && row==shownRow && col==shownCol && mirrored==shownMirrored && supplemental==shownSupplemental && shownWidth==Width && shownHeight==Height) return;
            shownRow=row; shownCol=col;shownMirrored=mirrored;shownSupplemental=supplemental;shownWidth=Width;shownHeight=Height;
            shownOffset=!supplemental && Skin.Embedded ? SpriteAlignment.Offset(Skin.BuiltinCharacterId??Skin.Id,row,col,mirrored) : new Point();
            image.RenderTransformOrigin=new Point(.5,.5);
            if(!mirrored && shownOffset.X==0 && shownOffset.Y==0)image.RenderTransform=Transform.Identity;
            else
            {
                var transform=new TransformGroup();
                if(mirrored)transform.Children.Add(new ScaleTransform(-1,1));
                if(shownOffset.X!=0 || shownOffset.Y!=0)transform.Children.Add(new TranslateTransform(shownOffset.X*Width/480,shownOffset.Y*Height/520));
                transform.Freeze();image.RenderTransform=transform;
            }
            image.Source=supplemental ? interactionAtlas.GetFrame(row,col) : atlas.GetFrame(row,col);
        }
        private void BeginDrag(object sender,MouseButtonEventArgs args)
        {
            if(closing || IsUpdating || (GuideActive && guideInteraction!="drag" && guideInteraction!="click" && guideInteraction!="double-click")){args.Handled=true;return;}
            CancelHolidayEffects();
            if(args.ClickCount==2) {CancelInteraction();UpdateFrame();ShowQuickChat();if(quick!=null && quick.IsVisible && call==null)NotifyGuideInteraction("double-click");args.Handled=true;return;}
            if(dropMotion.Active){dropMotion.Cancel();SavePosition();}
            RecordPetInteraction();
            CancelPendingClick();DismissGreeting();
            StopManualRun();walking=false; dragStart=DesktopInterop.Cursor(); Rect bounds=DesktopInterop.Bounds(handle); windowStart=bounds.TopLeft;
            pendingHeadClick=dragStart.Y-bounds.Top<bounds.Height*.55;
            moved=false;dragDisplaced=false;dragging=true;image.CaptureMouse();args.Handled=true;
        }
        private void Drag(object sender,MouseEventArgs args)
        {
            if(closing || IsUpdating || (GuideActive && guideInteraction!="drag") || (Settings.LockPosition && guideInteraction!="drag") || !dragging || args.LeftButton!=MouseButtonState.Pressed) return;
            Point cursor=DesktopInterop.Cursor(); Vector delta=cursor-dragStart;
            if(!moved && Math.Abs(delta.X)<Forms.SystemInformation.DragSize.Width/2d && Math.Abs(delta.Y)<Forms.SystemInformation.DragSize.Height/2d) return;
            if(!moved){moved=true;if(!Paused)StartInteraction("lifted");}
            Rect bounds=DesktopInterop.Bounds(handle); Rect area=DesktopInterop.WorkArea(cursor);
            DesktopInterop.Move(handle,PetMath.ClampPosition(windowStart.X+delta.X,windowStart.Y+delta.Y,bounds.Width,bounds.Height,area));
            if((DesktopInterop.Bounds(handle).TopLeft-bounds.TopLeft).Length>0)dragDisplaced=true;
            if(quick!=null && quick.IsVisible)quick.FollowPet();
        }
        private void EndDrag(object sender,MouseButtonEventArgs args)
        {
            if(!dragging) return; bool originalDrop=originalInteraction;dragging=false; image.ReleaseMouseCapture(); SavePosition();
            if(moved)
            {
                if(dropReaction==null)dropReaction=new DropReaction(random.NextDouble);
                bool stumble=dropReaction.TryStumble(dragDisplaced,!Paused && Settings.StumbleEnabled && !IsUpdating && !GuideActive,AdditionalInteractions.Supports(Skin),watch.Elapsed.TotalSeconds);
                if(!Paused)
                {
                    PlayInteraction(stumble?"stumble":"landing",originalDrop);
                    var dropBounds=DesktopInterop.Bounds(handle);var dropArea=DesktopInterop.WorkArea(handle);
                    dropMotion.Start(dropBounds.Top,dropBounds.Height,dropArea.Bottom);
                }
                if((DesktopInterop.Bounds(handle).TopLeft-windowStart).Length>2)NotifyGuideInteraction("drag");
            }
            else if(!closing && !Paused && !IsUpdating && (!GuideActive || guideInteraction=="click")){clickTimer.Interval=TimeSpan.FromMilliseconds(Forms.SystemInformation.DoubleClickTime);clickTimer.Start();}
            args.Handled=true;
        }
        private IntPtr WindowMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam,ref bool handled)
        {
            if(message==0x312 && hotkeys!=null){string action=hotkeys.ActionForId(wParam.ToInt32());if(action!=null){handled=true;Dispatcher.BeginInvoke(new Action(delegate {if(closing || IsUpdating || hotkeyCaptureDepth>0 || ReturnToGuide())return;if(action=="quick")ShowQuickChat();else if(action=="hide"){if(visibility.UserVisible)HidePet();else RestorePet();}else if(action=="quiet")SetQuietMode(!Settings.QuietMode);else if(action=="passthrough")SetClickThrough(!Settings.ClickThrough);}));return IntPtr.Zero;}}
            if(message==0x21) { handled=true; return new IntPtr(3); }
            if(message==0x84 && !dragging)
            {
                if(!IsPetVisible || visibilityMist.SpriteOpacity==0){handled=true;return new IntPtr(-1);}
                long p=lParam.ToInt64(); int x=(short)(p&0xffff),y=(short)((p>>16)&0xffff); Rect b=DesktopInterop.Bounds(hwnd);
                if(b.Width<=0 || b.Height<=0)return IntPtr.Zero;
                int width=shownMotion!=null?shownMotion.Width:shownSupplemental ? interactionAtlas.FrameWidth : atlas.CellWidth,height=shownMotion!=null?shownMotion.Height:shownSupplemental ? interactionAtlas.FrameHeight : atlas.CellHeight;
                int sx=(int)Math.Floor((x-b.Left)/b.Width*width-shownOffset.X*width/480),sy=(int)Math.Floor((y-b.Top)/b.Height*height-shownOffset.Y*height/520);
                if(shownMirrored)sx=width-1-sx;
                byte alpha=shownMotion!=null?shownMotion.AlphaAt(shownSample,sx,sy):shownSupplemental ? interactionAtlas.AlphaAt(Math.Max(0,shownRow),Math.Max(0,shownCol),sx,sy) : atlas.AlphaAt(Math.Max(0,shownRow),Math.Max(0,shownCol),sx,sy);
                if(alpha<12) { handled=true; return new IntPtr(-1); }
            }
            if(message==0x7e || message==0x2e0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate { if(!closing) DesktopInterop.ClampWindow(handle); }));
            return IntPtr.Zero;
        }
        public void PlayUserAction(string state,double duration)
        {if(closing || IsUpdating || !AnimationPlayer.States.Contains(state))return;PlayAction(state,duration);RecordRelationshipInteraction(true);}
        public void PlayUserInteraction(string name)
        {if(closing || IsUpdating || name=="special2"&&!AdditionalInteractions.Has(Skin,name))return;bool waking=name=="wake"&&interaction.IsSleeping;PlayInteraction(name);RecordRelationshipInteraction(interaction.Active || waking);}
        public void PlayAction(string state,double duration)
        { if(closing || IsUpdating)return;RecordPetInteraction();CancelInteraction();originalAction=AdditionalInteractions.HasOriginal(Skin,state) && random.Next(2)==0;manualActionUntil=watch.Elapsed.TotalSeconds+Math.Max(3,duration);interactionRevision++;walking=false; Paused=false;nextWalk=WanderSchedule.Next(watch.Elapsed.TotalSeconds,random.NextDouble()); Animation.Play(state,duration);StartManualRun(state,duration);previousTick=watch.Elapsed.TotalSeconds; UpdateFrame(); if(preferences!=null) preferences.RefreshState(); }
        public void PlayInteraction(string name)
        { PlayInteraction(name,null); }
        private void PlayInteraction(string name,bool? originalStyle)
        {
            if(closing || IsUpdating)return;
            RecordPetInteraction();
            if((name=="stumble" || name=="special2") && !AdditionalInteractions.Has(Skin,name)){if(name=="special2")return;name="landing";}
            CancelInteraction();StartInteraction(name,originalStyle);
        }
        public ImageSource GetActionPreview(string action,bool isInteraction)
        {
            var dressed=HolidayPreview(action,isInteraction);if(dressed!=null)return dressed;
            var extra=additionalInteractions.Get(Skin,action+(isInteraction && interaction.Name==action && originalInteraction?"-original":""));
            if(extra!=null)return extra.Frame(3);
            int motionRow=Array.IndexOf(isInteraction?new[]{"lifted","landing","petting","poked","feeding","happy","sleeping","special"}:AnimationPlayer.States,action);
            if(motionRow>=0 && (Skin.Illustrated || !isInteraction && action=="idle" && AdditionalInteractions.Quiet(Skin,action,true)!=null)) {
                if(motion==null || !ReferenceEquals(motionSkin,Skin)){motion=new SmoothMotion(Skin);motionSkin=Skin;}
                var clip=motion.Get(isInteraction?11+motionRow:motionRow);
                if(clip!=null)return clip.Frame(clip.Count/2);
            }
            if(isInteraction)
            {
                int row=Array.IndexOf(new[]{"lifted","landing","petting","poked","feeding","happy","sleeping","special"},action);
                if(row<0)return null;
                if(interactionAtlas!=null)return interactionAtlas.GetFrame(row,1);
                action=action=="poked"?"failed":action=="happy" || action=="special" || action=="landing"?"jumping":action=="lifted" || action=="sleeping"?"waiting":"waving";
            }
            int baseRow=Array.IndexOf(AnimationPlayer.States,action);if(baseRow<0)return null;
            int col=Skin.ActionFrame(baseRow,baseRow==1 || baseRow==2 || baseRow==4?2:0);bool mirrored=Skin.MirrorsAction(baseRow);baseRow=Skin.ActionRow(baseRow);
            BitmapSource frame=atlas.GetFrame(baseRow,col);
            if(mirrored){var flipped=new TransformedBitmap(frame,new ScaleTransform(-1,1));flipped.Freeze();return flipped;}
            return frame;
        }
        public void ShowActionPalette()
        {
            if(closing || IsUpdating || dragging || (GuideActive && guideInteraction!="wheel"))return;CancelPendingClick();DismissGreeting();
            RecordPetInteraction();
            if(palette==null){palette=new ActionPaletteWindow(this);palette.Closed+=delegate {palette=null;};}
            palette.ShowForPet();NotifyGuideInteraction("wheel-open");
        }
        private void StartInteraction(string name,bool? originalStyle=null)
        {
            interactionRevision++;
            originalInteraction=AdditionalInteractions.HasOriginal(Skin,name) && (originalStyle??random.Next(2)==0);
            interaction.ConfigureClips(Skin,originalInteraction,action=>ResolveHolidayClip(action,originalInteraction));
            CancelPendingClick();DismissGreeting();walking=false;Paused=false;fallbackInteraction="";
            Animation.Play("idle",0);interaction.Start(name);nextWalk=WanderSchedule.Next(watch.Elapsed.TotalSeconds,random.NextDouble());UpdateFrame();
            if(AdditionalInteractions.Has(Skin,name))previousTick=watch.Elapsed.TotalSeconds;
            if(preferences!=null)preferences.RefreshState();
        }
        private void CancelPendingClick(){if(clickTimer!=null)clickTimer.Stop();}
        private void CancelInteraction()
        {
            CancelHolidayEffects();
            StopManualRun();
            if(dropMotion.Active){dropMotion.Cancel();SavePosition();}
            CancelPendingClick();bool active=interaction.Active;interaction.Cancel();fallbackInteraction="";originalInteraction=false;
            dragging=false;moved=false;dragDisplaced=false;if(image!=null && image.IsMouseCaptured)image.ReleaseMouseCapture();
            if(active && Animation!=null)Animation.Play("idle",0);
        }
        public void SetPaused(bool value)
        { if(Paused!=value){RecordPetInteraction();DismissGreeting(true);}if(value)CancelInteraction();Paused=value; if(value && walking) { walking=false; Animation.Play("idle",0); SavePosition(); }UpdateFrame(); if(preferences!=null) preferences.RefreshState(); }
        public void ApplySettings()
        {ApplySettingsCore(true);}
        internal string ApplyRestoredPreferences()
        {
            pendingPreferences=null;if(preferenceSaves!=null)preferenceSaves.MarkSaved();
            Relationships.InvalidateFeedback();
            ThemeManager.Apply(Settings.ThemeMode);DismissGreeting(true);
            if(quietItem!=null)quietItem.IsChecked=Settings.QuietMode;
            if(clickThroughItem!=null)clickThroughItem.IsChecked=Settings.ClickThrough;
            string warning="";
            if(hotkeys!=null){hotkeys.Dispose();hotkeys=new HotkeyRegistry(handle);foreach(var pair in Settings.Hotkeys.Where(p=>ShortcutCatalog.All.Any(d=>d.Global&&d.Id==p.Key))){string error;if(!hotkeys.TryBind(pair.Key,pair.Value,out error))warning=error;}}
            HotkeyWarning=warning;ImageTasks.Concurrency=Settings.ImageGenerationConcurrency;UpdateVoiceVolume(Settings.Volume);
            ApplySettingsCore(false);RefreshChatArtworkOpacity();if(chat!=null)chat.RefreshAppearance();return warning;
        }
        void ApplySettingsCore(bool persist)
        {
            CancelHolidayEffects();
            StopManualRun();
            RecordPetInteraction();
            if(persist)Settings.Normalize();if((Settings.LockPosition || Settings.ClickThrough) && dragging){CancelInteraction();if(persist)SavePosition();}if(handle!=IntPtr.Zero)DesktopInterop.SetClickThrough(handle,Settings.ClickThrough || !petDisplayed);if((Settings.QuietMode || Settings.LockPosition) && walking){walking=false;Animation.Play("idle",0);}PollVisibility();
            ApplyScaleGeometry(persist);Topmost=Settings.Topmost;
            if(!Settings.Wander && walking) { walking=false; Animation.Play("idle",0); }
            UpdateFrame(); if(persist)SaveSettings(); if(preferences!=null) preferences.RefreshState();
        }
        private bool ActivateSkin(SkinDefinition skin)
        {
            RecordPetInteraction();
            if(Object.ReferenceEquals(skin,Skin))return true;
            if(preferences!=null && preferences.HasUnsavedEdits){Notice=TextResources.Get("petWindow.activateSkin.notice");preferences.ShowNotice(Notice);return false;}
            if(CompanionBusinessBusy){Notice=TextResources.Get("petWindow.activateSkin.notice.alternativeA");return false;}
            try
            {
                using(DataMaintenance.EnterActivity()){
                var replacement=skin.Load();var replacementInteractions=InteractionAtlas.LoadForSkin(skin);
                Relationships.InvalidateFeedback();if(palette!=null)palette.Close();if(call!=null)call.Close();CancelInteraction();System.Threading.Volatile.Write(ref activeProactiveCompanionId,"");atlas=replacement;interactionAtlas=replacementInteractions;Skin=skin;interaction.Configure(Skin);PersonaProfiles.Activate(Settings,skin.Id,skin.SystemPrompt,skin.VoiceRecommendations,skin.BuiltinCharacterId);ProactiveCompanionChanged(skin.Id);Settings.SelectedCompanionKey=skin.PickerKey;if(conversation!=null)conversation.SelectPersona(skin.Id);
                DismissGreeting(true);
                ApplyScaleGeometry(false);
                motion=null;motionSkin=null;shownMotion=null;shownSample=-1;shownRow=shownCol=-1; walking=false; gazeActive=false; Animation=Skin.CreateAnimation(atlas.FrameMultiplier);MergeOfficialHoliday(Skin);RefreshHoliday(); UpdateFrame();Relationships.EnqueueVisit(RelationshipCompanionId,IsPetVisible);
                LocalizedUi.Set(this,"Title",()=>(TextResources.Format("petWindow.activateSkin.titleSkinName",skin.DisplayName))); tray.Text=Title;
                if(quick!=null){var wasVisible=quick.IsVisible;quick.Close();if(wasVisible)ShowQuickChat();}
                if(chat!=null&&chat.IsPersonalConversation){Settings.AgentEnabled=false;var personal=Projects.QuickConversations.Concat(Projects.UnassignedConversations.Where(c=>c.Mode=="chat")).Where(c=>!c.Archived&&c.PetId==skin.Id).OrderByDescending(c=>c.LastOpenedUtcTicks).FirstOrDefault();if(personal==null)BeginDraftConversation(null);else OpenProjectConversation(Projects.QuickConversations.Contains(personal)?ProjectCatalogStore.QuickProject(Projects,Settings):ProjectCatalogStore.UnassignedProject(Projects,Settings),personal);}else if(chat!=null)chat.ReloadHistory();RefreshChatAppearance(); SaveSettings();if(preferences!=null)preferences.RefreshState(); return true;}
            }
            catch(Exception e)
            {
                if(!(e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException || e is NotSupportedException || e is System.IO.FileFormatException)) throw;
                Notice=TextResources.Get("petWindow.activateSkin.notice.alternativeB"); return false;
            }
        }
        public void ShowSettings()
        { ShowSettings(false); }
        public void ShowSettings(bool connections)
        {
            if(closing || IsUpdating || ReturnToGuide())return;RecordPetInteraction();DismissGreeting();
            var window=EnsureAppWindow();if(preferences==null){preferences=new SettingsPage(this);preferences.GuideRequested+=ShowOnboarding;}
            preferences.RefreshState();window.ShowSettingsPage(preferences);ShowAppWindow(window);if(connections)preferences.SelectConnections();
        }
        internal PetSettings ConversationSettings(ConversationSession session)
        {
            var workspace=ConversationModeWorkspace(session);
            if(workspace!=null)return workspace.EffectiveSettings();
            var cfg=Settings.Copy();
            cfg.AgentGoal="";
            if(!cfg.AgentEnabled)cfg.AgentPlanMode=false;
            ImageDescriptionOverride imageOverride;
            if(Projects.LegacyImageDescriptionOverrides.TryGetValue(session.PersonaId,out imageOverride))cfg.ImageDescriptionOverride=imageOverride.Copy();
            if(session.PermissionOverride!=null){cfg.AgentApprovalMode=session.PermissionOverride.Mode;cfg.AgentSandboxEnabled=session.PermissionOverride.Sandbox;}
            return cfg;
        }
        sealed class ImageDescriptionDraft {internal readonly System.Collections.Generic.Dictionary<string,ImageDescriptionOverride> Values=new System.Collections.Generic.Dictionary<string,ImageDescriptionOverride>();}
        System.Runtime.CompilerServices.ConditionalWeakTable<ConversationSession,ImageDescriptionDraft> imageDescriptionDrafts=new System.Runtime.CompilerServices.ConditionalWeakTable<ConversationSession,ImageDescriptionDraft>();
        static string ImageDescriptionDraftKey(ConversationWorkspace workspace,string persona){return workspace==null?"root:"+(persona??""):"workspace:"+workspace.Id;}
        void RemoveImageDescriptionDraft(ConversationSession session,ConversationWorkspace workspace,string persona)
        {ImageDescriptionDraft drafts;if(imageDescriptionDrafts.TryGetValue(session,out drafts)){drafts.Values.Remove(ImageDescriptionDraftKey(workspace,persona));if(drafts.Values.Count==0)imageDescriptionDrafts.Remove(session);}}
        internal ImageDescriptionOverride ConversationImageDescriptionDraft(ConversationSession session)
        {var workspace=Workspaces.OpenWorkspaces.FirstOrDefault(w=>Object.ReferenceEquals(w.Session,session));string persona=session.PersonaId;ImageDescriptionDraft drafts;ImageDescriptionOverride value;return imageDescriptionDrafts.TryGetValue(session,out drafts)&&drafts.Values.TryGetValue(ImageDescriptionDraftKey(workspace,persona),out value)?value:ConversationSettings(session).ImageDescriptionOverride;}
        internal void SetConversationImageDescription(ConversationSession session,ImageDescriptionOverride value)
        {var workspace=Workspaces.OpenWorkspaces.FirstOrDefault(w=>Object.ReferenceEquals(w.Session,session));SetConversationImageDescription(session,workspace,session.PersonaId,value);}
        internal void SetConversationImageDescription(ConversationSession session,ConversationWorkspace workspace,string persona,ImageDescriptionOverride value)
        {
            if(workspace!=null&&workspace.IsDisposed)throw new InvalidOperationException(TextResources.Get("conversationSession.clear.text"));
            var next=value==null?new ImageDescriptionOverride{Mode="inherit"}:value.Copy();var drafts=imageDescriptionDrafts.GetOrCreateValue(session);drafts.Values[ImageDescriptionDraftKey(workspace,persona)]=next;
            if(workspace!=null&&workspace.IsDraft){workspace.Definition.ImageDescriptionOverride=next;RemoveImageDescriptionDraft(session,workspace,persona);return;}
            ProjectStore.SaveImageDescriptionOverride(workspace==null?persona:null,workspace==null?null:workspace.Id,next);
            if(workspace==null){if(next.Mode=="inherit")Projects.RemoveLegacyImageDescriptionOverride(persona);else Projects.LegacyImageDescriptionOverrides[persona]=next.Copy();}
            else workspace.Definition.ImageDescriptionOverride=next.Copy();RemoveImageDescriptionDraft(session,workspace,persona);
        }
        internal void ClearImageDescriptionAfterHistory(ConversationSession session,ConversationWorkspace workspace,string persona)
        {
            if(workspace==null){ProjectStore.SaveImageDescriptionOverride(persona,null,null);Projects.RemoveLegacyImageDescriptionOverride(persona);}
            else if(workspace.IsDraft)workspace.Definition.ImageDescriptionOverride=null;
            else{ProjectStore.SaveImageDescriptionOverride(null,workspace.Id,null);workspace.Definition.ImageDescriptionOverride=null;}
            RemoveImageDescriptionDraft(session,workspace,persona);
        }
        internal void ClearAllImageDescriptionOverrides()
        {ProjectStore.ClearImageDescriptionOverrides();Projects.ClearImageDescriptionOverrides();foreach(var workspace in Workspaces.OpenWorkspaces)workspace.Definition.ImageDescriptionOverride=null;imageDescriptionDrafts=new System.Runtime.CompilerServices.ConditionalWeakTable<ConversationSession,ImageDescriptionDraft>();}
        ConversationWorkspace ConversationModeWorkspace(ConversationSession session)
        {
            return session==null?null:Workspaces.OpenWorkspaces.FirstOrDefault(w=>Object.ReferenceEquals(w.Session,session));
        }
        internal bool CanSelectDeepSeekWeb(ConversationSession session)
        {
            var workspace=ConversationModeWorkspace(session);
            return Settings.DeepSeekWebEnabled&&workspace!=null&&workspace.Definition.Mode!="work"&&!IsProactiveTransient(session);
        }
        internal bool ConfirmDeepSeekWebSource(ConversationSession session,Window owner,bool useWeb)
        {
            var workspace=ConversationModeWorkspace(session);
            if(workspace==null||workspace.Definition.Mode=="work")return false;
            if(workspace.UsesDeepSeekWeb==useWeb)return true;
            if(session.IsBusy||workspace.Queue.HasPending||workspace.Queue.IsRunning||Dictation.IsBusy)
                throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
            return !session.History.Messages.Any(message=>message.Role=="user"||message.Role=="assistant")||
                PermissionChangeDialog.Confirm(owner,TextResources.Get("deepSeekWeb.name"),TextResources.Get("deepSeekWeb.changeSource"));
        }
        internal ConversationSession SelectDeepSeekWebSource(ConversationSession session,Window owner,bool useWeb)
        {
            if(useWeb)DeepSeekWeb.RequireEnabled();
            var workspace=ConversationModeWorkspace(session);
            if(workspace==null||workspace.Definition.Mode=="work"||closing||IsUpdating)
                throw new ApiException(TextResources.Get("deepSeekWeb.unavailable"));
            bool fromQuick=ReferenceEquals(owner,quick)&&ReferenceEquals(workspace,quickWorkspace);
            if(workspace.UsesDeepSeekWeb!=useWeb)
            {
                using(session.EnterRequestActivity())
                {
                    if(session.IsBusy||workspace.Queue.HasPending||workspace.Queue.IsRunning||Dictation.IsBusy)
                        throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
                    if(session.History.Messages.Any(message=>message.Role=="user"||message.Role=="assistant"))
                    {
                        var full=owner as ChatWindow;
                        if(!fromQuick&&full==null)throw new ApiException(TextResources.Get("deepSeekWeb.unavailable"));
                        var next=fromQuick?CreateQuickChatDraft(useWeb):CreateDraftConversation(null,false,workspace.Definition.SectionId,true,useWeb);
                        next.Session.InputDraft=session.InputDraft;
                        session.InputDraft="";
                        if(fromQuick)
                        {
                            var files=quick.SnapshotPendingAttachments();
                            quick.Close();
                            AttachQuickChat(next);
                            quick.ReplacePendingAttachments(files);
                            ShowQuickChat();
                        }
                        else {conversationNavigationRevision++;full.SwitchWorkspace(next);}
                        workspace=next;
                    }
                    else SaveDeepSeekWebSource(workspace,useWeb);
                }
            }
            if(fromQuick&&Settings.QuickChatUsesDeepSeekWeb!=useWeb)
            {
                Settings.QuickChatUsesDeepSeekWeb=useWeb;
                SaveSettings();
            }
            return workspace.Session;
        }
        void SaveDeepSeekWebSource(ConversationWorkspace workspace,bool useWeb)
        {
            var definition=workspace.Definition;
            if(workspace.IsDraft){definition.UseDeepSeekWeb=useWeb;return;}
            var persisted=ProjectCatalogStore.AllConversations(Projects).SingleOrDefault(item=>item.Id==workspace.Id);
            if(persisted==null)throw new ApiException(TextResources.Get("deepSeekWeb.unavailable"));
            bool previous=persisted.UseDeepSeekWeb;
            persisted.UseDeepSeekWeb=useWeb;
            try{ProjectStore.Save(Projects);}catch{persisted.UseDeepSeekWeb=previous;throw;}
            definition.UseDeepSeekWeb=useWeb;
        }
        internal async Task ResumeDeepSeekWebSubmissionAsync(Func<Task<bool>> signIn,Action submit)
        {
            DeepSeekWeb.RequireEnabled();
            if(deepSeekWebSubmissionPending||DeepSeekWeb.Busy||Workspaces.OpenWorkspaces.Any(workspace=>{
                if(!workspace.UsesDeepSeekWeb)return false;
                var session=workspace.Session;
                var queue=workspace.Queue;
                return (session!=null&&session.IsBusy)||(queue!=null&&queue.IsRunning);
            }))
                throw new ApiException(TextResources.Get("deepSeekWeb.busy"));
            deepSeekWebSubmissionPending=true;
            try
            {
                if(await signIn())
                    await Dispatcher.InvokeAsync(()=>{
                        DeepSeekWeb.RequireEnabled();
                        submit();
                    },System.Windows.Threading.DispatcherPriority.Background);
            }
            finally {deepSeekWebSubmissionPending=false;}
        }
        internal void ValidateDeepSeekWebContinuation(ConversationSession session)
        {
            var workspace=ConversationModeWorkspace(session);
            if(workspace!=null)workspace.ValidateDeepSeekWebContinuation(DeepSeekWeb);
        }
        internal string ConversationWorkMode(ConversationSession session)
        {
            var workspace=ConversationModeWorkspace(session);
            return workspace==null?"":workspace.WorkMode;
        }
        internal string ConversationGoal(ConversationSession session)
        {
            var options=ConversationGoalOptions(session);
            return options==null?"":options.Goal;
        }
        internal ConversationWorkOptions ConversationGoalOptions(ConversationSession session)
        {
            var workspace=ConversationModeWorkspace(session);
            return workspace==null||!workspace.SupportsWorkOptions?null:workspace.Definition.WorkOptions;
        }
        internal void SetConversationPlanMode(ConversationSession session,bool enabled){SetConversationWorkMode(session,enabled?"plan":"");}
        internal Action SetConversationWorkMode(ConversationSession session,string mode)
        {
            return UpdateConversationWorkOptions(session,previous=>(previous??new ConversationWorkOptions(null,null)).WithMode(mode??""));
        }
        internal void SetConversationGoal(ConversationSession session,string goal)
        {
            UpdateConversationWorkOptions(session,previous=>(previous??new ConversationWorkOptions(null,null)).WithGoal(goal));
        }
        internal async System.Threading.Tasks.Task ChangeWorkspaceGoalAsync(ConversationSession session,ConversationWorkOptions expected,ConversationWorkOptions next)
        {
            if(expected==null||String.IsNullOrEmpty(expected.Goal))return;
            var workspace=ConversationModeWorkspace(session);
            if(workspace==null)return;
            if(UpdateConversationWorkOptions(session,previous=>ReferenceEquals(previous,expected)?next:null)==null)return;
            if(next.GoalPaused||next.Goal!=expected.Goal)await session.StopGoalAsync();
            workspace.Queue.OwnerChanged();
        }
        readonly object conversationWorkOptionsGate=new object();
        Action UpdateConversationWorkOptions(ConversationSession session,Func<ConversationWorkOptions,ConversationWorkOptions> change)
        {
            var workspace=ConversationModeWorkspace(session);
            if(workspace==null||!workspace.SupportsWorkOptions)return null;
            ConversationWorkOptions previous,options;
            using(session.EnterRequestActivity())lock(session.SynchronizationRoot)lock(conversationWorkOptionsGate)
            {
                previous=workspace.Definition.WorkOptions;
                options=change(previous);
                if(options==null||previous!=null&&previous.Mode==options.Mode&&previous.Goal==options.Goal&&
                    previous.GoalRevision==options.GoalRevision&&previous.GoalPaused==options.GoalPaused)return null;
                SaveWorkspaceWorkOptions(workspace,options);
            }
            RefreshChatAppearance();
            return delegate
            {
                if(workspace.IsDisposed||!ReferenceEquals(ConversationModeWorkspace(session),workspace))return;
                using(session.EnterRequestActivity())lock(session.SynchronizationRoot)lock(conversationWorkOptionsGate)
                {
                    if(!ReferenceEquals(workspace.Definition.WorkOptions,options))return;
                    SaveWorkspaceWorkOptions(workspace,previous);
                }
                RefreshChatAppearance();
            };
        }

        void SaveWorkspaceWorkOptions(ConversationWorkspace workspace,ConversationWorkOptions options)
        {
            if(workspace.IsDraft)
            {
                workspace.SaveDraftWorkOptions(options);
                return;
            }
            var target=ProjectCatalogStore.AllConversations(Projects).SingleOrDefault(conversation=>conversation.Id==workspace.Id);
            if(target==null)throw new InvalidOperationException(TextResources.Get("petWindow.prepareConversationSubmission.text"));
            ProjectStore.SaveConversationWorkOptions(workspace.Id,options);
            target.WorkOptions=options;
            workspace.Definition.WorkOptions=options;
        }
        public void ShowWorkSettings(){if(preferences!=null&&!preferences.CanChangeWorkSettingsProject(null)){ShowSettings();preferences.SelectWorkSettings();return;}editingProject=null;ShowWorkSettingsCore();}
        void ShowWorkSettingsCore(){if(ReturnToGuide())return;ShowSettings();if(preferences!=null)preferences.SelectWorkSettings();}

        public void EditProject(ProjectDefinition project)
        {
            if(project==null)return;var dialog=new NewProjectDialog(project);bool accepted=dialog.ShowDialog()==true;if(dialog.RemoveRequested){DeleteProject(project);return;}if(dialog.WorkSettingsRequested){if(preferences!=null&&!preferences.CanChangeWorkSettingsProject(project)){ShowSettings();preferences.SelectWorkSettings();return;}editingProject=project;ShowWorkSettingsCore();return;}if(!accepted)return;
            if(Workspaces.OpenWorkspaces.Any(w=>w.ProjectId==project.Id&&(w.Session.IsBusy||w.Queue.HasPending))){DialogUi.Alert(TextResources.Get("petWindow.editProject.messageBoxShow"),()=>TextResources.Get("petWindow.editProject.messageBoxShow.alternativeA"));return;}
            string name=project.Name,path=project.Workspace;
            var previousDirectories=project.AdditionalWorkDirectories==null?null:project.AdditionalWorkDirectories.ToList();
            try
            {
                using(Workspaces.BeginProjectConfigurationAsync(project.Id).GetAwaiter().GetResult()){
                    if(!TryChangeWorkBindings(new[]{project.Id},null,delegate{project.Name=dialog.ProjectName;ProjectCatalogStore.SetWorkDirectories(project,dialog.WorkDirectories);ProjectStore.Save(Projects);}))
                    {Notice=TextResources.Get("petWindow.moveConversation.notice");return;}
                }
            }
            catch(Exception error){project.Name=name;project.Workspace=path;project.AdditionalWorkDirectories=previousDirectories;ShowProjectSaveError(error);return;}
            foreach(var workspace in Workspaces.OpenWorkspaces.Where(w=>w.ProjectId==project.Id))workspace.FollowProject(project);NotifyProjectsChanged();RefreshChatAppearance();
        }
        public void ArchiveProject(ProjectDefinition project)
        {
            if(project==null)return;bool wasCurrent=chat!=null && project.Conversations.Any(c=>c.Id==chat.ConversationId);project.Archived=true;foreach(var conversation in project.Conversations)conversation.Status="idle";SaveProjectsAfterChange(project.Id);CloseProjectWorkspaces(project.Id);if(wasCurrent)SwitchToAvailableConversation(null);
        }
        public void RestoreProject(ProjectDefinition project)
        {
            if(project==null)return;project.Archived=false;SaveProjectsAfterChange(null);if(chat!=null)chat.RefreshAppearance();
        }
        public void ArchiveConversation(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null || conversation==null)return;bool wasCurrent=chat!=null && chat.ConversationId==conversation.Id;conversation.Archived=true;conversation.Status="idle";SaveProjectsAfterChange(null);CloseConversationWorkspace(conversation.Id);if(wasCurrent)SwitchToAvailableConversation(null);
        }
        public void RestoreConversation(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null || conversation==null)return;conversation.Archived=false;SaveProjectsAfterChange(null);if(chat!=null)chat.RefreshAppearance();
        }
        public async void DeleteProject(ProjectDefinition project)
        {
            if(project==null)return;
            if(new DeleteConversationDialog(project.Name,titleText:()=>TextResources.Get("petWindow.deleteProject.messageBoxShow.alternativeA"),descriptionText:()=>TextResources.Format("petWindow.deleteProject.messageBoxShow",project.Name)).ShowDialog()!=true)return;
            try{await DeleteProjectAsync(project);}catch(Exception error){new DeleteConversationDialog(project.Name,AgentJobUiText.Error(error),titleText:()=>TextResources.Get("petWindow.deleteProject.messageBoxShow.alternativeA")).ShowDialog();}
        }
        internal Task DeleteProjectAsync(ProjectDefinition project)
        {
            if(project==null)return Task.FromResult(0);
            return ChangeWorkBindingsAsync(new[]{project.Id},null,async delegate
            {
                if(!Projects.Projects.Contains(project))return;
                bool wasCurrent=chat!=null&&project.Conversations.Any(c=>c.Id==chat.ConversationId);
                foreach(var workspace in Workspaces.AllOwnedWorkspaces.Where(w=>w.ProjectId==project.Id).ToArray())await Workspaces.CloseWorkspaceAsync(workspace.Id);
                int index=Projects.Projects.IndexOf(project);string active=Projects.ActiveProjectId;Projects.Projects.RemoveAt(index);
                if(active==project.Id){var next=Projects.Projects.FirstOrDefault(p=>!p.Archived);Projects.ActiveProjectId=next==null?"":next.Id;}
                try{ProjectStore.Save(Projects);}catch{Projects.Projects.Insert(index,project);Projects.ActiveProjectId=active;throw;}
                if(editingProject!=null&&editingProject.Id==project.Id)editingProject=null;
                await Task.Run(()=>DeleteProjectData(project));if(wasCurrent)SwitchToAvailableConversation(null);NotifyProjectsChanged();
            });
        }
        public async void DeleteConversation(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null||conversation==null)return;
            var dialog=new DeleteConversationDialog(conversation.Name);if(dialog.ShowDialog()!=true)return;
            try{await DeleteConversationAsync(project,conversation);}
            catch(Exception error){new DeleteConversationDialog(conversation.Name,TextResources.Format("petWindow.deleteConversation.deleteConversationDialog",AgentJobUiText.Error(error))).ShowDialog();}
        }
        internal Task DeleteConversationAsync(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null||conversation==null)return Task.FromResult(0);
            return ChangeWorkBindingsAsync(new[]{project.Id},conversation.Id,async delegate
            {
                int index=project.Conversations.IndexOf(conversation);if(index<0)return;
                bool wasCurrent=chat!=null&&chat.ConversationId==conversation.Id;
                try{await Workspaces.CloseWorkspaceAsync(conversation.Id);}catch(Exception error){throw new IOException(TextResources.Format("petWindow.deleteConversation.deleteConversationDialog.alternativeA",error.Message),error);}
                project.Conversations.RemoveAt(index);
                try{ProjectStore.Save(Projects);}catch{project.Conversations.Insert(Math.Min(index,project.Conversations.Count),conversation);throw;}
                if(quickWorkspace!=null&&quickWorkspace.Id==conversation.Id&&quick!=null)quick.Close();
                await Task.Run(()=>DeleteConversationData(project.Id,conversation.Id));
                if(wasCurrent)SwitchToAvailableConversation(null);NotifyProjectsChanged();
            });
        }
        void SaveProjectsAfterChange(string removedProjectId)
        {
            if(!String.IsNullOrEmpty(removedProjectId) && Projects.ActiveProjectId==removedProjectId){var nextProject=Projects.Projects.FirstOrDefault(p=>!p.Archived);Projects.ActiveProjectId=nextProject==null?"":nextProject.Id;}try{ProjectStore.Save(Projects);}catch(Exception error){ShowProjectSaveError(error);}
        }
        void CloseProjectWorkspaces(string projectId)
        {
            foreach(var workspace in Workspaces.OpenWorkspaces.Where(w=>w.ProjectId==projectId).ToArray())CloseConversationWorkspace(workspace.Id);
        }
        void CloseConversationWorkspace(string conversationId)
        {
            var workspace=Workspaces.OpenWorkspaces.FirstOrDefault(w=>w.Id==conversationId);if(workspace!=null)try{Workspaces.CloseWorkspaceAsync(workspace.Id).GetAwaiter().GetResult();}catch(Exception){}
        }
        void DeleteProjectData(ProjectDefinition project)
        {
            foreach(var conversation in project.Conversations)DeleteConversationData(project.Id,conversation.Id);
            DeleteDataDirectory(Path.Combine(Store.DirectoryPath,"projects",project.Id));
        }
        void DeleteConversationData(string projectId,string conversationId)
        {
            DeleteDataDirectory(Path.Combine(Store.DirectoryPath,"projects",projectId,"chats",conversationId));
            DeleteDataDirectory(Path.Combine(Store.DirectoryPath,"conversations",conversationId));
        }
        void DeleteDataDirectory(string path)
        {
            try{string root=Path.GetFullPath(Path.Combine(Store.DirectoryPath,"projects"));string target=Path.GetFullPath(path);string conversations=Path.GetFullPath(Path.Combine(Store.DirectoryPath,"conversations"));if((target.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase) || target.StartsWith(conversations+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)) && Directory.Exists(target))Directory.Delete(target,true);}catch(Exception){}
        }
        void SwitchToAvailableConversation(string removedId)
        {
            if(chat==null)return;var project=Projects.Projects.FirstOrDefault(p=>!p.Archived && p.Conversations.Any(c=>!c.Archived));if(project!=null){var conversation=project.Conversations.FirstOrDefault(c=>!c.Archived);if(conversation!=null){OpenProjectConversation(project,conversation);return;}}if(chat!=null)BeginDraftConversation(null);
        }        public void RenameProject(ProjectDefinition project)
        {
            if(project==null)return;var dialog=new ConversationRenameDialog(project.Name,TextResources.Get("petWindow.renameProject.dialogConversationRenameDialog"),TextResources.Get("petWindow.renameProject.dialogConversationRenameDialog.alternativeA"));if(dialog.ShowDialog()!=true)return;var name=dialog.ConversationName;if(name.Length<1 || name.Length>80)return;project.Name=name;try{ProjectStore.Save(Projects);}catch(Exception error){ShowProjectSaveError(error);return;}if(chat!=null)chat.RefreshAppearance();
        }
        public void RenameConversation(ProjectDefinition project,ConversationDefinition conversation)
        {
            if(project==null || conversation==null)return;var dialog=new ConversationRenameDialog(conversation.Name);if(dialog.ShowDialog()!=true)return;var name=dialog.ConversationName;if(name.Length<1 || name.Length>80)return;
            conversation.Name=name;conversation.NameEdited=true;conversation.LastOpenedUtcTicks=DateTime.UtcNow.Ticks;try{ProjectStore.Save(Projects);}catch(Exception error){ShowProjectSaveError(error);return;}if(chat!=null)chat.RefreshAppearance();
        }
        void WatchConversationTitle(ProjectDefinition project,ConversationDefinition conversation,ConversationWorkspace workspace)
        {
            if(workspace.UiObserved)return;workspace.UiObserved=true;
            // Background close clears the workspace properties; queued UI refreshes keep their original owners.
            var observedSession=workspace.Session;var observedQueue=workspace.Queue;
            var previous=observedSession.History.Messages.LastOrDefault(m=>m.Role=="assistant"&&m.Status=="complete");
            string lastComplete=previous==null?"":previous.Id;
            bool wasBusy=observedSession.IsBusy||observedQueue.IsRunning;
            int lastTerminal=observedSession.TerminalRevision;
            Action refresh=delegate
            {
                if(workspace.IsDisposed || closing)return;
                Action update=delegate
                {
                    if(workspace.IsDisposed || closing)return;
                    var current=ProjectCatalogStore.AllConversations(Projects).FirstOrDefault(c=>c.Id==workspace.Id);if(current==null&&!workspace.IsDraft)return;
                    conversation=current??conversation;
                    if(workspace.UsesDeepSeekWeb)QueueDeepSeekWebTitle(workspace,conversation,observedSession);
                    else QueueConversationTitle(project,conversation,observedSession);
                    bool busy=observedSession.IsBusy||observedQueue.IsRunning;string status=busy?"running":"idle";var reply=observedSession.History.Messages.LastOrDefault(m=>m.Role=="assistant"&&m.Status=="complete");bool changed=conversation.Status!=status;conversation.Status=status;
                    int terminal=observedSession.TerminalRevision;
                    bool completed=!busy&&(wasBusy||terminal!=lastTerminal)&&reply!=null&&reply.Id!=lastComplete;
                    wasBusy=busy;
                    if(!busy)lastTerminal=terminal;
                    if(completed)
                    {
                        lastComplete=reply.Id;
                        RouteConversationReplyCompletion(conversation,reply,observedSession);
                        changed=true;
                    }
                    if(changed)SaveConversationCompletionState();
                };
                if(Dispatcher.CheckAccess())update();else Dispatcher.BeginInvoke(update);
            };
            observedSession.HistoryChanged+=refresh;observedSession.StateChanged+=refresh;observedQueue.Changed+=refresh;
            if(workspace.UsesDeepSeekWeb)QueueDeepSeekWebTitle(workspace,conversation,observedSession);
        }

        async void QueueDeepSeekWebTitle(ConversationWorkspace workspace,ConversationDefinition conversation,ConversationSession session)
        {
            if(conversation.NameEdited || session.IsBusy ||
                !session.History.Messages.Any(m=>m.Role=="assistant" && m.Status=="complete") ||
                !titleGenerationStarted.Add(conversation.Id))return;
            try
            {
                string title=await workspace.ReadDeepSeekWebTitleAsync(DeepSeekWeb);
                if(String.IsNullOrWhiteSpace(title) || closing ||
                    !session.History.Messages.Any(m=>m.Role=="assistant" && m.Status=="complete"))return;
                var current=ProjectCatalogStore.AllConversations(Projects).FirstOrDefault(c=>c.Id==conversation.Id);
                if(current==null || !current.UseDeepSeekWeb || current.NameEdited || current.Name==title)return;
                string previous=current.Name;
                current.Name=title;
                try{ProjectStore.Save(Projects);}
                catch(Exception){current.Name=previous;Notice=TextResources.Get("petWindow.queueConversationTitle.notice");return;}
                NotifyProjectsChanged();
                if(chat!=null)chat.RefreshAppearance();
            }
            finally {titleGenerationStarted.Remove(conversation.Id);}
        }

        async void QueueConversationTitle(ProjectDefinition project,ConversationDefinition conversation,ConversationSession observedSession)
        {
            if(observedSession!=null&&observedSession.UsesDeepSeekWeb)return;
            if(observedSession==null || conversation==null || conversation.NameEdited || conversation.Name!="新对话" || titleGenerationStarted.Contains(conversation.Id) || observedSession.IsBusy)return;
            if(!observedSession.History.Messages.Any(m=>m.Role=="assistant" && m.Status=="complete" && !String.IsNullOrWhiteSpace(m.Content)))return;
            titleGenerationStarted.Add(conversation.Id);var snapshot=Settings.Copy();try
            {
                string title=await observedSession.GenerateTitleAsync(snapshot,CancellationToken.None).ConfigureAwait(false);if(String.IsNullOrWhiteSpace(title))return;
                Dispatcher.Invoke(new Action(delegate{var current=ProjectCatalogStore.AllConversations(Projects).FirstOrDefault(c=>c.Id==conversation.Id);if(current==null || current.NameEdited)return;current.Name=title;current.NameEdited=false;try{ProjectStore.Save(Projects);}catch(Exception){Notice=TextResources.Get("petWindow.queueConversationTitle.notice");}if(chat!=null)chat.RefreshAppearance();}));
            }
            catch(Exception){titleGenerationStarted.Remove(conversation.Id);}
        }

        public void ShowLiveSettings(){if(ReturnToGuide())return;ShowSettings(true);if(preferences!=null)preferences.SelectAiSection(3);}
        public void ShowOnboarding()
        {
            if(closing || IsUpdating)return;
            if(guide!=null && guide.IsVisible){guide.Activate();return;}
            if(DialogueBusy || DictationActive || LiveActive){ShowSettings();preferences.ShowNotice(TextResources.Get("petWindow.showOnboarding.preferencesShowNotice"));return;}
            bool hadMain=chat!=null&&chat.IsVisible&&chat.WindowState!=WindowState.Minimized;
            RecordPetInteraction();DismissGreeting();var window=EnsureAppWindow();
            if(preferences==null){preferences=new SettingsPage(this);preferences.GuideRequested+=ShowOnboarding;}
            preferences.RefreshState();window.ShowSettingsPage(preferences);if(hadMain)ShowAppWindow(window);
            guide=new OnboardingWindow(this,preferences,window);guide.Closed+=delegate {DismissGreeting();guide=null;};guide.Show();
        }
        int conversationNavigationRevision;
        public void OpenProjectConversation(ProjectDefinition project,ConversationDefinition conversation)
        {OpenProjectConversationCore(project,conversation,null);}
        async void OpenProjectConversationCore(ProjectDefinition project,ConversationDefinition conversation,QuickChatExpansion expansion)
        {
            if(closing || IsUpdating || ReturnToGuide())return;
            if(!ProjectCatalogStore.VisibleForPet(conversation,Skin.Id))return;if(project.Id==ProjectCatalogStore.UnassignedProjectId||project.Id==ProjectCatalogStore.QuickProjectId)project=ProjectCatalogStore.FindProject(Projects,project.Id,Settings);if(!String.IsNullOrEmpty(conversation.Mode)){Settings.AgentEnabled=conversation.Mode=="work";SaveSettings();}
            Projects.ActiveProjectId=project.Id==ProjectCatalogStore.UnassignedProjectId||project.Id==ProjectCatalogStore.QuickProjectId?"":project.Id;conversation.HasUnreadCompletion=false;conversation.LastOpenedUtcTicks=DateTime.UtcNow.Ticks;try{ProjectStore.Save(Projects);}catch(Exception error){ShowProjectSaveError(error);}int navigation=++conversationNavigationRevision;ConversationWorkspace workspace;
            try{workspace=await Workspaces.OpenCatalogWorkspaceAsync(Projects,conversation.Id);}
            catch(Exception error){if(navigation==conversationNavigationRevision&&!closing)ShowProjectSaveError(error);return;}
            if(navigation!=conversationNavigationRevision||closing)return;
            project=workspace.Project;conversation=workspace.Definition;
            if(!ProjectCatalogStore.VisibleForPet(conversation,Skin.Id))return;
            WatchConversationTitle(project,conversation,workspace);MountAppWindow(workspace).WindowMotion.ShowExpanded(expansion);
        }
        // New chats remain drafts until the first submission; their project is chosen in the composer.
        public void NewActiveConversation(){BeginDraftConversation(null,chat==null?Settings.AgentEnabled:chat.WorkEntry);}
        public void NewProjectConversation(ProjectDefinition project){BeginDraftConversation(project,true);}
        public void NewChatConversation(string sectionId){BeginDraftConversation(null,false,sectionId);}
        bool UseDeepSeekWebForNewChat()
        {
            if(!Settings.DeepSeekWebEnabled)return false;
            var current=Settings.Text;
            if(current==null || String.IsNullOrWhiteSpace(current.Model) || current.Protocol=="system-speech")return true;
            if(AuthorizationAccounts.Protocols.Contains(current.Protocol))
                return current.SubscriptionAccountDisconnected || String.IsNullOrWhiteSpace(current.OAuthRegistrationId)&&!SubscriptionCli.IsCli(current.Protocol);
            try
            {
                var endpoint=ApiClient.Endpoint(current,ApiClient.ChatPath(current));
                return String.IsNullOrEmpty(current.EncryptedKey) && !ApiClient.IsLocalService(endpoint);
            }
            catch(ApiException){return true;}
        }
        internal ConversationWorkspace CreateDraftConversation(ProjectDefinition project,bool work,string sectionId=null,bool independent=false,bool? useWeb=null)
        {
            project=work?(project??ProjectCatalogStore.UnassignedProject(Projects,Settings)):ProjectCatalogStore.UnassignedProject(Projects,Settings);
            string targetSection=work?"":sectionId??ProjectCatalogStore.DefaultChatSectionId;
            var pending=Workspaces.OpenWorkspaces.FirstOrDefault(w=>w.IsDraft&&w.DraftOwner==Skin.PickerKey&&w.Session!=null&&w.ProjectId==project.Id&&w.Definition.Mode==(work?"work":"chat")&&(work||w.Definition.PetId==Skin.Id&&w.Definition.SectionId==targetSection));
            if(!independent&&pending!=null)return pending;
            var definition=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name=TextResources.Get("petWindow.createDraftConversation.name"),Mode=work?"work":"chat",PetId=work?"":Skin.Id,SectionId=targetSection,CreatedUtcTicks=DateTime.UtcNow.Ticks,LastOpenedUtcTicks=DateTime.UtcNow.Ticks,UseDeepSeekWeb=!work&&(useWeb??UseDeepSeekWebForNewChat())};
            var workspace=Workspaces.CreateWorkspace(project,definition);workspace.IsDraft=true;if(!independent)Workspaces.BindDraft(workspace,Skin.PickerKey,id=>ProjectCatalogStore.AllConversations(Projects).Any(conversation=>conversation.Id==id));WatchConversationTitle(project,definition,workspace);return workspace;
        }
        void BeginDraftConversation(ProjectDefinition project,bool? workEntry=null,string sectionId=null)
        {
            if(closing || IsUpdating || ReturnToGuide())return;
            var reading=replySpeechSession;
            if(reading!=null)reading.StopSpeech();
            ShowDraftConversation(CreateDraftConversation(project,workEntry??Settings.AgentEnabled,sectionId));
        }
        void ShowDraftConversation(ConversationWorkspace workspace)
        {
            conversationNavigationRevision++;
            MountAppWindow(workspace);
            if(!chat.IsVisible)chat.Show();chat.Activate();
        }
        internal void OpenPluginAuthoring(InstalledPlugin selected)
        {
            if(closing||IsUpdating||ReturnToGuide())return;
            var source=selected==null?null:new WorkPluginDraftSource(Plugins,selected);
            try
            {
                var attachments=source==null?new ChatAttachment[0]:new[]{source.Attachment()};
                var workspace=CreateDraftConversation(null,true,independent:true);
                workspace.Session.IsPluginAuthoring=true;
                workspace.Session.WorkPluginLibrary=Plugins;
                workspace.Session.WorkPluginSource=source;
                source=null;
                workspace.Session.InputDraft=selected==null?TextResources.Get("plugins.work.create"):
                    TextResources.Format("plugins.work.revise",selected.Name);
                ShowDraftConversation(workspace);
                if(chat!=null)chat.FocusPluginAuthoring(attachments);
            }
            finally{if(source!=null)source.Dispose();}
        }
        internal Action PrepareConversationSubmission(ConversationWorkspace workspace)
        {
            if(workspace==null || !workspace.IsDraft)return null;
            var owner=ProjectCatalogStore.FindProject(Projects,workspace.ProjectId,Settings);if(owner==null || owner.Archived)throw new InvalidOperationException(TextResources.Get("petWindow.prepareConversationSubmission.text"));
            var definition=workspace.Definition;string previousActive=Projects.ActiveProjectId;
            if(owner.Conversations.Any(c=>c.Id==definition.Id))return null;
            workspace.PrepareUnassignedWorkspace(Settings);
            owner.Conversations.Add(definition);Projects.ActiveProjectId=owner.Id==ProjectCatalogStore.UnassignedProjectId||owner.Id==ProjectCatalogStore.QuickProjectId?"":owner.Id;
            try{ProjectStore.Save(Projects);}catch{owner.Conversations.Remove(definition);Projects.ActiveProjectId=previousActive;throw;}
            return delegate{owner.Conversations.Remove(definition);Projects.ActiveProjectId=previousActive;ProjectStore.Save(Projects);};
        }
        internal void FinishConversationSubmission(ConversationWorkspace workspace){if(workspace!=null&&workspace.IsDraft){workspace.Session.FinishDraft();workspace.FinishDraftWorkOptions();workspace.IsDraft=false;NotifyProjectsChanged();}}
        internal ProjectDefinition CreateProjectForConversation()
        {
            var dialog=new NewProjectDialog();if(dialog.ShowDialog()!=true)return null;var previous=Projects.Copy();try{var project=ProjectCatalogStore.CreateProject(Projects,dialog.ProjectName,dialog.Workspace);ProjectCatalogStore.SetWorkDirectories(project,dialog.WorkDirectories);project.Conversations.Clear();ProjectStore.Save(Projects);NotifyProjectsChanged();return project;}catch{RestoreProjectCatalog(previous);throw;}
        }
        public void ActivateProject(ProjectDefinition project)
        {
            if(project==null)return;var previous=Projects.Copy();
            try{Projects.ActiveProjectId=project.Id;ProjectStore.Save(Projects);}catch(Exception error){RestoreProjectCatalog(previous);ShowProjectSaveError(error);return;}
            if(project.Conversations.Count>0)OpenProjectConversation(project,project.Conversations[0]);
        }
        public bool MoveConversation(ProjectDefinition from,ProjectDefinition to,ConversationDefinition conversation)
        {
            if(from==null || to==null || conversation==null)return false;var open=Workspaces.OpenWorkspaces.FirstOrDefault(w=>w.Id==conversation.Id);if(open!=null && (open.Session.IsBusy || open.Queue.IsRunning)){Notice=TextResources.Get("petWindow.moveConversation.notice");return false;}var previous=Projects.Copy();
            try
            {
                if(!TryChangeWorkBindings(new[]{from.Id,to.Id},null,delegate{ConversationWorkspace.ResolveDataDirectory(Store.DirectoryPath,conversation.Id);ProjectCatalogStore.MoveConversation(Projects,from.Id,to.Id,conversation.Id);ProjectStore.Save(Projects);}))
                {Notice=TextResources.Get("petWindow.moveConversation.notice");return false;}
            }
            catch(Exception error){RestoreProjectCatalog(previous);ShowProjectSaveError(error);return false;}
            // An open workspace keeps the conversation Id but must follow the new
            // project so its agent tools and task records use the new directory.
            if(open!=null)open.FollowProject(to);
            if(chat!=null)chat.RefreshAppearance();return true;
        }
        void RestoreProjectCatalog(ProjectCatalog previous){Projects.Projects.Clear();Projects.Projects.AddRange(previous.Projects);Projects.ActiveProjectId=previous.ActiveProjectId;Projects.Sections=previous.Sections;Projects.UnassignedConversations=previous.UnassignedConversations;Projects.QuickConversations=previous.QuickConversations;Projects.Version=previous.Version;Projects.OwnershipVersion=previous.OwnershipVersion;Projects.LegacyRootImported=previous.LegacyRootImported;Projects.RecentIncludeProjects=previous.RecentIncludeProjects;Projects.RecentShowProjectConversations=previous.RecentShowProjectConversations;Projects.SidebarConversationOrder=previous.SidebarConversationOrder;Projects.SidebarSectionLabels=previous.SidebarSectionLabels;foreach(var workspace in Workspaces.OpenWorkspaces){var project=Projects.Projects.FirstOrDefault(p=>p.Conversations.Any(c=>c.Id==workspace.Id))??(Projects.UnassignedConversations.Any(c=>c.Id==workspace.Id)?ProjectCatalogStore.UnassignedProject(Projects,Settings):Projects.QuickConversations.Any(c=>c.Id==workspace.Id)?ProjectCatalogStore.QuickProject(Projects,Settings):null);if(project!=null)workspace.FollowProject(project);}}
        void ShowProjectSaveError(Exception error){DialogUi.Alert(AgentJobUiText.Error(error),()=>TextResources.Get("petWindow.showProjectSaveError.messageBoxShow"));}
        public void OpenProjectWorkspace(ProjectDefinition project)
        {
            if(project==null || !Directory.Exists(project.Workspace))return;Process.Start(new ProcessStartInfo("explorer.exe","\""+project.Workspace+"\""){UseShellExecute=true});
        }
        public void ShowNewProjectDialog()
        {
            var dialog=new NewProjectDialog();if(dialog.ShowDialog()!=true)return;var previous=Projects.Copy();ProjectDefinition project;try{project=ProjectCatalogStore.CreateProject(Projects,dialog.ProjectName,dialog.Workspace);ProjectCatalogStore.SetWorkDirectories(project,dialog.WorkDirectories);ProjectStore.Save(Projects);}catch(Exception error){RestoreProjectCatalog(previous);ShowProjectSaveError(error);return;}ActivateProject(project);
        }
        internal void OpenChatBrowserLink(Uri uri){ShowChat();if(chat!=null&&chat.IsVisible)chat.OpenBrowserLink(uri);}
        internal void OpenChatProjectFacts(AgentTaskState task){ShowChat();if(chat!=null&&chat.IsVisible)chat.OpenProjectFacts(task);}
        public void ShowChat()
        {
            if(closing||IsUpdating||ReturnToGuide())return;
            conversationNavigationRevision++;RecordPetInteraction();
            if(call!=null){call.Activate();return;}
            var expansion=QuickChatExpansion.Capture(quick);
            if(quickWorkspace!=null&&quick!=null&&quick.IsVisible)
            {
                var project=ProjectCatalogStore.FindProject(Projects,quickWorkspace.ProjectId,Settings);
                if(expansion==null)quick.Hide();
                if(project!=null){OpenProjectConversationCore(project,quickWorkspace.Definition,expansion);return;}
            }
            if(quick!=null&&expansion==null)quick.Hide();
            DismissGreeting();
            MountAppWindow();
            chat.ShowHomePage();
            chat.WindowMotion.ShowExpanded(expansion);
            if(WindowInUse(chat)&&chat.ShowsConversationHome)MarkConversationRead(chat.ConversationId);
        }
        bool IsConversationVisible(string id){return (WindowInUse(chat)&&chat.ConversationId==id)||(WindowInUse(quick)&&quickWorkspace!=null&&quickWorkspace.Id==id);}
        void NotifyProjectsChanged(){var changed=ProjectsChanged;if(changed!=null)changed();}
        readonly Dictionary<string,ConversationWorkspace> detachedQuickWorkspaces=new Dictionary<string,ConversationWorkspace>(StringComparer.Ordinal);

        async Task ReleaseQuickWorkspaceAsync(ConversationWorkspace workspace)
        {
            try
            {
                if(closing||workspace.IsDisposed||HasBackgroundConversationWork(workspace)||
                    (chat!=null&&chat.ConversationId==workspace.Id)||ReferenceEquals(quickWorkspace,workspace))return;
                await Workspaces.CloseWorkspaceAsync(workspace.Id);
            }
            catch(Exception){Notice=TextResources.Get("petWindow.releaseQuickWorkspaceAsync.notice");}
        }
        public void ShowQuickChat()
        {
            RecordPetInteraction();
            bool preview=GuideActive && guideInteraction=="double-click";
            if(closing || IsUpdating || (!preview && ReturnToGuide()))return;if(call!=null){call.Activate();return;}
            if(quick!=null&&!quick.IsVisible&&quickWorkspace!=null&&quickWorkspace.UsesDeepSeekWeb&&
                chat!=null&&chat.ConversationId==quickWorkspace.Id)quick.Close();
            CancelInteraction();UpdateFrame();DismissGreeting();visibility.OverrideFullscreen=true;visibility.UserVisible=true;ApplyVisibility();
            if(quick==null)
            {
                ConversationWorkspace previous;
                detachedQuickWorkspaces.TryGetValue(Skin.Id,out previous);
                detachedQuickWorkspaces.Remove(Skin.Id);
                AttachQuickChat(CanRestoreConversation(previous)?previous:CreateQuickChatDraft(Settings.DeepSeekWebEnabled&&
                    (Settings.QuickChatUsesDeepSeekWeb||UseDeepSeekWebForNewChat())));
            }
            if(!quick.IsVisible)quick.Show();quick.FollowPet();quick.SetGuidePreview(preview);quick.Activate();
            if(!preview)
            {
                quick.FocusInput();
                if(WindowInUse(quick)&&quickWorkspace!=null)MarkConversationRead(quickWorkspace.Id);
            }
        }
        ConversationWorkspace CreateQuickChatDraft(bool useWeb)
        {
            var project=ProjectCatalogStore.EnsureQuickChatProject(Projects,Settings);
            var definition=new ConversationDefinition{Id=Guid.NewGuid().ToString("N"),Name=TextResources.Get("petWindow.showQuickChat.name"),Mode="quick",PetId=Skin.Id,CreatedUtcTicks=DateTime.UtcNow.Ticks,LastOpenedUtcTicks=DateTime.UtcNow.Ticks,UseDeepSeekWeb=useWeb};
            var workspace=Workspaces.CreateWorkspace(project,definition);
            workspace.IsDraft=true;
            WatchConversationTitle(project,definition,workspace);
            return workspace;
        }
        void AttachQuickChat(ConversationWorkspace workspace)
        {
            quickWorkspace=workspace;
            quick=new QuickChatWindow(this,workspace);
            quick.Closed+=delegate
            {
                quick=null;quickWorkspace=null;
                if(!closing && HasBackgroundConversationWork(workspace))
                    detachedQuickWorkspaces[workspace.Definition.PetId]=workspace;
                else if(!closing)
                {
                    var ignored=ReleaseQuickWorkspaceAsync(workspace);
                }
                visibility.OverrideFullscreen=false;PollVisibility();
            };
            NotifyProjectsChanged();
        }
        internal void UpdateStateChanged(UpdateCoordinator controller)
        {
            if(closing)return;
            if(controller.IsApplying){CancelInteraction();UpdateFrame();}
            if(controller.IsApplying && palette!=null)palette.Close();
            IsEnabled=!controller.IsApplying;trayMenu.Enabled=!controller.IsApplying && !GuideActive;if(preferences!=null)preferences.IsEnabled=!controller.IsApplying;
            if(chat!=null)chat.IsEnabled=!controller.IsApplying;if(quick!=null)quick.IsEnabled=!controller.IsApplying;
            if(controller.HasRestartCountdown || controller.IsApplying)
            {
                DismissGreeting();
                if(updateNotice==null)updateNotice=new UpdateNoticeWindow(this,controller);updateNotice.Refresh();
            }
            else if(updateNotice!=null)updateNotice.Hide();
        }
        public void ConfigureGreetings(){Settings.Normalize();DismissGreeting(true);SaveSettings();}
        private void ResetGreetingSchedule(){greetingSchedule=new GreetingSchedule(DateTime.UtcNow,Settings.GreetingInterval-Settings.GreetingJitter,Settings.GreetingInterval+Settings.GreetingJitter,random.NextDouble);}
        private void CancelPendingGreeting(bool retry=true)
        {InvalidateObservation();greetingGeneration++;relationshipContentEpoch++;var pending=greetingRequest;greetingRequest=null;if(pending!=null){pending.Cancel();if(retry && !greetingPreview && !greetingObservation && !closing && greetingSchedule!=null)greetingSchedule.Defer(DateTime.UtcNow);}}
        private void DismissGreeting(bool restartTimer=false){StopProactiveGreetingSpeech();if(restartTimer)InvalidateObservation(true);CancelPendingGreeting(!restartTimer);if(greeting!=null)greeting.Hide();if(restartTimer)ResetGreetingSchedule();}
        public void PreviewGreeting(){if(!closing && IsPetVisible)RunGreeting(true);}
        bool ShowGreetingBubble(string line,string eventId)
        {
            if(greeting==null)greeting=new GreetingBubbleWindow(this);
            greeting.ShowGreeting(line,eventId);
            if(!greeting.IsVisible)return false;
            SpeakProactiveGreeting(line);return true;
        }
        private void ShowGreeting(){RunGreeting(false);}
        private async void RunGreeting(bool preview)
        {
            if(!GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),preview))return;
            StopProactiveGreetingSpeech();CancelPendingGreeting();var cancellation=new CancellationTokenSource();greetingRequest=cancellation;greetingPreview=preview;greetingObservation=!preview && Settings.DesktopObservationEnabled;int generation=greetingGeneration;
            RefreshHoliday();var holiday=Holidays==null?null:Holidays.CreateGreetingContext(random.NextDouble());long holidayRevision=Holidays==null?0:Holidays.Revision;DateTime holidayTime=HolidayLocalTime(),holidayDate=holidayTime.Date;
            string skinId=Skin.Id,relationshipId=RelationshipCompanionId;var capturedSkin=Skin;var capturedPack=RelationshipPack;int relationshipSettingsVersion=Relationships.SettingsVersion;long observationSnapshotEpoch=System.Threading.Interlocked.Read(ref observationEpoch);var snapshot=Settings.Copy();List<string> recent;
            if(!recentGreetings.TryGetValue(skinId,out recent)){recent=new List<string>();recentGreetings[skinId]=recent;}
            try {
                RelationshipExperienceContent stage=preview?null:await (GreetingRelationshipReader==null?new RelationshipExperience(Relationships).ReadAsync(relationshipId,capturedPack,TextResources.CurrentLanguage):GreetingRelationshipReader(relationshipId,capturedPack,TextResources.CurrentLanguage));
                string stageWelcome=RelationshipWelcome(stage);
                IList<ChatMessage> memory=null;bool memoryFailed=false;
                if(snapshot.AiGreetingEnabled)try {if(companionMemory==null)companionMemory=new CompanionMemory(()=>Conversation);memory=companionMemory.Capture(skinId);}
                catch(Exception error){if(!(error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException || error is System.Runtime.Serialization.SerializationException))throw;memoryFailed=true;}
                int phrase=random.Next(GreetingPhrases.Count);
                ProactiveDecision decision=null;string line;
                if(!preview && snapshot.DesktopObservationEnabled)
                {
                    snapshot.ImageDescriptionOverride=null;
                    if(cancellation.IsCancellationRequested || generation!=greetingGeneration || Skin.Id!=skinId || !ReferenceEquals(capturedSkin,Skin) || RelationshipCompanionId!=relationshipId || relationshipSettingsVersion!=Relationships.SettingsVersion || !GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),false))return;
                    decision=await GenerateObservationAsync(snapshot,skinId,capturedSkin.Name,memory,recent,cancellation.Token,DesktopObservationMode.Automatic,observationSnapshotEpoch);
                    if(decision==null)return;
                    if(decision.Kind==ProactiveDecisionKind.Skip){decision.Dispose();return;}
                    line=decision.Message;
                }
                else line=memoryFailed ? GreetingService.Fallback(skinId,capturedSkin.Name,holidayTime,phrase,recent,holiday,stageWelcome) : await GreetingGenerator.GenerateAsync(snapshot,skinId,capturedSkin.Name,memory,holidayTime,phrase,recent,cancellation.Token,holiday,stageWelcome,stage==null?null:stage.AiContext);
                try {
                RefreshHoliday();if(HolidayLocalTime().Date!=holidayDate || Holidays!=null && (Holidays.Revision!=holidayRevision || holiday!=null && !Holidays.IsGreetingCurrent(holiday)))return;
                if(cancellation.IsCancellationRequested || generation!=greetingGeneration || Skin.Id!=skinId||!ReferenceEquals(capturedSkin,Skin)||RelationshipCompanionId!=relationshipId||relationshipSettingsVersion!=Relationships.SettingsVersion)return;
                if(snapshot.GreetingEnabled!=Settings.GreetingEnabled || snapshot.AiGreetingEnabled!=Settings.AiGreetingEnabled || snapshot.SystemPrompt!=Settings.SystemPrompt || !SameGreetingConnection(snapshot.Text,Settings.Text) || !GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),preview)){CancelPendingGreeting();return;}
                greetingRequest=null;

                string eventId=null;
                if(!preview) eventId=decision!=null && decision.CandidateEvent!=null ? decision.CandidateEvent.Id : Guid.NewGuid().ToString("N");
                if(decision!=null && !ObservationGreetingCurrent(decision))return;
                if(ShowGreetingBubble(line,eventId)){recent.Add(line);while(recent.Count>8)recent.RemoveAt(0);}
                if(!preview&&greeting.IsVisible){
                    var shown=decision!=null && decision.CandidateEvent!=null?decision.CandidateEvent:new ProactiveEvent(eventId,skinId,line,null,DateTime.UtcNow,null,null);
                    observationEvents.Register(shown);RememberProactiveEvent(eventId,snapshot);RememberRelationshipWelcome(stage,line);if(Holidays!=null)Holidays.MarkGreetingShown(holiday);
                }
                if(!Paused)PlayAction("waving",1.2);
                } finally { if(decision!=null){ReleaseObservationTarget(decision);decision.Dispose();} }
            }
            catch(OperationCanceledException){}
            finally {if(Object.ReferenceEquals(greetingRequest,cancellation))greetingRequest=null;cancellation.Dispose();}
        }
        private static bool SameGreetingConnection(ConnectionSettings first,ConnectionSettings second)
        {return first!=null && second!=null && first.BaseUrl==second.BaseUrl && first.Model==second.Model && first.EncryptedKey==second.EncryptedKey && first.Protocol==second.Protocol && first.UseProxy==second.UseProxy && first.ProxyAddress==second.ProxyAddress;}
        private void SessionChanged(object sender,Microsoft.Win32.SessionSwitchEventArgs args)
        {
            if(closing)return;if(args.Reason==Microsoft.Win32.SessionSwitchReason.SessionLock)InvalidateObservation(true);Relationships.InvalidateFeedback();Dispatcher.BeginInvoke(new Action(delegate
            {
                if(closing)return;if(args.Reason==Microsoft.Win32.SessionSwitchReason.SessionLock)sessionLocked=true;
                if(args.Reason==Microsoft.Win32.SessionSwitchReason.SessionUnlock)sessionLocked=false;
                FinishVisibilityMist();CancelHolidayEffects();RefreshHoliday();DismissGreeting(true);
            }));
        }
        private void PowerChanged(object sender,Microsoft.Win32.PowerModeChangedEventArgs args)
        {
            if(args.Mode==Microsoft.Win32.PowerModes.Suspend)ScheduledTasks.PowerSuspended();
            if(args.Mode!=Microsoft.Win32.PowerModes.Resume)return;
            ScheduledTasks.PowerResumed();
            if(closing)return;
            Relationships.InvalidateFeedback();
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if(closing)return;
                FinishVisibilityMist();CancelHolidayEffects();RefreshHoliday();DismissGreeting(true);
                TickScheduledTasks();
            }));
        }
        public void RefreshChatAppearance(){CancelPendingGreeting();if(chat!=null)chat.RefreshAppearance();if(quick!=null)quick.RefreshPersona();if(preferences!=null)preferences.RefreshTextProviders();}
        internal void RefreshSubscriptionRemoval(string protocol,AuthorizationAccount account)
        {
            if(preferences!=null)preferences.RemoveDraftSubscriptionBinding(protocol,account);
            RefreshChatAppearance();
        }
        internal void SetChatArtworkOpacity(int opacity)
        {
            if(Settings.ChatArtworkOpacity==opacity)return;
            Settings.ChatArtworkOpacity=opacity;
            RefreshChatArtworkOpacity();
            SaveSettings();
        }
        internal event Action ChatArtworkOpacityChanged;
        internal void RefreshChatArtworkOpacity()
        {
            var changed=ChatArtworkOpacityChanged;
            if(changed!=null)changed();
            if(Application.Current==null)return;
            foreach(var window in Application.Current.Windows.OfType<ChatWindow>())window.RefreshArtworkOpacity();
        }
        public void ReloadConversation(){DismissGreeting();if(chat!=null)chat.ReloadHistory();if(quick!=null)quick.RefreshPersona();}
        private void ConversationMemoryChanged()
        {if(closing)return;if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(ConversationMemoryChanged));return;}DismissGreeting();}
        public void UpdateVoiceVolume(int volume){RefreshProactiveGreetingSpeech();RefreshNotificationSounds();foreach(var session in ConversationSessions)session.SetVolume(volume);if(live!=null)live.SetVolume(volume);}
        public void StopReplySpeech(){foreach(var session in ConversationSessions)session.StopSpeech();}
        private Window replySpeechWindow;
        private volatile ConversationSession replySpeechSession;
        private bool CanAutoReadReply(ConversationSession session){return ReferenceEquals(replySpeechSession,session);}
        internal void SelectReplySpeechSession(Window window,ConversationSession session)
        {
            var previous=replySpeechSession;
            if(ReferenceEquals(replySpeechWindow,window)&&ReferenceEquals(previous,session))return;
            replySpeechWindow=window;
            if(session!=null)session.CanAutoReadReply=CanAutoReadReply;
            replySpeechSession=session;
            if(previous!=null)previous.StopSpeech();
        }
        internal void ReleaseReplySpeechWindow(Window window)
        {
            if(ReferenceEquals(replySpeechWindow,window))SelectReplySpeechSession(null,null);
        }
        public event Action ReplySpeechChanged;
        internal void NotifyReplySpeechChanged()
        {
            if(!Settings.ReadReplies)StopReplySpeech();
            if(ReplySpeechChanged!=null)ReplySpeechChanged();
        }
        public void SetReplySpeech(bool enabled)
        {
            if(Settings.ReadReplies==enabled)return;
            Settings.ReadReplies=enabled;
            SaveSettings();
            NotifyReplySpeechChanged();
        }
        public void HidePet()
        {
            if(closing)return;
            bool wasVisible=IsPetVisible;
            operationGestures.VisibilityGesture();operationLaunchObserved=true;
            if(ContextMenu!=null)ContextMenu.IsOpen=false;
            if(palette!=null)palette.Close();if(call!=null)call.Close();CancelInteraction();
            visibility.UserVisible=false;visibility.OverrideFullscreen=false;
            DismissGreeting();walking=false;Animation.Play("idle",0);
            SavePosition();if(quick!=null)quick.Hide();
            ApplyVisibilityTarget(true);
            if(wasVisible&&!IsPetVisible)PlayCompanionOperation(CompanionOperationCue.Hide);
        }
        public void RestorePet(){RestorePet(true);}
        void RestorePet(bool userInitiated)
        {
            if(closing)return;
            bool wasVisible=IsPetVisible;
            if(!wasVisible){operationGestures.VisibilityGesture();operationLaunchObserved=true;}
            RecordPetInteraction();visibility.UserVisible=true;UpdateVisibilityFromForeground(userInitiated);
            DesktopInterop.ClampWindow(handle);previousTick=watch.Elapsed.TotalSeconds;
            if(userInitiated&&!wasVisible&&IsPetVisible)PlayCompanionOperation(CompanionOperationCue.Appear);
        }
        private void PollVisibility(){UpdateVisibilityFromForeground(false);RefreshPendingWorkNotices();}
        private void UpdateVisibilityFromForeground(bool animate)
        {
            if(handle==IntPtr.Zero || closing)return;
            if(!DesktopInterop.ForegroundBelongsToPet())ObserveRelationshipFullscreen(DesktopInterop.ForegroundIsFullScreen(handle));
            if(visibility.OverrideFullscreen && quick!=null && !quick.IsVisible)visibility.OverrideFullscreen=false;
            // Keep the last fullscreen state while a companion-owned panel has focus.
            if(!DesktopInterop.ForegroundBelongsToPet())visibility.Fullscreen=Settings.HideOnFullscreen && DesktopInterop.ForegroundIsFullScreen(handle);
            else if(!Settings.HideOnFullscreen)visibility.Fullscreen=false;
            ApplyVisibilityTarget(animate);
        }
        private void ApplyVisibility(){ApplyVisibilityTarget(false);}
        private void ApplyVisibilityTarget(bool animate)
        {
            if(!visibility.Visible&&petDisplayed)Relationships.InvalidateFeedback();
            // Keep the per-pixel surface attached. On Windows 11, hiding and
            // showing this layered HWND can leave its native alpha surface empty.
            // Zero opacity plus native pass-through hides it without that cycle.
            if(visibility.Visible)
            {
                if(!IsVisible)Show();
                if(!petDisplayed)
                {
                    ResetGreetingSchedule();petDisplayed=true;IsHitTestVisible=true;
                    SetVisibilityMist(true,animate);DesktopInterop.SetClickThrough(handle,Settings.ClickThrough);
                    UpdateFrame();RefreshRendering();Relationships.EnqueueVisit(RelationshipCompanionId,IsPetVisible);
                }
            }
            else if(petDisplayed)
            {
                FinishCompanionSwitchMist();
                operationGestures.VisibilityGesture();
                if(ContextMenu!=null)ContextMenu.IsOpen=false;
                if(palette!=null)palette.Close();if(call!=null)call.Close();CancelInteraction();DismissGreeting();
                walking=false;Animation.Play("idle",0);petDisplayed=false;IsHitTestVisible=false;
                SetVisibilityMist(false,animate);if(handle!=IntPtr.Zero)DesktopInterop.SetClickThrough(handle,true);RefreshRendering();
            }
            else if(visibility.Fullscreen)FinishVisibilityMist();
            if(visibilityItem!=null)visibilityItem.IsChecked=visibility.UserVisible;
            RefreshBackgroundChatNoticePlacement();
        }
        bool CanAnimateVisibilityMist {get{return !closing && !sessionLocked && SystemParameters.ClientAreaAnimation;}}
        internal void PrepareStartupVisibilityMist()
        {
            if(!CanAnimateVisibilityMist)return;
            visibilityMist.Reset(false);
            visibilityMist.Retarget(true);
            UpdateVisibilityMistVisual();
        }
        void SetVisibilityMist(bool visible,bool animate)
        {
            if(animate && IsVisible && CanAnimateVisibilityMist && (!visibility.Fullscreen || visibility.OverrideFullscreen))
                visibilityMist.Retarget(visible);
            else visibilityMist.Reset(visible);
            UpdateVisibilityMistVisual();
        }
        void AdvanceVisibilityMist(double delta)
        {
            if(CanAnimateVisibilityMist)visibilityMist.Advance(delta);
            else visibilityMist.Reset(petDisplayed);
            UpdateVisibilityMistVisual();
            if(!petDisplayed && !visibilityMist.Active)CompositionTarget.Rendering-=RenderFrame;
        }
        void FinishVisibilityMist()
        {
            if(!visibilityMist.Active)return;
            visibilityMist.Reset(petDisplayed);
            UpdateVisibilityMistVisual();
            if(!petDisplayed)CompositionTarget.Rendering-=RenderFrame;
        }
        void UpdateVisibilityMistVisual()
        {
            image.SpriteOpacity=visibilityMist.SpriteOpacity;
            image.InvalidateVisual();
            Opacity=petDisplayed || visibilityMist.Active ? 1 : 0;
        }
        public void SetQuietMode(bool enabled)
        {if(Settings.QuietMode!=enabled)Relationships.InvalidateFeedback();Settings.QuietMode=enabled;CancelHolidayEffects();RefreshHoliday();DismissGreeting(true);if(enabled){DiscardScheduledTaskNotifications();StopNotificationSounds();CloseBackgroundChatNotice();if(trayNotification!=null)trayNotification.Close();StopReplySpeech();walking=false;if(!interaction.Active)Animation.Play("idle",0);}SaveSettings();if(quietItem!=null)quietItem.IsChecked=enabled;if(preferences!=null)preferences.RefreshState();}
        public void SetClickThrough(bool enabled)
        {RecordPetInteraction();Settings.ClickThrough=enabled;if(enabled){CancelInteraction();UpdateFrame();}if(handle!=IntPtr.Zero)DesktopInterop.SetClickThrough(handle,enabled || !petDisplayed);SaveSettings();if(clickThroughItem!=null)clickThroughItem.IsChecked=enabled;if(preferences!=null)preferences.RefreshState();}
        public bool UpdateHotkey(string action,string value,out string error)
        {
            error="";if(!ShortcutCatalog.Validate(Settings,action,value,out error))return false;
            var definition=ShortcutCatalog.All.First(d=>d.Id==action);string normalized=String.IsNullOrWhiteSpace(value)?"":ShortcutCatalog.Normalize(value);
            if(definition.Global){if(hotkeys!=null&&!hotkeys.TryBind(action,normalized,out error))return false;Settings.Hotkeys[action]=normalized;}
            else Settings.LocalShortcuts[action]=normalized;
            SaveSettings();return true;
        }
        public void ReturnHome()
        {
            RecordPetInteraction();
            CancelInteraction();if(handle==IntPtr.Zero) return; walking=false; Animation.Play("idle",0); UpdateFrame();
            Rect bounds=DesktopInterop.Bounds(handle),area=DesktopInterop.WorkArea(handle);
            DesktopInterop.Move(handle,PetMath.ClampPosition(area.Right-bounds.Width-28,area.Bottom-bounds.Height-16,bounds.Width,bounds.Height,area)); SavePosition();
        }
        bool deferredSettingsSave;
        internal async Task<string> FlushDeferredSettingsAsync()
        {
            if(!deferredSettingsSave)return "";
            try{using(await DataMaintenance.BeginAsync()){do{deferredSettingsSave=false;await Store.SaveExactSnapshotAsync(Settings);}while(deferredSettingsSave);}return "";}
            catch(Exception){deferredSettingsSave=true;return TextResources.Get("dataManagement.pendingSaveFailed");}
        }
        internal void SetThemeModeFromSettings(ThemeModePicker picker, string mode)
        {
            var window = Window.GetWindow(picker);
            var chatWindow = window as ChatWindow;
            var settingsWindow = window as SettingsWindow;
            var reveal = chatWindow != null ? chatWindow.ThemeReveal : settingsWindow == null ? null : settingsWindow.ThemeReveal;
            if (reveal != null) reveal.ChangeTheme(mode, picker.Origin(mode));
            else SetThemeMode(mode);
        }

        internal void SetThemeMode(string mode)
        {
            mode=ThemeColors.Normalize(mode);
            bool changed=Settings.ThemeMode!=mode;
            Settings.ThemeMode=mode;
            if(ThemeManager.Mode!=mode)ThemeManager.Apply(mode);
            if(changed)SaveSettings();
        }
        public void SaveSettings()
        {TrySaveSettings();}
        internal bool TrySaveSettings()
        {
            InvalidateObservation(!Settings.DesktopObservationEnabled);
            if(explicitSettingsSave!=null){deferredSettingsSave=true;return false;}
            settingsSaveRevision++;
            if(DataMaintenance.IsMaintenanceActive){deferredSettingsSave=true;return false;}
            CompleteScaleLayout();bool saved=false;
            try { Store.Save(Settings);saved=true;deferredSettingsSave=false;if(preferenceSaves!=null&&Dispatcher.CheckAccess()){pendingPreferences=null;preferenceSaves.MarkSaved();}if(imageTasks!=null)imageTasks.Concurrency=Settings.ImageGenerationConcurrency; Notice=Store.Warning; }
            catch(Exception e) { if(!(e is IOException || e is UnauthorizedAccessException)) throw; Notice=TextResources.Get("petWindow.saveSettings.notice"); }
            if(preferences!=null) preferences.ShowNotice(Notice);
            return saved;
        }
        private void SavePosition()
        { if(handle==IntPtr.Zero) return; Rect bounds=DesktopInterop.Bounds(handle); Settings.X=bounds.Left; Settings.Y=bounds.Top; SaveSettings(); }
        private void OnClosing(object sender,System.ComponentModel.CancelEventArgs args)
        {
            if(uninstallPreparing)return;
            if(!exitPrepared)
            {
                args.Cancel=true;if(closing||!AdmitMaintenanceExit())return;
                closing=true;FinishVisibilityMist();CloseBackgroundChatNotice();InvalidateObservation(true);CancelPendingGreeting(false);
                // Close can be requested before Application.Run or from a host with
                // no SynchronizationContext. Enter the dispatcher before any await.
                Dispatcher.BeginInvoke(new Action(PrepareCloseOnDispatcherAsync));return;
            }
            CleanupClosedWindow();
        }
        void CleanupClosedWindow()
        {
            StopCloudSync();
            if(handle!=IntPtr.Zero)DesktopInterop.UnmarkInstallerMainWindow(handle);
            if(preferenceSaves!=null)preferenceSaves.Dispose();if(preferenceMaintenance!=null)preferenceMaintenance.Dispose();if(explicitSettingsMaintenance!=null)explicitSettingsMaintenance.Dispose();exitWindowEnabled.Clear();
            if(imChannels!=null)imChannels.Dispose();
            DisposeGmailApp();
            DisposePersonalMail();
            foreach(var binding in proactiveReplies.Values.ToArray()){if(binding.Full!=null)binding.Full.Close();if(binding.Quick!=null)binding.Quick.Close();}
            if(quick!=null)quick.Close();if(chat!=null)chat.Close();DisposeDetachedSideChats();if(deepSeekWeb!=null)deepSeekWeb.Dispose();if(conversation!=null){conversation.StateChanged-=ConversationChanged;conversation.HistoryChanged-=ConversationMemoryChanged;}if(preferences!=null)preferences.Dispose();
            Microsoft.Win32.SystemEvents.SessionSwitch-=SessionChanged;Microsoft.Win32.SystemEvents.PowerModeChanged-=PowerChanged;if(greeting!=null)greeting.Close();if(updateNotice!=null)updateNotice.Close();
            Microsoft.Win32.SystemEvents.TimeChanged-=HolidayTimeChanged;
            InvalidateObservation(true);if(observationMaintenance!=null)observationMaintenance.Dispose();observationEvents.Dispose();DisposeAgentJobs();DisposeImageServices();DisposeNotificationServices();DisposeProactiveGreetingSpeech();tray.Visible=false;tray.Dispose();trayMenu.Dispose();trayIcon.Dispose();ReleaseMaintenanceExit();
        }
        bool timerRunningBeforeExit;
        readonly System.Collections.Generic.Dictionary<Window,bool> exitWindowEnabled=new System.Collections.Generic.Dictionary<Window,bool>();
        void FreezeExitUi()
        {
            timerRunningBeforeExit=timer.IsEnabled;timer.Stop();exitWindowEnabled.Clear();
            if(Application.Current!=null)foreach(Window window in Application.Current.Windows){exitWindowEnabled[window]=window.IsEnabled;window.IsEnabled=false;}
        }
        void ResumeCancelledExit()
        {
            foreach(var item in exitWindowEnabled)if(item.Key.IsLoaded)item.Key.IsEnabled=item.Value;
            exitWindowEnabled.Clear();if(timerRunningBeforeExit)timer.Start();ApplicationRestart.Requested=false;closing=false;ReleaseMaintenanceExit();
        }
        async Task<bool> PersistBeforeExitAsync()
        {
            var pending=explicitSettingsSave;if(pending!=null&&!await pending)return false;
            if(!await FlushPreferenceSavesAsync())return false;
            CompleteScaleLayout();
            if(handle!=IntPtr.Zero){var bounds=DesktopInterop.Bounds(handle);Settings.X=bounds.Left;Settings.Y=bounds.Top;}
            try{await Store.SaveExactSnapshotAsync(Settings);pendingPreferences=null;if(preferenceSaves!=null)preferenceSaves.MarkSaved();deferredSettingsSave=false;return true;}
            catch(Exception error){if(!(error is IOException||error is UnauthorizedAccessException||error is System.Runtime.Serialization.SerializationException||error is ArgumentException||error is InvalidOperationException))throw;Notice=TextResources.Get("petWindow.saveSettings.notice");if(preferences!=null)preferences.ShowNotice(Notice);return false;}
        }
        async void PrepareCloseOnDispatcherAsync()
        {
            FreezeExitUi();
            if(!await PersistBeforeExitAsync()){ResumeCancelledExit();return;}
            if(imChannels!=null)await imChannels.StopAllAsync();
            if(!await StopAgentJobsForExitAsync()){ResumeCancelledExit();return;}
            foreach(var jobWindow in agentJobWindows.ToArray())jobWindow.Close();
            await StopScheduledTasksAsync();
            DisposeRelationshipFeedback();await HolidayKeepsakes.ShutdownAsync();DisposeOfficialCompanions();DisposeHoliday();imageRepairExitDrain=FreezeImageRepairAdmission();DismissGreeting();if(guide!=null)guide.Close();if(palette!=null)palette.Close();CancelInteraction();
            timer.Stop();CompositionTarget.Rendering-=RenderFrame;if(hotkeys!=null)hotkeys.Dispose();if(updates!=null)updates.Dispose();
            var position=handle==IntPtr.Zero?new Rect():DesktopInterop.Bounds(handle);if(handle!=IntPtr.Zero){Settings.X=position.Left;Settings.Y=position.Top;}
            try{await ImageTaskCenterState.BeginExitDrain(()=>DrainApplicationForExitAsync(),out applicationExitDrain);}
            catch(OperationCanceledException){}finally{exitPrepared=true;var closeDispatch=Dispatcher.BeginInvoke(new Action(Close));}
        }

    }
}

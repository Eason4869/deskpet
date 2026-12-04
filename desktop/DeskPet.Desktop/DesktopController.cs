using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Dafeiyu;
using DeskPet.Platform.Mac;

namespace DeskPet.Desktop;

internal sealed partial class DesktopController : IDisposable
{
    private readonly IClassicDesktopStyleApplicationLifetime lifetime;
    private readonly SettingsStore store;
    private readonly DesktopRuntime runtime;
    private readonly TrayIcon? tray;
    private readonly List<IDisposable> hotkeys = new();
    private readonly HashSet<ChatWindow> chatHosts = new();
    private ChatWindow? quickChat, fullChat;
    private SettingsWindow? settingsWindow;
    private LiveWindow? liveWindow;
    private GuideWindow? guide;
    private bool openingGuide;
    private Task applicationExitDrain=Task.CompletedTask;
    private int conversationServicesFinalized,disposeStarted;
    private bool exiting,exitPrepared;
    private ImageTaskCompletionTracker imageCompletions=null!;
    private Window? imageNotification;
    private string? imageNotificationId;
    private readonly bool showAutomaticGuide;
    private readonly ReleaseNotes? startupReleaseNotes;
    internal bool ShouldShowAutomaticGuide => showAutomaticGuide;
    internal bool IsExiting=>exiting;
    public Dictionary<string, string> Drafts { get; } = new();
    private ComposerDraftStore? composerDrafts;
    internal ComposerDraftStore ComposerDrafts=>composerDrafts??=new ComposerDraftStore(DataDirectory,DataMaintenance);
    public PetSettings Settings { get; }
    public List<PetSkin> Skins { get; }
    public PetSkin Skin { get; private set; }
    readonly RelationshipFeedback relationshipFeedback;
    RelationshipFeedbackWindow? relationshipNotice;
    public RelationshipRuntime Relationships {get;}
    public RelationshipService RelationshipService=>Relationships.Service;
    public string RelationshipCompanionId=>RelationshipIdentity.Resolve(DataDirectory,Skin.PickerKey,Skin.OfficialCharacterId,Skin.Id);
    public RelationshipPackContent? RelationshipPack=>Skin.Relationship;
    public void RecordVisit()=>Relationships.EnqueueVisit(RelationshipCompanionId,true);
    public ConversationSession Session { get; }
    public ConversationQueue Queue { get; }
    internal DesktopWorkspaces WorkBindings { get; }
    public DictationSession Dictation { get; }
    public GeminiLiveSession Live { get; }
    public ApiClient Api { get; }
    internal AuthorizationAccounts Authorization { get; }
    Dafeiyu.ImChannels.ImChannelManager? imChannels;
    internal Dafeiyu.ImChannels.ImChannelManager ImChannels => imChannels ??= new Dafeiyu.ImChannels.ImChannelManager(DataDirectory,()=>Settings.Copy(),DataMaintenance);
    public GeneratedImageStore ImageStore { get; }
    public ImageGenerationClient ImageClient { get; }
    public ImageGenerationTaskManager ImageTasks { get; }
    public ImageAssetUsageRegistry ImageUsage { get; }
    public ImageAssetManagementService ImageManagement { get; }
    public Task ImageServicesShutdown { get; private set; } = Task.CompletedTask;
    public AgentQuestionController Questions { get; } = new();
    public PetWindow Pet { get; }
    public HolidayController Holidays { get; }
    internal bool HolidayBusinessBusy => exiting || Session.IsBusy || Session.NeedsExecutionReconciliation ||
        Session.CurrentAgentTask?.Status is "running" or "needs_reconciliation" or "waiting_approval" or "waiting_input" or "recovering" ||
        Queue.IsRunning || Queue.HasPending || Questions.Requests.Count != 0 || Live.IsActive || Dictation.IsBusy||ProactiveBusy||WorkBindings.Manager.Busy||WorkBindings.Jobs.Manager?.HasActiveJobs==true;
    public string DataDirectory { get; }
    public bool GuideLocked => guide != null || openingGuide;
    public bool HasOpenPanel => ObservationBlockingPanel(false);
    internal bool ObservationBlockingPanel(bool manual)=>GuideLocked||chatHosts.Any(host=>host.IsVisible)||proactiveHistory?.IsVisible==true||(!manual&&settingsWindow?.IsVisible==true)||liveWindow?.IsVisible==true;
    public event Action? Changed;
    public DesktopController(IClassicDesktopStyleApplicationLifetime desktop, DesktopRuntime? runtime = null, Func<GeneratedImageStore, ImageGenerationClient>? imageClientFactory = null, HolidayController? holidays = null, Func<SpriteAssets>? spriteAssetsFactory = null, Func<Func<OfficialCompanionInstallation, CancellationToken, Task>, IOfficialCompanionSource>? officialSourceFactory = null,Func<string,AgentJobApplicationService>? jobsFactory=null,AuthorizationAccounts? authorization=null)
    {
        lifetime = desktop;
        runtime ??= new MacRuntime();
        this.runtime = runtime;
        Authorization = authorization ?? AuthorizationAccounts.Default;
        DataDirectory = runtime.DataDirectory;
        Relationships=new RelationshipRuntime(DataDirectory,action=>Dispatcher.UIThread.Post(action),DataMaintenance);
        Directory.CreateDirectory(DataDirectory);
        Holidays = holidays ?? new HolidayController(new HolidayCalendar(), SpriteAssets.BundledEbao?.CreateHolidayCatalog() ?? new HolidayCatalog(), new HolidayStateStore(Path.Combine(DataDirectory, "holiday-state.json")));
        InitializeHolidayKeepsakes();
        runtime.InitializeProtection();
        var settingsPath = Path.Combine(DataDirectory, "settings.json");
        bool firstLaunch = !File.Exists(settingsPath);
        store = new SettingsStore(settingsPath); Settings = store.Load();
        TextResources.ConfigureStartupLanguage(Settings.UiLanguage);
        try { startupReleaseNotes = ReleaseNotes.ForStartup(DataDirectory, ReleaseInfo.DisplayVersion, !firstLaunch); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(error.GetType().Name); }
        DesktopTheme.Apply(Settings.ThemeMode);
        // The Avalonia client starts in chat; Mac has no local file Agent.
        // Shared settings also serve the WPF client, whose default is work.
        if (firstLaunch || !OperatingSystem.IsWindows()) Settings.AgentEnabled = false;
        var onboarding = OnboardingUpgrade.Prepare(Settings, ReleaseInfo.DisplayVersion);
        if (onboarding.Changed) store.Save(Settings);
        showAutomaticGuide = onboarding.ShowGuide || Environment.GetCommandLineArgs().Contains(ApplicationRestart.ResumeArgument);
        InitializeCompanions(officialSourceFactory);
        companionAssets=spriteAssetsFactory?.Invoke()??new SpriteAssets();
        companionAssets.DefaultClipFailed+=DefaultCompanionFailed;
        Skins = Task.Run(() => SpriteAssets.LoadSkins(DataDirectory)).GetAwaiter().GetResult();
        embeddedEbao = Skins.First(s => s.OfficialCharacterId == "e-bao" && s.BuiltIn && !s.IsPlaceholder);
        Settings.PendingOfficialCompanionId="";
        var requested = ResolveSavedCompanion();
        requested ??= embeddedEbao;
        if(Settings.SelectedCompanionKey.Length==0)Settings.SelectedCompanionKey=requested.PickerKey;
        Skin = RestoreCachedStartupCompanion(requested);
        bool companionFallback=Skin.IsPlaceholder;
        if (companionFallback) { Skin = embeddedEbao; }
        if(Skin.PackageHolidayCatalog!=null)RebuildCompanionCatalogFor(Skin);
        PersonaProfiles.Activate(Settings, Skin.Id, Skin.Prompt, Skin.Voices, Skin.OfficialCharacterId ?? Skin.BuiltinCharacterId);
        if(!companionFallback||Settings.SelectedCompanionKey.Length==0)Settings.SelectedCompanionKey = Skin.PickerKey; store.Save(Settings);
        Api = new ApiClient();
        Observation=new DesktopObservationHost(DataMaintenance,runtime.CreateDesktopObservationCapture());
        TextResources.LanguageChanged+=ObservationLanguageChanged;
        if(File.Exists(Path.Combine(DataDirectory,"im-channels.json")))Dispatcher.UIThread.Post(()=>{_ = ImChannels.RestoreAsync();});
        ImageUsage = new ImageAssetUsageRegistry();
        ImageStore = new GeneratedImageStore(DataDirectory, ImageUsage);
        ImageClient = imageClientFactory?.Invoke(ImageStore) ?? new ImageGenerationClient(ImageStore);
        Session = new ConversationSession(Api, runtime.CreateSpeech(Api), runtime.CreateRecorder, new HistoryStore(Path.Combine(DataDirectory, "history")), () => Settings.SaveChatHistory,maintenance:DataMaintenance);
        Session.AttachmentDataRoot = DataDirectory;
        Session.ProactiveEvents=Observation.Events;
        ImageTasks = new ImageGenerationTaskManager(new ImageGenerationTaskStore(DataDirectory), ImageStore, ImageClient, ImageUsage,DataMaintenance);
        ImageTasks.RestoreAsync(CancellationToken.None).GetAwaiter().GetResult();
        ImageTasks.Concurrency=Settings.ImageGenerationConcurrency;
        imageCompletions=new ImageTaskCompletionTracker(ImageTasks.List());ImageTasks.Changed+=ImageTaskCompleted;
        Session.ImageStore = ImageStore; Session.ImageClient = ImageClient; Session.ImageTasks = ImageTasks; Session.ImageUsage = ImageUsage;
        ImageManagement = new ImageAssetManagementService(ImageStore, ImageUsage, new ImageAssetReferenceResolver(DataDirectory, ImageStore, ImageTasks));
        Session.QuestionProvider = Questions;
        Session.SelectPersona(Skin.Id);
        Dictation = new DictationSession(new ApiClient(), runtime.CreateRecorder, () => Settings,DataMaintenance);
        Session.ConfigureRelationships(Relationships,()=>RelationshipCompanionId);
        // The queue evaluates this callback after WorkBindings has been initialized below.
        Queue = new ConversationQueue(Session, () => WorkBindings!.RootSettings(Session.PersonaId), () => Skin.Name, Path.Combine(DataDirectory, "queue.json"));
        Live = new GeminiLiveSession(() => new GeminiLiveSocket(), runtime.CreateMicrophone, runtime.CreateLiveOutput,DataMaintenance);
        Live.RelationshipCompanion=()=>RelationshipCompanionId;
        Live.LogicalTurnCommitted += turn =>
        {
            var persona=Session.PersonaId;
            void Commit(){if(!exitPrepared)Session.AddLiveTurn(persona,turn.User,turn.Reply,turn.Status,turn.LogicalTurnId,turn.CompanionId,true,turn.CompletedTime);}
            if(Dispatcher.UIThread.CheckAccess())Commit();else Dispatcher.UIThread.InvokeAsync(Commit).GetAwaiter().GetResult();
        };
        Session.StateChanged += Notify; Session.MessageAdded += _ => Notify(); Session.MessageUpdated += _ => Notify(); Session.HistoryChanged += Notify;
        Queue.Changed += Notify; Live.StateChanged += Notify; Dictation.Changed += Notify;
        Questions.Changed += Notify;Questions.Changed+=NotificationQuestionsChanged;
        Session.AgentTaskChanged += Notify;
        WorkBindings=new DesktopWorkspaces(this,runtime,jobsFactory);
        if(Skin.Snapshot!=null||Skin.Bundle!=null)activeCompanionPins=Task.Run(()=>companionAssets.Prepare(Skin)).GetAwaiter().GetResult();
        Pet = new PetWindow(this, companionAssets);ObserveNotificationSession(Session);
        relationshipFeedback=new RelationshipFeedback(Relationships,id=>!exiting&&id==RelationshipCompanionId&&!Settings.QuietMode&&Pet.RelationshipFeedbackAllowed,ShowRelationshipFeedback,null,action=>Dispatcher.UIThread.Post(action));
        ScheduledTasks = new ScheduledTaskRuntime(DataDirectory, DataMaintenance, Api, () => Settings.Copy());
        lifetime.ShutdownRequested+=ShutdownRequested;
        if (!runtime.ShowTray) return;
        using var icon = SpriteAssets.OpenAsset("pet.ico");
        tray = new TrayIcon { Icon = new WindowIcon(icon), ToolTipText = "DeskPet · " + Skin.DisplayName, IsVisible = true };
        tray.Clicked += (_, _) => ShowPet();
        var menu = new NativeMenu();
        void Add(Func<string> text, Action action) { var item = LocalizedUi.With(new NativeMenuItem(text()),"Header",text); item.Click += (_, _) => action(); menu.Items.Add(item); }
        Add(()=>TextResources.Get("desktopController.desktopController.text"), ShowPet); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeA"), () => ShowChat(true)); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeB"), () => ShowChat(false));
        Add(()=>TextResources.Get("desktopObservation.replyLast"),ReplyLastProactive);
        Add(()=>TextResources.Get("desktopObservation.history"),ShowProactiveHistory);
        Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeC"), () => Pet.ShowPalette()); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeD"), ShowSettings); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeE"), ShowGuide); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeF"), ShowAbout); Add(()=>TextResources.Get("desktopController.desktopController.text.alternativeG"), () => Run(ExitAsync));
        tray.Menu = menu;
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { tray });
    }
    public void Start()
    {
        RegisterHotkeys();
        StartScheduledTasks();
        StartCloudSync();
        if (startupReleaseNotes != null || showAutomaticGuide) Dispatcher.UIThread.Post(() => Run(ShowStartupWindowsAsync));
        Dispatcher.UIThread.Post(() => Run(StartOfficialCompanionsAsync));
        if (!string.IsNullOrWhiteSpace(store.Warning)) Dispatcher.UIThread.Post(() => Error(new InvalidOperationException(store.Warning)));
    }

    private async Task ShowStartupWindowsAsync()
    {
        if (startupReleaseNotes is { } notes)
        {
            var window = new ReleaseNotesWindow(notes, Error);
            window.Opened += (_, _) => {
                try { notes.MarkSeen(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(error.GetType().Name); }
            };
            if (Pet.IsVisible) await window.ShowDialog(Pet);
            else
            {
                var closed = new TaskCompletionSource();
                window.Closed += (_, _) => closed.SetResult();
                window.Show();
                await closed.Task;
            }
        }
        if (!exiting && showAutomaticGuide) ShowGuide();
    }
    private void ImageTaskCompleted(ImageGenerationTaskSnapshot task)
    {
        if(!imageCompletions.Observe(task))return;
        Dispatcher.UIThread.Post(()=>{
            if(exiting)return;imageNotificationId=task.Id;
            imageNotification=ShowTrayNotification(()=>TextResources.Get("desktopController.imageTaskCompleted.window"),()=>TextResources.Format("desktopController.imageTaskCompleted.imageNotificationTextImageGenerationMotion",ImageGenerationMotion.Label(task)),()=>TextResources.Get("desktopController.imageTaskCompleted.text"),()=>{if(imageNotificationId!=null){ShowChat(false);fullChat!.ShowImageTask(imageNotificationId);}},"ImageTaskCompletionNotification");
            if(task.State==ImageGenerationTaskState.Succeeded)PlayNotificationCue(NotificationCue.Complete,"image:"+task.Id);else if(task.State is ImageGenerationTaskState.Failed or ImageGenerationTaskState.Interrupted)PlayNotificationCue(NotificationCue.Failure,"image:"+task.Id);
        });
    }
    internal void NotifyWorkChanged()=>Notify();
    internal ChatWindow? WorkApprovalHost(string session)=>chatHosts.FirstOrDefault(host=>host.IsVisible&&host.QuestionSessionId==session);
    private void Notify() {RefreshNotificationSounds();if(Settings.QuietMode){StopNotificationSounds();Dispatcher.UIThread.Post(()=>trayNotification?.Close());}RefreshProactiveGreetingSpeech();Observation.Invalidate(false);Dispatcher.UIThread.Post(() => { ApplyPendingCompanionAppearance(); Changed?.Invoke(); });}
    bool deferredSettingsSave;
    internal event Action? SavedTextProvidersChanged;
    internal event Action<string, AuthorizationAccount>? SubscriptionAccountRemoved;

    internal void BindAvailableSubscription(string protocol, IEnumerable<AuthorizationAccount> accounts)
    {
        BindUnassignedSubscription(protocol, AuthorizationAccounts.OnlyEligibleAccount(accounts));
    }

    internal void BindUnassignedSubscription(string protocol, AuthorizationAccount? account, bool authorized = false)
    {
        if (account == null) return;
        var view = Settings.ProviderSnapshot("text");
        bool changed = false;
        foreach (var provider in view.Providers)
            changed |= AuthorizationAccounts.TryBindUnassigned(provider, protocol, account, authorized);
        if (changed) SaveProviderDraft("text", view, null, false, true);
    }

    internal void BindSubscription(string providerId, string protocol, AuthorizationAccount? account)
    {
        var view = Settings.ProviderSnapshot("text");
        var provider = view.Providers.Find(candidate => candidate.Id == providerId && candidate.Connection.Protocol == protocol);
        if (provider == null) return;
        if (account == null) AuthorizationAccounts.ClearBinding(provider);
        else AuthorizationAccounts.Bind(provider, account);
        SaveProviderDraft("text", view, null, false, true);
    }

    internal async Task DisconnectSubscriptionAsync(TextProviderSettings provider, AuthorizationAccount account, CancellationToken token)
    {
        string protocol = provider.Connection.Protocol;
        var selected = provider.Copy();
        AuthorizationAccounts.Bind(selected, account);
        bool confirmed = await Authorization.DisconnectAsync(selected, account.Id, token);
        RemoveSubscriptionBinding(protocol, account);
        if (!confirmed) throw new ApiException(AuthorizationAccounts.LocalDisconnectNotice(protocol));
    }

    internal void RemoveSubscriptionBinding(string protocol, AuthorizationAccount account)
    {
        try
        {
            using (DataMaintenance.EnterActivity())
            {
                var draft = Settings.Copy();
                if (!AuthorizationAccounts.RemoveBindings(draft, protocol, account)) return;
                Observation.Invalidate();
                store.Save(draft);
                var previous = Settings.Copy();
                AuthorizationAccounts.RemoveBindings(Settings, protocol, account);
                Observation.Policy.RefreshConfiguration(previous, Settings);
                ObservationReason = ObservationReason.Allowed;
                deferredSettingsSave = false;
                Notify();
            }
            SavedTextProvidersChanged?.Invoke();
            Authorization.BindingChanged();
        }
        finally { SubscriptionAccountRemoved?.Invoke(protocol, account); }
    }

    internal void SaveProviderDraft(string kind,ServiceProviderSettings view,ModelReference? imageModel,bool imageChanged,bool providerChanged)
    {
        Observation.Invalidate();
        using(DataMaintenance.EnterActivity()){
            var draft=Settings.Copy();var selected=view.Providers.Single(p=>p.Id==view.ActiveProviderId);
            if(providerChanged)draft.ApplyProviders(kind,view.Providers.Select(p=>p.Copy()).ToList(),selected.Id,selected.Connection.Copy());
            if(imageChanged)draft.ImageDescriptionModel=imageModel?.Copy();store.Save(draft);
            var previousObservationSettings=Settings.Copy();
            if(providerChanged)Settings.ApplyProviders(kind,view.Providers.Select(p=>p.Copy()).ToList(),selected.Id,selected.Connection.Copy());
            if(imageChanged)Settings.ImageDescriptionModel=imageModel?.Copy();Observation.Policy.RefreshConfiguration(previousObservationSettings,Settings);if(kind=="text"&&(providerChanged||imageChanged))ObservationReason=ObservationReason.Allowed;deferredSettingsSave=false;ImageTasks.Concurrency=Settings.ImageGenerationConcurrency;Notify();
        }
        if (kind == "text" && providerChanged)
        {
            SavedTextProvidersChanged?.Invoke();
            Authorization.BindingChanged();
        }
    }
    internal void SaveWebSearchDraft(WebSearchSettings search)
    {
        using(DataMaintenance.EnterActivity()){var draft=Settings.Copy();draft.WebSearch=search.Copy();store.Save(draft);Settings.WebSearch=search.Copy();Notify();}
    }
    internal void SaveGitHubConnection(ConnectionSettings connection, string? login, string repository)
    {
        using (DataMaintenance.EnterActivity())
        {
            var draft = Settings.Copy();
            draft.GitHub = connection.Copy();
            draft.GitHubLocalAccount = login;
            draft.GitHubRepository = repository;
            store.Save(draft);
            Settings.GitHub = draft.GitHub;
            Settings.GitHubLocalAccount = draft.GitHubLocalAccount;
            Settings.GitHubRepository = draft.GitHubRepository;
            Notify();
        }
    }
    internal void SetThemeMode(string mode)
    {
        mode = ThemeColors.Normalize(mode);
        bool changed = Settings.ThemeMode != mode;
        Settings.ThemeMode = mode;
        if (DesktopTheme.Mode != mode) DesktopTheme.Apply(mode);
        if (changed) Save();
    }
    public void Save() { Observation.Invalidate();if(DataMaintenance.IsMaintenanceActive||observationSaving){deferredSettingsSave=true;return;}store.Save(Settings);deferredSettingsSave=false;ImageTasks.Concurrency=Settings.ImageGenerationConcurrency; Notify(); }
    internal async Task<string> FlushDeferredSettingsAsync()
    {
        if(!deferredSettingsSave)return "";
        try{using(await DataMaintenance.BeginAsync()){do{deferredSettingsSave=false;await store.SaveExactSnapshotAsync(Settings);}while(deferredSettingsSave);}return "";}
        catch(Exception){deferredSettingsSave=true;return TextResources.Get("dataManagement.pendingSaveFailed");}
    }
    internal async Task RestoreDefaultPreferencesAsync()
    {
        await Observation.DrainAsync();
        await store.RestoreDefaultPreferencesAsync(Settings,DataMaintenance);
    }
    internal void ApplyRestoredPreferences()
    {
        DesktopTheme.Apply(Settings.ThemeMode);RegisterHotkeys();ImageTasks.Concurrency=Settings.ImageGenerationConcurrency;
        foreach(var session in new[]{Session}.Concat(WorkBindings.Manager.OpenWorkspaces.Select(w=>w.Session)).Concat(ProactiveBindingsSnapshot().Select(b=>b.Session)).Distinct())session.SetVolume(Settings.Volume);
        Live.SetVolume(Settings.Volume);Pet.ApplySettings();Pet.ConfigureGreetings();Notify();
    }
    public void SetUiLanguage(string code)
    {
        Observation.Invalidate();
        UiLanguageChange.Apply(store,Settings,code);
        Notify();
    }
    public void ShowPet() { bool visible=Pet.IsPetVisible;if(!visible){operationGestures.VisibilityGesture();operationLaunchObserved=true;}if (!Pet.IsVisible) Pet.Show(); Pet.Clamp();Relationships.EnqueueVisit(RelationshipCompanionId,Pet.IsPetVisible);if(!visible&&Pet.IsPetVisible)PlayCompanionOperation(CompanionOperationCue.Appear); }
    public void HidePet(){bool visible=Pet.IsPetVisible;operationGestures.VisibilityGesture();operationLaunchObserved=true;Pet.Hide();if(visible&&!Pet.IsPetVisible)PlayCompanionOperation(CompanionOperationCue.Hide); }
    public void ShowChat(bool quick)
    {
        Observation.Invalidate();
        var window = quick ? quickChat : fullChat;
        if (window == null)
        {
            window = new ChatWindow(this, quick);
            if (quick) quickChat = window; else fullChat = window;
            window.Closed += (_, _) => { if (quick) quickChat = null; else fullChat = null; };
        }
        window.Show(); window.Activate();
    }
    public void ShowSettings()
    {
        Observation.Invalidate();
        if (settingsWindow == null) { settingsWindow = new SettingsWindow(this); settingsWindow.Closed += (_, _) => settingsWindow = null; }
        settingsWindow.Show(); settingsWindow.Activate();
    }
    public void ShowSettingsSection(string section) { ShowSettings(); settingsWindow!.SelectSection(section); }
    internal Window? GuideMainWindow => settingsWindow?.IsVisible==true&&settingsWindow.WindowState!=WindowState.Minimized?settingsWindow:fullChat?.IsVisible==true&&fullChat.WindowState!=WindowState.Minimized?fullChat:null;
    internal void ApplyGuideLanguage(string code)=>UiLanguageChange.ApplyAndContinueGuide(store,Settings,code);
    internal Task RestartForRelationshipRecoveryAsync()=>RestartApplicationAsync(false);
    async Task RestartApplicationAsync(bool resumeOnboarding)
    {
        ApplicationRestart.Request(resumeOnboarding);
        try{await ExitAsync();}catch{ApplicationRestart.Requested=false;throw;}
    }
    internal async Task RepairImageDeliveryAsync(string id)
    {
        if(exiting)throw new OperationCanceledException(TextResources.Get("desktopController.repairImageDeliveryAsync.text"));
        var task=ImageTasks.Get(id);bool persistent=task!=null&&task.Origin.ConversationId!=Session.ImageConversationId;
        if(persistent)await WorkBindings.Jobs.EnsureWritableAsync(CancellationToken.None);
        var sessions=new[]{Session}.Concat(WorkBindings.Manager.OpenWorkspaces.Select(workspace=>workspace.Session));
        await ImageTaskCenterState.RepairExistingAsync(ImageTasks,ImageStore,ImageUsage,sessions,persistent?WorkBindings.Snapshot:null,DataDirectory,id,Settings.SaveChatHistory,CancellationToken.None,persistent?WorkBindings.Manager:null);
    }
    public void ShowImages(GeneratedImage? image = null) { ShowChat(false); fullChat!.ShowImages(image); }
    internal void RegisterChatHost(ChatWindow host) => chatHosts.Add(host);
    internal void ChatHostClosed(ChatWindow host)
    {
        chatHosts.Remove(host);
        // True exit owns question cleanup in the tracked drain. The view must
        // not read PersonaId (the session writer gate) after the exit deadline.
        if(exiting)return;
        var session = host.QuestionSessionId;
        if (!chatHosts.Any(other => other.IsVisible && other.QuestionSessionId == session)) Questions.CancelSession(session);
    }
    internal void WorkViewChanged(ChatWindow host,string oldSession)
    {if(!chatHosts.Any(other=>other!=host&&other.IsVisible&&other.QuestionSessionId==oldSession))Questions.CancelSession(oldSession);Notify();}
    public void ShowLive()
    {
        if (liveWindow == null) { liveWindow = new LiveWindow(this); liveWindow.Closed += (_, _) => liveWindow = null; }
        liveWindow.Show(); liveWindow.Activate();
    }
    public void ShowGuide()
    {
        if (openingGuide) return;
        if (guide != null) { guide.Activate(); return; }
        openingGuide = true;
        Run(async () =>
        {
            try
            {
                await Queue.PauseAsync(); await Dictation.CancelAsync(); await Live.StopAsync(); await Session.StopAsync();
                if (guide != null) { guide.Activate(); return; }
                guide = new GuideWindow(this); guide.Closed += (_, _) => { guide = null; Notify(); Run(StartOfficialCompanionsAsync); }; guide.Show();
            }
            finally { openingGuide = false; }
        });
    }
    public void ShowAbout() => new AboutWindow(this).Show();
    public void RegisterHotkeys()
    {
        foreach (var binding in hotkeys) binding.Dispose(); hotkeys.Clear();
        if (!OperatingSystem.IsMacOS()) return;
        // Carbon key codes: Space, D, H. Defaults remain explicit in Settings UI.
        foreach (var binding in new (string Id, uint Key, Action Action)[] { ("chat", 49, () => ShowChat(true)), ("show", 2, ShowPet), ("hide", 4, HidePet) })
        {
            if (!Settings.Hotkeys.TryGetValue(binding.Id, out var value) || value != "enabled") continue;
            try { hotkeys.Add(MacServices.RegisterHotKey(binding.Key, MacHotKeyModifiers.Command | MacHotKeyModifiers.Shift, () => Dispatcher.UIThread.Post(binding.Action))); }
            catch (Exception e) { Error(new InvalidOperationException(TextResources.Format("desktopController.registerHotkeys.error",binding.Id,e.Message))); }
        }
    }
    public void Run(Func<Task> action) => _ = RunSafe(action);
    public Task<bool> RequestMicrophoneAccessAsync() => runtime.RequestMicrophoneAccessAsync();
    public async Task StopAsync() { await Dictation.CancelAsync(); await Queue.PauseAsync(); await Live.StopAsync(); }
    private async Task RunSafe(Func<Task> action) { try { await action(); } catch (OperationCanceledException) { } catch (Exception e) { Error(e); } }
    public void Error(Exception e)
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(() => Error(e)); return; }
        var localized=AgentJobUiText.Error(e);var text=localized!=e.Message?localized:e is ApiException or InvalidOperationException or InvalidDataException or PlatformNotSupportedException ? e.Message : TextResources.Format("desktopController.error.messageEGetType",e.GetType().Name);
        var window = LocalizedUi.Window(()=>(TextResources.Get("desktopController.error.window")), Ui.Text(text), 460, 250); window.Show();
    }
    private void ShutdownRequested(object? sender,ShutdownRequestedEventArgs args) { if(exitPrepared)return;args.Cancel=true;if(!exiting)Run(ExitAsync); }
    public async Task ExitAsync()
    {
        if (exiting) return; Observation.Invalidate();using var admission=DataMaintenance.EnterActivity();exiting = true;StopNotificationSounds();StopProactiveGreetingSpeech();foreach(var host in chatHosts)host.FreezeForExit();
        try
        {
            using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ordinary=ImageTaskCenterState.BeginExitDrain(DrainApplicationForExitAsync,out applicationExitDrain);
            await WorkBindings.StopForExitAsync(deadline.Token).WaitAsync(deadline.Token);
            await ordinary;
            await HolidayKeepsakes.ShutdownAsync();
            await StopScheduledTasksAsync();
            await Dispatcher.UIThread.InvokeAsync(()=>{exitPrepared=true;lifetime.Shutdown();});
        }
        catch(OperationCanceledException error){exiting=false;throw new InvalidOperationException(TextResources.Get("agentJobs.exitBlocked"),error);}
        catch { exiting = false; throw; }
    }
    private async Task DrainApplicationForExitAsync()
    {
        await ObservationSettingsIdle;
        await Observation.DrainAsync();
        await DrainProactiveBindingsAsync();
        if(imChannels!=null)await imChannels.StopAllAsync();
        await Task.WhenAll(ImageTasks.StopAsync(CancellationToken.None),Task.Run(()=>Session.StopAsync()),StopAsync());
        composerDrafts?.Flush();Save();Holidays.RetrySave();await Session.FlushHistoryAsync();await Relationships.FlushAsync();await HolidayKeepsakes.FlushAsync();
    }
    private void FinalizeConversationServices()
    {
        if(Interlocked.Exchange(ref conversationServicesFinalized,1)!=0)return;
        composerDrafts?.Dispose();
        TextResources.LanguageChanged-=ObservationLanguageChanged;Observation.Dispose();
        imChannels?.Dispose();
        Queue.Dispose();
        Dictation.Dispose();
        Live.Dispose();
        Session.Dispose();
        DisposeProactiveBindings();
        Questions.Dispose();
        Relationships.Dispose();
    }
    public void Dispose()
    {
        StopCloudSync();
        if(Interlocked.Exchange(ref disposeStarted,1)!=0)return;
        exiting = true;
        relationshipFeedback.Dispose();relationshipNotice?.Close();
        companionAssets.DefaultClipFailed-=DefaultCompanionFailed;
        companionInstallationBubble?.Shutdown();companionRefreshProgress?.Dispose();
        var companions=ShutdownCompanionsAsync();
        var scheduled = StopScheduledTasksAsync();
        lifetime.ShutdownRequested-=ShutdownRequested;
        CloseAgentJobViews();DisposeNotificationServices();DisposeProactiveGreetingSpeech();
        proactiveHistory?.Close();
        imageNotification?.Close();
        ImageTasks.Changed-=ImageTaskCompleted;
        Session.AgentTaskChanged -= Notify;
        Holidays.RetrySave();
        tray?.Dispose();
        foreach(var binding in hotkeys)binding.Dispose();
        var independent=Task.Run(async()=>
        {
            await scheduled;
            ScheduledTasks.Dispose();
            await ObservationSettingsIdle;
            await Observation.DrainAsync();await DrainProactiveBindingsAsync();
            try{await applicationExitDrain;}catch(Exception){}
            await HolidayKeepsakes.ShutdownAsync();
            await ImageTasks.StopAsync(CancellationToken.None);
            await WorkBindings.StopForExitAsync();
            FinalizeConversationServices();
            await Session.WaitForIdleAsync();
            await Session.FlushHistoryAsync();await Relationships.FlushAsync();
            ImageClient.Dispose();
            ImageStore.Dispose();
        });
        ImageServicesShutdown=Task.WhenAll(companions,independent);
    }
    private Task companionResourceShutdown=Task.CompletedTask;
    private async Task ShutdownCompanionsAsync()
    {
        var deadline=Task.Delay(TimeSpan.FromSeconds(5));
        var source=officialCompanions.ShutdownAsync();
        // Token callbacks, decoded pins and retained snapshots can wait for a
        // real reader's locks. Each owner must finish, never on the UI thread.
        companionResourceShutdown=Task.WhenAll(
            Task.Run(()=>companionLifetime.Cancel()),
            Task.Run(()=>preparation?.Dispose()),
            Task.Run(()=>{
                activeCompanionPins?.Dispose();
                OfficialCompanionSnapshot[] snapshots;
                lock(preparedCompanions){snapshots=companionSnapshots.ToArray();companionSnapshots.Clear();}
                foreach(var snapshot in snapshots)snapshot.Dispose();
            }));
        await OfficialCompanionDownloads.DrainWorkersAsync(Task.WhenAll(source,companionResourceShutdown),deadline).ConfigureAwait(false);
        companionNative.Dispose();
    }
}

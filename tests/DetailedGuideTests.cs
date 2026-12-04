using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class DetailedGuideTests
    {
        static int checks; static readonly BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        static void Pump() { var frame = new DispatcherFrame(); var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) }; timer.Tick += delegate { timer.Stop(); frame.Continue = false; }; timer.Start(); Dispatcher.PushFrame(frame); }
        static T Field<T>(object value, string name) { return (T)value.GetType().GetField(name, hidden).GetValue(value); }
        static IEnumerable<T> All<T>(DependencyObject node) where T : DependencyObject { if (node is T) yield return (T)node; for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) foreach (var e in All<T>(VisualTreeHelper.GetChild(node, i))) yield return e; }
        static Button Button(DependencyObject window, string name) { return All<Button>(window).Single(b => b.Name == name); }
        static void Click(DependencyObject window, string name) { var button = Button(window, name); Check(button.IsEnabled, "enabled action: " + name); button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent)); Pump(); }
        static void WithSpeechPreview(SettingsPage settings,Action<Window> verify)
        {
            Exception failure=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                var dialog=Application.Current.Windows.OfType<Window>().Single(w=>w.Name=="SpeechModelDialog");
                try{verify(dialog);}catch(Exception ex){failure=ex;}finally{dialog.DialogResult=false;}
            }));
            var list=(ListBox)settings.FindControl("SpeechProviderModels");
            Click((ListBoxItem)(list.SelectedItem??list.Items[0]),"EditConfiguredModel");
            if(failure!=null)throw failure;
        }
        static void StartApprovalWithoutSynchronizationContext(OnboardingWindow guide)
        {
            var button=Button(guide,"GuideApprovalDemo");Check(button.IsEnabled,"enabled action: GuideApprovalDemo");
            var previous=SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(null);
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            finally { SynchronizationContext.SetSynchronizationContext(previous); }
            Pump();
        }
        internal static void Go(OnboardingWindow guide, string id) { typeof(OnboardingWindow).GetField("index", hidden).SetValue(guide, Array.FindIndex(OnboardingLessons.All, l => l.Id == OnboardingLessons.ResolveLessonId(id))); typeof(OnboardingWindow).GetMethod("Navigate", hidden).Invoke(guide, null); Pump(); }
        static void Capture(Window window, string path) { var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32); bitmap.Render(window); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using (var output = File.Create(path)) png.Save(output); }
        static void CheckGuideLayout(OnboardingWindow guide,string root)
        {
            string language=TextResources.CurrentLanguage;double maximum=guide.MaxHeight;
            foreach(string code in new[]{"zh_CN","de_DE"}){
                TextResources.ApplyLanguage(TextResources.PrepareLanguage(code));Pump();
                All<TextBlock>(guide).Single(t=>t.Name=="GuideInstruction").Text=String.Join("\n\n",Enumerable.Repeat("A longer guide explanation remains scrollable inside its body.",30));
                foreach(int height in new[]{540,400,320}){
                    guide.MaxHeight=height;guide.Height=height;guide.UpdateLayout();Pump();
                    var body=All<ScrollViewer>(guide).Single(s=>s.Name=="GuideBodyScroll");var footer=All<StackPanel>(guide).Single(s=>s.Name=="GuideFooter");double top=footer.TranslatePoint(new Point(),guide).Y,bottom=footer.TranslatePoint(new Point(footer.ActualWidth,footer.ActualHeight),guide).Y;
                    Check(guide.ActualWidth<=391&&body.ActualHeight>0&&body.ScrollableHeight>0&&top>=0&&bottom<=guide.ActualHeight-12,"guide body scrolls while footer stays visible at 390x"+height+" in "+code+" (window="+guide.ActualWidth+"x"+guide.ActualHeight+", body="+body.ActualHeight+", scroll="+body.ScrollableHeight+", footer="+top+".."+bottom+")");
                    Check(All<Button>(footer).Where(b=>b.IsVisible).All(b=>{var p=b.TranslatePoint(new Point(b.ActualWidth,b.ActualHeight),guide);return p.X<=guide.ActualWidth&&p.Y<=guide.ActualHeight;}),"guide navigation and exit actions stay inside narrow constrained footer in "+code);
                    Capture(guide,Path.Combine(root,"guide-layout-"+code+"-"+height+".png"));
                }
            }
            guide.MaxHeight=maximum;TextResources.ApplyLanguage(TextResources.PrepareLanguage(language));Pump();
        }
        [STAThread]
        public static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; PetWindow pet = null; string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "detailed-guide-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); try
            {
                Check(OnboardingLessons.All.Select(l => l.Id).Distinct().Count() == OnboardingLessons.All.Length, "every small lesson has a stable unique ID"); Check(OnboardingLessons.All.GroupBy(l => l.Chapter).Count() == 17, "all existing chapters remain covered"); Check(new[]{"speech.engine","speech.windows","speech.provider","speech.url","speech.model","speech.voice","speech.save","speech.test"}.All(id=>OnboardingLessons.All.Any(l=>l.Id==id)), "TTS keeps engine branches, editable cloud setup, save and explicit playback verification");
                Check(new[]{"network","prepare-packs","persona","gesture","ai0","ai1","ai2","ai3","text-test","speech-test","live-test","dictation-test","approval-demo","work-save","prompt-save","project","section","choose-project"}.All(action=>OnboardingLessons.All.Any(l=>l.Action==action)), "compaction retains real saves, service tests, permission practice and workspace actions");
                Check(!OnboardingLessons.All.Any(l=>l.Id=="speech.key")&&OnboardingLessons.ResolveLessonId("speech.key")=="speech.url"&&OnboardingLessons.ResolveLessonId("editor.context")=="work.process", "removed field lessons migrate to retained functional groups");
                foreach(var language in UiLanguages.Choices.Where(choice=>choice.Code!=UiLanguages.FollowSystem))
                {
                    var catalog=TextResources.PrepareLanguage(language.Code);
                    foreach(var lesson in OnboardingLessons.All.Where(l=>new[]{"search.overview","mcp.intro","text.url","speech.url","asr.url","live.url","work.process","editor.send","text.capacity","project.create"}.Contains(l.Id)))
                    {var key=lesson.Id=="search.overview"?"onboarding.search.detail":lesson.Id=="mcp.intro"?"extensions.mcpOverview":"onboarding.compact."+lesson.Id;var copy=TextResources.Get(key,catalog);Check(!String.IsNullOrWhiteSpace(copy)&&copy!=key,"localized concise functional guidance: "+language.Code+" "+lesson.Id);}
                }
                var cfg = new PetSettings { AutoUpdate = false, GreetingEnabled = false, ReadReplies = false, NotificationSoundsEnabled=false, ShowPredictedMessages = false, FollowCursor = false, Wander = false, HideOnFullscreen = false, UseCloudVoice = false, OnboardingState = "deferred", OnboardingStep = 10, Speech = new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="tts-1",Protocol="openai",ApiKey="fixture"} }; foreach (var key in cfg.Hotkeys.Keys.ToArray()) cfg.Hotkeys[key] = ""; pet = new PetWindow(null, cfg, new SettingsStore(Path.Combine(root, "settings.json")), null); var speech = new HeldSpeech(); typeof(PetWindow).GetField("conversation", hidden).SetValue(pet, new ConversationSession(new Api(), speech, () => null)); pet.Show(); pet.ShowOnboarding(); Pump(); var settings = Field<SettingsPage>(pet, "preferences"); var guide = Field<OnboardingWindow>(pet, "guide");
                Check(guide.CurrentLessonId == "speech.intro" && !pet.LiveActive && speech.Calls == 0, "legacy chapter progress resumes at its first small lesson without audio or network"); Check(Button(guide, "GuideNext").IsEnabled, "introductory lessons do not demand complete credentials");
                Go(guide, "speech.engine"); Click(guide, "GuideNext"); Check(guide.CurrentLessonId == "speech.windows", "system speech takes the non-cloud branch"); Click(guide, "GuideNext"); Check(guide.CurrentLessonId == "speech.save", "system path bypasses all cloud-only credentials"); Click(guide, "GuideNext"); Check(guide.CurrentLessonId == "speech.test" && !Button(guide, "GuideNext").IsEnabled && speech.Calls == 0, "saving TTS does not count as testing or auto-play");
                All<CheckBox>(guide).Single(c => c.Name == "GuideHeardSpeech").IsChecked = true; Pump(); Check(!Button(guide, "GuideNext").IsEnabled, "hearing checkbox alone cannot fake a successful test"); WithSpeechPreview(settings,dialog=>{Click(dialog, "PreviewSpeech"); Check(speech.Calls == 1 && !Button(guide, "GuideNext").IsEnabled, "test requires waiting for real playback task completion"); speech.Complete(); Pump();}); Check(Button(guide, "GuideNext").IsEnabled, "completed playback plus explicit hearing confirmation permits continuing"); Click(guide, "GuideNext"); Check(cfg.OnboardingVerifiedLessons.Contains("speech.test"), "successful explicit test is recorded separately");
                Go(guide, "speech.test");
                WithSpeechPreview(settings,dialog=>{
                    int before=speech.Calls;
                    using(var entered=new ManualResetEventSlim())using(var release=new ManualResetEventSlim()){
                        pet.Store.BeforeExactSave=()=>{entered.Set();if(!release.Wait(10000))throw new IOException("held preview save timed out");};
                        try{
                            Click(dialog,"PreviewSpeech");Check(entered.Wait(3000),"retest waits for old verification to be cleared on disk");
                            Click(dialog,"StopPreviewSpeech");release.Set();
                            var deadline=DateTime.UtcNow.AddSeconds(5);
                            while(!Button(dialog,"PreviewSpeech").IsEnabled&&DateTime.UtcNow<deadline)Pump();
                            Check(Button(dialog,"PreviewSpeech").IsEnabled && speech.Calls==before && !settings.GuideSpeechTestSucceeded,"stopping during the pending save prevents the player from starting after the save completes");
                        }finally{release.Set();pet.Store.BeforeExactSave=null;}
                    }
                    Click(dialog, "PreviewSpeech"); Click(dialog, "StopPreviewSpeech"); speech.Complete(); Pump(); Check(!settings.GuideSpeechTestSucceeded, "stopped playback cannot publish a false success"); Check(!cfg.OnboardingVerifiedLessons.Contains("speech.test"), "retesting clears stale verification until a fresh success"); Click(dialog, "PreviewSpeech"); speech.Complete(); Pump();}); All<CheckBox>(guide).Single(c => c.Name == "GuideHeardSpeech").IsChecked = true; Click(guide, "GuideNext");
                Go(guide, "speech.engine"); var speechList=(ListBox)settings.FindControl("SpeechProviderList");speechList.SelectedItem=speechList.Items.Cast<ListBoxItem>().Single(i=>((TextProviderSettings)i.Tag).Connection.Protocol=="openai");Pump();var speechModels=(ListBox)settings.FindControl("SpeechProviderModels");speechModels.SelectedIndex=0;Pump(); Click(guide, "GuideNext"); Check(guide.CurrentLessonId == "speech.provider", "cloud toggle immediately selects the detailed cloud branch");
                Go(guide, "speech.key"); string resume = guide.CurrentLessonId; guide.Close(); Pump(); Check(cfg.OnboardingState == "deferred" && cfg.OnboardingLessonId == resume, "closing preserves an exact resumable small step"); var saved = pet.Store.Load(); Check(saved.OnboardingLessonId == resume && saved.OnboardingVerifiedLessons.Contains("speech.test"), "small-step progress and test evidence survive settings persistence"); pet.ShowOnboarding(); Pump(); guide = Field<OnboardingWindow>(pet, "guide"); Check(guide.CurrentLessonId == resume, "reopening continues at the saved group"); guide.Close(); Pump(); cfg.OnboardingLessonId="speech.key"; pet.ShowOnboarding(); Pump(); guide=Field<OnboardingWindow>(pet,"guide"); Check(guide.CurrentLessonId=="speech.url"&&cfg.OnboardingVerifiedLessons.Contains("speech.test"), "legacy removed field resumes nearby without resetting test evidence"); Click(guide, "GuideLater"); Check(cfg.OnboardingSkippedLessons.Contains(resume) && !cfg.OnboardingCompletedLessons.Contains(resume), "skip never counts as completed or tested");
                Go(guide, "persona.edit"); ((TextBox)settings.FindControl("PersonaPrompt")).Text = "GUIDE_DRAFT_PRESERVED"; Click(guide, "GuideNext"); Check(((TextBox)settings.FindControl("PersonaPrompt")).Text == "GUIDE_DRAFT_PRESERVED", "small-step navigation preserves unsaved drafts");
                Go(guide, "chat.resize"); var chat = app.Windows.OfType<ChatWindow>().Single(w => w.IsVisible); Click(guide, "GuideMaximizeChat"); Check(chat.WindowState == WindowState.Maximized && Button(guide, "GuideNext").IsEnabled, "window resize lesson reveals the actual sidebar");
                Go(guide, "section.create"); Check(!Button(guide, "GuideNext").IsEnabled, "section practice waits for a real new section"); var sidebar = All<ProjectSidebar>(chat).Single(); sidebar.CreateSection("引导演示分区"); Pump(); Check(Button(guide, "GuideNext").IsEnabled, "real sidebar section creation completes the exercise"); Click(guide, "GuideNext");
                Go(guide, "project.create"); Check(!Button(guide, "GuideNext").IsEnabled, "project practice waits for a real project"); sidebar.CreateProject("引导演示项目", root); Pump(); Check(Button(guide, "GuideNext").IsEnabled, "project creation is permitted during workspace practice");
                Go(guide, "chat.new"); Click(chat, "WorkspaceConversation"); Check(Button(guide, "GuideNext").IsEnabled, "new conversation exercise observes a new draft in the same window");
                Go(guide, "chat.work"); var composer = Field<object>(chat, "composer"); chat.SwitchEntry(true); Pump(); Check(Button(guide, "GuideNext").IsEnabled && chat.CanChooseProject, "working mode practice exposes project selection");
                Go(guide, "project.choose"); var workspace = Field<ConversationWorkspace>(chat, "workspace"); workspace.FollowProject(pet.Projects.Projects.Last()); chat.RefreshAppearance(); Pump(); Check(Button(guide, "GuideNext").IsEnabled, "choosing a real project completes selection practice");
                Go(guide, "chat.private"); chat.SwitchEntry(false); Pump(); Check(Button(guide, "GuideNext").IsEnabled && !chat.CanChooseProject && !All<Button>(chat).Any(b => b.Name == "ConversationProjectPicker"), "ordinary chat practice hides and disables project selection");
                Go(guide, "work.prompt"); Check(settings.FindControl("AgentSystemPrompt").IsVisible, "shared work prompt guide opens its dedicated settings tab");
                foreach(var moved in new[]{new[]{"work.process","AgentDetailedProcess"},new[]{"editor.send","SendShortcut"}}){Go(guide,moved[0]);var movedTarget=settings.FindControl(moved[1]);Check(settings.SelectedNavigationIndex==6&&movedTarget!=null&&movedTarget.IsVisible,"conversation guide locates grouped preferences: "+moved[0]);Check((string)typeof(OnboardingWindow).GetMethod("CurrentScope",hidden).Invoke(guide,null)=="ConversationSettingsPanel","grouped preference lesson permits the conversation panel");}
                Go(guide,"search.overview");Check(settings.SelectedNavigationIndex==7&&settings.FindControl("WebSearchEnabled").IsVisible&&!cfg.WebSearch.Enabled,"search lesson locates settings without enabling or calling search");
                Go(guide,"authorization.subscriptions");
                Check(settings.SelectedNavigationIndex==8&&settings.FindControl("AuthorizationCenterRefreshAll").IsVisible,
                    "subscription lesson opens the actual authorization center");
                Check(Button(guide,"GuideNext").IsEnabled,"subscription lesson requires no account sign-in");
                Click(guide,"GuideNext");
                Check(guide.CurrentLessonId=="authorization.deepseek-web"&&settings.FindControl("DeepSeekWebUsePersona").IsVisible,
                    "DeepSeek Web lesson points directly to the persona switch in the authorization center");
                Click(guide,"GuideNext");
                Check(guide.CurrentLessonId=="text.url"&&settings.SelectedNavigationIndex==1,
                    "the guide returns to model configuration after the optional authorization lessons");
                Go(guide,"text.fetch");
                Check(Field<FrameworkElement>(guide,"target").Name=="AddTextProvider" && !settings.FindControl("FetchTextModels").IsEnabled,
                    "the empty model lesson points at adding a provider before model discovery");
                Go(guide, "speech.intro"); settings.HostWindow.Width = 700; settings.HostWindow.Height = 560; Pump(); Check(guide.ActualHeight <= DesktopInterop.WorkArea(new System.Windows.Interop.WindowInteropHelper(guide).Handle).Height && All<ScrollViewer>(guide).Any(), "guide remains scrollable within a small desktop work area"); Capture(guide, Path.Combine(root, "guide-small-card.png")); Capture(settings.HostWindow, Path.Combine(root, "guide-small-settings.png"));
                CheckGuideLayout(guide,root);
                Go(guide,"work.approval");Check(!Button(guide,"GuideNext").IsEnabled&&!app.Windows.OfType<Window>().Any(w=>w.Name=="AgentApprovalWindow"),"approval practice requires an explicit user action");
                StartApprovalWithoutSynchronizationContext(guide);var approval=app.Windows.OfType<Window>().Single(w=>w.Name=="AgentApprovalWindow");
                Check(approval.IsVisible&&approval.Owner is ChatWindow&&approval.Owner.IsVisible&&approval.WindowStyle==WindowStyle.None&&!All<FrameworkElement>(guide).Any(e=>e.Name=="AgentApprovalCard"),"permission practice uses the real owned operation window");
                Check(All<TextBlock>(approval).Any(t=>t.Text==TextResources.Get("onboardingWindow.showApprovalDemo.reviewReason")),"permission practice clearly identifies its inert scope");
                Check(!All<Button>(approval).Any(b=>b.Name=="AllowAgentSession"),"permission practice cannot grant access for a real session");
                Check(guide.TargetName=="RejectAgentOperation"&&guide.HighlightVisible,"guide spotlight locates the actual approval controls");Capture(approval,Path.Combine(root,"guide-real-approval.png"));Click(approval,"RejectAgentOperation");Pump();Check(Button(guide,"GuideNext").IsEnabled&&!cfg.OnboardingVerifiedLessons.Contains("work.approval"),"rejecting completes practice without claiming terminal verification");
                Check(guide.TargetName==OnboardingLessons.All.Single(l=>l.Id=="work.approval").Target,"approval completion restores the lesson spotlight without a synchronization context");
                StartApprovalWithoutSynchronizationContext(guide);Check(app.Windows.OfType<Window>().Any(w=>w.Name=="AgentApprovalWindow"),"permission practice can be repeated explicitly");Go(guide,"work.terminal");Pump();Check(!app.Windows.OfType<Window>().Any(w=>w.Name=="AgentApprovalWindow")&&!pet.Conversation.IsBusy,"leaving permission practice cancels its pending request without running a command");
                Go(guide,"mcp.intro");var mcpHost=app.Windows.OfType<ChatWindow>().Single(w=>w.IsVisible);Check(All<FrameworkElement>(mcpHost).Any(e=>e.Name=="McpSettingsPanel"&&e.IsVisible)&&All<FrameworkElement>(mcpHost).Any(e=>e.Name=="AddMcpServer"&&e.IsVisible),"MCP lesson locates the Plugins page outside settings");Check(pet.McpConnections.Status.Length==0,"reading MCP lessons never connects or starts a server");Go(guide,"work.terminal");Check(settings.FindControl("AgentTerminalPolicy")!=null&&settings.FindControl("WorkSettingsPanel")!=null,"returning from MCP restores work settings navigation");
                Go(guide, "finish.summary"); Capture(guide, Path.Combine(root, "guide-summary.png")); Check(All<TextBlock>(guide).Any(t => t.Text.Contains("实际验证 1")), "summary distinguishes actual verification from reading and skipped items"); Click(guide, "GuideNext"); Check(guide.CurrentLessonId=="finish.congratulations"&&guide.IsVisible,"summary enters the dedicated congratulations page before finishing");Click(guide,"GuideNext"); Check(cfg.OnboardingState == "completed" && !pet.GuideWorkspacePractice && settings.FindControl("SettingsNavigation").IsEnabled, "finishing restores all guide locks");
                Console.WriteLine("Detailed guide tests: " + checks + " passed; screenshots: " + root); return 0;
            }
            catch (Exception e) { Console.WriteLine("FAIL " + e); return 1; }
            finally { foreach (var g in app.Windows.OfType<OnboardingWindow>().ToArray()) g.Close(); foreach (var c in app.Windows.OfType<ChatWindow>().ToArray()) c.Close(); if (pet != null) pet.Close(); app.Shutdown(); }
        }
        sealed class HeldSpeech : IReplySpeech { TaskCompletionSource<bool> pending; public int Calls; public Task SpeakAsync(string text, PetSettings cfg, CancellationToken token) { Calls++; pending = new TaskCompletionSource<bool>(); return pending.Task; } public void Complete() { if (pending != null) pending.TrySetResult(true); } public void Stop() { Complete(); } public void SetVolume(int volume) { } public void Dispose() { Complete(); } }
        sealed class Api : IConversationApi { public Task<string> ChatAsync(ConnectionSettings s, IList<ChatMessage> m, CancellationToken t) { throw new Exception("Unexpected network test"); } public Task<string> TranscribeAsync(ConnectionSettings s, byte[] data, CancellationToken t) { throw new Exception("Unexpected recording"); } public Task<byte[]> SpeechAsync(ConnectionSettings s, string voice, string text, CancellationToken t) { throw new Exception("Unexpected cloud request"); } public void Dispose() { } }
    }
}

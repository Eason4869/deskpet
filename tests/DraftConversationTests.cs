using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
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
    public static class DraftConversationTests
    {
        static int passed,failed;static string root,backgroundCaptures;static readonly BindingFlags hidden=BindingFlags.Instance|BindingFlags.NonPublic;
        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        static extern int DwmGetWindowAttribute(IntPtr handle,int attribute,out int value,int size);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr handle,uint message,IntPtr wParam,
            [System.Runtime.InteropServices.In,System.Runtime.InteropServices.Out] int[] data);
        static void Check(bool ok,string text){if(!ok)throw new Exception(text);}
        static void Run(string name,Action action){try{action();passed++;Console.WriteLine("PASS "+name);}catch(Exception e){failed++;Console.WriteLine("FAIL "+name+": "+e);}}
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var x in All<T>(VisualTreeHelper.GetChild(root,i)))yield return x;}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        static PetWindow Pet(string existing=null,bool restoreSettings=false,Func<IConversationApi> makeApi=null)
        {
            var store=new SettingsStore(Path.Combine(existing??Path.Combine(root,Guid.NewGuid().ToString("N")),"settings.json"));
            var settings=restoreSettings?store.Load():new PetSettings
            {AgentEnabled=false,ReadReplies=false,GreetingEnabled=false,AutoUpdate=false,OnboardingState="completed"};
            settings.Text.BaseUrl="http://127.0.0.1:1";
            settings.Text.Model="fixture";
            foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            var pet=new PetWindow(null,settings,store,null);
            typeof(PetWindow).GetField("workspaces",hidden).SetValue(pet,
                new ConversationWorkspaceManager(store.DirectoryPath,pet.Skin.Id,makeApi??(()=>new Api()),()=>new Silent(),()=>null,()=>settings,()=>true));
            return pet;
        }
        static int Count(PetWindow p){return p.Projects.Projects.Sum(x=>x.Conversations.Count)+p.Projects.UnassignedConversations.Count+p.Projects.QuickConversations.Count;}
        static ChatWindow Chat(){return Application.Current.Windows.OfType<ChatWindow>().Single();}
        static void Send(ChatWindow chat){All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput").Text="draft input";All<Button>(chat).Single(b=>b.Name=="SendMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<15;i++)Pump();}
        [STAThread]public static int Main(string[] args)
        {
            root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"drafts-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var capture=args.FirstOrDefault(arg=>arg.StartsWith("--background-capture=",StringComparison.Ordinal));
            if(capture!=null){backgroundCaptures=capture.Substring("--background-capture=".Length);Directory.CreateDirectory(backgroundCaptures);}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            if(args.Contains("--restored-quick-expansion-only"))
                Run("quick expansion restores a saved maximized window after restart",QuickExpansionAfterRestart);
            else if(args.Contains("--background-close-only"))
            {
                Run("main chat close keeps streaming and queued replies",()=>BackgroundClose(false));
                Run("quick chat close keeps streaming and queued replies",()=>BackgroundClose(true));
                Run("work chat close keeps the running work task and queue",()=>BackgroundClose(false,true));
                Run("closing the shell lets a running side chat finish",BackgroundSideClose);
            }
            else if(args.Contains("--quick-expansion-only"))
                Run("expanding quick chat does not activate its destination early",QuickExpansion);
            else
            {
                Run("main chat close keeps streaming and queued replies",()=>BackgroundClose(false));
                Run("quick chat close keeps streaming and queued replies",()=>BackgroundClose(true));
                Run("work chat close keeps the running work task and queue",()=>BackgroundClose(false,true));
                Run("closing the shell lets a running side chat finish",BackgroundSideClose);
                Run("new draft survives window close and application recreation",DurableDraft);
                Run("project selection saves and restores the matching persistent draft scope",ProjectDraftScope);
                Run("quick opening stays unlisted until accepted submission",QuickSubmission);
                Run("failed quick submission retains input without creating a list entry",QuickFailure);
                Run("saved conversation drafts and pending new draft survive switching",SwitchingDrafts);
                Run("expanding quick chat shares its unsent draft without listing it",QuickExpansion);
                Run("quick expansion restores a saved maximized window after restart",QuickExpansionAfterRestart);
                Run("new conversation stays unlisted until first successful send",PendingDraft);
                Run("failed submission retains draft without adding a catalog entry",FailedSubmission);
                Run("project choice is pending until send and then persists under that project",ProjectChoice);
                Run("unassigned conversation appears in recent and can move into a project",Unassigned);
                Run("recent project visibility toggle persists without hiding unassigned chats",RecentFilter);
            }
            app.Shutdown();
            Console.WriteLine("Draft conversation tests: "+passed+" passed, "+failed+" failed");
            return failed==0?0:1;
        }
        static void ProjectDraftScope(){var p=Pet();string data=p.Store.DirectoryPath;string projectId;try{p.Settings.AgentEnabled=true;var project=ProjectCatalogStore.CreateProject(p.Projects,"draft target",root);projectId=project.Id;p.ProjectStore.Save(p.Projects);p.NewActiveConversation();Pump();var input=All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput");input.Text="unassigned text";var workspace=p.Workspaces.OpenWorkspaces.Single(x=>x.IsDraft);workspace.FollowProject(project);Pump();Check(input.Text=="","project picker must restore the target scope rather than retain unassigned text");input.Text="project text";Chat().Close();for(int i=0;i<100&&p.Workspaces.OpenCount>0;i++)Pump();}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();p.Close();Pump();}
var restored=Pet(data);try{restored.Settings.AgentEnabled=true;restored.NewProjectConversation(restored.Projects.Projects.Single(x=>x.Id==projectId));Pump();Check(All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput").Text=="project text","project draft restored under the wrong project");restored.NewActiveConversation();Pump();Check(All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput").Text=="unassigned text","project selection overwrote the prior unassigned draft");}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();restored.Close();Pump();}}
        static void DurableDraft(){var p=Pet();string directory=p.Store.DirectoryPath;string value="重启后保留\nunsent draft";try{int before=Count(p);p.NewActiveConversation();Pump();All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput").Text=value;Chat().Close();for(int i=0;i<100&&p.Workspaces.OpenCount>0;i++)Pump();p.NewActiveConversation();Pump();Check(All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput").Text==value,"window close lost draft");Check(Count(p)==before,"unsent draft created history row");Chat().Close();for(int i=0;i<100&&p.Workspaces.OpenCount>0;i++)Pump();}finally{p.Close();Pump();}
var restored=Pet(directory);try{restored.NewActiveConversation();Pump();var input=All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput");Check(input.Text==value,"application recreation lost draft");restored.Settings.Text.BaseUrl="invalid-url";All<Button>(Chat()).Single(x=>x.Name=="SendMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(input.Text==value,"failed submission lost durable draft");restored.Settings.Text.BaseUrl="http://127.0.0.1:1";All<Button>(Chat()).Single(x=>x.Name=="SendMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<15;i++)Pump();restored.NewActiveConversation();Pump();Check(All<MarkdownEditor>(Chat()).Single(x=>x.Name=="MessageInput").Text=="","accepted submission resurrected old new-chat draft");}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();restored.Close();Pump();}}
        static void QuickSubmission(){var p=Pet();try{int before=Count(p);p.ShowQuickChat();Pump();Check(Count(p)==before,"opening quick chat created an empty catalog row");var quick=Application.Current.Windows.OfType<QuickChatWindow>().Single();var input=All<MarkdownEditor>(quick).Single(t=>t.Name=="QuickMessageInput");input.Text="unsent quick draft";Check(Count(p)==before,"typing quick draft created a catalog row");All<Button>(quick).Single(b=>b.Name=="SendQuickMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<15;i++)Pump();Check(Count(p)==before+1&&p.Projects.QuickConversations.Count==1,"quick send did not register exactly one quick conversation");Check(p.ProjectStore.Load().QuickConversations.Count==1,"accepted quick conversation was not saved");quick.Close();Pump();p.ShowQuickChat();Pump();Check(Count(p)==before+1,"reopening quick chat created another empty row");}finally{foreach(var w in Application.Current.Windows.OfType<QuickChatWindow>().ToArray())w.Close();p.Close();Pump();}}
        static void QuickFailure(){var p=Pet();try{p.ShowQuickChat();Pump();int before=Count(p);p.Settings.Text.BaseUrl="invalid-url";var quick=Application.Current.Windows.OfType<QuickChatWindow>().Single();var input=All<MarkdownEditor>(quick).Single(t=>t.Name=="QuickMessageInput");input.Text="keep quick draft";All<Button>(quick).Single(b=>b.Name=="SendQuickMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(Count(p)==before&&input.Text=="keep quick draft","failed quick submit added a catalog row or lost input");}finally{foreach(var w in Application.Current.Windows.OfType<QuickChatWindow>().ToArray())w.Close();p.Close();Pump();}}
        static void SwitchingDrafts(){var p=Pet();try{var owner=ProjectCatalogStore.UnassignedProject(p.Projects,p.Settings);var a=ProjectCatalogStore.CreateConversation(p.Projects,owner.Id,"A");var b=ProjectCatalogStore.CreateConversation(p.Projects,owner.Id,"B");foreach(var c in new[]{a,b}){c.Mode="chat";c.PetId=p.Skin.Id;}p.NewActiveConversation();Pump();var chat=Chat();var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");string pending=chat.ConversationId;input.Text="new draft 中文\nsecond line";p.OpenProjectConversation(owner,a);Pump();input.Text="A unsent 中文";p.OpenProjectConversation(owner,b);Pump();Check(input.Text=="","A input leaked into B");input.Text="B unsent";p.OpenProjectConversation(owner,a);Pump();Check(input.Text=="A unsent 中文","A draft was not restored");p.OpenProjectConversation(owner,b);Pump();Check(input.Text=="B unsent","B draft was not restored");int before=Count(p);p.NewActiveConversation();Pump();Check(chat.ConversationId==pending&&input.Text=="new draft 中文\nsecond line","new conversation button discarded the pending draft");Check(Count(p)==before,"returning to pending draft created a catalog row");p.NewActiveConversation();Pump();Check(chat.ConversationId==pending,"repeated new action allocates another pending workspace");All<Button>(chat).Single(x=>x.Name=="SendMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));for(int i=0;i<15;i++)Pump();Check(Count(p)==before+1&&input.Text=="","sending draft did not register once and clear input");p.NewActiveConversation();Pump();Check(chat.ConversationId!=pending&&input.Text=="","after sending, new conversation reuses stale text");p.OpenProjectConversation(owner,a);Pump();Check(input.Text=="A unsent 中文","sending another draft cleared A input");}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();p.Close();Pump();}}
        static void PendingDraft(){var p=Pet();try{int count=Count(p);p.NewActiveConversation();Pump();Check(Count(p)==count,"new conversation was saved before sending");var chat=Chat();Check(!All<Button>(chat).Any(b=>b.Name=="ConversationProjectPicker"),"ordinary chat exposed project selection");chat.Close();Pump();Check(Count(p)==count,"closing empty draft created a saved chat");}finally{p.Close();Pump();}}
        static void QuickExpansion()
        {
            var p=Pet();
            try
            {
                p.ShowQuickChat();Pump();
                var quick=Application.Current.Windows.OfType<QuickChatWindow>().Single();
                var quickInput=All<MarkdownEditor>(quick).Single(t=>t.Name=="QuickMessageInput");
                quickInput.Text="expand unsent 中文 /";int before=Count(p);
                var quickHandle=new System.Windows.Interop.WindowInteropHelper(quick).Handle;
                var start=DesktopInterop.Bounds(quickHandle);
                var destinationWindow=p.EnsureAppWindow();
                bool showedWithActivation=false,showedOpaque=false;
                destinationWindow.IsVisibleChanged+=delegate{
                    if(!destinationWindow.IsVisible)return;
                    showedWithActivation=destinationWindow.ShowActivated;
                    showedOpaque=destinationWindow.Opacity>0;
                };
                p.ShowChat();
                if(SystemParameters.ClientAreaAnimation)
                {
                    Check(quick.IsVisible,"the real quick chat stays visible while the expansion is being prepared");
                    Window overlay=null;
                    for(int i=0;i<18;i++)
                    {
                        overlay=Application.Current.Windows.OfType<Window>().SingleOrDefault(w=>w.Name=="QuickChatExpansionOverlay");
                        if(overlay!=null)break;
                        Pump();
                    }
                    Check(overlay!=null,"expansion begins after the asynchronous workspace opens");
                    Check(!showedWithActivation&&!showedOpaque,
                        "the full window is staged transparent and does not activate before the expansion");
                    var initialFrame=((Canvas)overlay.Content).Children.OfType<FrameworkElement>().Single();
                    Check(initialFrame.Width>0&&initialFrame.Height>0,"the overlay has a prepared frame as soon as it is visible");
                    var destination=DesktopInterop.Bounds(new System.Windows.Interop.WindowInteropHelper(Chat()).Handle);
                    var frame=DesktopInterop.Bounds(new System.Windows.Interop.WindowInteropHelper(overlay).Handle);
                    Check(frame.Contains(start)&&frame.Contains(destination),
                        "the fixed transition surface covers the source and destination native bounds");
                    Check(QuickChatExpansion.Interpolate(start,destination,0)==start&&QuickChatExpansion.Interpolate(start,destination,1)==destination,
                        "the expansion curve connects the exact source and destination bounds");
                    for(int i=0;i<10&&quick.IsVisible;i++)Pump();
                    Check(!quick.IsVisible,"the overlay takes over before the quick chat is hidden");
                }
                Pump();
                var chat=Chat();
                var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");
                Check(input.Text=="expand unsent 中文 /"&&Count(p)==before,"expanding quick chat lost the draft or saved an empty row");
                input.Text="full window draft";p.ShowQuickChat();Pump();
                Check(quickInput.Text=="full window draft","quick and full views do not share the same conversation draft");
                for(int i=0;i<10&&Application.Current.Windows.OfType<Window>().Any(w=>w.Name=="QuickChatExpansionOverlay");i++)Pump();
                Check(!Application.Current.Windows.OfType<Window>().Any(w=>w.Name=="QuickChatExpansionOverlay")&&chat.Opacity==1,
                    "the expansion restores the complete window and releases its overlay");
                p.ShowChat();Pump();
                var chatHandle=new System.Windows.Interop.WindowInteropHelper(chat).Handle;
                int cloakFlags;
                if(DwmGetWindowAttribute(chatHandle,14,out cloakFlags,sizeof(int))==0)
                    Check((cloakFlags&1)==0,"an already visible full chat remains on screen during expansion");
                for(int i=0;i<10&&Application.Current.Windows.OfType<Window>().Any(w=>w.Name=="QuickChatExpansionOverlay");i++)Pump();
                var resizeLimits=new int[10];
                SendMessage(chatHandle,0x0024,IntPtr.Zero,resizeLimits);
                var dpi=VisualTreeHelper.GetDpi(chat);
                Check(resizeLimits[6]>=(int)Math.Ceiling(chat.MinWidth*dpi.DpiScaleX)&&
                    resizeLimits[7]>=(int)Math.Ceiling(chat.MinHeight*dpi.DpiScaleY),
                    "native resize tracking enforces the full chat minimum size at the current DPI");
                quick.Close();
                chat.Width=780;chat.Height=620;Pump();
                double width=chat.ActualWidth,height=chat.ActualHeight;
                chat.WindowState=WindowState.Maximized;Pump();
                All<Button>(chat).Single(b=>b.Name=="AppClose").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if(SystemParameters.ClientAreaAnimation)Check(chat.IsVisible,"the close button gives the fade time to play");
                for(int i=0;i<10&&chat.IsVisible;i++)Pump();
                Check(!chat.IsVisible,"the fade completes the close");
                var saved=p.Store.Load();
                Check(saved.ChatWindowMaximized&&Math.Abs(saved.ChatWindowWidth-width)<2&&Math.Abs(saved.ChatWindowHeight-height)<2,
                    "closing maximized remembers both the state and normal size");
                p.ShowChat();Pump();
                var reopened=Chat();
                Check(reopened.WindowState==WindowState.Maximized,"the reopened full chat restores maximized state");
                reopened.Close();Pump();
                p.Settings.ChatWindowWidth=400;
                p.Settings.ChatWindowHeight=320;
                p.Settings.ChatWindowMaximized=false;
                p.ShowChat();Pump();
                var clamped=Chat();
                Check(clamped.ActualWidth>=clamped.MinWidth-1&&clamped.ActualHeight>=clamped.MinHeight-1,
                    "restoring an old undersized window honors the minimum");
            }
            finally
            {
                foreach(var w in Application.Current.Windows.OfType<QuickChatWindow>().ToArray())w.Close();
                foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();
                p.Close();Pump();
            }
        }
        static void QuickExpansionAfterRestart()
        {
            var original=Pet();
            string directory=original.Store.DirectoryPath;
            try
            {
                original.ShowChat();Pump();
                var full=Chat();full.WindowState=WindowState.Maximized;Pump();
                full.Close();Pump();
                Check(original.Store.Load().ChatWindowMaximized,"closing the full window did not persist maximized placement");
            }
            finally
            {
                foreach(var full in Application.Current.Windows.OfType<ChatWindow>().ToArray())full.Close();
                original.Close();Pump();
            }

            var restarted=Pet(directory,restoreSettings:true);
            Exception dispatcherError=null;
            DispatcherUnhandledExceptionEventHandler capture=delegate(object sender,DispatcherUnhandledExceptionEventArgs e)
            {dispatcherError=e.Exception;e.Handled=true;};
            Dispatcher.CurrentDispatcher.UnhandledException+=capture;
            try
            {
                Check(restarted.Settings.ChatWindowMaximized,"the restarted desktop did not load the saved placement");
                restarted.ShowQuickChat();Pump();
                var quick=Application.Current.Windows.OfType<QuickChatWindow>().Single();
                var destination=restarted.EnsureAppWindow();
                bool stagedWithActivation=false;
                destination.IsVisibleChanged+=delegate
                {
                    if(destination.IsVisible&&destination.ShowActivated&&quick.IsVisible)stagedWithActivation=true;
                };
                All<MarkdownEditor>(quick).Single(t=>t.Name=="QuickMessageInput").Text="after restarting";
                var expand=All<Button>(quick).Single(b=>b.Name=="ExpandChat");
                Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Normal,new Action(delegate
                {expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}));
                for(int i=0;i<26 && dispatcherError==null;i++)
                {
                    Pump();
                    if(!quick.IsVisible&&Application.Current.Windows.OfType<ChatWindow>().Any(w=>w.IsVisible&&w.Opacity==1))break;
                }
                Check(dispatcherError==null,"opening the saved maximized window failed: "+dispatcherError);
                var full=Chat();
                Check(!stagedWithActivation,"the maximized window was shown with activation while quick chat was still visible");
                Check(full.IsVisible&&full.Opacity==1&&full.WindowState==WindowState.Maximized&&!quick.IsVisible,
                    "quick expansion did not finish with the saved maximized window fully revealed");
                Check(All<MarkdownEditor>(full).Single(t=>t.Name=="MessageInput").Text=="after restarting",
                    "expanding the maximized window lost the quick draft");
            }
            finally
            {
                Dispatcher.CurrentDispatcher.UnhandledException-=capture;
                foreach(var quick in Application.Current.Windows.OfType<QuickChatWindow>().ToArray())quick.Close();
                foreach(var full in Application.Current.Windows.OfType<ChatWindow>().ToArray())full.Close();
                restarted.Close();Pump();
            }
        }
        static void FailedSubmission(){var p=Pet();try{p.NewActiveConversation();Pump();int before=Count(p);p.Settings.Text.BaseUrl="invalid-url";var chat=Chat();var input=All<MarkdownEditor>(chat).Single(t=>t.Name=="MessageInput");input.Text="retain this draft";All<Button>(chat).Single(b=>b.Name=="SendMessage").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(Count(p)==before&&input.Text=="retain this draft","failed submission saved an empty conversation or lost the draft");}finally{foreach(var chat in Application.Current.Windows.OfType<ChatWindow>().ToArray())chat.Close();p.Close();Pump();}}
        static void ProjectChoice(){var p=Pet();try{var project=ProjectCatalogStore.CreateProject(p.Projects,"chosen",root);int count=project.Conversations.Count;p.NewProjectConversation(project);Pump();Check(project.Conversations.Count==count,"choosing a project eagerly saved an empty chat");Send(Chat());Check(project.Conversations.Count==count+1,"first send did not add chat to selected project");var saved=p.ProjectStore.Load();Check(saved.Projects.Single(x=>x.Id==project.Id).Conversations.Count==count+1,"project membership not persisted");}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();p.Close();Pump();}}
        static void Unassigned(){var p=Pet();try{p.Settings.AgentEnabled=true;var project=ProjectCatalogStore.CreateProject(p.Projects,"target",root);p.NewActiveConversation();Pump();Send(Chat());Check(p.Projects.UnassignedConversations.Count==1,"unassigned chat was not saved independently");var c=p.Projects.UnassignedConversations[0];Check(p.MoveConversation(ProjectCatalogStore.UnassignedProject(p.Projects,p.Settings),project,c),"moving unassigned chat failed");Check(!p.Projects.UnassignedConversations.Any()&&project.Conversations.Any(x=>x.Id==c.Id),"unassigned drag changed or lost chat identity");var workspace=p.Workspaces.OpenWorkspaces.Single(x=>x.Id==c.Id);Check(workspace.Session.History.Messages.Any(x=>x.Content=="draft input"),"move lost conversation history");}finally{foreach(var w in Application.Current.Windows.OfType<ChatWindow>().ToArray())w.Close();p.Close();Pump();}}
        static void RecentFilter(){var catalog=new ProjectCatalog();var project=ProjectCatalogStore.CreateProject(catalog,"project",root);catalog.UnassignedConversations.Add(new ConversationDefinition{Id="unassignedtest",Name="Loose"});var store=new ProjectCatalogStore(Path.Combine(root,"recent.json"));var sidebar=new ProjectSidebar(store,catalog,delegate{},delegate{},delegate{},delegate{},delegate{});var toggle=All<Button>(sidebar).Single(b=>b.Name=="ToggleSection_recent");Check(All<Button>(sidebar).Any(b=>b.Name=="RecentConversation_unassignedtest")&&!All<Button>(sidebar).Any(b=>b.Name=="RecentConversation_"+project.Conversations[0].Id),"recent defaults to conversations without a project");var arrow=((StackPanel)toggle.Content).Children.OfType<FrameworkElement>().Single(x=>x.Name=="SidebarSectionArrow");Check(arrow.Opacity==0,"section arrow starts hidden");var option=toggle.ContextMenu.Items.OfType<MenuItem>().Single(m=>m.Name=="RecentShowProjects");Check(!option.IsChecked,"project display starts disabled");option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(All<Button>(sidebar).Any(b=>b.Name=="RecentConversation_"+project.Conversations[0].Id),"project conversations appear when enabled");var reloaded=new ProjectSidebar(store,store.Load(),delegate{},delegate{},delegate{},delegate{},delegate{});Check(All<Button>(reloaded).Any(b=>b.Name=="RecentConversation_"+project.Conversations[0].Id),"project visibility survives reload");toggle=All<Button>(reloaded).Single(b=>b.Name=="ToggleSection_recent");option=toggle.ContextMenu.Items.OfType<MenuItem>().Single(m=>m.Name=="RecentShowProjects");option.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));Check(All<Button>(reloaded).Any(b=>b.Name=="RecentConversation_unassignedtest")&&!All<Button>(reloaded).Any(b=>b.Name=="RecentConversation_"+project.Conversations[0].Id),"disabling retains unassigned chats");sidebar.Dispose();reloaded.Dispose();}
        static void WaitFor(Func<bool> predicate,string message)
        {
            var deadline=DateTime.UtcNow.AddSeconds(6);
            while(!predicate()&&DateTime.UtcNow<deadline)Pump();
            Check(predicate(),message);
        }

        static void BackgroundClose(bool isQuick,bool isWork=false)
        {
            var model=new DelayedReplies();
            string kind=isQuick?"quick":isWork?"work":"main";
            var pet=Pet(Path.Combine(root,"bg-"+kind),makeApi:()=>model);
            try
            {
                pet.Settings.Text.StreamReplies=true;
                pet.Settings.AgentEnabled=isWork;
                if(isWork){pet.Settings.AgentWorkspace=root;pet.Settings.Text.ToolSupport=CapabilitySupport.Supported;}
                Action show=isQuick?(Action)pet.ShowQuickChat:pet.ShowChat;
                Func<Window> host=()=>isQuick?(Window)Application.Current.Windows.OfType<QuickChatWindow>().Single():Chat();
                show();Pump();
                var original=host();
                var workspace=pet.Workspaces.OpenWorkspaces.Single();
                var session=workspace.Session;
                var editor=All<MarkdownEditor>(original).Single(editorView=>editorView.Name==(isQuick?"QuickMessageInput":"MessageInput"));
                editor.Text="background first";
                All<Button>(original).Single(button=>button.Name==(isQuick?"SendQuickMessage":"SendMessage"))
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(()=>model.FirstEntered.Task.IsCompleted&&session.IsBusy&&!workspace.IsDraft,"the first reply is streaming in the opened conversation");
                if(isWork)Check(session.CurrentAgentTask!=null&&session.CurrentAgentTask.Status=="running","the work fixture owns a live agent task");
                workspace.Queue.Enqueue("background follow-up",conversationOnly:!isWork);

                original.Close();Pump();
                Check(!original.IsVisible&&pet.Workspaces.OpenWorkspaces.Contains(workspace)&&session.IsBusy,
                    "closing the host leaves the same active workspace owned by the application");
                Check(!model.FirstEntered.Task.Result.IsCancellationRequested,"closing does not cancel the model call");
                model.FirstReply.SetResult("First reply completed in the background.");
                WaitFor(()=>model.SecondEntered.Task.IsCompleted||workspace.Queue.IsPaused,"the queued follow-up starts while the chat is closed");
                Check(model.SecondEntered.Task.IsCompleted,"queued follow-up did not start. Queue: "+workspace.Queue.Notice+" History: "+session.HistoryWarning+" Task: "+session.AgentTaskWarning);

                show();Pump();
                var reopened=host();
                var reopenedSession=(ConversationSession)reopened.GetType().GetField("session",hidden).GetValue(reopened);
                Check(!ReferenceEquals(reopened,original)&&ReferenceEquals(session,reopenedSession)&&session.IsBusy,
                    "reopening mounts a new window on the same streaming session");
                Check(session.History.Messages.Any(message=>message.Content.EndsWith("First reply completed in the background.",StringComparison.Ordinal)&&message.Status=="complete"),
                    "the first reply is complete in the reopened conversation");
                CaptureBackground(reopened,kind+"-pending");

                reopened.Close();Pump();
                model.SecondReply.SetResult("Follow-up completed while closed.");
                WaitFor(()=>!session.IsBusy&&!workspace.Queue.IsRunning&&!workspace.Queue.HasPending,"the background queue drains");
                show();Pump();
                reopened=host();
                Check(ReferenceEquals(session,reopened.GetType().GetField("session",hidden).GetValue(reopened))&&
                    session.History.Messages.Any(message=>message.Content.EndsWith("Follow-up completed while closed.",StringComparison.Ordinal)&&message.Status=="complete"),
                    "reopening still shows the follow-up that finished with the window closed");
                if(isWork)Check(session.CurrentAgentTask.Status=="complete","the background work task reaches complete");
                Check(!ProjectCatalogStore.AllConversations(pet.Projects).Single(item=>item.Id==workspace.Id).HasUnreadCompletion,
                    "the reopened visible conversation acknowledges the completed reply");
                CaptureBackground(reopened,kind+"-completed");
            }
            finally
            {
                model.FirstReply.TrySetResult("cleanup");
                model.SecondReply.TrySetResult("cleanup");
                foreach(var window in Application.Current.Windows.OfType<Window>().Where(window=>window is QuickChatWindow||window is ChatWindow).ToArray())
                    window.Close();
                pet.Close();Pump();
            }
        }

        static void BackgroundSideClose()
        {
            var model=new DelayedReplies();
            var pet=Pet();
            try
            {
                pet.Settings.Text.StreamReplies=true;
                pet.ShowChat();Pump();
                var original=Chat();
                original.OpenSideChat();Pump();
                var pane=((PreviewWorkspace)typeof(ChatWindow).GetField("filePreview",hidden).GetValue(original)).Pages<SideChatPane>().Single();
                var session=pane.Session;
                typeof(ConversationSession).GetField("api",hidden).SetValue(session,model);
                var reply=pane.SendAsync("background first");
                WaitFor(()=>model.FirstEntered.Task.IsCompleted,"the side chat starts streaming");
                original.Close();Pump();
                Check(!original.IsVisible&&session.IsBusy&&!model.FirstEntered.Task.Result.IsCancellationRequested,
                    "closing the host leaves the separate side chat request running");
                model.FirstReply.SetResult("Side chat replied while closed.");
                WaitFor(()=>reply.IsCompleted,"side chat completes with no open host");
                reply.GetAwaiter().GetResult();
                Func<TrayNotificationWindow[]> notices=()=>Application.Current.Windows.OfType<TrayNotificationWindow>().Where(window=>
                    window.IsVisible&&All<TextBlock>(window).Any(label=>label.Name=="TrayNotificationMessage"&&
                        label.Text=="Side chat replied while closed.")).ToArray();
                WaitFor(()=>notices().Length>0,"the closed side chat publishes its completion notice");
                var notice=notices().Single();
                CaptureBackground(notice,"side-notice");
                All<Button>(notice).Single(button=>button.Name=="OpenTrayNotification").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitFor(()=>Application.Current.Windows.OfType<ChatWindow>().Any(window=>window.IsVisible),"the side notification opens its parent");
                var reopened=Chat();
                var preview=(PreviewWorkspace)typeof(ChatWindow).GetField("filePreview",hidden).GetValue(reopened);
                Check(preview!=null&&ReferenceEquals(preview.Selected,pane)&&
                    session.History.Messages.Any(message=>message.Content=="Side chat replied while closed."&&message.Status=="complete"),
                    "reopening reattaches the same side chat and its background reply");
                CaptureBackground(reopened,"side-completed");
            }
            finally
            {
                model.FirstReply.TrySetResult("cleanup");
                foreach(var window in Application.Current.Windows.OfType<ChatWindow>().ToArray())window.Close();
                pet.Close();Pump();
            }
        }

        static void CaptureBackground(Window window,string name)
        {
            if(String.IsNullOrEmpty(backgroundCaptures))return;
            window.UpdateLayout();
            var content=(FrameworkElement)window.Content;
            var bounds=new Rect(0,0,content.ActualWidth,content.ActualHeight);
            var visual=new DrawingVisual();
            using(var dc=visual.RenderOpen())dc.DrawRectangle(new VisualBrush(content),null,bounds);
            var view=new RenderTargetBitmap((int)Math.Ceiling(bounds.Width),(int)Math.Ceiling(bounds.Height),96,96,PixelFormats.Pbgra32);
            view.Render(visual);
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(view));
            using(var file=File.Create(Path.Combine(backgroundCaptures,"lifecycle-"+name+".png")))encoder.Save(file);
        }

        sealed class DelayedReplies:IConversationApi,IStreamingConversationApi,IAgentConversationApi
        {
            internal readonly TaskCompletionSource<CancellationToken> FirstEntered=new TaskCompletionSource<CancellationToken>();
            internal readonly TaskCompletionSource<CancellationToken> SecondEntered=new TaskCompletionSource<CancellationToken>();
            internal readonly TaskCompletionSource<string> FirstReply=new TaskCompletionSource<string>();
            internal readonly TaskCompletionSource<string> SecondReply=new TaskCompletionSource<string>();
            public async Task<string> ChatStreamAsync(ConnectionSettings settings,IList<ChatMessage> messages,Action<string> onDelta,CancellationToken cancel)
            {
                bool first=!FirstEntered.Task.IsCompleted;
                var reply=first?FirstReply:SecondReply;
                using(cancel.Register(()=>reply.TrySetCanceled()))
                {
                    onDelta("Streaming in the background.");
                    (first?FirstEntered:SecondEntered).TrySetResult(cancel);
                    return await reply.Task.ConfigureAwait(false);
                }
            }
            public Task<string> ChatAgentAsync(ConnectionSettings settings,IList<ChatMessage> messages,AgentWorkspace workspace,
                Action<string> delta,Action<string> reasoning,Action<AgentToolEvent> tool,bool stream,CancellationToken cancel)
            {
                return ChatStreamAsync(settings,messages,delta,cancel);
            }

            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken cancel){return Task.FromResult("Background conversation");}
            public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] wave,CancellationToken cancel){throw new NotSupportedException();}
            public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string text,CancellationToken cancel){throw new NotSupportedException();}
            public void Dispose(){}
        }

        sealed class Api:IConversationApi{public Task<string> ChatAsync(ConnectionSettings s,IList<ChatMessage> m,CancellationToken t){return Task.FromResult("reply");}public Task<string> TranscribeAsync(ConnectionSettings s,byte[] b,CancellationToken t){return Task.FromResult("");}public Task<byte[]> SpeechAsync(ConnectionSettings s,string v,string text,CancellationToken t){return Task.FromResult(new byte[0]);}public void Dispose(){}}
        sealed class Silent:IReplySpeech{public Task SpeakAsync(string s,PetSettings p,CancellationToken t){return Task.FromResult(0);}public void Stop(){}public void SetVolume(int n){}public void Dispose(){}}
    }
}

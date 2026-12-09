using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Forms=System.Windows.Forms;

namespace Dafeiyu.Tests
{
    public static class TrayInteractionTests
    {
        static Application app;static PetWindow pet;static TrayContextMenu menu;static int checks;static string captureDirectory;
        static void Check(bool value,string text){if(!value)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        static object Field(string name){return typeof(PetWindow).GetField(name,BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pet);}
        static MenuItem Item(string name){return menu.Items.OfType<MenuItem>().Single(i=>i.Name==name);}
        static async Task Settle(){await Task.Delay(150);}
        static async Task Invoke(string name){menu.IsOpen=false;Item(name).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Settle();}
        static void Capture()
        {
            menu.UpdateLayout();var image=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);image.Render(menu);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));Directory.CreateDirectory(Path.Combine("work","permissions"));using(var file=File.Create(Path.Combine("work","permissions","tray-context-menu.png")))encoder.Save(file);
        }
        static async Task BackgroundChatNotice(ChatWindow host)
        {
            pet.SetQuietMode(false);
            int opened=0;
            Action publish=()=>pet.ShowBackgroundChatNotice(()=>"Test conversation",()=>"A finished response.",()=>"Open conversation",()=>opened++);
            Func<GreetingBubbleWindow> bubble=()=>app.Windows.OfType<GreetingBubbleWindow>().SingleOrDefault(w=>w.IsVisible);
            Func<TrayNotificationWindow> tray=()=>app.Windows.OfType<TrayNotificationWindow>().SingleOrDefault(w=>w.IsVisible);
            host.Activate();await Settle();Check(host.IsActive,"chat fixture owns input focus");
            publish();
            Check(bubble()==null&&tray()==null,"foreground chat suppresses background popups");
            var dialog=new Window{Owner=host,Width=300,Height=150,ShowInTaskbar=false};
            try
            {
                dialog.Show();dialog.Activate();await Settle();publish();
                Check(dialog.IsActive&&bubble()==null&&tray()==null,"a foreground chat-owned dialog also suppresses background popups");
            }
            finally{dialog.Close();}
            host.WindowState=WindowState.Minimized;await Settle();publish();
            Check(bubble()!=null&&tray()==null&&!bubble().ShowActivated,"unfocused chat uses a passive companion bubble");
            Check(All<TextBlock>(bubble()).Any(x=>x.Text=="A finished response."),"companion bubble includes the actual summary");
            var open=All<Button>(bubble()).Single(b=>b.Content as string=="Open conversation");
            open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(opened==1&&bubble()==null,"companion bubble closes before opening its original destination once");
            publish();pet.HidePet();await Settle();
            Check(bubble()==null&&tray()!=null,"an active bubble moves to the tray when its companion is hidden");
            tray().Close();publish();
            Check(bubble()==null&&tray()!=null,"a hidden companion routes a new background completion to the tray");
            tray().Close();pet.SetQuietMode(true);publish();
            Check(bubble()==null&&tray()==null,"quiet mode suppresses background popups");
            pet.SetQuietMode(false);pet.RestorePet();host.WindowState=WindowState.Normal;host.Activate();await Settle();
        }

        static async Task CompletionRoutes(ChatWindow host)
        {
            var catalog=pet.Projects;
            var project=ProjectCatalogStore.CreateProject(catalog,"发布演练",pet.Store.DirectoryPath);
            var source=project.Conversations[0];
            source.Name="预览版打包检查";source.Mode="work";source.Status="idle";
            var workspace=(ConversationWorkspace)typeof(ChatWindow).GetField("workspace",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(host);
            var reply=new ChatMessage("assistant","Windows 预览版打包已完成。版本号和安装文件均已核对，回归检查通过。");
            var route=typeof(PetWindow).GetMethod("RouteConversationReplyCompletion",BindingFlags.Instance|BindingFlags.NonPublic);
            Action<ConversationDefinition> publish=item=>route.Invoke(pet,new object[]{item,reply,workspace.Session,null});
            Func<GreetingBubbleWindow> bubble=()=>app.Windows.OfType<GreetingBubbleWindow>().SingleOrDefault(w=>w.IsVisible);
            Func<TrayNotificationWindow> tray=()=>app.Windows.OfType<TrayNotificationWindow>().SingleOrDefault(w=>w.IsVisible);

            host.ShowHomePage();host.Activate();await Settle();Check(host.IsActive,"completion fixture owns input focus");
            publish(workspace.Definition);
            Check(!workspace.Definition.HasUnreadCompletion&&bubble()==null&&tray()==null,"current foreground completion stays in the transcript");
            pet.ShowSettings(true);
            await Settle();
            publish(workspace.Definition);
            Check(host.CurrentPage!="home"&&workspace.Definition.HasUnreadCompletion&&bubble()==null&&tray()==null,
                "a foreground settings page still leaves an unread dot for its hidden transcript");
            workspace.Definition.HasUnreadCompletion=false;
            host.ShowHomePage();
            await Settle();
            publish(source);
            typeof(PetWindow).GetMethod("SaveConversationCompletionState",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,null);
            host.RefreshAppearance();await Settle();
            Check(source.HasUnreadCompletion&&bubble()==null&&tray()==null,
                "another foreground conversation completion uses unread status without a popup");
            if(!All<ProjectSidebar>(host).Any(item=>item.IsVisible))
            {
                All<Button>(host).Single(item=>item.Name=="ToggleAppSidebar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle();
            }
            Check(All<Border>(host).Any(item=>item.Name=="ConversationUnreadDot"&&item.IsVisible),
                "the visible work sidebar draws the original blue unread dot");
            CaptureWindow(host,"completion-unread");

            host.WindowState=WindowState.Minimized;await Settle();publish(source);await Settle();
            var companion=bubble();
            Check(companion!=null&&tray()==null&&All<TextBlock>(companion).Any(item=>item.Text==reply.Content),
                "background completion bubble contains the actual reply summary");
            CaptureWindow(companion,"completion-bubble");

            pet.HidePet();await Settle();
            var card=tray();
            Check(bubble()==null&&card!=null&&All<TextBlock>(card).Any(item=>item.Text==reply.Content),
                "hidden companion displays the same completion summary in the right-bottom tray");
            CaptureWindow(card,"completion-tray");
            card.Close();pet.RestorePet();await Settle();
            var record=new AgentJobSnapshot(new AgentJobRecord
            {
                Id="background-completed-fixture",Owner=new AgentJobOwner(project.Id,source.Id,"fixture"),
                Spec=new AgentJobSpec("dotnet build","Windows 预览版构建与校验",pet.Store.DirectoryPath,60),
                State=AgentJobState.Succeeded,CleanupConfirmed=true
            });
            typeof(PetWindow).GetMethod("AgentJobCompleted",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(pet,new object[]{record});
            await Settle();
            var jobBubble=bubble();
            Check(jobBubble!=null&&All<TextBlock>(jobBubble).Any(item=>item.Text.Contains(record.Spec.Title)),
                "background job completion uses its own actual result text and companion bubble");
            CaptureWindow(jobBubble,"completion-job");
            jobBubble.Hide();
            host.WindowState=WindowState.Normal;host.Activate();await Settle();
            Check(PetWindow.BackgroundChatSummary("  第一行\n  第二行   ")=="第一行 第二行"&&
                PetWindow.BackgroundChatSummary(new string('字',160))==new string('字',140)+"\u2026",
                "completion summary folds whitespace and bounds the display length");
        }

        static void CaptureWindow(Window window,string fileName)
        {
            if(captureDirectory==null)return;
            window.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),
                96,96,PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(captureDirectory);
            using(var output=File.Create(Path.Combine(captureDirectory,fileName+".png")))encoder.Save(output);
        }

        static async Task NotificationCards(Window host)
        {
            int opened=0;bool closedBeforeOpen=false;pet.HidePet();pet.SetClickThrough(true);host.Activate();await Settle();
            TrayNotificationWindow card=null;card=new TrayNotificationWindow(()=>TextResources.Get("common.close"),()=>"Your companion has a new update ready to view.",()=>TextResources.Get("common.close"),delegate{opened++;closedBeforeOpen=!card.IsVisible;});
            card.ShowNearTray(new WindowInteropHelper(host).Handle);await Settle();
            Check(card.IsVisible&&card.Owner==null&&!pet.IsPetVisible&&pet.Settings.ClickThrough,"tray reminder stays independent of hidden click-through companion");
            Check(!card.ShowActivated&&!card.ShowInTaskbar&&card.Topmost&&host.IsActive,"tray reminder is passive and does not steal active conversation focus");
            var frame=(Border)card.Content;Check(card.WindowStyle==WindowStyle.None&&frame.CornerRadius.TopLeft==20,"tray reminder uses the shared borderless rounded application popup");
            Check(card.ActualWidth<=360&&card.ActualHeight<260&&All<TextBlock>(card).Single(t=>t.Name=="TrayNotificationMessage").TextWrapping==TextWrapping.Wrap,"short tray reminder has compact wrapping content");
            var bounds=DesktopInterop.Bounds(new WindowInteropHelper(card).Handle);var area=DesktopInterop.WorkArea(new WindowInteropHelper(host).Handle);Check(area.Contains(bounds)&&area.Right-bounds.Right<40&&area.Bottom-bounds.Bottom<40,"tray reminder sits inside selected monitor bottom-right work area");
            var action=All<Button>(card).Single(b=>b.Name=="OpenTrayNotification");Check(All<Button>(card).Count(b=>b.Name=="OpenTrayNotification")==1&&All<Button>(card).Any(b=>b.Name=="CloseDialog"),"tray reminder has one action and shared top-right close control");
            string initial=All<TextBlock>(card).Single(t=>t.Name=="TrayNotificationTitle").Text;TextResources.ApplyLanguage(TextResources.PrepareLanguage("en_US"));await Settle();Check(All<TextBlock>(card).Single(t=>t.Name=="TrayNotificationTitle").Text==TextResources.Get("common.close")&&All<TextBlock>(card).Single(t=>t.Name=="TrayNotificationTitle").Text!=initial,"open tray reminder title and action remain live localized");TextResources.ApplyLanguage(TextResources.PrepareLanguage("zh_CN"));
            foreach(string theme in new[]{"light","dark"}){ThemeManager.Apply(theme);await Settle();card.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth),(int)Math.Ceiling(card.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(card);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var output=File.Create(Path.Combine("work","permissions","tray-notification-"+theme+".png")))encoder.Save(output);}
            ThemeManager.Apply("light");card.Activate();action.Focus();await Settle();var clock=(System.Windows.Threading.DispatcherTimer)typeof(TrayNotificationWindow).GetField("lifetime",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(card);Check(card.IsKeyboardFocusWithin&&!clock.IsEnabled,"keyboard interaction pauses tray reminder expiry");
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(opened==1&&closedBeforeOpen&&!clock.IsEnabled,"tray action closes first, dispatches once, and stops expiry work");action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(opened==1,"closed reminder cannot dispatch the same action twice");
            var dismissed=new TrayNotificationWindow(()=>"Reminder",()=>"Dismiss me",()=>"Open",delegate{opened++;});dismissed.ShowNearTray(new WindowInteropHelper(host).Handle);await Settle();All<Button>(dismissed).Single(b=>b.Name=="CloseDialog").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Check(!dismissed.IsVisible&&opened==1,"closing tray reminder never dispatches its action");
            var longCard=new TrayNotificationWindow(()=>"Reminder",()=>String.Join(" ",Enumerable.Repeat("A longer notification message.",1000)),()=>"Open",delegate{opened++;});longCard.ShowNearTray(new WindowInteropHelper(host).Handle);await Settle();var longAction=All<Button>(longCard).Single(b=>b.Name=="OpenTrayNotification");Check(DesktopInterop.WorkArea(new WindowInteropHelper(host).Handle).Contains(DesktopInterop.Bounds(new WindowInteropHelper(longCard).Handle))&&longAction.TranslatePoint(new Point(0,longAction.ActualHeight),longCard).Y<=longCard.ActualHeight,"long reminder scrolls its body and leaves action reachable inside work area");longCard.Close();
            host.Activate();var expiring=new TrayNotificationWindow(()=>"Reminder",()=>"Expires automatically",()=>"Open",delegate{opened++;});expiring.ShowNearTray(new WindowInteropHelper(host).Handle);await Task.Delay(8300);Check(!expiring.IsVisible&&opened==1,"unattended tray reminder dismisses after eight seconds without opening destination");
            pet.SetClickThrough(false);
        }
        static async Task Run()
        {
            string root=Path.Combine(Directory.GetCurrentDirectory(),"work","permissions","tray-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ShowPredictedMessages=false,SaveChatHistory=false,ReadReplies=false,FollowCursor=false,Wander=false,HideOnFullscreen=false,OnboardingState="completed"};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"settings.json")),null);pet.Show();pet.SetPaused(true);await Settle();menu=(TrayContextMenu)Field("trayMenu");var icon=(Forms.NotifyIcon)Field("tray");
            if(captureDirectory!=null)
            {
                pet.ShowChat();
                await Task.Delay(700);
                var window=app.Windows.OfType<ChatWindow>().Single(item=>item.IsVisible);
                window.Width=1150;
                await BackgroundChatNotice(window);
                await CompletionRoutes(window);
                Console.WriteLine("Background notification captures: "+checks+" assertions passed");
                return;
            }
            Check(icon.ContextMenuStrip==null&&menu.Template!=null,"notification icon uses the styled WPF tray menu instead of a native menu strip");
            string[] expected={"显示 / 隐藏伙伴","免打扰","鼠标穿透","快速对话","打开完整对话","设置","回复刚才的话","回到屏幕角落","退出桌宠"};
            string[] expectedRows={"TrayVisibility","TrayQuietMode","TrayClickThrough","TrayQuickChat","TrayFullChat","TraySettings","TrayReplyLast","TrayReturnHome","separator","TrayExit"};
            Check(menu.Items.OfType<MenuItem>().Select(i=>(string)i.Header).SequenceEqual(expected)&&menu.Items.Cast<object>().Select(i=>i is MenuItem?((MenuItem)i).Name:i is Separator?"separator":"unexpected").SequenceEqual(expectedRows),"modern tray menu retains all eight original actions and its separator plus the original-event reply action in order");
            pet.HidePet();await Settle();menu.ShowMenu(new Point(80,80));await Settle();
            Check(menu.IsOpen&&!pet.IsPetVisible&&!Item("TrayVisibility").IsChecked,"tray menu opens independently while the companion remains hidden");
            var originalRows=menu.Items.OfType<MenuItem>().ToArray();var originalIcons=originalRows.Select(row=>row.Icon).ToArray();TextResources.ApplyLanguage(TextResources.PrepareLanguage("en_US"));await Settle();Check((string)Item("TrayFullChat").Header==TextResources.Get("petWindow.petWindow.addTray.alternativeA")&&(string)Item("TraySettings").Header==TextResources.Get("petWindow.petWindow.addTray.alternativeB")&&(string)Item("TrayExit").Header==TextResources.Get("petWindow.petWindow.addTray.alternativeD"),"open native tray captions refresh immediately");Check(menu.IsOpen&&!pet.IsPetVisible&&originalRows.SequenceEqual(menu.Items.OfType<MenuItem>())&&originalIcons.SequenceEqual(originalRows.Select(row=>row.Icon))&&!Item("TrayVisibility").IsChecked,"tray language refresh preserves popup rows icons visibility and checked state");TextResources.ApplyLanguage(TextResources.PrepareLanguage("zh_CN"));await Settle();
            Check(menu.ActualWidth>=220&&menu.FontFamily.Source=="Microsoft YaHei UI"&&menu.FontSize==12,"tray menu renders at the shared UI font and usable width");
            Check(All<Border>(menu).Any(b=>b.CornerRadius.TopLeft>=10&&b.Background is SolidColorBrush&&((SolidColorBrush)b.Background).Color==Colors.White),"rendered tray popup has a white rounded surface");
            Check(All<Border>(Item("TrayFullChat")).Any(b=>b.CornerRadius.TopLeft>=7)&&Item("TrayFullChat").Icon!=null,"rendered tray actions use rounded rows and matching application icons");var actionRows=menu.Items.OfType<MenuItem>().ToArray();Check(actionRows.All(row=>row.Icon!=null),"all tray actions including the three toggles have complete icons");var starts=actionRows.Select(row=>All<ContentPresenter>(row).Single(p=>p.Content as string==row.Header as string).TranslatePoint(new Point(),menu).X).ToArray();Check(starts.Max()-starts.Min()<1,"all tray action labels share one consistent horizontal starting position");Capture();
            await Invoke("TrayQuietMode");Check(cfg.QuietMode&&Item("TrayQuietMode").IsChecked,"quiet-mode action updates settings and its checked state");
            await Invoke("TrayClickThrough");Check(cfg.ClickThrough&&Item("TrayClickThrough").IsChecked,"click-through action retains its setting behavior");await Invoke("TrayClickThrough");Check(!cfg.ClickThrough&&!Item("TrayClickThrough").IsChecked,"click-through can be disabled again from the same menu");
            await Invoke("TrayVisibility");Check(pet.IsPetVisible&&Item("TrayVisibility").IsChecked,"visibility action restores the companion");
            menu.ShowMenu(new Point(80,80));await Settle();pet.SetGuideLock(true);Check(!menu.Enabled&&!menu.IsOpen,"guide or update disabling closes the tray popup and blocks menu input");pet.ShowTrayMenu();pet.HandleTrayDoubleClick();await Settle();Check(!menu.IsOpen&&!app.Windows.OfType<ChatWindow>().Any(),"disabled tray handlers do not open a menu or a conversation");pet.SetGuideLock(false);
            pet.HidePet();pet.HandleTrayDoubleClick();await Settle();var chat=app.Windows.OfType<ChatWindow>().Single(w=>w.IsVisible);Check(pet.IsPetVisible&&chat.IsVisible&&!app.Windows.OfType<SettingsWindow>().Any(),"tray double-click dispatch opens the full conversation and restores the companion without opening settings");
            chat.WindowState=WindowState.Minimized;pet.HandleTrayDoubleClick();await Settle();Check(app.Windows.OfType<ChatWindow>().Count()==1&&chat.WindowState==WindowState.Normal,"repeated tray double-click restores the existing full conversation");
            await Invoke("TraySettings");var settings=All<SettingsPage>(chat).Single(w=>w.IsVisible);Check(settings.IsVisible&&!app.Windows.OfType<SettingsWindow>().Any(w=>w.IsVisible),"explicit Settings action opens its page in the same main window");chat.ShowHomePage();
            await Invoke("TrayQuickChat");var quick=app.Windows.OfType<QuickChatWindow>().Single(w=>w.IsVisible);Check(quick.IsVisible,"explicit Quick Chat action remains available");quick.Close();
            await Invoke("TrayFullChat");Check(chat.IsVisible&&app.Windows.OfType<ChatWindow>().Count()==1,"explicit Full Chat action also reuses the main conversation");
            await Invoke("TrayReturnHome");IntPtr handle=new WindowInteropHelper(pet).Handle;Check(DesktopInterop.WorkArea(handle).Contains(DesktopInterop.Bounds(handle)),"return-home action keeps the companion inside the work area");
            menu.ShowMenu(new Point(80,80));await Settle();Check(Item("TrayQuietMode").IsChecked&&Item("TrayVisibility").IsChecked&&!Item("TrayClickThrough").IsChecked,"opening the menu refreshes current visibility and preference checkmarks");
            await BackgroundChatNotice(chat);
            await CompletionRoutes(chat);
            await NotificationCards(chat);
            await Invoke("TrayExit");for(int i=0;i<30&&icon.Visible;i++)await Task.Delay(100);Check(!icon.Visible&&!menu.IsOpen&&menu.Items.Count==0,"exit action disposes the tray icon and rounded popup");
            Console.WriteLine("Tray interaction tests: "+checks+" passed; screenshot: work/permissions/tray-context-menu.png");
        }
        [STAThread]public static int Main(string[] args){if(args.Length==2&&args[0]=="--capture-background")captureDirectory=args[1];app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int result=1;app.Dispatcher.BeginInvoke(new Action(async delegate{try{await Run();result=0;}catch(Exception error){Console.Error.WriteLine(error);}finally{if(menu!=null)menu.Dispose();foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();if(pet!=null)pet.Close();app.Shutdown();}}));app.Run();return result;}
    }
}

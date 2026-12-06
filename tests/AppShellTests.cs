using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Dafeiyu.Tests
{
    public static class AppShellTests
    {
        static Application app;static PetWindow pet;static int checks;
        static void Check(bool value,string reason){if(!value)throw new Exception(reason);checks++;Console.WriteLine("PASS "+reason);}
        static IEnumerable<T> All<T>(DependencyObject root) where T:DependencyObject {if(root==null)yield break;if(root is T)yield return (T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var item in All<T>(VisualTreeHelper.GetChild(root,i)))yield return item;}
        static Button Button(DependencyObject root,string name){return All<Button>(root).Single(b=>b.Name==name);}
        static void Click(Button b){b.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));}
        [DllImport("gdi32.dll")]
        static extern IntPtr CreateRectRgn(int left,int top,int right,int bottom);
        [DllImport("user32.dll")]
        static extern int GetWindowRgn(IntPtr hwnd,IntPtr region);
        [DllImport("gdi32.dll")]
        static extern bool PtInRegion(IntPtr region,int x,int y);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);

        static async Task CheckWindowOutline()
        {
            var settings=new PetSettings{ThemeMode="light",ThemeTransitionEffect=ThemeTransitionMotion.Flow,
                AutoUpdate=false,GreetingEnabled=false,OnboardingState="completed"};
            foreach(var shortcut in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[shortcut]="";
            string data=Path.Combine(Path.GetTempPath(),"deskpet-window-outline-"+Guid.NewGuid().ToString("N"));
            pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(data,"settings.json")),null);
            pet.ShowChat();
            await Task.Delay(280);
            var chat=app.Windows.OfType<ChatWindow>().Single(window=>window.IsVisible);
            chat.Width=900;chat.Height=700;chat.UpdateLayout();
            var hwnd=new WindowInteropHelper(chat).Handle;
            var outline=All<Border>(chat).Single(element=>element.Name=="AppWindowOutline");
            var dpi=VisualTreeHelper.GetDpi(chat);
            var lightBounds=DesktopInterop.Bounds(hwnd);
            var lightThickness=outline.BorderThickness;
            var lightRadius=outline.CornerRadius;
            var lightCorners=SampleWindowCorners(hwnd,outline,dpi);
            ThemeManager.Apply("dark");
            var darkCorners=SampleWindowCorners(hwnd,outline,dpi);
            Check(lightBounds==DesktopInterop.Bounds(hwnd) && lightCorners.Item1.SequenceEqual(darkCorners.Item1) &&
                lightThickness==outline.BorderThickness && lightRadius==outline.CornerRadius &&
                lightCorners.Item2.SequenceEqual(darkCorners.Item2),
                "light and dark have identical window bounds, corner masks and outline coverage at "+dpi.PixelsPerInchX+" DPI");
            Check(Math.Abs(lightThickness.Left*dpi.DpiScaleX-1)<.001 &&
                Math.Abs(lightThickness.Bottom*dpi.DpiScaleY-1)<.001,"both themes have a one-device-pixel outline");
            Check(lightCorners.Item2.All(alpha=>alpha>=32),"the outline reaches the OS-clipped outer edge at all four corners");

            var darkColor=((SolidColorBrush)outline.BorderBrush).Color;
            chat.ThemeReveal.ChangeTheme("light",All<Button>(chat).Single(button=>button.Name=="AppThemeLight"));
            if(SystemParameters.ClientAreaAnimation)
            {
                Check(All<FrameworkElement>(chat).Any(element=>element.Name=="LiquidThemeOverlay"),"dark-to-light reveal is active");
                await Task.Delay(180);
                Check(((SolidColorBrush)outline.BorderBrush).Color==darkColor,"the bottom outline stays dark while the dark snapshot is still visible");
                var waiting=System.Diagnostics.Stopwatch.StartNew();
                while(chat.ThemeReveal.HasSnapshot&&waiting.ElapsedMilliseconds<7500)
                    await Task.Delay(65);
                Check(!chat.ThemeReveal.HasSnapshot,"dark-to-light reveal reached its actual completion");
            }
            var lightColor=((SolidColorBrush)outline.BorderBrush).Color;
            Check(lightColor==Color.FromRgb(158,171,186),"the outline adopts light color when the reveal ends");
            chat.WindowState=WindowState.Maximized;
            await Task.Delay(80);
            Check(outline.Visibility==Visibility.Collapsed,"maximized window has no rounded overlay");
            chat.WindowState=WindowState.Normal;
            await Task.Delay(80);
            Check(outline.Visibility==Visibility.Visible && outline.BorderThickness==lightThickness,
                "restoring the window restores the matching outline");
        }
        static Tuple<bool[],byte[]> SampleWindowCorners(IntPtr hwnd,Border outline,DpiScale dpi)
        {
            int width=(int)Math.Round(outline.ActualWidth*dpi.DpiScaleX);
            int height=(int)Math.Round(outline.ActualHeight*dpi.DpiScaleY);
            var bitmap=new RenderTargetBitmap(width,height,dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
            bitmap.Render(outline);
            var region=CreateRectRgn(0,0,0,0);
            var mask=new List<bool>();
            var edge=new List<byte>();
            try
            {
                if(GetWindowRgn(hwnd,region)==0)throw new InvalidOperationException("The test window has no native corner region.");
                foreach(bool bottom in new[]{false,true})
                foreach(bool right in new[]{false,true})
                {
                    int start=0;
                    int y=bottom?height-1:0;
                    var pixels=new byte[16*16*4];
                    bitmap.CopyPixels(new Int32Rect(right?width-16:0,bottom?height-16:0,16,16),pixels,16*4,0);
                    for(int dy=0;dy<12;dy++)
                    for(int dx=0;dx<12;dx++)
                        mask.Add(PtInRegion(region,right?width-1-dx:dx,bottom?height-1-dy:dy));
                    while(start<12&&!PtInRegion(region,right?width-1-start:start,y))start++;
                    for(int inset=0;inset<3;inset++)
                    {
                        int sample=start+inset;
                        int offset=((bottom?15:0)*16+(right?15-sample:sample))*4+3;
                        edge.Add(pixels[offset]);
                    }
                }
            }
            finally{DeleteObject(region);}
            Console.WriteLine("Outline alpha at first visible corner pixels: "+String.Join(",",edge));
            return Tuple.Create(mask.ToArray(),edge.ToArray());
        }
        static void CheckQuestionPlacement(ChatWindow chat)
        {
            var prompts=All<AgentQuestionSurface>(chat).Single();
            var inputFrame=All<Border>(chat).Single(b=>b.Name=="ComposerSurface");
            var originalHeight=prompts.MinHeight;
            var originalVisibility=prompts.Visibility;
            try
            {
                prompts.MinHeight=48;
                prompts.Visibility=Visibility.Visible;
                chat.UpdateLayout();
                var top=prompts.PointToScreen(new Point(0,0));
                var right=prompts.PointToScreen(new Point(prompts.ActualWidth,prompts.ActualHeight));
                var inputTop=inputFrame.PointToScreen(new Point(0,0));
                var inputRight=inputFrame.PointToScreen(new Point(inputFrame.ActualWidth,0));
                Check(Math.Abs(top.X-inputTop.X)<=1&&Math.Abs(right.X-inputRight.X)<=1
                    &&right.Y<=inputTop.Y&&inputTop.Y-right.Y<70*VisualTreeHelper.GetDpi(inputFrame).DpiScaleY,"question cards sit immediately above the matching composer frame");
            }
            finally { prompts.MinHeight=originalHeight;prompts.Visibility=originalVisibility; }
        }
        static void RaiseWheel(FrameworkElement target,int delta)
        {
            var input=new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta){RoutedEvent=UIElement.PreviewMouseWheelEvent};
            target.RaiseEvent(input);
            if(!input.Handled)
            {
                input.RoutedEvent=UIElement.MouseWheelEvent;
                target.RaiseEvent(input);
            }
        }

        static async Task CheckSummaryWheel(System.Windows.Controls.Primitives.Popup popup)
        {
            var summary=(SummaryPreview)popup.Child;
            var outer=(ScrollViewer)summary.Child;
            var content=(StackPanel)outer.Content;
            var text=new TextBlock{Text="Task details"};
            var nested=Ui.Scroll(new Border { Height=80, Child=text });
            var overflow=new Border{Height=850};
            content.Children.Insert(1,nested);
            content.Children.Add(overflow);
            try
            {
                summary.UpdateLayout();
                Check(outer.ScrollableHeight>0&&nested.ScrollableHeight==0,"summary fixture has one visible scroll range");
                RaiseWheel(text,-120);
                await Task.Delay(50);
                Check(outer.VerticalOffset>0&&popup.IsOpen,"wheel over nested content scrolls the floating summary");
                RaiseWheel(text,120);
                await Task.Delay(50);
                Check(outer.VerticalOffset==0,"wheel up over workspace content returns to the top");
            }
            finally
            {
                content.Children.Remove(nested);
                content.Children.Remove(overflow);
            }
        }
        static string SessionNotice(ChatWindow window){return ((ConversationSession)typeof(ChatWindow).GetField("session",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(window)).LastNotice;}
        static void Save(FrameworkElement w,string name){w.UpdateLayout();var bmp=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);bmp.Render(w);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));using(var f=File.Create(Path.Combine("work","permissions",name)))png.Save(f);}
        static BitmapSource VisualSnapshot(FrameworkElement view)
        {
            return UiControlSnapshot.Capture(view);
        }
        static void ChooseLanguage(MenuItem entry,string selected,string pending,string screenshot=null)
        {
            Exception failure=null;bool shown=false;
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
            timer.Tick+=delegate{
                var dialog=app.Windows.OfType<LanguagePickerWindow>().FirstOrDefault(window=>window.IsVisible);if(dialog==null)return;timer.Stop();
                try{
                    shown=true;var list=All<ListBox>(dialog).Single(item=>item.Name=="LanguageChoiceList");var items=list.Items.OfType<ListBoxItem>().ToArray();
                    Check(items.Select(item=>(string)item.Tag).SequenceEqual(UiLanguages.Choices.Select(choice=>choice.Code)),"language dialog lists system and all supported languages in order");
                    Check((string)((ListBoxItem)list.SelectedItem).Tag==selected,"language dialog selects the saved preference");
                    Check(dialog.Owner is ChatWindow,"language dialog is owned by the chat window");
                    if(screenshot!=null){var image=VisualSnapshot(dialog);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));using(var output=File.Create(screenshot))png.Save(output);}
                    list.SelectedItem=items.Single(item=>(string)item.Tag==pending);Click(Button(dialog,"SaveLanguageSelection"));
                }catch(Exception error){failure=error;dialog.Close();}
            };timer.Start();try{entry.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));}finally{timer.Stop();}
            if(failure!=null)throw failure;Check(shown,"avatar language entry opens the real selector");
        }
        static async Task RunLanguageFixture(string code)
        {
            string root=Path.Combine(Directory.GetCurrentDirectory(),"work","language-ui","wpf",code);Directory.CreateDirectory(root);
            var cfg=new PetSettings{UiLanguage=code,AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,AgentWorkspace=Path.Combine(root,"workspace"),OnboardingState="completed",ShowPredictedMessages=false,ShowProjectSidebar=false};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            var store=new SettingsStore(Path.Combine(root,"data","settings.json"));store.Save(cfg);cfg=store.Load();TextResources.ConfigureStartupLanguage(cfg.UiLanguage);
            pet=new PetWindow(null,cfg,store,null);pet.ShowChat();await Task.Delay(150);var chat=app.Windows.OfType<ChatWindow>().Single(window=>window.IsVisible);chat.Width=1000;chat.Height=780;
            Check(TextResources.CurrentLanguage==code,"WPF startup uses the saved language "+code);
            foreach(string mode in new[]{"light","dark"})
            {
                ThemeManager.Apply(mode);var avatar=Button(chat,"ShellAvatar");if(avatar.ContextMenu!=null)avatar.ContextMenu.IsOpen=false;Click(avatar);
                var menu=avatar.ContextMenu;var languages=menu.Items.OfType<MenuItem>().Single(item=>item.Name=="ProfileLanguage");
                Check(!languages.HasItems&&menu.Items.IndexOf(languages)+1==menu.Items.IndexOf(menu.Items.OfType<MenuItem>().Single(item=>item.Name=="ProfileSettings")),mode+" language dialog entry is immediately above settings");
                Check((string)languages.Header==TextResources.Get("menus.language"),mode+" WPF language menu label is translated "+code);
                var subtitle=All<TextBlock>(menu).Single(item=>item.Name=="ProfileCompanionLabel");
                Check(subtitle.Text==TextResources.Get("relationship.home.open"),mode+" WPF avatar subtitle is translated "+code);
                string pending=code=="en_US"?"ja_JP":"en_US";
                ChooseLanguage(languages,code,pending,Path.Combine(root,"language-dialog-"+mode+".png"));
                Check(pet.Settings.UiLanguage==pending&&store.Load().UiLanguage==pending&&TextResources.CurrentLanguage==pending,mode+" selection immediately updates the running language");
                Check(String.IsNullOrEmpty(SessionNotice(chat)),mode+" changing language requires no restart");
                ChooseLanguage(languages,pending,code);
                menu.IsOpen=false;
            }
            Console.WriteLine("WPF language UI: "+code+" "+checks+" passed");
        }
        static void SeedMissedTasks(string dataDirectory)
        {
            var now=DateTimeOffset.UtcNow;
            var zone=TimeZoneInfo.Local;
            var due=TimeZoneInfo.ConvertTime(now.AddMinutes(-2),zone);
            using(var service=new ScheduledTaskService(dataDirectory,new Maintenance.DataMaintenanceGate()))
                foreach(var title in new[]{"Scheduled reminder one","Scheduled reminder two","Scheduled reminder three","Scheduled reminder four"})
                    service.Save(new ScheduledTaskDefinition
                    {
                        Title=title,Content="Reminder content for "+title,Kind=ScheduledTaskKind.Reminder,Notification=ScheduledNotification.All,
                        Rule=new ScheduledTaskRule{Frequency=ScheduledFrequency.Once,OnceDateTicks=due.Date.Ticks,MinuteOfDay=due.Hour*60+due.Minute}
                    },now.AddHours(-4),zone);
        }
        static void SendPowerMode(Microsoft.Win32.PowerModes mode)
        {
            typeof(PetWindow).GetMethod("PowerChanged",BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(pet,new object[]{null,new Microsoft.Win32.PowerModeChangedEventArgs(mode)});
        }
        static void CreateScheduledReminder(ChatWindow chat)
        {
            Exception failure=null;
            var time=DateTime.Now.AddHours(2);
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};
            timer.Tick+=delegate
            {
                var dialog=app.Windows.OfType<Window>().FirstOrDefault(window=>window.Name=="ScheduledTaskEditor"&&window.IsVisible);
                if(dialog==null)return;
                timer.Stop();
                try
                {
                    var frame=(Border)dialog.Content;
                    Check(ReferenceEquals(dialog.Owner,chat)&&dialog.WindowStyle==WindowStyle.None&&frame.CornerRadius.TopLeft==20
                        &&ReferenceEquals(frame.Background,Ui.Brush("#FAFAFB")),"manual task editor opens in the owned themed app dialog");
                    Check(!All<Expander>(dialog).Single(expander=>expander.Name=="ScheduledTaskAdvanced").IsExpanded,"advanced task settings start collapsed");
                    var save=Button(dialog,"SaveScheduledTask");
                    Check(!save.IsEnabled,"empty task cannot be saved");
                    dialog.UpdateLayout();
                    var taskName=All<TextBox>(dialog).Single(box=>box.Name=="ScheduledTaskName");
                    var taskType=All<ComboBox>(dialog).Single(box=>box.Name=="ScheduledTaskKind");
                    Check(taskName.ActualHeight>0&&Math.Abs(taskName.ActualHeight-taskType.ActualHeight)<=1,
                        "task name and type fields have equal rendered heights");
                    taskName.Text="Daily reminder";
                    All<TextBox>(dialog).Single(box=>box.Name=="ScheduledTaskContent").Text="Take a break";
                    All<ComboBox>(dialog).Single(box=>box.Name=="ScheduledTaskHour").SelectedIndex=time.Hour;
                    All<ComboBox>(dialog).Single(box=>box.Name=="ScheduledTaskMinute").SelectedIndex=time.Minute;
                    Check(save.IsEnabled,"ordinary reminder does not require advanced settings");
                    Save(dialog,"app-shell-scheduled-task-editor.png");
                    Click(save);
                }
                catch(Exception error){failure=error;}
                finally{if(dialog.IsVisible)dialog.Close();}
            };
            timer.Start();try{Click(Button(chat,"NewScheduledTask"));}finally{timer.Stop();}
            if(failure!=null)throw failure;
            Check(pet.ScheduledTasks.List().Any(item=>item.Definition.Title=="Daily reminder"&&item.Definition.Content=="Take a break"
                &&item.Definition.Kind==ScheduledTaskKind.Reminder&&item.Definition.Rule.Frequency==ScheduledFrequency.Daily
                &&item.Definition.Rule.MinuteOfDay==time.Hour*60+time.Minute),"manual form saves the daily reminder and its chosen time");
        }
        static async Task CheckScheduledTasksWithoutShell(ChatWindow chat)
        {
            chat.Close();
            Check(!app.Windows.OfType<ChatWindow>().Any(window=>window.IsVisible)&&pet.ScheduledTasks.Pending().Count==0,"suspended scheduler defers recovery while the main window is closed");
            SendPowerMode(Microsoft.Win32.PowerModes.Resume);
            await app.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            var popup=app.Windows.OfType<Window>().Single(window=>window.Name=="MissedScheduledTasksDialog");
            popup.UpdateLayout();
            var runButtons=All<Button>(popup).Where(button=>button.Name=="RunMissedTask").ToArray();
            Check(runButtons.Length==4&&pet.ScheduledTasks.Pending().Count==4,"resume groups all missed tasks with the main window closed");
            Click(runButtons[0]);
            var notification=app.Windows.OfType<TrayNotificationWindow>().Single();
            var completed=pet.ScheduledTasks.List().SelectMany(item=>item.Runs).Single(run=>run.State==ScheduledRunState.Succeeded);
            Check(All<TextBlock>(notification).Single(block=>block.Name=="TrayNotificationMessage").Text==completed.Result,"completed reminder uses the regular tray notification");
            popup.UpdateLayout();
            Click(All<Button>(popup).First(button=>button.Name=="RunMissedTask"));
            Check(ReferenceEquals(notification,app.Windows.OfType<TrayNotificationWindow>().Single()),"a second completion waits while the first scheduled toast remains visible");
            Click(Button(notification,"OpenTrayNotification"));
            await app.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.Background);
            var nextNotification=app.Windows.OfType<TrayNotificationWindow>().Single();
            Check(!ReferenceEquals(notification,nextNotification)&&All<TextBlock>(nextNotification).Single(block=>block.Name=="TrayNotificationMessage").Text!=completed.Result,"closing the first toast displays the next scheduled reminder");
            nextNotification.Close();
            pet.SetQuietMode(true);
            popup.UpdateLayout();
            Click(All<Button>(popup).First(button=>button.Name=="RunMissedTask"));
            Check(!app.Windows.OfType<TrayNotificationWindow>().Any()&&pet.ScheduledTasks.List().SelectMany(item=>item.Runs)
                .Count(run=>run.State==ScheduledRunState.Succeeded)==3,"quiet mode still completes a reminder and suppresses its toast");
            pet.SetQuietMode(false);
            var reopened=app.Windows.OfType<ChatWindow>().Single(window=>window.IsVisible);
            reopened.UpdateLayout();
            var tasks=All<ListBox>(reopened).Single(list=>list.Name=="ScheduledTaskList");
            Check(reopened.CurrentPage=="scheduledTasks"&&((ListBoxItem)tasks.SelectedItem).Tag as string==completed.TaskId,"notification opens the completed task in the reopened shell");
            Click(Button(reopened,"ReviewMissedTasks"));
            Check(ReferenceEquals(popup,app.Windows.OfType<Window>().Single(window=>window.Name=="MissedScheduledTasksDialog")),"manual review reuses the existing missed tasks popup");
            var dataDirectory=pet.Store.DirectoryPath;
            var closed=new TaskCompletionSource<bool>();pet.Closed+=delegate{closed.TrySetResult(true);};
            pet.Close();
            Check(await Task.WhenAny(closed.Task,Task.Delay(15000))==closed.Task,"application closes while its app-owned scheduler is running");
            pet=null;
            Check(!app.Windows.OfType<Window>().Any(window=>window.Name=="MissedScheduledTasksDialog"),"application exit closes the missed tasks popup");
            using(var service=new ScheduledTaskService(dataDirectory,new Maintenance.DataMaintenanceGate()))
                Check(service.Pending().Count==1&&service.List().SelectMany(item=>item.Runs).Any(run=>run.Id==completed.Id&&run.State==ScheduledRunState.Succeeded),"exit releases scheduled task storage and preserves completed and pending runs");
        }
        static async Task Run()
        {
            string root=Path.Combine(Directory.GetCurrentDirectory(),"work","permissions","shell-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,AgentWorkspace=root,OnboardingState="completed",ShowPredictedMessages=false,ShowProjectSidebar=false};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
            var store=new SettingsStore(Path.Combine(root,"data","settings.json"));
            SeedMissedTasks(store.DirectoryPath);
            pet=new PetWindow(null,cfg,store,null);SendPowerMode(Microsoft.Win32.PowerModes.Suspend);pet.ShowChat();await Task.Delay(120);var chat=app.Windows.OfType<ChatWindow>().Single(w=>w.IsVisible);Check(chat.Width>=Math.Min(1200,SystemParameters.WorkArea.Width-36),"default unified window uses a wide layout scaled to the screen");chat.Width=1320;chat.Height=880;await Task.Delay(100);
            Check(All<AgentWorkspaceNavigation>(chat).Single().IsVisible,"opening a full conversation defaults to an expanded sidebar even after the previous window hid it");
            Check(chat.WindowStyle==WindowStyle.None,"main window uses client-drawn chrome without a system title bar");
            CheckQuestionPlacement(chat);
            var rail=All<Border>(chat).Single(b=>b.Name=="AppIconRail");Check(rail.IsVisible&&Button(chat,"ShellHome").IsVisible&&Button(chat,"ShellSettings").IsVisible&&Button(chat,"ShellAvatar").IsVisible,"home settings and avatar share the persistent left icon rail");
            Click(Button(chat,"ShellAvatar"));await Task.Delay(60);
            var profile=Button(chat,"ShellAvatar").ContextMenu;
            var language=profile.Items.OfType<MenuItem>().SingleOrDefault(item=>item.Name=="ProfileLanguage");
            Check(language!=null&&profile.Items.IndexOf(language)+1==profile.Items.IndexOf(profile.Items.OfType<MenuItem>().Single(item=>item.Name=="ProfileSettings")),"avatar language entry is immediately above settings");
            Check(!language.HasItems,"language entry opens a scrollable dialog");
            ChooseLanguage(language,pet.Settings.UiLanguage,"en_US");
            Check(pet.Settings.UiLanguage=="en_US"&&new SettingsStore(Path.Combine(pet.Store.DirectoryPath,"settings.json")).Load().UiLanguage=="en_US","avatar selection saves English");
            Check(TextResources.CurrentLanguage=="en_US"&&String.IsNullOrEmpty(SessionNotice(chat)),"changing language requires no restart without mixing the current window language");
            ChooseLanguage(language,"en_US","zh_CN");profile.IsOpen=false;await app.Dispatcher.InvokeAsync(()=>{},System.Windows.Threading.DispatcherPriority.ApplicationIdle);chat.UpdateLayout();
            var frame=All<Border>(chat).Single(b=>b.Name=="AppContentFrame");var clip=frame.Clip as RectangleGeometry;Check(clip!=null&&clip.RadiusX==16&&!clip.FillContains(new Point(1,1))&&!clip.FillContains(new Point(frame.ActualWidth-1,frame.ActualHeight-1)),"page children are clipped at all rounded content-frame corners");
            Check(Button(chat,"ShellUsage").IsVisible&&Button(chat,"ShellMcp").IsVisible,"usage and approved puzzle extension entries are visible in the left rail");var homePath=All<System.Windows.Shapes.Path>(Button(chat,"ShellHome")).Single();Check(homePath.Fill is SolidColorBrush&&((SolidColorBrush)homePath.Fill).Color==Color.FromRgb(28,32,36),"active home icon is a solid black silhouette");
            var text=All<MarkdownEditor>(chat).Single(e=>e.Name=="MessageInput");text.Text="保留主聊天草稿";var sameInput=text;
            Check(!All<Button>(chat).Any(b=>b.Name=="ChatSettings")&&!All<Button>(chat).Any(b=>b.Name=="ExportChat"&&b.IsVisible)&&!All<Button>(chat).Any(b=>b.Name=="HistoryEarlier"&&b.IsVisible),"empty conversation omits the redundant header settings and history buttons");
            var back=Button(chat,"AppBack");var forward=Button(chat,"AppForward");Check(!back.IsEnabled&&!forward.IsEnabled,"page navigation starts with no backward or forward history");
            var scheduled=All<Button>(chat).SingleOrDefault(button=>button.Name=="ShellScheduledTasks");
            Check(scheduled!=null&&scheduled.IsVisible,"scheduled tasks is visible in the icon rail");
            var railButtons=((StackPanel)scheduled.Parent).Children;
            int scheduledIndex=railButtons.IndexOf(scheduled);
            Check(railButtons[scheduledIndex-1]==Button(chat,"ShellImages")&&railButtons[scheduledIndex+1]==Button(chat,"ShellUsage"),"scheduled tasks sits between images and usage");
            Click(scheduled);
            Check(chat.CurrentPage=="scheduledTasks"&&All<FrameworkElement>(chat).Any(element=>element.Name=="ScheduledTasksPage"&&element.IsVisible),"calendar opens the scheduled tasks page in the shell");
            Check(!String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetItemStatus(scheduled)),"calendar has a selected state on the scheduled tasks page");
            chat.UpdateLayout();
            var taskList=All<ListBox>(chat).Single(list=>list.Name=="ScheduledTaskList");
            int originalTaskCount=taskList.Items.Count;
            var tile=Button(chat,"PlanningTaskTemplate");
            Check(originalTaskCount>0&&tile.IsVisible&&taskList.SelectedItem==null,
                "the scheduling route defaults to the templates even when saved tasks exist");
            var templates=All<System.Windows.Controls.Primitives.UniformGrid>(chat).Single(grid=>grid.Name=="ScheduledTaskTemplates");
            Check(templates.Children.Count==6&&templates.Children.OfType<Button>().All(template=>
                All<Image>(template).Any(icon=>icon.IsVisible&&icon.ActualWidth>0&&icon.Source is BitmapSource&&
                    ((BitmapSource)icon.Source).PixelWidth==160)), "all six scheduled task templates display their embedded icons");
            Click(tile);chat.UpdateLayout();
            var draftBack=Button(chat,"BackToScheduledTaskTemplates");
            var scheduleDraft=All<TextBox>(chat).Single(box=>box.Name=="ScheduledTaskDraftInput");
            Check(draftBack.IsVisible&&draftBack.Focusable&&draftBack.TranslatePoint(new Point(),chat).X<scheduleDraft.TranslatePoint(new Point(),chat).X,
                "schedule draft has a focusable back button in the header gutter");
            scheduleDraft.Text="保留定时任务草稿";
            Click(draftBack);chat.UpdateLayout();
            Check(ReferenceEquals(tile,Button(chat,"PlanningTaskTemplate"))&&tile.IsVisible&&tile.IsKeyboardFocused,
                "draft Back restores the existing template gallery and focus");
            Click(Button(chat,"DraftScheduledTask"));chat.UpdateLayout();
            Check(All<TextBox>(chat).Single(box=>box.Name=="ScheduledTaskDraftInput").Text=="保留定时任务草稿",
                "draft Back keeps unsent text available when reopened");
            Click(Button(chat,"BackToScheduledTaskTemplates"));chat.UpdateLayout();
            CreateScheduledReminder(chat);
            chat.UpdateLayout();
            var detailBack=Button(chat,"BackToScheduledTaskTemplates");
            var selectedTask=(ListBoxItem)taskList.SelectedItem;
            var selectedSurface=All<Border>(selectedTask).Single(border=>border.Name=="ScheduledTaskItemSurface");
            Check(selectedSurface.CornerRadius.TopLeft==9&&selectedTask.FocusVisualStyle==null&&
                ((SolidColorBrush)selectedSurface.Background).Color==ThemeManager.Brush("#EDF3FF").Color,
                "saved task selection uses a rounded theme highlight");
            selectedTask.Focus();chat.UpdateLayout();
            Check(((SolidColorBrush)selectedSurface.BorderBrush).Color==Ui.Blue.Color,
                "the rounded selection visibly identifies keyboard focus");
            Save(chat,"app-shell-scheduled-task-details.png");
            Click(detailBack);chat.UpdateLayout();
            Check(Button(chat,"PlanningTaskTemplate").IsVisible&&taskList.SelectedItem==null&&taskList.Items.Count==originalTaskCount+1,
                "saved task Back restores the templates and keeps the saved list");
            Click(Button(chat,"DraftScheduledTask"));chat.UpdateLayout();
            Click(Button(chat,"BackToScheduledTaskTemplates"));chat.UpdateLayout();
            Check(Button(chat,"PlanningTaskTemplate").IsVisible&&taskList.Items.Count==originalTaskCount+1,
                "draft Back also shows the templates when scheduled tasks exist");
            Click(back);Check(chat.CurrentPage=="home"&&String.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetItemStatus(scheduled)),"back clears the calendar selection");
            Click(forward);chat.UpdateLayout();
            Check(chat.CurrentPage=="scheduledTasks"&&Button(chat,"PlanningTaskTemplate").IsVisible,"forward returns to the scheduling templates");Click(back);
            Click(Button(chat,"ShellSettings"));await Task.Delay(100);Check(app.Windows.OfType<Window>().Count(w=>w.IsVisible&&!(w is PetWindow))==1&&!app.Windows.OfType<SettingsWindow>().Any(w=>w.IsVisible),"settings opens inside the existing main window");Check(All<FrameworkElement>(chat).Any(e=>e.Name=="SettingsPage"&&e.IsVisible),"settings is its own full page");
            var settingsNav=All<ListBox>(chat).Single(l=>l.Name=="SettingsNavigation");Check(settingsNav.Items.OfType<ListBoxItem>().Any(i=>i.Content as string=="通用")&&!settingsNav.Items.OfType<ListBoxItem>().Any(i=>(i.Content as string??"").Contains("MCP")),"settings uses General and no longer embeds MCP navigation");
            var settingsInput=All<TextBox>(chat).FirstOrDefault(e=>e.Name=="PersonaPrompt");if(settingsInput!=null)settingsInput.Text="暂存未保存的设置文字";
            Click(Button(chat,"ShellHome"));await Task.Delay(80);Check(ReferenceEquals(All<MarkdownEditor>(chat).Single(e=>e.Name=="MessageInput"),sameInput)&&sameInput.Text=="保留主聊天草稿","home navigation preserves the same composer and unsent draft");Click(back);await Task.Delay(80);Check(All<FrameworkElement>(chat).Any(e=>e.Name=="SettingsPage"&&e.IsVisible),"back returns to the previous settings page");if(settingsInput!=null)Check(settingsInput.Text=="暂存未保存的设置文字","settings edits survive page navigation");Click(forward);await Task.Delay(80);Check(sameInput.IsVisible,"forward restores the original home surface");
            Click(Button(chat,"ShellAvatar"));await Task.Delay(60);var menu=Button(chat,"ShellAvatar").ContextMenu;Check(menu.IsOpen&&menu.Name=="ShellProfileMenu","avatar opens an upward in-app profile menu");Check(menu.Items.OfType<MenuItem>().Any(i=>i.Name=="ProfileUsage")&&!All<TextBlock>(menu).Any(t=>t.Text=="Pro"||t.Text.Contains("退出登录")),"avatar menu contains actual usage route and no fabricated account state");menu.Items.OfType<MenuItem>().Single(i=>i.Name=="ProfileUsage").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Task.Delay(100);Check(All<FrameworkElement>(chat).Any(e=>e.Name=="UsageStatisticsPage"&&e.IsVisible)&&rail.IsVisible,"usage is an independent page with the icon rail retained");Check(!All<ListBox>(chat).Any(l=>l.Name=="SettingsNavigation"&&l.IsVisible),"usage is outside settings navigation");
            Click(back);await Task.Delay(80);var side=All<FrameworkElement>(chat).Single(e=>e.Name=="AgentWorkspaceSidebar");Check(side.IsVisible,"home initially shows the project and conversation sidebar at desktop width");Click(Button(chat,"ToggleAppSidebar"));await Task.Delay(80);Check(!side.IsVisible&&rail.IsVisible&&sameInput.IsVisible,"sidebar toggle hides project navigation while retaining the icon rail and conversation");Save(chat,"app-shell-sidebar-hidden.png");Click(Button(chat,"ToggleAppSidebar"));await Task.Delay(80);Check(side.IsVisible,"sidebar toggle restores the original project navigation instance");
            chat.Width=700;await Task.Delay(80);Check(rail.IsVisible&&Button(chat,"ShellAvatar").IsVisible,"narrow window keeps the left icon rail and avatar visible");chat.Width=1320;await Task.Delay(80);Save(chat,"app-shell-home.png");
            pet.ShowSettings(true);await Task.Delay(80);Check(app.Windows.OfType<ChatWindow>().Count(w=>w.IsVisible)==1&&All<FrameworkElement>(chat).Any(e=>e.Name=="SettingsPage"&&e.IsVisible),"legacy model-settings entry routes to the same window");Save(chat,"app-shell-settings.png");
            Click(Button(chat,"ShellAvatar"));await Task.Delay(30);menu=Button(chat,"ShellAvatar").ContextMenu;menu.Items.OfType<MenuItem>().Single(i=>i.Name=="ProfileUsage").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));await Task.Delay(100);Save(chat,"app-shell-usage.png");
            Click(Button(chat,"ShellHome"));await Task.Delay(50);chat.Width=700;await Task.Delay(70);Click(Button(chat,"ToggleAppSidebar"));await Task.Delay(50);Check(All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar"&&e.IsVisible)&&rail.IsVisible,"narrow width can temporarily open project navigation without hiding the rail");
            chat.WindowState=WindowState.Maximized;await Task.Delay(140);Check(side.IsVisible&&Grid.GetColumn(side)==0,"maximizing a temporary narrow sidebar docks the original navigation");Check(!(bool)typeof(ChatWindow).GetField("sidebarTemporary",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat),"wide layout consumes the temporary sidebar state");chat.WindowState=WindowState.Normal;chat.Width=700;await Task.Delay(100);Check(!side.IsVisible,"returning from maximized to narrow does not resurrect the old overlay");Click(Button(chat,"ToggleAppSidebar"));await Task.Delay(40);
            var escape=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(chat),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent};chat.RaiseEvent(escape);await Task.Delay(40);Check(!All<FrameworkElement>(chat).Any(e=>e.Name=="AgentWorkspaceSidebar"&&e.IsVisible)&&rail.IsVisible,"escape dismisses the narrow sidebar overlay");
            chat.Width=1320;await Task.Delay(60);pet.ShowSettings();await Task.Delay(50);var settings=All<SettingsPage>(chat).Single();int section=settings.SelectedNavigationIndex;var liveStub=new Border();chat.MountLiveContent(liveStub);await Task.Delay(30);Check(rail.IsVisible,"transient live content keeps the main icon rail");chat.UnmountLiveContent(liveStub);await Task.Delay(40);Check(settings.IsVisible&&settings.SelectedNavigationIndex==section,"ending a settings live test restores its original settings page");
            Click(Button(chat,"ShellHome"));await Task.Delay(50);sameInput.Focus();sameInput.SelectAll();await Task.Delay(30);var edit=Button(chat,"AppMenuEdit");edit.Focus();Click(edit);await Task.Delay(20);Check(edit.ContextMenu.Items.OfType<MenuItem>().Single(i=>i.Header as string=="复制").IsEnabled,"keyboard-opened edit menu retains the current text selection target");edit.ContextMenu.IsOpen=false;
            var commands=(IEnumerable<ShellCommand>)typeof(ChatWindow).GetField("shellCommands",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);commands.Single(c=>c.Title=="设置").Execute();await Task.Delay(40);var target=typeof(ChatWindow).GetMethod("EditTarget",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(chat,null);Check(!ReferenceEquals(target,sameInput),"editing cannot target the hidden home input from another page");
            Exception shortcutFailure=null;bool shortcutShown=false;var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};timer.Tick+=delegate{var dialog=app.Windows.OfType<ShortcutHelpDialog>().FirstOrDefault(w=>w.IsVisible);if(dialog==null)return;timer.Stop();try{shortcutShown=true;Check(ReferenceEquals(dialog.Owner,chat)&&All<FrameworkElement>(dialog).Any(t=>System.Windows.Automation.AutomationProperties.GetName(t)=="Ctrl+Shift+S"),"real shortcut dialog is owned by the main window and lists registered commands");Save(dialog,"app-shell-shortcuts.png");}catch(Exception error){shortcutFailure=error;}finally{dialog.Close();}};timer.Start();commands.Single(c=>c.Title=="显示键盘快捷键").Execute();timer.Stop();if(shortcutFailure!=null)throw shortcutFailure;Check(shortcutShown,"help menu opens the real keyboard shortcuts overlay");
            Click(Button(chat,"ShellHome"));await Task.Delay(40);var personal=All<Button>(chat).Single(b=>b.IsVisible&&(b.Name=="ChatEntry"||b.Name=="CompactChatEntry"));Click(personal);await Task.Delay(50);Check(!chat.WorkEntry,"personal entry selected before new conversation");commands.Single(c=>c.Title=="新聊天").Execute();await Task.Delay(70);Check(!chat.WorkEntry,"new shell conversation retains the active personal entry");
            Click(Button(chat,"ShellMcp"));await Task.Delay(70);Check(All<TextBlock>(chat).Any(t=>t.Text=="拓展")&&Button(chat,"PluginsSkillsTab").IsVisible,"puzzle rail opens the plugin manager with real Skills support");Click(Button(chat,"PluginsMcpTab"));await Task.Delay(40);var sameMcp=All<McpSettingsPanel>(chat).Single();Check(sameMcp.IsVisible&&rail.IsVisible&&chat.CurrentPage=="mcp","MCP is a peer page inside the original main window");Click(Button(chat,"AddMcpServer"));var mcpDraft=All<TextBox>(sameMcp).Single(t=>t.Name=="McpServerName");mcpDraft.Text="unsaved extension fixture";Click(Button(chat,"ShellUsage"));await Task.Delay(60);Check(chat.CurrentPage=="usage"&&All<UsageStatisticsPage>(chat).Single().IsVisible,"usage rail button opens the existing independent statistics page");Click(back);await Task.Delay(60);Check(chat.CurrentPage=="mcp"&&ReferenceEquals(All<McpSettingsPanel>(chat).Single(),sameMcp)&&mcpDraft.Text=="unsaved extension fixture","back restores the original MCP instance and unsaved configuration");Click(forward);await Task.Delay(50);Check(chat.CurrentPage=="usage","forward restores the usage page after MCP");Click(Button(chat,"ShellHome"));await Task.Delay(50);Click(Button(chat,"ShellMcp"));await Task.Delay(50);Check(System.Windows.Automation.AutomationProperties.GetItemStatus(Button(chat,"ShellMcp"))=="已选中"&&System.Windows.Automation.AutomationProperties.GetItemStatus(Button(chat,"ShellHome"))!="已选中","rail selection follows the active peer page");Save(chat,"app-shell-mcp.png");Click(Button(chat,"ShellHome"));await Task.Delay(40);
            double normalMinWidth=chat.MinWidth;chat.MinWidth=1600;chat.Width=1600;await Task.Delay(100);var summaryShell=(Grid)typeof(ChatWindow).GetField("workspaceShell",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);Console.WriteLine("Summary layout: requested="+chat.Width+" actual="+chat.ActualWidth+" shell="+summaryShell.ActualWidth+" workArea="+SystemParameters.WorkArea+" maxTrack="+SystemParameters.MaximumWindowTrackWidth);Check((bool)typeof(ChatWindow).GetMethod("SummaryHasRoom",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(chat,null),"wide fixture provides actual summary room independent of the CI desktop size");var fixedSummary=All<Border>(chat).Single(b=>b.Name=="AgentWorkspaceInspector");Click(Button(chat,"ToggleWorkspaceSummary"));await Task.Delay(80);Check(fixedSummary.IsVisible&&System.Windows.Automation.AutomationProperties.GetItemStatus(Button(chat,"ToggleWorkspaceSummary"))=="常驻","enough space pins the requested summary and keeps its icon highlighted");sameInput.Focus();await Task.Delay(50);Check(fixedSummary.IsVisible,"pinned summary stays visible when focus returns to the composer");chat.OpenBlankTab();chat.ToggleFullTabView();await Task.Delay(70);var summaryArea=(PreviewWorkspace)typeof(ChatWindow).GetField("filePreview",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);summaryArea.SelectConversation();chat.MinWidth=1601;chat.Width=1601;await Task.Delay(100);Check(fixedSummary.IsVisible&&ReferenceEquals(fixedSummary.Parent,typeof(ChatWindow).GetField("conversationSurface",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat)),"full tab conversation can retain a pinned summary when its actual width allows");chat.MinWidth=normalMinWidth;chat.Width=700;await Task.Delay(90);Check(!fixedSummary.IsVisible,"narrow width releases fixed summary space without hiding the icon");Click(Button(chat,"ToggleWorkspaceSummary"));await Task.Delay(60);var temporarySummary=(System.Windows.Controls.Primitives.Popup)typeof(ChatWindow).GetField("transientSummary",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(chat);Check(temporarySummary!=null&&temporarySummary.IsOpen&&!temporarySummary.StaysOpen,"insufficient space uses a dismissible temporary summary");await CheckSummaryWheel(temporarySummary);Click(Button(chat,"ShellSettings"));await Task.Delay(50);Check(!temporarySummary.IsOpen,"changing pages closes temporary summary");Click(Button(chat,"ShellHome"));typeof(ChatWindow).GetMethod("CloseFilePreview",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(chat,null);chat.MinWidth=1600;chat.Width=1600;await Task.Delay(90);Check(fixedSummary.IsVisible,"widening restores the pinned summary preference");Click(Button(chat,"ToggleWorkspaceSummary"));await Task.Delay(50);Check(!fixedSummary.IsVisible&&System.Windows.Automation.AutomationProperties.GetItemStatus(Button(chat,"ToggleWorkspaceSummary"))!="常驻","clicking again unpins the summary and clears its persistent highlight");chat.MinWidth=normalMinWidth;
            chat.Width=520;await Task.Delay(80);var speechToggle=All<CheckBox>(chat).Single(c=>c.Name=="TtsOutput");var topAvatar=All<Image>(chat).Single(i=>i.Name=="ChatAvatar");var topTitle=All<TextBlock>(chat).Single(t=>t.Name=="ConversationTitle");Check(speechToggle.TranslatePoint(new Point(0,0),chat).X>=topAvatar.TranslatePoint(new Point(topAvatar.ActualWidth,0),chat).X&&speechToggle.TranslatePoint(new Point(speechToggle.ActualWidth,0),chat).X<=topTitle.TranslatePoint(new Point(0,0),chat).X,"auto-read control sits between the avatar and conversation title at minimum width");bool wasReading=cfg.ReadReplies;speechToggle.IsChecked=!wasReading;Check(cfg.ReadReplies!=wasReading,"relocated auto-read toggle still updates the real reply-reading preference");speechToggle.IsChecked=wasReading;var titleMenu=Button(chat,"AppMenuHelp");var caption=Button(chat,"AppMinimize");Check(titleMenu.TranslatePoint(new Point(titleMenu.ActualWidth,0),chat).X<=caption.TranslatePoint(new Point(0,0),chat).X,"minimum-width title menus remain separate from native window controls");foreach(string id in new[]{"AppBack","AppForward","ToggleAppSidebar","AppMenuFile","AppMenuEdit","AppMenuView","AppMenuHelp","AppMinimize","AppMaximize","AppClose","ShellHome","ShellSettings","ShellAvatar"}){var control=Button(chat,id);var bounds=new Rect(control.TranslatePoint(new Point(0,0),chat),new Size(control.ActualWidth,control.ActualHeight));Check(control.IsVisible&&bounds.Left>=0&&bounds.Right<=chat.ActualWidth&&bounds.Bottom<=chat.ActualHeight,"minimum-width button remains within the window: "+id);}Save(chat,"app-shell-minimum.png");
            chat.Width=700;await Task.Delay(70);Save(chat,"app-shell-narrow.png");
            chat.Width=1320;Click(Button(chat,"AppMaximize"));await Task.Delay(180);Check(chat.WindowState==WindowState.Maximized&&rail.IsVisible,"custom maximize keeps the icon rail and page frame visible");var maximizedClip=frame.Clip as RectangleGeometry;Check(maximizedClip!=null&&Math.Abs(maximizedClip.Rect.Width-frame.ActualWidth)<1&&maximizedClip.RadiusX==16,"maximized content uses the resized rounded clip");Click(Button(chat,"AppMaximize"));await Task.Delay(100);Check(chat.WindowState==WindowState.Normal,"custom restore returns to normal window state");Click(Button(chat,"AppMinimize"));await Task.Delay(70);Check(chat.WindowState==WindowState.Minimized,"custom minimize action changes the native window state");pet.ShowChat();await Task.Delay(100);Check(chat.WindowState==WindowState.Normal&&rail.IsVisible,"existing full-chat entry restores the same minimized window");
            await CheckScheduledTasksWithoutShell(chat);
            Console.WriteLine("App shell tests: "+checks+" passed");
        }
        [STAThread]public static int Main(string[] args){bool windowOutline=args.SequenceEqual(new[]{"--window-outline"});if(!windowOutline&&args.Length!=0&&(args.Length!=2||args[0]!="--language-ui"||!UiLanguages.Choices.Any(choice=>choice.Code==args[1])))return 2;app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};int code=1;app.Dispatcher.BeginInvoke(new Action(async delegate{try{if(windowOutline)await CheckWindowOutline();else if(args.Length==2)await RunLanguageFixture(args[1]);else await Run();code=0;}catch(Exception e){Console.Error.WriteLine(e);}finally{foreach(var w in app.Windows.OfType<Window>().ToArray())w.Close();if(pet!=null)pet.Close();app.Shutdown();}}));app.Run();return code;}
    }
}

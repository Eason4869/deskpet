using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu.Tests
{
    // Actual WPF textbox/list/route coverage. Runs only on the caller's owned desktop.
    public static class SettingsFeatureNavigationTests
    {
        static int checks;static Application app;static PetWindow pet;static bool layoutBoundary;static string phase="startup",isolatedTheme;
        static void Check(bool condition,string reason){if(!condition)throw new Exception(reason);checks++;Console.WriteLine("PASS "+reason);}
        static IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{if(root==null)yield break;if(root is T)yield return(T)root;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;}
        static T Named<T>(DependencyObject root,string name)where T:FrameworkElement{var element=root as FrameworkElement;if(element!=null){element.ApplyTemplate();element.UpdateLayout();}var matches=All<T>(root).Where(c=>c.Name==name).ToArray();if(matches.Length!=1)throw new Exception("Expected one "+typeof(T).Name+" "+name+" found "+matches.Length+" in "+root.GetType().Name);return matches[0];}
        static void Trace(string value){phase=value;using(var process=System.Diagnostics.Process.GetCurrentProcess())Console.WriteLine("NAVIGATION_PHASE "+phase+" private_bytes="+process.PrivateMemorySize64+" managed_bytes="+GC.GetTotalMemory(false));Console.Out.Flush();}
        static void Click(Button button){button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void Key(UIElement control,System.Windows.Input.Key key){control.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(control),0,key){RoutedEvent=Keyboard.PreviewKeyDownEvent});}
        [DllImport("user32.dll",EntryPoint="PostMessageW",SetLastError=true)]static extern bool PostMessage(IntPtr window,uint message,IntPtr key,IntPtr flags);
        static void WindowEnter(Window owner,UIElement control){control.Focus();Check(control.IsKeyboardFocused,"search has actual keyboard focus before owned-window Enter");IntPtr handle=new WindowInteropHelper(owner).Handle;Check(PostMessage(handle,0x0100,new IntPtr(13),new IntPtr(1))&&PostMessage(handle,0x0101,new IntPtr(13),new IntPtr(unchecked((int)0xC0000001))),"Enter key messages queued only to this fixture window");}
        static string Hash(string file){using(var hash=SHA256.Create())return Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(file)));}
        static int HistoryCount(ChatWindow chat){var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;return ((System.Collections.ICollection)typeof(ChatWindow).GetField("appHistory",flags).GetValue(chat)).Count;}
        static void Capture(FrameworkElement element,string path){element.UpdateLayout();var image=new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth),(int)Math.Ceiling(element.ActualHeight),96,96,PixelFormats.Pbgra32);image.Render(element);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var output=File.Create(path))encoder.Save(output);}
        static void CheckAuthorizationLayout(SettingsPage page)
        {
            var center=Named<FrameworkElement>(page,"AuthorizationCenter");
            var brands=new[]{"deepseek_web","deepseek","codex","copilot","antigravity","xai","grok"};
            var logos=brands.Select(brand=>Named<Image>(center,"ProviderLogo_"+brand)).ToArray();
            var tops=logos.Select(logo=>logo.TranslatePoint(new Point(),center).Y).ToArray();
            Check(tops.Zip(tops.Skip(1),(upper,lower)=>upper<lower).All(ordered=>ordered),
                "DeepSeek Web and Harness are the first two cards, followed by the other providers in order");
            var description=All<TextBlock>(center).Single(block=>block.Text==AuthorizationAccounts.Text("description"));
            var firstCard=Named<FrameworkElement>(center,"DeepSeekWebAuthorization");
            var descriptionBottom=description.TranslatePoint(new Point(0,description.ActualHeight),center).Y;
            Check(firstCard.TranslatePoint(new Point(),center).Y-descriptionBottom<=28,
                "idle status and device-code rows leave no blank space above the first card");
            var enabled=Named<CheckBox>(firstCard,"DeepSeekWebEnabled");
            var persona=Named<CheckBox>(firstCard,"DeepSeekWebUsePersona");
            var enabledTrack=(Border)enabled.Template.FindName("track",enabled);
            var personaTrack=(Border)persona.Template.FindName("track",persona);
            var enabledPosition=enabledTrack.TranslatePoint(new Point(enabledTrack.ActualWidth,0),firstCard);
            var personaPosition=personaTrack.TranslatePoint(new Point(personaTrack.ActualWidth,0),firstCard);
            Check(Math.Abs(enabledPosition.X-personaPosition.X)<=.5&&
                Math.Abs(firstCard.ActualWidth-personaPosition.X)<=.5&&enabledPosition.Y<personaPosition.Y,
                "DeepSeek Web switch tracks share the card's right alignment");
            Check(AutomationProperties.GetName(enabled)==TextResources.Get("deepSeekWeb.enable")&&
                AutomationProperties.GetName(persona)==TextResources.Get("deepSeekWeb.usePersona"),
                "the two right-aligned switches keep their localized accessible names");
        }
        static async Task WaitForPersonaSave(CheckBox toggle)
        {
            for(int attempt=0;!toggle.IsEnabled && attempt<100;attempt++)await Task.Delay(20);
            Check(toggle.IsEnabled,"DeepSeek Web persona toggle becomes available after saving");
        }
        static async Task CheckDeepSeekWebPersonaAsync(SettingsPage page,string root)
        {
            pet.ShowSettings();
            page.SelectNavigation(8);
            await Task.Delay(60);
            var card=Named<FrameworkElement>(page,"DeepSeekWebAuthorization");
            var toggle=Named<CheckBox>(card,"DeepSeekWebUsePersona");
            string path=Path.Combine(root,"data","settings.json");
            string legacyPath=Path.Combine(root,"legacy-persona.json");
            File.WriteAllText(legacyPath,"{}");
            Check(toggle.IsChecked==true && new SettingsStore(legacyPath).Load().DeepSeekWebUsePersona,
                "DeepSeek Web persona sharing defaults on for new and older settings");
            Check(AutomationProperties.GetHelpText(toggle)==TextResources.Get("deepSeekWeb.usePersonaHelp"),
                "DeepSeek Web persona disclosure is attached to the toggle");
            pet.Store.BeforeExactSave=()=>{throw new IOException("fixture persona save failure");};
            try
            {
                toggle.IsChecked=false;
                await WaitForPersonaSave(toggle);
                Check(toggle.IsChecked==true && new SettingsStore(path).Load().DeepSeekWebUsePersona,
                    "failed persona opt-out rolls back the switch and the saved value");
            }
            finally { pet.Store.BeforeExactSave=null; }
            toggle.IsChecked=false;
            await WaitForPersonaSave(toggle);
            Check(toggle.IsChecked==false && !new SettingsStore(path).Load().DeepSeekWebUsePersona,
                "DeepSeek Web persona opt-out persists after reloading settings");
            Check(await pet.SaveSettingsAsync() && !new SettingsStore(path).Load().DeepSeekWebUsePersona,
                "persona opt-out survives a later settings snapshot");
            toggle.IsChecked=true;
            await WaitForPersonaSave(toggle);
            Check(toggle.IsChecked==true && new SettingsStore(path).Load().DeepSeekWebUsePersona,
                "DeepSeek Web persona sharing can be turned on again");
            var enabled=Named<CheckBox>(card,"DeepSeekWebEnabled");
            Check(enabled.IsChecked==true&&new SettingsStore(legacyPath).Load().DeepSeekWebEnabled,
                "DeepSeek Web defaults on for new and older settings");
            enabled.IsChecked=false;
            for(int attempt=0;!enabled.IsEnabled&&attempt<100;attempt++)await Task.Delay(20);
            Check(enabled.IsEnabled&&enabled.IsChecked==false&&!new SettingsStore(path).Load().DeepSeekWebEnabled,
                "turning off DeepSeek Web persists after reloading settings");
            Check(!toggle.IsEnabled&&toggle.IsChecked==true,"turning off DeepSeek Web preserves its persona preference");
            Check(await pet.SaveSettingsAsync()&&!new SettingsStore(path).Load().DeepSeekWebEnabled,
                "the DeepSeek Web opt-out survives a later settings snapshot");
            enabled.IsChecked=true;
            for(int attempt=0;!enabled.IsEnabled&&attempt<100;attempt++)await Task.Delay(20);
            Check(enabled.IsEnabled&&enabled.IsChecked==true&&toggle.IsEnabled&&new SettingsStore(path).Load().DeepSeekWebEnabled,
                "DeepSeek Web can be turned on again");
            page.HostWindow.Width=1100;
            await Task.Delay(40);
            card=Named<FrameworkElement>(page,"DeepSeekWebAuthorization");
            Capture((FrameworkElement)VisualTreeHelper.GetParent(card),Path.Combine(root,"authorization-deepseek-card.png"));
        }
        static string CreateHost(string locale)
        {
            Trace("startup");TextResources.ConfigureStartupLanguage(locale);
            string root=Path.GetFullPath(Path.Combine("work","feature-navigation","wpf-"+locale+"-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);
            var cfg=new PetSettings{UiLanguage=locale,AutoUpdate=false,OnboardingState="completed",GreetingEnabled=false,FollowCursor=false,Wander=false,HideOnFullscreen=false,SaveChatHistory=false,ReadReplies=false,AgentWorkspace=Path.Combine(root,"workspace")};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";cfg.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="offline-fixture"};
            if(isolatedTheme!=null){cfg.ThemeMode=isolatedTheme;ThemeManager.Apply(isolatedTheme);}
            var store=new SettingsStore(Path.Combine(root,"data","settings.json"));store.Save(cfg);
            Trace("create-pet");pet=new PetWindow(null,cfg,store,null);return root;
        }
        static async Task Run(string locale,string root)
        {
            Trace("open-chat");pet.ShowChat();await Task.Delay(130);
            var chat=app.Windows.OfType<ChatWindow>().Single();chat.Width=1100;chat.Height=800;
            var draft=Named<MarkdownEditor>(chat,"MessageInput");draft.Text="S3 unsent composer";
            pet.ShowSettings();await Task.Delay(100);var page=Named<SettingsPage>(chat,"SettingsPage");
            chat.UpdateLayout();page.UpdateLayout();var search=Named<TextBox>(page,"SettingsCategorySearch");var navigation=Named<ListBox>(page,"SettingsNavigation");
            search.Focus();await Task.Delay(40);var searchHint=((Grid)search.Parent).Children.OfType<TextBlock>().Single();var caret=search.GetRectFromCharacterIndex(0);var hintOrigin=searchHint.TranslatePoint(new Point(),search);Check(!caret.IsEmpty&&Math.Abs(hintOrigin.X-caret.X)<=.5&&Math.Abs(hintOrigin.Y-caret.Y)<=.5&&searchHint.FontSize==search.FontSize,"settings search placeholder aligns with the insertion point");Check(caret.X>=28&&caret.X<=36,"settings search applies its icon inset once");Capture(chat,Path.Combine(root,"search-placeholder-focused.png"));
            string history=Path.Combine(root,"data","history","s3-navigation-sentinel.json");Directory.CreateDirectory(Path.GetDirectoryName(history));File.WriteAllText(history,"owned history must survive navigation");string cache=Path.Combine(root,"data","updates","s3-navigation-sentinel.bin");Directory.CreateDirectory(Path.GetDirectoryName(cache));File.WriteAllText(cache,"owned cache must survive navigation");
            await pet.FlushDeferredSettingsAsync();string settingsHash=Hash(Path.Combine(root,"data","settings.json"));
            string historyHash=Hash(history),cacheHash=Hash(cache);
            // First RED: the old category-title-only filter hides every destination.
            search.Text=TextResources.Get("cache.title");await Task.Delay(30);
            Check(Named<ListBoxItem>(page,"QuietNavigation").Visibility==Visibility.Visible,"localized cache search exposes the General data destination");
            int count=HistoryCount(chat);WindowEnter(chat,search);await Task.Delay(100);
            Check(page.SelectedNavigationIndex==3&&Named<Button>(page,"GeneralClearCache").IsVisible,"search Enter lands on actual cache entry");
            Check(HistoryCount(chat)==count+1,"feature activation produces exactly one history entry");
            Check(Named<Button>(page,"GeneralClearCache").IsKeyboardFocusWithin,"first cache search focuses the real action without clicking");
            Check(!app.Windows.OfType<CacheMaintenanceWindow>().Any()&&!app.Windows.OfType<DataActionConfirmationWindow>().Any(),"search does not open cleanup or confirmation dialogs");
            search.Text=(string)((ListBoxItem)navigation.Items[0]).Content;Key(search,System.Windows.Input.Key.Enter);await Task.Delay(30);Check(chat.CurrentPage=="settings"&&page.SelectedNavigationIndex==0,"exact category title keeps ordinary companion settings route");
            search.Text="Copilot";Key(search,System.Windows.Input.Key.Enter);await Task.Delay(40);
            Check(page.SelectedNavigationIndex==8&&Named<FrameworkElement>(page,"AuthorizationCenter").IsVisible,"subscription provider search opens the authorization center");
            CheckAuthorizationLayout(page);
            foreach(string brand in new[]{"codex","copilot","deepseek","antigravity","grok"})
                Check(Named<Image>(page,"ProviderLogo_"+brand).Source!=null,"authorization provider logo "+brand);
            search.Text="DeepSeek Harness";Key(search,System.Windows.Input.Key.Enter);await Task.Delay(40);
            Check(page.SelectedNavigationIndex==8&&Named<FrameworkElement>(page,"AuthorizationCenter").IsVisible,
                "DeepSeek Harness has a direct settings search result");
            search.Text=TextResources.Get("dictationPolish.setting");Key(search,System.Windows.Input.Key.Enter);await Task.Delay(40);
            var conversationSettings=Named<ConversationSettingsPanel>(page,"ConversationSettingsPanel");
            var autoPolish=Named<CheckBox>(conversationSettings,"AutoPolishDictation");
            Check(conversationSettings.SelectedSection==1 && autoPolish.IsVisible && autoPolish.IsChecked==false,"search opens the default-off automatic dictation polish under Input behavior");
            autoPolish.IsChecked=true;Check(conversationSettings.HasUnsavedChanges&&!pet.Settings.AutoPolishDictation,"dictation polish respects the settings draft");
            autoPolish.IsChecked=false;
            search.Text="";page.SelectAiSection(0);if(!layoutBoundary)await Task.Delay(40);var model=Named<TextProviderEditor>(page,"GuideTextProviderSection");string modelBefore=ProviderDraftModal.Name(model,"S3 unsaved provider");
            page.SelectGeneralSection(1);await Task.Delay(40);var shortcut=Named<TextBox>(page,"Hotkeytab");string shortcutBefore=shortcut.Text;shortcut.Text="Ctrl+Alt+Shift+F12";
            string[] labels={TextResources.Get("dataManagement.title"),TextResources.Get("dataManagement.clearHistory"),TextResources.Get("dataManagement.restorePreferences")};
            string[] targets={"GeneralHistoryTab","ClearAllHistory","RestoreDefaultPreferences"};
            for(int i=0;i<labels.Length;i++){
                count=HistoryCount(chat);search.Text=labels[i];Key(search,System.Windows.Input.Key.Enter);await Task.Delay(40);
                Check(Named<FrameworkElement>(page,targets[i]).IsVisible&&Named<Button>(page,"ClearAllHistory").IsVisible,"localized actual data landing "+targets[i]);
                Check(HistoryCount(chat)==count+1,"same-category anchor is one distinct route "+targets[i]);
                Check(!app.Windows.OfType<DataActionConfirmationWindow>().Any(),"data search never clicks "+targets[i]);
            }
            Click(Named<Button>(chat,"AppBack"));await Task.Delay(40);Check(Named<Button>(page,"ClearAllHistory").IsKeyboardFocusWithin,"back restores prior data action anchor");
            Click(Named<Button>(chat,"AppBack"));await Task.Delay(40);Click(Named<Button>(chat,"AppBack"));await Task.Delay(40);Check(ReferenceEquals(shortcut,Named<TextBox>(page,"Hotkeytab"))&&shortcut.Text=="Ctrl+Alt+Shift+F12","back restores cached General shortcut subpage and draft");
            Click(Named<Button>(chat,"AppForward"));await Task.Delay(40);Check(Named<Button>(page,"ClearAllHistory").IsVisible,"forward restores data subpage");
            foreach(string alias in new[]{TextResources.Get("settingsSearch.clearHistoryAlias"),TextResources.Get("settingsSearch.resetAlias")}){search.Text=alias;Key(search,System.Windows.Input.Key.Enter);await Task.Delay(30);Check(Named<Button>(page,"ClearAllHistory").IsVisible&&!app.Windows.OfType<DataActionConfirmationWindow>().Any(),"current-language alias navigates safely: "+alias);}
            search.Text=TextResources.Get("relationship.home.settings");Key(search,System.Windows.Input.Key.Enter);await Task.Delay(220);
            var home=Named<CompanionHomePage>(chat,"CompanionHomePage");await home.RefreshAsync();await Task.Delay(80);
            Check(chat.CurrentPage=="companion"&&Named<Expander>(home,"CompanionRelationshipSettings").IsExpanded,"localized relationship search expands actual cached home settings");
            Check(app.Windows.OfType<ChatWindow>().Count()==1&&home.PendingSettings.IsCompleted&&home.PendingRetry.IsCompleted,"home landing reuses original window without saving or retrying");
            var pendingSettings=home.PendingSettings;var pendingRetry=home.PendingRetry;await pet.Relationships.FlushAsync();using(var lease=await pet.DataMaintenance.BeginAsync()){Click(Named<Button>(chat,"AppBack"));await Task.Delay(20);search.Text=TextResources.Get("relationship.home.settings");Key(search,System.Windows.Input.Key.Enter);await home.RefreshAsync();Check(pet.DataMaintenance.IsMaintenanceActive&&ReferenceEquals(pendingSettings,home.PendingSettings)&&ReferenceEquals(pendingRetry,home.PendingRetry),"navigation under held maintenance neither saves nor retries nor takes ownership");}
            Capture(chat,Path.Combine(root,"relationship-settings.png"));
            Click(Named<Button>(chat,"AppBack"));await Task.Delay(50);Check(chat.CurrentPage=="settings"&&ReferenceEquals(page,Named<SettingsPage>(chat,"SettingsPage"))&&Named<Button>(page,"ClearAllHistory").IsVisible,"return restores same settings data route");
            Check(navigation.Items.Cast<ListBoxItem>().Single(i=>i.Uid==page.SelectedNavigationIndex.ToString()).Visibility==Visibility.Visible,"back clears an incompatible feature filter so selected route stays visible");
            search.Text=TextResources.Get("relationship.home.title");Key(search,System.Windows.Input.Key.Enter);await Task.Delay(100);Check(chat.CurrentPage=="companion"&&ReferenceEquals(home,Named<CompanionHomePage>(chat,"CompanionHomePage")),"localized home search reuses existing page");
            Click(Named<Button>(chat,"AppBack"));await Task.Delay(40);
            search.Text="unmatched-s3-query-42";await Task.Delay(20);Check(Named<TextBlock>(page,"SettingsSearchEmpty").IsVisible,"unknown search exposes explicit translated empty state");Key(search,System.Windows.Input.Key.Escape);Check(search.Text==""&&navigation.Items.OfType<ListBoxItem>().All(x=>x.Visibility==Visibility.Visible),"Escape restores ordinary navigation without an action");
            page.SelectAiSection(0);await Task.Delay(20);Check(ReferenceEquals(model,Named<TextProviderEditor>(page,"GuideTextProviderSection"))&&ProviderDraftModal.Name(model)=="S3 unsaved provider","all feature navigation preserves cached AI draft");ProviderDraftModal.Name(model,modelBefore);page.SelectGeneralSection(1);await Task.Delay(20);Named<TextBox>(page,"Hotkeytab").Text=shortcutBefore;
            Check(Hash(history)==historyHash&&Hash(cache)==cacheHash&&Hash(Path.Combine(root,"data","settings.json"))==settingsHash,"search/navigation leave owned settings/history/cache bytes intact");
            Check(!app.Windows.OfType<DataActionConfirmationWindow>().Any()&&!app.Windows.OfType<CacheMaintenanceWindow>().Any()&&!app.Windows.OfType<UninstallConfirmationWindow>().Any(),"all search routes avoid destructive dialog creation");
            page.SelectGeneralSection(0);page.SelectPage(6);search.Text=TextResources.Get("dataManagement.clearHistory");page.SelectPage(7);chat.UpdateLayout();Check(Named<FrameworkElement>(page,"QuietMode").IsVisible,"legacy General route ignores a stale feature search and retains its selected subpage");
            search.Text=TextResources.Get("cache.title");Key(search,System.Windows.Input.Key.Down);Key(navigation,System.Windows.Input.Key.Enter);await Task.Delay(40);Check(page.SelectedNavigationIndex==3&&Named<Button>(page,"GeneralClearCache").IsVisible,"Down then Enter follows the General data destination");
            foreach(string theme in isolatedTheme==null?new[]{"light","dark"}:new[]{isolatedTheme}){
                Trace(theme+":apply-theme");ThemeManager.Apply(theme);chat.Width=1100;search.Text="";search.Focus();await Task.Delay(50);caret=search.GetRectFromCharacterIndex(0);hintOrigin=searchHint.TranslatePoint(new Point(),search);Check(!caret.IsEmpty&&Math.Abs(hintOrigin.X-caret.X)<=.5&&Math.Abs(hintOrigin.Y-caret.Y)<=.5,"settings search caret stays aligned in "+theme);search.Text=TextResources.Get("dataManagement.clearHistory");Key(search,System.Windows.Input.Key.Enter);await Task.Delay(50);Trace(theme+":capture-search");Capture(chat,Path.Combine(root,"search-"+theme+".png"));
                chat.Width=620;await Task.Delay(70);Check(!search.IsVisible&&navigation.Items.OfType<ListBoxItem>().All(x=>x.Visibility==Visibility.Visible),"narrow layout keeps all normal destinations "+theme);page.SelectGeneralSection(2);await Task.Delay(40);Check(Named<Button>(page,"ClearAllHistory").IsVisible&&Named<Button>(page,"OpenPreservedAttachments").IsVisible,"narrow data actions and attachment entry remain reachable "+theme);Capture(chat,Path.Combine(root,"narrow-"+theme+".png"));
                page.SelectNavigation(0);await Task.Delay(20);Check(Named<Button>(page,"OpenCompanionHome").IsVisible,"narrow companion settings includes actual home link");Click(Named<Button>(page,"OpenCompanionHome"));await Task.Delay(80);Check(chat.CurrentPage=="companion"&&ReferenceEquals(home,Named<CompanionHomePage>(chat,"CompanionHomePage")),"normal related link opens same home without search");Click(Named<Button>(chat,"AppBack"));await Task.Delay(40);
            }
            Click(Named<Button>(chat,"ShellHome"));await Task.Delay(40);Check(ReferenceEquals(draft,Named<MarkdownEditor>(chat,"MessageInput"))&&draft.Text=="S3 unsent composer","return retains original unsent composer");
            await CheckDeepSeekWebPersonaAsync(page,root);
            autoPolish.IsChecked=true;Check(await conversationSettings.SaveAsync() && pet.Settings.AutoPolishDictation,"saving applies automatic dictation polish");
            autoPolish.IsChecked=false;Check(await conversationSettings.SaveAsync(),"automatic dictation polish can be turned off again");
            Console.WriteLine("Settings feature navigation: "+locale+" "+checks+" passed; captures="+root);
            Console.WriteLine("Keyboard evidence: initial cache entry uses Win32 Enter key messages to the fixture's own HWND and actual keyboard focus; remaining cases use routed WPF preview key events. No user-desktop SendInput or macOS acceptance is claimed.");
        }
        [STAThread]public static int Main(string[] args){if(args.Length==1&&args[0]=="--compile-only")return 0;string locale=args.Length==0?"en_US":args[0];layoutBoundary=args.Contains("--layout-boundary");isolatedTheme=args.FirstOrDefault(a=>a.StartsWith("--theme="));if(isolatedTheme!=null){isolatedTheme=isolatedTheme.Substring(8);if(isolatedTheme!="light"&&isolatedTheme!="dark")return 2;}app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};app.DispatcherUnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs error){Console.Error.WriteLine("NAVIGATION_DISPATCHER_FAILURE phase="+phase+" "+error.Exception);};AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs error){Console.Error.WriteLine("NAVIGATION_UNHANDLED_FAILURE phase="+phase+" "+error.ExceptionObject);};string root=CreateHost(locale);int exit=1;app.Dispatcher.BeginInvoke(new Action(async delegate{try{Trace("dispatch");await Run(locale,root);exit=0;}catch(Exception e){Console.Error.WriteLine(e);}finally{foreach(var window in app.Windows.OfType<Window>().ToArray())window.Close();if(pet!=null)pet.Close();app.Shutdown();}}));app.Run();Console.WriteLine("NAVIGATION_PROCESS_EXIT locale="+locale+" result="+exit+" phase="+phase);return exit;}
    }
}

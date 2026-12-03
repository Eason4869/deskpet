using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class OnboardingModelSmoke
    {
        static void AddDiscovered(FrameworkElement root)
        {
            var list=Find<ListBox>(root,"DiscoveredTextModels");var item=(ListBoxItem)list.Items[0];
            root.Dispatcher.BeginInvoke(new Action(delegate{var dialog=Application.Current.Windows.OfType<Window>().First(w=>w.Name=="TextModelDialog");Find<Button>(dialog,"AddTextModel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}),DispatcherPriority.Background);
            Find<Button>(item,"AddDiscoveredModel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
        }
        static int passed;
        [STAThread] public static int Main()
        {
            AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs args){var error=args.ExceptionObject as Exception;if(error!=null)Console.Error.WriteLine("Unhandled type="+error.GetType().FullName+" stack="+error.StackTrace);};
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;
            string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"onboarding-models-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
            try
            {
                var cfg=new PetSettings{AutoUpdate=false,GreetingEnabled=false,FollowCursor=false,Wander=false,SaveChatHistory=false,OnboardingState="deferred",OnboardingStep=8};
                foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(folder,"settings.json")),null);pet.Show();pet.ShowOnboarding();Pump();
                var settings=(SettingsPage)Field(pet,"preferences");var guide=(OnboardingWindow)Field(pet,"guide");
                Check(typeof(OnboardingWindow).GetProperty("CurrentLessonId")!=null,"guide has stable detailed lesson IDs");
                Check(guide.Step==8 && Find<Button>(settings,"AddTextProvider").IsEnabled,"text guide unlocks the manufacturer picker instead of only the old connection fields");
                Check(!Find<FrameworkElement>(settings,"SettingsNavigation").IsEnabled && !Find<Button>(settings,"SaveConnections").IsEnabled,"guide keeps other pages and global save locked");
                int before=Find<ListBox>(settings,"TextProviderList").Items.Count;Choose(settings,"AddTextProvider","",true);
                Check(Find<ListBox>(settings,"TextProviderList").Items.Count==before && Find<Button>(settings,"AddTextProvider").IsEnabled,"cancelling the manufacturer picker preserves drafts and restores guide interaction");
                using(var server=new ApiTests.Fixture("{\"data\":[{\"id\":\"guide-model-a\"},{\"id\":\"guide-model-b\"}]}"))
                {
                    Choose(settings,"AddTextProvider","custom",false,"guide-text-key",server.Url+"/v1");
                    Check(guide.HighlightVisible,"guide highlight survives provider configuration");
                    Go(guide,"text.save");Check(!Find<Button>(guide,"GuideNext").IsEnabled,"a saved connection without an added model cannot finish the text step");
                    Click(settings,"FetchTextModels");Until(()=>Find<ListBox>(settings,"DiscoveredTextModels").Items.Count==2,delegate{Console.WriteLine("Catalog fixture: "+server.Done.Status+" path="+server.Path);foreach(string name in new[]{"ConnectionNotice","TextProviderNotice"}){var notice=settings.FindControl(name) as TextBlock;if(notice!=null)Console.WriteLine(name+": "+notice.Text);}});
                    Check(Find<ListBox>(settings,"DiscoveredTextModels").IsEnabled && settings.FindControl("SelectAllDiscoveredModels")==null,"guide permits selecting models after fetching collapses the connection area");
                    AddDiscovered(settings);AddDiscovered(settings);
                    Check(Find<ListBox>(settings,"TextProviderModels").Items.Count==2 && Find<ListBox>(settings,"TextProviderModels").IsEnabled,"both selected models can be added and changed inside the guide");
                    Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);Capture(settings,Path.Combine(folder,"guide-models-added.png"));Capture(guide,Path.Combine(folder,"guide-models-card.png"));
                    Click(guide,"GuideNext");Until(()=>!(bool)Field(guide,"advancing"));
                    var saved=pet.Store.Load();var active=saved.TextProviders.Single(p=>p.Id==saved.ActiveTextProviderId);
                    Check(guide.CurrentLessonId=="text.test" && active.Models.Count==2 && active.Models.Contains(saved.Text.Model),"next saves configured text models and advances to the explicit test (lesson="+guide.CurrentLessonId+", count="+active.Models.Count+", model="+saved.Text.Model+")");
                }
                Go(guide,"asr.provider");Choose(settings,"AddAsrProvider","mimo",false,"guide-asr-key","http://127.0.0.1:1/v1");
                Activate(settings,"Asr","mimo-v2.5-asr");
                Go(guide,"asr.save");Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);Click(guide,"GuideNext");Until(()=>!(bool)Field(guide,"advancing"));
                Check(guide.CurrentLessonId=="speech.intro" && pet.Settings.Transcription.ApiKey=="guide-asr-key" && pet.Settings.Text.ApiKey=="guide-text-key","ASR next saves its independent key without changing the text key");
                Choose(settings,"AddSpeechProvider","mimo",false,"guide-speech-key","http://127.0.0.1:1/v1");Activate(settings,"Speech",null);
                CheckPreview(settings,"Speech",false);Go(guide,"speech.save");
                Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);Click(guide,"GuideNext");Until(()=>!(bool)Field(guide,"advancing"));
                Check(pet.Settings.UseCloudVoice && pet.Settings.Speech.ApiKey=="guide-speech-key","cloud provider choice and credentials survive guide save");
                Go(guide,"live.provider");Choose(settings,"AddLiveProvider","gemini_live",false,"guide-live-key","ws://127.0.0.1:1/ws");Activate(settings,"Live",null);
                CheckPreview(settings,"Live",false);Check(!pet.LiveActive,"guide never connects automatically");
                Go(guide,"live.save");Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);Click(guide,"GuideNext");Until(()=>!(bool)Field(guide,"advancing"));
                Check(guide.CurrentLessonId=="live.test" && pet.Settings.Live.ApiKey=="guide-live-key" && !pet.LiveActive,"Live next saves only Live configuration without a call (lesson="+guide.CurrentLessonId+", keySaved="+(pet.Settings.Live.ApiKey=="guide-live-key")+", active="+pet.LiveActive+")");
                CheckPreview(settings,"Live",true);Click(guide,"GuideBack");CheckPreview(settings,"Live",false);
                Click(guide,"GuideSkip");CheckPreview(settings,"Live",true);
                Check(Find<Button>(settings,"SaveConnections").IsEnabled,"leaving the guide restores global save");
                CheckManualFallback(pet,folder);
                Console.WriteLine("Onboarding model smoke: "+passed+" passed; previews: "+folder);return 0;
            }
            catch(Exception e){Console.WriteLine("FAIL onboarding models: "+e);return 1;}
            finally{if(pet!=null)pet.Close();Pump();app.Shutdown();}
        }
        static void Go(OnboardingWindow guide,string id){typeof(OnboardingWindow).GetField("index",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(guide,Array.FindIndex(OnboardingLessons.All,l=>l.Id==OnboardingLessons.ResolveLessonId(id)));typeof(OnboardingWindow).GetMethod("Navigate",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(guide,null);Pump();}
        static void CheckManualFallback(PetWindow pet,string folder)
        {
            pet.Settings.OnboardingState="deferred";pet.Settings.OnboardingStep=8;pet.Settings.OnboardingLessonId="text.save";pet.ShowOnboarding();Pump();
            var settings=(SettingsPage)Field(pet,"preferences");var guide=(OnboardingWindow)Field(pet,"guide");
            using(var server=new ApiTests.Fixture("private catalog error",401)){
                Choose(settings,"AddTextProvider","custom",false,"manual-guide-key",server.Url+"/v1");Click(settings,"FetchTextModels");
                Until(()=>Find<TextBlock>(settings,"TextProviderNotice").Text.Contains("401"));
                Check(Find<Button>(settings,"CustomTextModel").IsEnabled,"failed discovery leaves manual model addition usable in the guide");
                Modal("TextModelDialog",dialog=>{
                    Find<TextBox>(dialog,"TextProviderNewModel").Text="manual-guide-model";Pump();
                    Check(!Find<Button>(guide,"GuideNext").IsEnabled,"typing an unadded model does not silently complete the guide");
                    Find<ComboBox>(dialog,"TextModelImageSupport").SelectedIndex=1;Click(dialog,"AddTextModel");
                },()=>Click(settings,"CustomTextModel"));Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);
                Check(PreviewImageCandidates(pet,settings).Any(i=>i.ModelId=="manual-guide-model") && pet.Settings.ImageDescriptionModel==null,"confirming a supported model refreshes image choices without selecting or saving a fallback");
                Modal("TextModelDialog",dialog=>{
                    Find<TextBox>(dialog,"TextProviderNewModel").Text="cancelled-guide-model";
                    Check(!PreviewImageCandidates(pet,settings).Any(i=>i.ModelId=="cancelled-guide-model"),"unconfirmed input cannot become a selectable model");
                    dialog.DialogResult=false;
                },()=>Click(settings,"CustomTextModel"));Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);
                var candidates=PreviewImageCandidates(pet,settings);Check(candidates.Count(i=>i.ModelId=="manual-guide-model")==1 && !candidates.Any(i=>i.ModelId=="cancelled-guide-model"),"cancelling model edits retains only the confirmed image candidate");
                Activate(settings,"Text","manual-guide-model");var row=(ListBoxItem)Find<ListBox>(settings,"TextProviderList").SelectedItem;
                Modal("TextServiceConnectionDialog",dialog=>{
                    var proxy=Find<TextBox>(dialog,"TextServiceProxyAddress");
                    Find<CheckBox>(dialog,"TextServiceProxy").IsChecked=true;
                    proxy.Text="socks5://127.0.0.1:7890";Click(dialog,"TextServiceConfirmConnection");
                    Check(dialog.IsVisible,"invalid proxy cannot be committed");
                    proxy.Text=ProxyConfiguration.DefaultAddress;Click(dialog,"TextServiceConfirmConnection");
                },()=>Click(row,"EditTextProvider"));Until(()=>Find<Button>(guide,"GuideNext").IsEnabled);Click(guide,"GuideNext");Until(()=>!(bool)Field(guide,"advancing"));
                Until(()=>!(bool)Field(guide,"advancing"));
                Check(pet.Settings.Text.Model=="manual-guide-model" && pet.Settings.TextProviders.Single(p=>p.Id==pet.Settings.ActiveTextProviderId).Models.Count==1,"manually added model survives guide save after a discovery error");
            }
            Click(guide,"GuideBack");settings.HostWindow.Width=700;settings.HostWindow.Height=430;Pump();Capture(settings,Path.Combine(folder,"guide-models-minimum.png"));Capture(guide,Path.Combine(folder,"guide-models-minimum-card.png"));Click(guide,"GuideSkip");
            var work=new WorkSettingsPanel(pet);var description=Find<ComboBox>(work,"WorkImageDescriptionModel");
            Check(description.Items.OfType<ComboBoxItem>().Count(i=>i.Tag is ModelReference && ((ModelReference)i.Tag).ModelId=="manual-guide-model")==1 && !description.Items.OfType<ComboBoxItem>().Any(i=>i.Tag is ModelReference && ((ModelReference)i.Tag).ModelId=="cancelled-guide-model") && pet.Settings.ImageDescriptionModel==null,"saving the guide exposes only confirmed image candidates in work permissions without selecting a fallback");
        }
        static ModelReference[] PreviewImageCandidates(PetWindow pet,SettingsPage settings)
        {
            var editor=Find<TextProviderEditor>(settings,"GuideTextProviderSection");
            var draft=pet.Settings.Copy();draft.TextProviders=editor.PreviewProviders();
            return ImageModelResolver.Candidates(draft).ToArray();
        }
        static object Field(object value,string name){return value.GetType().GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(value);}
        static T Find<T>(DependencyObject root,string name) where T:FrameworkElement {var settings=root as SettingsPage;var found=settings==null?FindTree<T>(root,name):settings.FindControl(name) as T;if(found==null)throw new Exception("Missing "+name);return found;}
        static T FindTree<T>(DependencyObject root,string name) where T:FrameworkElement {var element=root as T;if(element!=null && element.Name==name)return element;foreach(object item in LogicalTreeHelper.GetChildren(root)){var child=item as DependencyObject;if(child!=null){var result=FindTree<T>(child,name);if(result!=null)return result;}}return null;}
        static void Click(DependencyObject root,string name){var button=Find<Button>(root,name);Check(button.IsEnabled,"button is enabled: "+name);button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();}
        static void CheckPreview(SettingsPage settings,string kind,bool allowed)
        {
            var list=Find<ListBox>(settings,kind+"ProviderModels");var row=(ListBoxItem)(list.SelectedItem??list.Items[0]);
            Modal(kind+"ModelDialog",dialog=>{
                Check(Find<Button>(dialog,"Preview"+kind).IsEnabled==allowed,"guide gates the "+kind+" preview in the real model dialog");
                Check(Find<ComboBox>(dialog,kind+"ModelVoice").IsEnabled,"per-model voice remains editable");
                if(kind=="Speech")Check(Find<Button>(dialog,"StopPreviewSpeech").IsEnabled,"stop is available");
                dialog.DialogResult=false;
            },()=>Click(row,"EditConfiguredModel"));
        }
        static void Activate(SettingsPage settings,string kind,string expected)
        {
            var list=Find<ListBox>(settings,kind+"ProviderModels");
            var item=list.Items.Cast<ListBoxItem>().First();
            Check(!String.IsNullOrEmpty(item.Tag as string) && (expected==null || (string)item.Tag==expected),"provider preset supplies a selectable "+kind+" model");
            list.SelectedItem=item;Pump();
        }
        static void Modal(string name,Action<Window> act,Action open)
        {
            Exception error=null;
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                var window=Application.Current.Windows.OfType<Window>().LastOrDefault(w=>w.IsVisible && (w.Name==name || (name=="picker" && w is ProviderPickerWindow)));
                try{if(window==null)throw new Exception("Missing modal "+name);act(window);}
                catch(Exception e){error=e;if(window!=null && window.IsVisible)window.DialogResult=false;}
            }));
            open();if(error!=null)throw error;Pump();
        }
        static void Choose(SettingsPage settings,string add,string brand,bool cancel=false,string key=null,string url=null)
        {
            string prefix=add=="AddTextProvider"?"TextService":add=="AddAsrProvider"?"Transcription":add=="AddSpeechProvider"?"Speech":"LiveService";
            if(cancel){Modal("picker",picker=>picker.DialogResult=false,()=>Click(settings,add));return;}
            Modal(prefix+"ConnectionDialog",dialog=>{

                    if(url!=null)Find<TextBox>(dialog,prefix+"Url").Text=url;
                    var field=Find<PasswordBox>(dialog,prefix+"Key");Check(field.IsEnabled && field.IsVisible,"provider key is editable in the guide");field.Password=key;
                    Click(dialog,prefix+"ConfirmConnection");
            },()=>{Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate{var picker=Application.Current.Windows.OfType<ProviderPickerWindow>().Single();Find<Button>(picker,"ChooseProvider_"+brand).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}));Click(settings,add);});
        }
        static void Until(Func<bool> done,Action diagnostic=null){var end=DateTime.UtcNow.AddSeconds(18);while(!done() && DateTime.UtcNow<end)Pump();if(!done()&&diagnostic!=null)diagnostic();Check(done(),"guide state becomes ready");}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        static void Check(bool ok,string message){if(!ok)throw new Exception(message);passed++;Console.WriteLine("PASS "+message);}
        static void Capture(FrameworkElement window,string path){window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(window);using(var stream=File.Create(path)){var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));png.Save(stream);}}
    }
}

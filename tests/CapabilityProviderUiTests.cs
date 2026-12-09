using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class CapabilityProviderUiTests
    {
        static string folder;
        static int checks;
        static Exception modalError;
        static void Check(bool value,string message){if(!value)throw new InvalidOperationException(message);checks++;Console.WriteLine("PASS "+message);}
        static IEnumerable<T> All<T>(DependencyObject root) where T:DependencyObject
        {
            if(root is T)yield return (T)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
        }
        static T Find<T>(DependencyObject root,string name) where T:FrameworkElement
        {var element=root as UIElement;if(element!=null)element.UpdateLayout();
            var match=All<T>(root).FirstOrDefault(e=>e.Name==name);if(match==null)throw new InvalidOperationException("Missing control "+name);return match;}
        static void Click(DependencyObject root,string name)
        {
            Find<Button>(root,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if(modalError!=null)throw modalError;
        }
        static void Pump()
        {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
        }
        static void DuringModal(Action<Window> action)
        {
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
                var w=Application.Current.Windows.OfType<Window>().Last(x=>x.IsVisible);
                try{w.UpdateLayout();action(w);}catch(Exception error){modalError=error;w.Close();}
            }));
        }
        static void Capture(Window w,string name)
        {
            w.UpdateLayout();var content=(FrameworkElement)w.Content;
            int width=(int)Math.Ceiling(content.ActualWidth),height=(int)Math.Ceiling(content.ActualHeight);
            Check(width>250 && height>120,"WPF visual measured "+name);
            var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
            var drawing=new DrawingVisual();
            using(var dc=drawing.RenderOpen()){
                var area=new Rect(0,0,width,height);
                dc.DrawRectangle(ThemeManager.Surface,null,area);dc.DrawRectangle(new VisualBrush(content),null,area);
            }
            bitmap.Render(drawing);
            using(var file=File.Create(Path.Combine(folder,name+".png"))){
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(file);
            }
        }
        static TextProviderSettings Provider(string brand,string name,string model,string protocol="openai")
        {
            var p=new TextProviderSettings{BrandId=brand,Name=name,Connection=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model=model,Protocol=protocol}};
            p.Models.Add(model);p.Normalize();return p;
        }
        static void InspectEditor(SettingsPage page,Window host,int index,string role,string prefix,string slug)
        {
            page.SelectAiSection(index);host.UpdateLayout();Pump();
            var editor=All<TextProviderEditor>(page).First();
            var providers=Find<ListBox>(editor,role+"ProviderList");
            var models=Find<ListBox>(editor,role+"ProviderModels");
            Check(models.IsVisible && providers.TranslatePoint(new Point(),editor).X>models.TranslatePoint(new Point(),editor).X,"model and provider columns "+slug);
            Capture(host,slug);
            var pick=providers.Items.OfType<ListBoxItem>().Where(i=>i.Tag is TextProviderSettings).ToArray();
            string active=editor.SelectedProviderId;
            if(index==2){
                Check(editor.Read().Protocol=="system-speech" && !All<CheckBox>(editor).Any(box=>box.Name=="UseCloudVoice"),"legacy local speech uses a selectable system provider");
                var systemRow=pick.Single(i=>((TextProviderSettings)i.Tag).Connection.Protocol=="system-speech");
                systemRow.IsSelected=true;host.UpdateLayout();
            }
            if(index==0){
                pick[1].IsSelected=true;host.UpdateLayout();Check(editor.SelectedProviderId==active && !All<ConnectionSettingsPanel>(page).Single().HasUnsavedChanges,"browsing preserves applied provider and clean save state");
                providers.Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings).IsSelected=true;host.UpdateLayout();
            }
            var focused=providers.Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings && ((TextProviderSettings)i.Tag).Id==editor.SelectedProviderId);
            DuringModal(delegate(Window modal){
                var name=Find<TextBox>(modal,prefix+"ConnectionName");
                string original=name.Text;name.Text="cancelled";
                if(index!=2){
                    var toggle=Find<CheckBox>(modal,prefix+"Proxy");toggle.IsChecked=true;modal.UpdateLayout();
                    Check(Find<TextBox>(modal,prefix+"ProxyAddress").Text.Contains("7890"),"proxy default "+slug);
                }
                if(index==0){
                    var protocol=Find<ComboBox>(modal,prefix+"Protocol");
                    Check(protocol.Items.OfType<ComboBoxItem>().Any(item=>(string)item.Tag=="openai")&&protocol.Items.OfType<ComboBoxItem>().Any(item=>(string)item.Tag=="anthropic"),"custom protocol choices");
                    Capture(modal,"connection");
                }
                modal.DialogResult=false;
            });Click(focused,"Edit"+role+"Provider");
            Check(editor.ReadProviders().All(p=>p.Name!="cancelled"),"connection cancel "+slug);
            DuringModal(delegate(Window modal){
                if(index==0){Check(Find<ComboBox>(modal,"TextModelAudioSupport").IsVisible,"audio capability control");Capture(modal,"model-text");}
                else if(index==2||index==3){
                    var field=Find<ComboBox>(modal,role+"ModelVoice");field.Text="fixture-voice";Capture(modal,"model-"+slug);
                    Click(modal,"Add"+role+"Model");return;
                }else Capture(modal,"model-"+slug);
                modal.DialogResult=false;
            });Click(editor,"EditConfiguredModel");
            if(index==2||index==3)Check(editor.ReadProviders().Any(p=>p.ModelVoices.Values.Contains("fixture-voice")),"per-model voice persisted "+slug);
            if(index==0){
                host.Width=870;host.UpdateLayout();Pump();
                Check(providers.TranslatePoint(new Point(),editor).Y<models.TranslatePoint(new Point(),editor).Y && editor.ActualWidth<620,"narrow window stacks providers before models");
                Check(editor.SelectedProviderId==active,"resize preserves selected model provider");Capture(host,"chat-narrow");
                host.Width=1256;host.UpdateLayout();Pump();
                DuringModal(delegate(Window confirm){Capture(confirm,"remove-model");confirm.DialogResult=false;});Click(editor,"RemoveConfiguredModel");
                DuringModal(delegate(Window confirm){Capture(confirm,"remove-provider");confirm.DialogResult=false;});Click(editor,"RemoveTextProvider");
                foreach(var row in providers.Items.OfType<ListBoxItem>().Where(i=>i.Tag is TextProviderSettings&&((TextProviderSettings)i.Tag).Connection.Protocol.EndsWith("-cli")).ToArray()){
                    DuringModal(delegate(Window modal){Capture(modal,"subscription-cli");modal.DialogResult=false;});Click(row,"EditTextProvider");
                }
                DuringModal(delegate(Window picker){
                    DuringModal(delegate(Window auth){Capture(auth,"subscription-codex");auth.DialogResult=false;});Click(picker,"ChooseProvider_codex");
                });Click(editor,"AddTextProvider");
                DuringModal(delegate(Window picker){Capture(picker,"provider-picker");picker.DialogResult=false;});
                Click(editor,"AddTextProvider");
                DuringModal(delegate(Window picker){
                    DuringModal(delegate(Window fields){
                        Find<TextBox>(fields,"TextServiceUrl").Text="https://example.invalid/v1";
                        Find<ComboBox>(fields,"TextServiceProtocol").SelectedValue="anthropic";
                        Capture(fields,"add-custom");Click(fields,"TextServiceConfirmConnection");
                    });
                    Click(picker,"ChooseProvider_custom");
                });Click(editor,"AddTextProvider");
                DuringModal(delegate(Window picker){
                    DuringModal(delegate(Window fields){
                        Check(Find<TextBox>(fields,"TextServiceConnectionName").Text.EndsWith("_2"),"second OpenAI name suggested with suffix");
                        Capture(fields,"duplicate-provider");Click(fields,"TextServiceConfirmConnection");
                    });Click(picker,"ChooseProvider_openai");
                });Click(editor,"AddTextProvider");
                Check(editor.ReadProviders().Any(p=>p.Connection.Protocol=="anthropic"&&p.Connection.BaseUrl=="https://example.invalid/v1"),"custom protocol stored on initial add");
            }
        }
        static void VerifyDefaultSystemVoice()
        {
            string root=Path.Combine(folder,"default-speech-"+Guid.NewGuid().ToString("N"));
            var store=new SettingsStore(Path.Combine(root,"settings.json"));
            var settings=store.Load();
            settings.AutoUpdate=false;settings.GreetingEnabled=false;
            foreach(string key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
            var pet=new PetWindow(null,settings,store,null);
            var host=new SettingsWindow(pet){Width=1120,Height=840,ShowInTaskbar=false};
            try{
                host.Show();host.SelectAiSection(2);Pump();
                var page=host.Page;
                var editor=All<TextProviderEditor>(page).Single();
                var providers=Find<ListBox>(editor,"SpeechProviderList");
                var item=(ListBoxItem)providers.SelectedItem;
                var selected=(TextProviderSettings)item.Tag;
                var model=Find<TextBlock>(editor,"SpeechAppliedModel");
                Check(selected.Id==settings.AudioProviders["speech"].ActiveProviderId && editor.UsesSystemSpeech &&
                    model.Text==TextResources.Get("modelSettings.systemDefaultVoice") &&
                    All<TextBlock>(item).Any(label=>label.Text==TextResources.Get("modelSettings.systemVoice")),
                    "fresh Windows settings visibly apply the system default voice");
                var panel=All<ConnectionSettingsPanel>(page).Single();
                string error;
                Check(!panel.HasUnsavedChanges && panel.ValidateGuideSection(2,out error),"the default system voice has no unsaved changes and requires no cloud key");
            }finally{host.Close();pet.Close();}
        }
        static void VerifySystemVoiceAtProviderLimit()
        {
            var cfg=new PetSettings{UseCloudVoice=false};var services=new List<TextProviderSettings>();
            for(int i=0;i<32;i++)services.Add(Provider("openai","Voice "+i,"voice-"+i));
            cfg.ApplyProviders("speech",services,services[0].Id,services[0].Connection.Copy());
            var store=new SettingsStore(Path.Combine(folder,"provider-limit","settings.json"));store.Save(cfg);
            var pet=new PetWindow(null,store.Load(),store,null);var panel=new ConnectionSettingsPanel(pet,2);
            try{
                Check(panel.Save(),"system speech migration at the 32-provider limit saves");
                var reload=store.Load();var editor=new TextProviderEditor(reload,"speech");var all=editor.ReadProviders();
                Check(!reload.UseCloudVoice && editor.Read().Protocol=="system-speech" && all.Count(p=>p.Connection.Protocol=="system-speech")==1 &&
                    services.All(old=>all.Any(current=>current.Id==old.Id)) && all.Count==33,"32 existing user providers and the active built-in system voice survive reopen");
            }finally{panel.DisposeImageGeneration();pet.Close();}
        }
        static void VerifySubscriptionDoesNotConfigureModels()
        {
            var codex=Provider("codex","Codex","chat-only","codex-oauth");
            codex.Connection.AccountProviderId=codex.Id;
            codex.ModelDisplayNames["chat-only"]="Chat model";
            codex.ModelContextWindows["chat-only"]=42000;
            var gemini=Provider("gemini","Gemini Live","gemini-live-fixture","gemini-live");
            gemini.Connection.BaseUrl="wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
            var settings=new PetSettings{AutoUpdate=false,GreetingEnabled=false,UseCloudVoice=true};
            settings.ApplyProviders("text",new List<TextProviderSettings>{codex},codex.Id,codex.Connection.Copy());
            settings.ApplyProviders("live",new List<TextProviderSettings>{gemini},gemini.Id,gemini.Connection.Copy());
            foreach(var kind in new[]{"asr","speech","live"}){
                var editor=new TextProviderEditor(settings,kind);
                string active=editor.SelectedProviderId;
                editor.SyncSharedAccount(codex,false);
                var visible=editor.ReadProviders().Single(item=>item.Id==codex.Id);
                Check(visible.Models.Count==0 && visible.ModelDisplayNames.Count==0 &&
                    visible.ModelContextWindows.Count==0 && visible.Connection.Model=="",
                    "a shared Codex account has no copied chat models in "+kind);
                Check(editor.SelectedProviderId==active && !editor.HasDraftChanges(),
                    "showing a shared account keeps the existing selection and leaves "+kind+" clean");
            }
            const string harness=DeepSeekHarnessAuth.Protocol;
            var preset=AuthorizationAccounts.DefaultProvider(harness);
            var account=new AuthorizationAccount{ProviderId=preset.Id,Id="manual-subscription-fixture",SignedIn=true,PlanAllowed=true};
            var store=new SettingsStore(Path.Combine(folder,"subscription-models-"+Guid.NewGuid().ToString("N"),"settings.json"));
            store.Save(settings);
            var pet=new PetWindow(null,store.Load(),store,null);
            var panel=new ConnectionSettingsPanel(pet,4);
            try{
                var rowNames=new[]{"TextProviderList","AsrProviderList","SpeechProviderList","LiveProviderList","ImageProviderPicker"};
                for(int index=0;index<rowNames.Length;index++)panel.ShowSection(index);
                Action authorize=()=>{
                    var operation=ConnectionSettingsPanel.BindAuthorizedSubscriptionAsync(pet,panel,harness,account);
                    Check(WaitForSave(Complete(operation)),"subscription binding completes");
                    panel.RefreshTextProviders();
                };
                authorize();
                authorize();
                var saved=store.Load();
                var bound=saved.TextProviders.Single(item=>item.Connection.Protocol==harness);
                Check(AuthorizationAccounts.IsBound(bound,account) && bound.Models.Count==0 && bound.Connection.Model=="",
                    "authorization creates one reusable provider row with credentials and no models");
                Check(saved.ActiveTextProviderId==codex.Id && saved.Text.Model=="chat-only" &&
                    saved.AudioProviders["live"].ActiveProviderId==gemini.Id && saved.Live.Model=="gemini-live-fixture" &&
                    saved.ImageProviders.Count==0 && String.IsNullOrEmpty(saved.ActiveImageProviderId),
                    "authorization preserves active models and leaves the image catalog empty");
                for(int index=0;index<rowNames.Length;index++){
                    panel.ShowSection(index);panel.Measure(new Size(900,700));panel.Arrange(new Rect(0,0,900,700));
                    var row=Find<ListBox>(panel,rowNames[index]).Items.OfType<ListBoxItem>()
                        .Single(item=>item.Tag is TextProviderSettings && ((TextProviderSettings)item.Tag).Id==bound.Id);
                    var provider=(TextProviderSettings)row.Tag;
                    Check(AuthorizationAccounts.IsBound(provider,account) && provider.Models.Count==0 && provider.Connection.Model=="",
                        "the open "+rowNames[index]+" shows the authorized account with no models");
                    Check(!row.IsSelected,"authorization does not switch the browsed provider in "+rowNames[index]);
                }
                Check(!panel.HasUnsavedChanges,"authorizing a provider does not create unsaved model changes");
            }finally{panel.DisposeImageGeneration();pet.Close();}
        }
        static void VerifySubscriptionWithNoActiveModel()
        {
            var settings=new PetSettings{AutoUpdate=false,GreetingEnabled=false};
            settings.EnsureTextProviders();
            string previous=settings.ActiveTextProviderId;
            var codex=AuthorizationAccounts.DefaultProvider("codex-oauth");
            var account=new AuthorizationAccount{ProviderId=codex.Id,Id="first-codex-fixture",SignedIn=true,PlanAllowed=true};
            var store=new SettingsStore(Path.Combine(folder,"first-subscription-"+Guid.NewGuid().ToString("N"),"settings.json"));
            store.Save(settings);
            var pet=new PetWindow(null,store.Load(),store,null);
            var panel=new ConnectionSettingsPanel(pet,0);
            try{
                var operation=ConnectionSettingsPanel.BindAuthorizedSubscriptionAsync(pet,panel,codex.Connection.Protocol,account,codex);
                Check(WaitForSave(Complete(operation)),"the first subscription account is saved");
                panel.RefreshTextProviders();
                Check(pet.Settings.ActiveTextProviderId==previous && !panel.HasUnsavedChanges,
                    "the first subscription keeps the blank chat selection");
                var saved=store.Load();
                Check(saved.ActiveTextProviderId==previous && saved.Text.Model=="" &&
                    saved.TextProviders.Single(item=>item.Id==codex.Id).Models.Count==0,
                    "reloading preserves a blank active model and the new subscription provider");
            }finally{panel.DisposeImageGeneration();pet.Close();}
        }
        static async Task<bool> Complete(Task operation)
        {await operation;return true;}
        static void VerifySharedAccountsOnReopen()
        {
            var canonical=Provider("grok","Grok Build","grok-chat","grok-cli");canonical.Connection.AccountProviderId=canonical.Id;
            var settings=new PetSettings{UseCloudVoice=true};settings.ApplyProviders("text",new List<TextProviderSettings>{canonical},canonical.Id,canonical.Connection.Copy());
            var speech=canonical.Copy();speech.Connection.Model="speech-fixture";speech.Models.Add(speech.Connection.Model);speech.ModelVoices[speech.Connection.Model]="warm";
            settings.ApplyProviders("speech",new List<TextProviderSettings>{speech},speech.Id,speech.Connection.Copy());
            var image=ImageServicePresets.All.First(p=>p.Id=="openai").CreateProvider();image.Connection.AccountProviderId=canonical.Id;image.Connection.Model="image-fixture";
            settings.ImageProviders=new List<ImageGenerationProvider>{image};settings.ActiveImageProviderId=image.Id;
            var store=new SettingsStore(Path.Combine(folder,"shared-fixture","settings.json"));store.Save(settings);
            var pet=new PetWindow(null,settings,store,null);var shell=new Window{Width=900,Height=700};
            try{
                var panel=new ConnectionSettingsPanel(pet,2);shell.Content=panel;shell.Show();shell.UpdateLayout();
                DuringModal(delegate(Window modal){
                    Find<TextBox>(modal,"SpeechConnectionName").Text="Renamed Grok";
                    Find<CheckBox>(modal,"SpeechProxy").IsChecked=true;Find<TextBox>(modal,"SpeechProxyAddress").Text="127.0.0.1:17890";Click(modal,"SpeechConfirmConnection");
                });Click(panel,"EditSpeechProvider");
                Check(panel.Save(),"speech-only commit saves canonical account changes");
                var edited=store.Load();
                Check(edited.TextProviders.Single(p=>p.Id==canonical.Id).Name=="Renamed Grok"&&edited.Text.ProxyAddress=="127.0.0.1:17890","unopened chat account and active snapshot inherit edited proxy");
                Check(edited.ImageProviders.Single(p=>p.Id==image.Id).Connection.ProxyAddress=="127.0.0.1:17890"&&edited.ModelVoice("speech")=="warm","unopened image inherits authentication and speech model voice survives");
                panel.DisposeImageGeneration();panel=new ConnectionSettingsPanel(pet,0);shell.Content=panel;shell.UpdateLayout();
                DuringModal(delegate(Window modal){modal.DialogResult=true;});Click(panel,"RemoveTextProvider");Check(panel.Save(),"reopened text-only panel removes shared account");
                var removed=store.Load();
                Check(!removed.AudioProviders["speech"].Providers.Any(p=>p.Connection.AccountProviderId==canonical.Id)&&removed.Speech.Protocol!="grok-cli","unopened speech capability removes shared account and active snapshot");
                Check(!removed.ImageProviders.Any(p=>p.Connection.AccountProviderId==canonical.Id)&&removed.ActiveImageProviderId!=image.Id,"unopened image capability removes account and active ID");
                panel.DisposeImageGeneration();
            }finally{shell.Close();pet.Close();}
        }
        static void SubscriptionDialogs()
        {
            using(var shell=new SubscriptionDialogHost()){
                foreach(string theme in new[]{"light","dark"}){
                    ThemeManager.Apply(theme);
                    foreach(var preset in ServicePresets.Subscriptions().Where(s=>SubscriptionCli.IsCli(s.Protocol))){
                        var provider=Provider(preset.BrandId,preset.Name+"_2","",preset.Protocol);
                        provider.Connection.AccountProviderId=provider.Id;
                        DuringModal(delegate(Window modal){
                            Check(modal.Title==preset.Name && Find<TextBlock>(modal,"CliSubscriptionTitle").Text.Contains(preset.Name),"CLI brand title "+preset.Name);
                            Check(Find<TextBlock>(modal,"CliSubscriptionHelp").IsVisible && !String.IsNullOrWhiteSpace(Find<TextBlock>(modal,"CliCliStatus").Text),"CLI connection guidance and runtime status");
                            Check(Find<TextBox>(modal,"CliConnectionName").Text==provider.Name,"independent editable connection name");
                            Check(Find<Button>(modal,"CliLogin").IsVisible && Find<Button>(modal,"CliTestConnection").IsVisible && Find<Button>(modal,"CliCliModels").IsVisible,"CLI login discovery and inference actions");
                            Capture(modal,"subscription-"+preset.Id+"-"+theme);
                            modal.Width=360;modal.UpdateLayout();Pump();
                            var proxy=Find<CheckBox>(modal,"CliProxy");proxy.IsChecked=true;
                            var address=Find<TextBox>(modal,"CliProxyAddress");Check(address.IsVisible,"CLI conditional proxy field");
                            address.Text="127.0.0.1:17890";
                            Check(Find<Button>(modal,"CliConfirmConnection").IsVisible && Find<Button>(modal,"CliLogin").ActualWidth<200,"narrow dialog retains compact actions");
                            Capture(modal,"subscription-"+preset.Id+"-"+theme+"-narrow");
                            Click(modal,"CliConfirmConnection");
                        });
                        bool saved=TextProviderEditor.EditProviderConnection(shell.Window,provider,"text","Cli",new[]{provider});
                        if(modalError!=null)throw modalError;
                        Check(saved && provider.Connection.UseProxy && provider.Connection.ProxyAddress=="127.0.0.1:17890","CLI edits saved "+preset.Name);
                    }
                }
            }
        }
        static void VerifySubscriptionBinding()
        {
            var provider=Provider("copilot","Copilot","gpt-4.1","copilot-cli");
            var sibling=Provider("copilot","Second Copilot","gpt-4.1","copilot-cli");
            var linked=Provider("copilot","Linked Copilot","gpt-4.1","copilot-cli");
            var unchanged=Provider("openai","OpenAI","gpt-4.1");
            var settings=new PetSettings();
            settings.ApplyProviders("text",new List<TextProviderSettings>{provider,sibling,linked,unchanged},provider.Id,provider.Connection.Copy());
            var account=new AuthorizationAccount{Id="fixture",ProviderId="owner",SignedIn=true};
            var explicitAccount=new AuthorizationAccount{Id="fixture",ProviderId="other-owner",SignedIn=true};
            AuthorizationAccounts.Bind(sibling,explicitAccount);
            var store=new SettingsStore(Path.Combine(folder,"subscription-binding","settings.json"));
            store.Save(settings);
            var pet=new PetWindow(null,settings,store,null);
            using(var shell=new SubscriptionDialogHost()){
                try{
                    var editor=new TextProviderEditor(settings);
                    shell.Window.Content=editor;shell.Window.UpdateLayout();
                    var draft=Find<ListBox>(editor,"TextProviderList").Items.OfType<ListBoxItem>()
                        .Select(row=>row.Tag as TextProviderSettings).Single(item=>item!=null && item.Id==provider.Id);
                    draft.Models.Add("unsaved-model");
                    Action<System.Threading.Tasks.Task> wait=operation=>{
                        var deadline=DateTime.UtcNow.AddSeconds(15);
                        while(!operation.IsCompleted){
                            if(DateTime.UtcNow>deadline)throw new TimeoutException("Subscription binding persistence");
                            Pump();System.Threading.Thread.Sleep(1);
                        }
                        operation.GetAwaiter().GetResult();
                    };
                    wait(ConnectionSettingsPanel.PersistSubscriptionBindingAsync(pet,editor,"copilot-cli",account));
                    var saved=store.Load();
                    Check(saved.Text.OAuthRegistrationId==account.Id && saved.Text.AuthorizationProviderId==account.ProviderId,
                        "first subscription account persists into the active Windows model snapshot");
                    Check(AuthorizationAccounts.IsBound(saved.TextProviders.Single(item=>item.Id==sibling.Id),explicitAccount) &&
                        String.IsNullOrEmpty(saved.TextProviders.Single(item=>item.Id==unchanged.Id).Connection.OAuthRegistrationId),
                        "Windows keeps explicit account bindings and leaves other protocols alone");
                    editor.RefreshSaved(pet.Settings);
                    var refreshed=editor.ReadProviders().Single(item=>item.Id==provider.Id);
                    Check(refreshed.Connection.OAuthRegistrationId==account.Id && refreshed.Models.Contains("unsaved-model"),
                        "open Windows model draft gets the shared binding and retains unsaved model edits");
                    wait(ConnectionSettingsPanel.PersistSubscriptionBindingAsync(pet,editor,"copilot-cli",account,remove:true));
                    wait(ConnectionSettingsPanel.PersistSubscriptionBindingAsync(pet,editor,"copilot-cli",explicitAccount));
                    var cleared=store.Load();
                    Check(cleared.Text.SubscriptionAccountDisconnected && String.IsNullOrEmpty(cleared.Text.OAuthRegistrationId) &&
                        cleared.TextProviders.Single(item=>item.Id==linked.Id).Connection.SubscriptionAccountDisconnected &&
                        AuthorizationAccounts.IsBound(cleared.TextProviders.Single(item=>item.Id==sibling.Id),explicitAccount),
                        "removing a Windows account clears its exact bindings without switching to the remaining account");
                    editor.RefreshSaved(pet.Settings);
                    refreshed=editor.ReadProviders().Single(item=>item.Id==provider.Id);
                    Check(refreshed.Connection.SubscriptionAccountDisconnected && refreshed.Models.Contains("unsaved-model"),
                        "open Windows model draft clears the deleted account and retains unsaved models");
                    wait(ConnectionSettingsPanel.BindAuthorizedSubscriptionAsync(pet,editor,"copilot-cli",account));
                    Check(AuthorizationAccounts.IsBound(store.Load().TextProviders.Single(item=>item.Id==provider.Id),account),
                        "an explicit authorization after disconnect binds Windows models again");
                }finally{pet.Close();}
            }
        }
        static void VerifySubscriptionRemoval()
        {
            const string protocol="copilot-cli";
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rm-"+Guid.NewGuid().ToString("N").Substring(0,8));
            var accountField=typeof(AuthorizationAccounts).GetField("Default",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic);
            var original=AuthorizationAccounts.Default;
            var revocation=new RejectedHarnessLogout();
            var harnessAuth=new DeepSeekHarnessAuth(_=>new HttpClient(revocation,false),()=>"fixture-device");
            var isolated=new AuthorizationAccounts(Path.Combine(root,"accounts"),harnessAuth);
            accountField.SetValue(null,isolated);
            try{
                AuthorizationAccounts.Save(new AuthorizationLocalRecord{Protocol=protocol,Id="bound",Label="Bound fixture account",AccessToken="fixture"});
                AuthorizationAccounts.Save(new AuthorizationLocalRecord{Protocol=protocol,Id="other",Label="Other fixture account",AccessToken="fixture"});
                var provider=Provider("copilot","GitHub Copilot","gpt-4.1",protocol);
                var account=isolated.Accounts(provider).Single(entry=>entry.Id=="bound");
                AuthorizationAccounts.Bind(provider,account);
                var shared=Provider("copilot","Shared Copilot","gpt-4.1",protocol);
                AuthorizationAccounts.Bind(shared,account);
                WithSubscriptionPanel(Path.Combine(root,"shared.json"),new[]{provider,shared},(panel,store)=>{
                    var first=Find<ListBox>(panel,"TextProviderList").Items.OfType<ListBoxItem>().Single(item=>item.Tag is TextProviderSettings && ((TextProviderSettings)item.Tag).Id==provider.Id);
                    DuringModal(dialog=>dialog.DialogResult=true);
                    Click(first,"RemoveTextProvider");
                    Check(WaitForSave(panel.SaveAsync()),"save deletion of one of two bindings to a subscription login");
                    Check(isolated.Accounts(provider).Any(entry=>entry.Id=="bound") && AuthorizationAccounts.IsBound(store.Load().TextProviders.Single(),account),
                        "deleting one provider keeps its login and the sibling provider binding");
                });
                WithSubscriptionPanel(Path.Combine(root,"settings.json"),new[]{provider},(panel,store)=>{
                    DuringModal(dialog=>{Check(All<TextBlock>(dialog).Any(label=>label.Text.Contains(account.Label)),"provider removal disclosure names the specific login");dialog.DialogResult=false;});
                    Click(panel,"RemoveTextProvider");
                    Check(!panel.HasUnsavedChanges && isolated.Accounts(provider).Any(entry=>entry.Id=="bound"),"cancelling provider removal preserves both configurations");
                    DuringModal(dialog=>dialog.DialogResult=true);
                    Click(panel,"RemoveTextProvider");
                    Click(panel,"UndoConnections");Pump();
                    Check(!panel.HasUnsavedChanges && isolated.Accounts(provider).Any(entry=>entry.Id=="bound"),"undo discards the staged provider and login removal");
                    DuringModal(dialog=>dialog.DialogResult=true);
                    Click(panel,"RemoveTextProvider");
                    Check(isolated.Accounts(provider).Any(entry=>entry.Id=="bound"),"staging provider removal leaves the login until Save and Activate");
                    store.BeforeExactSave=()=>{throw new IOException("fixture settings write failure");};
                    try{
                        Check(!WaitForSave(panel.SaveAsync()) && isolated.Accounts(provider).Any(entry=>entry.Id=="bound"),"a failed settings save leaves the bound login intact");
                    }finally{store.BeforeExactSave=null;}
                    Check(WaitForSave(panel.SaveAsync()),"save deletion of the subscription provider");
                    Check(!store.Load().TextProviders.Any(item=>item.Id==provider.Id),"save removes the configured subscription provider");
                    Check(isolated.Accounts(provider).Select(entry=>entry.Id).SequenceEqual(new[]{"other"}),"saved subscription provider deletion removes only its bound login from Authorization Center");
                });

                const string harness=DeepSeekHarnessAuth.Protocol;
                var deepSeek=Provider("deepseek","DeepSeek Harness","deepseek-flash",harness);
                deepSeek.Models.Add("deepseek-pro");
                AuthorizationAccounts.Save(new AuthorizationLocalRecord{Protocol=harness,Id=account.Id,Label="Harness fixture account",AccessToken="fixture-harness-grant"});
                var deepSeekAccount=isolated.Accounts(deepSeek).Single();
                AuthorizationAccounts.Bind(deepSeek,deepSeekAccount);
                var sharedText=deepSeek.Copy();sharedText.Models.Remove("deepseek-pro");
                WithSubscriptionPanel(Path.Combine(root,"media.json"),new[]{sharedText},(panel,store)=>{
                    DuringModal(dialog=>dialog.DialogResult=true);
                    Click(panel,"RemoveConfiguredModel");
                    Check(panel.Save(),"save removal of the last text model with a shared speech model");
                    var saved=store.Load();
                    Check(saved.TextProviders.Single().Models.Count==0 && AuthorizationAccounts.IsBound(saved.AudioProviders["speech"].Providers.Single(),deepSeekAccount) &&
                        isolated.Accounts(deepSeek).Length==1 && revocation.Requests==0,"deleting the last text model preserves a login shared by a speech model");
                },settings=>{
                    var speech=Provider("deepseek","Speech fixture","speech-model",harness);
                    speech.Connection.AccountProviderId=sharedText.Id;
                    AuthorizationAccounts.Bind(speech,deepSeekAccount);
                    settings.ApplyProviders("speech",new List<TextProviderSettings>{speech},speech.Id,speech.Connection.Copy());
                });
                WithSubscriptionPanel(Path.Combine(root,"harness.json"),new[]{deepSeek},(panel,store)=>{
                    DuringModal(dialog=>{Check(All<TextBlock>(dialog).All(label=>!label.Text.Contains(deepSeekAccount.Label)),"removing one of multiple models has a model-only confirmation");dialog.DialogResult=true;});
                    Click(Find<ListBox>(panel,"TextProviderModels").Items.OfType<ListBoxItem>().Single(item=>(string)item.Tag=="deepseek-pro"),"RemoveConfiguredModel");
                    Check(WaitForSave(panel.SaveAsync()) && AuthorizationAccounts.IsBound(store.Load().TextProviders.Single(),deepSeekAccount) && revocation.Requests==0,
                        "deleting a model preserves the login while another configured model remains");
                    DuringModal(dialog=>{Check(All<TextBlock>(dialog).Any(label=>label.Text.Contains(deepSeekAccount.Label)),"last-model removal disclosure names the specific login");dialog.DialogResult=true;});
                    Click(panel,"RemoveConfiguredModel");
                    string credentialFile=Directory.GetFiles(Path.Combine(root,"accounts",harness),"*.bin").Single();
                    using(File.Open(credentialFile,FileMode.Open,FileAccess.Read,FileShare.Read)){
                        Check(!WaitForSave(panel.SaveAsync()) && panel.HasUnsavedChanges && isolated.Accounts(deepSeek).Length==1 && revocation.Requests==0,
                            "a locked credential reports local failure and keeps cleanup pending without revoking remotely");
                        Check(store.Load().TextProviders.Single().Models.Count==0 && Find<TextBlock>(panel,"ConnectionNotice").Text.Contains(deepSeekAccount.Label),
                            "a local failure still reports the saved model deletion and affected login");
                    }
                    Check(WaitForSave(panel.SaveAsync()) && !panel.HasUnsavedChanges && isolated.Accounts(deepSeek).Length==0 && revocation.Requests==1,
                        "retry clears the local DeepSeek login and performs one simulated remote logout");
                    var lastSaved=store.Load();
                    Check(lastSaved.TextProviders.Single().Connection.SubscriptionAccountDisconnected && lastSaved.Text.SubscriptionAccountDisconnected &&
                        Find<TextBlock>(panel,"ConnectionNotice").Text==AuthorizationAccounts.LocalDisconnectNotice(harness),
                        "unconfirmed remote revocation preserves the disconnected settings and shows the DeepSeek notice");
                    Check(isolated.Accounts(provider).Select(entry=>entry.Id).SequenceEqual(new[]{"other"}),"DeepSeek cleanup keeps unrelated Copilot login records");
                });
            }finally{accountField.SetValue(null,original);}
        }
        sealed class RejectedHarnessLogout:HttpMessageHandler
        {
            internal int Requests;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
            {
                if(request.Method==HttpMethod.Post && request.RequestUri.AbsolutePath=="/auth-api/v0/users/logout")Requests++;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
            }
        }
        static void WithSubscriptionPanel(string path,TextProviderSettings[] providers,Action<ConnectionSettingsPanel,SettingsStore> run,Action<PetSettings> configure=null)
        {
            var settings=new PetSettings{AgentEnabled=false,ReadReplies=false,AutoUpdate=false,SaveChatHistory=false};
            var snapshot=providers.Select(provider=>{
                var copy=provider.Copy();copy.Connection.AccountProviderId=copy.Id;return copy;
            }).ToList();
            settings.ApplyProviders("text",snapshot,snapshot[0].Id,snapshot[0].Connection.Copy());
            if(configure!=null)configure(settings);
            var store=new SettingsStore(path);
            store.Save(settings);
            var pet=new PetWindow(null,settings,store,null);
            using(var shell=new SubscriptionDialogHost()){
                try{
                    var panel=new ConnectionSettingsPanel(pet);
                    shell.Window.Content=panel;shell.Window.UpdateLayout();Pump();
                    run(panel,store);
                }finally{pet.Close();}
            }
        }
        static bool WaitForSave(Task<bool> operation)
        {
            var deadline=DateTime.UtcNow.AddSeconds(15);
            while(!operation.IsCompleted){
                if(DateTime.UtcNow>deadline)throw new TimeoutException("Subscription removal persistence");
                Pump();System.Threading.Thread.Sleep(1);
            }
            return operation.GetAwaiter().GetResult();
        }
        sealed class SubscriptionDialogHost:IDisposable
        {
            internal readonly Window Window=new Window{Width=600,Height=560,ShowInTaskbar=false};
            internal SubscriptionDialogHost(){Window.Show();Pump();}
            public void Dispose(){Window.Close();}
        }
        [STAThread]public static int Main(string[] args)
        {
            folder=args.FirstOrDefault(a=>!a.StartsWith("--"))??Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"capability-screenshots");
            Directory.CreateDirectory(folder);TextResources.ConfigureStartupLanguage("zh_CN");
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            Window host=null;PetWindow pet=null;
            try{
                if(args.Contains("--subscription-models")){VerifySubscriptionDoesNotConfigureModels();VerifySubscriptionWithNoActiveModel();Console.WriteLine("Subscription models: "+checks+" passed");return 0;}
                if(args.Contains("--subscription-bindings")){VerifySubscriptionBinding();Console.WriteLine("Subscription bindings: "+checks+" passed");return 0;}
                if(args.Contains("--subscription-removal")){VerifySubscriptionRemoval();Console.WriteLine("Subscription removal: "+checks+" passed");return 0;}
                if(args.Contains("--cli-dialogs")){SubscriptionDialogs();Console.WriteLine("CLI dialogs: "+checks+" passed");return 0;}
                if(args.Contains("--default-speech")){VerifyDefaultSystemVoice();VerifySystemVoiceAtProviderLimit();Console.WriteLine("Default system speech: "+checks+" passed");return 0;}
                VerifySubscriptionDoesNotConfigureModels();
                VerifySubscriptionWithNoActiveModel();
                var settings=new PetSettings{UseCloudVoice=false,HideOnFullscreen=false,Wander=false,SaveChatHistory=false};
                var chat=Provider("openai","OpenAI","gpt-4.1");chat.Models.Add("gpt-4.1-mini");chat.Models.Add("gpt-4.1-nano");chat.ModelContextWindows["gpt-4.1"]=1047576;
                var deep=Provider("deepseek","DeepSeek","deepseek-chat");
                var sub=Provider("copilot","GitHub Copilot","gpt-4.1","copilot-cli");sub.Connection.AccountProviderId=sub.Id;
                settings.ApplyProviders("text",new List<TextProviderSettings>{chat,deep,sub},chat.Id,chat.Connection.Copy());
                foreach(var kind in new[]{"asr","speech","live"}){
                    var p=kind=="live"?Provider("gemini","Gemini Live","gemini-3.8-live","gemini-live"):Provider("openai","OpenAI",kind=="asr"?"whisper-1":"tts-1");
                    if(kind=="live")p.Connection.BaseUrl="wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";
                    settings.ApplyProviders(kind,new List<TextProviderSettings>{p},p.Id,p.Connection.Copy());
                }
                var perCapability=sub.Copy();perCapability.Connection.Model="capability-model";perCapability.Models.Add("capability-model");
                perCapability.Connection.StreamReplies=false;perCapability.Connection.ContextWindowTokens=4096;
                var isolated=new PetSettings{UseCloudVoice=true};isolated.ApplyProviders("speech",new List<TextProviderSettings>{perCapability},perCapability.Id,perCapability.Connection.Copy());
                var isolatedEditor=new TextProviderEditor(isolated,"speech");var updated=sub.Copy();updated.Name="Renamed subscription";updated.Connection.UseProxy=true;
                isolatedEditor.SyncSharedAccount(updated,false);var retained=isolatedEditor.ReadProviders().Single();
                Check(retained.Connection.Model=="capability-model"&&!retained.Connection.StreamReplies&&retained.Connection.UseProxy&&retained.Name==updated.Name,"shared authentication preserves capability model and streaming");
                var image=ImageServicePresets.All.First(p=>p.Id=="openai").CreateProvider();settings.ImageProviders=new List<ImageGenerationProvider>{image};settings.ActiveImageProviderId=image.Id;
                var store=new SettingsStore(Path.Combine(folder,"fixture-data","settings.json"));store.Save(settings);
                ThemeManager.Apply("light");pet=new PetWindow(null,settings,store,null);pet.ShowChat();Pump();host=app.Windows.OfType<ChatWindow>().Single();host.Width=1256;host.Height=872;pet.ShowSettings();Pump();host.UpdateLayout();var page=All<SettingsPage>(host).Single();
                InspectEditor(page,host,0,"Text","TextService","chat");
                InspectEditor(page,host,1,"Asr","Transcription","asr");
                InspectEditor(page,host,2,"Speech","Speech","speech");
                InspectEditor(page,host,3,"Live","LiveService","live");
                page.SelectAiSection(4);host.UpdateLayout();Pump();Capture(host,"image");
                DuringModal(delegate(Window dialog){Capture(dialog,"model-image");dialog.Close();});Click(page,"EditImageModel");
                var panel=All<ConnectionSettingsPanel>(page).Single();
                Check(panel.Save(),"atomic panel save");Check(!panel.HasUnsavedChanges,"committed drafts become clean across all five tabs");
                Check(!pet.Settings.UseCloudVoice&&SpeechOutput.ConfiguredSystemVoice(pet.Settings)=="fixture-voice","saved system voice routes to the native voice synthesizer");
                Check(pet.Settings.TextProviders.Any(p=>p.Connection.Protocol=="anthropic"&&p.Connection.BaseUrl=="https://example.invalid/v1"),"custom protocol survives application commit");
                page.SelectAiSection(0);host.UpdateLayout();
                var configured=Find<ListBox>(page,"TextProviderList").Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings);
                configured.IsSelected=true;host.UpdateLayout();var ids=Find<ListBox>(page,"TextProviderModels");ids.SelectedIndex=1;host.UpdateLayout();
                Check(panel.HasUnsavedChanges,"a different model creates a staged change");Click(page,"UndoConnections");
                Check(!panel.HasUnsavedChanges&&pet.Settings.Text.Model=="gpt-4.1","undo restores the saved selection without changing runtime");
                page.SelectAiSection(2);host.UpdateLayout();var speechEditor=All<TextProviderEditor>(page).Single();
                var serviceRows=Find<ListBox>(speechEditor,"SpeechProviderList");
                serviceRows.Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings&&((TextProviderSettings)i.Tag).Connection.Protocol=="openai").IsSelected=true;
                host.UpdateLayout();Click(speechEditor,"UseConfiguredModel");Check(panel.Save()&&pet.Settings.UseCloudVoice&&pet.Settings.Speech.Protocol=="openai","choosing cloud model switches speech engine on save");
                serviceRows.Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings&&((TextProviderSettings)i.Tag).Connection.Protocol=="system-speech").IsSelected=true;
                host.UpdateLayout();Click(speechEditor,"UseConfiguredModel");Check(panel.Save()&&!pet.Settings.UseCloudVoice&&pet.Settings.Speech.Protocol=="system-speech","choosing local voice restores the Windows speech engine");
                ThemeManager.Apply("dark");page.SelectAiSection(0);host.UpdateLayout();Pump();
                var darkProviders=Find<ListBox>(page,"TextProviderList");darkProviders.Items.OfType<ListBoxItem>().First(i=>i.Tag is TextProviderSettings).IsSelected=true;
                host.UpdateLayout();Pump();
                var activeRow=(ListBoxItem)darkProviders.SelectedItem;
                var surface=(Border)activeRow.Template.FindName("surface",activeRow);
                Check(surface.Background is SolidColorBrush && ((SolidColorBrush)surface.Background).Color.R<130,"dark selected provider uses a dark contrasting surface");
                Capture(host,"chat-dark");
                VerifySharedAccountsOnReopen();VerifySystemVoiceAtProviderLimit();VerifySubscriptionRemoval();Console.WriteLine("PASS "+checks+" checks; "+folder);return 0;
            }catch(Exception error){Console.Error.WriteLine(error);return 1;}
            finally{if(host!=null)host.Close();if(pet!=null)pet.Close();app.Shutdown();}
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class DataManagementUiTests
    {
        static int checks;static Application app;
        static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(15)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        static void Wait(Task task){var deadline=DateTime.UtcNow.AddSeconds(20);while(!task.IsCompleted){if(DateTime.UtcNow>deadline)throw new TimeoutException("Data UI");Pump();}task.GetAwaiter().GetResult();Pump();}
        static T Find<T>(DependencyObject root,string name)where T:FrameworkElement{var found=root as T;if(found!=null&&found.Name==name)return found;for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++){var child=Find<T>(VisualTreeHelper.GetChild(root,i),name);if(child!=null)return child;}return null;}
        static void Click(Button button){if(button==null)throw new Exception("Missing data management action");Wait(button.Dispatcher.InvokeAsync(delegate{button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}).Task);}
        static void Dialog(Button action,Action<Window> run,string dialogName="DataActionConfirmation")
        {
            Exception failure=null;var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};timer.Tick+=delegate{var dialog=app.Windows.OfType<Window>().FirstOrDefault(w=>w.Name==dialogName);if(dialog==null)return;timer.Stop();try{run(dialog);}catch(Exception error){failure=error;}finally{dialog.Close();}};timer.Start();Click(action);if(failure!=null)throw failure;
        }
        static Task Operation(Window dialog){return (Task)dialog.GetType().GetProperty("PendingOperation",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Public).GetValue(dialog,null);}
        sealed class CloudPickerTarget:ICloudSettingsTransport
        {
            internal CloudRemote Remote;internal int Probes;
            public Task ProbeAsync(System.Threading.CancellationToken token){Probes++;return Task.FromResult(0);}
            public Task<CloudRemote> ReadAsync(System.Threading.CancellationToken token){return Task.FromResult(Remote);}
            public Task<bool> WriteAsync(byte[] bytes,string expected,System.Threading.CancellationToken token){
                if(expected!=(Remote==null?null:Remote.ETag))return Task.FromResult(false);
                Remote=new CloudRemote(Guid.NewGuid().ToString("N"),bytes);return Task.FromResult(true);
            }
            public void Dispose(){}
        }
        static void CloudPickerPersistence(Window owner,string root){
            var store=new SettingsStore(Path.Combine(root,"picker-fixture","settings.json"));var settings=new PetSettings();store.Save(settings);var target=new CloudPickerTarget();
            using(var service=new CloudSyncService(store,settings,()=>true,_=>true,(values,cancel)=>Task.FromResult(0),profile=>{profile.BaseUri();return target;})){
                var first=new CloudSyncSettingsWindow(service){Owner=owner};first.Show();Pump();Click(Find<Button>(first,"ChooseCloud_webdav"));
                Find<TextBox>(first,"CloudSyncEndpoint").Text="https://example.invalid/dav/";Find<TextBox>(first,"CloudSyncAccount").Text="fixture";
                Find<PasswordBox>(first,"CloudSyncSecret").Password="local-fixture-only";
                Click(Find<Button>(first,"TestCloudSync"));Check(target.Probes==1&&target.Remote==null&&service.Active==null&&Find<Button>(first,"ActivateCloudSync").IsEnabled,"successful prepare shows preview without activating or publishing");
                Find<TextBox>(first,"CloudSyncConnectionName").Text="Fixture";
                Check(!Find<Button>(first,"ActivateCloudSync").IsEnabled,"editing after prepare requires a new preview");
                Click(Find<Button>(first,"TestCloudSync"));Click(Find<Button>(first,"ActivateCloudSync"));Check(service.Active!=null&&target.Remote!=null&&!service.Automatic,"explicit activation publishes only after preview with automatic sync off");
                Check(!System.Text.Encoding.UTF8.GetString(target.Remote.Bytes).Contains("local-fixture-only"),"credential excluded from synchronized document");first.Close();Pump();
                var reopened=new CloudSyncSettingsWindow(service){Owner=owner};reopened.Show();Pump();
                Check(Find<Button>(reopened,"CloudProviderBack").IsVisible&&Find<TextBox>(reopened,"CloudSyncConnectionName").Text=="Fixture"&&Find<PasswordBox>(reopened,"CloudSyncSecret").Password.Length==0,"saved connection reopens in details without exposing its secret");
                Capture(reopened,Path.Combine(root,"cloud-reopened-credential-empty.png"));Click(Find<Button>(reopened,"TestCloudSync"));Check(Find<Button>(reopened,"ActivateCloudSync").IsEnabled,"unchanged connection can prepare with its stored credential left blank");
                Find<TextBox>(reopened,"CloudSyncConnectionName").Text="discarded";Find<CheckBox>(reopened,"CloudSyncAutomatic").IsChecked=true;reopened.Close();
                Check(service.Active.Label=="Fixture"&&!service.Automatic&&service.Profiles.Count==1,"closing abandons an unconfirmed edited connection");
            }
        }
        static void SaveNativePosition(PetWindow pet,double x)
        {
            var handle=new WindowInteropHelper(pet).Handle;var before=DesktopInterop.Bounds(handle);
            DesktopInterop.Move(handle,new Point(x,before.Top));
            typeof(PetWindow).GetMethod("SavePosition",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(pet,null);
            Check(pet.Settings.X==x&&DesktopInterop.Bounds(handle).Left==x,"pending position autosave captures actual WPF window location");
        }
        static void QuiesceVisibleProducers(PetWindow pet)
        {
            pet.HidePet();
            // Exercise the visibility reconciliation performed by the 250ms pet tick.
            typeof(PetWindow).GetMethod("PollVisibility",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(pet,null);
            Check(!pet.IsPetVisible,"maintenance fixture remains hidden after native visibility reconciliation");
            Wait(pet.Relationships.FlushAsync());Wait(pet.HolidayKeepsakes.FlushAsync());
        }
        static int SpeechVolume(PetWindow pet)
        {
            const System.Reflection.BindingFlags fields=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var speech=(SpeechOutput)typeof(ConversationSession).GetField("speech",fields).GetValue(pet.Conversation);
            return (int)typeof(SpeechOutput).GetField("currentVolume",fields).GetValue(speech);
        }
        [STAThread]public static int Main(string[] args)
        {
            TextResources.ConfigureStartupLanguage(args.Length==0?"zh_CN":args[0]);
            app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());PetWindow pet=null;Window host=null;
            string root=Path.GetFullPath(Path.Combine("work","data-ui",Guid.NewGuid().ToString("N")));Directory.CreateDirectory(root);
            Check(TextResources.CurrentLanguage==(args.Length==0?"zh_CN":args[0]),"actual WPF startup catalog matches requested locale");
            try{
                var cfg=new PetSettings{UiLanguage=args.Length==0?"zh_CN":args[0],AutoUpdate=false,OnboardingState="completed",AgentWorkspace=Path.Combine(root,"agent-workspace"),GreetingEnabled=false,GreetingMinMinutes=90,GreetingMaxMinutes=120,PlainTextEditor=true,FollowCursor=false,Wander=false};foreach(var key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(root,"settings.json")),null);
                // This data fixture owns its embedded companion; package acquisition has separate coverage.
                pet.Skin.FixtureEmbedded=true;pet.Show();
                var page=new SettingsPage(pet);host=new Window{Content=page,Width=620,Height=680};host.Show();page.SelectWorkSettings();Pump();var instructions=(TextBox)page.FindControl("AgentGlobalInstructions");instructions.Text="unsaved work instructions";
                page.RestoreNavigation(6,1,null);Pump();var plainText=(CheckBox)page.FindControl("PlainTextEditor");Check(plainText!=null&&plainText.IsChecked==true,"retained conversation input editor starts with nondefault preference");page.SelectGeneralSection(2);Pump();
                var clear=Find<Button>(page,"ClearAllHistory");var reset=Find<Button>(page,"RestoreDefaultPreferences");var attachments=Find<Button>(page,"OpenPreservedAttachments");
                Check(clear!=null&&reset!=null&&attachments!=null&&Find<CheckBox>(page,"SaveChatHistory")!=null,"real General Data management exposes independent actions and SaveChatHistory");
                var cloudCard=Find<Border>(page,"CloudSyncCard");
                var dataPanel=(DataManagementPanel)cloudCard.Parent;
                int cloudIndex=dataPanel.Children.IndexOf(cloudCard);
                Check(Find<Button>(dataPanel.Children[cloudIndex-1],"ClearAllHistory")!=null&&Find<Button>(dataPanel.Children[cloudIndex+1],"RestoreDefaultPreferences")!=null,"Cloud Sync follows history and precedes reset");
                Dialog(Find<Button>(page,"CloudSyncSettingsButton"),d=>{
                    var cards=Find<Grid>(d,"CloudProviderCards");
                    Check(d.Owner==host&&cards.Children.Count==5&&cards.IsVisible&&(Find<PasswordBox>(d,"CloudSyncSecret")==null||!Find<PasswordBox>(d,"CloudSyncSecret").IsVisible),"new connection opens a five-provider picker without displaying credentials");
                    Action<string> choose=id=>Click(Find<Button>(d,"ChooseCloud_"+id));
                    Action back=()=>Click(Find<Button>(d,"CloudProviderBack"));
                    Action<string> captureCloud=scene=>{
                        foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{400,620}){
                            ThemeManager.Apply(theme);d.Width=width;Pump();d.UpdateLayout();Capture(d,Path.Combine(root,"cloud-"+scene+"-"+theme+"-"+width+".png"));
                        }
                        ThemeManager.Apply("light");
                    };
                    captureCloud("picker");choose("nextcloud");captureCloud("nextcloud");
                    var peer=Find<TextBox>(d,"CloudSyncEndpoint");Check(peer.IsVisible&&Find<PasswordBox>(d,"CloudSyncSecret").IsVisible,"selected WebDAV provider reveals endpoint and masked credential");
                    Check(!Find<CheckBox>(d,"CloudSyncAutomatic").IsChecked.GetValueOrDefault()&&!Find<Button>(d,"ActivateCloudSync").IsEnabled,"Cloud Sync defaults off and requires a connection test");
                    var scroll=Find<ScrollViewer>(d,"CloudSyncScroll");
                    var chrome=Find<Button>(d,"CloseDialog");
                    var bottomOfClose=chrome.TranslatePoint(new Point(0,chrome.ActualHeight),d).Y;
                    Check(scroll.ScrollableHeight>0&&scroll.TranslatePoint(new Point(),d).Y>=bottomOfClose+4,
                        "Cloud Sync scrollbar starts below the title bar close button");
                    var text=(TextBox)d.GetType().GetField("label",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(d);
                    text.Text="Preview connection";Pump();
                    Console.WriteLine("Cloud field metrics: text inset="+text.GetRectFromCharacterIndex(0).X+" height="+text.ActualHeight+" provider height="+peer.ActualHeight);
                    var password=Find<PasswordBox>(d,"CloudSyncSecret");password.Password="fixture-secret-only";
                    var eye=Find<Button>(d,"CloudSyncSecretVisibility");
                    Check(eye!=null,"Cloud Sync application password exposes a show/hide eye");
                    int edits=0;password.PasswordChanged+=delegate{edits++;};Click(eye);Pump();
                    var visible=Find<TextBox>(d,"CloudSyncSecretVisible");
                    Check(visible.IsVisible&&visible.Text==password.Password&&edits==0&&!Find<Button>(d,"ActivateCloudSync").IsEnabled,
                        "revealing a cloud credential preserves its value and does not activate synchronization");
                    Check(Math.Abs(text.ActualHeight-peer.ActualHeight)<1&&text.GetRectFromCharacterIndex(0).X>=10&&text.GetRectFromCharacterIndex(0).X<=14,
                        "cloud text and provider controls share height and a single content inset");
                    Check(Math.Abs(visible.GetRectFromCharacterIndex(0).X-text.GetRectFromCharacterIndex(0).X)<1,
                        "revealed cloud credential aligns with other input text");
                    Capture(d,Path.Combine(root,"cloud-sync-revealed.png"));Click(eye);
                    Check(password.IsVisible&&visible.Text==""&&edits==0,"hiding cloud credentials clears the visible copy without editing");
                    Click(eye);back();choose("s3");
                    Check(password.Password=="" && !visible.IsVisible && visible.Text=="" && !peer.IsVisible && Find<TextBox>(d,"CloudSyncRegion").Text=="us-east-1","returning from a revealed secret clears both buffers and opens a clean AWS draft");
                    Capture(d,Path.Combine(root,"cloud-back-reentered-empty.png"));captureCloud("s3");
                    Check(Find<PasswordBox>(d,"CloudSyncToken").IsVisible,"AWS S3 exposes its optional masked session token");
                    Check(Find<Button>(d,"CloudSyncTokenVisibility")!=null,"optional cloud session tokens also expose a show/hide eye");
                    Capture(d,Path.Combine(root,"cloud-sync.png"));
                    back();choose("r2");Check(peer.IsVisible&&Find<TextBox>(d,"CloudSyncRegion").Text=="auto","R2 uses an account-specific endpoint and auto region");captureCloud("r2");
                    back();choose("nutstore");Check(!peer.IsVisible&&!Find<TextBox>(d,"CloudSyncBucket").IsVisible&&!Find<PasswordBox>(d,"CloudSyncToken").IsVisible,"Nutstore hides its fixed endpoint and object storage credentials");captureCloud("nutstore");back();choose("webdav");captureCloud("webdav");back();choose("nextcloud");
                    foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{400,620}){
                        ThemeManager.Apply(theme);d.Width=width;Pump();
                        Capture(d,Path.Combine(root,"cloud-sync-"+theme+"-"+width+".png"));
                    }
                    ThemeManager.Apply("light");
                },"CloudSyncSettings");
                CloudPickerPersistence(host,root);
                CredentialDialogs(pet,host,root);host.Content=page;Pump();
                var clearCaption=clear.Content;TextResources.ApplyLanguage(TextResources.PrepareLanguage("en_US"));Pump();Check(ReferenceEquals(clearCaption,clear.Content)&&((TextBlock)clear.Content).Text==TextResources.Get("dataManagement.clearHistory")&&instructions.Text=="unsaved work instructions","retained styled data action switches language without replacing its label or work draft");TextResources.ApplyLanguage(TextResources.PrepareLanguage(args.Length==0?"zh_CN":args[0]));Pump();
                Dialog(clear,d=>{Check(d.Owner==host,"confirmation owned by settings host");Check(d.ResizeMode==ResizeMode.CanMinimize||d.ResizeMode==ResizeMode.NoResize,"data confirmation disallows maximize");Click(Find<Button>(d,"CancelDataAction"));});Check(pet.IsVisible,"cancel leaves pet alive");
                Dialog(reset,d=>d.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(d),0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent}));Check(pet.IsVisible,"reset Esc leaves pet alive");
                Dialog(clear,d=>{});Check(pet.IsVisible,"confirmation X leaves pet alive");
                foreach(var action in new[]{clear,reset})foreach(string cancel in new[]{"cancel","escape","close"})Dialog(action,d=>{
                    if(cancel=="cancel")Click(Find<Button>(d,"CancelDataAction"));else if(cancel=="escape")d.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(d),0,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
                    Check(pet.IsVisible&&cfg.Scale==1.25,"cancel without preference change "+action.Name+" "+cancel);
                });
                Click(attachments);var deadline=DateTime.UtcNow.AddSeconds(10);while(!attachments.IsEnabled){if(DateTime.UtcNow>deadline)throw new TimeoutException("Attachment state");Pump();}Check(Find<TextBlock>(page,"DataManagementStatus").Text==TextResources.Get("dataManagement.attachmentsEmpty"),"absent attachment archive has truthful empty state");CaptureStates(host,root,"attachments-empty",false);
                using(pet.DataMaintenance.EnterActivity())Dialog(clear,d=>{Click(Find<Button>(d,"ConfirmDataAction"));Wait(Operation(d));Check(Find<TextBlock>(d,"DataActionStatus").Text==TextResources.Get("dataMaintenance.busy"),"clear rechecks busy after confirmation");});
                using(pet.DataMaintenance.EnterActivity())Dialog(reset,d=>{Click(Find<Button>(d,"ConfirmDataAction"));Wait(Operation(d));Check(Find<TextBlock>(d,"DataActionStatus").Text==TextResources.Get("dataMaintenance.busy"),"reset rechecks busy after confirmation");});
                var held=new TaskCompletionSource<int>();using(pet.DataMaintenance.Register(()=>held.Task))Dialog(clear,d=>{
                    Click(Find<Button>(d,"ConfirmDataAction"));Check(!Operation(d).IsCompleted&&!Find<Button>(d,"ConfirmDataAction").IsEnabled&&!Find<Button>(d,"CancelDataAction").IsEnabled,"maintenance disables repeated action and cancel while draining");
                    d.Close();pet.Close();Check(d.IsVisible&&pet.IsVisible,"busy maintenance keeps confirmation and pet alive during close attempts");held.SetResult(0);Wait(Operation(d));
                });
                cfg.ImageDescriptionModel=new ModelReference{ProviderId="keep",ModelId="vision"};pet.SetConversationImageDescription(pet.Conversation,new ImageDescriptionOverride{Mode="disabled"});
                string history=Path.Combine(root,"history");Directory.CreateDirectory(history);File.WriteAllText(Path.Combine(history,"broken.history"),"corrupt");
                Dialog(clear,d=>{Click(Find<Button>(d,"ConfirmDataAction"));Wait(Operation(d));Check(Find<TextBlock>(d,"DataActionStatus").Text.Contains(TextResources.Format("dataManagement.historyPartial",0,1)),"partial clearing reports actual retained failure");CaptureStates(d,root,"clear-partial",true);});File.Delete(Path.Combine(history,"broken.history"));Check(pet.ConversationSettings(pet.Conversation).ImageDescriptionOverride.Mode=="disabled","partial history clear preserves effective image override");
                pet.Conversation.InputDraft="unsent draft";pet.Conversation.History.Commit("owned private text","owned reply");Wait(pet.Conversation.SaveHistoryForCloseAsync());
                var chat=new ChatWindow(pet);chat.Show();Pump();var editor=Find<MarkdownEditor>(chat,"MessageInput");editor.Text="unsent draft";var composer=Find<ConversationComposer>(chat,"");composer.AddAttachments(new[]{ChatAttachment.CreateImage("draft.png",Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR4nGP4DwQACfsD/fteaysAAAAASUVORK5CYII="))});
                Dialog(clear,d=>{Click(Find<Button>(d,"ConfirmDataAction"));Wait(Operation(d));Check(Find<TextBlock>(d,"DataActionStatus").Text==TextResources.Format("dataManagement.historyComplete",1),"complete clearing reports actual removed files: "+Find<TextBlock>(d,"DataActionStatus").Text);Capture(d,Path.Combine(root,"clear-success.png"));});
                Check(pet.ConversationSettings(pet.Conversation).ImageDescriptionOverride==null&&pet.ProjectStore.Load().LegacyImageDescriptionOverrides.Count==0&&cfg.ImageDescriptionModel.ModelId=="vision","successful history clear removes durable and active override while preserving global model");
                Check(pet.Conversation.InputDraft=="unsent draft","clear preserves composer draft");
                Check(editor.Text=="unsent draft"&&composer.HasEdit,"actual WPF main composer draft and draft attachment survive clearing");chat.Close();
                Wait(pet.Conversation.SaveHistoryForCloseAsync());Check(new HistoryStore(history).Load(pet.Conversation.PersonaId).Count==0,"actual UI clear and close-save never resurrect sent history");
                page.SelectAiSection(2);Pump();
                const string draftName="unsaved speech provider",draftVoice="unsaved voice selection";
                Func<Button> providerGear=()=>Find<Button>((ListBoxItem)Find<ListBox>(page,"SpeechProviderList").SelectedItem,"EditSpeechProvider");
                Dialog(providerGear(),d=>{
                    Find<TextBox>(d,"SpeechConnectionName").Text=draftName;Click(Find<Button>(d,"SpeechConfirmConnection"));
                },"SpeechConnectionDialog");
                Dialog(Find<Button>(page,"EditConfiguredModel"),d=>{
                    var voice=Find<ComboBox>(d,"SpeechModelVoice");voice.Text=draftVoice;Find<TextBox>(voice,"PART_EditableTextBox").Text=draftVoice;
                    Click(Find<Button>(d,"AddSpeechModel"));
                },"SpeechModelDialog");
                page.SelectCompanionSection(2);Pump();var volume=Find<Slider>(page,"VoiceVolume");volume.Value=20;
                Check(cfg.Volume==20&&SpeechVolume(pet)==20,"actual speech volume editor applies nondefault runtime volume");page.SelectGeneralSection(2);Pump();
                cfg.AgentCommandsEnabled=true;cfg.Scale=1.6;Dialog(reset,d=>{Click(Find<Button>(d,"ConfirmDataAction"));Wait(Operation(d));Check(cfg.Scale==1.25&&pet.Width==240,"reset applies persisted scale at runtime");});
                page.SelectCompanionSection(2);Pump();Check(volume.Value==50&&Find<System.Windows.Controls.Primitives.Track>(volume,"PART_Track").Value==50&&System.Windows.Automation.AutomationProperties.GetName(volume)==TextResources.Get("settingsWindow.voice.field")&&SpeechVolume(pet)==50&&new SettingsStore(Path.Combine(root,"settings.json")).Load().Volume==50,"reset refreshes retained WPF speech slider label durable and runtime volume");
                Check(cfg.AgentCommandsEnabled&&File.ReadAllText(Path.Combine(root,"settings.json")).Contains("\"AgentCommandsEnabled\":true"),"volume editor refresh neither saves nor normalizes retained settings");
                page.SelectAiSection(2);Pump();
                Dialog(providerGear(),d=>Check(Find<TextBox>(d,"SpeechConnectionName").Text==draftName,"volume reset preserves the unsaved provider name in the connection dialog"),"SpeechConnectionDialog");
                Dialog(Find<Button>(page,"EditConfiguredModel"),d=>Check(Find<ComboBox>(d,"SpeechModelVoice").Text==draftVoice,"volume reset preserves the unsaved voice in model options"),"SpeechModelDialog");
                var persisted=new SettingsStore(Path.Combine(root,"settings.json")).Load();
                Check(!persisted.ProviderSnapshot("speech").Providers.Any(p=>p.Name==draftName||p.ModelVoices.ContainsValue(draftVoice)),"preference reset leaves model editor drafts unpublished");
                page.SelectCompanionSection(2);Pump();Check(ReferenceEquals(volume,Find<Slider>(page,"VoiceVolume")),"volume reset preserves the greeting editor instance");
                volume.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(volume),0,Key.Right){RoutedEvent=Keyboard.KeyDownEvent});
                var volumeSave=pet.FlushPreferenceSavesAsync();Wait(volumeSave);Check(volumeSave.Result,"keyboard volume change flush succeeds");
                Check(volume.Value==55&&cfg.Volume==55&&SpeechVolume(pet)==55&&new SettingsStore(Path.Combine(root,"settings.json")).Load().Volume==55,"keyboard volume increment starts from reset value and persists runtime value");page.SelectGeneralSection(2);Pump();
                page.SelectCompanionSection(2);Pump();Check(((TextBox)page.FindControl("GreetingIntervalMinutes")).Text=="45"&&((TextBox)page.FindControl("GreetingJitterMinutes")).Text=="15","reset refreshes greeting editors so old intervals cannot be saved again");page.SelectGeneralSection(2);Pump();
                page.SelectWorkSettings();Pump();Check(instructions.Text=="unsaved work instructions","reset preserves unrelated work draft");page.RestoreNavigation(6,1,null);Pump();Check(ReferenceEquals(plainText,page.FindControl("PlainTextEditor"))&&plainText.IsChecked==false,"reset refreshes retained conversation input preferences");page.SelectGeneralSection(2);Pump();
                using(var locked=new FileStream(Path.Combine(root,"settings.json"),FileMode.Open,FileAccess.Read,FileShare.Read))Dialog(reset,d=>{
                    Click(Find<Button>(d,"ConfirmDataAction"));cfg.X=444;pet.SaveSettings();Check(!Operation(d).IsCompleted,"arriving WPF position autosave does not block UI during held commit");locked.Dispose();Wait(Operation(d));
                    Check(new SettingsStore(Path.Combine(root,"settings.json")).Load().X==444&&cfg.Scale==1.25,"successful WPF reset flushes latest position after publication");
                });
                // Isolate the disk-failure/retry scenario from visible-frame producers.
                QuiesceVisibleProducers(pet);
                var reservation=pet.DataMaintenance.BeginAsync();Wait(reservation);using(reservation.Result){cfg.X=666;pet.SaveSettings();}
                using(var locked=new FileStream(Path.Combine(root,"settings.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){var flush=pet.FlushDeferredSettingsAsync();Wait(flush);Check(flush.Result==TextResources.Get("dataManagement.pendingSaveFailed")&&cfg.Scale==1.25&&new SettingsStore(Path.Combine(root,"settings.json")).Load().Scale==1.25,"later WPF autosave failure never reports durable reset rolled back");}
                using(pet.DataMaintenance.EnterActivity()){
                    var busyRetry=pet.FlushDeferredSettingsAsync();Wait(busyRetry);
                    Check(busyRetry.Result==TextResources.Get("dataManagement.pendingSaveFailed")&&cfg.X==666,"later WPF autosave retry rejects an active producer without losing pending position");
                }
                var idleRetry=pet.FlushDeferredSettingsAsync();Wait(idleRetry);Check(String.IsNullOrEmpty(idleRetry.Result)&&new SettingsStore(Path.Combine(root,"settings.json")).Load().X==666,"later WPF autosave failure remains retryable");
                pet.RestorePet();
                // HidePet synchronously saves position, so stop visible producers before
                // creating the failed save, never while its position is pending retry.
                QuiesceVisibleProducers(pet);
                cfg.Scale=1.7;var resetEntered=new TaskCompletionSource<bool>();var releaseReset=new TaskCompletionSource<bool>();
                using(pet.DataMaintenance.Register(()=>{resetEntered.TrySetResult(true);return releaseReset.Task;}))
                using(var locked=new FileStream(Path.Combine(root,"settings.json"),FileMode.Open,FileAccess.Read,FileShare.Read)){
                    try{Dialog(reset,d=>{
                        Click(Find<Button>(d,"ConfirmDataAction"));
                        try{Wait(resetEntered.Task);Check(pet.DataMaintenance.IsMaintenanceActive&&!Operation(d).IsCompleted,"failed reset reserves maintenance before arriving position autosave");SaveNativePosition(pet,555);}
                        finally{releaseReset.TrySetResult(true);}
                        Wait(Operation(d));string status=Find<TextBlock>(d,"DataActionStatus").Text;
                        Check(cfg.Scale==1.7&&status.StartsWith(TextResources.Get("dataManagement.resetFailed"))&&status.Contains(TextResources.Get("dataManagement.pendingSaveFailed")),"actual reset save failure keeps old preferences and pending position accurately: scale="+cfg.Scale+" status="+status);Capture(d,Path.Combine(root,"reset-save-failure.png"));
                    });}finally{releaseReset.TrySetResult(true);}
                }
                // A deferred save must reject active producers rather than overwrite them.
                using(pet.DataMaintenance.EnterActivity()){
                    var busyRetry=pet.FlushDeferredSettingsAsync();Wait(busyRetry);
                    Check(busyRetry.Result==TextResources.Get("dataManagement.pendingSaveFailed")&&cfg.X==555,"busy retry retains latest unsaved position");
                }
                Check(!pet.IsPetVisible,"failed reset stays hidden while awaiting retry");
                Check(new SettingsStore(Path.Combine(root,"settings.json")).Load().X!=555,"failed reset position remains uncommitted until the explicit retry");
                var retryErrors=new System.Collections.Generic.List<string>();int recordingRetryError=0;
                EventHandler<System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs> retryDiagnostic=delegate(object sender,System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs eventArgs){
                    if(System.Threading.Interlocked.Exchange(ref recordingRetryError,1)!=0)return;
                    try{
                        var error=eventArgs.Exception;var stack=error.StackTrace??"";
                        if(!(error is IOException||error is UnauthorizedAccessException||error is InvalidOperationException)||
                            !(stack.Contains("DataMaintenanceGate.BeginAsync")||stack.Contains("SettingsStore.SaveSnapshot")||stack.Contains("SettingsStore.SaveExactSnapshotAsync")||stack.Contains("AtomicFile.Commit")||stack.Contains("PetWindow.FlushDeferredSettingsAsync")))return;
                        string detail=error.GetType().Name+" HResult=0x"+error.HResult.ToString("X8")+" message="+error.Message.Replace(root,"<fixture>")+" stack="+stack.Replace(root,"<fixture>").Replace("\r"," ").Replace("\n"," / ");
                        lock(retryErrors){if(retryErrors.Count==4)retryErrors.RemoveAt(0);retryErrors.Add(detail);}
                    }catch{}finally{System.Threading.Interlocked.Exchange(ref recordingRetryError,0);}
                };
                Task<string> retryWarning;AppDomain.CurrentDomain.FirstChanceException+=retryDiagnostic;
                try{retryWarning=pet.FlushDeferredSettingsAsync();Wait(retryWarning);}
                finally{AppDomain.CurrentDomain.FirstChanceException-=retryDiagnostic;}
                var retryDisk=new SettingsStore(Path.Combine(root,"settings.json")).Load();bool retrySaved=retryDisk.X==555&&cfg.Scale==1.7;
                Check(retrySaved,"failed WPF reset retains latest position for retry: actual="+cfg.X+" durable="+retryDisk.X+" scale="+cfg.Scale+" warning="+retryWarning.Result+(retrySaved?"":" firstChance="+(retryErrors.Count==0?"none":String.Join(" | ",retryErrors))));
                pet.RestorePet();
                CaptureStates(host,root,"data",false);
                foreach(var action in new[]{clear,reset})Dialog(action,d=>{CaptureStates(d,root,action==clear?"clear-confirm":"reset-confirm",true);foreach(string name in new[]{"ConfirmDataAction","CancelDataAction"}){var button=Find<Button>(d,name);var bounds=button.TransformToAncestor(d).TransformBounds(new Rect(button.RenderSize));Check(bounds.Left>=0&&bounds.Right<=d.ActualWidth&&bounds.Bottom<=d.ActualHeight,"confirmation action bounds "+name);Check(!button.IsDefault,"maintenance confirmation has no Enter default "+name);}});
                Check(pet.IsVisible,"successful maintenance leaves pet alive");Console.WriteLine("DataManagementUiTests: "+checks+" passed; captures="+root);host.Close();page.Dispose();return 0;
            }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}finally{if(host!=null)host.Close();if(pet!=null){pet.Close();Wait(pet.ImageServicesShutdown);}app.Shutdown();}
        }
        static void CredentialDialogs(PetWindow pet,Window host,string root)
        {
            using(var github=new GitHubAppPanel(pet)){
                host.Content=github;Pump();
                Dialog(Find<Button>(github,"ManageGitHubApp"),d=>{
                    Find<ComboBox>(d,"GitHubConnectionMethod").SelectedIndex=2;Pump();
                    CredentialEye(d,"GitHubAppToken",root,"github-token");
                },"GitHubAppManagement");
            }
            foreach(var provider in new[]{PersonalMailProvider.QQ,PersonalMailProvider.NetEase}){
                using(var service=new PersonalMailService(root,provider))
                using(var row=new PersonalMailConnectionRow(provider,service)){
                    string name=provider==PersonalMailProvider.QQ?"QQMail":"NetEaseMail";
                    host.Content=row;Pump();
                    Dialog(Find<Button>(row,"Manage"+name+"App"),d=>CredentialEye(d,name+"AuthorizationCode",root,name+"-authorization"),name+"AppManagement");
                }
            }
        }
        static void CredentialEye(Window dialog,string name,string root,string scene)
        {
            var password=Find<PasswordBox>(dialog,name);password.Password="fixture-secret-only";
            var eye=Find<Button>(dialog,name+"Visibility");
            Check(eye!=null&&eye.IsVisible,"credential management has a visible eye "+name);
            int edits=0;password.PasswordChanged+=delegate{edits++;};Click(eye);Pump();
            var plain=Find<TextBox>(dialog,name+"Visible");
            Check(plain.IsVisible&&plain.Text==password.Password&&edits==0,"management eye reveals without editing "+name);
            Capture(dialog,Path.Combine(root,scene+"-revealed.png"));Click(eye);Pump();
            Check(password.IsVisible&&plain.Text==""&&edits==0,"management eye masks and clears temporary copy "+name);
            Capture(dialog,Path.Combine(root,scene+"-masked.png"));
        }
        static void CaptureStates(Window target,string root,string scene,bool modal){foreach(string theme in new[]{"light","dark"})foreach(int width in modal?new[]{380,520}:new[]{570,900}){ThemeManager.Apply(theme);target.Width=width;if(!modal)target.Height=920;Pump();if(modal)foreach(string name in new[]{"ConfirmDataAction","CancelDataAction"}){var button=Find<Button>(target,name);var bounds=button.TransformToAncestor(target).TransformBounds(new Rect(button.RenderSize));Check(bounds.Left>=0&&bounds.Right<=target.ActualWidth&&bounds.Bottom<=target.ActualHeight,"actual narrow/wide confirmation bounds "+theme+" "+width+" "+name);}Capture(target,Path.Combine(root,scene+"-"+theme+"-"+width+".png"));}}
        static void Capture(FrameworkElement target,string path){target.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(target.ActualWidth),(int)Math.Ceiling(target.ActualHeight),96,96,PixelFormats.Pbgra32);var background=new DrawingVisual();using(var draw=background.RenderOpen())draw.DrawRectangle(ThemeManager.Surface,null,new Rect(0,0,target.ActualWidth,target.ActualHeight));bitmap.Render(background);bitmap.Render(target);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(path))encoder.Save(stream);}
    }
}

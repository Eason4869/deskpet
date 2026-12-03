using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Dafeiyu;
using DeskPet.Desktop;

internal static class DataManagementUiChecks
{
    internal static int Run(string directory,string language="en_US")
    {
        int checks=0;
        void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
        void Until(Func<bool> ready){var deadline=DateTime.UtcNow.AddSeconds(20);while(!ready()){if(DateTime.UtcNow>deadline)throw new TimeoutException("Native Data UI");Dispatcher.UIThread.RunJobs();Thread.Sleep(1);}Dispatcher.UIThread.RunJobs();}
        void Wait(Task task){Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
        T Named<T>(Control root,string name)where T:Control=>root.GetLogicalDescendants().OfType<T>().Distinct().Single(x=>x.Name==name);
        void Click(Button button){Dispatcher.UIThread.Post(()=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));Dispatcher.UIThread.RunJobs();}
        Directory.CreateDirectory(directory);SecretProtection.Configure(new TestProtector());var store=new SettingsStore(Path.Combine(directory,"settings.json"));store.Save(new PetSettings{AutoUpdate=false,OnboardingState="completed",UiLanguage=language,AgentWorkspace=Path.Combine(directory,"agent-workspace"),GreetingEnabled=false,FollowCursor=false});
        var runtime=new Runtime(directory);using var owner=new DesktopController(new ClassicDesktopStyleApplicationLifetime(),runtime);owner.Pet.Show();var host=new SettingsWindow(owner);host.Show();host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
        DataActionConfirmationWindow Open(string action){Click(Named<Button>(host,action));var dialog=host.OwnedWindows.OfType<DataActionConfirmationWindow>().Single();Check(dialog.Owner==host,"native actual settings action owns confirmation "+action);return dialog;}
        void Confirm(DataActionConfirmationWindow dialog){Click(Named<Button>(dialog,"ConfirmDataAction"));Wait(dialog.PendingOperation);}
        string Status(DataActionConfirmationWindow dialog)=>Named<TextBlock>(dialog,"DataActionStatus").Text!;
        void WithFailedSettingsWrite(Action exercise)
        {
            // An owned directory at the fixed temporary filename rejects the
            // actual write on both Windows and POSIX, leaving the ledger readable.
            string temporary=Path.Combine(directory,"settings.json.tmp");
            if(File.Exists(temporary)||Directory.Exists(temporary))throw new IOException("Unexpected settings temporary fixture");
            Directory.CreateDirectory(temporary);
            try{exercise();}finally{Directory.Delete(temporary);}
        }
        var captures=Path.GetFullPath(Path.Combine("work","data-ui-native",Guid.NewGuid().ToString("N")));Directory.CreateDirectory(captures);
        void Capture(Window target,string name){AvaloniaHeadlessPlatform.ForceRenderTimerTick();using var image=target.CaptureRenderedFrame();image!.Save(Path.Combine(captures,name+".png"),new PngBitmapEncoderOptions());}
        try{
            var navigation=Named<ListBox>(host,"SettingsNavigation");
            var pageHost=Named<ContentControl>(host,"SettingsPageHost");
            Control CurrentSettingsTab()
            {
                var tabs=(TabControl)pageHost.Content!;
                return (Control)((TabItem)tabs.SelectedItem!).Content!;
            }
            var retainedPages=new Dictionary<string,object>();
            foreach(string route in new[]{"partner","behavior","text","image","asr","speech","live","work","voice","storage"}){
                host.SelectSection(route);Dispatcher.UIThread.RunJobs();retainedPages[route]=pageHost.Content!;
                Check(navigation.SelectedItem!=null&&pageHost.Content is Control&&host.OwnedWindows.Count==0,"native sidebar route reaches retained page without maintenance "+route);
            }
            host.SelectSection("partner");Dispatcher.UIThread.RunJobs();var persona=CurrentSettingsTab().GetLogicalDescendants().OfType<TextBox>().Distinct().Single(x=>x.AcceptsReturn);persona.Text="unsaved persona F2";
            host.SelectSection("image");Dispatcher.UIThread.RunJobs();var imageDraft=Named<TextBox>(host,"ImageProviderName");imageDraft.Text="unsaved image provider F2";
            host.SelectSection("storage");Dispatcher.UIThread.RunJobs();host.SelectSection("behavior");Dispatcher.UIThread.RunJobs();
            DesktopTheme.Apply("light");
            var cachedCard=((Control)retainedPages["storage"]).GetLogicalDescendants().OfType<DataManagementView>().Distinct().Single().Children.OfType<Border>().First();var lightCardColor=((SolidColorBrush)cachedCard.Background!).Color;
            var themePicker=Named<ThemeModePicker>(CurrentSettingsTab(),"ThemeModePicker");
            Click(Named<Button>(themePicker,"ThemeChoicedark"));
            host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
            Check(ReferenceEquals(pageHost.Content,retainedPages["storage"])&&DesktopTheme.IsDark&&((SolidColorBrush)cachedCard.Background!).Color!=lightCardColor,"cached data page follows actual General theme change");
            host.SelectSection("text");Dispatcher.UIThread.RunJobs();var textPage=pageHost.Content!;var modelNavigationItem=navigation.SelectedItem;host.SelectSection("image");Dispatcher.UIThread.RunJobs();host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
            host.SelectSection("behavior");Dispatcher.UIThread.RunJobs();Click(Named<Button>(host,"GeneralDataManagement"));Check(Named<Button>(host,"ClearAllHistory").IsVisible,"native actual General entry opens Data management");
            Check(Named<CheckBox>(host,"SaveChatHistory")!=null,"native General Data management retains chat saving toggle");
            var dataCards=host.GetLogicalDescendants().OfType<DataManagementView>().Distinct().Single().Children.OfType<Border>().ToArray();
            Check(dataCards[1].Name=="CloudSyncCard"&&Named<Button>(dataCards[0],"ClearAllHistory")!=null&&
                Named<Button>(dataCards[2],"RestoreDefaultPreferences")!=null,"native cloud sync sits between history and default preferences");
            Click(Named<Button>(host,"OpenCloudSyncSettings"));
            var sync=host.OwnedWindows.OfType<CloudSyncSettingsWindow>().Single();
            Check(Named<Avalonia.Controls.Primitives.UniformGrid>(sync,"CloudProviderCards").Children.Count==5,"native cloud sync opens with five providers");
            Click(Named<Button>(sync,"ChooseCloud_nextcloud"));
            var secret=Named<TextBox>(sync,"CloudSyncSecret");
            var token=Named<TextBox>(sync,"CloudSyncToken");
            Check(sync.Owner==host&&secret.PasswordChar!='\0'&&!secret.RevealPassword&&!token.IsEffectivelyVisible,
                "native cloud sync masks credentials and hides the token for WebDAV");
            Click(Named<Button>(sync,"CloudProviderBack"));Click(Named<Button>(sync,"ChooseCloud_r2"));
            Check(token.IsEffectivelyVisible&&Named<TextBox>(sync,"CloudSyncRegion").Text=="auto"&&
                Named<TextBox>(sync,"CloudSyncBucket").IsEffectivelyVisible,"native R2 shows bucket and session token with the default region");
            Capture(sync,"cloud-sync-r2");
            Click(Named<Button>(sync,"CloudProviderBack"));Click(Named<Button>(sync,"ChooseCloud_nutstore"));
            var endpoint=Named<TextBox>(sync,"CloudSyncEndpoint");
            Check(endpoint.IsReadOnly&&endpoint.Text=="https://dav.jianguoyun.com/dav/"&&
                !Named<Button>(sync,"CloudSyncEnable").IsEffectivelyVisible,"native Nutstore requires a successful test before enabling");
            sync.Close();
            var syncStore=new SettingsStore(Path.Combine(directory,"sync-fixture","settings.json"));
            var syncSettings=new PetSettings{ThemeMode="light"};syncStore.Save(syncSettings);
            var backend=new CloudUiTarget();
            using(var fixture=new CloudSyncService(syncStore,syncSettings,()=>true,_=>true,(_,_)=>Task.CompletedTask,backend.Open))
            {
                var editor=new CloudSyncSettingsWindow(fixture);
                _=editor.ShowDialog(host);Dispatcher.UIThread.RunJobs();
                try
                {
                    Click(Named<Button>(editor,"ChooseCloud_webdav"));Named<TextBox>(editor,"CloudSyncEndpoint").Text="https://example.invalid/dav/";
                    Named<TextBox>(editor,"CloudSyncAccount").Text="fixture";
                    Named<TextBox>(editor,"CloudSyncSecret").Text="fixture-only";
                    Click(Named<Button>(editor,"CloudSyncTest"));Wait(editor.PendingOperation);
                    Check(backend.Probes==1&&backend.Bytes==null&&Named<Button>(editor,"CloudSyncEnable").IsEffectivelyVisible,
                        "native connection test previews initialization without writing settings");
                    Named<TextBox>(editor,"CloudSyncProfileName").Text="Cloud fixture";
                    Dispatcher.UIThread.RunJobs();
                    Check(!Named<Button>(editor,"CloudSyncEnable").IsEffectivelyVisible,
                        "native editing a tested profile invalidates the confirmation");
                    Click(Named<Button>(editor,"CloudSyncTest"));Wait(editor.PendingOperation);
                    Click(Named<Button>(editor,"CloudSyncEnable"));Wait(editor.PendingOperation);
                    Check(fixture.Active?.Label=="Cloud fixture"&&backend.Bytes!=null&&
                        String.IsNullOrEmpty(Named<TextBox>(editor,"CloudSyncSecret").Text),
                        "native activation stores the connection and clears entered credentials from the editor");
                    Named<CheckBox>(editor,"CloudSyncAutomatic").IsChecked=true;Dispatcher.UIThread.RunJobs();
                    Check(!fixture.Automatic,"native automatic preference remains staged until confirmed");
                    Click(Named<Button>(editor,"CloudSyncTest"));Wait(editor.PendingOperation);
                    Click(Named<Button>(editor,"CloudSyncMerge"));Wait(editor.PendingOperation);
                    Check(fixture.Automatic,"confirmed automatic toggle enables background sync for the active connection");
                    syncSettings.ThemeMode="dark";syncStore.Save(syncSettings);
                    backend.EditTheme("system");
                    Click(Named<Button>(editor,"CloudSyncNow"));Wait(editor.PendingOperation);
                    var choices=Named<StackPanel>(editor,"CloudSyncConflictRows").GetLogicalDescendants().OfType<RadioButton>().ToArray();
                    Check(choices.Length==2&&fixture.Status=="conflict"&&!Named<Button>(editor,"CloudSyncResolve").IsEnabled,
                        "native conflict presents local and cloud values and requires a selection");
                    choices[1].IsChecked=true;
                    Click(Named<Button>(editor,"CloudSyncResolve"));Wait(editor.PendingOperation);
                    Check(syncSettings.ThemeMode=="system"&&fixture.Conflicts.Count==0,"native conflict applies the selected cloud value");
                    Click(Named<Button>(editor,"CloudSyncRemove"));
                    var remove=editor.OwnedWindows.OfType<DataActionConfirmationWindow>().Single();
                    Check(fixture.Active!=null,"native remove first requests confirmation");
                    Confirm(remove);remove.Close();
                    Check(fixture.Active==null&&backend.Bytes!=null,"native removal preserves remote settings");
                }
                finally{editor.Close();}
            }
            foreach(string action in new[]{"ClearAllHistory","RestoreDefaultPreferences"})foreach(string cancel in new[]{"cancel","escape","close"}){
                var dialog=Open(action);if(cancel=="cancel")Click(Named<Button>(dialog,"CancelDataAction"));else if(cancel=="escape")dialog.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Escape});else dialog.Close();
                Check(!dialog.IsVisible&&owner.Pet.IsVisible,"native "+action+" "+cancel+" leaves pet alive");
            }
            var attachments=Named<Button>(host,"OpenPreservedAttachments");Click(attachments);Until(()=>attachments.IsEnabled);Check(Named<TextBlock>(host,"DataManagementStatus").Text==TextResources.Get("dataManagement.attachmentsEmpty"),"native missing attachment directory reports empty");
            var emptyStatus=Named<TextBlock>(host,"DataManagementStatus");var previousWidth=host.Width;var previousHeight=host.Height;var previousTheme=DesktopTheme.IsDark?"dark":"light";
            foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{570,790}){
                DesktopTheme.Apply(theme);host.Width=width;host.Height=860;Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                Click(attachments);Until(()=>attachments.IsEnabled);AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                var bounds=new Rect(emptyStatus.Bounds.Size).TransformToAABB(emptyStatus.TransformToVisual(host)!.Value);
                Check(emptyStatus.IsEffectivelyVisible&&emptyStatus.Text==TextResources.Get("dataManagement.attachmentsEmpty")&&bounds.Left>=0&&bounds.Right<=host.Bounds.Width&&bounds.Top>=0&&bounds.Bottom<=host.Bounds.Height,"actual empty attachment status remains visible "+language+" "+theme+" "+width);
                Capture(host,"attachments-empty-"+theme+"-"+width);
            }
            host.Width=previousWidth;host.Height=previousHeight;DesktopTheme.Apply(previousTheme);Dispatcher.UIThread.RunJobs();
            foreach(string action in new[]{"ClearAllHistory","RestoreDefaultPreferences"})using(owner.DataMaintenance.EnterActivity()){
                var dialog=Open(action);Confirm(dialog);Check(Status(dialog)==TextResources.Get("dataMaintenance.busy"),"native confirmed action rechecks busy "+action);dialog.Close();
            }
            var held=new TaskCompletionSource<int>();using(owner.DataMaintenance.Register(()=>held.Task)){
                var dialog=Open("ClearAllHistory");Click(Named<Button>(dialog,"ConfirmDataAction"));Check(!dialog.PendingOperation.IsCompleted&&!Named<Button>(dialog,"ConfirmDataAction").IsEnabled&&!Named<Button>(dialog,"CancelDataAction").IsEnabled,"native drain disables repeated action and cancel");dialog.Close();Check(dialog.IsVisible&&owner.Pet.IsVisible,"native busy close leaves dialog and pet alive");held.SetResult(0);Wait(dialog.PendingOperation);dialog.Close();
            }
            owner.Settings.ImageDescriptionModel=new ModelReference{ProviderId="keep",ModelId="vision"};owner.WorkBindings.SaveImageDescription(null,owner.Session.PersonaId,new ImageDescriptionOverride{Mode="disabled"});
            string history=Path.Combine(directory,"history");Directory.CreateDirectory(history);string broken=Path.Combine(history,"broken.history");File.WriteAllBytes(broken,new byte[40]);
            var partial=Open("ClearAllHistory");Confirm(partial);Check(Status(partial)==TextResources.Format("dataManagement.historyPartial",0,1)&&File.Exists(broken),"native partial preserves unreadable history with honest count: "+Status(partial));Capture(partial,"partial");partial.Close();File.Delete(broken);Check(owner.WorkBindings.RootSettings(owner.Session.PersonaId).ImageDescriptionOverride?.Mode=="disabled","native partial clear preserves effective override");
            var messages=new ConversationLog();messages.Commit("fixture private chat","fixture answer");var png=Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAAC0lEQVR4nGP4DwQACfsD/fteaysAAAAASUVORK5CYII=");messages.Attach(messages.Messages[0].Id,new[]{ChatAttachment.CreateImage("screen.png",png)});Wait(new HistoryStore(history).SaveAsync("fixture",messages.Messages));
            var chat=new ChatWindow(owner,false);chat.Show();Dispatcher.UIThread.RunJobs();Named<TextBox>(chat,"ChatDraft").Text="unsent native composer";chat.AddAttachments(new[]{ChatAttachment.CreateImage("draft.png",png)});
            var beforeClear=Directory.GetFiles(history,"*",SearchOption.AllDirectories).Select(path=>Path.GetRelativePath(history,path)+":"+new FileInfo(path).Length).ToArray();
            var complete=Open("ClearAllHistory");Confirm(complete);
            var actualStatus=Status(complete);var expectedStatus=TextResources.Format("dataManagement.historyComplete",1);
            Check(actualStatus==expectedStatus,"native real clear reports exact stored file count: expected="+expectedStatus+" actual="+actualStatus+" before="+string.Join("|",beforeClear)+" after="+string.Join("|",Directory.GetFiles(history,"*",SearchOption.AllDirectories).Select(path=>Path.GetRelativePath(history,path)+":"+new FileInfo(path).Length)));
            Check(owner.WorkBindings.RootSettings(owner.Session.PersonaId).ImageDescriptionOverride==null&&new ProjectCatalogStore(Path.Combine(directory,"projects.json")).Load().LegacyImageDescriptionOverrides.Count==0&&owner.Settings.ImageDescriptionModel?.ModelId=="vision","native clear removes durable and active override and preserves global model");
            complete.Close();
            Check(Named<TextBox>(chat,"ChatDraft").Text=="unsent native composer"&&chat.GetLogicalDescendants().OfType<Button>().Any(b=>b.Name=="RemoveAttachment")&&chat.CurrentPage=="chat","native actual main composer text draft attachments and navigation survive clearing");chat.Close();
            var archived=Directory.GetFiles(Path.Combine(directory,"preserved-attachments"),"*.png").Single();Check(File.ReadAllBytes(archived).SequenceEqual(png),"native clear retains sole-copy screenshot as retrievable image");
            host.SelectSection("voice");Dispatcher.UIThread.RunJobs();CurrentSettingsTab().GetLogicalDescendants().OfType<Slider>().Distinct().Single(s=>s.Maximum==100).Value=17;host.SelectSection("image");Dispatcher.UIThread.RunJobs();host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
            owner.Settings.Scale=1.6;owner.Settings.QuietMode=true;var reset=Open("RestoreDefaultPreferences");Confirm(reset);Check(Status(reset)==TextResources.Get("dataManagement.resetComplete")&&owner.Settings.Scale==1.25&&owner.Pet.Width==240&&!owner.Settings.QuietMode,"native saved reset applies runtime preferences");Capture(reset,"reset-success");reset.Close();
            host.SelectSection("partner");Dispatcher.UIThread.RunJobs();Check(ReferenceEquals(pageHost.Content,retainedPages["partner"])&&persona.Text=="unsaved persona F2","reset preserves persona page identity and unsaved draft");
            navigation.SelectedItem=modelNavigationItem;Dispatcher.UIThread.RunJobs();Check(ReferenceEquals(pageHost.Content,textPage)&&Named<TabControl>(host,"ModelSettingsTabs").SelectedIndex==1&&ReferenceEquals(imageDraft,Named<TextBox>(host,"ImageProviderName"))&&imageDraft.Text=="unsaved image provider F2","ordinary sidebar return and reset preserve image subtab and editor draft");
            host.SelectSection("voice");Dispatcher.UIThread.RunJobs();Check(CurrentSettingsTab().GetLogicalDescendants().OfType<Slider>().Distinct().Single(s=>s.Maximum==100).Value==50&&runtime.Voices.All(v=>v.Volume==50),"native reset refreshes volume editor and applies runtime speech volume");host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
            var entered=new TaskCompletionSource<bool>();var release=new TaskCompletionSource<bool>();
            using(owner.DataMaintenance.Register(()=>{entered.TrySetResult(true);return release.Task;})){
                try{
                    var dialog=Open("RestoreDefaultPreferences");Click(Named<Button>(dialog,"ConfirmDataAction"));Wait(entered.Task);
                    try{Check(owner.DataMaintenance.IsMaintenanceActive,"native successful reset reserves maintenance before position autosave");owner.Settings.X=444;owner.Save();Check(!dialog.PendingOperation.IsCompleted,"arriving native position autosave does not block UI during held maintenance");}
                    finally{release.TrySetResult(true);}
                    Wait(dialog.PendingOperation);Check(new SettingsStore(Path.Combine(directory,"settings.json")).Load().X==444,"successful native reset flushes latest position after publication");dialog.Close();
                }finally{release.TrySetResult(true);}
            }
            var reservation=owner.DataMaintenance.BeginAsync();Wait(reservation);using(reservation.Result){owner.Settings.X=666;owner.Save();}
            WithFailedSettingsWrite(()=>{var flush=owner.FlushDeferredSettingsAsync();Wait(flush);Check(flush.Result==TextResources.Get("dataManagement.pendingSaveFailed")&&owner.Settings.Scale==1.25&&new SettingsStore(Path.Combine(directory,"settings.json")).Load().Scale==1.25,"later native autosave failure never reports durable reset rolled back");});
            Wait(owner.FlushDeferredSettingsAsync());Check(new SettingsStore(Path.Combine(directory,"settings.json")).Load().X==666,"later native autosave failure remains retryable");
            string settingsPath=Path.Combine(directory,"settings.json");owner.Settings.Scale=1.7;
            WithFailedSettingsWrite(()=>{
                var failedEntered=new TaskCompletionSource<bool>();var releaseFailed=new TaskCompletionSource<bool>();
                using(owner.DataMaintenance.Register(()=>{failedEntered.TrySetResult(true);return releaseFailed.Task;})){
                    try{
                        var failed=Open("RestoreDefaultPreferences");Click(Named<Button>(failed,"ConfirmDataAction"));Wait(failedEntered.Task);
                        try{Check(owner.DataMaintenance.IsMaintenanceActive&&!failed.PendingOperation.IsCompleted,"native failed reset reserves maintenance before position autosave");owner.Settings.X=555;owner.Save();}
                        finally{releaseFailed.TrySetResult(true);}
                        Wait(failed.PendingOperation);Check(Status(failed).StartsWith(TextResources.Get("dataManagement.resetFailed"))&&Status(failed).Contains(TextResources.Get("dataManagement.pendingSaveFailed"))&&owner.Settings.Scale==1.7,"native failed save preserves preferences and pending position accurately");Capture(failed,"reset-save-failure");failed.Close();
                    }finally{releaseFailed.TrySetResult(true);}
                }
            });
            Wait(owner.FlushDeferredSettingsAsync());Check(new SettingsStore(settingsPath).Load().X==555&&owner.Settings.Scale==1.7,"failed native reset retains latest position for retry");
            foreach(var theme in new[]{"light","dark"})foreach(int width in new[]{570,790}){DesktopTheme.Apply(theme);host.Width=width;host.Height=860;Dispatcher.UIThread.RunJobs();Capture(host,"data-"+theme+"-"+width);}
            foreach(var fold in host.GetLogicalDescendants().OfType<Expander>().Where(x=>x.Name is "LocalDataDirectory" or "ApplicationTools"))fold.IsExpanded=true;
            Dispatcher.UIThread.RunJobs();
            var storageScroll=pageHost.GetVisualDescendants().OfType<ScrollViewer>().Single(view=>view.Name=="SettingsScrollBody"&&view.IsEffectivelyVisible);
            storageScroll.Offset=new Vector(0,storageScroll.Extent.Height);Dispatcher.UIThread.RunJobs();Capture(host,"data-expanded-bottom");
            host.Width=570;host.Height=760;
            foreach(string route in new[]{"partner","behavior","text","image","asr","speech","live","work","voice","storage"}){
                host.SelectSection(route);Dispatcher.UIThread.RunJobs();AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                foreach(var control in pageHost.GetVisualDescendants().OfType<Control>().Where(x=>x.IsEffectivelyVisible&&x.Bounds.Width>0&&(x is Button or ComboBox or TextBox or Slider))){
                    var rect=new Rect(control.Bounds.Size).TransformToAABB(control.TransformToVisual(pageHost)!.Value);
                    Check(rect.Left>=-1&&rect.Right<=pageHost.Bounds.Width+1,"hosted minimum-width control fits "+language+" "+route+" "+control.GetType().Name+" "+control.Name+" "+rect);
                }
                Capture(host,"hosted-570-"+route);
            }
            host.SelectSection("storage");Dispatcher.UIThread.RunJobs();
            foreach(string action in new[]{"ClearAllHistory","RestoreDefaultPreferences"})foreach(string theme in new[]{"light","dark"})foreach(int width in new[]{380,520}){
                DesktopTheme.Apply(theme);var dialog=Open(action);dialog.Width=width;dialog.Height=340;Dispatcher.UIThread.RunJobs();Check(Math.Abs(dialog.Bounds.Width-width)<1,"actual confirmation width "+language+" "+action+" "+width);Capture(dialog,action+"-"+theme+"-"+width);
                foreach(var button in dialog.GetVisualDescendants().OfType<Button>().Where(b=>b.Name is "ConfirmDataAction" or "CancelDataAction")) {var rect=new Rect(button.Bounds.Size).TransformToAABB(button.TransformToVisual(dialog)!.Value);Check(rect.Left>=0&&rect.Right<=dialog.Bounds.Width&&rect.Bottom<=dialog.Bounds.Height,"safe confirmation action bounds "+language+" "+action+" "+width+" "+button.Name);Check(!button.IsDefault,"maintenance confirmation has no Enter default");}dialog.Close();
            }
            Check(owner.Pet.IsVisible,"native successful operations leave pet alive");Console.WriteLine("Native data captures="+captures);return checks;
        }finally{host.Close();owner.Pet.Close();owner.Dispose();Wait(owner.ImageServicesShutdown);}
    }
    private sealed class Runtime(string directory):DesktopRuntime
    {
        internal readonly List<VolumeSpeech> Voices=new();
        public override string DataDirectory=>directory;public override bool ShowTray=>false;
        public override void InitializeProtection()=>SecretProtection.Configure(new TestProtector());
        public override IReplySpeech CreateSpeech(ApiClient api){var speech=new VolumeSpeech();Voices.Add(speech);return speech;}public override IAudioRecorder CreateRecorder()=>new TestRecorder();
        public override Task<bool> RequestMicrophoneAccessAsync()=>Task.FromResult(false);public override IPcmMicrophone CreateMicrophone()=>throw new InvalidOperationException("Fixture has no audio");public override ILiveAudioOutput CreateLiveOutput()=>throw new InvalidOperationException("Fixture has no audio");
    }
    private sealed class VolumeSpeech:IReplySpeech
    {
        internal int Volume;public void SetVolume(int value)=>Volume=value;public void Stop(){}public void Dispose(){}public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel)=>Task.CompletedTask;
    }

    private sealed class CloudUiTarget
    {
        internal byte[]? Bytes;
        internal int Probes;
        int version;
        string Tag=>"\""+version+"\"";

        internal ICloudSettingsTransport Open(CloudConnection profile)
        {profile.BaseUri();return new Transport(this);}

        internal void EditTheme(string theme)
        {
            var document=CloudSettingsDocument.Read(Bytes!);
            document.Fields["ThemeMode"]=theme;
            Bytes=CloudSyncJson.Write(document);
            version++;
        }

        private sealed class Transport(CloudUiTarget target):ICloudSettingsTransport
        {
            public Task ProbeAsync(CancellationToken token){target.Probes++;return Task.CompletedTask;}
            public Task<CloudRemote> ReadAsync(CancellationToken token)=>Task.FromResult(target.Bytes==null?null!:new CloudRemote(target.Tag,target.Bytes));
            public Task<bool> WriteAsync(byte[] content,string expectedETag,CancellationToken token)
            {
                if(expectedETag!=(target.Bytes==null?null:target.Tag))return Task.FromResult(false);
                target.Bytes=content;target.version++;
                return Task.FromResult(true);
            }
            public void Dispose(){}
        }
    }
}

using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
 public static class ProviderUiSmoke
 {
  static void AddDiscovered(FrameworkElement root){
   var first=(ListBoxItem)FindIn<ListBox>(root,"DiscoveredTextModels").Items[0];
   Interact(FindIn<Button>(first,"AddDiscoveredModel"),modal=>Press(modal,"AddTextModel"));
  }
  static void Press(DependencyObject root,string name){
   var element=root as UIElement;if(element!=null)element.UpdateLayout();
   var button=FindIn<Button>(root,name);if(button==null)throw new Exception("Missing "+name);
   button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
  }
  static void Interact(Button trigger,Action<Window> edit){
   if(trigger==null)throw new Exception("Missing modal trigger");
   Exception failure=null;var owner=Window.GetWindow(trigger);
   var operation=Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
    Window modal=null;
    try{
     modal=Application.Current.Windows.OfType<Window>().Last(w=>w.IsVisible&&w.Owner==owner&&w!=owner);
     modal.UpdateLayout();edit(modal);
     if(modal.IsVisible)throw new InvalidOperationException("Expected dialog to close: "+modal.Name);
    }catch(Exception error){failure=error;if(modal!=null&&modal.IsVisible)modal.Close();}
   }));
   trigger.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   if(operation.Status==DispatcherOperationStatus.Pending){operation.Abort();throw new InvalidOperationException("Expected dialog for "+trigger.Name);}
   Pump();if(failure!=null)throw new Exception("Modal "+trigger.Name,failure);
  }
  static ListBoxItem ProviderRow(DependencyObject root,string role,int index){
   return FindIn<ListBox>(root,role+"ProviderList").Items.OfType<ListBoxItem>().Where(i=>i.Tag is TextProviderSettings).ElementAt(index);
  }
  static void Browse(DependencyObject root,string role,int index){ProviderRow(root,role,index).IsSelected=true;Pump();}
  static void EditModel(DependencyObject root,string role,string model,Action<Window> edit){
   var entry=model==null?FindIn<Button>(root,"Custom"+role+"Model"):FindIn<Button>(FindIn<ListBox>(root,role+"ProviderModels").Items.OfType<ListBoxItem>().Single(x=>(string)x.Tag==model),"EditConfiguredModel");
   Interact(entry,edit);
  }
  static void StoreModel(DependencyObject root,string role,string existing,string id,string alias){
   EditModel(root,role,existing,modal=>{FindIn<TextBox>(modal,role+"ProviderNewModel").Text=id;FindIn<TextBox>(modal,role+"ModelDisplayName").Text=alias;Press(modal,"Add"+role+"Model");});
  }
  static void Activate(DependencyObject root,string role,string id){FindIn<ListBox>(root,role+"ProviderModels").SelectedValue=id;Pump();}
  static void EditConnection(DependencyObject root,string role,int index,Action<Window> edit){Interact(FindIn<Button>(ProviderRow(root,role,index),"Edit"+role+"Provider"),edit);}
  static void ChooseProvider(DependencyObject root,string brand,string capture=null,string addName="AddTextProvider",Action<Window> configure=null){
   var add=FindIn<Button>(root,addName);
   Interact(add,picker=>{
    if(capture!=null)Capture(picker,capture);
    var button=FindIn<Button>(picker,"ChooseProvider_"+brand);
    if(button==null)throw new Exception("Missing preset "+brand);
    if(brand!="system")Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate{
     var modal=Application.Current.Windows.OfType<Window>().Last(w=>w.IsVisible&&w.Owner==Window.GetWindow(add));
     try{modal.UpdateLayout();if(configure!=null)configure(modal);
         if(modal.IsVisible){var save=All<Button>(modal).FirstOrDefault(x=>x.Name.EndsWith("ConfirmConnection"));if(save!=null)save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));else modal.DialogResult=true;}
         if(modal.IsVisible)throw new InvalidOperationException("Expected provider dialog to close: "+modal.Name);}
     catch(Exception ex){modalFailure=ex;if(modal.IsVisible)modal.Close();}
    }));
    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   });
   if(modalFailure!=null){var error=modalFailure;modalFailure=null;throw error;}
  }
  static Exception modalFailure;
  static System.Collections.Generic.IEnumerable<T> All<T>(DependencyObject root)where T:DependencyObject{
   if(root is T)yield return (T)root;
   for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
  }
  static int passed;
  [STAThread] public static int Main(string[] args)
  {
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
   // Raised test events must resume on the same dispatcher as real WPF input.
   System.Threading.SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
   string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"provider-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
   PetWindow pet=null;SettingsWindow window=null;
   try {
    CheckCodexProvider(folder);
    if(args.Contains("--codex-only"))return 0;
    CheckAudioPages(folder);
    CheckLastSystemVoiceRemoval(folder);
    if(!args.Contains("--without-device-playback"))CheckSeparateVoiceTests(folder);
    else Console.WriteLine("INFO device playback/Live preview is excluded by explicit fixture mode; no real audio acceptance is claimed.");
    CheckCatalog(folder);
    CheckCatalogLifecycle();
    CheckCatalogInvalidation();
    CheckNewProviderFlow(folder);
    var cfg=new PetSettings{GreetingEnabled=false,AutoUpdate=false,FollowCursor=false,HideOnFullscreen=false,SaveChatHistory=false};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
    cfg.Text=new ConnectionSettings{BaseUrl="https://first.example/v1",Model="first-a",ApiKey="first-secret"};
    var store=new SettingsStore(Path.Combine(folder,"settings.json"));pet=new PetWindow(null,cfg,store,null);pet.Show();window=new SettingsWindow(pet);window.Show();window.SelectAiSection(0);Pump();
    Check(Find<ListBox>(window,"TextProviderList").Items.Count==1,"legacy provider shown");
    EditConnection(window,"Text",0,modal=>{FindIn<TextBox>(modal,"TextServiceConnectionName").Text="Primary";Press(modal,"TextServiceConfirmConnection");});
    StoreModel(window,"Text",null,"first-b","深度思考");Activate(window,"Text","first-b");
    ChooseProvider(window,"custom",configure:modal=>{
     FindIn<TextBox>(modal,"TextServiceConnectionName").Text="Secondary";FindIn<TextBox>(modal,"TextServiceUrl").Text="https://second.example/v1";FindIn<PasswordBox>(modal,"TextServiceKey").Password="second-secret";
    });StoreModel(window,"Text",null,"second-a","");Activate(window,"Text","second-a");
    var editor=FindEditor(window);Browse(window,"Text",0);
    Check(editor.Preview().Model=="first-b"&&editor.Preview().ApiKey=="first-secret","browsing restores the first provider's independent model and secret");
    Browse(window,"Text",1);EditConnection(window,"Text",1,modal=>{
     FindIn<CheckBox>(modal,"TextServiceProxy").IsChecked=true;FindIn<TextBox>(modal,"TextServiceProxyAddress").Text="unfinished proxy";
     Press(modal,"TextServiceConfirmConnection");Check(modal.IsVisible,"invalid proxy keeps connection modal open");
     FindIn<TextBox>(modal,"TextServiceProxyAddress").Text="127.0.0.1:7890";Press(modal,"TextServiceConfirmConnection");
    });Click(window,"SaveConnections");
    Check(pet.Settings.TextProviders.Count==2&&pet.Settings.Text.Model=="second-a"&&pet.Settings.Text.ApiKey=="second-secret"&&!window.HasUnsavedEdits,"saving applies the chosen model and matching credentials");
    StoreModel(window,"Text",null,"second-pending","待保存模型");pet.Settings.SelectTextModel(pet.Settings.TextProviders[0].Id,"first-b");window.RefreshTextProviders();Pump();
    Browse(window,"Text",0);Browse(window,"Text",1);Check(editor.ReadProviders()[1].DisplayName("second-pending")=="待保存模型"&&window.HasUnsavedEdits,"external model changes and browsing preserve staged model identity and alias");
    ClickRemoveModel(window,"second-pending");Click(window,"SaveConnections");
    pet.Settings.SelectTextModel(pet.Settings.TextProviders[0].Id,"first-b");window.RefreshTextProviders();Pump();
    Check(editor.SelectedProviderId==pet.Settings.ActiveTextProviderId&&!window.HasUnsavedEdits,"external selection refreshes a clean editor");
    Browse(window,"Text",0);StoreModel(window,"Text","first-b","first-b","长文思考");pet.Settings.SelectTextModel(pet.Settings.TextProviders[1].Id,"second-a");window.RefreshTextProviders();
    Check(editor.ReadProviders()[0].DisplayName("first-b")=="长文思考"&&window.HasUnsavedEdits,"external selection preserves an edited model alias");Click(window,"SaveConnections");
    Browse(window,"Text",1);Activate(window,"Text","second-a");Click(window,"SaveConnections");
    var saved=store.Load();Check(saved.TextProviders.Count==2&&saved.TextProviders[0].Models.Count==2&&saved.TextProviders[1].Connection.ApiKey=="second-secret","both independent services persisted");
    window.Close();window=new SettingsWindow(pet);window.Show();window.SelectAiSection(0);Pump();editor=FindEditor(window);Check(editor.SelectedProviderId==saved.ActiveTextProviderId,"reopen restores active provider");
    Capture(window,Path.Combine(folder,"providers-normal.png"));Browse(window,"Text",0);Activate(window,"Text","first-b");
    window.Width=700;window.Height=430;Pump();Check(Inside(Find<Button>(window,"SaveConnections"),window)&&Inside(Find<Button>(window,"AiLiveTab"),window),"minimum window retains save action and capability navigation");
    Capture(window,Path.Combine(folder,"providers-minimum.png"));window.Width=960;window.Height=790;Pump();
    ClickRemoveModel(window,"first-b");Check(window.HasUnsavedEdits&&store.Load().TextProviders[0].Models.Contains("first-b"),"model removal remains a draft until save");Click(window,"SaveConnections");
    Check(pet.Settings.Text.Model=="first-a"&&pet.Settings.TextProviders[0].Models.Count==1,"removing active model falls back within its provider");
    Interact(FindIn<Button>(ProviderRow(window,"Text",1),"RemoveTextProvider"),modal=>modal.DialogResult=true);Click(window,"SaveConnections");
    Check(pet.Settings.TextProviders.Count==1&&pet.Settings.Text.ApiKey=="first-secret","removing secondary provider retains the primary key");
    string remainingId=pet.Settings.TextProviders[0].Id;Browse(window,"Text",0);ClickRemoveModel(window,"first-a");Click(window,"SaveConnections");
    var latest=store.Load();var remaining=latest.TextProviders.Single();Check(remaining.Id==remainingId&&remaining.Connection.ApiKey=="first-secret"&&remaining.Models.Count==0&&latest.Text.Model=="","deleting last model preserves its provider without a phantom selection");
    Console.WriteLine("ProviderUiSmoke: "+passed+" passed; previews: "+folder);return 0;
   }catch(Exception e){Console.WriteLine("FAIL "+e);return 1;}
   finally{if(window!=null)window.Close();if(pet!=null)pet.Close();Pump();app.Shutdown();}
  }
  static void ClickRemoveModel(SettingsWindow window,string model)
  {
   var list=Find<ListBox>(window,"TextProviderModels");
   var row=list.Items.Cast<ListBoxItem>().Single(item=>(string)item.Tag==model);
   var button=FindIn<Button>(row,"RemoveConfiguredModel");
   Check(button!=null && button.IsVisible && button.IsEnabled,"configured model has its own visible remove button");
   Interact(button,modal=>modal.DialogResult=true);
  }
  static T Find<T>(SettingsWindow window,string name)where T:FrameworkElement{
   window.UpdateLayout();var found=FindIn<T>(window,name);if(found==null)throw new Exception("Missing "+name);return found;
  }
  static void CheckCatalog(string folder)
  {
   using(var server=new ApiTests.Fixture("{\"data\":[{\"id\":\"remote-b\"},{\"id\":\" remote-a \"},{\"id\":\"remote-a\"}]}"))
   {
    var cfg=new PetSettings{Text=new ConnectionSettings{BaseUrl=server.Url+"/v1/chat/completions",Model="manual-model",ApiKey="catalog-test-key"}};
    var editor=new TextProviderEditor(cfg);var host=new Window();Ui.Window(host,"模型列表测试",740,800);host.Content=Ui.Scroll(editor);
    try {
     host.Show();Pump();var search=FindIn<TextBox>(editor,"TextModelSearch");Check(search!=null,"model list exposes a search field");
     Until(()=>FindIn<ListBox>(editor,"DiscoveredTextModels")!=null && FindIn<ListBox>(editor,"DiscoveredTextModels").Items.Count==2);
     Check(server.Headers.StartsWith("GET /v1/models ") && server.Authorization=="Bearer catalog-test-key","configured provider automatically retrieves its model list without a selected remote model");
     var list=FindIn<ListBox>(editor,"TextProviderModels");Check(list.Items.Count==1,"fetching lists candidates without automatically adding models");
     Check(FindCheckBox(FindIn<ListBox>(editor,"DiscoveredTextModels"))==null && FindIn<Button>(editor,"AddSelectedTextModels")==null,"discovery has no checkbox or bulk-add control");
     AddDiscovered(editor);Check(list.Items.Count==2,"one plus click adds exactly one model");AddDiscovered(editor);
     Check(list.Items.Count==3,"multiple fetched models can be explicitly selected and added while the manual model survives");
     list.SelectedValue="remote-b";StoreModel(editor,"Text","remote-b","remote-b","深度思考");
     search.Text="深度";Pump();Check(list.Items.Count==1 && (string)((ListBoxItem)list.Items[0]).Tag=="remote-b","model search matches a custom Chinese alias");
     search.Text="remote-a";Pump();Check(list.Items.Count==1 && editor.Preview().Model=="remote-b","filtering never changes the active model");
     search.Text="nothing-matches";Pump();Check(list.Items.Count==0 && FindIn<TextBlock>(editor,"TextModelsEmpty").IsVisible,"empty search has a visible recovery hint");
     search.Text="";Pump();Capture(host,Path.Combine(folder,"models-auto-fetched.png"));
     var providers=editor.ReadProviders();Check(providers[0].Models.Count==3 && providers[0].DisplayName("remote-b")=="深度思考","fetched models and personal aliases remain saveable");
     Activate(editor,"Text","manual-model");Check(editor.Read().Model=="manual-model","explicit selection updates current model");
     ChooseProvider(editor,"deepseek",configure:modal=>FindIn<TextBox>(modal,"TextServiceUrl").Text="https://my-gateway.example/v1");
     Check(editor.ReadProviders()[1].BrandId=="deepseek" && FindIn<Image>(editor,"ProviderLogo_deepseek")!=null,"preset name and logo survive a custom gateway");
     EditConnection(editor,"Text",1,modal=>{FindIn<TextBox>(modal,"TextServiceConnectionName").Text="Enterprise gateway";Press(modal,"TextServiceConfirmConnection");});
     Browse(editor,"Text",0);Browse(editor,"Text",1);Check(editor.ReadProviders()[1].Name=="Enterprise gateway"&&editor.ReadProviders()[1].BrandId=="deepseek","edited brand alias survives navigation");
    } finally{host.Close();Pump();}
   }
  }
  static TextProviderEditor FindEditor(DependencyObject root){return All<TextProviderEditor>(root).First();}
  static T FindIn<T>(DependencyObject root,string name)where T:FrameworkElement{var e=root as UIElement;if(e!=null)e.UpdateLayout();return All<T>(root).FirstOrDefault(x=>x.Name==name);}
  static void CheckCatalogLifecycle()
  {
   foreach(bool delayed in new[]{false,true})
   using(var server=new ApiTests.Fixture(delayed?"{\"data\":[{\"id\":\"late-model\"}]}":"private-body-secret",delayed?200:401))
   {
    server.DelayMilliseconds=delayed?1800:0;
    var cfg=new PetSettings{Text=new ConnectionSettings{BaseUrl=server.Url+"/v1",Model="manual-model",ApiKey="local-test-key"}};
    var editor=new TextProviderEditor(cfg);var host=new Window();Ui.Window(host,"模型列表生命周期测试",740,760);host.Content=Ui.Scroll(editor);
    try {
     host.Show();Until(()=>server.Path!=null);
     if(delayed)
     {
      ChooseProvider(editor,"custom");
      var end=DateTime.UtcNow.AddSeconds(2.2);while(DateTime.UtcNow<end)Pump();
      Check(FindIn<ListBox>(editor,"TextProviderModels").Items.Count==0 && editor.ReadProviders()[0].Models.Count==1,"late model response cannot mutate a newly selected provider or its previous draft");
      FindIn<ListBox>(editor,"TextProviderList").SelectedIndex=0;
      Until(()=>FindIn<ProgressBar>(editor,"TextModelsLoading").Visibility==Visibility.Visible);
      Check(true,"returning to the cancelled provider automatically retries its model request");
     }
     else
     {
      Until(()=>FindIn<TextBlock>(editor,"TextProviderNotice").Text.Contains("401"));
      Check(FindIn<ListBox>(editor,"TextProviderModels").Items.Count==1 && !FindIn<TextBlock>(editor,"TextProviderNotice").Text.Contains("private-body-secret") && FindIn<Button>(editor,"FetchTextModels").IsEnabled,"fetch failure preserves manual models and offers retry without exposing the response body");
     }
    }finally{host.Close();Pump();}
   }
  }
  static CheckBox FindCheckBox(DependencyObject root){if(root is CheckBox)return (CheckBox)root;foreach(object child in LogicalTreeHelper.GetChildren(root)){var node=child as DependencyObject;if(node!=null){var found=FindCheckBox(node);if(found!=null)return found;}}return null;}
  static void Until(Func<bool> done){var end=DateTime.UtcNow.AddSeconds(6);while(!done() && DateTime.UtcNow<end)Pump();Check(done(),"automatic model request completes");}
  static void CheckCatalogInvalidation()
  {
   using(var first=new ApiTests.Fixture("{\"data\":[{\"id\":\"old-candidate\"}]}"))
   using(var second=new ApiTests.Fixture("private-error",401))
   {
    var cfg=new PetSettings{Text=new ConnectionSettings{BaseUrl=first.Url+"/v1",Model="manual-model",ApiKey="test-key"}};
    var editor=new TextProviderEditor(cfg);var host=new Window();Ui.Window(host,"候选列表切换测试",740,760);host.Content=Ui.Scroll(editor);
    try {
     host.Show();Until(()=>FindIn<ListBox>(editor,"DiscoveredTextModels").Items.Count==1);
     Check(FindIn<Button>((ListBoxItem)FindIn<ListBox>(editor,"DiscoveredTextModels").Items[0],"AddDiscoveredModel")!=null,"candidate has an individual add action");
     EditConnection(editor,"Text",0,modal=>{
      FindIn<TextBox>(modal,"TextServiceUrl").Text=second.Url+"/v1";Check(FindIn<PasswordBox>(modal,"TextServiceKey").Password=="","cross-origin endpoint edit clears old key");
      FindIn<PasswordBox>(modal,"TextServiceKey").Password="replacement-key";Press(modal,"TextServiceConfirmConnection");
     });
     Check(FindIn<ListBox>(editor,"DiscoveredTextModels").Items.Count==0,"changing a connection immediately clears old candidates and checked selections");
     Until(()=>FindIn<TextBlock>(editor,"TextProviderNotice").Text.Contains("401"));
     Check(editor.ReadProviders()[0].Models.Count==1,"a failed replacement endpoint cannot add stale candidates");
    }finally{host.Close();Pump();}
   }
  }
  static void CheckCodexProvider(string folder)
  {
   var config=new PetSettings {GreetingEnabled=false,AutoUpdate=false,ReadReplies=false,FollowCursor=false,Wander=false};
   foreach(string hotkey in config.Hotkeys.Keys.ToArray())config.Hotkeys[hotkey]="";
   config.Text=new ConnectionSettings {BaseUrl="http://127.0.0.1:1/v1",Model="ordinary"};
   var store=new SettingsStore(Path.Combine(folder,"codex-provider.json"));
   var pet=new PetWindow(null,config,store,null);var window=new SettingsWindow(pet);
   try {
    window.Show();window.SelectAiSection(0);Pump();
    ChooseProvider(window,"codex",Path.Combine(folder,"codex-provider-picker.png"),configure:modal=>{
     var mode=FindIn<ComboBox>(modal,"CodexProxyMode");Check(mode!=null&&(string)mode.SelectedValue=="system"&&FindIn<Button>(modal,"CodexLogin").IsVisible,"Codex sign-in opens with system proxy");
     Check(!FindIn<Button>(modal,"CodexTest").IsEnabled,"unauthorized subscription cannot report successful inference");mode.SelectedValue="manual";FindIn<TextBox>(modal,"CodexProxyAddress").Text="127.0.0.1:9876";
    });
    Click(window,"SaveConnections");
    var saved=pet.Settings.TextProviders.Single(p=>p.BrandId=="codex");
    Check(saved.Connection.OAuthProxyMode=="manual" && saved.Connection.ProxyAddress=="127.0.0.1:9876" && saved.Connection.ApiKey.Length==0,"Codex save preserves scoped proxy without an API key");
    Check(pet.Settings.Text.Model=="ordinary" && pet.Settings.ActiveTextProviderId!=saved.Id,"ordinary chat keeps its configured provider");
    window.Close();window=new SettingsWindow(pet);window.Show();window.SelectAiSection(0);
    EditConnection(window,"Text",1,modal=>{Check((string)FindIn<ComboBox>(modal,"CodexProxyMode").SelectedValue=="manual","Codex proxy mode survives reopen");Capture(modal,Path.Combine(folder,"codex-provider-connection.png"));modal.DialogResult=false;});
   }finally{window.Close();pet.Close();Pump();}
  }
  static void CheckNewProviderFlow(string folder)
  {
   using(var first=new ApiTests.Fixture("{\"data\":[{\"id\":\"manual-first\"}]}"))
   using(var server=new ApiTests.Fixture("{\"data\":[{\"id\":\"model-alpha\"},{\"id\":\"model-beta\"}]}"))
   {
    var cfg=new PetSettings{GreetingEnabled=false,AutoUpdate=false,FollowCursor=false,Wander=false,HideOnFullscreen=false,SaveChatHistory=false,ReadReplies=false};foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
    cfg.Text=new ConnectionSettings{BaseUrl=first.Url+"/v1",Model="manual-first",ApiKey="first-secret"};
    var store=new SettingsStore(Path.Combine(folder,"new-provider-settings.json"));var pet=new PetWindow(null,cfg,store,null);var window=new SettingsWindow(pet);
    try
    {
     store.Save(cfg);pet.Show();window.Show();window.SelectAiSection(0);Pump();
     ChooseProvider(window,"deepseek",Path.Combine(folder,"provider-picker.png"),configure:modal=>{
      FindIn<TextBox>(modal,"TextServiceUrl").Text=server.Url+"/v1";FindIn<PasswordBox>(modal,"TextServiceKey").Password="new-provider-secret";
     });
     Check(server.Path==null,"a new connection waits for an explicit model fetch");
     Browse(window,"Text",0);Console.WriteLine("INFO adding a custom model to the original provider");
     StoreModel(window,"Text",null,"other-provider-draft","");Browse(window,"Text",1);
     Console.WriteLine("INFO fetching models for the new provider");
     Click(window,"FetchTextModels");Until(()=>Find<ListBox>(window,"DiscoveredTextModels").Items.Count==2);
     var before=store.Load();Check(before.TextProviders.Count==1&&before.TextProviders[0].Models.SequenceEqual(new[]{"manual-first"}),"fetch leaves all persisted providers untouched");
     Check(server.Authorization=="Bearer new-provider-secret","explicit model fetch uses staged provider credentials");
     Capture(window,Path.Combine(folder,"models-select.png"));AddDiscovered(window);AddDiscovered(window);Activate(window,"Text","model-beta");
     Click(window,"SaveConnections");var saved=store.Load();var active=saved.TextProviders.Single(p=>p.Id==saved.ActiveTextProviderId);
     Check(active.BrandId=="deepseek"&&active.Connection.ApiKey=="new-provider-secret"&&active.Models.Contains("model-alpha")&&saved.Text.Model=="model-beta"&&!File.ReadAllText(Path.Combine(folder,"new-provider-settings.json")).Contains("new-provider-secret"),"save encrypts key and applies chosen remote model");
     Check(saved.TextProviders[0].Models.Contains("other-provider-draft"),"global save includes earlier staged models atomically");
    }
    finally{window.Close();pet.Close();Pump();}
   }
  }
  static void CheckAudioPages(string folder)
  {
   var cfg=new PetSettings{UseCloudVoice=true,GreetingEnabled=false,AutoUpdate=false,SaveChatHistory=false};
   var store=new SettingsStore(Path.Combine(folder,"audio-settings.json"));var pet=new PetWindow(null,cfg,store,null);var window=new SettingsWindow(pet);
   try{
    window.Show();window.SelectAiSection(0);Pump();Check(window.FindControl("PreviewSpeech")==null&&window.FindControl("PreviewLive")==null,"chat page has no media test actions");
    for(int index=1;index<=3;index++){
     string role=index==1?"Asr":index==2?"Speech":"Live",kind=index==1?"asr":index==2?"speech":"live",prefix=index==1?"Transcription":index==2?"Speech":"LiveService";
     string model=index==1?"mimo-v2.5-asr":index==2?"mimo-v2.5-tts":"gemini-3.8-live";
     window.SelectAiSection(index);Pump();ChooseProvider(window,index==3?"gemini_live":"mimo",Path.Combine(folder,kind+"-picker.png"),"Add"+role+"Provider",modal=>{
      FindIn<TextBox>(modal,prefix+"ConnectionName").Text="Service "+role;FindIn<TextBox>(modal,prefix+"Url").Text=index==3?"wss://127.0.0.1:1/ws":"http://127.0.0.1:1/v1";FindIn<PasswordBox>(modal,prefix+"Key").Password="audio-provider-secret";
     });
     Check(Find<ListBox>(window,role+"ProviderModels").Items.OfType<ListBoxItem>().Any(i=>(string)i.Tag==model)&&Find<TextBox>(window,role+"ModelSearch").IsVisible,role+" preset populates searchable model list");
     Activate(window,role,model);
     if(index!=1)EditModel(window,role,model,modal=>{FindIn<ComboBox>(modal,role+"ModelVoice").Text="voice-"+kind;Press(modal,"Add"+role+"Model");});
     Click(window,"SaveConnections");Capture(window,Path.Combine(folder,kind+"-configured.png"));
     var saved=store.Load();var group=saved.AudioProviders[kind];var active=group.Providers.Single(p=>p.Id==group.ActiveProviderId);
     Check(active.Name=="Service "+role&&active.Connection.Model==model&&active.Connection.ApiKey=="audio-provider-secret"&&!File.ReadAllText(Path.Combine(folder,"audio-settings.json")).Contains("audio-provider-secret"),role+" saved independent credentials and encrypted storage");
     if(index!=1)Check(active.ModelVoices[model]=="voice-"+kind,role+" retains per-model voice");
    }
    window.Close();window=new SettingsWindow(pet);window.Show();
    for(int index=1;index<=3;index++){window.SelectAiSection(index);Pump();var role=index==1?"Asr":index==2?"Speech":"Live";Check(FindEditor(window).ReadConnectionProvider().Name=="Service "+role&&!window.HasUnsavedEdits,"reopen restores active audio provider cleanly: "+role);}
   }finally{window.Close();pet.Close();Pump();}
  }
  static void CheckLastSystemVoiceRemoval(string folder)
  {
   var settings=new PetSettings{UseCloudVoice=false,Speech=new ConnectionSettings(),GreetingEnabled=false,AutoUpdate=false,SaveChatHistory=false};
   settings.AudioProviders.Remove("speech");
   var store=new SettingsStore(Path.Combine(folder,"remove-local.json"));store.Save(settings);
   var pet=new PetWindow(null,settings,store,null);var window=new SettingsWindow(pet);
   try{
    window.Show();window.SelectAiSection(2);Pump();
    var editor=FindEditor(window);
    var system=FindIn<ListBox>(window,"SpeechProviderList").Items.OfType<ListBoxItem>().Single(i=>i.Tag is TextProviderSettings && ((TextProviderSettings)i.Tag).Connection.Protocol=="system-speech");
    Interact(FindIn<Button>(system,"RemoveSpeechProvider"),dialog=>dialog.DialogResult=true);
    Click(window,"SaveConnections");
    var saved=store.Load();var reopened=new TextProviderEditor(saved,"speech");
    Check(!reopened.ReadProviders().Any(p=>p.Connection.Protocol=="system-speech") && String.IsNullOrEmpty(reopened.Read().Model),"explicit removal of the sole system voice persists across reopen without selecting any remote model");
    ChooseProvider(window,"system",addName:"AddSpeechProvider",configure:null);
    Check(editor.ReadProviders().Any(p=>p.Connection.Protocol=="system-speech"),"the local speech preset can be added again");
   }finally{window.Close();pet.Close();Pump();}
  }
  static void CheckSeparateVoiceTests(string folder)
  {
   using(var tts=new ApiTests.Fixture(WaveData.EncodePcm(new byte[3200]),"audio/wav"))
   using(var liveServer=new LiveTests.WebSocketFixture(false)){
    var cfg=new PetSettings{GreetingEnabled=false,AutoUpdate=false,SaveChatHistory=false,UseCloudVoice=true,VoiceName="alloy",LiveVoice="Kore",Text=new ConnectionSettings{BaseUrl="invalid-text-draft"},Speech=new ConnectionSettings{BaseUrl=tts.Url+"/v1",Model="tts-1",ApiKey="tts-only-key",Protocol="openai"},Live=new ConnectionSettings{BaseUrl=liveServer.Url,Model="live-fixture-model",ApiKey="live-only-key",Protocol="gemini-live"}};
    foreach(string key in cfg.Hotkeys.Keys.ToArray())cfg.Hotkeys[key]="";
    var pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(folder,"voice-test-settings.json")),null);var window=new SettingsWindow(pet);var mic=new TestLiveMic();var output=new TestLiveOutput();
    var session=new GeminiLiveSession(()=>new GeminiLiveSocket(),()=>mic,()=>output);
    typeof(PetWindow).GetField("live",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance).SetValue(pet,session);
    try{
     window.Show();window.SelectAiSection(2);Pump();
     EditModel(window,"Speech","tts-1",modal=>{Press(modal,"PreviewSpeech");Until(()=>window.Page.GuideSpeechTestRevision>0);Check(window.Page.GuideSpeechTestSucceeded,"local TTS fixture plays using model draft");modal.DialogResult=false;});
     Check(tts.Path=="/v1/audio/speech"&&tts.Authorization=="Bearer tts-only-key"&&tts.Body.Contains("tts-1")&&liveServer.Setup==null&&!mic.Started,"speech preview calls only its own HTTP endpoint");
     window.SelectAiSection(3);Pump();
     EditModel(window,"Live","live-fixture-model",modal=>{Press(modal,"PreviewLive");Until(()=>mic.Disposed&&output.Disposed);modal.DialogResult=false;});
     Check(liveServer.Setup!=null&&liveServer.Setup.Contains("models/live-fixture-model")&&liveServer.Setup.Contains("Kore")&&!session.IsActive,"Live probe performs authenticated setup and releases devices");
    }finally{window.Close();pet.Close();Pump();}
   }
  }
  sealed class TestLiveMic:IPcmMicrophone{public event Action<byte[]> PcmAvailable;public event Action<string> Failed{add{}remove{}}public bool Started,Disposed;public void Start(){Started=true;}public void Emit(byte[] data){if(PcmAvailable!=null)PcmAvailable(data);}public void Dispose(){Disposed=true;}}
  sealed class TestLiveOutput:ILiveAudioOutput{public int Chunks;public bool Disposed;public void Enqueue(byte[] data,int rate){Chunks++;}public void Interrupt(){}public void SetVolume(int volume){}public void Dispose(){Disposed=true;}}
  static void Click(SettingsWindow w,string name){if(name=="AddTextProvider"){ChooseProvider(w,"custom");return;}Find<Button>(w,name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
   var owner=(PetWindow)typeof(SettingsPage).GetField("pet",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(w.Page);
   var pending=(System.Threading.Tasks.Task<bool>)typeof(PetWindow).GetField("explicitSettingsSave",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(owner);
   if(pending!=null){var deadline=DateTime.UtcNow.AddSeconds(15);while(!pending.IsCompleted){if(DateTime.UtcNow>deadline)throw new TimeoutException("settings save did not complete");Pump();System.Threading.Thread.Sleep(1);}pending.GetAwaiter().GetResult();Pump();}}
  static void Check(bool ok,string name){if(!ok)throw new Exception(name);passed++;Console.WriteLine("PASS "+name);}
  static bool Inside(FrameworkElement e,Window w){Rect r=e.TransformToAncestor(w).TransformBounds(new Rect(e.RenderSize));return e.IsVisible && r.Left>=0 && r.Top>=0 && r.Right<=w.ActualWidth && r.Bottom<=w.ActualHeight;}
  static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
  static void Capture(Window w,string path){var bitmap=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(w);using(var stream=File.Create(path)){var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));png.Save(stream);}}
 }
}

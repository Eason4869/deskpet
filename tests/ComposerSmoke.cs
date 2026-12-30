using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
    public static class ComposerSmoke
    {
        static int passed;static string folder;
        [StructLayout(LayoutKind.Sequential)] struct NativePoint{public int X,Y;}
        [StructLayout(LayoutKind.Sequential)] struct MouseInput{public int X,Y;public uint Data,Flags,Time;public UIntPtr Extra;}
        [StructLayout(LayoutKind.Sequential)] struct NativeInput{public uint Type;public MouseInput Mouse;}
        [DllImport("user32.dll",SetLastError=true)] static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,NativeInput[] inputs,int size);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(NativePoint point);
        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        [STAThread] public static int Main(string[] args)
        {
            bool nativeDrag=args.Length==1 && args[0]=="--native-drag",placeholderOnly=args.Length==1 && args[0]=="--placeholder-only",
                followOnly=args.Length==1 && args[0]=="--follow-reply",dark=args.Length==1 && args[0]=="--dark",thinkingPreview=args.Length==1 && args[0]=="--thinking-preview";
            if(args.Length>0 && !nativeDrag && !placeholderOnly && !followOnly && !dark && !thinkingPreview){Console.Error.WriteLine("Usage: ComposerSmoke.exe [--native-drag|--placeholder-only|--follow-reply|--dark|--thinking-preview]");return 2;}
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};PetWindow pet=null;
            try
            {
                folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"composer-smoke-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
                var cfg=new PetSettings{AgentEnabled=false,ReadReplies=false,AutoUpdate=false,FollowCursor=false,Wander=false,GreetingEnabled=false,HideOnFullscreen=false,Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="fixture"}};
                if(dark)cfg.ThemeMode="dark";
                if(followOnly){cfg.Text.StreamReplies=true;cfg.ShowPredictedMessages=false;}
                if(thinkingPreview){cfg.Text=new ConnectionSettings{BaseUrl="https://api.xiaomimimo.com/v1",Model="mimo-v2.6-pro",Protocol="openai"};cfg.ThinkingStrengthOptions="none,low,medium,high,ultra";cfg.ThinkingStrength="high";}
                cfg.EnsureTextProviders();if(thinkingPreview){cfg.TextProviders[0].ModelDisplayNames["mimo-v2.6-pro"]="MiMo V2.6 Pro";cfg.TextProviders[0].Models.Add("mimo-v2.6-flash");cfg.TextProviders[0].ModelDisplayNames["mimo-v2.6-flash"]="MiMo V2.6 Flash";}string alias="深度思考";cfg.TextProviders[0].ModelDisplayNames["fixture"]=alias;string longModel="second-provider/very-long-model-name-with-thinking-and-multimodal-capabilities-2026-10";
                cfg.TextProviders.Add(new TextProviderSettings{Id="second",Name="另一个服务商",Connection=new ConnectionSettings{BaseUrl="http://127.0.0.1:2/v1",ApiKey="fixture-secret",Model=longModel},Models=new List<string>{longModel,"short-model"},ModelDisplayNames=new Dictionary<string,string>{{longModel,alias}}});
                pet=new PetWindow(null,cfg,new SettingsStore(Path.Combine(folder,"settings.json")),null);var api=new Api();var session=new ConversationSession(api,new Speech(),()=>null);session.SelectPersona(pet.Skin.Id);typeof(PetWindow).GetField("conversation",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,session);
                if(followOnly)for(int index=0;index<9;index++)
                    session.History.Commit("历史问题 "+index,String.Concat(Enumerable.Repeat("历史回复正文，用于构造足够长的可滚动区域。\n\n",8)));
                cfg.Transcription=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="asr-fixture"};Recorder recorder=null;var dictationApi=new Api();var dictation=new DictationSession(dictationApi,()=>recorder=new Recorder(),()=>cfg);typeof(PetWindow).GetField("dictation",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,dictation);
                pet.Show();var fixtureChat=new ChatWindow(pet);typeof(PetWindow).GetField("chat",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,fixtureChat);fixtureChat.Show();var sharedQuick=new QuickChatWindow(pet);typeof(PetWindow).GetField("quick",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,sharedQuick);sharedQuick.Closed+=delegate{typeof(PetWindow).GetField("quick",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,null);};sharedQuick.Show();Pump(.2);
                var chat=app.Windows.OfType<ChatWindow>().Single();var quick=app.Windows.OfType<QuickChatWindow>().Single();
                Check(pet.Resources[typeof(ToolTip)] is Style && sharedQuick.Resources[typeof(ToolTip)] is Style && chat.Resources[typeof(ToolTip)] is Style,"pet and both chat windows install the dark tooltip style from first launch");
                if(thinkingPreview){ThinkingPreview(chat,pet);Console.WriteLine("Thinking strength UI: "+passed+" passed; screenshots: "+folder);return 0;}
                if(followOnly){CheckReplyFollowing(chat,api,session);CheckReplyFollowing(quick,api,session);Console.WriteLine("Reply following: "+passed+" passed");return 0;}
                if(placeholderOnly){pet.HidePet();PlaceholderSmoke(chat,quick);Console.WriteLine("Placeholder smoke: "+passed+" passed; screenshots: "+folder);return 0;}
                chat.Show();var initialInput=Find<MarkdownEditor>(chat,"MessageInput");initialInput.Text="before switch";Click(Find<Button>(chat,"SendMessage"));Until(()=>api.Requests.Count==1);
                SelectModel(quick,pet,"second",longModel);initialInput.Text="queued after switch";Click(Find<Button>(chat,"SendMessage"));
                Check(api.Requests[0].Model=="fixture" && api.Requests[0].BaseUrl=="http://127.0.0.1:1/v1","switching providers leaves the running request snapshot unchanged");
                string modelSuffix=ThinkingStrengthSetting.Label(pet.Settings.ThinkingStrength);
                Check(Find<TextBlock>(chat,"CurrentTextModel").Text==alias && Find<TextBlock>(quick,"CurrentTextModel").Text==alias && Find<TextBlock>(chat,"CurrentThinkingStrength").Text==modelSuffix && Find<TextBlock>(quick,"CurrentThinkingStrength").Text==modelSuffix,"both windows immediately show selected Chinese model display name with a separate thinking strength label");
                api.Complete();Until(()=>api.Requests.Count==2);
                Check(api.Requests[1].Model==longModel && api.Requests[1].BaseUrl=="http://127.0.0.1:2/v1" && api.Requests[1].ApiKey=="fixture-secret","next queued request uses selected provider endpoint, model and credentials");api.Complete();Until(()=>!pet.InputQueue.IsRunning);
                var saved=new SettingsStore(Path.Combine(folder,"settings.json")).Load();Check(saved.ActiveTextProviderId=="second" && saved.Text.Model==longModel && saved.TextProviders.Single(p=>p.Id=="second").DisplayName(longModel)==alias,"model selection and Chinese display name survive settings reload");
                chat.Close();chat=new ChatWindow(pet);typeof(PetWindow).GetField("chat",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(pet,chat);chat.Show();Pump(.1);Check(Find<TextBlock>(chat,"CurrentTextModel").Text==alias,"reopened full chat retains the Chinese display name");
                quick.Hide();pet.ShowQuickChat();Pump(.1);Check(Find<TextBlock>(quick,"CurrentTextModel").Text==alias,"reopened quick chat retains the Chinese display name");
                foreach(Window window in new Window[]{chat,quick})
                {
                    window.Show();window.UpdateLayout();Pump(.1);
                    bool small=window==quick;var input=Find<MarkdownEditor>(window,small?"QuickMessageInput":"MessageInput");var button=Find<Button>(window,small?"SendQuickMessage":"SendMessage");
                    if(input==null || button==null)throw new Exception("Composer controls missing in "+window.GetType().Name+"; visible="+window.IsVisible);
                    var picker=Find<Button>(window,"TextModelPicker");var mic=Find<Button>(window,"VoiceRecord");Rect inputBounds=Bounds(input,window),pickerBounds=Bounds(picker,window),micBounds=Bounds(mic,window),sendBounds=Bounds(button,window);
                    Check(inputBounds.Bottom<=pickerBounds.Top && inputBounds.Width>pickerBounds.Width+micBounds.Width+sendBounds.Width,"full-width input stays above the toolbar");
                    Check(pickerBounds.Right<=micBounds.Left && micBounds.Right<=sendBounds.Left && Math.Abs(pickerBounds.Bottom-sendBounds.Bottom)<=5 && Math.Abs(micBounds.Bottom-sendBounds.Bottom)<1,"model optical offset stays within toolbar while microphone and blue action align");
                    input.Text="第一行，输入区域横向完整\n第二行不会被按钮遮住\n第三行保留换行";window.UpdateLayout();Check(Bounds(input,window).Bottom<=Bounds(picker,window).Top,"multiline draft never overlaps model controls");Save(window,small?"quick-model-layout.png":"chat-model-layout.png");input.Clear();
                    Check(System.Windows.Automation.AutomationProperties.GetName(picker).Contains(longModel)&&picker.ToolTip is ToolTip,"aliased picker accessible name retains the full API model ID and shows the thinking tooltip");
                    var aliasedProvider=cfg.TextProviders.Single(p=>p.Id=="second");aliasedProvider.ModelDisplayNames.Remove(longModel);pet.RefreshChatAppearance();window.UpdateLayout();Check(Find<TextBlock>(window,"CurrentTextModel").Text==longModel,"model without custom display name falls back to full ID");
                    if(!small){double previousWidth=window.Width;window.Width=520;window.UpdateLayout();Check(Bounds(picker,window).Left>=Bounds(input,window).Left-1 && Bounds(button,window).Right<=Bounds(input,window).Right+1,"long model fits minimum chat width");Save(window,"chat-model-narrow.png");window.Width=previousWidth;window.UpdateLayout();}
                    else{Check(Bounds(picker,window).Left>=Bounds(input,window).Left-1 && Bounds(button,window).Right<=Bounds(input,window).Right+1,"long model ID fits quick chat width");Save(window,"quick-model-long-id.png");}
                    aliasedProvider.ModelDisplayNames[longModel]=alias;pet.RefreshChatAppearance();window.UpdateLayout();
                    picker.Focus();picker.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),Environment.TickCount,Key.F4){RoutedEvent=Keyboard.PreviewKeyDownEvent});Pump(.05);
                    var strengthPanel=picker.ContextMenu.Items.OfType<StackPanel>().Single();var modelPicker=LogicalAll<Button>(strengthPanel).Single(b=>b.Name=="ThinkingStrengthModelPicker");var modelMenu=(ContextMenu)modelPicker.Tag;
                    if(ThinkingStrengthSetting.Supports(pet.Settings.Text)){Check(picker.ContextMenu.IsOpen,"focused model picker opens thinking controls with F4");Click(modelPicker);}
                    else Check(modelMenu.IsOpen,"focused model picker opens model choices with F4");
                    Check(modelMenu.Items.OfType<MenuItem>().Count(m=>m.Name=="SelectTextModel")==3,"menu groups configured models across both providers");Save(modelMenu,small?"quick-model-menu.png":"chat-model-menu.png");if(picker.ContextMenu.IsOpen)Save(picker.ContextMenu,small?"quick-thinking-menu.png":"chat-thinking-menu.png");modelMenu.IsOpen=false;picker.ContextMenu.IsOpen=false;
                    var aliasedItems=modelMenu.Items.OfType<MenuItem>().Where(m=>m.Header is TextBlock && ((TextBlock)m.Header).Text==alias).ToList();Check(aliasedItems.Count==2 && aliasedItems.Count(m=>m.IsChecked)==1 && (string)aliasedItems.Single(m=>m.IsChecked).Tag=="second/"+longModel,"identical Chinese aliases across providers remain distinct by provider and real model ID");
                    SaveHint(Find<Button>(window,"VoiceRecord"),small?"quick-dictation-hint.png":"chat-dictation-hint.png");
                    Check((string)button.Tag=="live" && Find<Button>(window,small?"StopQuickConversation":"StopConversation")==null,"idle composer has one live action");
                    input.Text="first";Check((string)button.Tag=="send","draft changes live action to send");Click(button);Pump(.05);
                    Check((string)button.Tag=="stop","empty busy composer shows stop");input.Text="queued";Check((string)button.Tag=="send" && button.IsEnabled,"busy composer with draft keeps send enabled");Click(button);Pump(.05);
                    Check(pet.InputQueue.Items.Count==1 && Find<Button>(window,"EditQueuedMessage")!=null && Find<Button>(window,"GuideQueuedMessage")!=null,"pending row exposes direct edit and guide actions");
                    Check(Find<Button>(small?(Window)chat:quick,"EditQueuedMessage")!=null,"both windows share queue immediately");
                    Check(!pet.CanApplyUpdate(true),"pending input blocks auto replacement");
                    Click(Find<Button>(window,"EditQueuedMessage"));var edit=Find<TextBox>(window,"QueueEditInput");edit.Text="edited while waiting";Click(Find<Button>(window,"SaveQueuedEdit"));
                    Check(pet.InputQueue.Items.Single().Text=="edited while waiting","inline queue edit updates stored entry");
                    Save(window,small?"quick-queue.png":"chat-queue.png");Click(button);Until(()=>!pet.InputQueue.IsRunning && !session.IsBusy);
                    Check(pet.InputQueue.IsPaused && pet.InputQueue.Items.Count==1,"stop pauses visible queue without discarding it");
                    Click(Find<Button>(window,"RemoveQueuedMessage"));Check(pet.InputQueue.Items.Count==0,"delete removes pending row");
                    pet.InputQueue.Resume();Pump(.1);
                    int history=session.History.Messages.Count;input.Text="已有草稿";window.UpdateLayout();Rect actionBounds=button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));Click(Find<Button>(window,"VoiceRecord"));Pump(.1);
                    var finish=Find<Button>(window,"FinishDictation");Rect finishBounds=finish.TransformToAncestor(window).TransformBounds(new Rect(finish.RenderSize));
                    Check(Math.Abs(actionBounds.X-finishBounds.X)<1 && Math.Abs(actionBounds.Y-finishBounds.Y)<1 && Math.Abs(actionBounds.Width-finishBounds.Width)<1,"blue and black action buttons retain the same position and size: "+actionBounds+" / "+finishBounds);
                    Check(dictation.IsBusy && !session.IsBusy && Find<Button>(window,"FinishDictation").IsVisible,"idle dictation opens waveform without starting AI");
                    SaveHint(Find<Button>(window,"StopDictation"),small?"quick-stop-hint.png":"chat-stop-hint.png");SaveHint(finish,small?"quick-send-hint.png":"chat-send-hint.png");
                    Save(window,small?"quick-dictation.png":"chat-dictation.png");Click(Find<Button>(window,"StopDictation"));Pump(.2);
                    Check(input.Text.Contains("已有草稿") && input.Text.Contains("识别文字") && session.History.Messages.Count==history && !dictation.IsBusy,"dictation appends to draft without sending");
                    int polishBefore=dictationApi.Requests.Count;var polish=Find<Button>(window,"PolishDictation");
                    Check(polish.IsVisible && (string)polish.Content==TextResources.Get("dictationPolish.action") && dictationApi.Requests.Count==polishBefore,"with automatic polishing off, the transcript exposes a manual action without a text request");
                    window.UpdateLayout();var polishBounds=Bounds(polish,window);var modelBounds=Bounds(picker,window);
                    Check(Math.Abs(polishBounds.Top+polishBounds.Height/2-modelBounds.Top-modelBounds.Height/2)<1,"manual polish and model picker share the same vertical center");
                    Click(polish);Until(()=>dictationApi.Requests.Count==polishBefore+1);
                    Check(polish.IsVisible && !polish.IsEnabled && (string)polish.Content==TextResources.Get("dictationPolish.busyAction"),"manual polishing shows the busy label on the same button");
                    dictationApi.Complete("润色结果");
                    Until(()=>input.Text=="已有草稿"+Environment.NewLine+"润色结果");
                    Check(dictationApi.Texts.Last()=="识别文字" && !polish.IsVisible && session.History.Messages.Count==history,"manual polish replaces only the dictated text without sending it");

                    cfg.AutoPolishDictation=true;input.Text="保留这行";Click(Find<Button>(window,"VoiceRecord"));Pump(.1);Click(Find<Button>(window,"StopDictation"));
                    Until(()=>dictationApi.Requests.Count==polishBefore+2);
                    Check(input.Text.Contains("识别文字") && polish.IsVisible && !polish.IsEnabled &&
                        (string)polish.Content==TextResources.Get("dictationPolish.busyAction"),"automatic polishing keeps the transcript visible and shows the busy label");
                    if(dark)Save(window,small?"quick-polish-dark.png":"chat-polish-dark.png");
                    input.Text="我已经自己改好了";dictationApi.Complete("迟到的结果");Pump(.2);
                    Check(input.Text=="我已经自己改好了" && !polish.IsVisible,"a late automatic polish cannot overwrite a user edit");
                    cfg.AutoPolishDictation=false;
                    input.Clear();Click(Find<Button>(window,"VoiceRecord"));Pump(.1);window.Hide();Pump(.2);window.Show();Pump(.1);
                    Check(recorder.Disposed && input.Text.Length==0 && !dictation.IsBusy,"hiding the host cancels dictation and releases microphone without filling draft");
                    input.Text="AI in progress";Click(button);Pump(.05);Click(Find<Button>(window,"VoiceRecord"));Pump(.1);
                    Check(session.IsBusy && dictation.IsBusy && Find<Button>(window,"StopDictation").IsVisible,"dictation can run while AI replies");
                    Save(window,small?"quick-dictation-busy.png":"chat-dictation-busy.png");Click(Find<Button>(window,"StopDictation"));Pump(.15);
                    Check(session.IsBusy && !dictation.IsBusy && input.Text=="识别文字","left dictation stop fills draft while AI continues");input.Clear();
                    Click(Find<Button>(window,"VoiceRecord"));Pump(.1);Click(Find<Button>(window,"FinishDictation"));Pump(.2);
                    Check(input.Text.Length==0 && pet.InputQueue.Items.Single().Text=="识别文字","right dictation arrow queues recognized text while AI is busy");Click(button);Pump(.1);Click(Find<Button>(window,"RemoveQueuedMessage"));pet.InputQueue.Resume();
                    input.Text="原草稿";Click(Find<Button>(window,"VoiceRecord"));Pump(.1);Click(Find<Button>(window,"FinishDictation"));Pump(.2);
                    Check(session.IsBusy && input.Text.Length==0 && session.History.Messages.Any(m=>m.Role=="user" && m.Content.Contains("原草稿") && m.Content.Contains("识别文字")),"idle right dictation arrow sends combined draft and transcription");Click(button);Pump(.1);pet.InputQueue.Resume();
                    int requestsBeforeFailure=api.Requests.Count;input.Text="设备故障前的草稿";Click(Find<Button>(window,"VoiceRecord"));Pump(.05);recorder.Fail();Until(()=>!dictation.IsBusy);Pump(.1);
                    var failureStatus=Find<TextBlock>(window,small?"QuickStatus":"ChatStatus");
                    Check(recorder.Disposed && failureStatus.IsVisible && failureStatus.Text.Contains("麦克风设备已断开") && input.Text=="设备故障前的草稿" && api.Requests.Count==requestsBeforeFailure,"recording device failure restores composer and shows its reason without sending or losing draft");input.Clear();

                }
                ReorderSmoke(pet,chat,quick,api);ReorderSmoke(pet,quick,chat,api);
                cfg.TextProviders.RemoveAll(provider=>provider.Id=="second");pet.RefreshChatAppearance();
                Check(Find<TextBlock>(chat,"CurrentTextModel").Text==alias&&Find<TextBlock>(quick,"CurrentTextModel").Text==alias&&
                    cfg.Text.Model=="fixture"&&cfg.Text.BaseUrl=="http://127.0.0.1:1/v1"&&String.IsNullOrEmpty(cfg.Text.ApiKey),
                    "removing the selected API provider updates both pickers and the request credentials");
                cfg.Text=new ConnectionSettings();cfg.TextProviders.Clear();pet.RefreshChatAppearance();var emptyPicker=Find<Button>(quick,"TextModelPicker");Click(emptyPicker);Pump(.05);
                var emptyPanel=emptyPicker.ContextMenu.Items.OfType<StackPanel>().Single();var emptyModelPicker=LogicalAll<Button>(emptyPanel).Single(b=>b.Name=="ThinkingStrengthModelPicker");var emptyMenu=(ContextMenu)emptyModelPicker.Tag;
                Check(Find<TextBlock>(chat,"CurrentTextModel").Text=="请选择模型"&&Find<TextBlock>(quick,"CurrentTextModel").Text=="请选择模型"&&
                    emptyMenu.Items.OfType<MenuItem>().Any(m=>m.Name=="ConfigureTextModels"&&m.IsEnabled),
                    "empty model list keeps an accessible AI settings action");emptyMenu.IsOpen=false;emptyPicker.ContextMenu.IsOpen=false;
                if(nativeDrag){cfg.Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="fixture"};quick.Hide();NativeReorderSmoke(pet,chat,api);}
                Console.WriteLine("Composer smoke: "+passed+" passed; native drag coverage: "+(nativeDrag?"PASSED":"NOT TESTED")+"; screenshots: "+folder);return 0;
            }
            catch(Exception e){Console.WriteLine(e);return 1;}
            finally{if(pet!=null)pet.Close();Pump(.3);app.Shutdown();}
        }
        [StructLayout(LayoutKind.Explicit,Size=40)]struct KeyboardEvent
        {[FieldOffset(0)]public uint Type;[FieldOffset(8)]public ushort Key;[FieldOffset(10)]public ushort Scan;[FieldOffset(12)]public uint Flags;[FieldOffset(16)]public uint Time;[FieldOffset(24)]public UIntPtr Extra;}
        [DllImport("user32.dll",EntryPoint="SendInput",SetLastError=true)]static extern uint SendKeysNative(uint count,KeyboardEvent[] inputs,int size);
        static void KeyInput(ushort key,ushort scan,uint flags)
        {if(IntPtr.Size!=8)throw new Exception("Native keyboard fixture requires x64");if(SendKeysNative(1,new[]{new KeyboardEvent{Type=1,Key=key,Scan=scan,Flags=flags}},40)!=1)throw new Exception("Native keyboard input failed");}
        static void NativeClick(Window window,FrameworkElement target)
        {
            var hwnd=new WindowInteropHelper(window).Handle;window.Activate();SetForegroundWindow(hwnd);Pump(.06);Point p=target.PointToScreen(new Point(Math.Min(25,target.ActualWidth/2),Math.Min(15,target.ActualHeight/2)));
            if(!SetCursorPos((int)Math.Round(p.X),(int)Math.Round(p.Y)))throw new Exception("SetCursorPos failed");Pump(.03);
            if(WindowFromPoint(new NativePoint{X=(int)Math.Round(p.X),Y=(int)Math.Round(p.Y)})!=hwnd)throw new Exception("Placeholder native click aborted: target is not fixture; expected="+hwnd+" foreground="+GetForegroundWindow()+" hit="+WindowFromPoint(new NativePoint{X=(int)Math.Round(p.X),Y=(int)Math.Round(p.Y)})+" point="+p+" bounds="+DesktopInterop.Bounds(hwnd));
            MouseInputEvent(2,0,0);MouseInputEvent(4,0,0);Pump(.08);
        }
        static TextBlock Placeholder(DependencyObject node)
        {var text=node as TextBlock;if(text!=null&&text.Name=="ComposerPlaceholder")return text;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++){var result=Placeholder(VisualTreeHelper.GetChild(node,i));if(result!=null)return result;}return null;}
        static void PlaceholderSmoke(Window chat,Window quick)
        {
            Point cursor=DesktopInterop.Cursor();
            try {foreach(var window in new[]{chat,quick}) {
                (window==chat?quick:chat).Hide();window.Show();window.Topmost=true;window.Activate();Pump(.15);
                string tag=window==chat?"chat":"quick";var input=Find<MarkdownEditor>(window,window==chat?"MessageInput":"QuickMessageInput");var picker=Find<Button>(window,"TextModelPicker");var hint=Placeholder(window);Check(hint!=null,"placeholder exists "+tag);
                input.Clear();NativeClick(window,picker);picker.ContextMenu.IsOpen=false;Pump(.08);
                var field=(FrameworkElement)VisualTreeHelper.GetParent(input);window.UpdateLayout();var dpi=VisualTreeHelper.GetDpi(window);Console.WriteLine("DPI native "+tag+" "+dpi.PixelsPerInchX+"x"+dpi.PixelsPerInchY);
                Check(!input.IsKeyboardFocusWithin && hint.IsVisible,"unfocused empty input shows hint "+tag);Save(window,tag+"-placeholder-empty.png");
                Console.WriteLine("TEXT rect="+input.GetRectFromCharacterIndex(0)+" hint margin="+hint.Margin+" lineheight="+hint.LineHeight+" input padding="+input.Padding);var blankBounds=new Dictionary<int,Rect>();foreach(int scale in new[]{96,120,144,192})blankBounds[scale]=GlyphBounds(field,scale,tag+"-hint-"+scale+"dpi.png");
                input.Text=hint.Text;window.UpdateLayout();Pump(.06);
                foreach(int scale in new[]{96,120,144,192}){Rect actual=GlyphBounds(field,scale,tag+"-text-"+scale+"dpi.png"),expected=blankBounds[scale];Console.WriteLine("GLYPH "+tag+" dpi="+scale+" hint="+expected+" text="+actual);Check(Math.Abs(actual.Left-expected.Left)<=1 && Math.Abs(actual.Top-expected.Top)<=1 && Math.Abs(actual.Height-expected.Height)<=1,"placeholder and actual glyph origins match at render DPI "+scale+" "+tag);}
                input.Clear();NativeClick(window,input);Check(input.IsKeyboardFocused && hint.IsVisible,"native focus preserves empty hint beside caret "+tag);
                var editorSurface=(Border)VisualTreeHelper.GetChild(input,0);Check(editorSurface.Background==Brushes.Transparent,"focused composer editor has no gray overlay "+tag);Save(window,tag+"-placeholder-focused.png");
                if(GetForegroundWindow()!=new WindowInteropHelper(window).Handle)throw new Exception("Native typing aborted: foreground is not fixture");foreach(char c in "中文输入 ABC"){KeyInput(0,c,4);KeyInput(0,c,6);}Pump(.12);Check(input.Text=="中文输入 ABC" && !hint.IsVisible,"native Unicode input displays without hint overlap "+tag);Save(window,tag+"-placeholder-typed.png");
                input.SelectAll();KeyInput(8,0,0);KeyInput(8,0,2);Pump(.1);Check(input.Text.Length==0 && input.IsKeyboardFocused && hint.IsVisible,"native clearing restores hint while focused "+tag);
                NativeClick(window,picker);picker.ContextMenu.IsOpen=false;Pump(.1);Check(hint.IsVisible,"native blur restores empty hint "+tag);Save(window,tag+"-placeholder-cleared.png");
                input.Text="第一行中文\n第二行输入\n第三行输入";window.UpdateLayout();Pump(.08);Check(!hint.IsVisible && input.GetRectFromCharacterIndex(6).Top>input.GetRectFromCharacterIndex(0).Top,"multiline text stays unobstructed "+tag);Save(window,tag+"-placeholder-multiline.png");input.Clear();
            }}finally{MouseInputEvent(4,0,0);SetCursorPos((int)cursor.X,(int)cursor.Y);}
        }
        static Rect GlyphBounds(FrameworkElement field,int dpi,string file)
        {
            field.UpdateLayout();double ratio=dpi/96d;var bitmap=new RenderTargetBitmap((int)Math.Ceiling(field.ActualWidth*ratio),(int)Math.Ceiling(field.ActualHeight*ratio),dpi,dpi,PixelFormats.Pbgra32);bitmap.Render(field);var bytes=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(bytes,bitmap.PixelWidth*4,0);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using(var stream=File.Create(Path.Combine(folder,file)))png.Save(stream);
            int left=bitmap.PixelWidth,top=bitmap.PixelHeight,right=-1,bottom=-1;for(int y=0;y<Math.Min(bitmap.PixelHeight,(int)(40*ratio));y++)for(int x=0;x<Math.Min(bitmap.PixelWidth,(int)(180*ratio));x++){int p=(y*bitmap.PixelWidth+x)*4;if(bytes[p+3]<100)continue;int a=bytes[p+3];if(bytes[p]*255/a>225 && bytes[p+1]*255/a>225 && bytes[p+2]*255/a>225)continue;left=Math.Min(left,x);right=Math.Max(right,x);top=Math.Min(top,y);bottom=Math.Max(bottom,y);}
            if(right<left)throw new Exception("No visible glyph pixels in "+file);return new Rect(left,top,right-left+1,bottom-top+1);
        }
        static void NativeReorderSmoke(PetWindow pet,Window window,Api api)
        {
            Point originalCursor=DesktopInterop.Cursor();bool mouseDown=false,moved=false;
            try
            {
                if((GetAsyncKeyState(1)&0x8000)!=0)throw new InvalidOperationException("Native drag aborted: left mouse button is already held.");
                window.Show();window.WindowState=WindowState.Normal;window.Topmost=true;window.Activate();var hwnd=new WindowInteropHelper(window).Handle;SetForegroundWindow(hwnd);Pump(.2);
                pet.InputQueue.Enqueue("原生拖拽期间正在回复");Until(()=>pet.Conversation.IsBusy);
                foreach(string text in new[]{"原生排队第一条","原生排队第二条","原生排队第三条"})pet.InputQueue.Enqueue(text);Pump(.15);window.UpdateLayout();
                var items=pet.InputQueue.Items;var composer=Find<ConversationComposer>(window,"");var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var controller=(QueueReorderController)typeof(ConversationComposer).GetField("reorder",flags).GetValue(composer);var rows=(StackPanel)typeof(ConversationComposer).GetField("rows",flags).GetValue(composer);
                var source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==items[2].Id);var target=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==items[0].Id);var grip=Find<Button>(source,"ReorderQueuedMessage");
                Point start=grip.PointToScreen(new Point(grip.ActualWidth*.5,grip.ActualHeight*.5)),end=target.PointToScreen(new Point(grip.ActualWidth*.5,target.ActualHeight*.5));
                if(GetForegroundWindow()!=hwnd)throw new InvalidOperationException("Native drag aborted: fixture is not the foreground window.");
                if(!SetCursorPos((int)Math.Round(start.X),(int)Math.Round(start.Y)))throw new InvalidOperationException("SetCursorPos failed; Win32 "+Marshal.GetLastWin32Error());moved=true;Pump(.1);
                Check(grip.IsMouseOver && grip.Opacity==1,"native pointer hover exposes the actual six-dot handle");
                // Re-check immediately before EVERY injected button down. Never
                // click if another process or an overlapping popup took focus.
                if(GetForegroundWindow()!=hwnd || WindowFromPoint(new NativePoint{X=(int)Math.Round(start.X),Y=(int)Math.Round(start.Y)})!=hwnd)throw new InvalidOperationException("Native drag aborted: foreground or hit window changed before mouse down.");
                MouseInputEvent(2,0,0);mouseDown=true;Pump(.05);
                for(int step=1;step<=12;step++)
                {
                    if(GetForegroundWindow()!=hwnd)throw new InvalidOperationException("Native drag aborted: foreground changed during drag.");
                    var desktop=System.Windows.Forms.SystemInformation.VirtualScreen;double fraction=step/12d;
                    int x=(int)Math.Round(start.X+(end.X-start.X)*fraction),y=(int)Math.Round(start.Y+(end.Y-start.Y)*fraction);
                    MouseInputEvent(0x8000|0x4000|1,(int)Math.Round((x-desktop.Left)*65535d/(desktop.Width-1)),(int)Math.Round((y-desktop.Top)*65535d/(desktop.Height-1)));Pump(.025);
                }
                Check(controller.IsDragging && grip.IsMouseCaptured && source.Opacity==0,"native mouse down and movement create the captured floating row");
                Check(typeof(QueueReorderController).GetField("ghost",flags).GetValue(controller)!=null && pet.InputQueue.Items[0].Id==items[0].Id,"native drag shows an overlay without prematurely changing the queue");
                Save(window,"native-queue-dragging.png");MouseInputEvent(4,0,0);mouseDown=false;Pump(.25);
                Check(!controller.IsDragging && String.Join(",",pet.InputQueue.Items.Select(m=>m.Id))==String.Join(",",new[]{items[2].Id,items[0].Id,items[1].Id}),"native mouse release commits the requested pending order");Save(window,"native-queue-reordered.png");
                for(int remaining=3;remaining>=0;remaining--){api.Complete();int expected=remaining;Until(()=>expected==0?!pet.InputQueue.IsRunning:pet.InputQueue.Items.Count==expected-1 && pet.Conversation.IsBusy);}
                Check(String.Join(",",api.Texts.Skip(api.Texts.Count-4))=="原生拖拽期间正在回复,原生排队第三条,原生排队第一条,原生排队第二条","native drag order controls subsequent real queue dispatch");
            }
            finally{try{if(mouseDown)MouseInputEvent(4,0,0);}finally{if(moved && !SetCursorPos((int)originalCursor.X,(int)originalCursor.Y))Console.Error.WriteLine("Cursor restoration failed; Win32 "+Marshal.GetLastWin32Error());}}
        }
        static void MouseInputEvent(uint flags,int x,int y)
        {
            var input=new NativeInput{Type=0,Mouse=new MouseInput{X=x,Y=y,Flags=flags}};
            if(SendInput(1,new[]{input},Marshal.SizeOf(typeof(NativeInput)))!=1)throw new InvalidOperationException("SendInput failed; Win32 "+Marshal.GetLastWin32Error());
        }
        static void ReorderSmoke(PetWindow pet,Window window,Window other,Api api)
        {
            Console.WriteLine("Programmatic WPF reorder block; this block does not exercise native mouse drag.");
            window.Show();window.Activate();pet.InputQueue.Enqueue("正在回复的消息");Until(()=>pet.Conversation.IsBusy);
            foreach(string text in new[]{"第一条排队内容","第二条排队内容","第三条排队内容"})pet.InputQueue.Enqueue(text);Pump(.1);window.UpdateLayout();
            var original=pet.InputQueue.Items;string a=original[0].Id,b=original[1].Id,c=original[2].Id;
            var composer=Find<ConversationComposer>(window,"");var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var controller=(QueueReorderController)typeof(ConversationComposer).GetField("reorder",flags).GetValue(composer);
            var rows=(StackPanel)typeof(ConversationComposer).GetField("rows",flags).GetValue(composer);
            var source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==c);var grip=Find<Button>(source,"ReorderQueuedMessage");
            source.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,Environment.TickCount){RoutedEvent=Mouse.MouseEnterEvent});Check(grip.Opacity==1,"hover exposes six-dot reorder handle");
            Point start=source.TranslatePoint(new Point(8,13),rows);controller.Begin(grip,source,start);var queueScroll=(ScrollViewer)typeof(QueueReorderController).GetField("scroll",flags).GetValue(controller);queueScroll.ScrollToTop();queueScroll.UpdateLayout();var firstRow=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==a);Point destination=firstRow.TranslatePoint(new Point(15,13),rows);controller.Move(destination);Pump(.08);
            Check(controller.IsDragging && source.Opacity==0,"drag uses a floating preview while preserving the source layout slot");
            var ghost=typeof(QueueReorderController).GetField("ghost",flags).GetValue(controller);var bitmap=(BitmapSource)ghost.GetType().GetField("bitmap",flags).GetValue(ghost);var pixels=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];bitmap.CopyPixels(pixels,bitmap.PixelWidth*4,0);
            Check(Enumerable.Range(0,pixels.Length/4).Count(i=>pixels[i*4+3]>30)>100,"floating drag preview retains visible message text and tools");
            var displaced=rows.Children.OfType<Grid>().First(r=>(string)r.Tag==a).RenderTransform as TranslateTransform;
            Check(displaced!=null && displaced.Y>0,"neighbor rows animate toward the insertion gap");
            Check(pet.InputQueue.Items[0].Id==a,"drag preview does not prematurely reorder pending requests");
            Save(window,window is QuickChatWindow?"quick-queue-dragging.png":"chat-queue-dragging.png");controller.Drop();Until(()=>String.Join(",",pet.InputQueue.Items.Select(m=>m.Id))==String.Join(",",new[]{c,a,b}));
            Check(String.Join(",",pet.InputQueue.Items.Select(m=>m.Id))==String.Join(",",new[]{c,a,b}),"dropping commits the new pending sequence");
            var otherComposer=Find<ConversationComposer>(other,"");var otherRows=(StackPanel)typeof(ConversationComposer).GetField("rows",flags).GetValue(otherComposer);
            Check(String.Join(",",otherRows.Children.OfType<Grid>().Select(r=>(string)r.Tag))==String.Join(",",new[]{c,a,b}),"reordered sequence appears in both shared composers");
            Save(window,window is QuickChatWindow?"quick-queue-reordered.png":"chat-queue-reordered.png");
            source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==c);controller.MoveByKeyboard(source,1);source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==c);
            Check(pet.InputQueue.Items[1].Id==c && Find<Button>(source,"ReorderQueuedMessage").IsKeyboardFocused,"keyboard reorder retains focus on the moved message handle");controller.MoveByKeyboard(source,-1);
            source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==b);grip=Find<Button>(source,"ReorderQueuedMessage");start=source.TranslatePoint(new Point(8,13),rows);controller.Begin(grip,source,start);controller.Move(new Point(start.X,start.Y-60));
            grip.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(window),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
            Check(!controller.IsDragging && pet.InputQueue.Items[0].Id==c && source.Opacity==1,"Escape restores the row without committing the preview");
            source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==b);grip=Find<Button>(source,"ReorderQueuedMessage");start=source.TranslatePoint(new Point(8,13),rows);controller.Begin(grip,source,start);controller.Move(new Point(start.X,start.Y-60));
            controller.Drop();pet.InputQueue.Remove(a);Pump(.2);Check(!controller.IsDragging && String.Join(",",pet.InputQueue.Items.Select(m=>m.Id))==c+","+b,"deleting a row during drop animation cancels its stale commit safely");
            source=rows.Children.OfType<Grid>().Single(r=>(string)r.Tag==c);grip=Find<Button>(source,"ReorderQueuedMessage");start=source.TranslatePoint(new Point(8,13),rows);controller.Begin(grip,source,start);controller.Move(new Point(start.X,start.Y+35));
            api.Complete();Until(()=>pet.InputQueue.Items.Count==1);controller.Drop();Pump(.15);
            Check(!controller.IsDragging && pet.InputQueue.Items.Single().Id==b,"asynchronous dequeue during drag cannot reinsert the now-running message");
            api.Complete();Until(()=>pet.InputQueue.Items.Count==0);api.Complete();Until(()=>!pet.InputQueue.IsRunning);
            Check(String.Join(",",api.Texts.Skip(api.Texts.Count-3))=="正在回复的消息,第三条排队内容,第二条排队内容","UI drop controls actual subsequent request order");
        }
        static void ThinkingPreview(ChatWindow window,PetWindow pet)
        {
            CaptureThinkingState(window,pet,"low,medium,high","medium","thinking-3-medium.png");
            CaptureThinkingState(window,pet,"low,medium,high","high","thinking-3-high.png");
            CaptureThinkingState(window,pet,"none,low,medium,high,ultra","ultra","thinking-5-ultra.png");
            CaptureThinkingState(window,pet,"none,low,medium,high,ultra","none","thinking-5-none.png");
            CaptureThinkingState(window,pet,"none,low,high,ultra","high","thinking-4-high.png");
            DragThinkingPreview(window,pet);
            var previewProvider=pet.Settings.TextProviders[0];if(previewProvider.ModelContextWindows==null)previewProvider.ModelContextWindows=new Dictionary<string,int>();previewProvider.ModelContextWindows["mimo-v2.6-pro"]=996000;
            pet.Settings.Text.ContextWindowTokens=996000;pet.RefreshChatAppearance();Pump(.05);
            var contextButton=Find<Button>(window,"ContextUsagePreview");Click(contextButton);Pump(.12);
            var contextTip=(ToolTip)contextButton.ToolTip;Check(contextTip.IsOpen&&contextTip.Content is StackPanel,"context usage tooltip opens with the reference multi-line layout");Save(contextTip,"context-usage-tooltip.png");Click(contextButton);
            var tipLines=((StackPanel)contextTip.Content).Children.OfType<TextBlock>().ToArray();Check(tipLines.Length==3&&tipLines[1].Text.Contains("% 已用")&&tipLines[2].Text.Contains("共 996k"),"context usage tooltip shows percent and total tokens");Check(((SolidColorBrush)tipLines[0].Foreground).Color!=((SolidColorBrush)tipLines[2].Foreground).Color,"context tooltip uses a subtler color for heading and percent");
            var modelPickerButton=Find<Button>(window,"TextModelPicker");var modelTip=(ToolTip)modelPickerButton.ToolTip;modelTip.PlacementTarget=modelPickerButton;modelTip.IsOpen=true;Pump(.12);Check(modelTip.Content is StackPanel && modelTip.Placement==System.Windows.Controls.Primitives.PlacementMode.Top,"model picker tooltip shows the thinking strength shortcut above the composer");Save(modelTip,"model-thinking-tooltip.png");modelTip.IsOpen=false;
            var modelNameBlock=Find<TextBlock>(window,"CurrentTextModel");var strengthBlock=Find<TextBlock>(window,"CurrentThinkingStrength");Check(strengthBlock.Margin.Left>=8&&((SolidColorBrush)strengthBlock.Foreground).Color!=((SolidColorBrush)modelNameBlock.Foreground).Color,"composer separates the model name and thinking strength with spacing and a distinct color");
            ToolTipPlacementSmoke();
            pet.Settings.ThinkingStrength="high";pet.Settings.Text.ThinkingStrength="high";pet.RefreshChatAppearance();
            var picker=Find<Button>(window,"TextModelPicker");Click(picker);var panel=picker.ContextMenu.Items.OfType<StackPanel>().Single();var modelPicker=LogicalAll<Button>(panel).Single(b=>b.Name=="ThinkingStrengthModelPicker");Click(modelPicker);var modelMenu=(ContextMenu)modelPicker.Tag;Save(modelMenu,"thinking-model-selection.png");modelMenu.IsOpen=false;picker.ContextMenu.IsOpen=false;passed++;
        }
        static void CaptureThinkingState(ChatWindow window,PetWindow pet,string options,string value,string file)
        {
            pet.Settings.ThinkingStrengthOptions=options;pet.Settings.ThinkingStrength=value;pet.Settings.Text.ThinkingStrength=value;pet.RefreshChatAppearance();Pump(.05);
            Save(window,Path.GetFileNameWithoutExtension(file)+"-composer.png");
            var picker=Find<Button>(window,"TextModelPicker");Click(picker);Pump(.12);Save(picker.ContextMenu,file);
            var popupHeader=Find<Border>(picker.ContextMenu,"ThinkingStrengthHeader");var headerStack=popupHeader==null?null:popupHeader.Child as StackPanel;Check(popupHeader!=null&&headerStack!=null&&headerStack.Children.OfType<TextBlock>().Any(block=>block.Name=="ThinkingStrengthLabel")&&headerStack.Children.OfType<Button>().Any(button=>button.Name=="ThinkingStrengthModelPicker"),"thinking popup highlight wraps both the level label and model row: "+file);
            if(popupHeader!=null){popupHeader.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=UIElement.MouseEnterEvent});Check(((SolidColorBrush)popupHeader.Background).Color==Color.FromRgb(242,243,245),"thinking popup header shows the shared highlight on hover: "+file);popupHeader.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice,0){RoutedEvent=UIElement.MouseLeaveEvent});Check(((SolidColorBrush)popupHeader.Background).Color==Colors.Transparent,"thinking popup header is clear without hover or focus: "+file);}
            var track=Find<Grid>(picker.ContextMenu,"ThinkingStrengthTrack");var thumb=Find<System.Windows.Shapes.Ellipse>(picker.ContextMenu,"ThinkingStrengthThumb");var rail=Find<Border>(picker.ContextMenu,"ThinkingStrengthRail");var stars=Find<Canvas>(picker.ContextMenu,"ThinkingStrengthStarlight");var fill=Find<Border>(picker.ContextMenu,"ThinkingStrengthFill");
            Check(track!=null && track.ActualWidth>=280 && Math.Abs(track.ActualHeight-22)<.2,"widened and thickened thinking rail keeps a full-height geometry: "+file);
            Check(rail!=null && rail.CornerRadius.TopLeft>=8 && rail.CornerRadius.BottomRight>=8,"thinking rail corners are rounded: "+file);
            Check(thumb!=null && fill!=null && thumb.TranslatePoint(new Point(),picker.ContextMenu).Y>=0 && thumb.TranslatePoint(new Point(0,0),picker.ContextMenu).Y+thumb.ActualHeight<=picker.ContextMenu.ActualHeight+.5,"thinking thumb is not clipped: "+file);
            Point trackOrigin=track.TranslatePoint(new Point(),picker.ContextMenu),thumbOrigin=thumb.TranslatePoint(new Point(),picker.ContextMenu);
            double trackTop=trackOrigin.Y,thumbTop=thumbOrigin.Y;
            Check(Math.Abs((thumbTop+thumb.ActualHeight/2)-(trackTop+track.ActualHeight/2))<1.5,"thinking thumb is centered on the rail: "+file);
            Check(thumb.ActualWidth>track.ActualHeight && thumb.ActualHeight>track.ActualHeight,"thinking thumb is slightly larger than the thickened rail: "+file);
            var strengthValues=ThinkingStrengthSetting.Values(options);
            if(strengthValues[0]==value)Check(thumbOrigin.X<=trackOrigin.X+.5,"lowest thinking stop fully covers the left rounded end: "+file);
            if(strengthValues[strengthValues.Length-1]==value)Check(thumbOrigin.X+thumb.ActualWidth>=trackOrigin.X+track.ActualWidth-.5,"highest thinking stop fully covers the right rounded end: "+file);
            Check(Math.Abs(fill.ActualHeight-track.ActualHeight)<.2 && fill.CornerRadius.TopLeft>=8,"thinking fill shares the rounded rail height: "+file);
            if(value=="ultra")Check(stars.Children.Count>0 && Math.Abs(stars.ActualHeight-track.ActualHeight)<.2 && stars.Visibility==Visibility.Visible,"Ultra starlight animates inside the blue rail: "+file);
            else Check(stars.Children.Count==0,"non-Ultra levels do not show starlight: "+file);
            int pixelWidth=(int)Math.Ceiling(picker.ContextMenu.ActualWidth),pixelHeight=(int)Math.Ceiling(picker.ContextMenu.ActualHeight);var bitmap=new RenderTargetBitmap(pixelWidth,pixelHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(picker.ContextMenu);
            bool firstSelected=strengthValues[0]==value,lastSelected=strengthValues[strengthValues.Length-1]==value;
            if(!firstSelected)
            {
                var corner=new byte[4];bitmap.CopyPixels(new Int32Rect((int)trackOrigin.X+1,(int)trackOrigin.Y+1,1,1),corner,4,0);
                var edge=new byte[4];bitmap.CopyPixels(new Int32Rect((int)trackOrigin.X+2,(int)trackOrigin.Y+(int)(track.ActualHeight/2),1,1),edge,4,0);
                Check(corner[0]>235 && corner[1]>235 && corner[2]>235,"rounded left rail corner reveals the popup background: "+file);
                Check(edge[3]>0 && (edge[0]<235 || edge[1]<235 || edge[2]<245),"rounded left rail keeps a solid body at mid-height: "+file);
            }
            if(!lastSelected)
            {
                var rightCorner=new byte[4];bitmap.CopyPixels(new Int32Rect((int)(trackOrigin.X+track.ActualWidth-2),(int)trackOrigin.Y+1,1,1),rightCorner,4,0);
                var rightEdge=new byte[4];bitmap.CopyPixels(new Int32Rect((int)(trackOrigin.X+track.ActualWidth-3),(int)(trackOrigin.Y+track.ActualHeight/2),1,1),rightEdge,4,0);
                Check(rightCorner[0]>235 && rightCorner[1]>235 && rightCorner[2]>235,"rounded right rail corner reveals the popup background: "+file);
                Check(rightEdge[3]>0 && (rightEdge[0]<235 || rightEdge[1]<235 || rightEdge[2]<245),"rounded right rail keeps a solid body at mid-height: "+file);
            }
            picker.ContextMenu.IsOpen=false;passed++;
        }
        static void DragThinkingPreview(ChatWindow window,PetWindow pet)
        {
            pet.Settings.ThinkingStrengthOptions="none,low,medium,high,ultra";pet.Settings.ThinkingStrength="high";pet.Settings.Text.ThinkingStrength="high";pet.RefreshChatAppearance();Pump(.05);
            var picker=Find<Button>(window,"TextModelPicker");Click(picker);Pump(.12);
            var composer=FindByTypeName(window,"Dafeiyu.ConversationComposer");var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var begin=composer.GetType().GetMethod("BeginThinkingDrag",flags);var end=composer.GetType().GetMethod("EndThinkingDrag",flags);
            begin.Invoke(composer,new object[]{120d});Pump(.06);
            var thumb=Find<System.Windows.Shapes.Ellipse>(picker.ContextMenu,"ThinkingStrengthThumb");
            double dragged=Canvas.GetLeft(thumb);
            Check(dragged>77.5&&dragged<143.5,"dragging follows the pointer continuously between stops: "+dragged);
            Save(picker.ContextMenu,"thinking-dragging.png");
            end.Invoke(composer,null);Pump(.32);
            double snapped=Canvas.GetLeft(thumb);
            Check(Math.Abs(snapped-144)<1.5,"releasing snaps the thumb back to the nearest stop: "+snapped);
            Save(picker.ContextMenu,"thinking-snapped.png");
            picker.ContextMenu.IsOpen=false;passed++;
        }
        static void ToolTipPlacementSmoke()
        {
            var window=new Window();Ui.Window(window,"tooltip placement",600,400);window.ShowInTaskbar=false;window.Left=-2000;window.Top=-2000;
            var grid=new Grid();window.Content=grid;
            var topTip=new ToolTip{Content="tip top"};var top=new Button{Content="top",ToolTip=topTip,Width=70,Height=26,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,8,0,0)};
            var bottomTip=new ToolTip{Content="tip bottom"};var bottom=new Button{Content="bottom",ToolTip=bottomTip,Width=70,Height=26,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Bottom,Margin=new Thickness(0,0,0,8)};
            var leftTip=new ToolTip{Content="tip left"};var left=new Button{Content="left",ToolTip=leftTip,Width=70,Height=26,HorizontalAlignment=HorizontalAlignment.Left,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0)};
            var rightTip=new ToolTip{Content="tip right"};var right=new Button{Content="right",ToolTip=rightTip,Width=70,Height=26,HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,8,0)};
            grid.Children.Add(top);grid.Children.Add(bottom);grid.Children.Add(left);grid.Children.Add(right);
            try
            {
                window.Show();window.UpdateLayout();Pump(.12);
                CheckToolTipPlacement(top,topTip,PlacementMode.Bottom,"window top tooltip floats below");
                CheckToolTipPlacement(bottom,bottomTip,PlacementMode.Top,"window bottom tooltip floats above");
                CheckToolTipPlacement(left,leftTip,PlacementMode.Right,"window left tooltip floats to the right");
                CheckToolTipPlacement(right,rightTip,PlacementMode.Left,"window right tooltip floats to the left");
                Check(rightTip.Placement==PlacementMode.Left,"explicit tooltip objects follow the same edge rule");
            }
            finally{window.Close();}
        }
        static void CheckToolTipPlacement(FrameworkElement owner,ToolTip tip,PlacementMode expected,string message)
        {
            tip.PlacementTarget=owner;tip.IsOpen=true;Pump(.08);
            Check(tip.IsOpen,"tooltip opens for placement check: "+message);
            Check(tip.Placement==expected,message+" (got "+tip.Placement+")");
            tip.IsOpen=false;Pump(.05);
        }
        static FrameworkElement FindByTypeName(DependencyObject node,string name)
        {
            if(node!=null&&node.GetType().FullName==name)return node as FrameworkElement;
            for(int index=0;index<VisualTreeHelper.GetChildrenCount(node);index++){var found=FindByTypeName(VisualTreeHelper.GetChild(node,index),name);if(found!=null)return found;}
            return null;
        }
        static void Click(Button b){if(b==null || !b.IsEnabled)throw new Exception("Button unavailable");b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static Rect Bounds(FrameworkElement element,Window window){return element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));}
        static void SelectModel(Window window,PetWindow pet,string provider,string model)
        {
            var picker=Find<Button>(window,"TextModelPicker");
            Click(picker);
            var strengthPanel=picker.ContextMenu.Items.OfType<StackPanel>().Single();
            var modelPicker=LogicalAll<Button>(strengthPanel).Single(b=>b.Name=="ThinkingStrengthModelPicker");
            var modelMenu=(ContextMenu)modelPicker.Tag;
            if(!modelMenu.IsOpen)Click(modelPicker);
            var item=modelMenu.Items.OfType<MenuItem>().Single(m=>(string)m.Tag==provider+"/"+model);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            picker.ContextMenu.IsOpen=false;modelMenu.IsOpen=false;
            Until(()=>picker.IsEnabled && pet.Settings.ActiveTextProviderId==provider && pet.Settings.Text.Model==model);
        }
        static void Check(bool c,string s){if(!c)throw new Exception(s);passed++;Console.WriteLine("PASS "+s);}
        static T Find<T>(DependencyObject n,string name)where T:FrameworkElement{var t=n as T;if(t!=null && t.Name==name)return t;for(int i=0;i<VisualTreeHelper.GetChildrenCount(n);i++){t=Find<T>(VisualTreeHelper.GetChild(n,i),name);if(t!=null)return t;}return null;}
        static IEnumerable<T> LogicalAll<T>(DependencyObject root)where T:DependencyObject{if(root is T)yield return (T)root;foreach(var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())foreach(var value in LogicalAll<T>(child))yield return value;}
        static void CheckReplyFollowing(Window window,Api api,ConversationSession session)
        {
            bool quick=window is QuickChatWindow;
            string label=quick?"quick chat":"main chat";
            window.Show();window.UpdateLayout();
            var scroll=Find<ScrollViewer>(window,quick?"QuickHistoryScroll":"ChatHistoryScroll");
            var input=Find<MarkdownEditor>(window,quick?"QuickMessageInput":"MessageInput");
            scroll.ScrollToTop();Pump(.15);
            Check(scroll.ScrollableHeight-scroll.VerticalOffset>200,label+" opens the test at an older reading position");
            int previous=api.Requests.Count;
            string submitted=quick?"快速对话发送后查看最新回复":"主对话发送后查看最新回复";
            input.Text=submitted;
            Click(Find<Button>(window,quick?"SendQuickMessage":"SendMessage"));
            Until(()=>api.Requests.Count>previous&&api.Texts.Last()==submitted);Pump(.20);
            Check(scroll.ScrollableHeight-scroll.VerticalOffset<2,label+" goes to the bottom when the new message is sent"+
                " (offset "+scroll.VerticalOffset+", bottom "+scroll.ScrollableHeight+", visible "+window.IsVisible+")");
            var part=String.Concat(Enumerable.Repeat("生成中的回复会继续向下展开。\n\n",20));
            var tail="生成结束的最后一段。";
            api.Append(part);
            Until(()=>session.History.Messages.Last().Content.EndsWith(part,StringComparison.Ordinal));Pump(.30);
            Check(scroll.ScrollableHeight-scroll.VerticalOffset<2,label+" follows the streamed reply past the local message");
            scroll.ScrollToVerticalOffset(Math.Max(0,scroll.ScrollableHeight-420));Pump(.15);
            double offset=scroll.VerticalOffset;
            Check(scroll.ScrollableHeight-offset>200,label+" can move up while the reply is streaming");
            api.Append(tail);
            Until(()=>session.History.Messages.Last().Content.EndsWith(tail,StringComparison.Ordinal));Pump(.25);
            Check(Math.Abs(scroll.VerticalOffset-offset)<2,label+" preserves the reader's position for later chunks");
            api.Complete(part+tail);
            Until(()=>!session.IsBusy);Pump(.20);
            Check(Math.Abs(scroll.VerticalOffset-offset)<2,label+" preserves the reader's position when the reply completes");
        }
        static void Until(Func<bool> ready){var deadline=DateTime.UtcNow.AddSeconds(5);while(!ready() && DateTime.UtcNow<deadline)Pump(.05);if(!ready())throw new Exception("Timed out waiting for operation cleanup");}
        static void Pump(double seconds){var f=new DispatcherFrame();var t=new DispatcherTimer{Interval=TimeSpan.FromSeconds(seconds)};t.Tick+=delegate{t.Stop();f.Continue=false;};t.Start();Dispatcher.PushFrame(f);}
        static void SaveHint(Button button,string file){var hint=(ToolTip)button.ToolTip;hint.IsOpen=true;Pump(.1);Save(hint,file);hint.IsOpen=false;}
        static void Save(FrameworkElement w,string file){w.UpdateLayout();var b=new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth),(int)Math.Ceiling(w.ActualHeight),96,96,PixelFormats.Pbgra32);b.Render(w);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(b));using(var s=File.Create(Path.Combine(folder,file)))png.Save(s);}
        sealed class Api:IConversationApi,IStreamingConversationApi
        {public readonly List<ConnectionSettings> Requests=new List<ConnectionSettings>();public readonly List<string> Texts=new List<string>();TaskCompletionSource<string> pending;Action<string> update;public async Task<string> ChatAsync(ConnectionSettings s,IList<ChatMessage> m,CancellationToken t){Requests.Add(s);Texts.Add(m.Last().Content);var current=new TaskCompletionSource<string>();pending=current;using(t.Register(()=>current.TrySetCanceled()))return await current.Task;}public Task<string> ChatStreamAsync(ConnectionSettings s,IList<ChatMessage> m,Action<string> onDelta,CancellationToken t){update=onDelta;return ChatAsync(s,m,t);}public void Append(string text){update(text);}public void Complete(string text="done"){pending.TrySetResult(text);}public Task<string> TranscribeAsync(ConnectionSettings s,byte[] b,CancellationToken t){return Task.FromResult("识别文字");}public Task<byte[]> SpeechAsync(ConnectionSettings s,string v,string x,CancellationToken t){throw new NotSupportedException();}public void Dispose(){}}
        sealed class Recorder:IAudioRecorder,IPcmMicrophone
        {public bool Disposed;public bool IsRecording{get{return !Disposed;}}public event Action<byte[]> PcmAvailable;public event Action<string> Failed;public void Start(){if(PcmAvailable!=null){var data=new byte[3200];for(int i=0;i<data.Length;i+=2){short sample=(short)(Math.Sin(i*.04)*15000);data[i]=(byte)sample;data[i+1]=(byte)(sample>>8);}PcmAvailable(data);}}public void Fail(){if(Failed!=null)Failed("麦克风设备已断开，请检查输入设备。");}public Task<byte[]> FinishAsync(){return Task.FromResult(WaveData.EncodePcm(new byte[16000]));}public void Dispose(){Disposed=true;}}
        sealed class Speech:IReplySpeech{public Task SpeakAsync(string s,PetSettings p,CancellationToken t){return Task.FromResult(0);}public void Stop(){}public void SetVolume(int v){}public void Dispose(){}}
    }
}

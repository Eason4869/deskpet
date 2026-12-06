using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace Dafeiyu.Tests
{
 public static class DesktopObservationHostTests
 {
  static int checks;static void Check(bool ok,string why){if(!ok)throw new Exception(why);checks++;Console.WriteLine("PASS "+why);}
  [STAThread] public static int Main()
  {
   var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"observation-host-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);PetWindow pet=null;
   try{
    var settings=new PetSettings{GreetingEnabled=true,AiGreetingEnabled=true,DesktopObservationEnabled=false,AutoUpdate=false,FollowCursor=false,Wander=false,OnboardingState="completed",Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="test",ImageSupport=CapabilitySupport.Supported}};foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
    pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"settings.json")),null);var capture=new Capture();var api=new Api();uint tick=1;pet.ObservationCaptureFactory=()=>capture;pet.ObservationApiFactory=()=>api;pet.ObservationInputTick=()=>tick;pet.Show();Pump();
    Func<PetSettings,Task<ProactiveDecision>> run=s=>pet.GenerateObservationAsync(s,pet.Skin.Id,pet.Skin.Name,null,null,CancellationToken.None,DesktopObservationMode.ManualTest);
    using(var preview=Wait(pet.CaptureLocalObservationAsync())){Check(preview!=null && capture.Calls==1 && api.Calls==0,"local preview captures once without creating an API request");}capture.Calls=0;capture.ThrowCurrent=true;var broken=pet.CaptureLocalObservationAsync();try{Wait(broken);}catch(InvalidOperationException){}Check(capture.Last!=null && capture.Last.IsDisposed,"failed preview currentness clears captured bytes");capture.ThrowCurrent=false;capture.Calls=0;
    capture.Status=DesktopCaptureStatus.NoEligibleForeground;int ownCalls=capture.Calls;
    using(var own=Wait(pet.CaptureLocalObservationAsync()))Check(own!=null && own.Target.ProcessId==System.Diagnostics.Process.GetCurrentProcess().Id && own.EncodedPng.Length>0 && capture.Calls==ownCalls && api.Calls==0,"local preview falls back to the visible companion without an external capture or API call");
    settings.DesktopObservationExcludedApps.Add(System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName);using(var excludedSelf=Wait(pet.CaptureLocalObservationAsync()))Check(excludedSelf==null,"excluding the companion application also disables its local fallback preview");settings.DesktopObservationExcludedApps.Clear();
    var ownWindow=new Window{Title="Companion self preview fixture",Content=new System.Windows.Controls.TextBlock{Text="Companion preview",FontSize=24},Width=520,Height=320};ownWindow.Show();Pump();
    using(var own=Wait(pet.CaptureLocalObservationAsync()))Check(own!=null && own.Target.WindowTitle=="Companion self preview fixture" && own.Target.Width==520 && own.Target.Height==320 && api.Calls==0,"self preview prefers a visible companion application window over the floating pet");ownWindow.Close();Pump();
    pet.HidePet();Pump();using(var absent=Wait(pet.CaptureLocalObservationAsync()))Check(absent==null,"closed companion and absent foreground produce no fabricated image");pet.RestorePet();pet.PlayAction("idle",0);Pump();capture.Status=DesktopCaptureStatus.Ready;
    using(var off=Wait(run(settings.Copy())))Check(off.Reason==ObservationReason.Disabled && capture.Calls==0 && api.Calls==0,"disabled feature never captures or requests");
    settings.DesktopObservationEnabled=true;using(var noConsent=Wait(run(settings.Copy())))Check(noConsent.Reason==ObservationReason.ConsentRequired && capture.Calls==0 && api.Calls==0,"missing consent never captures");
    settings.DesktopObservationConsentVersion=DesktopObservationConsent.Version;settings.DesktopObservationConsentDestination=DesktopObservationConsent.Destination(settings);
    capture.Block=true;var duringCapture=run(settings.Copy());PumpUntil(()=>capture.Calls==1);tick++;capture.Release.SetResult(capture.Frame());Check(Wait(duringCapture)==null && api.Calls==0,"same-window input before upload denies request");capture.Block=false;
    var old=run(settings.Copy());PumpUntil(()=>api.Calls==1);pet.InvalidateObservation(true);api.Answer.SetResult("{\"speak\":true,\"message\":\"Hello\"}");Check(Wait(old)==null,"privacy invalidation drops late result");
    api.Answer=new TaskCompletionSource<string>();var stale=run(settings.Copy());PumpUntil(()=>api.Calls==2);tick++;api.Answer.SetResult("{\"speak\":true,\"message\":\"Hello\"}");Check(Wait(stale)==null,"same-window user input drops stale result");
    var when=new DateTime(2026,11,2,0,0,0,DateTimeKind.Utc);Check(pet.TryBeginManualObservation(when) && !pet.TryBeginManualObservation(when.AddSeconds(9)) && pet.TryBeginManualObservation(when.AddSeconds(10)),"manual upload tests debounce for ten seconds");
    var events=(ProactiveEventStore)typeof(PetWindow).GetField("observationEvents",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);var frame=capture.Frame();events.Register(new ProactiveEvent("clear",pet.Skin.Id,"hello",frame.EncodedPng,DateTime.UtcNow,null,null));frame.Dispose();pet.SetObservationPaused(true);Check(events.TryGet("clear").Png==null,"pause immediately clears retained observation image");pet.SetObservationPaused(false);
    api.Answer=new TaskCompletionSource<string>();var cancel=new CancellationTokenSource();var cancelled=pet.GenerateObservationAsync(settings.Copy(),pet.Skin.Id,pet.Skin.Name,null,null,cancel.Token,DesktopObservationMode.ManualTest);PumpUntil(()=>api.Calls==3);cancel.Cancel();using(var stopped=Wait(cancelled)){}var idle=pet.ObservationService.WaitForIdleAsync();bool maintenanceRejected=false;try{pet.DataMaintenance.BeginAsync();}catch(InvalidOperationException){maintenanceRejected=true;}Check(maintenanceRejected && !idle.IsCompleted,"maintenance remains blocked while timed-out model work is owned");api.Answer.SetResult("{\"speak\":false,\"message\":\"\"}");PumpUntil(()=>idle.IsCompleted);Pump();var lease=pet.DataMaintenance.BeginAsync();PumpUntil(()=>lease.IsCompleted);lease.GetAwaiter().GetResult().Dispose();cancel.Dispose();Check(true,"maintenance proceeds after real model work drains");
    var notice=typeof(PetWindow).GetField("relationshipNotice",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet) as Window;if(notice!=null)notice.Close();pet.PlayAction("idle",0);var stage=new TaskCompletionSource<RelationshipExperienceContent>();pet.GreetingRelationshipReader=(id,pack,locale)=>stage.Task;
    int capturesBefore=capture.Calls, callsBefore=api.Calls;InvokeGreeting(pet);Check(GreetingPending(pet),"automatic greeting enters delayed relationship read");
    settings.Text.Model="changed";pet.InvalidateObservation();stage.SetResult(null);PumpUntil(()=>!GreetingPending(pet));
    Check(capture.Calls==capturesBefore && api.Calls==callsBefore,"invalidation during relationship read prevents capture and API admission");
    settings.Text.Model="test";settings.DesktopObservationConsentDestination=DesktopObservationConsent.Destination(settings);pet.GreetingRelationshipReader=(id,pack,locale)=>Task.FromResult<RelationshipExperienceContent>(null);
    api.Answer=new TaskCompletionSource<string>();capture.LastCheck=new ManualResetEventSlim(false);capture.CurrentChecks=0;capture.Current=true;InvokeGreeting(pet);PumpUntil(()=>api.Calls==callsBefore+1);var epochField=typeof(PetWindow).GetField("observationEpoch",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);long finalEpoch=(long)epochField.GetValue(pet);uint finalTick=tick;
    Task.Run(()=>api.Answer.SetResult("{\"speak\":true,\"message\":\"Fresh observation\"}"));
    if(!capture.LastCheck.Wait(TimeSpan.FromSeconds(10)))throw new Exception("service currentness check timed out");capture.Current=false;
    PumpUntil(()=>!GreetingPending(pet));Pump();
    var bubble=typeof(PetWindow).GetField("greeting",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet) as Window;
    var recent=(Dictionary<string,List<string>>)typeof(PetWindow).GetField("recentGreetings",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);
    var stored=(System.Collections.IDictionary)typeof(ProactiveEventStore).GetField("events",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(events);
    Check((long)epochField.GetValue(pet)==finalEpoch && tick==finalTick && (bubble==null || !bubble.IsVisible) && !recent[pet.Skin.Id].Contains("Fresh observation") && stored.Count==1 && capture.Last.IsDisposed,"changed native target with unchanged epoch and input does not show or register a greeting, and clears the frame");
    foreach(bool timeout in new[]{false,true})
    {
     pet.PlayAction("idle",0);capture.Current=true;capture.LastCheck=null;api.Answer=new TaskCompletionSource<string>();var clock=new TimeoutClock();
     var captureType=typeof(PetWindow).GetNestedType("ObservationCurrentCapture",System.Reflection.BindingFlags.NonPublic);
     var tracked=(IDesktopObservationCapture)Activator.CreateInstance(captureType,System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic,null,new object[]{pet,capture},null);
     var service=new DesktopObservationService(new DesktopObservationPolicy(),tracked,()=>api,clock);
     typeof(PetWindow).GetField("observationService",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(pet,service);
     callsBefore=api.Calls;int recentBefore=recent[pet.Skin.Id].Count;int eventsBefore=stored.Count;
     InvokeGreeting(pet);PumpUntil(()=>api.Calls==callsBefore+1 && (!timeout || clock.ModelStarted));
     finalEpoch=(long)epochField.GetValue(pet);finalTick=tick;int capturesAtRequest=capture.Calls;capture.Current=false;
     if(timeout)clock.Timeout.TrySetResult(true);else api.Answer.SetException(new ApiException("private provider error"));
     PumpUntil(()=>!GreetingPending(pet));Pump();
     Check((long)epochField.GetValue(pet)==finalEpoch && tick==finalTick && (bubble==null || !bubble.IsVisible) && recent[pet.Skin.Id].Count==recentBefore && stored.Count==eventsBefore && capture.Calls==capturesAtRequest,"changed native target with unchanged epoch/input rejects "+(timeout?"timeout":"failure")+" fallback without bubble/event/recent/recapture");
     var targets=(System.Collections.IDictionary)typeof(PetWindow).GetField("observationTargets",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);
     Check(targets.Count==0,"request-local foreground identity cleared after "+(timeout?"timeout":"failure"));
     if(timeout)api.Answer.TrySetResult("{\"speak\":false,\"message\":\"\"}");PumpUntil(()=>service.WaitForIdleAsync().IsCompleted);
    }
    var lifetimePolicy=(DesktopObservationPolicy)typeof(PetWindow).GetField("observationPolicy",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet);
    var receiver=ImageModelResolver.Resolve(settings,null).ConversationConnection;lifetimePolicy.RejectImage(receiver,lifetimePolicy.ImageRefreshVersion(receiver));
    settings.Topmost=!settings.Topmost;pet.SaveSettings();var admissionContext=new DesktopObservationContext(settings,pet.Skin.Id,pet.Skin.Name,null,null,DateTime.Now,true,true,()=>true);
    Check(lifetimePolicy.TryBegin(admissionContext,DateTime.UtcNow.AddHours(2)).Reason==ObservationReason.NoRoute,"ordinary WPF settings save does not re-enable rejected receiver");
    typeof(PetWindow).GetField("lastObservationReason",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).SetValue(pet,(int)ObservationReason.NoRoute);finalEpoch=(long)epochField.GetValue(pet);pet.RefreshObservationModels(receiver);
    Check(lifetimePolicy.TryBegin(admissionContext,DateTime.UtcNow.AddHours(2)).Allowed && (long)epochField.GetValue(pet)>finalEpoch && pet.LastObservationReason==null,"explicit WPF model refresh clears matching latch and invalidates old attempts");
    ScreenGreetingPreview(pet,settings,capture,api,lifetimePolicy,stored);
    ScreenGreetingFromMainSettings(pet,settings,api);
    Console.WriteLine("DesktopObservationHostTests: "+checks+" assertions passed");return 0;
   }catch(Exception error){Console.WriteLine("FAIL "+error);return 1;}finally{if(pet!=null){pet.Close();Pump();}app.Shutdown();}
  }
  static void ScreenGreetingFromMainSettings(PetWindow pet,PetSettings settings,Api api)
  {
   const System.Reflection.BindingFlags instance=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
   var type=typeof(PetWindow);
   var nextWalk=type.GetField("nextWalk",instance);
   var walking=type.GetField("walking",instance);
   var motionUntil=type.GetField("manualActionUntil",instance);
   var speech=new PreviewSpeech{Completion=new TaskCompletionSource<int>()};
   type.GetField("proactiveGreetingSpeech",instance).SetValue(pet,new ProactiveGreetingSpeech(()=>settings,()=>speech,()=>false));
   settings.Wander=true;settings.GreetingAutoReadEnabled=true;
   var area=SystemParameters.WorkArea;pet.Left=area.Left+area.Width*.4;pet.Top=area.Top+area.Height*.4;
   pet.ShowSettings();Pump();
   var page=(SettingsPage)type.GetField("preferences",instance).GetValue(pet);
   page.SelectCompanionSection(2);Pump();
   var shell=page.HostWindow;
   var preview=(Button)page.FindControl("PreviewObservationGreeting");
   Check(shell is ChatWindow && shell.IsVisible && preview.IsEnabled,"the real main Settings shell exposes the screen-aware preview");
   pet.PlayAction("idle",0);
   nextWalk.SetValue(pet,0d);
   int calls=api.Calls;
   api.Answer=new TaskCompletionSource<string>();
   preview.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
   PumpUntil(()=>api.Calls>calls || preview.IsEnabled);
   Pump();Pump();
   Check(api.Calls==calls+1 && !preview.IsEnabled && !(bool)walking.GetValue(pet),"an overdue wander cannot cancel the main Settings preview during foreground handoff");

   api.Answer.SetResult("{\"speak\":true,\"message\":\"The main Settings preview reached my bubble.\"}");
   PumpUntil(()=>preview.IsEnabled);
   var bubble=(GreetingBubbleWindow)type.GetField("greeting",instance).GetValue(pet);
   Check(shell.IsVisible && bubble.IsVisible && speech.Calls==1 && !speech.Token.IsCancellationRequested,
       "main Settings restores after showing and reading the real preview bubble");
   shell.Hide();
   pet.Animation.Play("idle",0);motionUntil.SetValue(pet,0d);nextWalk.SetValue(pet,0d);
   Pump();Pump();Pump();
   Check(!(bool)walking.GetValue(pet) && bubble.IsVisible && !speech.Token.IsCancellationRequested,
       "overdue passive motion cannot dismiss a visible observation preview or interrupt its read-aloud");
   bubble.Hide();
   PumpUntil(()=>(bool)walking.GetValue(pet));
   Check(speech.Token.IsCancellationRequested,"dismissing the preview stops its speech and lets deferred wandering resume");
   speech.Completion.TrySetResult(0);
   settings.Wander=false;pet.PlayAction("idle",0);shell.Close();
  }
  static void ScreenGreetingPreview(PetWindow pet,PetSettings settings,Capture capture,Api api,DesktopObservationPolicy policy,System.Collections.IDictionary events)
  {
   const System.Reflection.BindingFlags instance=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
   var type=typeof(PetWindow);
   Func<bool> noPreviewPopups=()=>!Application.Current.Windows.OfType<DesktopObservationPopup>().Any(w=>w.IsVisible);
   Func<Task<ObservationReason?>> preview=()=>pet.PreviewObservationGreetingAsync();
   var speech=new PreviewSpeech();type.GetField("proactiveGreetingSpeech",instance).SetValue(pet,new ProactiveGreetingSpeech(()=>settings,()=>speech,()=>false));
   type.GetField("observationService",instance).SetValue(pet,null);
   var schedule=(GreetingSchedule)type.GetField("greetingSchedule",instance).GetValue(pet);
   string consent=settings.DesktopObservationConsentDestination;int calls=api.Calls,captures=capture.Calls,eventCount=events.Count;
   Func<int> autoAttempts=()=>policy.TryBegin(new DesktopObservationContext(settings,pet.Skin.Id,pet.Skin.Name,null,null,DateTime.Now,true,true,()=>true),DateTime.UtcNow).AutomaticCallsLastHour;
   long manual=policy.ManualTestCount;var lastAutomatic=pet.LastAutomaticObservationUtc;int attempts=autoAttempts();
   settings.GreetingAutoReadEnabled=false;settings.DesktopObservationEnabled=false;
   Check(Wait(preview())==ObservationReason.Disabled && api.Calls==calls && capture.Calls==captures,"disabled observation preview never captures or calls the model");
   settings.DesktopObservationEnabled=true;settings.DesktopObservationConsentDestination="";
   Check(Wait(preview())==ObservationReason.ConsentRequired && api.Calls==calls && capture.Calls==captures && speech.Calls==0,"screen-aware preview needs stored consent before capture or speech");
   settings.DesktopObservationConsentDestination=consent;settings.DesktopObservationCaptureScope=DesktopObservationCaptureScope.FullScreen;
   Check(Wait(preview())==ObservationReason.ConsentRequired && api.Calls==calls && capture.Calls==captures,"foreground app consent cannot authorize a full-screen greeting preview");
   settings.DesktopObservationCaptureScope=DesktopObservationCaptureScope.Application;settings.Text.ImageSupport=CapabilitySupport.Unsupported;
   Check(Wait(preview())==ObservationReason.NoRoute && api.Calls==calls && capture.Calls==captures && noPreviewPopups(),"unavailable image route returns an inline reason without popup, capture or request");
   settings.Text.ImageSupport=CapabilitySupport.Supported;
   settings.DesktopObservationConsentDestination=consent;
   settings.GreetingEnabled=false;settings.AiGreetingEnabled=false;
   capture.Current=true;capture.LastCheck=null;api.Answer=new TaskCompletionSource<string>();pet.PlayAction("idle",0);
   var settingsHost=new Window{Title="Screen greeting settings fixture",Width=500,Height=300};
   settingsHost.Show();Pump();
   var pending=pet.PreviewObservationGreetingAsync(settingsHost);
   Check(!settingsHost.IsVisible && noPreviewPopups() && api.Calls==calls && capture.Calls==captures,"screen-aware preview yields settings to the native foreground without a popup");
   var next=schedule.NextAt;var due=DateTime.UtcNow.AddSeconds(-1);
   var nextProperty=typeof(GreetingSchedule).GetProperty("NextAt");nextProperty.SetValue(schedule,due,null);
   type.GetMethod("ProbeGreetings",instance).Invoke(pet,new object[]{DateTime.UtcNow,false});
   Check(schedule.NextAt==due,"a due automatic schedule is untouched while a screen-aware preview is pending");
   nextProperty.SetValue(schedule,next,null);
   Check(Wait(preview())==ObservationReason.Busy && api.Calls==calls && capture.Calls==captures,"duplicate preview click does not admit another request");
   PumpUntil(()=>api.Calls==calls+1);
   Check(!settingsHost.IsVisible && noPreviewPopups(),"settings stay out of the observed desktop through capture");
   api.Answer.SetResult("{\"speak\":true,\"message\":\"A preview from the captured screen.\"}");
   Check(Wait(pending)==null && settingsHost.IsVisible && noPreviewPopups(),"successful preview restores settings without a test popup");
   PumpUntil(()=>!pet.ObservationBusy);
   var bubble=(GreetingBubbleWindow)type.GetField("greeting",instance).GetValue(pet);
   var message=(TextBlock)typeof(GreetingBubbleWindow).GetField("message",instance).GetValue(bubble);
   Check(bubble.IsVisible && message.Text=="A preview from the captured screen." && api.ImageRequests>0 && speech.Calls==0,"real preview shows its grounded result with scheduled greetings, scheduled AI and auto-read all off");
   Check(api.PreviewRequests==1,"the fake transport receives the explicit preview cue and safe-skip instruction");
   Check(typeof(GreetingBubbleWindow).GetField("eventId",instance).GetValue(bubble)==null && events.Count==eventCount && capture.Last.IsDisposed,"screen-aware preview leaves no reply event or captured pixels");
   bubble.Hide();
   settings.GreetingAutoReadEnabled=true;settings.Volume=100;pet.PlayAction("idle",0);
   api.Answer=new TaskCompletionSource<string>();pending=preview();PumpUntil(()=>api.Calls==calls+2);
   api.Answer.SetResult("{\"speak\":true,\"message\":\"A spoken preview from the captured screen.\"}");
   Wait(pending);PumpUntil(()=>!pet.ObservationBusy);
   Check(bubble.IsVisible && speech.Calls==1 && speech.Text==message.Text,"enabled auto-read speaks the same grounded text shown in the greeting bubble");
   bubble.Hide();pet.PlayAction("idle",0);
   api.Answer=new TaskCompletionSource<string>();capture.LastCheck=new ManualResetEventSlim(false);capture.CurrentChecks=0;
   pending=preview();PumpUntil(()=>api.Calls==calls+3);
   Task.Run(()=>api.Answer.SetResult("{\"speak\":true,\"message\":\"A stale screen result.\"}"));
   if(!capture.LastCheck.Wait(TimeSpan.FromSeconds(10)))throw new Exception("preview currentness check timed out");
   capture.Current=false;var stale=Wait(pending);PumpUntil(()=>!pet.ObservationBusy);
   Check(stale==ObservationReason.Stale && !bubble.IsVisible && speech.Calls==1 && capture.Last.IsDisposed,"foreground changing after model completion suppresses the screen-aware bubble and speech");
   capture.LastCheck.Dispose();capture.LastCheck=null;capture.Current=true;
   settings.DesktopObservationExcludedApps.Add("app");int capturedBeforeExclusion=capture.Calls;
   var excluded=Wait(preview());PumpUntil(()=>!pet.ObservationBusy);
   Check(excluded==ObservationReason.Excluded && noPreviewPopups() && !bubble.IsVisible && speech.Calls==1 && api.Calls==calls+3 && capture.Calls==capturedBeforeExclusion+1 && capture.Last.IsDisposed,"excluded foreground is discarded without model, popup or speech");
   settings.DesktopObservationExcludedApps.Clear();
   int capturesBeforeSettingsChange=capture.Calls;
   pending=pet.PreviewObservationGreetingAsync(settingsHost);settings.Text.Model="changed-before-capture";
   Check(Wait(pending)==ObservationReason.Stale && settingsHost.IsVisible && !bubble.IsVisible && api.Calls==calls+3 && capture.Calls==capturesBeforeSettingsChange,"changed model during foreground handoff invalidates the settings before any capture or upload");
   settings.Text.Model="test";
   pending=pet.PreviewObservationGreetingAsync(settingsHost);settingsHost.Show();
   Check(Wait(pending)==ObservationReason.Cancelled && capture.Calls==capturesBeforeSettingsChange && noPreviewPopups(),"showing settings again during handoff cancels capture immediately");
   settingsHost.Close();
   Check(Object.ReferenceEquals(schedule,type.GetField("greetingSchedule",instance).GetValue(pet)) && schedule.NextAt==next && pet.LastAutomaticObservationUtc==lastAutomatic && autoAttempts()==attempts && policy.ManualTestCount==manual && events.Count==eventCount,"screen-aware previews leave automatic cadence, quota, upload-test count and observation events untouched");
  }
  static T Wait<T>(Task<T> task){Wait((Task)task);return task.GetAwaiter().GetResult();}
  static void Wait(Task task){PumpUntil(()=>task.IsCompleted);task.GetAwaiter().GetResult();}
  static void PumpUntil(Func<bool> done){var until=DateTime.UtcNow.AddSeconds(12);while(!done() && DateTime.UtcNow<until)Pump();if(!done())throw new Exception("fixture timed out");}
  static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
  static void InvokeGreeting(PetWindow pet){typeof(PetWindow).GetMethod("ShowGreeting",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(pet,null);}
  static bool GreetingPending(PetWindow pet){return typeof(PetWindow).GetField("greetingRequest",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).GetValue(pet)!=null;}
  sealed class TimeoutClock:IClock
  {
   public DateTime UtcNow{get{return DateTime.UtcNow;}}public volatile bool ModelStarted;public TaskCompletionSource<bool> Timeout=new TaskCompletionSource<bool>();
   public Task Delay(TimeSpan duration,CancellationToken cancel){if(duration==TimeSpan.FromSeconds(8)){ModelStarted=true;return Timeout.Task;}return Task.Delay(duration,cancel);}
  }
  sealed class Capture:IDesktopObservationCapture
  {
   public DesktopCaptureStatus Status=DesktopCaptureStatus.Ready;public int Calls;public bool ThrowCurrent;public volatile bool Current=true;public int CurrentChecks;public ManualResetEventSlim LastCheck;public DesktopObservationFrame Last;public bool Block;public TaskCompletionSource<DesktopObservationFrame> Release=new TaskCompletionSource<DesktopObservationFrame>();public DesktopCaptureStatus GetStatus(DesktopCaptureOptions options=null){return Status;}public bool IsCurrent(DesktopObservationFrame f){if(ThrowCurrent)throw new InvalidOperationException("fixture");if(Interlocked.Increment(ref CurrentChecks)==3 && LastCheck!=null)LastCheck.Set();return Current;}
   public Task<DesktopObservationFrame> CaptureForegroundAsync(DesktopCaptureOptions options,CancellationToken cancel){Calls++;return Block?Release.Task:Task.FromResult(Frame());}
   public DesktopObservationFrame Frame(){var image=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[]{255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255},8);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));byte[] bytes;using(var stream=new MemoryStream()){encoder.Save(stream);bytes=stream.ToArray();}return Last=new DesktopObservationFrame(bytes,DateTimeOffset.UtcNow,new DesktopObservationIdentity(1,2,3,4,"app","","",0,0,2,2));}
  }
  sealed class Api:IConversationApi
  {
   public int Calls,ImageRequests,PreviewRequests;public TaskCompletionSource<string> Answer=new TaskCompletionSource<string>();
   public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken cancel)
   {
    if(messages.Any(m=>m.Attachments!=null&&m.Attachments.Count>0))Interlocked.Increment(ref ImageRequests);
    if(messages.Any(m=>m.Role=="system"&&m.Content.Contains("The user explicitly requested a preview.")&&m.Content.Contains("cannot be discussed safely.")))Interlocked.Increment(ref PreviewRequests);
    Interlocked.Increment(ref Calls);return Answer.Task;
   }
   public Task<string> TranscribeAsync(ConnectionSettings settings,byte[] bytes,CancellationToken cancel){throw new NotSupportedException();}public Task<byte[]> SpeechAsync(ConnectionSettings settings,string voice,string text,CancellationToken cancel){throw new NotSupportedException();}public void Dispose(){}
  }
  sealed class PreviewSpeech:IReplySpeech
  {
   public int Calls;public string Text;public CancellationToken Token;public TaskCompletionSource<int> Completion;
   public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel){Calls++;Text=text;Token=cancel;return Completion==null?Task.FromResult(0):Completion.Task;}
   public void SetVolume(int volume){}public void Stop(){}public void Dispose(){}
  }
 }
}

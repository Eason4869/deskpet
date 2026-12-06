using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class ProactiveGreetingSpeechTests
    {
        static int checks;
        static Type serviceType;
        static PropertyInfo preference;
        static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
        static object Service(PetSettings settings,Func<IReplySpeech> factory,Func<bool> busy=null)
        {return Activator.CreateInstance(serviceType,new object[]{new Func<PetSettings>(()=>settings),factory,busy});}
        static Task Speak(object service,string text){return (Task)serviceType.GetMethod("SpeakAsync").Invoke(service,new object[]{text});}
        static void Stop(object service){serviceType.GetMethod("Stop").Invoke(service,null);}
        static void Refresh(object service){serviceType.GetMethod("Refresh").Invoke(service,null);}
        [STAThread] public static int Main(string[] arguments)
        {
            try{
                if(arguments.Contains("--native-system-speech"))NativeSystemSpeech();
                else {Run().GetAwaiter().GetResult();Host();}
                Console.WriteLine("Proactive greeting speech: "+checks+" passed");return 0;
            }
            catch(Exception e){Console.WriteLine("FAIL proactive greeting speech: "+e);return 1;}
        }
        static void NativeSystemSpeech()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"native-greeting-speech-"+Guid.NewGuid().ToString("N"));
            try{
                using(var output=new SpeechOutput(null,root,Dispatcher.CurrentDispatcher))
                using(LanguageRequestScope.Enter(TextResources.PrepareLanguage("zh_CN")))
                {
                    var settings=new PetSettings{UseCloudVoice=false,Volume=1};
                    var speaking=output.SpeakAsync("你好，桌面伙伴。",settings,CancellationToken.None);
                    PumpUntil(()=>speaking.IsCompleted);
                    speaking.GetAwaiter().GetResult();
                    Check(!Directory.Exists(root)||Directory.GetFiles(root,"*.wav").Length==0,"automatic Chinese system voice completes playback and clears temporary audio");
                }
            }finally{app.Shutdown();if(Directory.Exists(root))Directory.Delete(root,true);}
        }
        static async Task Run()
        {
            preference=typeof(PetSettings).GetProperty("GreetingAutoReadEnabled");
            Check(preference!=null,"independent auto-read preference exists");
            Check((bool)preference.GetValue(new PetSettings(),null),"auto-read defaults on");
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{}")))
                Check((bool)preference.GetValue(new DataContractJsonSerializer(typeof(PetSettings)).ReadObject(stream),null),"old settings enable proactive speech by default");
            var settings=new PetSettings();preference.SetValue(settings,false,null);
            Check(!(bool)preference.GetValue(settings.Copy(),null),"copy keeps independent opt-out");
            string root=Path.Combine("work","proactive-speech-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            try{
                var store=new SettingsStore(Path.Combine(root,"settings.json"));store.Save(settings);
                Check(!(bool)preference.GetValue(store.Load(),null),"opt-out persists across restart");
                typeof(SettingsStore).GetMethod("CopyPreferences",BindingFlags.Static|BindingFlags.NonPublic).Invoke(null,new object[]{new PetSettings(),settings});
                Check((bool)preference.GetValue(settings,null),"reset restores auto-read default");
            }finally{Directory.Delete(root,true);}
            serviceType=typeof(PetSettings).Assembly.GetType("Dafeiyu.ProactiveGreetingSpeech");
            Check(serviceType!=null,"shared dedicated proactive speech owner exists");
            await Policy();await Lifecycle();
        }
        static async Task Policy()
        {
            var settings=new PetSettings{Volume=34};int creates=0;bool busy=false;FakeSpeech output=null;
            var service=Service(settings,()=>{creates++;return output=new FakeSpeech();},()=>busy);
            try{
                Check(creates==0,"speech output opens lazily");
                settings.ReadReplies=false;
                preference.SetValue(settings,false,null);await Speak(service,"auto-read off");preference.SetValue(settings,true,null);
                settings.QuietMode=true;await Speak(service,"quiet");settings.QuietMode=false;
                settings.Volume=0;await Speak(service,"muted");settings.Volume=34;
                busy=true;await Speak(service,"reply or microphone active");busy=false;
                await Speak(service,"  ");Check(creates==0,"greeting opt-out, DND, mute, busy and blank text suppress output");
                var task=Speak(service,"visible screen-aware greeting");
                Check(creates==1&&output.Text=="visible screen-aware greeting"&&output.Settings.Volume==34,"shown greeting reaches speech with configured volume while reply reading is off");
                settings.Volume=55;Check(output.Settings.Volume==34,"active speech owns an immutable settings snapshot");
                output.Completion.SetResult(true);await task;Check(output.Disposals==1,"successful utterance releases its dedicated output");
                Check(creates==1,"leaving quiet or unmuting never replays suppressed greetings");
            }finally{((IDisposable)service).Dispose();}
        }
        static async Task Lifecycle()
        {
            var settings=new PetSettings();FakeSpeech current=null;int creates=0;bool busy=false;
            var service=Service(settings,()=>{creates++;return current=new FakeSpeech();},()=>busy);
            var first=Speak(service,"first");var previous=current;
            var second=Speak(service,"replacement");
            Check(previous.Token.IsCancellationRequested&&previous.Stops>0,"replacement cancels previous utterance before beginning another");
            await first;Check(previous.Disposals==1,"uncooperative cancelled output is released without waiting for completion");
            settings.QuietMode=true;Refresh(service);await second;
            Check(current.Token.IsCancellationRequested&&current.Stops>0&&current.Disposals==1,"entering DND immediately interrupts and releases active speech");
            settings.QuietMode=false;Refresh(service);Check(creates==2,"leaving DND does not restart speech");
            var active=Speak(service,"reply switch");settings.ReadReplies=false;Refresh(service);
            Check(!current.Token.IsCancellationRequested,"turning reply reading off keeps proactive speech active");
            current.Completion.SetResult(true);await active;
            active=Speak(service,"independent switch");preference.SetValue(settings,false,null);Refresh(service);await active;
            Check(current.Token.IsCancellationRequested,"turning proactive auto-read off interrupts speech");preference.SetValue(settings,true,null);
            active=Speak(service,"microphone starts");busy=true;Refresh(service);await active;
            Check(current.Token.IsCancellationRequested,"reply, dictation or live audio takes priority over proactive speech");busy=false;
            active=Speak(service,"companion changed or bubble dismissed");Stop(service);await active;
            Check(current.Token.IsCancellationRequested,"explicit owner stop cancels pending or playing speech");
            active=Speak(service,"shutdown");((IDisposable)service).Dispose();await active;
            Check(current.Token.IsCancellationRequested&&current.Disposals==1,"shutdown cancels and releases active output");
            await Speak(service,"after shutdown");Check(creates==7,"shutdown rejects future playback");
            previous.Completion.TrySetException(new InvalidOperationException("late backend failure"));
        }
        static void Host()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"proactive-speech-ui-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);PetWindow pet=null;Window settingsHost=null;SettingsPage panel=null;
            try{
                SpeechVolume(Path.Combine(root,"speech-gain"));
                var settings=new PetSettings{SkinId="dafeiyu",GreetingEnabled=true,AiGreetingEnabled=false,ReadReplies=true,AutoUpdate=false,FollowCursor=false,Wander=false,AutoSleepEnabled=false,ClickThrough=true,HideOnFullscreen=false,SaveChatHistory=false,OnboardingState="completed",Text=new ConnectionSettings{BaseUrl="http://127.0.0.1:1/v1",Model="fixture",ImageSupport=CapabilitySupport.Supported}};
                foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";
                pet=new PetWindow(null,settings,new SettingsStore(Path.Combine(root,"settings.json")),null);
                pet.HolidayLocalTime=()=>new DateTime(2026,3,4,12,0,0);
                settingsHost=new Window{Width=900,Height=650,ShowInTaskbar=false};
                settingsHost.Show();pet.Show();Pump();
                pet.GreetingRelationshipReader=(id,pack,locale)=>Task.FromResult<RelationshipExperienceContent>(null);
                var speechBusy=typeof(PetWindow).GetProperty("ProactiveSpeechBusy",BindingFlags.Instance|BindingFlags.NonPublic);
                int creates=0;FakeSpeech output=null;var speech=new ProactiveGreetingSpeech(()=>pet.Settings,()=>{creates++;return output=new FakeSpeech();},()=>(bool)speechBusy.GetValue(pet,null));
                typeof(PetWindow).GetField("proactiveGreetingSpeech",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(pet,speech);
                int history=pet.Conversation.History.Messages.Count;
                pet.PlayAction("idle",0);pet.PreviewGreeting();PumpUntil(()=>creates==1,"preset preview");
                var bubble=app.Windows.OfType<GreetingBubbleWindow>().Single();
                string shown=((TextBlock)LogicalTreeHelper.FindLogicalNode(bubble,"GreetingMessage")).Text;
                Check(bubble.IsVisible&&shown==output.Text,"actual preset preview reads its displayed bubble text");
                pet.SetReplySpeech(false);Pump();
                Check(!pet.Settings.ReadReplies&&!output.Token.IsCancellationRequested,"the actual chat speaker toggle does not interrupt a greeting");
                panel=new SettingsPage(pet);settingsHost.Content=panel;panel.SelectCompanionSection(2);Pump();
                var enabled=(CheckBox)panel.FindControl("GreetingEnabled");var autoRead=(CheckBox)panel.FindControl("GreetingAutoReadEnabled");var ai=(CheckBox)panel.FindControl("AiGreetingEnabled");var parent=(Panel)LogicalTreeHelper.GetParent(enabled);
                Check(parent.Children.IndexOf(enabled)<parent.Children.IndexOf(autoRead)&&parent.Children.IndexOf(autoRead)<parent.Children.IndexOf(ai),"auto-read switch sits between proactive and AI switches");
                pet.PlayAction("idle",0);pet.PreviewGreeting();PumpUntil(()=>creates==2);var speaking=output;
                autoRead.IsChecked=false;Pump();
                Check(bubble.IsVisible&&speaking.Token.IsCancellationRequested&&!pet.Store.Load().GreetingAutoReadEnabled,"turning actual UI auto-read off stops speech and retains the bubble");
                pet.PlayAction("idle",0);pet.PreviewGreeting();Pump();Check(creates==2&&bubble.IsVisible,"disabled auto-read keeps subsequent bubble greetings silent");
                autoRead.IsChecked=true;Pump();Check(creates==2,"enabling UI auto-read does not replay prior greeting");
                var api=new GreetingApi{Reply="An AI greeting just for you."};pet.GreetingGenerator=new GreetingService(()=>api,TimeSpan.FromSeconds(1));ai.IsChecked=true;
                pet.PlayAction("idle",0);pet.PreviewGreeting();PumpUntil(()=>creates==3);
                Check(api.Calls==1&&output.Text=="An AI greeting just for you."&&pet.Conversation.History.Messages.Count==history,"AI greeting speaks once without an extra model request or history turn");
                var lifetime=(DispatcherTimer)typeof(GreetingBubbleWindow).GetField("lifetime",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(bubble);lifetime.Interval=TimeSpan.FromMilliseconds(30);
                Pump();Pump();Check(bubble.IsVisible&&!output.Token.IsCancellationRequested,"automatic bubble expiry waits while synthesis or playback is pending");
                output.Completion.SetResult(true);PumpUntil(()=>!bubble.IsVisible);Check(output.Disposals==1,"expired bubble closes promptly once speech finishes");
                api.Reply="Another greeting for the close button.";pet.PlayAction("idle",0);pet.PreviewGreeting();PumpUntil(()=>creates==4);
                Check(lifetime.Interval==TimeSpan.FromSeconds(12),"a replacement greeting receives its full initial bubble lifetime");
                ((Button)LogicalTreeHelper.FindLogicalNode(bubble,"DismissGreeting")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();Check(output.Token.IsCancellationRequested&&!bubble.IsVisible,"actual bubble close button interrupts owned speech");
                settingsHost.Content=null;Pump();pet.PlayAction("idle",0);
                var notice=typeof(PetWindow).GetField("relationshipNotice",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(pet) as Window;if(notice!=null)notice.Close();
                var showGreeting=typeof(PetWindow).GetMethod("ShowGreeting",BindingFlags.Instance|BindingFlags.NonPublic);
                settings.AiGreetingEnabled=false;
                showGreeting.Invoke(pet,null);PumpUntil(()=>creates==5,"ordinary automatic greeting");
                shown=((TextBlock)LogicalTreeHelper.FindLogicalNode(bubble,"GreetingMessage")).Text;
                Check(!pet.Settings.ReadReplies&&bubble.IsVisible&&shown==output.Text,"ordinary automatic greeting reads its visible text while reply reading is off");
                var capture=new GreetingCapture();api.Reply="{\"speak\":true,\"message\":\"Your screen-aware greeting.\"}";pet.ObservationCaptureFactory=()=>capture;pet.ObservationApiFactory=()=>api;pet.ObservationInputTick=()=>1;
                settings.AiGreetingEnabled=true;settings.DesktopObservationEnabled=true;settings.DesktopObservationConsentVersion=DesktopObservationConsent.Version;settings.DesktopObservationConsentDestination=DesktopObservationConsent.Destination(settings);
                showGreeting.Invoke(pet,null);PumpUntil(()=>creates==6,"screen-aware automatic greeting");
                Check(!pet.Settings.ReadReplies&&capture.Calls==1&&output.Text=="Your screen-aware greeting."&&bubble.IsVisible,"automatic screen observation reads its visible greeting while reply reading is off");
                pet.SetQuietMode(true);Pump();Check(output.Token.IsCancellationRequested,"actual DND action interrupts screen-aware speech");pet.SetQuietMode(false);Pump();Check(creates==6,"leaving actual DND does not replay screen-aware speech");
                api.Reply="{\"speak\":true,\"message\":\"Raw manual test description.\"}";
                var test=pet.GenerateObservationAsync(settings.Copy(),pet.Skin.Id,pet.Skin.Name,null,null,CancellationToken.None,DesktopObservationMode.ManualTest);PumpUntil(()=>test.IsCompleted);using(var decision=test.GetAwaiter().GetResult()){}
                Check(creates==6,"manual observation test results are never automatically read aloud");
                ReplyControls(pet,settingsHost,panel,autoRead);
            }finally{if(settingsHost!=null)settingsHost.Close();if(panel!=null)panel.Dispose();if(pet!=null){pet.Close();Pump();}app.Shutdown();}
        }
        static void SpeechVolume(string root)
        {
            var samples=new byte[32000*3];
            new byte[]{0xe8,0x03,0x18,0xfc,0x30,0x75,0xd0,0x8a}.CopyTo(samples,32000);
            var encoded=WaveData.EncodePcm(samples);
            var wave=new byte[encoded.Length+10];
            Buffer.BlockCopy(encoded,0,wave,0,36);
            Buffer.BlockCopy(encoded,36,wave,46,encoded.Length-36);
            Encoding.ASCII.GetBytes("JUNK").CopyTo(wave,36);wave[40]=1;wave[44]=42;
            BitConverter.GetBytes(wave.Length-8).CopyTo(wave,4);
            const int sampleOffset=32054;
            var play=typeof(SpeechOutput).GetMethod("PlayWave",BindingFlags.NonPublic|BindingFlags.Instance);
            var playerField=typeof(SpeechOutput).GetField("activePlayer",BindingFlags.NonPublic|BindingFlags.Instance);
            using(var output=new SpeechOutput(null,root,Dispatcher.CurrentDispatcher))
            {
                foreach(int volume in new[]{50,100})
                using(var cancel=new CancellationTokenSource())
                {
                    output.SetVolume(volume);
                    var playing=(Task)play.Invoke(output,new object[]{wave.Clone(),volume,cancel.Token});
                    try
                    {
                        PumpUntil(()=>playerField.GetValue(output)!=null||playing.IsCompleted,"preparing WAV playback");
                        if(playing.IsCompleted)playing.GetAwaiter().GetResult();
                        var file=Directory.GetFiles(root,"*.wav").Single();
                        var saved=File.ReadAllBytes(file);
                        var player=(MediaPlayer)playerField.GetValue(output);
                        if(volume==50)
                            Check(player.Volume==0.5&&saved.SequenceEqual(wave),"volume 50 keeps its previous media level and WAV samples");
                        else
                        {
                            Check(player.Volume==1.0&&BitConverter.ToInt16(saved,sampleOffset)==2000&&BitConverter.ToInt16(saved,sampleOffset+2)==-2000,
                                "volume 100 amplifies the actual PCM samples beyond the Windows player ceiling");
                            Check(BitConverter.ToInt16(saved,sampleOffset+4)>0&&BitConverter.ToInt16(saved,sampleOffset+6)<0,"strong peaks stay in range without wrapping into the other polarity");
                            Check(saved.Take(54).SequenceEqual(wave.Take(54)),"PCM amplification preserves the WAV header and padded metadata");
                            output.SetVolume(50);
                            Check(player.Volume==0.25,"changing volume within prepared headroom takes effect on active playback");
                        }
                        output.SetVolume(0);
                        Check(player.Volume==0,"muting active speech applies immediately");
                    }
                    finally
                    {
                        cancel.Cancel();PumpUntil(()=>playing.IsCompleted,"stopping WAV playback");
                    }
                    Check(playing.IsCanceled&&Directory.GetFiles(root,"*.wav").Length==0,"cancelled playback cleans up the WAV file");
                }
            }
        }
        static void ReplyControls(PetWindow pet,Window host,SettingsPage greetingSettings,CheckBox autoRead)
        {
            var replySettings=new ConversationSettingsPanel(pet);replySettings.ShowTarget("ReadReplies");
            var speaker=UiIcons.Speech(pet);
            var surface=new DockPanel();
            DockPanel.SetDock(speaker,Dock.Top);surface.Children.Add(speaker);
            DockPanel.SetDock(replySettings,Dock.Left);replySettings.Width=420;surface.Children.Add(replySettings);
            surface.Children.Add(greetingSettings);host.Content=surface;Pump();
            var readReplies=(CheckBox)LogicalTreeHelper.FindLogicalNode(replySettings,"ReadReplies");
            Check(speaker.IsChecked==false&&readReplies.IsChecked==false&&autoRead.IsChecked==true,"reply controls share the off setting while greeting auto-read remains on");

            readReplies.IsChecked=true;
            Check(speaker.IsChecked==false&&!pet.Settings.ReadReplies,"the reply-reading edit takes effect only when saved");
            var save=replySettings.SaveAsync();PumpUntil(()=>save.IsCompleted,"saving reply reading");
            Check(save.GetAwaiter().GetResult()&&speaker.IsChecked==true&&pet.Store.Load().ReadReplies,"saving reply reading updates the actual header speaker and persists");

            var session=pet.Conversation;
            var speechField=typeof(ConversationSession).GetField("speech",BindingFlags.Instance|BindingFlags.NonPublic);
            var originalSpeech=speechField.GetValue(session);
            var replyOutput=new FakeSpeech();
            speechField.SetValue(session,replyOutput);
            try
            {
                session.History.Commit("Fixture question","Fixture reply");
                var reply=session.History.Messages.Last();
                var speaking=session.SpeakReplyAsync(reply.Id,pet.Settings);
                autoRead.IsChecked=false;Pump();
                Check(readReplies.IsChecked==true&&speaker.IsChecked==true&&pet.Store.Load().ReadReplies
                    &&session.Stage==ConversationStage.Speaking&&replyOutput.Stops==0&&!replyOutput.Token.IsCancellationRequested,
                    "turning greeting auto-read off preserves the reply settings and active reply playback");
                replyOutput.Completion.SetResult(true);PumpUntil(()=>speaking.IsCompleted,"finishing reply playback");speaking.GetAwaiter().GetResult();
            }
            finally{replyOutput.Completion.TrySetResult(true);speechField.SetValue(session,originalSpeech);}

            var contextUsage=(CheckBox)LogicalTreeHelper.FindLogicalNode(replySettings,"ShowContextUsage");
            contextUsage.IsChecked=!(contextUsage.IsChecked==true);
            var contextDraft=contextUsage.IsChecked;
            speaker.IsChecked=false;Pump();
            Check(readReplies.IsChecked==false&&!pet.Store.Load().ReadReplies&&contextUsage.IsChecked==contextDraft&&replySettings.HasUnsavedChanges,
                "the header speaker updates the reply setting without replacing another draft");
            readReplies.IsChecked=true;speaker.IsChecked=true;Pump();
            Check(readReplies.IsChecked==true&&contextUsage.IsChecked==contextDraft&&!pet.Store.Load().GreetingAutoReadEnabled,
                "header speaker changes keep the greeting setting independent");
        }
        static void PumpUntil(Func<bool> done,string operation="greeting speech UI"){var until=DateTime.UtcNow.AddSeconds(10);while(!done()&&DateTime.UtcNow<until)Pump();if(!done())throw new Exception(operation+" timed out");}
        static void Pump(){var frame=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(80)};timer.Tick+=delegate{timer.Stop();frame.Continue=false;};timer.Start();Dispatcher.PushFrame(frame);}
        sealed class GreetingApi:IConversationApi
        {
            public string Reply;public int Calls;
            public Task<string> ChatAsync(ConnectionSettings settings,IList<ChatMessage> messages,CancellationToken cancel){Calls++;return Task.FromResult(Reply);}
            public Task<string> TranscribeAsync(ConnectionSettings s,byte[] w,CancellationToken c){throw new NotSupportedException();}
            public Task<byte[]> SpeechAsync(ConnectionSettings s,string v,string t,CancellationToken c){throw new NotSupportedException();}public void Dispose(){}
        }
        sealed class GreetingCapture:IDesktopObservationCapture
        {
            public int Calls;public DesktopCaptureStatus GetStatus(DesktopCaptureOptions options=null){return DesktopCaptureStatus.Ready;}public bool IsCurrent(DesktopObservationFrame frame){return true;}
            public Task<DesktopObservationFrame> CaptureForegroundAsync(DesktopCaptureOptions options,CancellationToken cancel)
            {
                Calls++;var image=BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[]{255,0,0,255,0,255,0,255,0,0,255,255,255,255,255,255},8);
                var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using(var stream=new MemoryStream()){encoder.Save(stream);return Task.FromResult(new DesktopObservationFrame(stream.ToArray(),DateTimeOffset.UtcNow,new DesktopObservationIdentity(1,2,3,4,"fixture","","",0,0,2,2)));}
            }
        }
        sealed class FakeSpeech:IReplySpeech
        {
            public string Text;public PetSettings Settings;public CancellationToken Token;public int Stops,Disposals;
            public readonly TaskCompletionSource<bool> Completion=new TaskCompletionSource<bool>();
            public Task SpeakAsync(string text,PetSettings settings,CancellationToken cancel){Text=text;Settings=settings;Token=cancel;return Completion.Task;}
            public void Stop(){Stops++;}public void SetVolume(int value){}public void Dispose(){Disposals++;}
        }
    }
}

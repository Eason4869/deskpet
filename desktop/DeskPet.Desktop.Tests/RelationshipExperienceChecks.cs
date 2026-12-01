using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.LogicalTree;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Dafeiyu;
using DeskPet.Desktop;
internal static class RelationshipExperienceChecks
{
    sealed class PopupRandom:Random {readonly double sample;internal PopupRandom(double value){sample=value;}public override double NextDouble(){return sample;}}
    static void PopupChance(PetWindow pet,double sample){typeof(PetWindow).GetField("random",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(pet,new PopupRandom(sample));}

    internal static int Run(string directory,bool crossing=false,string? language=null,bool visibilityOnly=false)
    {
        int count=0;void Check([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool ok,string reason){if(!ok)throw new Exception(reason);count++;Console.WriteLine("PASS "+reason);}
        void Complete(Task task){var watch=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(watch.ElapsedMilliseconds>15000)throw new TimeoutException("S1 native fixture");Dispatcher.UIThread.RunJobs();Thread.Sleep(1);}task.GetAwaiter().GetResult();Dispatcher.UIThread.RunJobs();}
        void Pause(int ms){var watch=System.Diagnostics.Stopwatch.StartNew();var frame=new DispatcherFrame();using(var timer=new System.Threading.Timer(_=>Dispatcher.UIThread.Post(()=>{if(watch.ElapsedMilliseconds>=ms)frame.Continue=false;}),null,0,10))Dispatcher.UIThread.PushFrame(frame);}
        void Until(Func<bool> ready,string name){var watch=System.Diagnostics.Stopwatch.StartNew();while(!ready()){if(watch.ElapsedMilliseconds>10000)throw new TimeoutException(name);Pause(10);}Console.WriteLine("SETTLED "+name+" elapsedMs="+watch.ElapsedMilliseconds);}
        Directory.CreateDirectory(directory);var source=Path.Combine(directory,"source");Directory.CreateDirectory(source);File.Copy(Path.GetFullPath("assets/e-bao-spritesheet.png"),Path.Combine(source,"atlas.png"));
        const string reply="S1 familiar native imported response: glad you are here.";
        string manifest="{\"version\":1,\"name\":\"S1 native imported\",\"atlas\":\"atlas.png\",\"relationship\":{\"fallback_locale\":\"en_US\",\"stages\":{\"familiar\":{\"welcome\":{\"en_US\":\"S1 native welcome.\"},\"interaction\":{\"en_US\":\""+reply+"\"}}}}}";
        File.WriteAllText(Path.Combine(source,"pet.json"),manifest);var imported=SpriteAssets.Import(Path.Combine(source,"pet.json"),directory);var reloaded=SpriteAssets.LoadSkins(directory).Single(s=>s.Id==imported.Id);
        Check(reloaded.Relationship?.Stages["familiar"].Interaction["en_US"]==reply&&reloaded.Atlas!=null&&reloaded.OfficialCharacterId==null,"actual native v1 import and rediscovery retain content without official trust");
        SecretProtection.Configure(new TestProtector());var settings=new PetSettings{UiLanguage=language??"en_US",AutoUpdate=false,GreetingEnabled=false,ReadReplies=false,OnboardingState="completed",Wander=false,FollowCursor=false,HideOnFullscreen=false,SelectedCompanionKey=reloaded.PickerKey};foreach(var key in settings.Hotkeys.Keys.ToArray())settings.Hotkeys[key]="";new SettingsStore(Path.Combine(directory,"settings.json")).Save(settings);
        var lifetime=new ClassicDesktopStyleApplicationLifetime();using var owner=new DesktopController(lifetime,new FixtureRuntime(directory));PopupChance(owner.Pet,0);try{Check(owner.Skin.PickerKey==reloaded.PickerKey,"real host selects actually imported skin");
        var now=RelationshipTime.Current();for(int day=8;day>=2;day--){var t=new RelationshipTime(now.UtcNow.AddDays(-day),now.LocalOffset);Record(RelationshipEventType.Visit,"v"+day,t);Record(RelationshipEventType.SuccessfulWorkTask,"wa"+day,t);Record(RelationshipEventType.SuccessfulWorkTask,"wb"+day,t);}var yesterday=new RelationshipTime(now.UtcNow.AddDays(-1),now.LocalOffset);Record(RelationshipEventType.SuccessfulWorkTask,"ya",yesterday);if(crossing){Record(RelationshipEventType.CompletedConversation,"yc",yesterday);Record(RelationshipEventType.UserInteraction,"yi",yesterday);}else Record(RelationshipEventType.SuccessfulWorkTask,"yb",yesterday);
        void Record(RelationshipEventType kind,string id,RelationshipTime time){var result=owner.RelationshipService.Record(owner.RelationshipCompanionId,kind,id,time);if(!result.Success)throw new Exception(result.Error);}
        RelationshipFeedbackWindow? Notice()=>(RelationshipFeedbackWindow?)typeof(DesktopController).GetField("relationshipNotice",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(owner);
        owner.Pet.Show();Until(()=>Notice()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==TextResources.Format("relationship.feedback.gain",2))==true,"initial native visible visit after observer baseline");Check(owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==(crossing?79:80),"actual native visible visit gives exact80");Check(Notice()!=null,"initial visible visit feedback survives observer initialization");Notice()?.Close();
        if(visibilityOnly){
            var apply=typeof(PetWindow).GetMethod("ApplyFullscreenVisibility",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!;
            void Fullscreen(bool hidden)=>apply.Invoke(owner.Pet,new object[]{hidden});
            var visibilitySkin=owner.Skins.Single(s=>s.OfficialCharacterId=="e-bao");Complete(owner.SelectSkinAsync(visibilitySkin,CompanionSelectionOrigin.PetMenu));Complete(owner.Relationships.FlushAsync());Pause(700);Notice()?.Close();
            string visibleReply=RelationshipContent.Interaction("first_meeting",owner.RelationshipPack);int beforeScore=owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score;
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            InteractionPlayback Playback()=>(InteractionPlayback)typeof(PetWindow).GetField("playback",flags)!.GetValue(owner.Pet)!;
            int Revision()=>(int)typeof(PetWindow).GetField("relationshipActionRevision",flags)!.GetValue(owner.Pet)!;
            int Epoch()=>(int)typeof(PetWindow).GetField("relationshipContentEpoch",flags)!.GetValue(owner.Pet)!;
            bool HasReply()=>Notice()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Name=="RelationshipInteraction"&&t.Text==visibleReply)==true;
            void AwaitReply(int limit){var deadline=System.Diagnostics.Stopwatch.StartNew();while(!HasReply()&&deadline.ElapsedMilliseconds<limit)Pause(10);}
            void State(string phase){var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;Console.WriteLine("VISIBILITY_STATE phase="+phase+" epoch="+typeof(PetWindow).GetField("relationshipContentEpoch",flags)!.GetValue(owner.Pet)+" revision="+typeof(PetWindow).GetField("relationshipActionRevision",flags)!.GetValue(owner.Pet)+" action="+typeof(PetWindow).GetProperty("action",flags)!.GetValue(owner.Pet)+" loop="+((InteractionPlayback)typeof(PetWindow).GetField("playback",flags)!.GetValue(owner.Pet)!).Clip.Loop+" visible="+owner.Pet.IsPetVisible);}
            using(new RelationshipStore(directory).Acquire()){
                int priorRevision=Revision();owner.Pet.UserInteract("sleeping");Check(Revision()>priorRevision&&Playback().Action=="sleeping"&&Playback().Clip.Loop&&!owner.Relationships.FlushAsync().IsCompleted,"actual admitted official sleep changes revision and loops while real store is held");Check((bool)typeof(PetWindow).GetMethod("RelationshipInteractionAllowed",flags)!.Invoke(owner.Pet,new object[]{owner.RelationshipCompanionId})!,"current official interaction presentation is allowed before visibility loss");State("started");int priorEpoch=Epoch();Fullscreen(true);State("hidden");Check(owner.Pet.IsVisible&&!owner.Pet.IsPetVisible&&owner.Pet.Opacity==0,"actual fullscreen-result policy hides owned shown window through opacity");Check(Epoch()==priorEpoch+1,"entering fullscreen-hidden advances content epoch exactly once");Fullscreen(true);Check(Epoch()==priorEpoch+1,"unchanged fullscreen-hidden policy does not repeatedly invalidate");
                Pause(1100);State("before-restore");Fullscreen(false);State("restored");Check(owner.Pet.IsPetVisible&&owner.Pet.Opacity==1,"actual fullscreen-result policy restores owned window");
            }
            // Model a late UI continuation: both actual admitted producers settle
            // before dispatching the interaction's already-queued UI continuation.
            var drained=owner.Relationships.FlushAsync();Check(drained.Wait(15000),"actual interaction and restore visit drain before late UI callbacks");drained.GetAwaiter().GetResult();Console.WriteLine("LATE_UI_DRAIN pending="+owner.Relationships.PendingCount+" worker="+drained.Status);Dispatcher.UIThread.RunJobs();AwaitReply(2000);State("after-flush");Check(owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==beforeScore+1,"held actual interaction persists exactly once across fullscreen restore");
            Check(!HasReply(),"pending pre-fullscreen interaction response is discarded after restore");Notice()?.Close();
            using(new RelationshipStore(directory).Acquire()){int priorRevision=Revision();owner.Pet.UserInteract("sleeping");Check(Revision()>priorRevision&&Playback().Action=="sleeping"&&Playback().Clip.Loop&&!owner.Relationships.FlushAsync().IsCompleted,"visible slow comparison is another admitted looping action");Fullscreen(false);Pause(1200);Fullscreen(false);}
            Complete(owner.Relationships.FlushAsync());AwaitReply(2000);State("after-visible-flush");Check(HasReply(),"unchanged visible policy and periodic probes retain current slow looping-action response");
            return count;
        }
        var maintenance=owner.DataMaintenance.BeginAsync();Complete(maintenance);using(maintenance.Result){owner.Pet.UserInteract("petting");Pause(500);Check(Notice()==null,"actual native maintenance refusal produces no stage response");}Check(owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==(crossing?79:80),"native refused interaction adds no points");
        owner.Pet.UserInteract("petting");Complete(owner.Relationships.FlushAsync());Until(()=>Notice()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==TextResources.Format("relationship.feedback.gain",1))==true,"actual native +1 after claim and 400ms coalescing");Check(owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==(crossing?80:81),"actual native petting gives exact81");var notice=Notice()!;
        Check(notice!=null&&notice.IsVisible&&notice.GetLogicalDescendants().OfType<TextBlock>().Count(t=>t.Text==reply)==1,"actual native petting displays unique imported stage reply once");
        Check(notice.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==TextResources.Format("relationship.feedback.gain",1)),"native reply retains +1 after400ms");Check(!notice.ShowActivated&&!notice.ShowInTaskbar,"native unified notice remains passive");
        var evidence=Path.GetFullPath(Path.Combine("work","relationship-experience","native-"+Guid.NewGuid().ToString("N")));Directory.CreateDirectory(evidence);
        void Capture(RelationshipFeedbackWindow window,string name)
        {
            // The live one-second dismissal is verified in the motion fixture.
            // Freeze these successfully opened windows while rendering screenshot evidence.
            var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            var timer=(System.Threading.Timer)typeof(RelationshipFeedbackWindow).GetField("lifetime",flags)!.GetValue(window)!;
            ((System.Diagnostics.Stopwatch)typeof(RelationshipFeedbackWindow).GetField("age",flags)!.GetValue(window)!).Restart();
            timer.Change(Timeout.Infinite,Timeout.Infinite);
            Dispatcher.UIThread.RunJobs();
            var surfaceCard=(Border)((Border)window.Content!).Child!;
            surfaceCard.Opacity=1;
            ((Avalonia.Media.TranslateTransform)surfaceCard.RenderTransform!).Y=0;
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();using(var picture=window.CaptureRenderedFrame())picture!.Save(Path.Combine(evidence,name+"-framebuffer.png"),new PngBitmapEncoderOptions());using(var surface=new RenderTargetBitmap(new Avalonia.PixelSize((int)Math.Ceiling(window.Bounds.Width),(int)Math.Ceiling(window.Bounds.Height)))){surface.Render(window);surface.Save(Path.Combine(evidence,name+".png"),new PngBitmapEncoderOptions());}}
        Capture(notice,"response-and-gain");if(crossing){var milestone=owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Milestones.Single(m=>m.StageId=="familiar");Check(notice.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==RelationshipContent.StageName("familiar"))&&notice.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==RelationshipCardData.FormatDate(milestone.EarnedLocalDate)),"actual native79 to80 preserves earned stage/date with reply and +1");Console.WriteLine("CROSSING_CAPTURE_ROOT "+evidence);return count;}Console.WriteLine("CAPTURE_ROOT "+evidence);notice.Close();owner.Pet.Interact("petting");Complete(owner.Relationships.FlushAsync());Pause(500);Check(owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==81&&Notice()==null,"automatic native action adds no response or points");
        foreach(bool responseFirst in new[]{true,false}){
            string token="native-composition-"+responseFirst;string full=new string('W',280);var gain=new RelationshipFeedbackNotice{CompanionId=owner.RelationshipCompanionId,AwardedPoints=1,Milestones=new List<RelationshipMilestone>{new RelationshipMilestone{StageId="familiar",EarnedLocalDate="2026-10-20"}}};gain.EventIds.Add(token);
            void Feedback()=>typeof(DesktopController).GetMethod("ShowRelationshipFeedback",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(owner,new object[]{gain});
            if(responseFirst)owner.ShowRelationshipInteraction(gain.CompanionId,full,token);else Feedback();if(responseFirst)Feedback();else owner.ShowRelationshipInteraction(gain.CompanionId,full,token);Pause(450);var merged=Notice()!;
            Check(merged.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==full)&&merged.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==TextResources.Format("relationship.feedback.gain",1))&&merged.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==RelationshipContent.StageName("familiar"))&&merged.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==RelationshipCardData.FormatDate("2026-10-20")),"native callback orders preserve reply +1 stage/date: "+responseFirst);
            var response=merged.GetLogicalDescendants().OfType<TextBlock>().Single(t=>t.Name=="RelationshipInteraction");Check(Avalonia.Automation.AutomationProperties.GetName(response)==full&&((ScrollViewer)response.Parent!).Bounds.Height<=132.1,"native long response bounded with full accessible text");Capture(merged,"composition-"+responseFirst);merged.Close();Feedback();owner.ShowRelationshipInteraction(gain.CompanionId,full,token);Check(Notice()==null,"native manual dismissal prevents late gain/reply resurrection");
        }
        PopupChance(owner.Pet,.9);owner.Pet.UserInteract("petting");Complete(owner.Relationships.FlushAsync());Pause(500);Check(Notice()==null&&owner.RelationshipService.GetSnapshot(owner.RelationshipCompanionId).State.Score==81,"unselected native greeting creates no zero-gain popup and leaves scoring intact");PopupChance(owner.Pet,0);
        string state=Path.Combine(directory,"relationships","state.json");byte[] original=File.ReadAllBytes(state);using(var locked=new FileStream(state,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){owner.Pet.UserInteract("petting");Complete(owner.Relationships.FlushAsync());Pause(500);Check(Notice()==null&&owner.Relationships.PendingCount>0,"actual native save failure shows no old stage response");}Check(File.ReadAllBytes(state).SequenceEqual(original),"native failed write preserves previous state");Complete(owner.Relationships.RetryPendingAsync());Pause(500);Check(Notice()==null,"native retry does not replay old stage response");
        int suppression=owner.Relationships.FeedbackSuppressionVersion;using(new RelationshipStore(directory).Acquire()){owner.Pet.UserInteract("petting");owner.Settings.QuietMode=true;owner.Pet.ConfigureGreetings();owner.Settings.QuietMode=false;owner.Pet.ConfigureGreetings();}Complete(owner.Relationships.FlushAsync());Pause(500);Check(Notice()==null,"native DND off/on epoch drops pending response");Check(owner.Relationships.FeedbackSuppressionVersion>=suppression+2,"native quiet configuration cycle invalidates passive admission history");
        using(new RelationshipStore(directory).Acquire()){owner.Pet.UserInteract("petting");Pause(1200);}Complete(owner.Relationships.FlushAsync());Pause(500);Check(Notice()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==reply)==true,"periodic greeting probe does not discard an otherwise current slow saved response");Notice()?.Close();
        owner.Settings.GreetingEnabled=true;owner.Settings.AiGreetingEnabled=false;
        void Idle()=>typeof(PetWindow).GetMethod("Play",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(owner.Pet,new object[]{"idle",false});
        Task Greet()=>(Task)typeof(PetWindow).GetMethod("ShowGreetingAsync",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.Invoke(owner.Pet,null)!;
        Window? Bubble()=>(Window?)typeof(PetWindow).GetField("greetingBubble",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!.GetValue(owner.Pet);
        owner.Pet.ConfigureGreetings();Idle();owner.Pet.Hide();Complete(Greet());Check(Bubble()==null,"native hidden welcome is not shown or consumed");owner.Pet.Show();owner.Pet.ConfigureGreetings();Idle();Complete(Greet());Check(Bubble()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text=="S1 native welcome.")==true,"actual native normal welcome displays saved stage once after hidden attempt");owner.Pet.ConfigureGreetings();Idle();Complete(Greet());Check(Bubble()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text=="S1 native welcome.")!=true,"second native normal welcome returns to ordinary phrase");owner.Settings.GreetingEnabled=false;owner.Pet.ConfigureGreetings();
        var official=owner.Skins.Single(s=>s.OfficialCharacterId=="e-bao");Complete(owner.SelectSkinAsync(official,CompanionSelectionOrigin.PetMenu));Complete(owner.Relationships.FlushAsync());Pause(600);Notice()?.Close();owner.Pet.UserInteract("petting");
        Until(()=>Notice()?.GetLogicalDescendants().OfType<TextBlock>().Any(t=>t.Text==RelationshipContent.Interaction("first_meeting"))==true,
            "official response is visible before the evidence capture");
        var ordinary=Notice()!;
        Check(ordinary.IsVisible,"actual official native companion displays normal generic stage phrase");
        foreach(string theme in new[]{"light","dark"}){DesktopTheme.Apply(theme);Capture(ordinary,theme+"-normal-official-response");}
        return count;}finally{owner.Pet.Close();owner.Dispose();Complete(owner.ImageServicesShutdown);}
    }
    sealed class FixtureRuntime(string directory):DesktopRuntime{
        public override string DataDirectory=>directory;public override bool ShowTray=>false;
        public override void InitializeProtection()=>SecretProtection.Configure(new TestProtector());
        public override IReplySpeech CreateSpeech(ApiClient api)=>new TestSpeech();public override IAudioRecorder CreateRecorder()=>new TestRecorder();
        public override Task<bool> RequestMicrophoneAccessAsync()=>Task.FromResult(false);
        public override IPcmMicrophone CreateMicrophone()=>throw new InvalidOperationException("No fixture audio");public override ILiveAudioOutput CreateLiveOutput()=>throw new InvalidOperationException("No fixture audio");
    }
}

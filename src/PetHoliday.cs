using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Dafeiyu
{
    // Drawing and alpha testing share the very same decoded frame.
    internal sealed class HolidayVisualAssets
    {
        // The marker follows the decoded clip through the shared cache and expires with it.
        static readonly ConditionalWeakTable<MotionClip,object> correctedGazes=new ConditionalWeakTable<MotionClip,object>();
        static readonly object correctedGazeMarker=new object();
        readonly Func<OutfitClipDefinition,Stream> open;
        readonly bool shared;
        readonly HashSet<OutfitClipDefinition> sharedReads=new HashSet<OutfitClipDefinition>();
        readonly Dictionary<OutfitClipDefinition,MotionClip> clips=new Dictionary<OutfitClipDefinition,MotionClip>();
        readonly LinkedList<OutfitClipDefinition> recent=new LinkedList<OutfitClipDefinition>();
        OutfitClipDefinition gazeSource;MotionClip gaze;
        internal int DecodeCount {get;private set;}
        internal long RetainedPixelBytes {
            get {
                long bytes=0;
                foreach(var clip in clips.Values)bytes=checked(bytes+(long)clip.Count*clip.Width*clip.Height*5);
                if(gaze!=null)bytes=checked(bytes+(long)gaze.Count*gaze.Width*gaze.Height*5);
                return bytes;
            }
        }
        internal HolidayVisualAssets(Func<OutfitClipDefinition,Stream> source)
        {shared=source==null;open=source??(clip=>clip.OpenResource());}
        internal static int ResolveGazeSample(MotionClip clip,int sample,string officialCharacter)
        {
            object marker;
            return officialCharacter=="gugugaga" && sample==GugugagaGazeCompatibility.UpperLeft && correctedGazes.TryGetValue(clip,out marker)
                ?GugugagaGazeCompatibility.AdjacentUpperLeft:sample;
        }
        internal MotionClip Get(OutfitClipDefinition source)
        {
            if(source==null)throw new InvalidDataException(TextResources.Get("petHoliday.get.text"));
            if(shared){sharedReads.Add(source);var cached=WpfPreparedCompanion.Holiday(source);if(cached!=null)return cached;}
            MotionClip clip;if(source.FrameCount==16 && source.Columns==4 && source==gazeSource)return gaze;
            if(clips.TryGetValue(source,out clip)){recent.Remove(source);recent.AddLast(source);return clip;}
            using(var stream=open(source)) {
                if(stream==null)throw new InvalidDataException(TextResources.Get("petHoliday.get.text.alternativeA"));
                bool correctGaze=GugugagaGazeCompatibility.IsFaultyHalloweenSheet(stream,source);
                var image=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
                clip=new MotionClip(image,source.FrameCount,source.FrameCount/source.Fps,source.Loop,source.FrameWidth,source.FrameHeight,source.Columns);
                if(correctGaze)correctedGazes.Add(clip,correctedGazeMarker);
                DecodeCount++;
            }
            // WIC may recover invalid compressed PNG data as empty pixels rather
            // than throwing. A usable costume frame must still meet the same
            // visible-art/transparent-background contract as the original atlas.
            for(int frame=0;frame<clip.Count;frame++) {
                bool visible=false,transparent=false;
                for(int y=0;y<clip.Height && !(visible && transparent);y++)for(int x=0;x<clip.Width && !(visible && transparent);x++) {
                    byte alpha=clip.AlphaAt(frame,x,y);if(alpha>16)visible=true;if(alpha==0)transparent=true;
                }
                if(!visible || !transparent)throw new InvalidDataException(TextResources.Get("petHoliday.get.text.alternativeB"));
            }
            if(shared){WpfPreparedCompanion.Holiday(source,clip);return clip;}
            if(source.FrameCount==16 && source.Columns==4){gazeSource=source;gaze=clip;return clip;}
            if(clips.Count==3){clips.Remove(recent.First.Value);recent.RemoveFirst();}
            clips[source]=clip;recent.AddLast(source);return clip;
        }
        internal void Clear(){foreach(var source in sharedReads)WpfPreparedCompanion.RemoveHoliday(source);sharedReads.Clear();clips.Clear();recent.Clear();gaze=null;gazeSource=null;}
    }
    // Preserve the Image content contract used by existing UI/accessibility code.
    internal sealed class HolidayPetImage:Image
    {
        internal Action<DrawingContext> DrawClouds;
        internal Action FrameRendered;
        internal double SpriteOpacity=1;
        protected override void OnRender(DrawingContext context)
        {
            if(SpriteOpacity==1)base.OnRender(context);
            else if(SpriteOpacity>0)
            {
                context.PushOpacity(SpriteOpacity);
                base.OnRender(context);
                context.Pop();
            }
            if(DrawClouds!=null)DrawClouds(context);
            if(SpriteOpacity>0 && FrameRendered!=null)FrameRendered();
        }
    }
    public sealed partial class PetWindow
    {
        public HolidayController Holidays {get;private set;}
        HolidayVisualAssets holidayAssets;
        readonly HolidayPlayback holidayPlayback=new HolidayPlayback();
        readonly HolidayTransition holidayTransition=new HolidayTransition();
        readonly CompanionVisibilityMist visibilityMist=new CompanionVisibilityMist();
        readonly CompanionSwitchMist companionSwitchMist=new CompanionSwitchMist();
        OutfitDefinition holidayCommitted,holidayTarget;
        string holidaySourceKey,holidayFailedKey,holidayWarningShown;
        bool holidayRefreshing;
        internal Func<DateTime> HolidayLocalTime=()=>HolidayLocalClock.Now;
        internal bool HolidayPlaying {get{return holidayPlayback.Active;}}
        internal void InitializeHoliday(HolidayController controller=null,Func<OutfitClipDefinition,Stream> open=null)
        {
            if(Holidays!=null)Holidays.Changed-=HolidayChanged;
            holidayPlayback.Cancel();holidayTransition.FinishImmediately();holidayTransition.TakeCommit();
            holidayCommitted=holidayTarget=null;holidaySourceKey=holidayFailedKey=null;
            holidayAssets=new HolidayVisualAssets(open);
            Holidays=controller??new HolidayController(new HolidayCalendar(),Skin.PackageHolidayCatalog??(Skin.Bundle==null?new HolidayCatalog():Skin.Bundle.CreateHolidayCatalog()),new HolidayStateStore(Path.Combine(Store.DirectoryPath,"holiday-state.json")),delayStartupTransition:true);
            Holidays.Changed+=HolidayChanged;
            image.DrawClouds=DrawHolidayClouds;image.FrameRendered=HolidayFrameRendered;
            RefreshHoliday();if(!Skin.IsOfficial){var restore=RestoreLocalOutfitsAsync();}
        }
        // Explicit companion selection can interrupt completed-result feedback.
        // Holiday playback and background publication also wait for that animation.
        bool CompanionBusinessBusy
        {get{return DialogueBusy || DictationActive || LiveActive || HasActiveAgentJobs || questionController!=null&&questionController.Requests.Count!=0 || HasQueuedMessages || ConversationSessions.Any(s=>s.IsBusy || s.NeedsExecutionReconciliation);}}
        bool HolidayBusinessBusy
        {get{return CompanionBusinessBusy || watch.Elapsed.TotalSeconds<completionUntil;}}
        bool HolidayCanWaitForAnimation
        {get{return !closing && IsPetVisible && !Paused && !Settings.QuietMode && !Settings.ClickThrough && !sessionLocked && !IsUpdating && !GuideActive && (updates==null || !updates.HasRestartCountdown) && !DesktopInterop.ForegroundIsFullScreen(handle);}}
        bool HolidayAnimationIdle
        {get{return !visibilityMist.Active && !companionSwitchMist.Active && !dragging && !walking && !dropMotion.Active && !interaction.Active && Animation.State=="idle" && !HolidayBusinessBusy && !clickTimer.IsEnabled && (ContextMenu==null || !ContextMenu.IsOpen) && (trayMenu==null || !trayMenu.Visible) && (palette==null || !palette.IsVisible);}}
        bool HolidayCanAnimate {get{return HolidayCanWaitForAnimation && HolidayAnimationIdle;}}
        bool CanAnimateCompanionSwitch {get{return IsPetVisible && !Paused && !visibilityMist.Active && CanAnimateVisibilityMist
            && Settings.CompanionTransitionEffect!=CompanionTransitionMotion.Off;}}
        System.Threading.Tasks.Task CoverCompanionSwitchAsync(long request,string target,System.Threading.CancellationToken cancel)
        {
            if(!CanAnimateCompanionSwitch)return System.Threading.Tasks.Task.FromResult(false);
            CancelHolidayEffects();
            return companionSwitchMist.CoverAsync(request,target,cancel);
        }
        void FinishCompanionSwitchMist(long? request=null)
        {
            companionSwitchMist.Finish(request);
            image.InvalidateVisual();
        }
        internal void RefreshHoliday()
        {
            if(Holidays==null || holidayRefreshing)return;
            Animation.ClipOverride=ResolveHolidayActionClip;
            holidayRefreshing=true;
            try {
                bool canWait=HolidayCanWaitForAnimation;
                bool can=canWait && HolidayAnimationIdle;
                Holidays.Refresh(new HolidayContext{PersonaId=Skin.Id,CharacterId=Skin.OutfitCharacterId,StateKey=Skin.PickerKey,LocalTime=HolidayLocalTime(),MonotonicSeconds=watch.Elapsed.TotalSeconds,CanPlayEasterEgg=can && Animation.State=="idle" && !holidayTransition.Active && holidayFailedKey==null,CanAnimateTransition=can,CanWaitForStartupTransition=canWait,ResourceVersion=Skin.BuiltinCharacterId+":"+Skin.NativeSourceKey});
                if(!can || (holidayPlayback.Active && (holidayPlayback.Ticket==null || holidayPlayback.Ticket.Revision!=Holidays.Revision)))CancelHolidayPlayback();
                RefreshHolidayAppearance(can);
                if(!String.IsNullOrEmpty(Holidays.PersistenceWarning) && Holidays.PersistenceWarning!=holidayWarningShown){holidayWarningShown=Holidays.PersistenceWarning;Notice=TextResources.Format("petHoliday.refreshHoliday.noticeHolidaysPersistenceWarning",Holidays.PersistenceWarning);if(preferences!=null)preferences.ShowNotice(Notice);}
                if(can && !holidayPlayback.Active && !holidayTransition.Active) {
                    string notice=Holidays.TakeUnlockNotice();
                    if(!String.IsNullOrEmpty(notice))ShowHolidayNotice(notice);
                }
            }finally{holidayRefreshing=false;}
        }
        void HolidayChanged(object sender,EventArgs args)
        {if(!Dispatcher.CheckAccess()){Dispatcher.BeginInvoke(new Action(()=>HolidayChanged(sender,args)));return;}if(!holidayRefreshing){RefreshHoliday();UpdateFrame();}}
        static string HolidayKey(OutfitDefinition outfit)
        {return outfit==null?"":outfit.CharacterId+":"+outfit.OutfitId+":"+outfit.Version+":"+outfit.SourceKey;}
        void RefreshHolidayAppearance(bool animate)
        {
            var desired=Holidays.EffectiveOutfit;string desiredKey=HolidayKey(desired);
            if(holidaySourceKey!=Skin.PickerKey+":"+Skin.NativeSourceKey){holidayAssets.Clear();holidaySourceKey=Skin.PickerKey+":"+Skin.NativeSourceKey;holidayFailedKey=null;holidayCommitted=null;}
            if(HolidayKey(holidayTarget)!=desiredKey) {
                CancelHolidayPlayback();holidayTarget=desired;
                if(holidayFailedKey!=desiredKey)holidayFailedKey=null;
                if(animate && Holidays.TransitionRequested && holidayCommitted!=desired){holidayTransition.Start(desiredKey,Holidays.ManualTransitionRequested);}
                else {holidayTransition.FinishImmediately();holidayTransition.TakeCommit();CommitHolidayAppearance();}
                Holidays.AcknowledgeTransition();
            }
            if(!animate && holidayTransition.Active){holidayTransition.FinishImmediately();holidayTransition.TakeCommit();CommitHolidayAppearance();}
            if(!holidayTransition.Active && HolidayKey(holidayCommitted)!=desiredKey && holidayFailedKey!=desiredKey)CommitHolidayAppearance();
        }
        void CommitHolidayAppearance()
        {holidayCommitted=holidayTarget;
            interaction.ConfigureClips(Skin,originalInteraction,action=>ResolveHolidayClip(action,originalInteraction));
            Animation.ClipOverride=ResolveHolidayActionClip;Animation.RefreshClip();
            if(image!=null)image.InvalidateVisual();}
        void CancelHolidayPlayback()
        {if(Holidays!=null)Holidays.CancelHover();if(holidayPlayback.Active || holidayPlayback.Completed)holidayPlayback.Cancel();}
        void CancelHolidayEffects()
        {
            CancelHolidayPlayback();
            if(holidayTransition.Active){holidayTransition.FinishImmediately();holidayTransition.TakeCommit();holidayTarget=Holidays==null?null:Holidays.EffectiveOutfit;CommitHolidayAppearance();}
            if(image!=null)image.InvalidateVisual();
        }
        void RejectHolidayOutfit(OutfitDefinition outfit)
        {
            bool refreshing=holidayRefreshing;holidayRefreshing=true;
            try {
                // Retire every local owner before ReportUnavailable synchronously
                // notifies settings and greeting observers. Their context and the
                // already-published bitmap/hit frame must agree at that boundary.
                holidayFailedKey=outfit==null?null:HolidayKey(outfit);holidayCommitted=holidayTarget=null;
                interaction.ConfigureClips(Skin,originalInteraction,null);Animation.RefreshClip();
                holidayPlayback.Cancel();holidayTransition.FinishImmediately();holidayTransition.TakeCommit();
                if(Holidays!=null)Holidays.CancelHover();holidayAssets.Clear();
                UpdateFrame();
                if(Holidays!=null) {
                    Holidays.ReportUnavailable(outfit);Holidays.AcknowledgeTransition();
                    // An observer may have explicitly chosen a different valid
                    // outfit. Prepare that latest choice without a delayed cloud.
                    if(Holidays.EffectiveOutfit!=null){RefreshHolidayAppearance(false);UpdateFrame();}
                }
                Notice=TextResources.Get("petHoliday.rejectHolidayOutfit.notice");
            }finally{holidayRefreshing=refreshing;}
            if(image!=null)image.InvalidateVisual();
        }
        bool TryHolidayHover()
        {
            if(Holidays==null)return false;RefreshHoliday();
            var ticket=Holidays.TryBeginHover(random.NextDouble());if(ticket==null)return false;
            var outfit=Holidays.EffectiveOutfit;
            try {if((Skin.Snapshot!=null||Skin.Bundle!=null)&&!ReferenceEquals(WpfPreparedCompanion.ReadyHoliday(ticket.Clip,outfit.FindClip("idle","default")),ticket.Clip)){Holidays.CancelHover();return false;}holidayAssets.Get(ticket.Clip);holidayPlayback.Start(ticket);DismissGreeting();UpdateFrame();return holidayPlayback.Active;}
            catch(Exception error){if(!HolidayAssetError(error))throw;RejectHolidayOutfit(outfit);return false;}
        }
        void HolidayFrameRendered()
        {
            CompanionFirstFrameRendered();
            var observed=ObserveHolidayEncounter(IsPetVisible&&Opacity>0&&image.Source!=null,HolidayEncounterKind.VisibleBuddy);
            if(!holidayPlayback.Active || holidayPlayback.FirstFrameRendered || shownMotion==null)return;
            holidayPlayback.MarkFirstFrameRendered();Holidays.MarkHoverFirstFrame(holidayPlayback.Ticket);
        }
        bool AdvanceHoliday(double delta)
        {
            if(holidayTransition.Active){holidayTransition.Advance(delta);if(holidayTransition.TakeCommit())CommitHolidayAppearance();image.InvalidateVisual();}
            if(!holidayPlayback.Active)return false;
            holidayPlayback.Advance(delta);
            if(holidayPlayback.Completed){var ticket=holidayPlayback.Ticket;RefreshHoliday();holidayPlayback.Cancel();Holidays.CompleteHover(ticket);ConversationChanged();}
            UpdateFrame();return true;
        }
        static bool HolidayAssetError(Exception error)
        {return error is IOException || error is InvalidDataException || error is FileFormatException || error is UnauthorizedAccessException || error is InvalidOperationException || error is NotSupportedException || error is ArgumentException;}
        bool TryHolidayFrame()
        {
            var outfit=holidayCommitted;if(outfit==null && !holidayPlayback.Active)return false;
            if(outfit!=null && HolidayKey(outfit)==holidayFailedKey)return false;
            try {
                OutfitClipDefinition spec;int sample;bool egg=holidayPlayback.Active;
                if(egg){spec=holidayPlayback.Ticket.Clip;sample=holidayPlayback.Frame;}
                else {
                    string action=interaction.Active?interaction.Name:Animation.State;
                    bool gazeFrame=!interaction.Active && !Paused && !dragging && !walking && !hover.Active && Settings.FollowCursor && Animation.State=="idle" && handle!=IntPtr.Zero && watch.Elapsed.TotalSeconds-lastCursorMove<1.4;
                    if(gazeFrame){var bounds=DesktopInterop.Bounds(handle);var cursor=DesktopInterop.Cursor();int direction=PetMath.LookDirection(cursor.X-bounds.Left-bounds.Width*.5,cursor.Y-bounds.Top-bounds.Height*.4);if(direction>=0)gaze.Reset(direction);spec=outfit.Gaze;sample=gaze.Frame(1);}
                    else {
                        bool original=interaction.Active?originalInteraction:originalAction;
                        bool alternate=!original && outfit.FindClip(action,"alternate")!=null && (AdditionalInteractions.Has(Skin,action));
                        spec=outfit.FindClip(action,alternate?"alternate":"default");
                        if((Skin.Snapshot!=null||Skin.Bundle!=null))spec=WpfPreparedCompanion.ReadyHoliday(spec,outfit.FindClip("idle","default"));
                        if(spec==null)return false;var clip=holidayAssets.Get(spec);double elapsed=interaction.Active?interaction.Elapsed:Animation.Elapsed;
                        sample=clip.Sample(elapsed);
                    }
                }
                if((Skin.Snapshot!=null||Skin.Bundle!=null))spec=WpfPreparedCompanion.ReadyHoliday(spec,outfit.FindClip("idle","default"));
                if(spec==null)return false;var visual=holidayAssets.Get(spec);
                if(outfit!=null && spec==outfit.Gaze)sample=HolidayVisualAssets.ResolveGazeSample(visual,sample,Skin.BuiltinCharacterId);
                sample=Math.Max(0,Math.Min(visual.Count-1,sample));
                if(shownMotion==visual && shownSample==sample && shownWidth==Width && shownHeight==Height)return true;
                WpfPreparedCompanion.PinFrame(visual);shownMotion=visual;shownSample=sample;shownRow=interaction.Active?interaction.Row:Animation.Row;shownCol=sample;shownSupplemental=interaction.Active;
                shownMirrored=false;shownOffset=new Point(spec.OffsetX,spec.OffsetY);shownWidth=Width;shownHeight=Height;gazeActive=false;
                image.RenderTransform=spec.OffsetX==0 && spec.OffsetY==0?Transform.Identity:new TranslateTransform(spec.OffsetX*Width/480,spec.OffsetY*Height/520);
                image.Source=visual.Frame(sample);return true;
            }catch(Exception error) {
                if(!HolidayAssetError(error))throw;
                RejectHolidayOutfit(outfit??(Holidays==null?null:Holidays.EffectiveOutfit));return true;
            }
        }
        OutfitClipDefinition ResolveHolidayClip(string action,bool original)
        {
            var outfit=holidayCommitted;if(outfit==null || HolidayKey(outfit)==holidayFailedKey)return null;
            bool alternate=!original && AdditionalInteractions.Has(Skin,action) && outfit.FindClip(action,"alternate")!=null;
            return outfit.FindClip(action,alternate?"alternate":"default");
        }
        OutfitClipDefinition ResolveHolidayActionClip(string action){return ResolveHolidayClip(action,originalAction);}
        double HolidayActionDelta(string action,bool original,double delta)
        {
            var clip=ResolveHolidayClip(action,original);
            return clip==null?delta:Math.Min(delta,1/clip.Fps);
        }
        ImageSource HolidayPreview(string action,bool isInteraction)
        {
            var outfit=holidayCommitted;if(outfit==null || HolidayKey(outfit)==holidayFailedKey)return null;
            bool original=isInteraction && interaction.Name==action && originalInteraction;
            string variant=!original && AdditionalInteractions.Has(Skin,action) && outfit.FindClip(action,"alternate")!=null?"alternate":"default";
            try{var clip=holidayAssets.Get(outfit.FindClip(action,variant));return clip.Frame(clip.Count/2);}
            catch(Exception error){if(!HolidayAssetError(error))throw;RejectHolidayOutfit(outfit);return null;}
        }
        static readonly RadialGradientBrush holidayCloudBrush=CreateHolidayCloudBrush();
        static RadialGradientBrush CreateHolidayCloudBrush()
        {
            var brush=new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(255,246,248,255),0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(208,246,248,255),.28));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(76,246,248,255),.63));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(0,246,248,255),1));
            brush.Freeze();
            return brush;
        }
        void DrawHolidayClouds(DrawingContext context)
        {
            if(!visibilityMist.Active && !companionSwitchMist.Active && !holidayTransition.Active)return;
            double width=image.ActualWidth,height=image.ActualHeight;
            var clouds=visibilityMist.Active?visibilityMist.Clouds:companionSwitchMist.Active?companionSwitchMist.Clouds:holidayTransition.Clouds;
            foreach(var cloud in clouds) {
                context.PushOpacity(cloud.Opacity);
                context.DrawEllipse(holidayCloudBrush,null,new Point(cloud.X*width,cloud.Y*height),cloud.RadiusX*width,cloud.RadiusY*height);
                context.Pop();
            }
        }
        void ShowHolidayNotice(string line)
        {if(greeting==null)greeting=new GreetingBubbleWindow(this);greeting.ShowGreeting(line);}
        void DisposeHoliday()
        {CancelHolidayEffects();if(Holidays!=null){Holidays.RetrySave();Holidays.Changed-=HolidayChanged;}if(holidayAssets!=null)holidayAssets.Clear();}
        void HolidayTimeChanged(object sender,EventArgs args)
        {if(!closing)Dispatcher.BeginInvoke(new Action(delegate{if(!closing){CancelHolidayEffects();RefreshHoliday();UpdateFrame();}}));}
    }
}

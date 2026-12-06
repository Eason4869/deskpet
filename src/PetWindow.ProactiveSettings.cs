using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Dafeiyu
{
    public sealed partial class PetWindow
    {
        DateTime lastObservationTest=DateTime.MinValue;
        Point observationPreviewCenter;
        internal bool ObservationPaused { get { return observationPaused; } }
        internal bool ObservationBusy {get{return observationService!=null && observationService.IsBusy;}}
        internal ObservationReason? LastObservationReason {get{int value=Interlocked.CompareExchange(ref lastObservationReason,0,0);return value<0?(ObservationReason?)null:(ObservationReason)value;}}
        internal DateTime? LastAutomaticObservationUtc {get{return lastAutomaticObservationUtc==default(DateTime)?(DateTime?)null:lastAutomaticObservationUtc;}}
        internal ObservationAdmission ObservationAdmission(DesktopObservationContext context) { return observationPolicy.TryBegin(context,DateTime.UtcNow); }
        internal void SetObservationPaused(bool paused)
        {
            observationPaused=paused;InvalidateObservation(paused);
            if(paused && greetingObservation)CancelPendingGreeting(false);
        }
        async Task<bool> ObservationCountdownAsync()
        {
            long epoch=Interlocked.Read(ref observationEpoch);
            observationPreviewCenter=DesktopObservationPopup.ScreenCenter;
            var text=Ui.Text("",14,Ui.Blue);text.VerticalAlignment=VerticalAlignment.Center;text.HorizontalAlignment=HorizontalAlignment.Center;
            var notice=new DesktopObservationPopup(TextResources.Get("desktopObservation.settings.title"),text,420,156,observationPreviewCenter,true);
            try{
                notice.Show();for(int remaining=3;remaining>0;remaining--){text.Text=TextResources.Format("desktopObservation.preview.countdown",remaining);await Task.Delay(1000);if(!notice.IsVisible || closing || sessionLocked || DataMaintenance.IsMaintenanceActive || epoch!=Interlocked.Read(ref observationEpoch))return false;}
                return !closing && !sessionLocked && !DataMaintenance.IsMaintenanceActive && !Settings.QuietMode && !DesktopInterop.ForegroundIsFullScreen(handle);
            }finally{notice.Close();}
        }
        internal async Task<DesktopObservationFrame> CaptureLocalObservationAsync()
        {
            if(closing || sessionLocked || DataMaintenance.IsMaintenanceActive || !GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),true))return null;
            long epoch=Interlocked.Read(ref observationEpoch);IDisposable activity;if(!DataMaintenance.TryEnterActivity(out activity))return null;
            try{
                if(observationCapture==null)observationCapture=ObservationCaptureFactory();
                var snapshot=ObservationSettingsSnapshot();var options=new DesktopCaptureOptions(snapshot.DesktopObservationExcludedApps,snapshot.DesktopObservationCaptureScope);
                var status=observationCapture.GetStatus(options);
                if(status==DesktopCaptureStatus.NoEligibleForeground && options.Scope==DesktopObservationCaptureScope.Application)return CaptureOwnObservationPreview(options);
                if(status!=DesktopCaptureStatus.Ready)return null;
                var frame=await observationCapture.CaptureForegroundAsync(options,CancellationToken.None);
                try{
                    if(frame==null || frame.Target==null || options.IsExcluded(frame.Target.ApplicationId) || sessionLocked || closing || epoch!=Interlocked.Read(ref observationEpoch) || !observationCapture.IsCurrent(frame))return null;
                    var result=frame;frame=null;return result;
                }finally{if(frame!=null)frame.Dispose();}
            }finally{activity.Dispose();}
        }
        internal async Task PreviewObservationAsync()
        {
            if(closing || sessionLocked || DataMaintenance.IsMaintenanceActive)return;
            if(!await ObservationCountdownAsync())return;
            try{
                using(var frame=await CaptureLocalObservationAsync())
                {
                    if(frame==null){if(!closing && !sessionLocked)ShowObservationMessage(TextResources.Get("desktopObservation.preview.empty"),TextResources.Get("desktopObservation.settings.title"));return;}
                    var bitmap=new BitmapImage();using(var stream=new MemoryStream(frame.EncodedPng,false)){bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();}
                    var image=new Image{Source=bitmap,Stretch=System.Windows.Media.Stretch.Uniform};var preview=new DesktopObservationPopup(TextResources.Get("desktopObservation.previewLocal"),image,840,640,observationPreviewCenter,false);observationPreviews.Add(preview);preview.Closed+=delegate{image.Source=null;observationPreviews.Remove(preview);};preview.Show();
                }
            }catch(Exception){if(!closing && !sessionLocked)ShowObservationMessage(TextResources.Get("desktopObservation.preview.empty"),TextResources.Get("desktopObservation.settings.title"));}
        }
        internal bool TryBeginManualObservation(DateTime now){if(now-lastObservationTest<TimeSpan.FromSeconds(10))return false;lastObservationTest=now;return true;}
        bool ObservationGreetingPreviewActive {get{return greetingRequest!=null && greetingPreview && greetingObservation;}}
        bool ObservationGreetingPreviewOwnsMotion
        {
            get { return ObservationGreetingPreviewActive || (greetingPreview && greetingObservation && greeting!=null && greeting.IsVisible); }
        }
        bool ObservationGreetingPreviewAllowed()
        {
            return Settings.DesktopObservationEnabled && !observationPaused && !LiveActive &&
                !DataMaintenance.IsMaintenanceActive && GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),true);
        }
        internal async Task<ObservationReason?> PreviewObservationGreetingAsync(Window settingsHost=null)
        {
            if(!Settings.DesktopObservationEnabled)return ObservationReason.Disabled;
            if(greetingRequest!=null || Volatile.Read(ref manualObservationCancel)!=null || ObservationBusy)return ObservationReason.Busy;
            if(!ObservationGreetingPreviewAllowed())return ObservationReason.Ineligible;
            var snapshot=ObservationSettingsSnapshot();
            var skin=Skin;
            var context=new DesktopObservationContext(snapshot,skin.Id,skin.Name,null,null,DateTime.Now,true,true,()=>true,DesktopObservationMode.GreetingPreview);
            var admission=ObservationAdmission(context);
            if(!admission.Allowed)return admission.Reason;

            var cancellation=new CancellationTokenSource();
            if(Interlocked.CompareExchange(ref manualObservationCancel,cancellation,null)!=null){cancellation.Dispose();return ObservationReason.Busy;}
            greetingRequest=cancellation;greetingPreview=true;greetingObservation=true;
            long epoch=Interlocked.Read(ref observationEpoch);
            settingsHost=settingsHost??(preferences==null?null:preferences.HostWindow);
            bool yieldForeground=settingsHost!=null && settingsHost.IsVisible && settingsHost.WindowState!=WindowState.Minimized;
            bool settingsClosed=false;
            EventHandler onSettingsClosed=delegate {settingsClosed=true;cancellation.Cancel();};
            DependencyPropertyChangedEventHandler onSettingsVisibility=delegate(object sender,DependencyPropertyChangedEventArgs args)
            {if((bool)args.NewValue)cancellation.Cancel();};
            try {
                if(yieldForeground) {
                    // Let Windows choose the new foreground. The normal capture path verifies it.
                    settingsHost.Closed+=onSettingsClosed;settingsHost.IsVisibleChanged+=onSettingsVisibility;
                    settingsHost.Hide();
                    await Dispatcher.Yield(DispatcherPriority.Background);
                }
                if(cancellation.IsCancellationRequested)return ObservationReason.Cancelled;
                if(!ReferenceEquals(skin,Skin) || !ObservationGreetingPreviewAllowed())return ObservationReason.Ineligible;
                var decision=await GenerateObservationAsync(snapshot,skin.Id,skin.Name,null,null,cancellation.Token,DesktopObservationMode.GreetingPreview,epoch);
                if(decision==null)return cancellation.IsCancellationRequested?ObservationReason.Cancelled:ObservationReason.Stale;
                try {
                    if(cancellation.IsCancellationRequested || epoch!=Interlocked.Read(ref observationEpoch) ||
                        !ReferenceEquals(skin,Skin))return ObservationReason.Stale;
                    if(!ObservationGreetingPreviewAllowed())return ObservationReason.Ineligible;
                    if(decision.Kind!=ProactiveDecisionKind.Speak)return decision.Reason;
                    if(!ObservationGreetingCurrent(decision))return ObservationReason.Stale;
                    if(!ShowGreetingBubble(decision.Message,null))return ObservationReason.Ineligible;
                    PlayAction("waving",1.2);
                    return null;
                } finally {ReleaseObservationTarget(decision);decision.Dispose();}
            } catch(OperationCanceledException) {return ObservationReason.Cancelled;}
            finally {
                if(ReferenceEquals(greetingRequest,cancellation))greetingRequest=null;
                Interlocked.CompareExchange(ref manualObservationCancel,null,cancellation);cancellation.Dispose();
                if(yieldForeground) {
                    settingsHost.Closed-=onSettingsClosed;settingsHost.IsVisibleChanged-=onSettingsVisibility;
                    if(!closing && !settingsClosed && !settingsHost.IsVisible && !Dispatcher.HasShutdownStarted) {
                        bool showActivated=settingsHost.ShowActivated;
                        try {settingsHost.ShowActivated=false;settingsHost.Show();}
                        finally {settingsHost.ShowActivated=showActivated;}
                    }
                }
            }
        }
        internal async Task TestObservationAsync()
        {
            if(!TryBeginManualObservation(DateTime.UtcNow))return;
            var snapshot=ObservationSettingsSnapshot();var summary=DesktopObservationUiText.ReceivingSummary(snapshot);
            if(observationPaused){ShowObservationMessage(TextResources.Get("desktopObservation.paused"),TextResources.Get("desktopObservation.test.action"));return;}
            var context=new DesktopObservationContext(snapshot,Skin.Id,Skin.Name,null,null,DateTime.Now,true,true,()=>true,DesktopObservationMode.ManualTest);var admission=observationPolicy.TryBegin(context,DateTime.UtcNow);
            if(!admission.Allowed || summary.Length==0){ShowObservationMessage(DesktopObservationUiText.ReasonText(admission.Reason),TextResources.Get("desktopObservation.test.action"));return;}
            string confirmed=DesktopObservationConsent.Destination(snapshot);
            if(new DesktopObservationConsentWindow(snapshot,true){Owner=preferences==null?this:preferences.HostWindow}.ShowDialog()!=true)return;
            if(!await ObservationCountdownAsync())return;
            snapshot=ObservationSettingsSnapshot();if(!DesktopObservationConsent.IsConfirmed(snapshot) || DesktopObservationConsent.Destination(snapshot)!=confirmed || !GreetingAllowed(DesktopInterop.ForegroundIsFullScreen(handle),true))return;
            long epoch=Interlocked.Read(ref observationEpoch);var cancellation=new CancellationTokenSource();if(Interlocked.CompareExchange(ref manualObservationCancel,cancellation,null)!=null){cancellation.Dispose();return;}
            try{
                if(epoch!=Interlocked.Read(ref observationEpoch))return;
                using(var decision=await GenerateObservationAsync(snapshot,Skin.Id,Skin.Name,null,null,cancellation.Token,DesktopObservationMode.ManualTest))
                {
                    if(decision==null || cancellation.IsCancellationRequested || epoch!=Interlocked.Read(ref observationEpoch))return;
                    string result=decision.Kind==ProactiveDecisionKind.Speak?decision.Message:DesktopObservationUiText.ReasonText(decision.Reason);
                    decision.Dispose();ShowObservationMessage(result,TextResources.Get("desktopObservation.test.action"));
                }
            }catch(OperationCanceledException){}finally{Interlocked.CompareExchange(ref manualObservationCancel,null,cancellation);cancellation.Dispose();}
        }
    }
}

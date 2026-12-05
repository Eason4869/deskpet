using System.Runtime.CompilerServices;
using Dafeiyu;

[assembly: InternalsVisibleTo("DeskPet.Desktop.Tests")]

namespace DeskPet.Desktop;

// Avalonia regression hosts inject isolated services and never open WPF user data.
internal abstract class DesktopRuntime
{
    public abstract string DataDirectory { get; }
    public virtual bool ShowTray => true;
    public abstract void InitializeProtection();
    public abstract IReplySpeech CreateSpeech(ApiClient api);
    public abstract IAudioRecorder CreateRecorder();
    public abstract IPcmMicrophone CreateMicrophone();
    public abstract ILiveAudioOutput CreateLiveOutput();
    public virtual Task<bool> RequestMicrophoneAccessAsync() => Task.FromResult(false);
    public virtual IDesktopObservationCapture CreateDesktopObservationCapture() => new UnsupportedCapture();
    public virtual Task<bool> RequestScreenCaptureAccessAsync() => Task.FromResult(false);
    public virtual TimeSpan ObservationIdleTime => TimeSpan.MaxValue;
    public virtual bool ObservationFullscreen => false;
    public virtual ulong? SystemPowerGeneration => null;
    private sealed class UnsupportedCapture : IDesktopObservationCapture
    {
        public DesktopCaptureStatus GetStatus(DesktopCaptureOptions options = null!) => DesktopCaptureStatus.UnsupportedPlatform;
        public Task<DesktopObservationFrame> CaptureForegroundAsync(DesktopCaptureOptions options, CancellationToken cancel) =>
            Task.FromResult<DesktopObservationFrame>(null!);
        public bool IsCurrent(DesktopObservationFrame frame) => false;
    }
}

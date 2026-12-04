using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal sealed class CopilotRuntimeProgressView : StackPanel
{
    internal CopilotRuntimeProgressView()
    {
        Name = "CopilotRuntimeDownloadStatus";
        IsVisible = false;
        Spacing = 3;
        Children.Add(SettingsVisual.Text(() => AuthorizationCopilot.RuntimeDownloadStatus, 12, true));
        var indicator = new ProgressBar
        {
            Name = "CopilotRuntimeDownloadProgress", IsIndeterminate = true, Height = 6, Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left, Background = DesktopTheme.Brush("#DCE5F4", "#52637C"),
            Foreground = SettingsVisual.Accent, IsHitTestVisible = false
        };
        LocalizedUi.Automation(indicator, () => AuthorizationCopilot.RuntimeDownloadStatus);
        Children.Add(indicator);
        AttachedToVisualTree += (_, _) =>
        {
            AuthorizationCopilot.RuntimeDownloadChanged += Refresh;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) => AuthorizationCopilot.RuntimeDownloadChanged -= Refresh;
    }

    private void Refresh()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Refresh); return; }
        IsVisible = AuthorizationCopilot.IsDownloadingRuntime;
    }
}

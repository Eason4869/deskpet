using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Dafeiyu;

namespace DeskPet.Desktop;

internal static class AvaloniaModalAttention
{
    internal static IDisposable Install(IClassicDesktopStyleApplicationLifetime desktop)
    {
        return new Win32ModalAttention(blocked => Dispatcher.UIThread.Post(() =>
        {
            var active = Win32ModalAttention.FindActiveBlocker(blocked);
            if (active == IntPtr.Zero) return;
            var dialog = desktop.Windows.FirstOrDefault(window =>
                window.IsVisible && window.IsDialog && window.TryGetPlatformHandle()?.Handle == active);
            if (dialog == null) return;
            for (var owner = dialog.Owner as Window; owner != null; owner = owner.Owner as Window)
            {
                if (owner.TryGetPlatformHandle()?.Handle != blocked) continue;
                Pulse(dialog.Content as Control);
                return;
            }
        }, DispatcherPriority.Input));
    }

    private static void Pulse(Control? target)
    {
        if (target == null) return;
        var layer = AdornerLayer.GetAdornerLayer(target);
        if (layer == null || layer.Children.Any(child => child is AttentionOutline &&
            ReferenceEquals(AdornerLayer.GetAdornedElement(child), target))) return;
        var outline = new AttentionOutline(target);
        AdornerLayer.SetAdornedElement(outline, target);
        layer.Children.Add(outline);
        DispatcherTimer.RunOnce(() => layer.Children.Remove(outline), TimeSpan.FromMilliseconds(400));
    }

    private sealed class AttentionOutline : Border
    {
        internal AttentionOutline(Control target)
        {
            IsHitTestVisible = false;
            Margin = new Thickness(2);
            BorderThickness = new Thickness(2);
            BorderBrush = new SolidColorBrush(Color.FromArgb(188, 82, 138, 230));
            if (target is Border frame)
            {
                double radius = Math.Max(0, frame.CornerRadius.TopLeft - 2);
                CornerRadius = new CornerRadius(radius);
            }
        }
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Windows.Interop;

namespace Dafeiyu
{
#if PORTABLE
    internal static class ComputerUseOperationOverlay
    {
        internal static IDisposable Enter(IntPtr target,Func<byte[]> capture=null){return EmptyScope.Instance;}
        sealed class EmptyScope:IDisposable{internal static readonly EmptyScope Instance=new EmptyScope();public void Dispose(){}}
    }
#else
    internal static class ComputerUseOperationOverlay
    {
        internal static IDisposable Enter(IntPtr target,Func<byte[]> capture=null)
        {
            if(target==IntPtr.Zero||Application.Current==null)return EmptyScope.Instance;
            try
            {
                OverlayWindow window=null;
                Application.Current.Dispatcher.Invoke(new Action(delegate{window=OverlayWindow.Show(target,capture);}));
                return window==null?(IDisposable)EmptyScope.Instance:new Scope(window);
            }
            catch{ return EmptyScope.Instance; }
        }

        sealed class EmptyScope:IDisposable{internal static readonly EmptyScope Instance=new EmptyScope();public void Dispose(){}}
        sealed class Scope:IDisposable
        {
            readonly OverlayWindow window;
            internal Scope(OverlayWindow value){window=value;}
            public void Dispose(){if(window!=null)window.CloseSoon();}
        }

        sealed class OverlayWindow:Window
        {
            readonly IntPtr target;
            readonly DispatcherTimer timer;
            readonly Func<byte[]> capture;
            bool closing;
            OverlayWindow(IntPtr handle,Func<byte[]> previewCapture)
            {
                target=handle;capture=previewCapture;Title="DeskPet Computer Use";WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
                ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;Topmost=true;Focusable=false;IsHitTestVisible=false;
                var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1),SpreadMethod=GradientSpreadMethod.Reflect};
                brush.GradientStops.Add(new GradientStop(Color.FromRgb(55,168,255),0));
                brush.GradientStops.Add(new GradientStop(Color.FromRgb(79,125,255),0.35));
                brush.GradientStops.Add(new GradientStop(Color.FromRgb(138,199,255),0.7));
                brush.GradientStops.Add(new GradientStop(Color.FromRgb(79,125,255),1));
                var shift=new TranslateTransform(-0.55,0);brush.RelativeTransform=shift;
                Content=new Border{BorderBrush=brush,BorderThickness=new Thickness(6),CornerRadius=new CornerRadius(9),Background=Brushes.Transparent,IsHitTestVisible=false};
                var animation=new DoubleAnimation(-0.65,0.65,TimeSpan.FromMilliseconds(1100)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever};
                shift.BeginAnimation(TranslateTransform.XProperty,animation);
                timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
                timer.Tick+=delegate{UpdateBounds();CapturePreview();};
                SourceInitialized+=delegate
                {
                    var hwnd=new WindowInteropHelper(this).Handle;
                    int style=GetWindowLong(hwnd,GWL_EXSTYLE);
                    SetWindowLong(hwnd,GWL_EXSTYLE,style|WS_EX_TRANSPARENT|WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW);
                    UpdateBounds();timer.Start();
                };
            }

            internal static OverlayWindow Show(IntPtr target,Func<byte[]> previewCapture)
            {
                var window=new OverlayWindow(target,previewCapture);window.Show();return window;
            }

            internal void CloseSoon()
            {
                if(closing)return;closing=true;
                try{Dispatcher.BeginInvoke(new Action(delegate{timer.Stop();Close();ComputerUsePreview.ScheduleAutoClose();}));}catch{}
            }

            void CapturePreview()
        {
            if(capture==null||closing)return;
            try
            {
                var bytes=capture();
                if(bytes!=null)ComputerUsePreview.Publish(AgentImageInspection.Parse("target-window.png",bytes,""));
            }
            catch{}
        }

        void UpdateBounds()
            {
                NativeRect rect;
                if(closing||!GetWindowRect(target,out rect)||rect.Right<=rect.Left||rect.Bottom<=rect.Top){Visibility=Visibility.Collapsed;return;}
                double scale=1;
                try{var source=PresentationSource.FromVisual(this);if(source!=null&&source.CompositionTarget!=null)scale=source.CompositionTarget.TransformToDevice.M11;}catch{}
                if(scale<=0)scale=1;
                Left=rect.Left/scale;Top=rect.Top/scale;Width=Math.Max(1,(rect.Right-rect.Left)/scale);Height=Math.Max(1,(rect.Bottom-rect.Top)/scale);
                Visibility=Visibility.Visible;
            }

            [StructLayout(LayoutKind.Sequential)] struct NativeRect{internal int Left,Top,Right,Bottom;}
            const int GWL_EXSTYLE=-20;
            const int WS_EX_TRANSPARENT=0x20;
            const int WS_EX_TOOLWINDOW=0x80;
            const int WS_EX_NOACTIVATE=0x08000000;
            [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
            [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
        }
    }
#endif
}

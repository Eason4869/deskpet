using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Windows.Interop;

namespace Dafeiyu
{
#if PORTABLE
    internal static class ComputerUseOperationOverlay
    {
        internal static IDisposable Enter(IntPtr target,Func<byte[]> capture=null){return EmptyScope.Instance;}
        internal static void Finish(){}
        sealed class EmptyScope:IDisposable{internal static readonly EmptyScope Instance=new EmptyScope();public void Dispose(){}}
    }
#else
    internal static class ComputerUseOperationOverlay
    {
        static readonly object sync=new object();
        static OverlayWindow active;
        static bool stopped;
        internal static bool Stopped {get{lock(sync)return stopped;}}

        internal static IDisposable Enter(IntPtr target,Func<byte[]> capture=null)
        {
            if(target==IntPtr.Zero||Application.Current==null)return EmptyScope.Instance;
            lock(sync){if(stopped)return EmptyScope.Instance;}
            try
            {
                Application.Current.Dispatcher.Invoke(new Action(delegate
                {
                    lock(sync)
                    {
                        if(stopped)return;
                        if(active==null)active=OverlayWindow.Show(target,capture);
                        else active.SetTarget(target,capture);
                    }
                }));
            }
            catch{}
            return EmptyScope.Instance;
        }

        internal static void Finish()
        {
            OverlayWindow window;
            lock(sync){stopped=false;window=active;active=null;}
            if(window!=null)window.CloseSoon();
            ComputerUsePreview.ScheduleAutoClose();
        }

        static void RequestStop()
        {
            OverlayWindow window;
            lock(sync){if(stopped)return;stopped=true;window=active;active=null;}
            if(window!=null)window.CloseSoon();
            ComputerUsePreview.Clear();
        }

        static void Closed(OverlayWindow window)
        {lock(sync){if(ReferenceEquals(active,window))active=null;}}

        sealed class EmptyScope:IDisposable{internal static readonly EmptyScope Instance=new EmptyScope();public void Dispose(){}}

        sealed class OverlayWindow:Window
        {
            IntPtr target;
            Func<byte[]> capture;
            readonly DispatcherTimer timer;
            bool closing,escapeDown;

            OverlayWindow(IntPtr handle,Func<byte[]> previewCapture)
            {
                target=handle;capture=previewCapture;Title="DeskPet Computer Use";WindowStyle=WindowStyle.None;AllowsTransparency=true;Background=Brushes.Transparent;
                ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;ShowActivated=false;Topmost=false;Focusable=false;IsHitTestVisible=false;
                var brush=new LinearGradientBrush{StartPoint=new Point(0,0),EndPoint=new Point(1,1),SpreadMethod=GradientSpreadMethod.Reflect};
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(255,55,168,255),0));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(255,95,128,255),0.28));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(220,145,218,255),0.52));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(255,65,112,255),0.78));
                brush.GradientStops.Add(new GradientStop(Color.FromArgb(255,55,168,255),1));
                var shift=new TranslateTransform(-0.65,0);brush.RelativeTransform=shift;
                var surface=new Grid{IsHitTestVisible=false};
                var glow=new Border{BorderBrush=brush,BorderThickness=new Thickness(12),CornerRadius=new CornerRadius(14),Opacity=.16,Effect=new BlurEffect{Radius=3}};
                var edge=new Border{BorderBrush=brush,BorderThickness=new Thickness(6),CornerRadius=new CornerRadius(11),Opacity=.98};
                surface.Children.Add(glow);surface.Children.Add(edge);Content=surface;
                var animation=new DoubleAnimation(-0.65,0.65,TimeSpan.FromMilliseconds(2200)){AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
                shift.BeginAnimation(TranslateTransform.XProperty,animation);
                timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
                timer.Tick+=delegate
                {
                    if((GetAsyncKeyState(27)&0x8000)!=0){if(!escapeDown){escapeDown=true;RequestStop();}}
                    else escapeDown=false;
                    if(closing)return;
                    UpdateBounds();CapturePreview();
                };
                SourceInitialized+=delegate
                {
                    var hwnd=new WindowInteropHelper(this).Handle;
                    int style=GetWindowLong(hwnd,GWL_EXSTYLE);
                    SetWindowLong(hwnd,GWL_EXSTYLE,style|WS_EX_TRANSPARENT|WS_EX_NOACTIVATE|WS_EX_TOOLWINDOW);
                    UpdateBounds();timer.Start();
                };
                Closed+=delegate{timer.Stop();ComputerUseOperationOverlay.Closed(this);};
            }

            internal static OverlayWindow Show(IntPtr handle,Func<byte[]> previewCapture)
            {var window=new OverlayWindow(handle,previewCapture);window.Show();return window;}

            internal void SetTarget(IntPtr handle,Func<byte[]> previewCapture)
            {target=handle;capture=previewCapture;UpdateBounds();}

            internal void CloseSoon()
            {
                if(closing)return;closing=true;
                try{Dispatcher.BeginInvoke(new Action(delegate{timer.Stop();Close();}));}catch{}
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
                var hwnd=new WindowInteropHelper(this).Handle;
                SetWindowPos(hwnd,target,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE|SWP_SHOWWINDOW);
            }

            [StructLayout(LayoutKind.Sequential)] struct NativeRect{internal int Left,Top,Right,Bottom;}
            const int GWL_EXSTYLE=-20;
            const int WS_EX_TRANSPARENT=0x20;
            const int WS_EX_TOOLWINDOW=0x80;
            const int WS_EX_NOACTIVATE=0x08000000;
            const uint SWP_NOSIZE=0x0001;
            const uint SWP_NOMOVE=0x0002;
            const uint SWP_NOACTIVATE=0x0010;
            const uint SWP_SHOWWINDOW=0x0040;
            [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window,out NativeRect rect);
            [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr insertAfter,int x,int y,int width,int height,uint flags);
            [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window,int index);
            [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window,int index,int value);
            [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
        }
    }
#endif
}

using System;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace Dafeiyu
{
    internal static class WpfModalAttention
    {
        internal static IDisposable Install()
        {
            var dispatcher=Dispatcher.CurrentDispatcher;
            return new Win32ModalAttention(blocked=>
            {
                if(!ComponentDispatcher.IsThreadModal||dispatcher.HasShutdownStarted)return;
                dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>
                {
                    if(!ComponentDispatcher.IsThreadModal)return;
                    var active=Win32ModalAttention.FindActiveBlocker(blocked);
                    if(active==IntPtr.Zero)return;
                    var window=Application.Current.Windows.OfType<Window>().FirstOrDefault(candidate=>
                        candidate.IsVisible&&new WindowInteropHelper(candidate).Handle==active);
                    if(window!=null)AttentionOutline.Pulse(window.Content as FrameworkElement);
                }));
            });
        }

        sealed class AttentionOutline : Adorner
        {
            static readonly Pen Stroke=CreateStroke();

            AttentionOutline(FrameworkElement target):base(target){IsHitTestVisible=false;}

            internal static void Pulse(FrameworkElement target)
            {
                if(target==null)return;
                var layer=AdornerLayer.GetAdornerLayer(target);
                if(layer==null||(layer.GetAdorners(target)??new Adorner[0]).Any(item=>item is AttentionOutline))return;
                var outline=new AttentionOutline(target);
                layer.Add(outline);
                var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(400)};
                timer.Tick+=delegate{timer.Stop();layer.Remove(outline);};
                timer.Start();
            }

            static Pen CreateStroke()
            {
                var pen=new Pen(new SolidColorBrush(Color.FromArgb(188,82,138,230)),2);
                pen.Freeze();
                return pen;
            }

            protected override void OnRender(DrawingContext drawing)
            {
                if(RenderSize.Width<=4||RenderSize.Height<=4)return;
                var frame=AdornedElement as System.Windows.Controls.Border;
                double radius=frame==null?0:Math.Max(0,frame.CornerRadius.TopLeft-2);
                var bounds=new Rect(2,2,RenderSize.Width-4,RenderSize.Height-4);
                drawing.DrawRoundedRectangle(null,Stroke,bounds,radius,radius);
            }
        }
    }
}

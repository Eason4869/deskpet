using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Dafeiyu.Tests
{
    public static class ModalAttentionTests
    {
        const int SetCursorMessage=0x0020, LeftButtonDown=0x0201, MouseMove=0x0200;

        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr wParam,IntPtr lParam);

        [DllImport("user32.dll")]
        static extern bool IsWindowEnabled(IntPtr hwnd);

        static IntPtr Handle(Window window){return new WindowInteropHelper(window).Handle;}
        static void Check(bool value,string message){if(!value)throw new Exception(message);}
        static void Signal(Window owner,int mouseMessage,int hit)
        {
            var handle=Handle(owner);
            SendMessage(handle,SetCursorMessage,handle,new IntPtr((mouseMessage<<16)|(hit&0xffff)));
        }
        static bool HasOutline(Window window)
        {
            var content=(FrameworkElement)window.Content;
            var layer=AdornerLayer.GetAdornerLayer(content);
            return layer!=null&&(layer.GetAdorners(content)??new Adorner[0])
                .Any(item=>item.GetType().Name=="AttentionOutline");
        }
        static void Pump()
        {
            var frame=new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>frame.Continue=false));
            Dispatcher.PushFrame(frame);
        }
        static void InDialog(Window dialog,Action action)
        {
            Exception error=null;
            dialog.Loaded+=delegate
            {
                dialog.Dispatcher.BeginInvoke(new Action(()=>
                {
                    try { action(); }
                    catch(Exception failure){error=failure;}
                    finally {dialog.Close();}
                }));
            };
            dialog.ShowDialog();
            if(error!=null)throw new Exception("modal fixture failed",error);
        }
        static Window NewWindow(string title,Window owner=null)
        {
            return new Window{Title=title,Owner=owner,Width=330,Height=190,ShowInTaskbar=false,
                Content=new Border{Child=new TextBlock{Text=title}}};
        }
        [STAThread]
        public static int Main()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var owner=NewWindow("Owner");
            try
            {
                using(WpfModalAttention.Install())
                {
                    owner.Show();
                    Signal(owner,LeftButtonDown,-2);
                    Pump();
                    Check(!HasOutline(owner),"ordinary windows do not pulse outside modal state");
                    var outer=NewWindow("Outer dialog",owner);
                    InDialog(outer,()=>
                    {
                        Check(!IsWindowEnabled(Handle(owner)),"framework owner is still disabled");
                        Signal(owner,MouseMove,-2);
                        Signal(owner,LeftButtonDown,1);
                        Pump();
                        Check(!HasOutline(outer),"movement and ordinary cursor messages are ignored");

                        var inner=NewWindow("Nested dialog",outer);
                        InDialog(inner,()=>
                        {
                            Signal(owner,LeftButtonDown,-2);
                            Pump();
                            Check(HasOutline(inner)&&!HasOutline(outer)&&!HasOutline(owner),
                                "only the actual nested blocker receives an outline");
                            Signal(outer,LeftButtonDown,-2);
                            Pump();
                            Check(HasOutline(inner)&&!HasOutline(outer),"repeating the blocked press does not move the cue");
                            Check(!IsWindowEnabled(Handle(owner))&&!IsWindowEnabled(Handle(outer)),
                                "the visual cue preserves native disabled-window semantics");
                        });
                        Signal(owner,LeftButtonDown,-2);
                        Pump();
                        Check(HasOutline(outer)&&!HasOutline(owner),"closing the nested dialog restores feedback to its parent");
                    });
                    Check(IsWindowEnabled(Handle(owner)),"closing the final dialog re-enables the owner");
                }
                Console.WriteLine("PASS blocked Win32 input highlights only the current DeskPet dialog");
                return 0;
            }
            catch(Exception error){Console.Error.WriteLine(error);return 1;}
            finally {owner.Close();app.Shutdown();}
        }
    }
}

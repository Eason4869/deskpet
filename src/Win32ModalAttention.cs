using System;
using System.Runtime.InteropServices;

namespace Dafeiyu
{
    // Observe the UI thread's existing blocked-click message. DefWindowProc still
    // owns the system sound, focus, and disposition of the original input.
    internal sealed class Win32ModalAttention : IDisposable
    {
        const int CallWindowProcedureHook=4, SetCursorMessage=0x0020, HitError=-2;
        const uint RootAncestor=2;

        readonly uint thread;
        readonly HookProcedure procedure;
        readonly Action<IntPtr> blockedClick;
        IntPtr hook;

        internal Win32ModalAttention(Action<IntPtr> blockedClick)
        {
            this.blockedClick=blockedClick;
            thread=GetCurrentThreadId();
            procedure=ObserveMessage;
            hook=SetWindowsHookEx(CallWindowProcedureHook,procedure,IntPtr.Zero,thread);
        }

        internal static IntPtr FindActiveBlocker(IntPtr blocked)
        {
            if(!IsWindowVisible(blocked)||IsWindowEnabled(blocked))return IntPtr.Zero;
            var active=GetActiveWindow();
            return active!=IntPtr.Zero&&active!=blocked&&IsWindowVisible(active)&&IsWindowEnabled(active)
                ?active:IntPtr.Zero;
        }

        IntPtr ObserveMessage(int code,IntPtr fromCurrentThread,IntPtr messagePtr)
        {
            if(code>=0&&messagePtr!=IntPtr.Zero&&Marshal.ReadInt32(messagePtr,IntPtr.Size*2)==SetCursorMessage)
            {
                try
                {
                    var message=Marshal.PtrToStructure<WindowMessage>(messagePtr);
                    if(IsBlockedMousePress(message.LParam))
                    {
                        var root=GetAncestor(message.WParam,RootAncestor);
                        if(root==IntPtr.Zero||IsWindowEnabled(root))root=GetAncestor(message.Window,RootAncestor);
                        if(root!=IntPtr.Zero&&GetWindowThreadProcessId(root,IntPtr.Zero)==thread&&
                            IsWindowVisible(root)&&!IsWindowEnabled(root))
                            blockedClick(root);
                    }
                }
                catch(Exception){ /* Never interfere with native input processing. */ }
            }
            return CallNextHookEx(hook,code,fromCurrentThread,messagePtr);
        }

        static bool IsBlockedMousePress(IntPtr lParam)
        {
            long data=lParam.ToInt64();
            if(unchecked((short)data)!=HitError)return false;
            switch((data>>16)&0xffff)
            {
                case 0x0201: case 0x0204: case 0x0207: case 0x020b: // Client buttons.
                case 0x00a1: case 0x00a4: case 0x00a7: case 0x00ab: // Non-client buttons.
                    return true;
                default:return false;
            }
        }

        public void Dispose()
        {
            if(hook==IntPtr.Zero)return;
            UnhookWindowsHookEx(hook);
            hook=IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WindowMessage
        {
            internal IntPtr LParam,WParam;
            internal uint Message;
            internal IntPtr Window;
        }
        delegate IntPtr HookProcedure(int code,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr SetWindowsHookEx(int id,HookProcedure callback,IntPtr module,uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr wParam,IntPtr lParam);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,IntPtr process);
        [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    }
}

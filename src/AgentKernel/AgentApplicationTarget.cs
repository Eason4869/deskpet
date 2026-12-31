using System;
using System.Threading;
#if !PORTABLE
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Forms;
#endif

namespace Dafeiyu
{
    internal sealed class AgentApplicationTarget : IDisposable
    {
        internal int ProcessId { get; private set; }
        internal string Executable { get; private set; }

#if PORTABLE
        AgentApplicationTarget() { }
        internal static bool Supported { get { return false; } }
        internal bool IsRunning { get { return false; } }
        internal static AgentApplicationTarget Launch(string executable, string[] arguments, string directory) { throw Unsupported(); }
        internal static AgentApplicationTarget Attach(int processId) { throw Unsupported(); }
        internal IntPtr OverlayHandle { get { return IntPtr.Zero; } }
        internal object Inspect() { throw Unsupported(); }
        internal object Interact(string controlId, string action, string value) { throw Unsupported(); }
        internal bool WaitForMainWindow(CancellationToken cancel) { throw Unsupported(); }
        internal byte[] Capture(CancellationToken cancel = default(CancellationToken),
            int timeoutMilliseconds = DesktopCaptureWorker.DefaultTimeoutMilliseconds) { throw Unsupported(); }
        internal void SendKeys(string[] keys,bool useSystemInput=false) { throw Unsupported(); }
        internal void TypeText(string text,bool useSystemInput=false) { throw Unsupported(); }
        internal void ClickAt(int x, int y,bool useSystemInput=false) { throw Unsupported(); }
        internal void SimulateClickAt(int x, int y) { throw Unsupported(); }
        internal void Activate() { throw Unsupported(); }
        internal void ScrollAt(int x, int y, int delta,bool useSystemInput=false) { throw Unsupported(); }
        internal void DragAt(int startX, int startY, int endX, int endY,bool useSystemInput=false) { throw Unsupported(); }
        public void Dispose() { }
#else
        const int MaximumControls = 64;
        const int MaximumNodes = 256;
        const int MaximumDepth = 12;
        const int MaximumLabelLength = 120;
        const int MaximumValueLength = 2000;
        const int MaximumKeys = 12;
        const uint ClientCaptureFlags = 3; // PW_CLIENTONLY | PW_RENDERFULLCONTENT
        const uint KeyDownMessage = 0x0100;
        const uint KeyUpMessage = 0x0101;
        const uint CharacterMessage = 0x0102;
        const uint LeftDownMessage = 0x0201;
        const uint LeftUpMessage = 0x0202;
        const uint MouseMoveMessage = 0x0200;
        const uint MouseWheelMessage = 0x020A;

        readonly object gate = new object();
        readonly Process process;
        Dictionary<string, AutomationElement> controls = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
        IntPtr windowHandle;
        uint windowThread;
        AutomationElement window;
        volatile bool disposed;

        AgentApplicationTarget(Process process, string executable)
        {
            this.process = process;
            ProcessId = process.Id;
            Executable = executable;
        }

        internal static bool Supported { get { return WindowsCommandRunner.IsWindowsHost; } }
        internal bool IsRunning { get { lock (gate) return !disposed && !process.HasExited; } }
        internal bool BrowserTarget { get { var path=(Executable??"").ToLowerInvariant(); return path.EndsWith("\\msedge.exe",StringComparison.Ordinal)||path.EndsWith("\\chrome.exe",StringComparison.Ordinal)||path.EndsWith("\\firefox.exe",StringComparison.Ordinal); } }
        internal IntPtr OverlayHandle { get { lock (gate) { GetWindow(); return windowHandle; } } }

        internal static AgentApplicationTarget Launch(string executable, string[] arguments, string directory)
        {
            if (!Supported) throw Unsupported();
            if (!IsAbsolutePath(executable) || !IsAbsolutePath(directory) ||
                !String.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidLaunch"));

            var commandLine = new StringBuilder();
            foreach (var argument in arguments ?? new string[0])
            {
                if (commandLine.Length != 0) commandLine.Append(' ');
                commandLine.Append(WindowsCommandRunner.Quote(argument));
            }
            var start = new ProcessStartInfo
            {
                FileName = executable,
                Arguments = commandLine.ToString(),
                WorkingDirectory = directory,
                UseShellExecute = false
            };
            try
            {
                var launched = Process.Start(start);
                if (launched == null) throw Failure(TextResources.Get("agentApplicationTarget.launchFailed"));
                return new AgentApplicationTarget(launched, executable);
            }
            catch (Win32Exception ex) { throw Failure(TextResources.Get("agentApplicationTarget.launchFailed"), ex); }
        }

        internal static AgentApplicationTarget Attach(int processId)
        {
            if (!Supported) throw Unsupported();
            Process process;
            try { process = Process.GetProcessById(processId); }
            catch (ArgumentException ex) { throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"), ex); }
            try
            {
                if (process.Id == Process.GetCurrentProcess().Id || process.MainWindowHandle == IntPtr.Zero)
                { process.Dispose(); throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable")); }
                string executable = process.MainModule == null ? "" : Path.GetFullPath(process.MainModule.FileName);
                if (String.IsNullOrEmpty(executable) || !String.Equals(Path.GetExtension(executable), ".exe", StringComparison.OrdinalIgnoreCase))
                { process.Dispose(); throw Failure(TextResources.Get("agentApplicationTarget.protectedWindow")); }
                return new AgentApplicationTarget(process, executable);
            }
            catch (System.ComponentModel.Win32Exception ex) { process.Dispose(); throw Failure(TextResources.Get("agentApplicationTarget.protectedWindow"), ex); }
            catch (InvalidOperationException ex) { process.Dispose(); throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"), ex); }
        }

        static bool IsAbsolutePath(string path)
        {
            return !String.IsNullOrEmpty(path) && Path.IsPathRooted(path) &&
                String.Equals(path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);
        }

        internal object Inspect()
        {
            lock (gate)
            {
                controls.Clear();
                try
                {
                    var root = GetWindow();
                    var title = Limit(root.Current.Name);
                    var snapshot = new Snapshot();
                    Visit(root, 0, snapshot);
                    GetWindow();
                    controls = snapshot.Targets;
                    return new { process_id = ProcessId, window_title = title, controls = snapshot.Rows, truncated = snapshot.Truncated };
                }
                catch (ElementNotAvailableException ex) { throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"), ex); }
                catch (COMException ex) { throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"), ex); }
            }
        }

        internal object Interact(string controlId, string action, string value)
        {
            lock (gate)
            {
                try
                {
                    var root = GetWindow();
                    AutomationElement control;
                    if (controlId == null || controlId.Length != 32 || !controls.TryGetValue(controlId, out control) ||
                        !IsInWindow(control, root) || !control.Current.IsEnabled || control.Current.IsOffscreen)
                        throw Failure(TextResources.Get("agentApplicationTarget.controlUnavailable"));

                    var pattern = GetActionPattern(control, action);
                    root = GetWindow();
                    if (!IsInWindow(control, root)) throw Failure(TextResources.Get("agentApplicationTarget.controlUnavailable"));

                    switch (action)
                    {
                        case "click":
                        case "invoke": ((InvokePattern)pattern).Invoke(); break;
                        case "toggle": ((TogglePattern)pattern).Toggle(); break;
                        case "select": ((SelectionItemPattern)pattern).Select(); break;
                        case "set_value":
                            if (value == null || value.Length > MaximumValueLength || value.IndexOf('\0') >= 0)
                                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidValue"));
                            ((ValuePattern)pattern).SetValue(value);
                            break;
                    }
                    return new { process_id = ProcessId, control_id = controlId, action };
                }
                catch (ElementNotAvailableException ex) { throw Failure(TextResources.Get("agentApplicationTarget.controlUnavailable"), ex); }
                catch (ElementNotEnabledException ex) { throw Failure(TextResources.Get("agentApplicationTarget.controlUnavailable"), ex); }
                catch (COMException ex) { throw Failure(TextResources.Get("agentApplicationTarget.controlUnavailable"), ex); }
            }
        }

        internal bool WaitForMainWindow(CancellationToken cancel)
        {
            var elapsed = Stopwatch.StartNew();
            do
            {
                cancel.ThrowIfCancellationRequested();
                lock (gate)
                {
                    if (disposed || process.HasExited) return false;
                    process.Refresh();
                    if (process.MainWindowHandle != IntPtr.Zero) return true;
                }
                if (cancel.WaitHandle.WaitOne(75)) cancel.ThrowIfCancellationRequested();
            } while (elapsed.ElapsedMilliseconds < 2000);
            return false;
        }

        internal byte[] Capture(CancellationToken cancel = default(CancellationToken),
            int timeoutMilliseconds = DesktopCaptureWorker.DefaultTimeoutMilliseconds)
        {
            try { return ApplicationSnapshots.CaptureWorker.RunAsync(CaptureClient, cancel, timeoutMilliseconds).GetAwaiter().GetResult(); }
            catch (TimeoutException ex) { throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"), ex); }
        }

        byte[] CaptureClient(CancellationToken cancel)
        {
            IntPtr previousDpi = IntPtr.Zero;
            try
            {
                IntPtr handle;
                lock (gate)
                {
                    GetPlaytestWindow();
                    handle = windowHandle;
                    CheckCaptureAllowed(handle);
                }
                try { previousDpi = SetThreadDpiAwarenessContext(new IntPtr(-4)); } // Per-monitor V2
                catch (EntryPointNotFoundException) { }
                NativeRectangle bounds;
                if (!GetClientRect(handle, out bounds)) throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
                long width = (long)bounds.Right - bounds.Left;
                long height = (long)bounds.Bottom - bounds.Top;
                if (width < 1 || height < 1 || width > 4096 || height > 4096 || width * height > 8400000)
                    throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));

                using (var bitmap = new Bitmap((int)width, (int)height, PixelFormat.Format24bppRgb))
                {
                    using (var drawing = Graphics.FromImage(bitmap))
                    {
                        drawing.Clear(Color.Magenta);
                        var dc = drawing.GetHdc();
                        try
                        {
                            cancel.ThrowIfCancellationRequested();
                            CheckCaptureAllowed(handle);
                            if (!PrintWindow(handle, dc, ClientCaptureFlags)) throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
                        }
                        finally { drawing.ReleaseHdc(dc); }
                    }
                    cancel.ThrowIfCancellationRequested();
                    NativeRectangle after;
                    if (!GetClientRect(handle, out after) || after.Right - after.Left != width || after.Bottom - after.Top != height)
                        throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
                    CheckRendered(bitmap);

                    lock (gate)
                    {
                        GetPlaytestWindow();
                        CheckCaptureAllowed(handle);
                    }
                    return ApplicationSnapshots.Encode(bitmap, cancel, true);
                }
            }
            catch (ExternalException) { return CaptureScreenFallback(cancel); }
            catch (ElementNotAvailableException) { return CaptureScreenFallback(cancel); }
            finally { if (previousDpi != IntPtr.Zero) SetThreadDpiAwarenessContext(previousDpi); }
        }

        byte[] CaptureScreenFallback(CancellationToken cancel)
        {
            NativeRectangle bounds;
            if (!GetWindowRect(windowHandle, out bounds) || bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top ||
                bounds.Right - bounds.Left > 4096 || bounds.Bottom - bounds.Top > 4096)
                throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
            int width=bounds.Right-bounds.Left,height=bounds.Bottom-bounds.Top;
            using (var bitmap=new Bitmap(width,height,PixelFormat.Format24bppRgb))
            {
                using (var drawing=Graphics.FromImage(bitmap))
                {
                    cancel.ThrowIfCancellationRequested();
                    drawing.CopyFromScreen(bounds.Left,bounds.Top,0,0,new Size(width,height),CopyPixelOperation.SourceCopy);
                }
                return ApplicationSnapshots.Encode(bitmap,cancel,true);
            }
        }

        void CheckCaptureAllowed(IntPtr handle)
        {
            uint affinity;
            if (disposed || GetOwnedThread(handle) != windowThread || IsIconic(handle) || !IsWindowVisible(handle))
                throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
            if (GetWindowDisplayAffinity(handle, out affinity) && affinity != 0)
                throw Failure(TextResources.Get("agentApplicationTarget.protectedWindow"));
            if (!BrowserTarget) CheckChildWindows(handle);
        }

        static void CheckRendered(Bitmap bitmap)
        {
            int blank = 0;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    var pixel = bitmap.GetPixel((2 * x + 1) * bitmap.Width / 16, (2 * y + 1) * bitmap.Height / 16);
                    if (pixel.ToArgb() == Color.Magenta.ToArgb() || (pixel.R < 8 && pixel.G < 8 && pixel.B < 8)) blank++;
                }
            if (blank == 64) throw Failure(TextResources.Get("agentApplicationTarget.captureUnavailable"));
        }

        internal void SendKeys(string[] keys,bool useSystemInput=false)
        {
            if (keys == null || keys.Length == 0 || keys.Length > MaximumKeys)
                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidKeys"));
            var virtualKeys = Array.ConvertAll(keys, ParseKey);
            var error = TextResources.Get("agentApplicationTarget.keysUnavailable");
            try
            {
                WithVerifiedWindow(error, delegate
                {
                    for (int i = 0; i < virtualKeys.Length; i++)
                    {
                        if (i != 0) GetPlaytestWindow();
                        var key = virtualKeys[i];
                        var recipient = KeyRecipient(error);
                        var scan = (int)MapVirtualKey((uint)key, 0) & 0xFF;
                        bool extended = key >= Keys.Left && key <= Keys.Down;
                        int bits = 1 | (scan << 16) | (extended ? (1 << 24) : 0);
                        PostToTarget(recipient, KeyDownMessage, (int)key, bits, error);
                        Thread.Sleep(50);
                        PostToTarget(recipient, KeyUpMessage, (int)key, bits | unchecked((int)0xC0000000), error);
                        Thread.Sleep(35);
                    }
                });
            }
            catch (InvalidOperationException)
            {
                if (!useSystemInput || !TryActivateForSystemInput()) throw;
                foreach (var key in virtualKeys) { SendVirtualKey(key,true); Thread.Sleep(25); SendVirtualKey(key,false); Thread.Sleep(25); }
            }
        }

        internal void TypeText(string text,bool useSystemInput=false)
        {
            if (String.IsNullOrEmpty(text) || text.Length > MaximumValueLength || !IsPlainText(text))
                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidText"));
            var error = TextResources.Get("agentApplicationTarget.textUnavailable");
            try
            {
                WithVerifiedWindow(error, delegate
                {
                    var recipient = KeyRecipient(error);
                    if (!IsWindowUnicode(recipient)) throw Failure(TextResources.Get("agentApplicationTarget.textUnavailable"));
                    foreach (char character in text)
                        PostToTarget(recipient, CharacterMessage, character, 1, error);
                });
            }
            catch (InvalidOperationException)
            {
                if (!useSystemInput || !TryActivateForSystemInput()) throw;
                foreach (char character in text) { SendUnicode(character,true); SendUnicode(character,false); }
            }
        }

        static bool IsPlainText(string text)
        {
            for (int i = 0; i < text.Length; i++)
            {
                if (Char.IsControl(text[i])) return false;
                if (!Char.IsSurrogate(text[i])) continue;
                if (!Char.IsSurrogatePair(text, i)) return false;
                i++;
            }
            return true;
        }

        internal void SimulateClickAt(int x,int y)
        {
            if(x<0||x>1000||y<0||y>1000)throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidPoint"));
            if(!TryActivateForSystemInput())throw Failure(TextResources.Get("agentApplicationTarget.clickUnavailable"));
            SendSystemPoint(x,y);mouse_event(0x0002,0,0,0,UIntPtr.Zero);mouse_event(0x0004,0,0,0,UIntPtr.Zero);
        }

        internal void ClickAt(int x, int y,bool useSystemInput=false)
        {
            if (x < 0 || x > 1000 || y < 0 || y > 1000)
                throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidPoint"));
            var error = TextResources.Get("agentApplicationTarget.clickUnavailable");
            try
            {
                WithVerifiedWindow(error, delegate
                {
                    IntPtr previousDpi = IntPtr.Zero;
                    try
                    {
                        try { previousDpi = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(windowHandle)); }
                        catch (EntryPointNotFoundException) { }
                        NativeRectangle bounds;
                        if (!GetClientRect(windowHandle, out bounds) || bounds.Right < 1 || bounds.Right > 4096 ||
                            bounds.Bottom < 1 || bounds.Bottom > 4096) throw Failure(TextResources.Get("agentApplicationTarget.clickUnavailable"));
                        var point = new NativePoint { X = x * (bounds.Right - 1) / 1000, Y = y * (bounds.Bottom - 1) / 1000 };
                        var recipient = ClickRecipient(ref point);
                        int bits = point.X | (point.Y << 16);
                        PostToTarget(recipient, LeftDownMessage, 1, bits, error);
                        PostToTarget(recipient, LeftUpMessage, 0, bits, error);
                    }
                    finally { if (previousDpi != IntPtr.Zero) SetThreadDpiAwarenessContext(previousDpi); }
                });
            }
            catch (InvalidOperationException)
            {
                if (!useSystemInput || !TryActivateForSystemInput()) throw;
                NativeRectangle bounds;
                if (!GetWindowRect(windowHandle,out bounds)) throw Failure(error);
                SetCursorPos(bounds.Left+x*(bounds.Right-bounds.Left-1)/1000,bounds.Top+y*(bounds.Bottom-bounds.Top-1)/1000);
                mouse_event(0x0002,0,0,0,UIntPtr.Zero);mouse_event(0x0004,0,0,0,UIntPtr.Zero);
            }
        }

        IntPtr ClickRecipient(ref NativePoint point)
        {
            var current = windowHandle;
            for (int depth = 0; depth <= MaximumDepth; depth++)
            {
                // Ignore invisible, disabled and transparent descendants during hit-testing.
                var child = ChildWindowFromPointEx(current, point, 7);
                if (child == current) return current;
                if (!IsOwnedWindow(child) || !IsChild(current, child)) break;
                SetLastError(0);
                if (MapWindowPoints(current, child, ref point, 1) == 0 && Marshal.GetLastWin32Error() != 0) break;
                NativeRectangle bounds;
                if (!GetClientRect(child, out bounds) || point.X < 0 || point.X >= bounds.Right || point.Y < 0 || point.Y >= bounds.Bottom)
                    break;
                current = child;
            }
            throw Failure(TextResources.Get("agentApplicationTarget.clickUnavailable"));
        }

        void WithVerifiedWindow(string error, Action action)
        {
            lock (gate)
            {
                try
                {
                    GetPlaytestWindow();
                    if (IsIconic(windowHandle) || !IsWindowVisible(windowHandle)) throw Failure(error);
                    action();
                }
                catch (ElementNotAvailableException ex) { throw Failure(error, ex); }
                catch (COMException ex) { throw Failure(error, ex); }
            }
        }

        internal void Activate()
        {
            var error=TextResources.Get("computerUse.activateUnavailable");
            lock (gate)
            {
                try
                {
                    GetPlaytestWindow();
                    if (!IsWindowVisible(windowHandle)) throw Failure(error);
                    if (IsIconic(windowHandle)) ShowWindow(windowHandle, 9);
                    if (!SetForegroundWindow(windowHandle)) throw Failure(error);
                }
                catch (ElementNotAvailableException ex) { throw Failure(error, ex); }
                catch (COMException ex) { throw Failure(error, ex); }
            }
        }

        internal void ScrollAt(int x, int y, int delta,bool useSystemInput=false)
        {
            if (delta < -120 || delta > 120 || delta == 0) throw new ArgumentException(TextResources.Get("computerUse.invalidScroll"));
            var error = TextResources.Get("computerUse.scrollUnavailable");
            WithVerifiedWindow(error, delegate
            {
                NativeRectangle bounds;
                if (!GetClientRect(windowHandle, out bounds) || bounds.Right < 1 || bounds.Right > 4096 ||
                    bounds.Bottom < 1 || bounds.Bottom > 4096) throw Failure(error);
                var point = new NativePoint { X = x * (bounds.Right - 1) / 1000, Y = y * (bounds.Bottom - 1) / 1000 };
                var recipient = ClickRecipient(ref point);
                int bits = point.X | (point.Y << 16);
                PostToTarget(recipient, MouseWheelMessage, delta << 16, bits, error);
            });
        }

        internal void DragAt(int startX, int startY, int endX, int endY,bool useSystemInput=false)
        {
            var error = TextResources.Get("computerUse.dragUnavailable");
            WithVerifiedWindow(error, delegate
            {
                NativeRectangle bounds;
                if (!GetClientRect(windowHandle, out bounds) || bounds.Right < 1 || bounds.Right > 4096 ||
                    bounds.Bottom < 1 || bounds.Bottom > 4096) throw Failure(error);
                var start = new NativePoint { X = startX * (bounds.Right - 1) / 1000, Y = startY * (bounds.Bottom - 1) / 1000 };
                var recipient = ClickRecipient(ref start);
                int startBits = start.X | (start.Y << 16);
                PostToTarget(recipient, LeftDownMessage, 1, startBits, error);
                try
                {
                    for (int i = 1; i <= 6; i++)
                    {
                        int x = startX + (endX - startX) * i / 6;
                        int y = startY + (endY - startY) * i / 6;
                        var point = new NativePoint { X = x * (bounds.Right - 1) / 1000, Y = y * (bounds.Bottom - 1) / 1000 };
                        var moveRecipient = ClickRecipient(ref point);
                        if (moveRecipient != recipient) throw Failure(error);
                        PostToTarget(recipient, MouseMoveMessage, 0, point.X | (point.Y << 16), error);
                    }
                    var end = new NativePoint { X = endX * (bounds.Right - 1) / 1000, Y = endY * (bounds.Bottom - 1) / 1000 };
                    var endRecipient = ClickRecipient(ref end);
                    if (endRecipient != recipient) throw Failure(error);
                    PostToTarget(recipient, LeftUpMessage, 0, end.X | (end.Y << 16), error);
                }
                catch
                {
                    try { PostToTarget(recipient, LeftUpMessage, 0, startBits, error); } catch { }
                    throw;
                }
            });
        }

        bool TryActivateForSystemInput()
        {
            try
            {
                GetPlaytestWindow();
                if (IsIconic(windowHandle)) ShowWindow(windowHandle,9);
                return SetForegroundWindow(windowHandle);
            }
            catch { return false; }
        }

        static void SendVirtualKey(Keys key,bool down)
        {
            var input=new Input{Type=1};
            input.U.Keyboard=new KeyboardInput{Vk=(ushort)key,Flags=down?0u:2u};
            SendInput(1,new[]{input},Marshal.SizeOf(typeof(Input)));
        }

        static void SendUnicode(char value,bool down)
        {
            var input=new Input{Type=1};
            input.U.Keyboard=new KeyboardInput{Scan=value,Flags=(uint)(down?4:6)};
            SendInput(1,new[]{input},Marshal.SizeOf(typeof(Input)));
        }

        void SendSystemPoint(int x,int y)
        {
            NativeRectangle bounds;
            if(!GetWindowRect(windowHandle,out bounds))throw Failure(TextResources.Get("agentApplicationTarget.clickUnavailable"));
            SetCursorPos(bounds.Left+x*(bounds.Right-bounds.Left-1)/1000,bounds.Top+y*(bounds.Bottom-bounds.Top-1)/1000);
        }

        static Keys ParseKey(string key)
        {
            switch ((key ?? "").ToUpperInvariant())
            {
                case "LEFT": case "ARROWLEFT": return Keys.Left;
                case "UP": case "ARROWUP": return Keys.Up;
                case "RIGHT": case "ARROWRIGHT": return Keys.Right;
                case "DOWN": case "ARROWDOWN": return Keys.Down;
                case "ENTER": case "RETURN": return Keys.Enter;
                case "SPACE": return Keys.Space;
                case "ESCAPE": case "ESC": return Keys.Escape;
                case "PAGEUP": return Keys.Prior;
                case "PAGEDOWN": return Keys.Next;
                case "CAPSLOCK": return Keys.Capital;
                case "ALT": return Keys.Menu;
                case "0": return Keys.D0;
                case "1": return Keys.D1;
                case "2": return Keys.D2;
                case "3": return Keys.D3;
                case "4": return Keys.D4;
                case "5": return Keys.D5;
                case "6": return Keys.D6;
                case "7": return Keys.D7;
                case "8": return Keys.D8;
                case "9": return Keys.D9;
            }
            Keys parsed;
            if (Enum.TryParse(key, true, out parsed) && parsed != Keys.None) return parsed;
            throw new ArgumentException(TextResources.Get("agentApplicationTarget.invalidKeys"));
        }

        IntPtr KeyRecipient(string error)
        {
            var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
            if (!GetGUIThreadInfo(windowThread, ref info)) throw Failure(error);
            if (info.Focus == IntPtr.Zero || info.Focus == windowHandle) return windowHandle;
            if (!IsOwnedWindow(info.Focus) || !IsChild(windowHandle, info.Focus)) throw Failure(error);
            return info.Focus;
        }

        void PostToTarget(IntPtr recipient, uint message, int value, int bits, string error)
        {
            if (process.HasExited || GetOwnedThread(windowHandle) != windowThread || !IsOwnedWindow(recipient) || !IsWindowEnabled(recipient) ||
                (recipient != windowHandle && !IsChild(windowHandle, recipient)) ||
                !PostMessage(recipient, message, new IntPtr(value), new IntPtr(bits)))
                throw Failure(error);
        }

        void GetPlaytestWindow()
        {
            var root = GetWindow();
            if (!BrowserTarget)
            {
                CheckChildWindows(windowHandle);
                var snapshot = new Snapshot();
                if (!VerifyPlaytestTree(root, 0, snapshot)) throw Failure(TextResources.Get("agentApplicationTarget.protectedWindow"));
            }
        }

        bool VerifyPlaytestTree(AutomationElement element, int depth, Snapshot snapshot)
        {
            if (!snapshot.CanVisit() || !IsAllowedElement(element)) return false;
            snapshot.Nodes++;
            var child = TreeWalker.RawViewWalker.GetFirstChild(element);
            if (child != null && depth == MaximumDepth) return false;
            while (child != null)
            {
                if (!VerifyPlaytestTree(child, depth + 1, snapshot)) return false;
                child = TreeWalker.RawViewWalker.GetNextSibling(child);
            }
            return true;
        }

        void CheckChildWindows(IntPtr root)
        {
            bool allowed = true;
            int remaining = MaximumNodes;
            EnumChildWindows(root, (child, data) =>
            {
                allowed = --remaining >= 0 && IsOwnedWindow(child);
                return allowed;
            }, IntPtr.Zero);
            if (!allowed) throw Failure(TextResources.Get("agentApplicationTarget.protectedWindow"));
        }

        AutomationElement GetWindow()
        {
            if (disposed || process.HasExited) throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"));
            if (windowHandle == IntPtr.Zero)
            {
                process.Refresh();
                var candidate = process.MainWindowHandle;
                if (candidate == IntPtr.Zero) throw Failure(TextResources.Get("agentApplicationTarget.windowPending"));
                var thread = GetOwnedThread(candidate);
                if (thread == 0) throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"));
                var root = AutomationElement.FromHandle(candidate);
                if (!IsAllowedElement(root)) throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"));
                window = root;
                windowHandle = candidate;
                windowThread = thread;
            }
            if (GetOwnedThread(windowHandle) != windowThread || !IsAllowedElement(window) ||
                !Automation.Compare(window, AutomationElement.FromHandle(windowHandle))) throw Failure(TextResources.Get("agentApplicationTarget.windowUnavailable"));
            return window;
        }

        bool IsOwnedWindow(IntPtr handle)
        {
            return GetOwnedThread(handle) != 0;
        }

        uint GetOwnedThread(IntPtr handle)
        {
            uint owner;
            uint thread = GetWindowThreadProcessId(handle, out owner);
            return owner == (uint)ProcessId ? thread : 0;
        }

        bool IsAllowedElement(AutomationElement element)
        {
            if (element == null || element.Current.ProcessId != ProcessId) return false;
            int handle = element.Current.NativeWindowHandle;
            return (handle == 0 || IsOwnedWindow(new IntPtr(handle))) && !element.Current.IsPassword;
        }

        bool IsInWindow(AutomationElement control, AutomationElement root)
        {
            var current = control;
            for (int depth = 0; depth <= MaximumDepth; depth++)
            {
                if (!IsAllowedElement(current)) return false;
                if (Automation.Compare(current, root)) return true;
                current = TreeWalker.RawViewWalker.GetParent(current);
            }
            return false;
        }

        void Visit(AutomationElement element, int depth, Snapshot snapshot)
        {
            if (!snapshot.CanVisit()) return;
            snapshot.Nodes++;
            if (!IsAllowedElement(element)) return;
            var current = element.Current;
            if (depth != 0 && current.IsControlElement && !current.IsOffscreen)
            {
                var type = current.ControlType;
                var actions = current.IsEnabled ? AvailableActions(element) : new string[0];
                string id = actions.Length == 0 ? null : Guid.NewGuid().ToString("N");
                if (id != null) snapshot.Targets.Add(id, element);
                snapshot.Rows.Add(new
                {
                    control_id = id,
                    automation_id = Limit(current.AutomationId),
                    name = type == ControlType.Edit || type == ControlType.Document ? "" : Limit(current.Name),
                    type = Limit(type == null ? "" : type.ProgrammaticName),
                    depth,
                    actions
                });
            }
            var child = TreeWalker.RawViewWalker.GetFirstChild(element);
            if (child != null && depth == MaximumDepth)
            {
                snapshot.Truncated = true;
                return;
            }
            while (child != null && snapshot.CanVisit())
            {
                Visit(child, depth + 1, snapshot);
                child = TreeWalker.RawViewWalker.GetNextSibling(child);
            }
        }

        static string[] AvailableActions(AutomationElement element)
        {
            var actions = new List<string>();
            object pattern;
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) actions.Add("invoke");
            if (element.TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) actions.Add("toggle");
            if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) actions.Add("select");
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) && CanSetValue(element, (ValuePattern)pattern)) actions.Add("set_value");
            return actions.ToArray();
        }

        static object GetActionPattern(AutomationElement control, string action)
        {
            object pattern;
            switch (action)
            {
                case "click":
                case "invoke":
                    if (control.TryGetCurrentPattern(InvokePattern.Pattern, out pattern)) return pattern;
                    break;
                case "toggle":
                    if (control.TryGetCurrentPattern(TogglePattern.Pattern, out pattern)) return pattern;
                    break;
                case "select":
                    if (control.TryGetCurrentPattern(SelectionItemPattern.Pattern, out pattern)) return pattern;
                    break;
                case "set_value":
                    if (control.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) && CanSetValue(control, (ValuePattern)pattern)) return pattern;
                    break;
            }
            throw Failure(TextResources.Get("agentApplicationTarget.actionUnavailable"));
        }

        static bool CanSetValue(AutomationElement element, ValuePattern pattern)
        {
            var isPassword = element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true);
            return isPassword is bool && !(bool)isPassword && !pattern.Current.IsReadOnly;
        }

        static string Limit(string text)
        {
            if (String.IsNullOrEmpty(text)) return "";
            if (text.Length <= MaximumLabelLength) return text;
            int length = Char.IsHighSurrogate(text[MaximumLabelLength - 1]) ? MaximumLabelLength - 1 : MaximumLabelLength;
            return text.Substring(0, length);
        }

        static InvalidOperationException Failure(string reason, Exception inner = null)
        {
            return new InvalidOperationException(reason, inner);
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return;
                disposed = true;
                controls.Clear();
                window = null;
                process.Dispose();
            }
        }

        sealed class Snapshot
        {
            internal readonly List<object> Rows = new List<object>();
            internal readonly Dictionary<string, AutomationElement> Targets = new Dictionary<string, AutomationElement>(StringComparer.Ordinal);
            readonly Stopwatch elapsed = Stopwatch.StartNew();
            internal int Nodes;
            internal bool Truncated;

            internal bool CanVisit()
            {
                if (Nodes < MaximumNodes && Rows.Count < MaximumControls && elapsed.ElapsedMilliseconds < 3000) return true;
                Truncated = true;
                return false;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Input { internal uint Type; internal InputUnion U; }
        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion { [FieldOffset(0)] internal KeyboardInput Keyboard; [FieldOffset(0)] internal MouseInput Mouse; }
        [StructLayout(LayoutKind.Sequential)]
        struct KeyboardInput { internal ushort Vk,Scan; internal uint Flags,Time; internal IntPtr ExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct MouseInput { internal int Dx,Dy; internal uint MouseData,Flags,Time; internal IntPtr ExtraInfo; }
        [DllImport("user32.dll",SetLastError=true)] static extern uint SendInput(uint count,Input[] inputs,int size);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
        [StructLayout(LayoutKind.Sequential)]
        struct NativeRectangle { internal int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint { internal int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct GuiThreadInfo
        {
            internal int Size;
            internal uint Flags;
            internal IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            internal NativeRectangle CaretBounds;
        }

        delegate bool ChildWindowCallback(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr window, ChildWindowCallback callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out NativeRectangle bounds);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out NativeRectangle bounds);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr deviceContext, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsWindowUnicode(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr window, IntPtr child);
        [DllImport("user32.dll")] static extern IntPtr ChildWindowFromPointEx(IntPtr window, NativePoint point, uint flags);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32.dll", SetLastError = true)] static extern int MapWindowPoints(IntPtr from, IntPtr to, ref NativePoint point, uint count);
        [DllImport("kernel32.dll")] static extern void SetLastError(uint error);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint MapVirtualKey(uint key, uint mapType);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
#endif

        static PlatformNotSupportedException Unsupported()
        {
            return new PlatformNotSupportedException(TextResources.Get("agentApplicationTarget.unsupported"));
        }
    }
}

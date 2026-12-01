using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace Dafeiyu
{
    // Windows reports the current output peak without granting access to audio samples.
    internal sealed class SystemOutputLevel : IDisposable
    {
        static readonly Guid EnumeratorClass = new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
        static readonly Guid MeterInterface = typeof(IAudioMeterInformation).GUID;
        readonly object gate = new object();
        readonly Timer timer;
        IMMDeviceEnumerator enumerator;
        IAudioMeterInformation meter;
        long rebindAfter;
        int disposed;
        double peak;

        internal SystemOutputLevel() { timer = new Timer(Sample, null, 0, 32); }
        internal double Peak { get { return Volatile.Read(ref peak); } }

        void Sample(object unused)
        {
            if (!Monitor.TryEnter(gate)) return;
            try
            {
                if (Volatile.Read(ref disposed) != 0) return;
                long now = Stopwatch.GetTimestamp();
                if (now >= rebindAfter)
                {
                    rebindAfter = now + Stopwatch.Frequency * 2;
                    Attach();
                }
                float value;
                if (meter != null && meter.GetPeakValue(out value) >= 0 && !Single.IsNaN(value))
                    Volatile.Write(ref peak, Math.Max(0, Math.Min(1, (double)value)));
                else Volatile.Write(ref peak, 0);
            }
            catch (COMException) { Volatile.Write(ref peak, 0); }
            catch (InvalidCastException) { Volatile.Write(ref peak, 0); }
            finally { Monitor.Exit(gate); }
        }

        void Attach()
        {
            Release(meter);
            meter = null;
            if (enumerator == null)
                enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass));
            IMMDevice device;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) < 0 || device == null) return;
            try
            {
                object result;
                var iid = MeterInterface;
                if (device.Activate(ref iid, 23, IntPtr.Zero, out result) >= 0)
                {
                    meter = result as IAudioMeterInformation;
                    if (meter == null) Release(result);
                }
            }
            finally { Release(device); }
        }

        static void Release(object value)
        {
            if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            timer.Dispose();
            Volatile.Write(ref peak, 0);
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (gate)
                {
                    Release(meter); meter = null;
                    Release(enumerator); enumerator = null;
                }
            });
        }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioMeterInformation
        {
            [PreserveSig] int GetPeakValue(out float value);
        }
    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace SecondScreen
{
    internal static class AudioOutput
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class DeviceEnumerator { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        private interface IDeviceEnumerator
        {
            void EnumAudioEndpoints(int flow, int mask, out IntPtr collection);
            void GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        private interface IDevice
        {
            void Activate(ref Guid iid, uint context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        public static T Open<T>(bool microphone = false) where T : class
        {
            var enumerator = (IDeviceEnumerator)new DeviceEnumerator();
            IDevice device = null;
            try
            {
                enumerator.GetDefaultAudioEndpoint(microphone ? 1 : 0, 1, out device); // eCapture/eRender, eMultimedia
                Guid iid = typeof(T).GUID;
                object service;
                device.Activate(ref iid, 23, IntPtr.Zero, out service); // CLSCTX_ALL
                return (T)service;
            }
            finally
            {
                if (device != null) Marshal.ReleaseComObject(device);
                Marshal.ReleaseComObject(enumerator);
            }
        }
    }

    internal sealed class SystemVolumeState
    {
        public float Level { get; private set; }
        public bool Muted { get; private set; }
        public SystemVolumeState(float level, bool muted) { Level = level; Muted = muted; }
    }

    internal static class SystemVolume
    {
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        private interface IEndpointVolume
        {
            void RegisterControlChangeNotify(IntPtr callback);
            void UnregisterControlChangeNotify(IntPtr callback);
            void GetChannelCount(out uint count);
            void SetMasterVolumeLevel(float decibels, IntPtr context);
            void SetMasterVolumeLevelScalar(float level, IntPtr context);
            void GetMasterVolumeLevel(out float decibels);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel, float decibels, IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel, float level, IntPtr context);
            void GetChannelVolumeLevel(uint channel, out float decibels);
            void GetChannelVolumeLevelScalar(uint channel, out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        public static SystemVolumeState Read()
        {
            return ReadOrUpdate(null, false);
        }

        public static SystemVolumeState SetLevel(float level)
        {
            return ReadOrUpdate(Math.Max(0, Math.Min(1, level)), false);
        }

        public static SystemVolumeState ToggleMute()
        {
            return ReadOrUpdate(null, true);
        }

        private static SystemVolumeState ReadOrUpdate(float? requested, bool toggleMute)
        {
            IEndpointVolume endpoint = null;
            try
            {
                endpoint = AudioOutput.Open<IEndpointVolume>();
                if (requested.HasValue) endpoint.SetMasterVolumeLevelScalar(requested.Value, IntPtr.Zero);
                bool muted;
                endpoint.GetMute(out muted);
                if (toggleMute)
                {
                    endpoint.SetMute(!muted, IntPtr.Zero);
                    endpoint.GetMute(out muted);
                }
                float level;
                endpoint.GetMasterVolumeLevelScalar(out level);
                return new SystemVolumeState(level, muted);
            }
            catch (COMException) { return null; }
            finally { if (endpoint != null) Marshal.ReleaseComObject(endpoint); }
        }
    }

    internal sealed class OutputPeakMeter : IDisposable
    {
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
        private interface IPeakMeter
        {
            void GetPeakValue(out float peak);
        }

        private IPeakMeter meter;
        private DateTime retryAt;

        public double Read()
        {
            if (meter == null && DateTime.UtcNow < retryAt) return 0;
            try
            {
                if (meter == null) meter = AudioOutput.Open<IPeakMeter>();
                float level;
                meter.GetPeakValue(out level);
                return Math.Max(0, Math.Min(1, level));
            }
            catch (COMException)
            {
                Dispose();
                retryAt = DateTime.UtcNow.AddSeconds(3);
                return 0;
            }
        }

        public void Dispose()
        {
            if (meter == null) return;
            Marshal.ReleaseComObject(meter);
            meter = null;
        }
    }

    internal sealed class AudioLevelBars : FrameworkElement
    {
        private readonly double[] history;
        public Brush Accent { get; set; }

        public AudioLevelBars(int bars = 7)
        {
            history = new double[bars];
            ToolTip = "Mức âm thanh đầu ra Windows";
        }

        public void Push(double peak)
        {
            Array.Copy(history, 1, history, 0, history.Length - 1);
            history[history.Length - 1] = Math.Sqrt(peak);
            InvalidateVisual();
        }

        public void Clear()
        {
            Array.Clear(history, 0, history.Length);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawing)
        {
            double step = ActualWidth / history.Length;
            for (int i = 0; i < history.Length; i++)
            {
                double height = 2 + history[i] * Math.Max(0, ActualHeight - 2);
                drawing.DrawRoundedRectangle(history[i] > .01 ? Accent ?? Ui.Green : Ui.Track, null,
                    new Rect(i * step, (ActualHeight - height) / 2, Math.Max(1, step - 2), height), 1.4, 1.4);
            }
        }
    }
}

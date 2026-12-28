using System;
using System.Runtime.InteropServices;

namespace SecondScreen
{
    internal sealed class CaptureAudio : IDisposable
    {
        public const int SampleRate = 48000, Channels = 2;
        private const uint Loopback = 0x00020000, ConvertPcm = 0x80000000, Resample = 0x08000000;
        private const uint Silent = 2;

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Pcm
        {
            public ushort Format, ChannelCount;
            public uint Rate, BytesPerSecond;
            public ushort BlockSize, Bits, Extra;
        }

        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioClient
        {
            void Initialize(int mode, uint flags, long bufferDuration, long period, ref Pcm format, IntPtr session);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long latency);
            void GetCurrentPadding(out uint frames);
            void IsFormatSupported(int mode, IntPtr format, IntPtr closest);
            void GetMixFormat(out IntPtr format);
            void GetDevicePeriod(out long normal, out long minimum);
            void Start();
            void Stop();
            void Reset();
            void SetEventHandle(IntPtr handle);
            void GetService(ref Guid type, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICaptureClient
        {
            void GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }

        private readonly short[] queue = new short[SampleRate * Channels / 2];
        private short[] packet = new short[SampleRate * Channels / 10];
        private int head, pending;
        private IAudioClient device;
        private ICaptureClient reader;
        private bool started;

        public CaptureAudio(bool microphone)
        {
            try
            {
                device = AudioOutput.Open<IAudioClient>(microphone);
                var format = new Pcm { Format = 1, ChannelCount = Channels, Rate = SampleRate,
                    BytesPerSecond = SampleRate * Channels * 2, BlockSize = Channels * 2, Bits = 16 };
                device.Initialize(0, ConvertPcm | Resample | (microphone ? 0u : Loopback), 5000000, 0, ref format, IntPtr.Zero);
                var type = typeof(ICaptureClient).GUID;
                object service;
                device.GetService(ref type, out service);
                reader = (ICaptureClient)service;
            }
            catch (COMException)
            {
                Dispose();
                throw new ScreenCaptureException(microphone ? "Không mở được mic mặc định." : "Không mở được âm thanh hệ thống.");
            }
        }

        public void Start()
        {
            device.Start();
            started = true;
        }

        public void Mix(short[] samples)
        {
            uint frames;
            reader.GetNextPacketSize(out frames);
            while (frames != 0)
            {
                IntPtr data;
                uint flags;
                ulong position, time;
                reader.GetBuffer(out data, out frames, out flags, out position, out time);
                try
                {
                    int count = (int)frames * Channels;
                    if (count > packet.Length) packet = new short[count];
                    if ((flags & Silent) != 0) Array.Clear(packet, 0, count);
                    else if (count != 0) Marshal.Copy(data, packet, 0, count);
                    int skip = Math.Max(0, count - queue.Length);
                    int overrun = Math.Max(0, pending + count - skip - queue.Length);
                    head = (head + overrun) % queue.Length;
                    pending -= overrun;
                    int tail = (head + pending) % queue.Length;
                    for (int i = skip; i < count; i++)
                    {
                        queue[tail] = packet[i];
                        if (++tail == queue.Length) tail = 0;
                    }
                    pending += count - skip;
                }
                finally { reader.ReleaseBuffer(frames); }
                reader.GetNextPacketSize(out frames);
            }

            int used = Math.Min(samples.Length, pending);
            for (int i = 0; i < used; i++)
            {
                int mixed = samples[i] + queue[head];
                samples[i] = (short)Math.Max(short.MinValue, Math.Min(short.MaxValue, mixed));
                if (++head == queue.Length) head = 0;
            }
            pending -= used;
        }

        public void Dispose()
        {
            if (reader != null) { Marshal.ReleaseComObject(reader); reader = null; }
            if (device == null) return;
            if (started)
            {
                try { device.Stop(); }
                catch (COMException) { }
            }
            Marshal.ReleaseComObject(device);
            device = null;
        }
    }
}

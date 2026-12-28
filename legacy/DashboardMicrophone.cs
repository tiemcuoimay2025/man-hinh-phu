using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SecondScreen
{
    internal sealed class ShortMicrophoneRecording : IDisposable
    {
        internal const int MaximumSeconds = 20;
        private const int SampleRate = 16000, BytesPerSecond = SampleRate * 2;
        private const int ChunkBytes = BytesPerSecond / 10, BufferCount = (MaximumSeconds + 1) * 10;
        private const uint HeaderDone = 1;

        [StructLayout(LayoutKind.Sequential, Pack = 2)]
        private struct Format
        {
            public ushort Tag, Channels;
            public uint SamplesPerSec, AvgBytesPerSec;
            public ushort BlockAlign, BitsPerSample, ExtraSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Header
        {
            public IntPtr Data;
            public uint Length, Recorded;
            public UIntPtr User;
            public uint Flags, Loops;
            public IntPtr Next;
            public UIntPtr Reserved;
        }

        private static readonly int HeaderSize = Marshal.SizeOf(typeof(Header));
        private IntPtr device, headers, data;
        private int prepared, drained;
        public event Action<byte[]> AudioAvailable;

        public ShortMicrophoneRecording()
        {
            var format = new Format { Tag = 1, Channels = 1, SamplesPerSec = SampleRate,
                AvgBytesPerSec = BytesPerSecond, BlockAlign = 2, BitsPerSample = 16 };
            try
            {
                Check(waveInOpen(out device, uint.MaxValue, ref format, IntPtr.Zero, IntPtr.Zero, 0));
                headers = Marshal.AllocHGlobal(HeaderSize * BufferCount);
                data = Marshal.AllocHGlobal(ChunkBytes * BufferCount);
                for (int i = 0; i < BufferCount; i++)
                {
                    var header = new Header { Data = IntPtr.Add(data, i * ChunkBytes), Length = ChunkBytes };
                    IntPtr address = IntPtr.Add(headers, i * HeaderSize);
                    Marshal.StructureToPtr(header, address, false);
                    Check(waveInPrepareHeader(device, address, (uint)HeaderSize));
                    prepared++;
                    Check(waveInAddBuffer(device, address, (uint)HeaderSize));
                }
                Check(waveInStart(device));
            }
            catch { Dispose(); throw; }
        }

        public byte[] Finish()
        {
            Check(waveInReset(device));
            Drain();
            var segments = new Header[prepared];
            int size = 0;
            for (int i = 0; i < prepared; i++)
            {
                segments[i] = Marshal.PtrToStructure<Header>(IntPtr.Add(headers, i * HeaderSize));
                size += SegmentLength(segments[i]);
            }
            if (size < BytesPerSecond / 5) return null;
            using (var wav = new MemoryStream(size + 44))
            using (var writer = new BinaryWriter(wav))
            {
                writer.Write(Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + size);
                writer.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
                writer.Write((short)1); writer.Write((short)1); writer.Write(SampleRate);
                writer.Write(BytesPerSecond); writer.Write((short)2); writer.Write((short)16);
                writer.Write(Encoding.ASCII.GetBytes("data")); writer.Write(size);
                var buffer = new byte[ChunkBytes];
                foreach (var part in segments)
                {
                    int count = SegmentLength(part);
                    if (count == 0) continue;
                    Marshal.Copy(part.Data, buffer, 0, count);
                    writer.Write(buffer, 0, count);
                }
                return wav.ToArray();
            }
        }

        public void Drain()
        {
            while (drained < prepared)
            {
                var header = Marshal.PtrToStructure<Header>(IntPtr.Add(headers, drained * HeaderSize));
                if ((header.Flags & HeaderDone) == 0) break;
                drained++;
                int count = SegmentLength(header);
                if (count == 0 || AudioAvailable == null) continue;
                var pcm = new byte[count];
                Marshal.Copy(header.Data, pcm, 0, count);
                AudioAvailable(pcm);
            }
        }

        private static int SegmentLength(Header segment) { return (int)(Math.Min(segment.Recorded, ChunkBytes) & ~1u); }

        private static void Check(uint code)
        {
            if (code != 0) throw new GeminiException("Chưa thu âm được. Kiểm tra mic mặc định và quyền truy cập mic của Windows (" + code + ").");
        }

        public void Dispose()
        {
            if (device != IntPtr.Zero)
            {
                waveInReset(device);
                for (int i = 0; i < prepared; i++) waveInUnprepareHeader(device, IntPtr.Add(headers, i * HeaderSize), (uint)HeaderSize);
                waveInClose(device);
                device = IntPtr.Zero;
            }
            if (headers != IntPtr.Zero) { Marshal.FreeHGlobal(headers); headers = IntPtr.Zero; }
            if (data != IntPtr.Zero) { Marshal.FreeHGlobal(data); data = IntPtr.Zero; }
        }

        [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr handle, uint id, ref Format format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr handle);
        [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr handle, IntPtr header, uint size);
        [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr handle);
    }
}

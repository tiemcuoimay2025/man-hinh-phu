using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage.Streams;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace SecondScreen
{
    internal sealed class ScreenCaptureException : Exception
    {
        public ScreenCaptureException(string message) : base(message) { }
        public ScreenCaptureException(string message, Exception inner) : base(message, inner) { }
    }

    internal sealed class ScreenRecorder : IDisposable
    {
        private const int FramesPerSecond = 15, AudioMilliseconds = 40;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();

        public void Stop() { stop.Cancel(); }
        public void Dispose() { stop.Dispose(); }

        public Task RecordAsync(Drawing.Rectangle bounds, string path, bool systemSound, bool microphone, Action ready)
        {
            return Task.Run(() => RecordOnWorkerAsync(bounds, path, systemSound, microphone, ready, stop.Token));
        }

        private static async Task RecordOnWorkerAsync(Drawing.Rectangle bounds, string path, bool systemSound,
            bool microphone, Action ready, CancellationToken cancel)
        {
            string partial = path + ".partial";
            bool created = false;
            try
            {
                using (var frames = new FrameCapture(bounds))
                using (var speakers = systemSound ? new CaptureAudio(false) : null)
                using (var mic = microphone ? new CaptureAudio(true) : null)
                using (var file = File.Open(partial, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read))
                using (var stream = file.AsRandomAccessStream())
                {
                    created = true;
                    var video = VideoEncodingProperties.CreateUncompressed(MediaEncodingSubtypes.Nv12, (uint)frames.Width, (uint)frames.Height);
                    video.FrameRate.Numerator = FramesPerSecond;
                    video.FrameRate.Denominator = 1;
                    bool hasAudio = speakers != null || mic != null;
                    var videoStream = new VideoStreamDescriptor(video);
                    var source = hasAudio ? new MediaStreamSource(videoStream,
                        new AudioStreamDescriptor(AudioEncodingProperties.CreatePcm(CaptureAudio.SampleRate, CaptureAudio.Channels, 16)))
                        : new MediaStreamSource(videoStream);
                    source.BufferTime = TimeSpan.Zero;

                    var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD720p);
                    profile.Video.Width = video.Width;
                    profile.Video.Height = video.Height;
                    profile.Video.FrameRate.Numerator = FramesPerSecond;
                    profile.Video.FrameRate.Denominator = 1;
                    profile.Video.Bitrate = 3500000;
                    if (hasAudio) { profile.Audio.SampleRate = CaptureAudio.SampleRate; profile.Audio.ChannelCount = CaptureAudio.Channels; }
                    else profile.Audio = null;

                    var clock = new Stopwatch();
                    int frame = 0, audioBlock = 0;
                    Exception failure = null;
                    var audio = new short[CaptureAudio.SampleRate * CaptureAudio.Channels * AudioMilliseconds / 1000];
                    var bytes = new byte[audio.Length * sizeof(short)];
                    TypedEventHandler<MediaStreamSource, MediaStreamSourceSampleRequestedEventArgs> requested = async (sender, args) =>
                    {
                        var request = args.Request;
                        var deferral = request.GetDeferral();
                        try
                        {
                            bool isVideo = request.StreamDescriptor is VideoStreamDescriptor;
                            TimeSpan duration, timestamp;
                            if (isVideo)
                            {
                                frame = Math.Max(frame, (int)(clock.Elapsed.TotalSeconds * FramesPerSecond));
                                timestamp = TimeSpan.FromSeconds(frame / (double)FramesPerSecond);
                                duration = TimeSpan.FromSeconds(1.0 / FramesPerSecond);
                                await WaitUntilAsync(clock, timestamp, cancel).ConfigureAwait(false);
                                request.Sample = MakeSample(frames.Read(), timestamp, duration);
                                frame++;
                            }
                            else
                            {
                                timestamp = TimeSpan.FromMilliseconds(audioBlock * (double)AudioMilliseconds);
                                duration = TimeSpan.FromMilliseconds(AudioMilliseconds);
                                await WaitUntilAsync(clock, timestamp + duration, cancel).ConfigureAwait(false);
                                Array.Clear(audio, 0, audio.Length);
                                if (speakers != null) speakers.Mix(audio);
                                if (mic != null) mic.Mix(audio);
                                System.Buffer.BlockCopy(audio, 0, bytes, 0, bytes.Length);
                                request.Sample = MakeSample(bytes, timestamp, duration);
                                audioBlock++;
                            }
                        }
                        catch (OperationCanceledException) { }
                        catch (Exception error)
                        {
                            Interlocked.CompareExchange(ref failure, error, null);
                            sender.NotifyError(MediaStreamSourceErrorStatus.Other);
                        }
                        finally { deferral.Complete(); }
                    };
                    source.SampleRequested += requested;
                    try
                    {
                        var transcoder = new MediaTranscoder();
                        var prepared = await transcoder.PrepareMediaStreamSourceTranscodeAsync(source, stream, profile);
                        if (!prepared.CanTranscode) throw new ScreenCaptureException("Windows chưa mở được bộ mã hóa MP4.");
                        cancel.ThrowIfCancellationRequested();
                        if (speakers != null) speakers.Start();
                        if (mic != null) mic.Start();
                        clock.Start();
                        var saving = prepared.TranscodeAsync();
                        ready();
                        await saving;
                        if (failure != null) throw new ScreenCaptureException("Không đọc được hình hoặc âm thanh khi quay.", failure);
                        if (frame == 0) throw new ScreenCaptureException("Bản quay chưa đủ dài để lưu.");
                        await stream.FlushAsync();
                    }
                    finally { source.SampleRequested -= requested; }
                }
                File.Move(partial, path);
                created = false;
            }
            catch (OperationCanceledException) { throw; }
            catch (ScreenCaptureException) { throw; }
            catch (Exception error)
            {
                throw new ScreenCaptureException("Windows chưa ghi được video MP4.", error);
            }
            finally
            {
                if (created)
                {
                    try { File.Delete(partial); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static async Task WaitUntilAsync(Stopwatch clock, TimeSpan timestamp, CancellationToken cancel)
        {
            TimeSpan wait = timestamp - clock.Elapsed;
            if (wait > TimeSpan.FromMilliseconds(1)) await Task.Delay(wait, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
        }

        private static MediaStreamSample MakeSample(byte[] bytes, TimeSpan timestamp, TimeSpan duration)
        {
            using (var writer = new DataWriter())
            {
                writer.WriteBytes(bytes);
                var sample = MediaStreamSample.CreateFromBuffer(writer.DetachBuffer(), timestamp);
                sample.Duration = duration;
                return sample;
            }
        }

        private sealed class FrameCapture : IDisposable
        {
            private readonly Drawing.Rectangle bounds;
            private readonly Drawing.Bitmap screen, resized;
            private readonly Drawing.Graphics capture, scale;
            private readonly byte[] pixels, nv12;
            public int Width { get; private set; }
            public int Height { get; private set; }

            public FrameCapture(Drawing.Rectangle bounds)
            {
                this.bounds = bounds;
                double factor = Math.Min(1, 1920.0 / Math.Max(bounds.Width, bounds.Height));
                Width = Math.Max(8, (int)(bounds.Width * factor) & ~1);
                Height = Math.Max(8, (int)(bounds.Height * factor) & ~1);
                try
                {
                    screen = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format32bppRgb);
                    capture = Drawing.Graphics.FromImage(screen);
                    if (Width != bounds.Width || Height != bounds.Height)
                    {
                        resized = new Drawing.Bitmap(Width, Height, Imaging.PixelFormat.Format32bppRgb);
                        scale = Drawing.Graphics.FromImage(resized);
                        scale.InterpolationMode = Drawing.Drawing2D.InterpolationMode.Bilinear;
                    }
                    pixels = new byte[Width * Height * 4];
                    nv12 = new byte[Width * Height * 3 / 2];
                }
                catch { Dispose(); throw; }
            }

            public byte[] Read()
            {
                capture.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
                if (scale != null) scale.DrawImage(screen, new Drawing.Rectangle(0, 0, Width, Height));
                var bitmap = resized ?? screen;
                var locked = bitmap.LockBits(new Drawing.Rectangle(0, 0, Width, Height), Imaging.ImageLockMode.ReadOnly, Imaging.PixelFormat.Format32bppRgb);
                try
                {
                    if (locked.Stride == Width * 4) Marshal.Copy(locked.Scan0, pixels, 0, pixels.Length);
                    else
                        for (int row = 0; row < Height; row++)
                            Marshal.Copy(IntPtr.Add(locked.Scan0, row * locked.Stride), pixels, row * Width * 4, Width * 4);
                }
                finally { bitmap.UnlockBits(locked); }
                ConvertToNv12();
                return nv12;
            }

            private void ConvertToNv12()
            {
                int chroma = Width * Height;
                for (int row = 0; row < Height; row += 2)
                {
                    int first = row * Width, second = first + Width;
                    for (int col = 0; col < Width; col += 2)
                    {
                        int top = (first + col) * 4, bottom = (second + col) * 4;
                        nv12[first + col] = Luma(top);
                        nv12[first + col + 1] = Luma(top + 4);
                        nv12[second + col] = Luma(bottom);
                        nv12[second + col + 1] = Luma(bottom + 4);
                        int blue = pixels[top] + pixels[top + 4] + pixels[bottom] + pixels[bottom + 4];
                        int green = pixels[top + 1] + pixels[top + 5] + pixels[bottom + 1] + pixels[bottom + 5];
                        int red = pixels[top + 2] + pixels[top + 6] + pixels[bottom + 2] + pixels[bottom + 6];
                        nv12[chroma++] = (byte)(128 + ((-26 * red - 87 * green + 112 * blue + 512) >> 10));
                        nv12[chroma++] = (byte)(128 + ((112 * red - 102 * green - 10 * blue + 512) >> 10));
                    }
                }
            }

            private byte Luma(int i)
            {
                return (byte)(16 + ((16 * pixels[i] + 157 * pixels[i + 1] + 47 * pixels[i + 2] + 128) >> 8));
            }

            public void Dispose()
            {
                if (scale != null) scale.Dispose();
                if (resized != null) resized.Dispose();
                if (capture != null) capture.Dispose();
                if (screen != null) screen.Dispose();
            }
        }
    }
}

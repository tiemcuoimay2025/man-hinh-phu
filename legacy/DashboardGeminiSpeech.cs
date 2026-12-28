using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace SecondScreen
{
    internal static class GeminiSpeechPlayback
    {
        public static async Task PlayAsync(byte[] wav, CancellationToken cancel)
        {
            using (var stream = new InMemoryRandomAccessStream())
            {
                using (var writer = new DataWriter(stream))
                {
                    writer.WriteBytes(wav);
                    await writer.StoreAsync().AsTask(cancel);
                    writer.DetachStream();
                }
                stream.Seek(0);
                using (var source = MediaSource.CreateFromStream(stream, "audio/wav"))
                using (var player = new MediaPlayer())
                {
                    // Leave the system media keys with the music player.
                    player.CommandManager.IsEnabled = false;
                    player.AudioCategory = MediaPlayerAudioCategory.Speech;
                    var complete = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    TypedEventHandler<MediaPlayer, object> ended = (sender, args) => complete.TrySetResult(true);
                    TypedEventHandler<MediaPlayer, MediaPlayerFailedEventArgs> failed = (sender, args) => complete.TrySetResult(false);
                    player.MediaEnded += ended;
                    player.MediaFailed += failed;
                    try
                    {
                        using (cancel.Register(() =>
                        {
                            try { player.Pause(); }
                            catch (COMException) { }
                            catch (InvalidOperationException) { }
                            complete.TrySetCanceled();
                        }))
                        {
                            cancel.ThrowIfCancellationRequested();
                            player.Source = source;
                            player.Play();
                            if (!await complete.Task) throw new GeminiException("Windows chưa phát được giọng đọc Gemini.");
                        }
                    }
                    finally
                    {
                        player.MediaEnded -= ended;
                        player.MediaFailed -= failed;
                    }
                }
            }
        }
    }
}

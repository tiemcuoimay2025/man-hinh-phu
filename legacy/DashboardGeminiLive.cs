using System;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace SecondScreen
{
    internal sealed class GeminiLiveTranscription
    {
        private static readonly Uri Endpoint = new Uri("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent");
        private readonly object gate = new object();
        private readonly Queue<byte[]> audio = new Queue<byte[]>();
        private readonly SemaphoreSlim queued = new SemaphoreSlim(0);
        private readonly CancellationTokenSource stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        private bool endOfAudio, closed;
        private volatile string preview = "";
        private volatile bool connected, ending;
        public string Preview { get { return preview; } }
        public bool IsConnected { get { return connected; } }
        public Task<string> Completion { get; private set; }

        public GeminiLiveTranscription(string key, bool live = true)
        {
            if (!live)
            {
                endOfAudio = closed = true;
                queued.Dispose();
                stop.Dispose();
                Completion = Task.FromResult<string>(null);
                return;
            }
            Completion = Task.Run(() => RunAsync(key));
        }

        public void AddAudio(byte[] pcm)
        {
            lock (gate)
            {
                if (endOfAudio || closed) return;
                audio.Enqueue(pcm);
                queued.Release();
            }
        }

        public void EndAudio()
        {
            lock (gate)
            {
                if (endOfAudio || closed) return;
                endOfAudio = true;
                queued.Release();
            }
        }

        public void Cancel()
        {
            lock (gate) { if (!closed) stop.Cancel(); }
        }

        private async Task<string> RunAsync(string key)
        {
            try
            {
                using (var socket = new ClientWebSocket())
                {
                    var token = stop.Token;
                    socket.Options.SetRequestHeader("x-goog-api-key", key);
                    using (var setup = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        setup.CancelAfter(TimeSpan.FromSeconds(5));
                        await socket.ConnectAsync(Endpoint, setup.Token).ConfigureAwait(false);
                        await SendAsync(socket, @"{""setup"":{""model"":""models/gemini-transcribe-live-1"",
                            ""generationConfig"":{""responseModalities"":[""TEXT""]},
                            ""realtimeInputConfig"":{""automaticActivityDetection"":{""disabled"":true}},
                            ""inputAudioTranscription"":{""mode"":""VERBATIM""}}}", setup.Token).ConfigureAwait(false);
                        var ready = await ReceiveMessageAsync(socket, setup.Token).ConfigureAwait(false);
                        if (GeminiClient.Field(ready, "setupComplete") == null) return null;
                    }

                    connected = true;
                    var send = SendAudioAsync(socket, token);
                    var receive = ReceiveTranscriptAsync(socket, token);
                    string result = null;
                    try
                    {
                        var first = await Task.WhenAny(send, receive).ConfigureAwait(false);
                        if (first == send) await send.ConfigureAwait(false);
                        result = await receive.ConfigureAwait(false);
                    }
                    catch (Exception error) { if (!IsLiveError(error)) throw; }
                    finally { Cancel(); }
                    await ObserveAsync(Task.WhenAll(send, receive)).ConfigureAwait(false);
                    return result;
                }
            }
            catch (Exception error)
            {
                if (!IsLiveError(error)) throw;
                return null;
            }
            finally
            {
                connected = false;
                lock (gate)
                {
                    closed = true;
                    audio.Clear();
                    queued.Dispose();
                    stop.Dispose();
                }
            }
        }

        private async Task SendAudioAsync(ClientWebSocket socket, CancellationToken token)
        {
            await SendAsync(socket, @"{""realtimeInput"":{""activityStart"":{}}}", token).ConfigureAwait(false);
            while (true)
            {
                await queued.WaitAsync(token).ConfigureAwait(false);
                byte[] pcm;
                lock (gate) { pcm = audio.Count == 0 ? null : audio.Dequeue(); }
                if (pcm == null) break;
                await SendAsync(socket, @"{""realtimeInput"":{""audio"":{""mimeType"":""audio/pcm;rate=16000"",""data"":""" +
                    Convert.ToBase64String(pcm) + @"""}}}", token).ConfigureAwait(false);
            }
            ending = true;
            await SendAsync(socket, @"{""realtimeInput"":{""activityEnd"":{}}}", token).ConfigureAwait(false);
        }

        private async Task<string> ReceiveTranscriptAsync(ClientWebSocket socket, CancellationToken token)
        {
            var committed = new StringBuilder();
            string interim = "";
            while (true)
            {
                var message = await ReceiveMessageAsync(socket, token).ConfigureAwait(false);
                if (message == null) return null;
                object content = GeminiClient.Field(message, "serverContent");
                if (Equals(GeminiClient.Field(content, "interrupted"), true)) return null;
                var finalText = TranscriptText(content, "inputTranscription");
                if (!string.IsNullOrWhiteSpace(finalText))
                {
                    if (committed.Length > 0) committed.Append(' ');
                    committed.Append(finalText.Trim());
                    interim = "";
                }
                var nextInterim = TranscriptText(content, "interimInputTranscription");
                if (nextInterim != null) interim = nextInterim.Trim();
                preview = (committed.ToString() + " " + interim).Trim();
                if (ending && (Equals(GeminiClient.Field(content, "generationComplete"), true) ||
                    Equals(GeminiClient.Field(content, "turnComplete"), true)))
                    return committed.Length == 0 || interim.Length != 0 ? null : committed.ToString();
            }
        }

        private static string TranscriptText(object content, string name)
        {
            return GeminiClient.Field(GeminiClient.Field(content, name), "text") as string;
        }

        private static Task SendAsync(ClientWebSocket socket, string json, CancellationToken token)
        {
            var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(json));
            return socket.SendAsync(bytes, WebSocketMessageType.Text, true, token);
        }

        private static async Task<object> ReceiveMessageAsync(ClientWebSocket socket, CancellationToken token)
        {
            var buffer = new byte[4096];
            using (var message = new MemoryStream())
            {
                WebSocketReceiveResult result;
                do
                {
                    result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close || message.Length + result.Count > 256 * 1024)
                        return null;
                    message.Write(buffer, 0, result.Count);
                } while (!result.EndOfMessage);
                return new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            }
        }

        private static bool IsLiveError(Exception error)
        {
            return error is WebSocketException || error is IOException || error is OperationCanceledException ||
                error is ArgumentException || error is InvalidOperationException || error is System.Net.WebException ||
                error is NotSupportedException;
        }

        private static async Task ObserveAsync(Task task)
        {
            if (task == null) return;
            try { await task.ConfigureAwait(false); }
            catch (Exception error) { if (!IsLiveError(error)) throw; }
        }
    }
}

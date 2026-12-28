using System;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace SecondScreen
{
    internal delegate Task<string> GeminiCommand(GeminiReply reply, GeminiPanel panel, CancellationToken token);

    internal sealed partial class GeminiPanel : StackPanel, IDisposable
    {
        private readonly GeminiClient client = new GeminiClient();
        private bool enabled = true, voiceEnabled = true, speechEnabled = true, textTranslation = true, regionEnabled = true;
        private readonly TextBox input, answer;
        private bool askEnabled = true, liveCaptions = true;
        private readonly TextBlock status, inputHint, captionTitle, captionText, speechStatus;
        private readonly Border captionCard;
        private readonly ScrollViewer captionScroll;
        private readonly AudioLevelBars micBars;
        private readonly Button askTab, translateTab, send, region, keySettings, copy, cancel, voice, listen;
        private readonly Stopwatch speaking = new Stopwatch();
        private readonly DispatcherTimer micTimer;
        private Func<string> readKey = () => null;
        private GeminiCommand runAction;
        private Action openSettings;
        private ShortMicrophoneRecording microphone;
        private GeminiLiveTranscription liveVoice;
        private CancellationTokenSource request, speech;
        private string spokenText;
        private byte[] spokenAudio;
        private string shortcut, askDraft = "", translationDraft = "";
        private string askReply = "", translationReply = "";
        private bool translation, choosingRegion, mouseRecording, disposed, hasMicSignal, captionFinal, autoRead, speechPlaying;

        public bool IsRecording { get { return microphone != null; } }
        public bool IsEngaged { get { return IsRecording || request != null || speech != null || choosingRegion || IsKeyboardFocusWithin; } }
        public bool ReachedRecordingLimit { get { return speaking.Elapsed.TotalSeconds >= ShortMicrophoneRecording.MaximumSeconds; } }
        public event Action LayoutChanged;
        public event Action EngagementChanged;
        public event Action<bool> RegionSelectionChanged;

        public GeminiPanel()
        {
            micTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(50) };
            micTimer.Tick += (sender, args) => UpdateVoice();
            askTab = Ui.Button("Hỏi Gemini", () => { SetMode(false); FocusInput(); }, Ui.Blue);
            translateTab = Ui.Button("Dịch", () => { SetMode(true); FocusInput(); }, Ui.Blue);
            voice = Ui.Button("Giữ để nói", () => { }, Ui.Purple);
            voice.PreviewMouseLeftButtonDown += (sender, args) =>
            {
                if (StartVoice()) { mouseRecording = true; voice.CaptureMouse(); }
                args.Handled = true;
            };
            voice.PreviewMouseLeftButtonUp += (sender, args) =>
            {
                if (!mouseRecording) return;
                mouseRecording = false;
                voice.ReleaseMouseCapture();
                FinishVoice();
                args.Handled = true;
            };
            voice.LostMouseCapture += (sender, args) => { if (mouseRecording) { mouseRecording = false; Cancel(); } };
            voice.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key != Key.Space) return;
                if (!args.IsRepeat) StartVoice();
                args.Handled = true;
            };
            voice.PreviewKeyUp += (sender, args) => { if (args.Key == Key.Space) { FinishVoice(); args.Handled = true; } };

            input = NewBox();
            input.Height = 63; input.MaxLength = 12000;
            inputHint = Ui.Text("", NotchType.Label, Ui.Muted);
            inputHint.VerticalAlignment = VerticalAlignment.Top;
            inputHint.Margin = new Thickness(9, 7, 9, 0);
            inputHint.IsHitTestVisible = false;
            input.TextChanged += (sender, args) => inputHint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            input.PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
                { args.Handled = true; SubmitText(); }
            };
            answer = NewBox();
            answer.IsReadOnly = true; answer.MaxHeight = 168; answer.MinHeight = 36;
            AutomationProperties.SetName(answer, "Kết quả Gemini");
            answer.Visibility = Visibility.Collapsed;
            answer.Margin = new Thickness(0, 7, 0, 0);

            send = Ui.Button("Gửi", SubmitText, Ui.Blue, filled: true);
            region = Ui.Button("Dịch vùng", TranslateRegion, Ui.Purple);
            keySettings = Ui.Button("Thêm API key", () => { if (openSettings != null) openSettings(); }, Ui.Yellow);
            copy = Ui.Button("Sao chép", Copy, Ui.Muted);
            listen = Ui.Button("Nghe", ToggleSpeech, Ui.Purple);
            cancel = Ui.Button("Hủy", Cancel, Ui.Red);
            NotchType.ActionText(askTab, translateTab, voice, send, region, keySettings, copy, listen, cancel);
            status = Ui.Wrap("", NotchType.Caption, Ui.Muted);
            status.Margin = new Thickness(0, 6, 0, 0);
            speechStatus = Ui.Wrap("", NotchType.Caption, Ui.Muted);
            speechStatus.Margin = new Thickness(0, 4, 0, 0);
            speechStatus.Visibility = Visibility.Collapsed;
            micBars = new AudioLevelBars { Width = 63, Height = 17, ToolTip = "Tín hiệu micro" };
            captionTitle = Ui.Text("", NotchType.Caption, Ui.Green, true);
            captionText = Ui.Wrap("", NotchType.Body, Ui.Ink);
            captionText.Margin = new Thickness(0, 3, 4, 0);
            captionScroll = new ScrollViewer { Content = captionText, MaxHeight = 64,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            captionCard = new Border { Background = Ui.Inset, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Padding = new Thickness(9, 6, 9, 6), Margin = new Thickness(0, 7, 0, 0),
                Child = Ui.Vertical(Ui.Row(captionTitle, micBars), captionScroll), Visibility = Visibility.Collapsed };
            AutomationProperties.SetName(captionCard, "Lời nói được nhận dạng");

            Children.Add(Ui.Row(Ui.Horizontal(askTab, Ui.Space(6), translateTab), voice));
            Children.Add(captionCard);
            Children.Add(Ui.Space(0, 7));
            Children.Add(new Grid { Children = { input, inputHint } });
            Children.Add(Ui.Space(0, 6));
            var tools = new WrapPanel();
            foreach (var button in new[] { send, region, copy, listen, keySettings, cancel })
            {
                button.Margin = new Thickness(0, 0, 6, 3);
                tools.Children.Add(button);
            }
            Children.Add(tools);
            Children.Add(status);
            Children.Add(musicProgress);
            Children.Add(musicChoices);
            Children.Add(speechStatus);
            Children.Add(answer);
            IsKeyboardFocusWithinChanged += (sender, args) => Changed();
            ShowIdle();
        }

        private static TextBox NewBox()
        {
            return new TextBox { Background = Ui.Inset, Foreground = Ui.Ink, BorderBrush = Ui.Line, CaretBrush = Ui.Ink,
                FontFamily = Ui.AppFont, FontSize = NotchType.Body, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
                Padding = new Thickness(8, 5, 8, 5), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        public void SetFeatures(Settings options)
        {
            if (musicBusy && (!options.On(Feature.YouTube) || !options.On(Feature.GeminiActions) ||
                !options.On(Feature.MusicSearch))) Cancel();
            enabled = options.NotchOn(Feature.Gemini);
            askEnabled = enabled && options.On(Feature.Ask);
            liveCaptions = options.On(Feature.LiveCaptions);
            voiceEnabled = enabled && options.On(Feature.Voice);
            speechEnabled = enabled && options.On(Feature.Speech);
            textTranslation = enabled && options.On(Feature.Translation);
            regionEnabled = enabled && options.On(Feature.Region);
            if (!enabled || (translation && !textTranslation && !regionEnabled) ||
                (!translation && !askEnabled && liveVoice == null && request != null)) Cancel();
            if (!voiceEnabled && (IsRecording || liveVoice != null)) Cancel();
            if (!speechEnabled) StopSpeech();
            bool showTranslation = (textTranslation || regionEnabled) && (translation || (!askEnabled && !voiceEnabled));
            if (translation != showTranslation)
            {
                if (translation) translationDraft = input.Text; else askDraft = input.Text;
                translation = showTranslation;
                input.Text = translation ? translationDraft : askDraft;
            }
            RefreshControls();
        }

        public void Configure(Func<string> getKey, GeminiCommand action, Action settings, string voiceShortcut, bool readVoiceReplies)
        {
            readKey = getKey; runAction = action; openSettings = settings; shortcut = voiceShortcut;
            if (autoRead && !readVoiceReplies) StopSpeech();
            autoRead = readVoiceReplies && speechEnabled;
            if (!IsRecording && request == null && !choosingRegion) ShowIdle();
        }

        public void FocusInput() { if (input.IsEnabled) Keyboard.Focus(input); }

        public bool StartVoice()
        {
            if (!voiceEnabled || disposed || IsRecording || request != null || choosingRegion) return false;
            if (!HasKey()) return false;
            StopSpeech();
            SetMode(false);
            try
            {
                microphone = new ShortMicrophoneRecording();
                liveVoice = new GeminiLiveTranscription(readKey(), liveCaptions);
                microphone.AudioAvailable += ReceiveAudio;
                hasMicSignal = captionFinal = false;
                micBars.Clear();
                speaking.Restart();
                micTimer.Start();
                ShowCaption("Đang nghe", liveCaptions ? "Đang kết nối phụ đề trực tiếp…" : "Thả để gửi.");
                ShowStatus("", Ui.Muted);
                RefreshControls();
                return true;
            }
            catch (GeminiException error) { ShowStatus(error.Message, Ui.Red); return false; }
        }

        public async void FinishVoice()
        {
            if (!IsRecording) return;
            var recording = microphone;
            var session = liveVoice;
            microphone = null;
            StopVoiceMeter();
            try
            {
                byte[] wav;
                try { wav = recording.Finish(); }
                finally { recording.Dispose(); }
                if (wav == null)
                {
                    ShowCaption("", "");
                    ShowStatus("Giữ phím lâu hơn một chút để thu đủ câu.", Ui.Muted);
                    return;
                }
                session.EndAudio();
                await SendAsync("", wav, false, session);
            }
            catch (GeminiException error) { if (!disposed) ShowStatus(error.Message, Ui.Red); }
            finally
            {
                session.Cancel();
                liveVoice = null;
                if (!disposed)
                {
                    if (!captionFinal) ShowCaption("", "");
                    RefreshControls();
                }
            }
        }

        private void UpdateVoice()
        {
            if (!IsRecording) return;
            if (ReachedRecordingLimit) { FinishVoice(); return; }
            microphone.Drain();
            string text = liveVoice.Preview;
            string title = !hasMicSignal && speaking.Elapsed.TotalSeconds > 1.2 ? "Chưa thấy tín hiệu mic" : "Đang nghe";
            if (!liveCaptions) ShowCaption(title, "Thả để gửi.");
            else if (liveVoice.Completion.IsCompleted)
                ShowCaption(title, "Phụ đề trực tiếp gián đoạn. Lời nói sẽ được nhận dạng khi thả phím.");
            else if (text.Length > 0)
                ShowCaption(title, text);
            else
                ShowCaption(title, liveVoice.IsConnected ? "Đang chờ lời nói…" : "Đang kết nối phụ đề trực tiếp…");
        }

        private void ReceiveAudio(byte[] pcm)
        {
            liveVoice.AddAudio(pcm);
            if (!IsRecording) return;
            int peak = 0;
            for (int i = 0; i < pcm.Length; i += 2)
                peak = Math.Max(peak, Math.Abs((int)(short)(pcm[i] | (pcm[i + 1] << 8))));
            hasMicSignal |= peak >= 100;
            micBars.Push(peak < 100 ? 0 : Math.Min(1, peak / 8192.0));
        }

        private void StopVoiceMeter()
        {
            micTimer.Stop();
            speaking.Stop();
            if (mouseRecording)
            {
                mouseRecording = false;
                voice.ReleaseMouseCapture();
            }
        }

        private void ShowCaption(string title, string text)
        {
            bool show = !translation && title.Length > 0;
            if (captionTitle.Text == title && captionText.Text == text && (captionCard.Visibility == Visibility.Visible) == show)
                return;
            captionTitle.Text = title;
            captionTitle.Foreground = title == "Chưa thấy tín hiệu mic" ? Ui.Yellow : Ui.Green;
            captionText.Text = text;
            captionCard.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            micBars.Visibility = IsRecording ? Visibility.Visible : Visibility.Collapsed;
            if (IsRecording) captionScroll.ScrollToBottom(); else captionScroll.ScrollToTop();
            Changed();
        }

        private void SetMode(bool translate)
        {
            if (IsRecording || request != null || choosingRegion) return;
            if (translation != translate)
            {
                StopSpeech();
                if (translation) translationDraft = input.Text; else askDraft = input.Text;
                translation = translate;
                input.Text = translation ? translationDraft : askDraft;
            }
            ShowIdle();
        }

        private void ShowIdle()
        {
            string key = readKey();
            if (string.IsNullOrEmpty(key)) ShowStatus(!translation && askEnabled ?
                "Có thể gõ lệnh nhạc. Thêm API key để nói hoặc hỏi Gemini." : "Thêm Gemini API key trong Cài đặt để bắt đầu.", Ui.Muted);
            else if (translation) ShowStatus(!textTranslation ? "Khoanh vùng màn hình để dịch sang tiếng Việt." :
                !regionEnabled ? "Dán chữ để dịch sang tiếng Việt." : "Dán chữ hoặc khoanh vùng · Dịch sang tiếng Việt.", Ui.Muted);
            else if (!askEnabled) ShowStatus("Giữ nút mic để nói, thả để gửi.", Ui.Muted);
            else if (!voiceEnabled) ShowStatus("Nhấn Enter để gửi câu hỏi.", Ui.Muted);
            else ShowStatus(string.IsNullOrEmpty(shortcut) ? "Nhấn Enter để gửi hoặc giữ nút mic để nói." :
                "Enter để gửi · Giữ " + shortcut + " để nói.", Ui.Muted);
            RefreshControls();
        }

        private bool HasKey()
        {
            if (!string.IsNullOrEmpty(readKey())) return true;
            ShowStatus("Thêm Gemini API key trong Cài đặt để bắt đầu.", Ui.Yellow);
            RefreshControls();
            return false;
        }

        private async void SubmitText()
        {
            if (!enabled || !(translation ? textTranslation : askEnabled) || request != null || IsRecording || choosingRegion) return;
            string value = input.Text.Trim();
            if (value.Length == 0)
            {
                ShowStatus(translation ? "Dán nội dung cần dịch trước khi gửi." : "Nhập câu hỏi trước khi gửi.", Ui.Muted);
                FocusInput();
                return;
            }
            await SendAsync(value, null, translation);
        }

        private async void TranslateRegion()
        {
            if (!regionEnabled || request != null || IsRecording || choosingRegion || !HasKey()) return;
            StopSpeech();
            choosingRegion = true;
            RefreshControls();
            byte[] image = null;
            try
            {
                if (RegionSelectionChanged != null) RegionSelectionChanged(true);
                image = await ScreenSelection.CaptureAsync();
            }
            catch (System.ComponentModel.Win32Exception) { ShowStatus("Không đọc được ảnh từ màn hình này.", Ui.Red); }
            catch (System.Runtime.InteropServices.ExternalException) { ShowStatus("Không đọc được ảnh từ màn hình này.", Ui.Red); }
            finally
            {
                choosingRegion = false;
                if (RegionSelectionChanged != null) RegionSelectionChanged(false);
                RefreshControls();
            }
            if (image != null && !disposed && regionEnabled) await SendAsync("Dịch vùng ảnh này sang tiếng Việt.", image, true);
        }

        private async Task SendAsync(string text, byte[] attachment, bool translate, GeminiLiveTranscription voiceSession = null)
        {
            if (disposed) return;
            var direct = translate || voiceSession != null ? null : GeminiMusic.Shortcut(text);
            if (direct == null && !HasKey()) return;
            StopSpeech();
            string readAloud = null;
            if (!translate) askReply = "";
            if (!translate && voiceSession == null) ShowCaption("", "");
            var pending = new CancellationTokenSource();
            request = pending;
            ShowStatus(voiceSession != null ? "Đang hoàn tất nhận dạng lời nói…" :
                translate ? "Gemini đang dịch…" : "Đang chờ Gemini…", Ui.Blue);
            RefreshControls();
            try
            {
                string key = readKey();
                if (voiceSession != null)
                {
                    ShowCaption("Đang nhận dạng", voiceSession.Preview);
                    var finished = await Task.WhenAny(voiceSession.Completion, Task.Delay(5000, pending.Token));
                    pending.Token.ThrowIfCancellationRequested();
                    text = finished == voiceSession.Completion ? await voiceSession.Completion : null;
                    voiceSession.Cancel();
                    if (string.IsNullOrEmpty(text))
                    {
                        ShowCaption("Đang nhận dạng", "Đang đọc bản ghi từ mic…");
                        text = await client.TranscribeAsync(key, attachment, pending.Token);
                    }
                    pending.Token.ThrowIfCancellationRequested();
                    if (disposed) return;
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        ShowStatus("Chưa nhận ra lời nói. Anh giữ phím và thử nói lại.", Ui.Yellow);
                        return;
                    }
                    captionFinal = true;
                    ShowCaption("Anh đã nói", text);
                    ShowStatus("Đang chờ Gemini…", Ui.Blue);
                    attachment = null;
                }
                if (voiceSession != null) direct = GeminiMusic.Shortcut(text);
                GeminiReply reply = direct ?? await client.SendAsync(key, text, attachment, translate, pending.Token);
                if (disposed || pending.IsCancellationRequested) return;
                string value = reply.Action != null && runAction != null ? await runAction(reply, this, pending.Token) : reply.Text;
                pending.Token.ThrowIfCancellationRequested();
                if (disposed) return;
                if (translate) translationReply = value ?? ""; else askReply = value ?? "";
                bool musicAction = reply.Action != null && reply.Action.Contains("music");
                if (voiceSession != null && autoRead && !musicAction) readAloud = value;
                ShowStatus(translate ? "Bản dịch tiếng Việt" : musicAction ? "YouTube" : "Gemini", Ui.Green);
            }
            catch (GeminiException error) { if (!disposed) ShowStatus(error.Message, Ui.Red); }
            catch (HttpRequestException) { if (!disposed) ShowStatus("Chưa kết nối được Gemini. Anh thử lại sau.", Ui.Red); }
            catch (OperationCanceledException)
            {
                if (!disposed) ShowStatus(pending.IsCancellationRequested ? "Đã hủy." : "Gemini phản hồi quá lâu. Anh thử lại.", Ui.Muted);
            }
            finally
            {
                request = null;
                pending.Dispose();
                if (!disposed) RefreshControls();
            }
            if (!string.IsNullOrWhiteSpace(readAloud)) StartSpeech(readAloud);
        }

        private void ToggleSpeech()
        {
            if (speech == null) StartSpeech(answer.Text);
            else { StopSpeech(); RefreshControls(); }
        }

        private async void StartSpeech(string text)
        {
            if (!speechEnabled || disposed || speech != null || request != null || IsRecording || choosingRegion || string.IsNullOrWhiteSpace(text)) return;
            var pending = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            speech = pending;
            SetSpeechStatus("", Ui.Muted);
            try
            {
                if (spokenText != text || spokenAudio == null)
                {
                    SetSpeechStatus("Gemini đang tạo giọng đọc…", Ui.Muted);
                    RefreshControls();
                    byte[] wav = await client.SynthesizeAsync(readKey(), text, pending.Token);
                    pending.Token.ThrowIfCancellationRequested();
                    spokenText = text;
                    spokenAudio = wav;
                }
                speechPlaying = true;
                SetSpeechStatus("", Ui.Muted);
                RefreshControls();
                await GeminiSpeechPlayback.PlayAsync(spokenAudio, pending.Token);
            }
            catch (GeminiException error) { if (speech == pending) SetSpeechStatus(error.Message, Ui.Yellow); }
            catch (HttpRequestException) { if (speech == pending) SetSpeechStatus("Chưa kết nối được dịch vụ giọng đọc Gemini.", Ui.Yellow); }
            catch (COMException) { if (speech == pending) SetSpeechStatus("Windows chưa phát được giọng đọc Gemini.", Ui.Yellow); }
            catch (OperationCanceledException) { if (speech == pending) SetSpeechStatus("Giọng đọc chưa sẵn sàng. Anh thử bấm Nghe lại.", Ui.Yellow); }
            finally
            {
                if (speech == pending)
                {
                    speech = null;
                    speechPlaying = false;
                    if (!disposed) RefreshControls();
                }
                pending.Dispose();
            }
        }

        private void StopSpeech()
        {
            var pending = speech;
            speech = null;
            speechPlaying = false;
            if (pending != null) pending.Cancel();
            SetSpeechStatus("", Ui.Muted);
        }

        private void SetSpeechStatus(string text, System.Windows.Media.Brush brush)
        {
            speechStatus.Text = text;
            speechStatus.Foreground = brush;
            speechStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void Cancel()
        {
            if (request != null) request.Cancel();
            if (liveVoice != null) liveVoice.Cancel();
            if (microphone != null)
            {
                microphone.Dispose(); microphone = null;
                liveVoice = null;
                StopVoiceMeter();
            }
            if (!captionFinal) ShowCaption("", "");
            ShowStatus("Đã hủy.", Ui.Muted);
            RefreshControls();
        }

        public void CancelVoice()
        {
            if (IsRecording || (request != null && (liveVoice != null || musicBusy))) Cancel();
            if (speech != null) { StopSpeech(); RefreshControls(); }
        }

        private void Copy()
        {
            if (answer.Text.Length == 0) return;
            try { Clipboard.SetText(answer.Text); ShowStatus("Đã sao chép.", Ui.Green); }
            catch (System.Runtime.InteropServices.ExternalException) { ShowStatus("Windows đang bận sử dụng clipboard.", Ui.Red); }
        }

        private void RefreshControls()
        {
            bool busy = IsRecording || choosingRegion || request != null;
            askTab.IsEnabled = translateTab.IsEnabled = !busy;
            askTab.Foreground = translation ? Ui.Muted : Ui.Blue;
            translateTab.Foreground = translation ? Ui.Blue : Ui.Muted;
            input.IsEnabled = send.IsEnabled = !busy;
            inputHint.Text = translation ? "Dán văn bản anh muốn dịch…" : "Hỏi Gemini hoặc gõ “Mở YouTube bài Nơi này có anh”…";
            AutomationProperties.SetName(input, translation ? "Văn bản cần dịch" : "Câu hỏi Gemini");
            send.Content = translation ? "Dịch văn bản" : "Gửi";
            translateTab.Visibility = textTranslation || regionEnabled ? Visibility.Visible : Visibility.Collapsed;
            askTab.Visibility = askEnabled || voiceEnabled ? Visibility.Visible : Visibility.Collapsed;
            ((Grid)input.Parent).Visibility = send.Visibility = (translation ? textTranslation : askEnabled) ? Visibility.Visible : Visibility.Collapsed;
            region.Visibility = translation && regionEnabled ? Visibility.Visible : Visibility.Collapsed;
            region.IsEnabled = !busy;
            // Keep the pressed mic button enabled so WPF can deliver its release event.
            voice.Visibility = translation || !voiceEnabled ? Visibility.Collapsed : Visibility.Visible;
            voice.IsEnabled = !busy || IsRecording;
            voice.Content = IsRecording ? "Thả để gửi" : "Giữ để nói";
            captionCard.Visibility = voiceEnabled && !translation && captionTitle.Text.Length != 0 ? Visibility.Visible : Visibility.Collapsed;
            cancel.Visibility = IsRecording || request != null ? Visibility.Visible : Visibility.Collapsed;
            keySettings.Visibility = !busy && string.IsNullOrEmpty(readKey()) ? Visibility.Visible : Visibility.Collapsed;
            string value = translation ? translationReply : askReply;
            if (answer.Text != value) answer.Text = value;
            copy.Visibility = listen.Visibility = answer.Visibility = value.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!speechEnabled) listen.Visibility = Visibility.Collapsed;
            listen.IsEnabled = !busy;
            listen.Content = speech == null ? (spokenText == value ? "Nghe lại" : "Nghe") : speechPlaying ? "Dừng đọc" : "Hủy đọc";
            listen.ToolTip = speech == null ? "Nghe Gemini đọc kết quả" : speechPlaying ? "Dừng phát giọng đọc" : "Hủy tạo giọng đọc";
            Changed();
        }

        private void ShowStatus(string message, System.Windows.Media.Brush brush)
        {
            status.Text = message;
            status.Foreground = brush;
            status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Changed();
        }

        private void Changed()
        {
            if (LayoutChanged != null) LayoutChanged();
            if (EngagementChanged != null) EngagementChanged();
        }

        public void Dispose()
        {
            disposed = true;
            StopSpeech();
            StopVoiceMeter();
            if (request != null) request.Cancel();
            if (liveVoice != null) liveVoice.Cancel();
            if (microphone != null) microphone.Dispose();
            microphone = null;
        }
    }
}

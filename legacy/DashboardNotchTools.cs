using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace SecondScreen
{
    internal sealed class NotchTools : StackPanel, IDisposable
    {
        internal const string ToolsIcon = "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z";
        private const string CameraIcon = "M3,7 H7 L9,4 H15 L17,7 H21 V20 H3 Z M12,9 A4,4 0 1 0 12,17 A4,4 0 1 0 12,9";
        private const string RecordIcon = "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3";
        private const string FolderIcon = "M3,6 H10 L12,8 H21 V19 H3 Z";
        private const string RegionIcon = "M7,3 V17 H21 M3,7 H17 V21";
        internal static readonly string[] PaletteNames = { "Cực quang", "Hoàng hôn", "Băng lam" };
        private static readonly Color[][] Palettes = {
            new[] { Color.FromRgb(73, 220, 242), Color.FromRgb(139, 116, 252), Color.FromRgb(246, 108, 183) },
            new[] { Color.FromRgb(255, 194, 107), Color.FromRgb(245, 115, 121), Color.FromRgb(234, 93, 179) },
            new[] { Color.FromRgb(111, 245, 196), Color.FromRgb(56, 207, 231), Color.FromRgb(108, 149, 255) }
        };

        private readonly UniformGrid launchGrid = new UniformGrid { Columns = 3 };
        private readonly Button monitor, screenshotFull, screenshotRegion, recordFull, recordRegion, stop;
        private readonly CheckBox systemSound, microphone;
        private readonly Grid captureGrid;
        private readonly Border screenshotCard, recordingCard;
        private readonly TextBlock status, launchError;
        public Border QuickLaunchCard { get; private set; }
        private readonly Action collapse;
        private readonly DispatcherTimer elapsedTimer;
        private readonly Stopwatch elapsed = new Stopwatch();
        private Settings settings = new Settings();
        private Action save = () => { };
        private string captureDevice;
        private bool syncing, preparing, stopping, disposed;
        private ScreenRecorder recorder;
        private Task recording;
        public bool IsRecording { get { return recorder != null; } }
        public bool IsStopping { get { return stopping; } }
        public string RecordingLabel { get { return stopping ? "Đang lưu" : elapsed.IsRunning ? "Đang quay" : "Chuẩn bị quay"; } }
        public string RecordingTime { get { return elapsed.Elapsed.ToString(elapsed.Elapsed.TotalHours >= 1 ? @"h\:mm\:ss" : @"mm\:ss", CultureInfo.InvariantCulture); } }
        public event Action LayoutChanged, RecordingChanged;
        public event Action<bool> CaptureOverlayChanged;
        private readonly DisplayChoices monitorChoices = new DisplayChoices(true) { Margin = new Thickness(0, 6, 0, 0) };

        public NotchTools(Action collapse)
        {
            this.collapse = collapse;
            launchError = Ui.Wrap("", NotchType.Caption, Ui.Yellow);
            launchGrid.Margin = new Thickness(0, 5, 0, 0);
            QuickLaunchCard = Ui.Well(Ui.Vertical(Ui.Text("Mở nhanh", NotchType.Section, Ui.Ink, true),
                launchGrid, launchError), new Thickness(9));

            monitor = Ui.Button("Màn hình chính", ChooseMonitor, Ui.Blue);
            Children.Add(Ui.Row(Ui.Text("Màn hình chụp và quay", NotchType.Label, Ui.Muted), monitor));
            Children.Add(monitorChoices);
            Children.Add(Ui.Space(0, 6));

            screenshotFull = CaptureButton(Ui.MonitorIcon, "Toàn màn", () => Capture(false, false), Ui.Blue);
            screenshotRegion = CaptureButton(RegionIcon, "Chọn vùng", () => Capture(false, true), Ui.Blue);
            recordFull = CaptureButton(Ui.MonitorIcon, "Toàn màn", () => Capture(true, false), Ui.Red);
            recordRegion = CaptureButton(RegionIcon, "Chọn vùng", () => Capture(true, true), Ui.Red);
            systemSound = Ui.Switch("Âm hệ thống", true);
            microphone = Ui.Switch("Micro", false);
            systemSound.FontSize = microphone.FontSize = NotchType.Label;
            stop = Ui.Button("Dừng quay", () => StopRecording(), Ui.Red);
            NotchType.ActionText(monitor, stop);
            stop.HorizontalAlignment = HorizontalAlignment.Left;
            stop.Margin = new Thickness(0, 6, 0, 0);

            captureGrid = Ui.Columns(-1, 7, -1);
            screenshotCard = Ui.Put(captureGrid, Card(CameraIcon, "Chụp ảnh", Ui.Blue, screenshotFull, screenshotRegion, false));
            recordingCard = Ui.Put(captureGrid, Card(RecordIcon, "Quay màn hình", Ui.Red, recordFull, recordRegion, true), 2);
            Children.Add(captureGrid);

            status = Ui.Wrap("", NotchType.Caption, Ui.Muted);
            status.Margin = new Thickness(1, 6, 1, 0);
            status.Visibility = Visibility.Collapsed;
            Children.Add(status);

            elapsedTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            elapsedTimer.Tick += (sender, args) => { if (RecordingChanged != null) RecordingChanged(); };
            systemSound.Checked += (sender, args) => SaveSound();
            systemSound.Unchecked += (sender, args) => SaveSound();
            microphone.Checked += (sender, args) => SaveSound();
            microphone.Unchecked += (sender, args) => SaveSound();
            IsVisibleChanged += (sender, args) =>
            {
                if (IsVisible) { RefreshMonitor(); RefreshControls(); }
                else monitorChoices.Dismiss();
            };
            RebuildLaunch();
            RefreshControls();
        }

        private Border Card(string icon, string title, Brush accent, Button full, Button region, bool video)
        {
            var folder = DynamicIsland.IconButton(FolderIcon, video ? "Mở thư mục video" : "Mở thư mục ảnh chụp",
                () => OpenFolder(video), Ui.Muted, 25);
            var actions = Ui.Columns(-1, 5, -1);
            Ui.Put(actions, full);
            Ui.Put(actions, region, 2);
            var body = Ui.Vertical(Ui.Row(Ui.Horizontal(Ui.Icon(icon, accent, 15), Ui.Space(6), Ui.Text(title, NotchType.Body, Ui.Ink, true)), folder),
                Ui.Space(0, 6), actions);
            if (video)
            {
                body.Children.Add(Ui.Space(0, 8));
                body.Children.Add(systemSound);
                body.Children.Add(Ui.Space(0, 5));
                body.Children.Add(microphone);
                body.Children.Add(stop);
            }
            return Ui.Well(body, new Thickness(8));
        }

        private static Button CaptureButton(string icon, string label, Action click, Brush accent)
        {
            var button = Ui.Button("", click, accent);
            button.MinHeight = 50;
            button.Padding = new Thickness(2, 6, 2, 6);
            button.Content = Ui.Vertical(Ui.Icon(icon, accent, 17), Ui.Space(0, 4), Ui.Text(label, NotchType.Caption, Ui.Ink, true));
            AutomationProperties.SetName(button, label);
            return button;
        }

        public void Configure(Settings value, Action saveSettings)
        {
            settings = value;
            save = saveSettings;
            bool shot = settings.On(Feature.Screenshot), video = settings.On(Feature.Recording);
            screenshotCard.Visibility = shot ? Visibility.Visible : Visibility.Collapsed;
            recordingCard.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
            captureGrid.ColumnDefinitions[0].Width = shot ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            captureGrid.ColumnDefinitions[1].Width = new GridLength(shot && video ? 7 : 0);
            captureGrid.ColumnDefinitions[2].Width = video ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            if (!IsRecording) status.Visibility = Visibility.Collapsed;
            SyncOptions();
            RebuildLaunch();
        }

        private void SyncOptions()
        {
            syncing = true;
            systemSound.IsChecked = settings.CaptureSystemSound;
            microphone.IsChecked = settings.CaptureMicrophone;
            syncing = false;
        }

        internal static int PaletteIndex(int index) { return Math.Max(0, Math.Min(Palettes.Length - 1, index)); }

        public LinearGradientBrush EdgeBrush()
        {
            return settings.NotchEdgeLight ? PaletteBrush(settings.NotchPalette) : null;
        }

        internal static LinearGradientBrush PaletteBrush(int index)
        {
            var colors = Palettes[PaletteIndex(index)];
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.1), EndPoint = new Point(1, 0.9) };
            for (int i = 0; i < colors.Length; i++) brush.GradientStops.Add(new GradientStop(colors[i], i / 2.0));
            brush.Freeze();
            return brush;
        }

        private void SaveSound()
        {
            if (syncing) return;
            settings.CaptureSystemSound = systemSound.IsChecked == true;
            settings.CaptureMicrophone = microphone.IsChecked == true;
            save();
        }

        internal bool DismissMonitor()
        {
            if (!monitorChoices.Dismiss()) return false;
            Changed();
            return true;
        }

        private Forms.Screen CaptureScreen()
        {
            return Forms.Screen.AllScreens.FirstOrDefault(item => item.DeviceName == captureDevice) ?? Forms.Screen.PrimaryScreen;
        }

        private void RefreshMonitor()
        {
            var screen = CaptureScreen();
            if (screen == null) return;
            captureDevice = screen.DeviceName;
            var display = IslandDisplay.Options(captureDevice).FirstOrDefault(item => item.Device == captureDevice);
            if (display != null) monitor.Content = display.Label;
        }

        private void ChooseMonitor()
        {
            monitorChoices.Toggle(captureDevice, choice =>
            {
                captureDevice = choice.Device;
                RefreshMonitor();
                Changed();
            }, true);
            Changed();
        }

        private void RebuildLaunch()
        {
            launchError.Visibility = Visibility.Collapsed;
            launchGrid.Children.Clear();
            foreach (var entry in QuickLaunchEditor.Presets)
                if (!(settings.QuickLaunchHidden ?? new string[0]).Contains(entry.Key)) AddLaunch(entry.Key, entry.Value);
            if (!string.IsNullOrWhiteSpace(settings.QuickLaunchTarget) && !string.IsNullOrWhiteSpace(settings.QuickLaunchName))
                AddLaunch("custom", settings.QuickLaunchName);
            QuickLaunchCard.Visibility = settings.On(Feature.QuickLaunch) && launchGrid.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddLaunch(string key, string label)
        {
            var color = key == "explorer" ? Ui.Yellow : key == "chatgpt" ? Ui.Green : Ui.Blue;
            string icon = key == "explorer" ? FolderIcon : key == "chatgpt" ? Ui.SparkIcon :
                key == "code" ? "M8,6 L3,12 L8,18 M16,6 L21,12 L16,18" :
                key == "browser" ? "M12,3 A9,9 0 1 0 12,21 A9,9 0 1 0 12,3 M3,12 H21 M12,3 Q6,12 12,21 M12,3 Q18,12 12,21" : ToolsIcon;
            var button = Ui.Button("", () => Launch(key, label), color, key == "settings" ? "Cài đặt Windows" : label);
            button.MinHeight = 30;
            button.Margin = new Thickness(0, 2, 5, 3);
            button.Padding = new Thickness(5, 6, 5, 6);
            var name = Ui.Text(label, NotchType.Label, Ui.Ink, true);
            name.MaxWidth = 91;
            button.Content = Ui.Horizontal(Ui.Icon(icon, color, 14), Ui.Space(5), name);
            AutomationProperties.SetName(button, label);
            launchGrid.Children.Add(button);
        }

        private void Launch(string key, string label)
        {
            launchError.Visibility = Visibility.Collapsed;
            try { QuickLaunchEditor.Open(key, settings.QuickLaunchTarget); collapse(); return; }
            catch (Win32Exception) { launchError.Text = "Chưa mở được " + label + "."; }
            catch (IOException) { launchError.Text = "Không tìm thấy " + label + "."; }
            launchError.Visibility = Visibility.Visible;
            Changed();
        }

        private static string OutputFolder(bool video)
        {
            var known = video ? Environment.SpecialFolder.MyVideos : Environment.SpecialFolder.MyPictures;
            var folder = Environment.GetFolderPath(known, Environment.SpecialFolderOption.Create);
            if (string.IsNullOrWhiteSpace(folder)) throw new IOException("Windows media folder unavailable");
            return Directory.CreateDirectory(Path.Combine(folder, video ? "Screen Recordings" : "Screenshots")).FullName;
        }

        private void OpenFolder(bool video)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo(OutputFolder(video)) { UseShellExecute = true })) { }
                collapse();
            }
            catch (Exception error)
            {
                if (!CaptureError(error)) throw;
                SetStatus("Chưa mở được thư mục lưu.", Ui.Yellow);
            }
        }

        private async void Capture(bool video, bool region)
        {
            if (disposed || preparing || IsRecording || !settings.NotchOn(video ? Feature.Recording : Feature.Screenshot)) return;
            preparing = true;
            RefreshControls();
            SetStatus("", Ui.Muted);
            try
            {
                if (CaptureOverlayChanged != null) CaptureOverlayChanged(true);
                Drawing.Rectangle? bounds;
                if (region) bounds = await ScreenSelection.PickAsync(video ? "Kéo để chọn vùng quay  ·  Esc để hủy" : "Kéo để chọn vùng chụp  ·  Esc để hủy");
                else
                {
                    var screen = CaptureScreen();
                    bounds = screen == null ? (Drawing.Rectangle?)null : screen.Bounds;
                    await Task.Delay(125);
                }
                if (!bounds.HasValue || disposed || !settings.NotchOn(video ? Feature.Recording : Feature.Screenshot)) return;

                string path = Path.Combine(OutputFolder(video), DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff", CultureInfo.InvariantCulture) +
                    (video ? ".mp4" : ".png"));
                if (video)
                {
                    if (CaptureOverlayChanged != null) CaptureOverlayChanged(false);
                    collapse();
                    recorder = new ScreenRecorder();
                    RefreshControls();
                    if (RecordingChanged != null) RecordingChanged();
                    recording = RunRecordingAsync(bounds.Value, path);
                }
                else
                {
                    await Task.Run(() => ScreenSelection.SavePng(bounds.Value, path));
                    bool copied = await CopyImageAsync(path);
                    SetStatus((copied ? "Đã lưu và chép ảnh · " : "Đã lưu ảnh · ") + Path.GetFileName(path), Ui.Green);
                }
            }
            catch (Exception error)
            {
                if (!CaptureError(error)) throw;
                SetStatus("Chưa chụp hoặc quay được màn hình này.", Ui.Yellow);
            }
            finally
            {
                if (CaptureOverlayChanged != null) CaptureOverlayChanged(false);
                preparing = false;
                RefreshControls();
            }
        }

        private static async Task<bool> CopyImageAsync(string path)
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Clipboard.SetImage(image); return true; }
                catch (ExternalException) { }
                await Task.Delay(50);
            }
            return false;
        }

        private async Task RunRecordingAsync(Drawing.Rectangle bounds, string path)
        {
            var active = recorder;
            try
            {
                await Task.Delay(220);
                await active.RecordAsync(bounds, path, settings.CaptureSystemSound, settings.CaptureMicrophone, () =>
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (recorder != active || stopping) return;
                        elapsed.Restart();
                        elapsedTimer.Start();
                        SetStatus("Đang quay", Ui.Red);
                        if (RecordingChanged != null) RecordingChanged();
                    })));
                SetStatus("Đã lưu video · " + Path.GetFileName(path), Ui.Green);
            }
            catch (OperationCanceledException) { SetStatus("Đã hủy quay.", Ui.Muted); }
            catch (Exception error)
            {
                if (!CaptureError(error)) throw;
                var captureError = error as ScreenCaptureException;
                SetStatus(captureError == null ? "Windows chưa lưu được video." : captureError.Message, Ui.Yellow);
            }
            finally
            {
                active.Dispose();
                elapsed.Reset();
                elapsedTimer.Stop();
                recorder = null;
                recording = null;
                stopping = false;
                RefreshControls();
                if (RecordingChanged != null) RecordingChanged();
            }
        }

        public Task StopRecording()
        {
            if (recorder == null || stopping) return recording ?? Task.FromResult(false);
            stopping = true;
            recorder.Stop();
            elapsedTimer.Stop();
            SetStatus("Đang lưu video…", Ui.Muted);
            RefreshControls();
            if (RecordingChanged != null) RecordingChanged();
            return recording ?? Task.FromResult(false);
        }

        private void RefreshControls()
        {
            bool available = !preparing && !IsRecording;
            if (!available) monitorChoices.Dismiss();
            monitor.IsEnabled = systemSound.IsEnabled = microphone.IsEnabled =
                screenshotFull.IsEnabled = screenshotRegion.IsEnabled = recordFull.IsEnabled = recordRegion.IsEnabled = available;
            stop.Visibility = IsRecording ? Visibility.Visible : Visibility.Collapsed;
            stop.IsEnabled = !stopping;
            Changed();
        }

        private static bool CaptureError(Exception error)
        {
            return error is ScreenCaptureException || error is Win32Exception || error is ExternalException ||
                error is IOException || error is UnauthorizedAccessException || error is InvalidOperationException ||
                error is ArgumentException || error is NotSupportedException;
        }

        private void SetStatus(string message, Brush color)
        {
            status.Text = message;
            status.Foreground = color;
            status.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            Changed();
        }

        private void Changed() { if (LayoutChanged != null) LayoutChanged(); }

        public void Dispose()
        {
            disposed = true;
            StopRecording();
            elapsedTimer.Stop();
        }
    }
}

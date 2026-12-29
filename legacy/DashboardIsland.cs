using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SecondScreen
{
    // Sizes in WPF device-independent units. Keep control geometry independent of text size.
    internal static class NotchType
    {
        internal const double Title = 16, Section = 13, Body = 12, Label = 11, Caption = 10.5;
        internal const double Clock = 14, Timer = 17, CompactTimer = 13;

        internal static void ActionText(params Button[] buttons)
        {
            foreach (var button in buttons)
            {
                button.FontSize = Body;
                button.MinHeight = 31;
                button.Padding = new Thickness(14, 6, 14, 6);
            }
        }
    }

    internal sealed partial class DynamicIsland : NotchFrame, IDisposable
    {
        // Same order as the toolbar, used for the direction of the slide.
        private enum IslandPage { Activity, Gemini, Controls, Notifications, Tools, Displays, Clipboard, Drop }
        private readonly ClipboardPanel clipboardPanel;
        private readonly Button clipboardButton;
        private readonly DisplayChoices displayChoices = new DisplayChoices(true);
        private IslandPage pageBeforeDisplays;
        private readonly Grid pageHost = new Grid { MinHeight = 76 };
        private bool selectingPage;
        private IslandWindow resizingWindow;

        private sealed class Notice
        {
            public string Key, Title, Detail;
            public int Priority;
            public WindowsNotice Source;
            public bool Windows { get { return Source != null; } }
        }

        private const string PlayIcon = "M8,4 L20,12 L8,20 Z";
        private const string PauseIcon = "M9,5 V19 M15,5 V19";
        private const string VolumeIcon = "M4,9 H8 L13,5 V19 L8,15 H4 Z M16,9 Q20,12 16,15 M19,6 Q25,12 19,18";
        private const string MuteIcon = "M4,9 H8 L13,5 V19 L8,15 H4 Z M17,9 L22,15 M22,9 L17,15";
        private const string UpIcon = "M6,15 L12,9 L18,15";
        private const string HomeIcon = "M3,10 L12,2.5 L21,10 V19 Q21,21 19,21 H15 V13 H9 V21 H5 Q3,21 3,19 Z";
        private const string BellIcon = "M6,10 A6,6 0 0 1 18,10 V14 L20,17 H4 L6,14 Z M10,20 H14";
        private const string ControlIcon = "M3,7 H21 M3,17 H21 M8,4 V10 M16,14 V20";
        private const double CompactHeight = 36, DefaultOpenWidth = 490;
        private readonly YouTubePane music;
        private readonly Canvas surface = new Canvas();
        private readonly Border compact, detail;
        private readonly Button alertStrip, openCenter;
        private readonly TextBlock noticeHint;
        private readonly Stopwatch lastNoticeClick = new Stopwatch();
        internal Func<WindowsNotice, bool> OpenNoticeApp = NoticeActions.OpenSender;
        internal Func<bool> OpenNoticeCenter = NoticeActions.OpenCenter;
        private readonly PixelPet compactPet = new PixelPet(27, true), headerPet = new PixelPet(24, true);
        private readonly Border grip = new Border { Width = 28, Height = 2, CornerRadius = new CornerRadius(1),
            Background = Ui.Muted, Opacity = 0.78, IsHitTestVisible = false };
        internal bool Attached { get { return options.NotchAttached; } }
        private bool browserOverlap;
        internal bool AvoidBrowserTabs { get { return options.NotchAvoidBrowserTabs; } }
        internal bool BrowserStrip { get { return browserOverlap && !opened; } }
        internal event Action<bool> PassThroughChanged;
        private bool passThrough;
        internal double RestingWidth { get { return (current != null ? 278 : hasMedia ? 246 : 206)
            + (compactPet.Visibility == Visibility.Visible ? 34 : 0); } }
        internal double RestingHeight { get { return current == null ? CompactHeight : 54; } }
        private bool PreferSlim { get { return options.NotchSlim && current == null && !notchTools.IsRecording && !DropActive &&
            !(options.On(Feature.NotchTimer) && (timerActive || timerPaused)); } }
        private bool SlimIdle { get { return BrowserStrip || PreferSlim; } }
        internal double NormalWidth { get { return PreferSlim ? 164 : RestingWidth; } }
        internal double NormalHeight { get { return PreferSlim ? (Attached ? 6 : 8) : RestingHeight; } }
        private readonly TextBlock compactTitle, compactDetail, timerValue, timerPhase, compactTime, musicTitle, musicState, alertTitle, alertDetail;
        private readonly TextBlock claudeState, codexState, geminiState;
        private readonly Button mediaToggle, previous, next, mute, timerToggle;
        private readonly Button search, displayButton, windowsButton, controlsButton, clearWindowsButton, toolsButton, stopScreenButton, geminiButton;
        private readonly Border mediaCard, timerCard, aiCard;
        internal readonly Button RefreshAiButton;
        internal event Action RefreshAiRequested;
        private bool sessionPaused;
        private readonly Grid notchVideo = new Grid { Height = 226, Visibility = Visibility.Collapsed, ClipToBounds = true };
        private readonly FrameworkElement[] providerRows;
        private readonly TextBlock emptyHome;
        private Settings options = new Settings();
        private bool MusicVisible { get { return options.On(Feature.YouTube) && options.On(Feature.NotchMusic); } }
        private readonly TextBlock islandTitle, windowsEmpty;
        private readonly FrameworkElement unreadDot;
        private readonly FrameworkElement activityPanel, windowsPanel;
        private readonly ControlCenter controlCenter;
        private readonly GeminiPanel geminiPanel;
        private readonly NotchTools notchTools;
        private readonly StackPanel windowsList;
        private readonly Image albumArt = new Image { Stretch = Stretch.UniformToFill };
        private readonly Image miniArt = new Image { Stretch = Stretch.UniformToFill };
        private readonly Border miniArtFrame;
        private readonly Meter timerMeter = new Meter(Ui.Yellow) { Height = 4 };
        private readonly Slider volume = MakeSlider(Ui.Blue, 72);
        private readonly Slider musicSeek;
        private readonly Button openQueue;
        private string announcedId, mediaGlyph, muteGlyph;
        private readonly AudioLevelBars bars = new AudioLevelBars { Width = 34, Height = 18 };
        private readonly AudioLevelBars miniBars = new AudioLevelBars(5) { Width = 22, Height = 14, Visibility = Visibility.Collapsed };
        private readonly OutputPeakMeter audioMeter = new OutputPeakMeter();
        private readonly List<Notice> queued = new List<Notice>();
        private readonly List<WindowsNotice> windowsHistory = new List<WindowsNotice>();
        private readonly DispatcherTimer closeTimer, noticeTimer, audioTimer, mediaTimer, geminiIdleTimer;
        private readonly IslandSpring widthSpring = new IslandSpring(244), heightSpring = new IslandSpring(CompactHeight);
        private readonly Stopwatch frameClock = new Stopwatch();
        private Notice current;
        private string mediaId, timerText = "", phaseText = "", clockText = "", dateText = "";
        private DateTime clockDate;
        private bool opened, rendering, suppressHover, settingVolume, timerActive, timerPaused, disposed, hasMedia;
        private bool windowsEnabled, windowsUnread;
        private IslandPage page;
        private string windowsStatus = "";
        public bool IsExpanded { get { return opened; } }
        internal bool HasWindowsToast { get { return current != null && current.Windows; } }
        internal bool ShowingWindowsHistory { get { return page == IslandPage.Notifications; } }
        internal bool ControlCenterVisible { get { return controlCenter.IsVisible && page == IslandPage.Controls; } }
        internal bool GeminiVisible { get { return geminiPanel.IsVisible && page == IslandPage.Gemini; } }
        internal bool VoiceRecording { get { return geminiPanel.IsRecording; } }
        internal bool VoiceTimeLimit { get { return geminiPanel.ReachedRecordingLimit; } }
        internal bool ScreenRecording { get { return notchTools.IsRecording; } }
        public event Action<IslandDisplay> DisplaySelected;
        public event Action ThemeRequested;
        public event Action WindowsHistoryCleared;
        public event Action RecordingChanged;

        public DynamicIsland(YouTubePane music, Action searchMusic, Action toggleTimer, Action skipTimer)
        {
            this.music = music;
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Top;
            Margin = new Thickness(0, 12, 0, 0);
            SnapsToDevicePixels = true;
            UseLayoutRounding = false; // Preserve fractional rim widths when docked.
            Child = surface;
            Panel.SetZIndex(this, 10);

            compactTitle = Ui.Text("", NotchType.Clock, Ui.Ink, true);
            compactDetail = Ui.Text("", NotchType.Caption, Ui.Muted);
            compactTime = Ui.Text("", NotchType.Label, Ui.Yellow, true);
            miniArtFrame = Artwork(miniArt, 22, 6);
            var compactIcon = Ui.Icon(Ui.ClockIcon, Ui.Yellow, 15);
            var leading = new Grid { Width = 22, Height = 22 };
            leading.Children.Add(compactIcon);
            leading.Children.Add(miniArtFrame);
            unreadDot = Ui.Dot(Ui.Blue, 5);
            unreadDot.HorizontalAlignment = HorizontalAlignment.Right;
            unreadDot.VerticalAlignment = VerticalAlignment.Top;
            unreadDot.Visibility = Visibility.Collapsed;
            leading.Children.Add(unreadDot);
            compactIcon.HorizontalAlignment = HorizontalAlignment.Center;
            var caption = Ui.Vertical(compactTitle, compactDetail);
            caption.VerticalAlignment = VerticalAlignment.Center;
            stopScreenButton = IconButton("M7,7 H17 V17 H7 Z", "Dừng quay màn hình", () => notchTools.StopRecording(), Ui.Red, 24);
            stopScreenButton.Margin = new Thickness(4, 0, 0, 0);
            stopScreenButton.Visibility = Visibility.Collapsed;
            compactPet.Margin = new Thickness(7, 0, 0, 0);
            headerPet.Margin = new Thickness(7, 0, 0, 0);
            compactPet.Choose(options.NotchPet);
            headerPet.Choose(options.NotchPet);
            compact = new Border { Background = Brushes.Transparent, Padding = new Thickness(10, 0, 11, 0), Focusable = true, Child = Ui.Row(
                Ui.Horizontal(leading, Ui.Space(7), caption), Ui.Horizontal(miniBars, compactTime, compactPet, stopScreenButton)) };
            AutomationProperties.SetName(compact, "Mở Dynamic Island");
            compact.KeyDown += (sender, args) =>
            {
                if (compact.IsKeyboardFocused && (args.Key == System.Windows.Input.Key.Enter || args.Key == System.Windows.Input.Key.Space))
                {
                    args.Handled = true;
                    if (HasWindowsToast) OpenNotification(current.Source);
                    else { suppressHover = false; Expand(); }
                }
            };
            surface.Children.Add(grip);
            surface.Children.Add(compact);

            closeTimer = CreateTimer(170, CollapseAfterLeave);
            geminiIdleTimer = CreateTimer(10000, () => { geminiIdleTimer.Stop(); CollapseAfterLeave(); });
            noticeTimer = CreateTimer(4700, AdvanceNotice);
            audioTimer = CreateTimer(52, () =>
            {
                double peak = audioMeter.Read();
                if (opened) bars.Push(peak); else miniBars.Push(peak);
            });
            mediaTimer = CreateTimer(1000, () => { if (!music.IsVisible && !music.InLibrary) music.SendMedia("snapshot"); });

            alertTitle = Ui.Text("", NotchType.Body, Ui.Ink, true);
            alertDetail = Ui.Text("", NotchType.Caption, Ui.Muted);
            alertStrip = Ui.Button("", () => { if (HasWindowsToast) OpenNotification(current.Source); }, Ui.Blue, stretch: true);
            alertStrip.Background = Ui.Inset;
            alertStrip.Padding = new Thickness(10, 6, 10, 6);
            alertStrip.Content = Ui.Horizontal(Ui.Dot(Ui.Red, 7), Ui.Space(9), Ui.Vertical(alertTitle, alertDetail));
            alertTitle.MaxWidth = DefaultOpenWidth - 78;
            alertStrip.Margin = new Thickness(0, 3, 0, 8);

            var close = IconButton(UpIcon, "Thu gọn Dynamic Island", ToggleExpanded, Ui.Muted, 26);
            search = IconButton("M10,4 A6,6 0 1 1 9.99,4 M15,15 L21,21", "Tìm nhạc YouTube (Ctrl+Alt+N)", () =>
            { Collapse(true); searchMusic(); }, Ui.Blue, 26);
            displayButton = IconButton(Ui.MonitorIcon, "Chọn màn hình cho Notch", ToggleDisplays, Ui.Blue, 26);
            windowsButton = IconButton(BellIcon, "Thông báo Windows", ToggleWindowsHistory, Ui.Blue, 26);
            windowsButton.Visibility = Visibility.Collapsed;
            controlsButton = IconButton(ControlIcon, "Trung tâm điều khiển", ToggleControlCenter, Ui.Purple, 26);
            toolsButton = IconButton(NotchTools.ToolsIcon, "Công cụ · Notch Drop, chụp và quay màn hình", ToggleTools, Ui.Blue, 26);
            var homeButton = IconButton(HomeIcon, "Trang chủ Notch (Hoạt động)", ShowHome, Ui.Purple, 28);
            geminiButton = IconButton(Ui.SparkIcon, "Gemini và Dịch", () =>
            {
                if (page == IslandPage.Gemini) ShowHome();
                else OpenGemini(true);
            }, Ui.Purple, 26);
            islandTitle = Ui.Text("Hoạt động", NotchType.Title, Ui.Ink, true);
            clipboardButton = IconButton(ClipboardPanel.Icon, "Clipboard · Lịch sử sao chép", ToggleClipboard, Ui.Green, 26);
            var toolbar = Ui.Horizontal(geminiButton, controlsButton, windowsButton, toolsButton, displayButton, clipboardButton, search, close);
            foreach (Button item in toolbar.Children) { item.Margin = new Thickness(7, 0, 0, 0); item.Width = item.Height = 30; }
            CreatePetCare();
            var petBadge = new Grid { Children = { headerPet, hungryDot } };
            var title = Ui.Row(Ui.Horizontal(homeButton, Ui.Space(8), islandTitle, petBadge), toolbar);
            musicTitle = Ui.Text("YouTube", NotchType.Body, Ui.Ink, true);
            musicState = Ui.Text("Chọn bài để phát", NotchType.Caption, Ui.Muted);
            var musicInfo = Ui.Vertical(musicTitle, musicState);
            musicInfo.VerticalAlignment = VerticalAlignment.Center;
            var mediaTitle = Ui.Columns(55, 9, -1, 38);
            Ui.Put(mediaTitle, Artwork(albumArt, 55, 9, true));
            Ui.Put(mediaTitle, musicInfo, 2);
            Ui.Put(mediaTitle, bars, 3);
            mediaTitle.Background = Brushes.Transparent;
            mediaTitle.MouseLeftButtonUp += (s,e) =>
            {
                if (!options.On(Feature.MusicSearch)) return;
                e.Handled = true;
                Collapse(true);
                searchMusic();
            };
            search.IsVisibleChanged += (s,e) => {
                mediaTitle.Cursor = search.IsVisible ? System.Windows.Input.Cursors.Hand : null;
                mediaTitle.ToolTip = search.IsVisible ? "Mở thư viện video YouTube" : null;
            };
            previous = IconButton("M7,5 V19 M19,5 L9,12 L19,19 Z", "Bài trước", () => music.SendMedia("previous"), Ui.Muted, 28);
            mediaToggle = IconButton(PlayIcon, "Phát hoặc tạm dừng", () => music.SendMedia("toggle"), Ui.Ink, 32);
            next = IconButton("M17,5 V19 M5,5 L15,12 L5,19 Z", "Bài tiếp theo", () => music.SendMedia("next"), Ui.Muted, 28);
            mute = IconButton(VolumeIcon, "Bật hoặc tắt tiếng YouTube", () => music.SendMedia("mute"), Ui.Blue, 27);
            AutomationProperties.SetName(volume, "Âm lượng YouTube");
            volume.ToolTip = "Âm lượng YouTube";
            volume.ValueChanged += (sender, args) => { if (!settingVolume) music.SetVolume((int)Math.Round(volume.Value)); };
            openQueue = IconButton(MusicControls.Queue, "Hàng đợi", () => { Collapse(true); music.ShowQueue(true); }, Ui.Blue, 30);
            musicSeek = MusicControls.SeekBar(music);
            var controls = Ui.Row(Ui.Horizontal(previous, Ui.Space(5), mediaToggle, Ui.Space(5), next, Ui.Space(10), openQueue),
                Ui.Horizontal(mute, Ui.Space(6), volume));
            mediaCard = Ui.Well(Ui.Vertical(mediaTitle, musicSeek, controls), new Thickness(9));

            timerValue = Ui.Text("", NotchType.Timer, Ui.Yellow, true);
            timerPhase = Ui.Text("", NotchType.Caption, Ui.Muted);
            timerToggle = IconButton(PlayIcon, "Bắt đầu hoặc tạm dừng Pomodoro", toggleTimer, Ui.Yellow, 29);
            var skip = IconButton("M17,5 V19 M5,5 L15,12 L5,19 Z", "Chuyển phiên Pomodoro", skipTimer, Ui.Muted, 26);
            timerCard = Ui.Well(Ui.Vertical(Ui.Row(Ui.Horizontal(Ui.Icon(Ui.ClockIcon, Ui.Yellow, 16), Ui.Space(8),
                    Ui.Vertical(Ui.Text("Pomodoro", NotchType.Body, Ui.Ink, true), timerPhase)),
                    Ui.Horizontal(timerValue, Ui.Space(9), timerToggle, Ui.Space(4), skip)), Ui.Space(0, 6), timerMeter), new Thickness(9, 7, 9, 7));

            claudeState = Ui.Text("", NotchType.Caption, Ui.Muted);
            codexState = Ui.Text("", NotchType.Caption, Ui.Muted);
            geminiState = Ui.Text("", NotchType.Caption, Ui.Muted);
            providerRows = new[] { ProviderRow("Claude Code", Ui.Orange, claudeState),
                ProviderRow("Codex", Ui.Green, codexState), ProviderRow("Antigravity", Ui.Purple, geminiState) };
            RefreshAiButton = IconButton("M20,10 A8,8 0 1 0 19,16 M20,4 V10 H14", "Làm mới hạn mức AI",
                () => { if (RefreshAiRequested != null) RefreshAiRequested(); }, Ui.Blue, 28);
            RefreshAiButton.Margin = new Thickness(9, 0, 0, 0);
            aiCard = Ui.Well(Ui.Row(Ui.Vertical(providerRows), RefreshAiButton), new Thickness(9, 7, 9, 7));
            notchTools = new NotchTools(() => Collapse(true)) { Visibility = Visibility.Collapsed };
            emptyHome = Ui.Wrap("Chọn nội dung trang chủ trong Cài đặt → Notch.", NotchType.Body, Ui.Muted);
            emptyHome.Margin = new Thickness(8, 23, 8, 5);
            emptyHome.Visibility = Visibility.Collapsed;
            activityPanel = Ui.Vertical(notchTools.QuickLaunchCard, mealCard, notchVideo, mediaCard, timerCard, aiCard, emptyHome);
            activityPanel.MinHeight = 76;
            windowsList = Ui.Vertical();
            windowsEmpty = Ui.Wrap("Chưa có thông báo Windows.", NotchType.Label, Ui.Muted);
            clearWindowsButton = Ui.Button("Xóa tất cả", DismissWindowsHistory, Ui.Red, "Xóa danh sách thông báo trên Notch");
            NotchType.ActionText(clearWindowsButton);
            clearWindowsButton.HorizontalAlignment = HorizontalAlignment.Right;
            clearWindowsButton.Margin = new Thickness(0, 0, 4, 7);
            clearWindowsButton.Visibility = Visibility.Collapsed;
            openCenter = Ui.Button("", () => OpenNotification(null), Ui.Blue, "Xem và thao tác với thông báo gốc trong Windows");
            NotchType.ActionText(openCenter);
            openCenter.Content = Ui.Horizontal(Ui.Icon("M5,6 H13 M5,6 V19 H18 V12 M12,12 L20,4 M14,4 H20 V10", Ui.Blue, 15),
                Ui.Space(6), Ui.Text("Mở trong Windows", NotchType.Body, Ui.Blue, true));
            openCenter.HorizontalAlignment = HorizontalAlignment.Left;
            openCenter.Margin = new Thickness(0, 0, 0, 7);
            AutomationProperties.SetName(openCenter, "Mở Trung tâm thông báo Windows");
            noticeHint = Ui.Wrap("", NotchType.Label, Ui.Yellow);
            noticeHint.Margin = new Thickness(4, 0, 4, 7);
            noticeHint.Visibility = Visibility.Collapsed;
            var historyScroll = new ScrollViewer { Content = windowsList, MaxHeight = 250,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            // Keep the empty page above the expanded header's fade and hit-test threshold.
            windowsEmpty.Margin = new Thickness(10, 32, 10, 32);
            windowsPanel = Ui.Vertical(Ui.Row(openCenter, clearWindowsButton), noticeHint, windowsEmpty, historyScroll);
            windowsPanel.Visibility = Visibility.Collapsed;
            controlCenter = new ControlCenter(() => { if (ThemeRequested != null) ThemeRequested(); }, () => Collapse(true));
            controlCenter.Visibility = Visibility.Collapsed;
            geminiPanel = new GeminiPanel { Visibility = Visibility.Collapsed };
            clipboardPanel = new ClipboardPanel(Fit) { Visibility = Visibility.Collapsed };
            InitializeDrop();
            foreach (var panel in new FrameworkElement[] { activityPanel, geminiPanel, controlCenter, windowsPanel, notchTools, displayChoices, clipboardPanel, dropPanel })
                pageHost.Children.Add(panel);
            detail = new Border { Width = DefaultOpenWidth, Padding = new Thickness(16, 12, 16, 14),
                Child = Ui.Vertical(title, Ui.Space(0, 11), alertStrip, pageHost), Opacity = 0, IsHitTestVisible = false };
            alertDetail.MaxWidth = DefaultOpenWidth - 78;
            // Canvas arranges detail at its natural height independent of the animated outer clip.
            detail.SizeChanged += (sender, args) =>
            {
                if (!opened || selectingPage || disposed || !args.HeightChanged) return;
                double target = Math.Max(dropHeightFloor, ExpandedHeight(args.NewSize.Height));
                if (Math.Abs(target - heightSpring.Target) < .01) return;
                heightSpring.Target = target;
                StartSpring();
            };
            controlCenter.LayoutChanged += Fit;
            geminiPanel.LayoutChanged += Fit;
            geminiPanel.EngagementChanged += ResumeGeminiDismissal;
            geminiPanel.RegionSelectionChanged += selecting => Opacity = selecting ? 0 : 1;
            notchTools.LayoutChanged += Fit;
            notchTools.CaptureOverlayChanged += selecting => Opacity = selecting ? 0 : 1;
            notchTools.RecordingChanged += () =>
            {
                if (options.NotchSlim && !opened && (heightSpring.Target < 10) != SlimIdle) Fit();
                else RenderCompact();
                UpdateAudio();
                if (RecordingChanged != null) RecordingChanged();
            };
            surface.Children.Add(detail);

            MouseEnter += (sender, args) =>
            {
                closeTimer.Stop();
                var host = Window.GetWindow(this) as IslandWindow;
                if (!opened && host != null) host.CheckBrowserTabs();
                if (!suppressHover && !BrowserStrip) Expand();
            };
            MouseLeftButtonDown += (sender, args) =>
            {
                if (HasWindowsToast && compact.IsMouseOver && !stopScreenButton.IsMouseOver && !BrowserStrip)
                {
                    args.Handled = true;
                    OpenNotification(current.Source);
                    return;
                }
                if (!opened && !BrowserStrip && !stopScreenButton.IsMouseOver) { suppressHover = false; Expand(); args.Handled = true; }
            };
            MouseLeave += (sender, args) => { suppressHover = false; if (opened) { closeTimer.Stop(); closeTimer.Start(); } };
            LostMouseCapture += (sender, args) => { if (opened && !IsMouseOver) closeTimer.Start(); };
            IsVisibleChanged += (sender, args) =>
            {
                if (!IsVisible)
                {
                    opened = false; dropHeightFloor = 0; suppressHover = false; closeTimer.Stop(); geminiIdleTimer.Stop(); mediaTimer.Stop(); StopSpring();
                    geminiPanel.CancelVoice();
                    clipboardPanel.ClosePanel();
                }
                Fit();
                UpdateAudio();
            };
            music.PlaybackChanged += UpdateMedia;
            music.PrepareVideo += OpenNotchVideo;
            music.VideoHostChanged += LibraryMoved;
            music.PlaybackIssue += ReportMusicIssue;
            LayoutHome();
            ApplyTheme();
            UpdateMedia();
            PresentNotice();
            ApplySize();
        }

        private static DispatcherTimer CreateTimer(int ms, Action tick)
        {
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (sender, args) => tick();
            return timer;
        }

        internal static Button IconButton(string icon, string name, Action click, Brush color, double width)
        {
            var button = Ui.Button("", click, color, name);
            button.Width = width; button.Height = 28;
            button.Padding = new Thickness(0);
            button.Content = Ui.Icon(icon, color, 15);
            AutomationProperties.SetName(button, name);
            return button;
        }

        private static Border Artwork(Image image, double size, double radius, bool placeholder = false)
        {
            var shell = new Border { Width = size, Height = size, Background = Ui.Control, CornerRadius = new CornerRadius(radius) };
            image.Clip = new RectangleGeometry(new Rect(0, 0, size, size), radius, radius);
            if (placeholder)
            {
                var icon = Ui.Icon(PlayIcon, Ui.Red, 16);
                icon.HorizontalAlignment = HorizontalAlignment.Center;
                shell.Child = new Grid { Children = { icon, image } };
            }
            else shell.Child = image;
            return shell;
        }

        internal static Slider MakeSlider(Brush accent, double width = double.NaN)
        {
            var slider = new Slider { Minimum = 0, Maximum = 100, Width = width, Height = 20, IsMoveToPointEnabled = true,
                VerticalAlignment = VerticalAlignment.Center, Background = Ui.Track, BorderBrush = accent, Foreground = Ui.Ink };
            slider.Template = (ControlTemplate)XamlReader.Parse(@"
                <ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
                    <ControlTemplate.Resources>
                        <ControlTemplate x:Key='Rail' TargetType='RepeatButton'>
                            <Grid Background='Transparent'><Border Background='{TemplateBinding Background}'
                                Height='4' CornerRadius='2' VerticalAlignment='Center'/></Grid>
                        </ControlTemplate>
                    </ControlTemplate.Resources>
                    <Track x:Name='PART_Track' Height='16' VerticalAlignment='Center'>
                        <Track.DecreaseRepeatButton><RepeatButton Focusable='False' Command='Slider.DecreaseLarge'
                            Template='{StaticResource Rail}' Background='{Binding BorderBrush, RelativeSource={RelativeSource AncestorType=Slider}}'/></Track.DecreaseRepeatButton>
                        <Track.Thumb><Thumb Width='11'><Thumb.Template><ControlTemplate TargetType='Thumb'>
                            <Grid Background='Transparent'><Border Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=Slider}}'
                                Height='11' CornerRadius='6' VerticalAlignment='Center'/></Grid>
                        </ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                        <Track.IncreaseRepeatButton><RepeatButton Focusable='False' Command='Slider.IncreaseLarge'
                            Template='{StaticResource Rail}' Background='{Binding Background, RelativeSource={RelativeSource AncestorType=Slider}}'/></Track.IncreaseRepeatButton>
                    </Track>
                </ControlTemplate>");
            return slider;
        }

        private static FrameworkElement ProviderRow(string name, Brush accent, TextBlock state)
        {
            return Ui.Row(Ui.Horizontal(Ui.Dot(accent, 6), Ui.Space(7), Ui.Text(name, NotchType.Label, Ui.Ink, true)), state);
        }

        public void SetTimer(string value, string phase, bool running, bool paused, double completion)
        {
            if (value == timerText && phase == phaseText && running == timerActive && paused == timerPaused) return;
            timerMeter.Set(completion);
            bool stateChanged = running != timerActive;
            bool changed = (timerActive || timerPaused) != (running || paused);
            timerText = value; phaseText = phase; timerActive = running; timerPaused = paused;
            timerValue.Text = value; timerPhase.Text = phase;
            if (stateChanged) timerToggle.Content = Ui.Icon(running ? PauseIcon : PlayIcon, Ui.Yellow, 15);
            if (changed && options.NotchSlim && !opened) { Fit(); UpdateAudio(); }
            else RenderCompact();
        }

        public void SetClock(string time, DateTime date)
        {
            if (time == clockText && date == clockDate) return;
            clockText = time;
            if (HasPet && options.PetMeals) UpdatePetMeal(DateTime.Now, true);
            if (date != clockDate)
            {
                clockDate = date;
                dateText = date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            }
            if (current == null && (!options.On(Feature.NotchTimer) || (!timerActive && !timerPaused))) RenderCompact();
        }

        public void SetAi(string claude, string codex, string gemini)
        {
            claudeState.Text = claude; codexState.Text = codex; geminiState.Text = gemini;
        }

        internal bool AllowsNotice(string key)
        {
            if (!options.NotchEnabled) return false;
            switch (key)
            {
                case "music-change": return MusicVisible;
                case "pet-meal": return HasPet && options.PetMeals;
                case "gpu-hot": return options.On(Feature.GpuAlert);
                case "ram-high": return options.On(Feature.RamAlert);
                case "cpu-high": return options.On(Feature.CpuAlert);
                case "vps": return options.On(Feature.VpsAlert);
                case "pomodoro": return options.On(Feature.TimerAlert);
                case "claude-status": case "claude-quota": return options.On(Feature.AiAlert) && options.On(Feature.Claude);
                case "codex-status": case "codex-quota": return options.On(Feature.AiAlert) && options.On(Feature.Codex);
                case "gemini-quota": return options.On(Feature.AiAlert) && options.On(Feature.Antigravity);
                default: return true;
            }
        }

        internal void Publish(string key, string title, string text, int priority)
        {
            if (disposed || Visibility != Visibility.Visible || !AllowsNotice(key)) return;
            Enqueue(new Notice { Key = key, Title = title, Detail = text, Priority = priority });
        }

        private void Enqueue(Notice notice)
        {
            if (current != null && current.Key == notice.Key)
            {
                // Windows can update the same notification while its banner is visible.
                if (notice.Windows) { current = notice; PresentNotice(); }
                return;
            }
            queued.RemoveAll(item => item.Key == notice.Key || (notice.Windows && item.Windows));
            if (current == null || notice.Priority > current.Priority)
            {
                if (current != null && current.Key != "music-change") queued.Add(current);
                current = notice;
                PresentNotice();
            }
            else queued.Add(notice);
            if (queued.Count > 8) queued.Remove(queued.OrderBy(item => item.Priority).First());
        }

        private void AdvanceNotice()
        {
            current = queued.OrderByDescending(item => item.Priority).FirstOrDefault();
            if (current != null) queued.Remove(current);
            PresentNotice();
        }

        private void PresentNotice()
        {
            noticeTimer.Stop();
            UpdateAlertVisibility();
            compact.Cursor = HasWindowsToast ? System.Windows.Input.Cursors.Hand : null;
            alertStrip.IsHitTestVisible = alertStrip.Focusable = HasWindowsToast;
            string action = HasWindowsToast ? NoticeAction(current.Source) : null;
            alertStrip.ToolTip = action;
            AutomationProperties.SetName(alertStrip, action ?? "Trạng thái");
            AutomationProperties.SetName(compact, action ?? "Mở Dynamic Island");
            if (current != null)
            {
                alertTitle.Text = current.Title;
                alertDetail.Text = current.Detail;
                alertDetail.ToolTip = current.Detail;
                noticeTimer.Interval = TimeSpan.FromMilliseconds(current.Windows || current.Key == "music-change" ? 5000 : 4700);
                noticeTimer.Start();
            }
            RenderCompact();
            Fit();
            UpdateAudio();
        }

        public void SetWindowsNoticesEnabled(bool enabled)
        {
            if (windowsEnabled == enabled) return;
            windowsEnabled = enabled;
            windowsButton.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (!enabled)
            {
                windowsStatus = "";
                ClearWindowsHistory();
                if (ShowingWindowsHistory) SelectPage(IslandPage.Activity);
            }
            Fit();
        }

        public void SetWindowsNoticeStatus(string status)
        {
            if (!windowsEnabled || windowsStatus == status) return;
            windowsStatus = status;
            if (status.Length != 0) { ClearWindowsHistory(); return; }
            RefreshWindowsHistory();
            if (opened && ShowingWindowsHistory) Fit();
        }

        private void ClearWindowsHistory()
        {
            windowsHistory.Clear();
            noticeHint.Visibility = Visibility.Collapsed;
            windowsUnread = false;
            unreadDot.Visibility = Visibility.Collapsed;
            queued.RemoveAll(item => item.Windows);
            RefreshWindowsHistory();
            if (current != null && current.Windows) AdvanceNotice();
            else if (opened && ShowingWindowsHistory) Fit();
        }

        private void DismissWindowsHistory()
        {
            if (windowsHistory.Count == 0) return;
            ClearWindowsHistory();
            if (WindowsHistoryCleared != null) WindowsHistoryCleared();
        }

        internal void AddTelegramPopup(long stamp)
        {
            if (!windowsEnabled || disposed || windowsStatus.Length != 0) return;
            if (windowsHistory.Any(n => n.PrivatePopup ? n.Time.UtcTicks == stamp :
                (n.AppId == "Telegram.TelegramDesktop" || n.App == "Telegram") &&
                Math.Abs(n.Time.UtcTicks - stamp) < TimeSpan.TicksPerSecond * 2)) return;
            AddWindowsNotice(new WindowsNotice {
                Id = 0xf0000000u | (uint)((stamp / TimeSpan.TicksPerMillisecond) & 0x0fffffff),
                Time = new DateTimeOffset(stamp, TimeSpan.Zero), App = "Telegram",
                AppId = "Telegram.TelegramDesktop", Title = "Có thông báo mới",
                Body = "Bấm để mở Telegram", PrivatePopup = true
            }, false);
        }

        public void AddWindowsNotice(WindowsNotice item, bool showToast)
        {
            if (!windowsEnabled || disposed) return;
            windowsHistory.RemoveAll(entry => entry.PrivatePopup == item.PrivatePopup && entry.Id == item.Id);
            if (!item.PrivatePopup && (item.AppId == "Telegram.TelegramDesktop" || item.App == "Telegram"))
                windowsHistory.RemoveAll(entry => entry.PrivatePopup &&
                    Math.Abs(entry.Time.UtcTicks - item.Time.UtcTicks) < TimeSpan.TicksPerSecond * 2);
            int index = windowsHistory.FindIndex(entry => entry.Time <= item.Time);
            windowsHistory.Insert(index < 0 ? windowsHistory.Count : index, item);
            if (windowsHistory.Count > 8) windowsHistory.RemoveAt(8);
            if (showToast && (!opened || !ShowingWindowsHistory))
            {
                windowsUnread = true;
                unreadDot.Visibility = Visibility.Visible;
                if (IsVisible)
                    Enqueue(new Notice { Key = "windows:" + item.Id, Title = item.Title,
                        Detail = item.Body.Length > 0 ? item.App + " · " + item.Body : item.App, Priority = 0, Source = item });
            }
            if (opened && ShowingWindowsHistory)
            {
                RefreshWindowsHistory();
                Fit();
            }
        }

        private void ShowHome()
        {
            if (page == IslandPage.Activity) return;
            SelectPage(IslandPage.Activity);
            music.SendMedia("snapshot");
            Fit();
        }

        private void ToggleWindowsHistory()
        {
            SelectPage(ShowingWindowsHistory ? IslandPage.Activity : IslandPage.Notifications);
            Fit();
        }

        internal void ToggleControlCenter()
        {
            SelectPage(page == IslandPage.Controls ? IslandPage.Activity : IslandPage.Controls);
            Fit();
        }

        internal void ToggleClipboard()
        {
            if (!options.NotchOn(Feature.ClipboardHistory) || !opened) return;
            SelectPage(page == IslandPage.Clipboard ? IslandPage.Activity : IslandPage.Clipboard);
            Fit();
        }

        internal void ToggleTools()
        {
            SelectPage(page == IslandPage.Tools ? IslandPage.Activity : IslandPage.Tools);
            Fit();
        }

        private static Visibility Shown(bool show) { return show ? Visibility.Visible : Visibility.Collapsed; }

        private static bool SpaceVisible(double space, params FrameworkElement[] elements)
        {
            bool previous = false;
            foreach (var item in elements)
            {
                if (item.Visibility != Visibility.Visible) continue;
                item.Margin = new Thickness(0, previous ? space : 0, 0, 0);
                previous = true;
            }
            return previous;
        }

        private void LayoutHome()
        {
            providerRows[0].Visibility = Shown(options.On(Feature.Claude));
            providerRows[1].Visibility = Shown(options.On(Feature.Codex));
            providerRows[2].Visibility = Shown(options.On(Feature.Antigravity));
            aiCard.Visibility = Shown(options.On(Feature.NotchAi) && SpaceVisible(4, providerRows));
            RefreshAiButton.Visibility = Shown(options.ManualAiRefresh || !options.DashboardEnabled);
            timerCard.Visibility = Shown(options.On(Feature.NotchTimer));
            mediaCard.Visibility = Shown(MusicVisible);
            bars.Visibility = Shown(options.On(Feature.Visualizer));
            emptyHome.Visibility = Shown(!SpaceVisible(7, notchTools.QuickLaunchCard, mealCard, notchVideo, mediaCard, timerCard, aiCard));
        }

        private void PlaceVideo(bool show)
        {
            music.PlaceVideo(show ? notchVideo : null, show ? surface : null);
            notchVideo.Visibility = Shown(show && !music.InLibrary);
            LayoutHome();
        }

        private void LibraryMoved()
        {
            if (disposed) return;
            if (!options.DashboardEnabled && options.NotchOn(Feature.YouTube))
            {
                notchVideo.Visibility = Shown(!music.InLibrary && music.VideoLoaded);
                LayoutHome();
                if (opened) Fit();
            }
            UpdateMediaTimer();
        }

        private void OpenNotchVideo()
        {
            if (disposed || options.DashboardEnabled || !IsVisible || !options.NotchOn(Feature.YouTube)) return;
            PlaceVideo(true);
            if (music.InLibrary) return;
            closeTimer.Stop();
            if (!opened) Expand();
            if (page != IslandPage.Activity) SelectPage(IslandPage.Activity);
            Fit();
            ApplySize();
            UpdateLayout();
            if (!IsMouseOver)
            {
                geminiIdleTimer.Interval = TimeSpan.FromSeconds(10);
                geminiIdleTimer.Start();
            }
        }

        internal void ConfigureTools(Settings settings, Action save)
        {
            options = settings;
            Margin = new Thickness(0, Attached || BrowserStrip ? 0 : 12, 0, 0);
            compactPet.Choose(settings.NotchPet);
            headerPet.Choose(settings.NotchPet);
            mealPet.Choose(settings.NotchPet);
            savePet = save;
            petFeedback.Stop();
            UpdatePetMeal(DateTime.Now, false);
            SchedulePet(true);
            notchTools.Configure(settings, save);
            PlaceVideo(!settings.DashboardEnabled && settings.NotchOn(Feature.YouTube) && music.VideoLoaded);
            geminiButton.Visibility = Shown(settings.On(Feature.Gemini) && (settings.On(Feature.Ask) || settings.On(Feature.Voice)
                || settings.On(Feature.Translation) || settings.On(Feature.Region)));
            controlsButton.Visibility = Shown(controlCenter.Configure(settings) && settings.On(Feature.Controls));
            AllowDrop = settings.NotchOn(Feature.NotchDrop);
            dropTool.Visibility = Shown(AllowDrop);
            if (!AllowDrop) { dropPanel.Reset(); if (page == IslandPage.Drop) SelectPage(IslandPage.Activity); }
            bool capture = settings.On(Feature.Screenshot) || settings.On(Feature.Recording);
            toolsButton.Visibility = Shown(capture || AllowDrop);
            for (int i = 0; i < 3; i++) notchTools.Children[i].Visibility = i == 1 ? Visibility.Collapsed : Shown(capture);
            displayButton.Visibility = Shown(settings.On(Feature.DisplayPicker));
            clipboardButton.Visibility = Shown(settings.NotchOn(Feature.ClipboardHistory));
            search.Visibility = Shown(settings.On(Feature.YouTube) && settings.On(Feature.MusicSearch));
            search.ToolTip = settings.On(Feature.MusicShortcut) ? "Tìm nhạc YouTube (Ctrl+Alt+N)" : "Tìm nhạc YouTube";
            AutomationProperties.SetName(search, (string)search.ToolTip);
            geminiPanel.SetFeatures(settings);
            queued.RemoveAll(item => !AllowsNotice(item.Key));
            if (current != null && !AllowsNotice(current.Key)) AdvanceNotice();
            if ((page == IslandPage.Gemini && geminiButton.Visibility == Visibility.Collapsed) ||
                (page == IslandPage.Controls && controlsButton.Visibility == Visibility.Collapsed) ||
                (page == IslandPage.Displays && displayButton.Visibility == Visibility.Collapsed) ||
                (page == IslandPage.Clipboard && clipboardButton.Visibility == Visibility.Collapsed) ||
                (page == IslandPage.Tools && toolsButton.Visibility == Visibility.Collapsed)) SelectPage(IslandPage.Activity);
            ApplyTheme();
            UpdateMedia();
            UpdateMediaTimer();
            Fit();
            ApplySize();
        }

        internal Task StopScreenRecording() { return notchTools.StopRecording(); }

        private void SelectPage(IslandPage next)
        {
            if(InlineFold!=null && next==IslandPage.Activity){InlineFold();return;}
            IslandPage previous = page;
            selectingPage = true;
            try
            {
                // Visibility, keyboard focus and tool refreshes can synchronously request Fit().
                // Let them finish before measuring the new page.
                if (next != IslandPage.Drop) dropHeightFloor = 0;
                if (next != IslandPage.Gemini) { expectedMusic = null; geminiPanel.CancelVoice(); }
                if (previous == IslandPage.Clipboard && next != previous) clipboardPanel.ClosePanel();
                if (previous != next) pageHost.Children[(int)previous].Visibility = Visibility.Collapsed;
                page = next;
                pageHost.Children[(int)page].Visibility = Visibility.Visible;
                if (page == IslandPage.Clipboard && !NativeHost.Test) clipboardPanel.Open();
                UpdatePage();
                pageHost.InvalidateMeasure();
            }
            finally { selectingPage = false; }
            if (previous != next && opened && detail.IsHitTestVisible)
                Ui.AnimateTab(pageHost, (int)next - (int)previous);
        }

        private void UpdatePage()
        {
            islandTitle.Text = page == IslandPage.Gemini ? "Gemini" : page == IslandPage.Controls ? "Điều khiển" :
                page == IslandPage.Drop ? "Notch Drop" : page == IslandPage.Tools ? "Công cụ" : page == IslandPage.Displays ? "Màn hình" :
                page == IslandPage.Clipboard ? "Clipboard" : ShowingWindowsHistory ? "Thông báo" : "Hoạt động";
            toolsButton.BorderBrush = page == IslandPage.Drop || page == IslandPage.Tools ? Ui.Blue : Ui.Line;
            clipboardButton.BorderBrush = page == IslandPage.Clipboard ? Ui.Green : Ui.Line;
            displayButton.BorderBrush = page == IslandPage.Displays ? Ui.Blue : Ui.Line;
            displayButton.ToolTip = page == IslandPage.Displays ? "Quay lại tab trước" : "Chọn màn hình cho Notch";
            AutomationProperties.SetName(displayButton, (string)displayButton.ToolTip);
            controlsButton.ToolTip = page == IslandPage.Controls ? "Quay lại hoạt động" : "Trung tâm điều khiển";
            AutomationProperties.SetName(controlsButton, (string)controlsButton.ToolTip);
            windowsButton.ToolTip = ShowingWindowsHistory ? "Quay lại hoạt động" : "Xem thông báo Windows";
            AutomationProperties.SetName(windowsButton, (string)windowsButton.ToolTip);
            ResumeGeminiDismissal();
            if (ShowingWindowsHistory)
            {
                windowsUnread = false;
                unreadDot.Visibility = Visibility.Collapsed;
                RefreshWindowsHistory();
            }
            UpdateAlertVisibility();
            UpdateMediaTimer();
            UpdateAudio();
        }

        public void ConfigureGemini(Func<string> key, GeminiCommand action, Action settings, string shortcut, bool autoRead)
        {
            geminiPanel.Configure(key, action, settings, shortcut, autoRead);
        }

        internal void OpenGemini(bool focusInput)
        {
            if (!options.NotchOn(Feature.Gemini)) return;
            if (!opened) Expand();
            if (!opened) return;
            SelectPage(IslandPage.Gemini);
            Fit();
            if (focusInput) Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!disposed && opened && GeminiVisible) geminiPanel.FocusInput();
            }), DispatcherPriority.Input);
        }

        internal bool StartGeminiVoice()
        {
            OpenGemini(false);
            return opened && geminiPanel.StartVoice();
        }

        internal void FinishGeminiVoice() { geminiPanel.FinishVoice(); }

        private string expectedMusic;
        private DateTime expectedMusicUntil;

        internal void ExpectMusic(string id)
        {
            expectedMusic = id;
            expectedMusicUntil = DateTime.UtcNow.AddSeconds(15);
        }

        private void ReportMusicIssue(string id, string message)
        {
            if (id == null || id != expectedMusic || DateTime.UtcNow >= expectedMusicUntil || !GeminiVisible) return;
            Dispatcher.BeginInvoke(new Action(() => {
                if (!disposed && expectedMusic == id && GeminiVisible && (music.Playback == null || !music.Playback.Playing))
                    geminiPanel.MusicResult(message + " Kiểm tra trình phát trên Dashboard.", false);
            }));
        }

        private void ShowPlayingMusic()
        {
            if (disposed || !opened || !GeminiVisible || !MusicVisible) return;
            SelectPage(IslandPage.Activity);
            Fit();
            if (!IsMouseOver)
            {
                geminiIdleTimer.Interval = TimeSpan.FromSeconds(5);
                geminiIdleTimer.Start();
            }
        }

        private void ResumeGeminiDismissal()
        {
            if(InlineChanged!=null)return;
            geminiIdleTimer.Stop();
            if (page != IslandPage.Gemini || !opened) return;
            closeTimer.Stop();
            if (!geminiPanel.IsEngaged && !IsMouseOver)
            {
                geminiIdleTimer.Interval = TimeSpan.FromSeconds(10);
                geminiIdleTimer.Start();
            }
        }

        private void UpdateAlertVisibility()
        {
            alertStrip.Visibility = current != null && !ShowingWindowsHistory ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string NoticeAction(WindowsNotice item)
        {
            return NoticeActions.Sender(item) == null ? "Mở Trung tâm thông báo Windows" : "Mở " + item.App;
        }

        private void OpenNotification(WindowsNotice item)
        {
            if (disposed || !windowsEnabled || (lastNoticeClick.IsRunning && lastNoticeClick.ElapsedMilliseconds < 550)) return;
            if (item != null && !windowsHistory.Contains(item)) return;
            lastNoticeClick.Restart();
            noticeHint.Visibility = Visibility.Collapsed;
            if ((item != null && OpenNoticeApp(item)) || OpenNoticeCenter())
            {
                closeTimer.Stop();
                if (HasWindowsToast && (item == null || current.Source == item)) AdvanceNotice();
                Collapse(true);
                return;
            }
            if (!opened) Expand();
            if (!ShowingWindowsHistory) SelectPage(IslandPage.Notifications);
            noticeHint.Text = "Chưa mở được. Nhấn " + (Environment.OSVersion.Version.Build >= 22000 ? "Win + N" : "Win + A") +
                " để xem thông báo gốc.";
            noticeHint.Visibility = Visibility.Visible;
            Fit();
        }

        private readonly Dictionary<string, Task<ImageSource>> noticeIcons = new Dictionary<string, Task<ImageSource>>();
        private async void SetNoticeIcon(Image view, WindowsNotice notice)
        {
            string id = NoticeActions.Sender(notice);
            if (id == null) return;
            try
            {
                Task<ImageSource> task;
                if (!noticeIcons.TryGetValue(id, out task))
                {
                    if (noticeIcons.Count >= 12) noticeIcons.Clear();
                    noticeIcons[id] = task = Task.Run(() => NoticeActions.ReadIcon(id));
                }
                var image = await task;
                if (image != null && !disposed) { view.Source = image; view.Visibility = Visibility.Visible; }
            }
            catch (Exception) { /* A missing icon must never hide a notification. */ }
        }

        private void RefreshWindowsHistory()
        {
            windowsList.Children.Clear();
            windowsEmpty.Text = windowsStatus.Length == 0 ? "Chưa có thông báo Windows." : windowsStatus;
            bool hasNotices = windowsHistory.Count > 0;
            windowsEmpty.Visibility = hasNotices ? Visibility.Collapsed : Visibility.Visible;
            clearWindowsButton.Visibility = hasNotices ? Visibility.Visible : Visibility.Collapsed;
            foreach (var item in windowsHistory)
            {
                var app = Ui.Text(item.App, NotchType.Caption, Ui.Blue, true);
                var time = Ui.Text(item.Time.ToLocalTime().ToString("HH:mm"), NotchType.Caption, Ui.Muted);
                var title = Ui.Text(item.Title, NotchType.Body, Ui.Ink, true);
                title.ToolTip = item.Title;
                var body = Ui.Wrap(item.Body, NotchType.Label, Ui.Muted);
                body.MaxHeight = 38;
                body.TextTrimming = TextTrimming.WordEllipsis;
                body.ToolTip = item.Body;
                body.Visibility = item.Body.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                string action = NoticeAction(item);
                var card = Ui.Button("", () => OpenNotification(item), Ui.Blue, action, stretch: true);
                card.Background = Ui.Inset;
                card.Padding = new Thickness(10, 6, 10, 6);
                card.FontWeight = FontWeights.Normal;
                var arrow = Ui.Icon("M6,18 L18,6 M7,6 H18 V17", Ui.Blue, 14);
                var logo = new Image { Width = 18, Height = 18, Margin = new Thickness(0,0,6,0), Visibility = Visibility.Collapsed };
                SetNoticeIcon(logo, item);
                var header = new DockPanel();
                DockPanel.SetDock(logo, Dock.Left);
                header.Children.Add(logo);
                header.Children.Add(app);
                card.Content = Ui.Vertical(Ui.Row(header, Ui.Horizontal(time, Ui.Space(8), arrow)), Ui.Space(0, 2), title, body);
                AutomationProperties.SetName(card, action + " · " + item.Title);
                card.Margin = new Thickness(0, 0, 4, 5);
                if (!item.PrivatePopup && NoticeActions.IsMessaging(item))
                {
                    var reply = Ui.Button("Trả lời ↗", () => OpenNotification(null), Ui.Blue,
                        "Mở Trung tâm thông báo Windows. Chọn thông báo gốc để trả lời nếu có ô nhập.");
                    reply.FontSize = NotchType.Label;
                    reply.Padding = new Thickness(8,5,8,5);
                    reply.VerticalAlignment = VerticalAlignment.Center;
                    reply.Margin = new Thickness(1,0,4,5);
                    windowsList.Children.Add(Ui.Row(card, reply));
                }
                else windowsList.Children.Add(card);
            }
        }

        private void RenderCompact()
        {
            if (compactPet.Moving && (current != null || timerActive || timerPaused || DropActive || notchTools.IsRecording))
                compactPet.StopMotion();
            bool showTimer = options.On(Feature.NotchTimer) && (timerActive || timerPaused);
            bool record = notchTools.IsRecording;
            bool showRecording = record && current == null && !showTimer;
            bool showClock = current == null && !showTimer && !showRecording;
            string idleTitle = options.On(Feature.NotchTime) ? clockText : options.On(Feature.NotchDate) ? dateText : "Màn hình phụ";
            compactTitle.Text = current != null ? current.Title : showTimer ? "Pomodoro" : showRecording ? notchTools.RecordingLabel : idleTitle;
            compactTitle.FontSize = showClock ? NotchType.Clock : NotchType.Label;
            compactTitle.Foreground = showRecording || (current != null && current.Priority >= 3) ? Ui.Red : Ui.Ink;
            compactDetail.Text = current != null ? current.Detail : !showTimer ? "" : timerPaused ? "Tạm dừng" : phaseText;
            compactDetail.Visibility = compactDetail.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            compactTime.Text = showTimer ? timerText : showRecording ? notchTools.RecordingTime : showClock && options.On(Feature.NotchTime) && options.On(Feature.NotchDate) ? dateText : "";
            if (current == null && DropActive && !record)
            {
                compactTitle.Text = "Notch Drop";
                compactTitle.FontSize = NotchType.Label;
                compactTime.Text = dropPanel.Compact;
            }
            compactTime.Foreground = showTimer ? Ui.Yellow : showRecording ? Ui.Red : Ui.Muted;
            compactTime.FontSize = current == null && showTimer ? NotchType.CompactTimer : NotchType.Label;
            compactTitle.MaxWidth = Math.Max(45, widthSpring.Target - (showTimer ? 111 : 91)
                - (compactPet.Visibility == Visibility.Visible ? 34 : 0) - (record ? 28 : 0));
            compactDetail.MaxWidth = compactTitle.MaxWidth;
            miniArtFrame.Visibility = (current == null || current.Key == "music-change") && !record && miniArt.Source != null ? Visibility.Visible : Visibility.Collapsed;
            stopScreenButton.Visibility = record ? Visibility.Visible : Visibility.Collapsed;
            stopScreenButton.IsEnabled = !notchTools.IsStopping;
            grip.Background = !BrowserStrip ? Ui.Muted : record || (current != null && current.Priority >= 3) ? Ui.Red :
                current != null || windowsUnread ? Ui.Blue : showTimer ? Ui.Yellow : Ui.Muted;
        }

        private static string DisplayTitle(YouTubePlayback playback)
        {
            return string.IsNullOrWhiteSpace(playback.Title) ? "YouTube" : playback.Title;
        }

        private void UpdateMedia()
        {
            var state = MusicVisible ? music.Playback : null;
            musicTitle.Text = state == null ? "YouTube" : DisplayTitle(state);
            musicTitle.ToolTip = musicTitle.Text;
            musicState.Text = state == null ? "Chọn bài để phát" : state.Playing ? "Đang phát" : state.State == 3 ? "Đang tải" :
                state.State == 2 ? "Tạm dừng" : "Sẵn sàng phát";
            mute.IsEnabled = volume.IsEnabled = state != null;
            mediaToggle.IsEnabled = state != null || music.CanNext || options.On(Feature.MusicSearch);
            previous.IsEnabled = music.CanPrevious;
            next.IsEnabled = music.CanNext;
            MusicControls.Position(musicSeek,state);
            openQueue.ToolTip = music.Shelf.Queue.Count == 0 ? "Hàng đợi" : "Tiếp theo · " + music.Shelf.Queue[0].Label;
            if (state != null && state.Duration > 0)
                musicState.Text += "   ·   " + MusicControls.Clock(state.Position) + " / " + MusicControls.Clock(state.Duration);
            if (mediaGlyph != (state != null && state.Playing ? PauseIcon : PlayIcon))
            {
                string action = state != null && state.Playing ? PauseIcon : PlayIcon;
                mediaToggle.Content = Ui.Icon(action, Ui.Ink, 15);
                mediaGlyph = action;
            }
            string sound = state != null && state.Muted ? MuteIcon : VolumeIcon;
            if (muteGlyph != sound) { mute.Content = Ui.Icon(sound, Ui.Blue, 15); muteGlyph = sound; }
            if (state != null && !volume.IsMouseCaptureWithin)
            {
                settingVolume = true;
                volume.Value = Math.Max(0, Math.Min(100, state.Volume));
                settingVolume = false;
            }
            string id = state == null ? null : state.VideoId;
            if (id != mediaId)
            {
                mediaId = id;
                BitmapImage bitmap = null;
                if (YouTubeLink.ValidVideoId(id))
                {
                    bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri("https://i.ytimg.com/vi/" + id + "/default.jpg");
                    bitmap.DecodePixelWidth = 120;
                    bitmap.EndInit();
                }
                albumArt.Source = miniArt.Source = bitmap;
            }
            if (state != null && state.Playing && id != null && id == expectedMusic)
            {
                expectedMusic = null;
                if (DateTime.UtcNow < expectedMusicUntil)
                {
                    geminiPanel.MusicResult("Đang phát · " + DisplayTitle(state), true);
                    if (!geminiPanel.IsEngaged) ShowPlayingMusic();
                }
            }
            if (state != null && state.Playing && id != null && announcedId != id && !string.IsNullOrWhiteSpace(state.Title))
            {
                announcedId = id;
                if ((current == null || current.Key == "music-change") && !disposed && options.NotchEnabled && Visibility == Visibility.Visible)
                {
                    current = new Notice { Key = "music-change", Title = state.Title, Detail = string.IsNullOrWhiteSpace(state.Artist) ? "YouTube" : state.Artist, Priority = 0 };
                    PresentNotice();
                }
            }
            RenderCompact();
            if (hasMedia != (state != null))
            {
                hasMedia = state != null;
                UpdateMediaTimer();
                Fit();
            }
            UpdateAudio();
        }

        private void UpdateAudio()
        {
            bool active = !sessionPaused && IsVisible && MusicVisible && options.On(Feature.Visualizer) && (opened ? page == IslandPage.Activity : !SlimIdle && current == null && !notchTools.IsRecording) && music.HasAudio;
            miniBars.Visibility = active && current == null && !notchTools.IsRecording ? Visibility.Visible : Visibility.Collapsed;
            if (active) { if (!audioTimer.IsEnabled) audioTimer.Start(); }
            else if (audioTimer.IsEnabled) { audioTimer.Stop(); audioMeter.Dispose(); bars.Clear(); miniBars.Clear(); }
        }

        private void UpdateMediaTimer()
        {
            if (!sessionPaused && IsVisible && opened && page == IslandPage.Activity && hasMedia && !music.IsVisible && !music.InLibrary) mediaTimer.Start(); else mediaTimer.Stop();
        }

        internal void PauseUpdates(bool pause)
        {
            sessionPaused = pause;
            if (pause) Collapse(false);
            SchedulePet(false);
            UpdateMediaTimer();
            UpdateAudio();
        }

        private void ToggleExpanded() { if (opened) Collapse(true); else Expand(); }

        private void ToggleDisplays()
        {
            if (!opened || displayButton.Visibility != Visibility.Visible) return;
            closeTimer.Stop();
            if (page == IslandPage.Displays) { DismissDisplayChoices(); return; }
            pageBeforeDisplays = page;
            displayChoices.Populate(options.NotchDisplay, choice =>
            {
                if (!opened || page != IslandPage.Displays) return;
                DismissDisplayChoices();
                if (choice.Device != options.NotchDisplay && DisplaySelected != null) DisplaySelected(choice);
            });
            SelectPage(IslandPage.Displays);
            Fit();
        }

        internal bool DismissDisplayChoices()
        {
            if (page == IslandPage.Clipboard && clipboardPanel.Dismiss()) return true;
            if (page == IslandPage.Tools && notchTools.DismissMonitor()) return true;
            if (page != IslandPage.Displays) return false;
            IslandPage back = pageBeforeDisplays;
            if ((back == IslandPage.Drop && !AllowDrop) || (back == IslandPage.Notifications && !windowsEnabled) ||
                (back == IslandPage.Controls && controlsButton.Visibility != Visibility.Visible) ||
                (back == IslandPage.Tools && toolsButton.Visibility != Visibility.Visible) ||
                (back == IslandPage.Clipboard && clipboardButton.Visibility != Visibility.Visible) ||
                (back == IslandPage.Gemini && geminiButton.Visibility != Visibility.Visible)) back = IslandPage.Activity;
            SelectPage(back);
            Fit();
            return true;
        }

        internal void SetBrowserOverlap(bool overlap)
        {
            if (browserOverlap == overlap || disposed) return;
            browserOverlap = overlap;
            if (!opened) { Fit(); UpdateAudio(); }
        }

        internal void Expand()
        {
            if (opened || !IsVisible) return;
            opened = true;
            SelectPage(DropActive || (page == IslandPage.Drop && dropPanel.HasFiles) ? IslandPage.Drop : notchTools.IsRecording && options.On(Feature.Recording) ? IslandPage.Tools : windowsUnread ? IslandPage.Notifications : IslandPage.Activity);
            if (page == IslandPage.Activity) music.SendMedia("snapshot");
            Fit();
            UpdateAudio();
        }

        private void CollapseAfterLeave()
        {
            closeTimer.Stop();
            if (!IsMouseOver && !IsMouseCaptureWithin && !dropPanel.Interacting && !dragHere && (page != IslandPage.Gemini || !geminiPanel.IsEngaged)) Collapse(false);
        }

        internal void Collapse(bool ignoreHover)
        {
            if(InlineFold!=null){InlineFold();return;}
            opened = false; dropHeightFloor = 0; suppressHover = ignoreHover && IsMouseOver;
            clipboardPanel.ClosePanel();
            geminiPanel.CancelVoice();
            geminiIdleTimer.Stop();
            mediaTimer.Stop();
            Fit();
            UpdateAudio();
        }

        private double ExpandedHeight(double contentHeight)
        {
            return contentHeight + Padding.Top + Padding.Bottom + BorderThickness.Top + BorderThickness.Bottom;
        }

        private void Fit()
        {
            if (selectingPage || disposed) return;
            if (InlineChanged != null) { if (opened) InlineChanged(); return; }
            if (opened)
            {
                detail.Child.InvalidateMeasure();
                detail.InvalidateMeasure();
                detail.Measure(new Size(DefaultOpenWidth, double.PositiveInfinity));
            }
            if (passThrough != BrowserStrip)
            {
                passThrough = BrowserStrip;
                Margin = new Thickness(0, Attached || BrowserStrip ? 0 : 12, 0, 0);
                if (PassThroughChanged != null) PassThroughChanged(passThrough);
            }
            widthSpring.Target = opened ? DefaultOpenWidth : BrowserStrip ? 94 : NormalWidth;
            heightSpring.Target = opened ? Math.Max(dropHeightFloor, ExpandedHeight(detail.DesiredSize.Height)) : BrowserStrip ? 3 : NormalHeight;
            RenderCompact();
            StartSpring();
        }

        private void StartSpring()
        {
            if (!IsVisible || !SystemParameters.ClientAreaAnimation)
            {
                StopSpring();
                widthSpring.Snap(widthSpring.Target); heightSpring.Snap(heightSpring.Target);
                ApplySize();
            }
            else if (!widthSpring.IsSettled || !heightSpring.IsSettled)
            {
                // Reserve the larger transparent client area once per tab change instead
                // of resizing the native window and its back buffer every frame.
                if (opened && widthSpring.IsSettled)
                {
                    resizingWindow = Window.GetWindow(this) as IslandWindow;
                    if (resizingWindow != null)
                        resizingWindow.MinHeight = Math.Ceiling(Math.Max(heightSpring.Value, heightSpring.Target) + Margin.Top);
                }
                if (rendering) return;
                rendering = true;
                frameClock.Restart();
                CompositionTarget.Rendering += Animate;
            }
        }

        private void Animate(object sender, EventArgs args)
        {
            double dt = Math.Min(0.05, frameClock.Elapsed.TotalSeconds);
            frameClock.Restart();
            bool change = widthSpring.Step(dt) | heightSpring.Step(dt, opened && widthSpring.IsSettled);
            ApplySize();
            if (!change) StopSpring();
        }

        private void StopSpring()
        {
            if (!rendering) return;
            CompositionTarget.Rendering -= Animate;
            if (resizingWindow != null)
            {
                resizingWindow.ClearValue(FrameworkElement.MinHeightProperty);
                resizingWindow = null;
            }
            frameClock.Stop();
            rendering = false;
        }

        private void ApplySize()
        {
            double bodyWidth = Math.Max(94, widthSpring.Value);
            double height = Math.Max(3, heightSpring.Value);
            double side = SetFrame(Attached || BrowserStrip, bodyWidth, height, Math.Min(23, height / 2));
            Canvas.SetLeft(compact, side);
            compact.Width = bodyWidth - 2;
            compact.Height = current == null ? CompactHeight - 2 : 52;
            Canvas.SetLeft(detail, (Width - detail.Width) / 2 - BorderThickness.Left - Padding.Left);
            double blend = Math.Max(0, Math.Min(1, (Height - 65) / 65));
            bool strip = Height < 22;
            grip.Visibility = strip ? Visibility.Visible : Visibility.Collapsed;
            grip.Height = BrowserStrip ? 1.5 : 2;
            Canvas.SetLeft(grip, (Width - grip.Width) / 2 - BorderThickness.Left - Padding.Left);
            Canvas.SetTop(grip, (Height - grip.Height) / 2 - BorderThickness.Top - Padding.Top);
            compact.Opacity = (1 - blend) * Math.Min(1, Math.Max(0, (Height - 22) / 14));
            detail.Opacity = blend;
            detail.Visibility = opened || blend > 0 ? Visibility.Visible : Visibility.Hidden;
            compact.Visibility = !strip && blend < 1 ? Visibility.Visible : Visibility.Hidden;
            compact.IsHitTestVisible = (!opened || HasWindowsToast) && blend < .5;
            detail.IsHitTestVisible = opened && blend > .5;
        }

        public void ApplyTheme()
        {
            var accent = notchTools.EdgeBrush();
            var top = Ui.IsLight ? Color.FromRgb(250, 251, 253) : Color.FromRgb(12, 12, 15);
            var bottom = Ui.IsLight ? Color.FromRgb(229, 235, 245) : Color.FromRgb(3, 3, 5);
            if (accent != null && !Ui.IsLight)
            {
                var tint = accent.GradientStops[1].Color;
                top = Color.FromRgb((byte)(10 + tint.R / 19), (byte)(10 + tint.G / 19), (byte)(13 + tint.B / 16));
            }
            Background = new LinearGradientBrush(top, bottom, 80);
            BorderBrush = (Brush)accent ?? (Ui.IsLight ? Ui.Line : new SolidColorBrush(Color.FromRgb(48, 50, 57)));
            double rim = accent == null ? 0.5 : 0.75;
            BorderThickness = new Thickness(rim, Attached ? 0 : rim, rim, rim);
            Padding = BorderThickness; // Keep the original content inset with the thinner rim.
            miniBars.Accent = accent;
            miniBars.InvalidateVisual();
            controlCenter.ApplyTheme();
        }

        public void Dispose()
        {
            disposed = true;
            dragCleanup.Stop();
            music.PlaybackChanged -= UpdateMedia;
            music.PrepareVideo -= OpenNotchVideo;
            music.VideoHostChanged -= LibraryMoved;
            music.PlaybackIssue -= ReportMusicIssue;
            StopSpring();
            closeTimer.Stop(); noticeTimer.Stop(); audioTimer.Stop(); mediaTimer.Stop(); geminiIdleTimer.Stop();
            compactPet.Choose(0);
            headerPet.Choose(0);
            mealPet.Choose(0);
            playTimer.Stop();
            petFeedback.Stop();
            clipboardPanel.ClosePanel();
            dropPanel.Reset();
            controlCenter.Dispose();
            notchTools.Dispose();
            geminiPanel.Dispose();
            audioMeter.Dispose();
        }
    }

    // Adapted from GhostyNav's MIT-licensed Spring.cs for the .NET Framework compiler.
    // Copyright (c) 2026 GhostyNav contributors. See GhostyNav-LICENSE.txt.
    internal sealed class IslandSpring
    {
        public double Value, Target;
        private double velocity;
        public bool IsSettled { get { return velocity == 0 && Value == Target; } }
        public IslandSpring(double value) { Snap(value); }
        public void Snap(double value) { Value = Target = value; velocity = 0; }

        public bool Step(double dt, bool resizePage = false)
        {
            if (IsSettled) return false;
            if (resizePage)
            {
                // Exact critically damped response. Retarget from the current position without
                // overshooting the shorter page or coasting away after a rapid reversal.
                const double rate = 39;
                double offset = Value - Target;
                if (offset * velocity > 0 || Math.Abs(velocity) > rate * Math.Abs(offset)) velocity = 0;
                double decay = Math.Exp(-rate * dt);
                double slope = velocity + rate * offset;
                Value = Target + (offset + slope * dt) * decay;
                velocity = (velocity - rate * slope * dt) * decay;
                if (Math.Abs(Value - Target) < .15) { Snap(Target); return false; }
                return true;
            }
            while (dt > 0)
            {
                double step = Math.Min(dt, 1.0 / 240);
                velocity += (-440 * (Value - Target) - 32 * velocity) * step;
                Value += velocity * step;
                dt -= step;
            }
            // Stop once even the remaining spring energy cannot move the edge by a visible pixel.
            double remaining = Value - Target;
            if (remaining * remaining + velocity * velocity / 440 >= .12 * .12) return true;
            Snap(Target);
            return false;
        }
    }
}

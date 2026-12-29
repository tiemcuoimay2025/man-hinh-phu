using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;
using Forms = System.Windows.Forms;

[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

namespace SecondScreen
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length==0){
                string launcher=StartupRegistration.Launcher;
                if(File.Exists(launcher))using(System.Diagnostics.Process.Start(launcher)){}
                return;
            }
            if (args.Length >= 3 && args[0] == "--native") { NativeHost.Run(args); return; }
            if (args.Length == 1 && args[0] == "--remove-owned-startup")
            {
                try { new StartupRegistration().RemoveIfOwned(); }
                catch (Exception error) { if (!StartupRegistration.IsAccessError(error)) throw; }
                return;
            }
            if (args.Length == 1 && args[0] == "--claude-statusline")
            {
                Usage.CaptureClaude(Console.In, Console.Out);
                return;
            }
            if (args.Length == 2 && args[0] == "--verify-claude-cli")
            {
                var read = ClaudeCli.Read();
                File.WriteAllLines(args[1], new[] { "status=" + read.Status,
                    "five_remaining=" + (read.Snapshot == null || read.Snapshot.Five == null ? "" : read.Snapshot.Five.Remaining.ToString()),
                    "week_remaining=" + (read.Snapshot == null || read.Snapshot.Week == null ? "" : read.Snapshot.Week.Remaining.ToString()) });
                return;
            }
            bool verify = args.Length == 2 && args[0] == "--verify";
            bool setupVps = args.Length == 1 && args[0] == "--vps-setup";
            bool setupClaude = args.Length == 1 && args[0] == "--claude-setup";
            string openYouTube = args.Length == 2 && args[0] == "--open-youtube" && YouTubeLink.Parse(args[1]) != null ? args[1] : null;
            bool owned;
            using (var instance = new Mutex(true, @"Local\ManHinhPhuDashboard", out owned))
            {
                if (!owned && !verify)
                {
                    string eventName = setupVps ? Dashboard.VpsSetupEvent : setupClaude ? Dashboard.ClaudeSetupEvent : Dashboard.ReopenEvent;
                    try { using (var signal = EventWaitHandle.OpenExisting(eventName)) signal.Set(); }
                    catch (WaitHandleCannotBeOpenedException) { }
                    return;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.Run(new Dashboard(verify ? args[1] : null, setupVps, setupClaude, openYouTube));
            }
        }
    }

    internal sealed partial class Dashboard : Window
    {
        internal const string ReopenEvent = @"Local\ManHinhPhuShowDashboard";
        internal const string VpsSetupEvent = @"Local\ManHinhPhuSetupVps";
        internal const string ClaudeSetupEvent = @"Local\ManHinhPhuSetupClaude";
        private const int MusicHotKeyId = 1, VoiceHotKeyId = 2, HotKeyMessage = 0x0312, VoiceKey = 0x47;
        private const uint Alt = 0x0001, Control = 0x0002, Shift = 0x0004, NoRepeat = 0x4000;
        private const double CanvasWidth = 810, CanvasHeight = 1440;
        private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
        private readonly Grid surface, dashboardRoot;
        private readonly Settings settings;
        private readonly string verificationPath;
        private readonly bool setupVpsOnStart;
        private readonly bool setupClaudeOnStart;
        private readonly string openYouTubeOnStart;
        private readonly MachineMonitor machine = new MachineMonitor();
        private readonly OracleTunnel oracleTunnel = new OracleTunnel();
        private readonly DispatcherTimer timer, voiceTimer;
        private readonly Button fullscreenButton, screenButton, timerButton, themeButton;
        private readonly YouTubePane music;
        private readonly DynamicIsland island;
        private readonly WindowsNotices windowsNotices;
        private IslandWindow islandWindow;
        private readonly Dictionary<string, int> warningSamples = new Dictionary<string, int>();
        private int missedVpsSamples;
        private string lastClaudeNotice;
        private YouTubeSearchWindow musicSearch;
        private QuickMusic quickMusic;
        private string lastMusicSearch;
        private readonly TextBlock screenCaption, date, weekday, lunarDate, dayPercent, city, dayPart;
        private readonly ClockText clock, seconds, timeRemaining;
        private readonly TextBlock temperature, weatherDescription, highLow, humidity, wind, uv, weatherStatus;
        private readonly TextBlock timerStatus, timerRound, aiUpdated, refreshLabel;
        private readonly Button refreshAi;
        private readonly TextBlock computerStatus, disk, networkDown, networkUp, uptime, fan;
        private readonly TextBlock vpsStatus, vpsName, vpsCpu, vpsRam, vpsDisk, vpsRx, vpsTx, vpsLatency, vpsHint, vpsCores;
        private readonly FrameworkElement[] dots = new FrameworkElement[4];
        private readonly Meter dayMeter, diskMeter, vpsRamMeter, vpsDiskMeter;
        private readonly Provider claude, codex, gemini;
        private readonly Readout[] readouts;
        private readonly ContentControl weatherIcon;
        private readonly Sparkline vpsChart;
        private readonly WrapPanel vpsServices;
        private string activeScreen;
        private bool fullscreen, waitingForSecondary, closing, machineBusy, codexBusy, weatherBusy, vpsBusy;
        private DateTime nextMachine, nextWeather, nextCodex, nextVps;
        private Rect windowedBounds;
        private DateTime displayedLunarDay;
        private Forms.NotifyIcon tray;
        private Forms.ToolStripMenuItem toggleTrayItem, traySearch;
        private IntPtr musicHotKeyWindow, voiceHotKeyWindow;
        private bool voiceWithShift;
        private EventWaitHandle reopen, vpsSetup, claudeSetup;
        private RegisteredWaitHandle reopenRegistration, vpsSetupRegistration, claudeSetupRegistration;
        private bool exitRequested, agyBusy, vpsSetupOpen, claudeCliBusy, finishingScreenRecording;
        private DateTime nextAgy, nextClaudeCli;
        private DateTime nextCliCheck;
        private bool sessionLocked;
        private DateTimeOffset lastClockMinute;
        [StructLayout(LayoutKind.Sequential)] private struct LastInput { public uint Size, Time; }
        [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInput input);
        private static bool Inactive()
        {
            var input = new LastInput { Size = 8 };
            return GetLastInputInfo(ref input) && unchecked((uint)Environment.TickCount - input.Time) >= 300000u;
        }
        private UsageSnapshot claudeUsage, agyUsage, claudeCliUsage;
        private string agyStatus, claudeCliStatus;
        private TimerState focus;
        private WeatherSample lastWeather;
        private CodexSample lastCodex;
        private bool weatherError, vpsError;
        private VpsSample lastVps;
        private MachineSample lastMachine;

        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr handle, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
        [StructLayout(LayoutKind.Sequential)] private struct WindowRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr handle, out WindowRect rectangle);
        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr handle, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr handle, int id);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

        public Dashboard(string verificationPath, bool setupVpsOnStart, bool setupClaudeOnStart, string openYouTubeOnStart)
        {
            this.verificationPath = verificationPath;
            this.setupVpsOnStart = setupVpsOnStart;
            this.setupClaudeOnStart = setupClaudeOnStart;
            this.openYouTubeOnStart = openYouTubeOnStart;
            settings = verificationPath == null ? Settings.Load() : new Settings();
            Ui.SetTheme(settings.UseLightTheme);
            focus = settings.Timer ?? NewFocus();
            Title = "Màn hình phụ";
            Icon = Ui.AppIcon;
            double windowHeight = Math.Min(1190, SystemParameters.WorkArea.Height * 0.88);
            Width = windowHeight * CanvasWidth / CanvasHeight + 22; Height = windowHeight;
            MinWidth = 330; MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Ui.ThemeWindow(this);
            WindowStyle = WindowStyle.SingleBorderWindow;
            ShowInTaskbar = false;
            if (verificationPath != null) Opacity = 0;
            else if (!settings.DashboardEnabled) { Opacity = 0; ShowActivated = false; }
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

            surface = new Grid { Width = CanvasWidth, Height = CanvasHeight, Background = Ui.Background };
            surface.Children.Add(new Border { Background = Ui.Backdrop, BorderBrush = Ui.Edge, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(29), Margin = new Thickness(9, 7, 9, 7) });
            frame = Ui.Rows(58, 282, 14, 270, 14, 324, 14, 409, 25);
            frame.Margin = new Thickness(24, 15, 24, 15);
            surface.Children.Add(frame);
            dashboardRoot = new Grid();
            dashboardRoot.Children.Add(new Viewbox { Child = surface, Stretch = Stretch.Uniform });
            Content = dashboardRoot;

            var logo = new Image { Source = Ui.AppIcon, Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
            var title = Ui.Horizontal(logo, Ui.Space(8), Ui.Text("Màn hình phụ", 17, Ui.Ink, true));
            screenButton = DynamicIsland.IconButton(Ui.MonitorIcon, "Chuyển màn hình (F10)", NextScreen, Ui.Ink, 34);
            fullscreenButton = DynamicIsland.IconButton("M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15", "Toàn màn hình (F11)", ToggleFullscreen, Ui.Ink, 34);
            themeButton = DynamicIsland.IconButton(Ui.MoonIcon, "Đổi giao diện", ToggleTheme, Ui.Yellow, 34);
            UpdateThemeControl();
            var settingsButton = DynamicIsland.IconButton("M12,4 L14,4.5 L15,7 L18,7 L20,9.5 L19,12 L20,14.5 L18,17 L15,17 L14,19.5 L10,19.5 L9,17 L6,17 L4,14.5 L5,12 L4,9.5 L6,7 L9,7 L10,4.5 Z M12,9 A3,3 0 1 1 11.99,9", "Cài đặt", EditSettings, Ui.Ink, 34);
            var tools = Ui.Horizontal(screenButton, Ui.Space(7), fullscreenButton, Ui.Space(7), themeButton, Ui.Space(7), settingsButton);
            tools.HorizontalAlignment = HorizontalAlignment.Right;
            var header = Ui.Panel(Ui.Row(title, tools));
            header.Margin = new Thickness(0, 0, 0, 10);
            header.Padding = new Thickness(11, 4, 8, 4);
            header.Background = Ui.Chrome;
            Ui.Put(frame, header);

            top = Ui.Columns(390, 14, 358);
            Ui.Put(frame, top, row: 1);
            topRight = Ui.Rows(132, 12, 138);
            Ui.Put(top, topRight, 2);

            city = Ui.Text("", 15, Ui.Muted);
            dayPart = Ui.Text("", 12, Ui.Yellow, true);
            clock = new ClockText("00:00", 78, Ui.Ink);
            seconds = new ClockText(":00", 25, Ui.Yellow);
            seconds.VerticalAlignment = VerticalAlignment.Bottom;
            seconds.Margin = new Thickness(5, 0, 0, 14);
            weekday = Ui.Text("", 22, Ui.Ink, true);
            date = Ui.Text("", 16, Ui.Muted);
            lunarDate = Ui.Text("", 15, Ui.Yellow, true);
            dayPercent = Ui.Text("", 13, Ui.Yellow);
            dayMeter = new Meter(Ui.Yellow);
            var clockPanel = Ui.Vertical(Ui.Row(Ui.Horizontal(Ui.Dot(Ui.Yellow, 6), Ui.Space(7), city), Ui.Pill(dayPart)), Ui.Horizontal(clock, seconds),
                weekday, Ui.Space(0, 1), date, lunarBlock = Ui.Vertical(Ui.Space(0, 4), lunarDate),
                progressBlock = Ui.Vertical(Ui.Space(0, 10), Ui.Row(Ui.Text("Tiến độ ngày", 13, Ui.Muted), dayPercent), Ui.Space(0, 5), dayMeter));
            clockCard = Ui.Panel(clockPanel);
            clockCard.Background = Ui.Hero;
            clockCard.Padding = new Thickness(21, 15, 21, 11);
            Ui.Put(top, clockCard);

            temperature = Ui.Text("—", 35, Ui.Ink, true);
            weatherIcon = new ContentControl { Content = Ui.Icon(Ui.CloudIcon, Ui.Blue, 36), VerticalAlignment = VerticalAlignment.Center };
            weatherDescription = Ui.Text("Đang tải", 15, Ui.Ink, true);
            highLow = Ui.Text("—", 13, Ui.Muted);
            var weatherInfo = Ui.Vertical(weatherDescription, Ui.Space(0, 4), highLow);
            weatherInfo.VerticalAlignment = VerticalAlignment.Center;
            weatherDescription.TextAlignment = TextAlignment.Right;
            highLow.TextAlignment = TextAlignment.Right;
            humidity = Ui.Text("—", 14, Ui.Ink, true);
            wind = Ui.Text("—", 14, Ui.Ink, true);
            uv = Ui.Text("—", 14, Ui.Ink, true);
            weatherStatus = Ui.Text("Open-Meteo", 11, Ui.Muted);
            weatherStatus.ToolTip = "Dữ liệu thời tiết từ Open-Meteo";
            var pinWeather = Ui.Button("Ghim vị trí", ChooseWeatherLocation, Ui.Blue, "Đổi địa điểm dự báo thời tiết");
            pinWeather.Padding = new Thickness(7, 2, 7, 2);
            pinWeather.FontSize = 11;
            var conditions = Ui.Columns(-1, -1.25, -.55);
            Ui.Put(conditions, Stat("Độ ẩm", humidity));
            Ui.Put(conditions, Stat("Gió", wind), 1);
            Ui.Put(conditions, Stat("UV", uv), 2);
            weatherCard = Ui.Panel(Ui.Vertical(Ui.Row(Ui.Horizontal(weatherIcon, Ui.Space(9), temperature), weatherInfo),
                Ui.Space(0, 2), Ui.Rule(), Ui.Space(0, 3), conditions, Ui.Space(0, 2), Ui.Row(weatherStatus, pinWeather)));
            weatherCard.Padding = new Thickness(17, 7, 17, 6);
            Ui.Put(topRight, weatherCard);

            timeRemaining = new ClockText("25:00", 39, Ui.Ink);
            timerStatus = Ui.Text("Sẵn sàng", 14, Ui.Muted);
            timerRound = Ui.Text("1/4", 12, Ui.Muted, true);
            var rounds = Ui.Horizontal();
            for (int i = 0; i < dots.Length; i++)
            {
                dots[i] = Ui.Dot(Ui.Line);
                rounds.Children.Add(dots[i]);
                rounds.Children.Add(Ui.Space(5));
            }
            rounds.Children.Add(Ui.Space(4));
            rounds.Children.Add(timerRound);
            timerButton = Ui.Button("Bắt đầu", ToggleTimer, Ui.Red, "Bắt đầu hoặc tạm dừng phiên Pomodoro", true);
            var timerTools = Ui.Horizontal(timerButton, Ui.Space(7), Ui.Button("Đặt lại", ResetTimer), Ui.Space(7), Ui.Button("Bỏ qua", SkipTimer));
            timerCard = Ui.Panel(Ui.Vertical(Ui.Row(Ui.Heading(Ui.ClockIcon, "Pomodoro", Ui.Blue), rounds), Ui.Space(0, 2),
                Ui.Row(timeRemaining, timerStatus), Ui.Space(0, 3), timerTools));
            timerCard.Padding = new Thickness(17, 10, 17, 9);
            Ui.Put(topRight, timerCard, row: 2);

            aiUpdated = Ui.Text("", 12, Ui.Muted);
            claude = new Provider("Claude", "C", Ui.Orange);
            codex = new Provider("Codex", ">_", Ui.Green);
            gemini = new Provider("Gemini / Antigravity", "✦", Ui.Purple);
            ai = Ui.Rows(34, -1, 6, -1, 6, -1);
            refreshAi = Ui.Button("", RefreshQuotas, Ui.Blue, "Cập nhật các nguồn hạn mức AI");
            refreshAi.Padding = new Thickness(9, 4, 9, 4);
            refreshLabel = Ui.Text("Làm mới", 12, Ui.Blue, true);
            refreshAi.Content = Ui.Horizontal(Ui.Icon("M20,10 A8,8 0 1 0 19,16 M20,4 V10 H14", Ui.Blue, 16), Ui.Space(6), refreshLabel);
            System.Windows.Automation.AutomationProperties.SetName(refreshAi, "Làm mới hạn mức AI");
            var aiHead = Ui.Row(Ui.Heading(Ui.SparkIcon, "Mức sử dụng AI", Ui.Purple), Ui.Horizontal(aiUpdated, Ui.Space(12), refreshAi));
            aiHead.VerticalAlignment = VerticalAlignment.Top;
            Ui.Put(ai, aiHead);
            Ui.Put(ai, claude.Root, row: 1);
            Ui.Put(ai, codex.Root, row: 3);
            Ui.Put(ai, gemini.Root, row: 5);
            aiCard = Ui.Panel(ai);
            aiCard.Padding = new Thickness(14, 11, 14, 12);
            bottom = Ui.Columns(374, 14, 374);
            Ui.Put(bottom, aiCard);
            Ui.Put(frame, bottom, row: 5);

            computerStatus = Ui.Text("Đang đọc", 12, Ui.Muted, true);
            var host = Ui.Text(Environment.MachineName, 12, Ui.Muted);
            var computerHead = Ui.Row(Ui.Horizontal(Ui.Heading(Ui.MonitorIcon, "Máy tính", Ui.Blue), Ui.Space(11), host), Ui.Pill(computerStatus));
            readouts = new[] { new Readout("CPU", Ui.Blue), new Readout("RAM", Ui.Purple), new Readout("GPU", Ui.Green), new Readout("Nhiệt độ", Ui.Yellow) };
            gauges = Ui.Columns(-1, -1, -1, -1);
            for (int i = 0; i < readouts.Length; i++) Ui.Put(gauges, readouts[i].Root, i);
            disk = Ui.Text("—", 13, Ui.Ink, true);
            diskMeter = new Meter(Ui.Blue);
            networkDown = Ui.Text("↓ —", 13, Ui.Green);
            networkUp = Ui.Text("↑ —", 13, Ui.Orange);
            uptime = Ui.Text("—", 13, Ui.Ink, true);
            fan = Ui.Text("Quạt GPU  —", 12, Ui.Muted);
            computerStats = Ui.Columns(-1.4, 18, -1, 18, -1);
            Ui.Put(computerStats, Ui.Vertical(Ui.Text("Ổ hệ thống", 12, Ui.Muted), Ui.Space(0, 4), disk, Ui.Space(0, 7), diskMeter));
            Ui.Put(computerStats, Ui.Vertical(Ui.Text("Mạng", 12, Ui.Muted), Ui.Space(0, 4), networkDown, networkUp), 2);
            Ui.Put(computerStats, Ui.Vertical(Ui.Text("Thời gian hoạt động", 12, Ui.Muted), Ui.Space(0, 4), uptime, fan), 4);
            statsSection = Ui.Vertical(Ui.Space(0, 6), Ui.Rule(), Ui.Space(0, 5), computerStats);
            computerCard = Ui.Panel(Ui.Vertical(computerHead, Ui.Space(0, 5), gauges, statsSection));
            computerCard.Padding = new Thickness(21, 12, 21, 10);
            Ui.Put(frame, computerCard, row: 3);

            vpsStatus = Ui.Text("Chưa kết nối", 12, Ui.Muted, true);
            vpsName = Ui.Text("", 12, Ui.Muted);
            var vpsHead = Ui.Row(Ui.Horizontal(Ui.Heading(Ui.ServerIcon, "VPS", Ui.Green), Ui.Space(11), vpsName), Ui.Pill(vpsStatus));
            vpsCpu = Ui.Text("—", 29, Ui.Blue, true);
            vpsCores = Ui.Text("CPU", 13, Ui.Muted);
            vpsChart = new Sparkline { Height = 34, ToolTip = "Lịch sử CPU" };
            vpsRam = Ui.Text("—", 13, Ui.Ink);
            vpsDisk = Ui.Text("—", 13, Ui.Ink);
            vpsRamMeter = new Meter(Ui.Purple);
            vpsDiskMeter = new Meter(Ui.Green);
            vpsRx = Ui.Text("↓ —", 12, Ui.Green);
            vpsTx = Ui.Text("↑ —", 12, Ui.Orange);
            vpsLatency = Ui.Text("HTTP  —", 12, Ui.Muted);
            vpsServices = new WrapPanel { VerticalAlignment = VerticalAlignment.Top, MaxHeight = 51, ClipToBounds = true };
            vpsHint = Ui.Text("Thiết lập kết nối VPS", 12, Ui.Muted);
            var vpsBody = Ui.Rows(29, 7, 69, 8, 26, 7, 26, 8, 17, 7, -1);
            Ui.Put(vpsBody, vpsHead);
            Ui.Put(vpsBody, Ui.Vertical(Ui.Row(vpsCores, vpsCpu), vpsChart), row: 2);
            Ui.Put(vpsBody, Ui.Vertical(Ui.Row(Ui.Text("RAM", 13, Ui.Muted), vpsRam), Ui.Space(0, 3), vpsRamMeter), row: 4);
            Ui.Put(vpsBody, Ui.Vertical(Ui.Row(Ui.Text("Ổ đĩa", 13, Ui.Muted), vpsDisk), Ui.Space(0, 3), vpsDiskMeter), row: 6);
            Ui.Put(vpsBody, Ui.Row(Ui.Horizontal(vpsRx, Ui.Space(8), vpsTx), vpsLatency), row: 8);
            var vpsConnect = Ui.Button("Thiết lập", SetupOracle, Ui.Blue, "Thiết lập VPS qua OpenSSH");
            vpsConnect.Padding = new Thickness(6, 3, 6, 3);
            vpsConnect.FontSize = 11;
            var serviceArea = Ui.Vertical(Ui.Row(vpsHint, vpsConnect), vpsServices);
            serviceArea.VerticalAlignment = VerticalAlignment.Top;
            Ui.Put(vpsBody, serviceArea, row: 10);
            vpsCard = Ui.Panel(vpsBody);
            vpsCard.Padding = new Thickness(15, 12, 15, 12);
            Ui.Put(bottom, vpsCard, 2);
            music = new YouTubePane(settings.YouTubeUrl, link => { settings.YouTubeUrl = link; SaveSettings(); }, OpenMusicSearch);
            if (verificationPath == null) music.LoadLibrary();
            music.OpenWatch += link => OpenMusicBrowser(null, null, link);
            music.LibraryRequested += () => OpenMusicBrowser("", null, null, true);
            music.QueueRequested += fromNotch => OpenMusicSearch(null, Screen.FromPoint(Forms.Cursor.Position), true, fromNotch);
            musicArea = Ui.Rows(40, 8, -1);
            var musicHeader = Ui.Columns(-1, 8, 117);
            expandMusic = Ui.Button("Mở rộng", ToggleMusicSize, Ui.Blue);
            Ui.Put(musicHeader, music.SearchBar);
            Ui.Put(musicHeader, expandMusic, 2);
            Ui.Put(musicArea, musicHeader);
            Ui.Put(musicArea, music, row: 2);
            Ui.Put(frame, musicArea, row: 7);
            island = new DynamicIsland(music, () => OpenMusicSearch(null, Screen.FromPoint(Forms.Cursor.Position), false, true), ToggleTimer, SkipTimer);
            island.ThemeRequested += ToggleTheme;
            island.RefreshAiRequested += RefreshQuotas;
            ConfigureGemini();
            windowsNotices = new WindowsNotices(island.AddWindowsNotice, island.SetWindowsNoticeStatus,
                () => settings.NotchNotificationsClearedUtcTicks);
            island.WindowsHistoryCleared += () =>
            {
                settings.NotchNotificationsClearedUtcTicks = DateTime.UtcNow.Ticks;
                if (verificationPath == null) SaveSettings();
            };
            island.Visibility = settings.NotchEnabled ? Visibility.Visible : Visibility.Collapsed;
            island.DisplaySelected += choice =>
                Dispatcher.BeginInvoke(new Action(() => ChangeIslandDisplay(choice.Device)), DispatcherPriority.Background);
            dashboardRoot.Children.Add(island);
            dashboardRoot.SizeChanged += (sender, args) => ScaleDockedIsland();

            screenCaption = Ui.Text("", 12, Ui.Muted);
            footer = Ui.Row(screenCaption, Ui.Text("F10 Đổi màn hình   ·   F11 Toàn màn hình   ·   Esc Về cửa sổ", 12, Ui.Muted));
            footer.VerticalAlignment = VerticalAlignment.Bottom;
            Ui.Put(frame, footer, row: 8);
            emptyBoard = Ui.Panel(Ui.Vertical(Ui.Text("Chưa chọn khối hiển thị", 19, Ui.Ink, true), Ui.Space(0, 12),
                Ui.Button("Mở cài đặt", EditSettings, Ui.Blue)));
            emptyBoard.HorizontalAlignment = HorizontalAlignment.Center;
            emptyBoard.VerticalAlignment = VerticalAlignment.Center;
            surface.Children.Add(emptyBoard);
            ApplyFeatures();

            RenderClock(); RenderWeather(); RenderTimer(); RenderAi(); RenderVps();
            timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (sender, args) => Tick();
            voiceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
            voiceTimer.Tick += (sender, args) => WatchVoiceRelease();
            Loaded += (sender, args) => Start();
            Closing += async (sender, args) =>
            {
                if (!exitRequested && verificationPath == null) { args.Cancel = true; Hide(); return; }
                if (island.ScreenRecording)
                {
                    args.Cancel = true;
                    if (finishingScreenRecording) return;
                    finishingScreenRecording = true;
                    await island.StopScreenRecording();
                    finishingScreenRecording = false;
                    await Dispatcher.InvokeAsync(new Action(Close));
                    return;
                }
                closing = true; timer.Stop(); voiceTimer.Stop();
                if (verificationPath == null) Microsoft.Win32.SystemEvents.SessionSwitch -= SessionChanged;
                machine.Dispose();
                windowsNotices.Dispose();
                if (musicHotKeyWindow != IntPtr.Zero) UnregisterHotKey(musicHotKeyWindow, MusicHotKeyId);
                if (voiceHotKeyWindow != IntPtr.Zero) UnregisterHotKey(voiceHotKeyWindow, VoiceHotKeyId);
                CloseIslandWindow();
                oracleTunnel.Dispose();
            };
            Closed += (sender, args) =>
            {
                if (quickMusic != null) quickMusic.Close();
                if (musicSearch != null) musicSearch.Close();
                island.Dispose();
                music.Dispose();
                if (tray != null)
                {
                    tray.Visible = false;
                    var icon = tray.Icon;
                    tray.ContextMenuStrip.Dispose();
                    tray.Dispose();
                    icon.Dispose();
                }
                if (reopenRegistration != null) reopenRegistration.Unregister(null);
                if (vpsSetupRegistration != null) vpsSetupRegistration.Unregister(null);
                if (claudeSetupRegistration != null) claudeSetupRegistration.Unregister(null);
                if (reopen != null) reopen.Dispose();
                if (vpsSetup != null) vpsSetup.Dispose();
                if (claudeSetup != null) claudeSetup.Dispose();
            };
            StateChanged += (sender, args) => { if (WindowState == WindowState.Minimized && tray != null) { Hide(); WindowState = WindowState.Normal; } };
            IsVisibleChanged += (sender, args) =>
            {
                UpdateTrayLabel();
                if (IsVisible && timer.IsEnabled) { nextMachine = DateTime.MinValue; Tick(); }
            };
            SourceInitialized += (sender, args) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(WindowMessage);
            PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
                { args.Handled = true; if (!args.IsRepeat) OpenGuide(); return; }
                if (args.Key == Key.F11) { ToggleFullscreen(); args.Handled = true; }
                if (args.Key == Key.F10) { NextScreen(); args.Handled = true; }
                if (args.Key == Key.Escape && island.IsExpanded && island.IsKeyboardFocusWithin)
                { if (!island.DismissDisplayChoices()) island.Collapse(true); args.Handled = true; return; }
                if (args.Key == Key.Escape && fullscreen) { ToggleFullscreen(); args.Handled = true; }
            };
        }

        private static FrameworkElement Stat(string label, TextBlock value) { return Ui.Vertical(Ui.Text(label, 12, Ui.Muted), Ui.Space(0, 2), value); }

        private void UpdateThemeControl()
        {
            themeButton.Content = Ui.Icon(Ui.IsLight ? Ui.SunIcon : Ui.MoonIcon, Ui.Yellow, 15);
            string action = Ui.IsLight ? "Đổi sang giao diện tối" : "Đổi sang giao diện sáng";
            themeButton.ToolTip = action;
            System.Windows.Automation.AutomationProperties.SetName(themeButton, action);
        }

        private void ToggleTheme()
        {
            if(NativeHost.Active)NativeHost.Send("theme");
            settings.UseLightTheme = !Ui.IsLight;
            Ui.SetTheme(settings.UseLightTheme);
            UpdateThemeControl();
            music.UpdateTheme();
            island.ApplyTheme();
            if (musicSearch != null) musicSearch.UpdateTheme();
            if (verificationPath == null) SaveSettings();
        }

        private void Start()
        {
            if (verificationPath != null) { Verify(); return; }
            if (tray != null) return;
            bool firstLaunch = Settings.FirstLaunch;
            UpdateShortcuts();
            ConfigureGemini();
            SetupTray();
            Screen[] screens = Screen.AllScreens;
            Screen secondary = screens.FirstOrDefault(item => !item.Primary);
            if (settings.DashboardEnabled)
            {
                if (secondary != null) EnterFullscreen(secondary);
                else waitingForSecondary = true;
            }
            UpdateIslandPlacement();
            if (!settings.DashboardEnabled) Hide();
            UpdateTrayLabel();
            UpdateWindowsNotices(false);
            UpdateScreenCaption();
            Microsoft.Win32.SystemEvents.SessionSwitch += SessionChanged;
            Tick();
            timer.Start();
            if (setupVpsOnStart) Dispatcher.BeginInvoke(new Action(SetupOracle), DispatcherPriority.ApplicationIdle);
            if (setupClaudeOnStart) EnableClaudeCli();
            if (openYouTubeOnStart != null && settings.On(Feature.YouTube))
                Dispatcher.BeginInvoke(new Action(() => music.Open(openYouTubeOnStart)), DispatcherPriority.ContextIdle);
            if (!setupVpsOnStart && !setupClaudeOnStart && openYouTubeOnStart == null && firstLaunch)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!closing && IsVisible && IsEnabled) EditSettings(false, true);
                }), DispatcherPriority.ApplicationIdle);
        }

        private void UpdateShortcuts()
        {
            if (verificationPath != null) return;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            bool musicKey = (settings.DashboardEnabled || settings.NotchEnabled) && settings.On(Feature.YouTube) && settings.On(Feature.MusicShortcut);
            if (!musicKey && musicHotKeyWindow != IntPtr.Zero)
            {
                UnregisterHotKey(musicHotKeyWindow, MusicHotKeyId);
                musicHotKeyWindow = IntPtr.Zero;
            }
            if (musicKey && musicHotKeyWindow == IntPtr.Zero &&
                RegisterHotKey(handle, MusicHotKeyId, Alt | Control | NoRepeat, (uint)KeyInterop.VirtualKeyFromKey(Key.N)))
                musicHotKeyWindow = handle;
            music.ShortcutHint.Visibility = musicHotKeyWindow != IntPtr.Zero ? Visibility.Visible : Visibility.Collapsed;
            if (!settings.UsesVoice && voiceHotKeyWindow != IntPtr.Zero)
            {
                UnregisterHotKey(voiceHotKeyWindow, VoiceHotKeyId);
                voiceHotKeyWindow = IntPtr.Zero;
                voiceTimer.Stop();
            }
            if (settings.UsesVoice && voiceHotKeyWindow == IntPtr.Zero)
            {
                voiceWithShift = false;
                if (RegisterHotKey(handle, VoiceHotKeyId, Alt | Control | NoRepeat, VoiceKey)) voiceHotKeyWindow = handle;
                else if (RegisterHotKey(handle, VoiceHotKeyId, Alt | Control | Shift | NoRepeat, VoiceKey))
                { voiceHotKeyWindow = handle; voiceWithShift = true; }
            }
            if (traySearch != null)
            {
                traySearch.Visible = settings.On(Feature.YouTube) && (settings.DashboardEnabled || settings.NotchEnabled);
                traySearch.ShortcutKeyDisplayString = musicHotKeyWindow != IntPtr.Zero ? "Ctrl+Alt+N" : "";
            }
        }

        private void SetupTray()
        {
            if (tray != null) return;
            var menu = new Forms.ContextMenuStrip();
            toggleTrayItem = new Forms.ToolStripMenuItem("Ẩn bảng", null, (sender, args) =>
            {
                if (!settings.DashboardEnabled) EditSettings();
                else if (IsVisible) Hide(); else Reveal();
            });
            menu.Items.Add(toggleTrayItem);
            var moveBoard = menu.Items.Add("Đổi màn hình", null, (sender, args) => { Reveal(); NextScreen(); });
            menu.Opening += (sender, args) => moveBoard.Visible = settings.DashboardEnabled;
            menu.Items.Add("Cài đặt", null, (sender, args) => EditSettings());
            menu.Items.Add(new Forms.ToolStripMenuItem("Hướng dẫn", null, (sender, args) => OpenGuide()) { ShortcutKeyDisplayString = "F1" });
            traySearch = new Forms.ToolStripMenuItem("Tìm nhạc YouTube", null, (sender, args) => OpenMusicSearch(null));
            traySearch.Visible = settings.On(Feature.YouTube) && (settings.DashboardEnabled || settings.NotchEnabled);
            if (musicHotKeyWindow != IntPtr.Zero) traySearch.ShortcutKeyDisplayString = "Ctrl+Alt+N";
            menu.Items.Add(traySearch);
            var stopCapture = new Forms.ToolStripMenuItem("Dừng quay màn hình", null, (sender, args) => { island.StopScreenRecording(); });
            stopCapture.Visible = island.ScreenRecording;
            island.RecordingChanged += () => stopCapture.Visible = island.ScreenRecording;
            menu.Items.Add(stopCapture);
            menu.Items.Add("Kết nối VPS", null, (sender, args) => SetupOracle());
            menu.Items.Add("Kết nối Claude Code", null, (sender, args) => EnableClaudeCli());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Thoát", null, (sender, args) => { exitRequested = true; Close(); });
            tray = new Forms.NotifyIcon { Icon = Ui.TrayIcon(), ContextMenuStrip = menu, Text = "Màn hình phụ", Visible = true };
            tray.DoubleClick += (sender, args) => Reveal();
            reopen = new EventWaitHandle(false, EventResetMode.AutoReset, ReopenEvent);
            reopenRegistration = ThreadPool.RegisterWaitForSingleObject(reopen, (state, timeout) => Dispatcher.BeginInvoke(new Action(Reveal)), null, Timeout.Infinite, false);
            vpsSetup = new EventWaitHandle(false, EventResetMode.AutoReset, VpsSetupEvent);
            vpsSetupRegistration = ThreadPool.RegisterWaitForSingleObject(vpsSetup, (state, timeout) => Dispatcher.BeginInvoke(new Action(SetupOracle)), null, Timeout.Infinite, false);
            claudeSetup = new EventWaitHandle(false, EventResetMode.AutoReset, ClaudeSetupEvent);
            claudeSetupRegistration = ThreadPool.RegisterWaitForSingleObject(claudeSetup, (state, timeout) => Dispatcher.BeginInvoke(new Action(EnableClaudeCli)), null, Timeout.Infinite, false);
            Application.Current.SessionEnding += (sender, args) => exitRequested = true;
        }

        private void UpdateTrayLabel()
        {
            if (toggleTrayItem == null) return;
            toggleTrayItem.Visible = settings.DashboardEnabled;
            toggleTrayItem.Text = IsVisible ? "Ẩn bảng" : "Hiện bảng";
        }

        private void Reveal()
        {
            if (closing) return;
            if (!settings.DashboardEnabled) { EditSettings(); return; }
            if (!IsVisible) Show();
            if (fullscreen)
            {
                Screen target = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == activeScreen);
                if (target != null) PlaceFullscreen(target);
            }
            Activate();
        }

        private void OpenMusicSearch(string query)
        {
            OpenMusicSearch(query, null);
        }

        private void OpenMusicSearch(string query, Screen target, bool showQueue = false, bool fromNotch = false)
        {
            if (closing || !settings.On(Feature.YouTube)) return;
            if(NativeHost.Active){NativeHost.Send(showQueue?"queue":"video");return;}
            if (target == null) target = Screen.FromPoint(Forms.Cursor.Position);
            if (quickMusic == null)
            {
                IntPtr priorWindow = GetForegroundWindow();
                bool returnFocus = false;
                var window = new QuickMusic(music.Shelf, item =>
                {
                    if (closing || !settings.On(Feature.YouTube)) return;
                    if (musicSearch != null && musicSearch.Watching) musicSearch.Close();
                    if (settings.DashboardEnabled && !IsVisible) { ShowActivated = false; Show(); ShowActivated = true; }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!closing && settings.On(Feature.YouTube)) music.PlayTrack(item);
                    }), DispatcherPriority.Loaded);
                }, term => OpenMusicBrowser(term, target));
                window.AccountRequested += () => OpenMusicBrowser(null, target, account:true);
                window.BindPlayer(music);
                quickMusic = window;
                window.Closing += (s,e) => returnFocus = window.IsActive && !closing && priorWindow != IntPtr.Zero;
                window.Closed += (s,e) =>
                {
                    quickMusic = null;
                    if (returnFocus) SetForegroundWindow(priorWindow);
                };
                window.Deactivated += (s,e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (quickMusic == window && !window.Pinned && !window.IsActive && window.IsVisible) window.Close();
                }), DispatcherPriority.ContextIdle);
                window.Topmost = true;
                window.Show();
            }
            IntPtr handle = new WindowInteropHelper(quickMusic).Handle;
            WindowRect bounds;
            if (GetWindowRect(handle, out bounds))
            {
                var area = target.WorkingArea;
                double dpi = VisualTreeHelper.GetDpi(quickMusic).DpiScaleX;
                double scale = Math.Min(dpi, Math.Min((area.Width-12)/984.0, (area.Height-12)/674.0));
                int width = (int)Math.Round(scale*984);
                int height = (int)Math.Round(scale*674);
                int offset = fromNotch ? Math.Min(area.Height - height, (int)(78 * VisualTreeHelper.GetDpi(quickMusic).DpiScaleY)) : (area.Height-height)/3;
                SetWindowPos(handle, IntPtr.Zero, area.Left + (area.Width-width)/2, area.Top + offset,
                    width, height, 0x0014);
            }
            quickMusic.Activate();
            quickMusic.Begin(query,showQueue);
        }

        private void OpenMusicBrowser(string query, Screen target, string watchUrl = null, bool library = false, bool account = false)
        {
            if (closing || !settings.On(Feature.YouTube)) return;
            if (musicSearch != null)
            {
                if (!library && query != null) musicSearch.Find(query);
            }
            else
            {
                var window = new YouTubeSearchWindow(query ?? lastMusicSearch, link =>
                {
                    if (closing) return;
                    if (settings.DashboardEnabled && !IsVisible) Reveal();
                    Dispatcher.BeginInvoke(new Action(() => { if (!closing && settings.On(Feature.YouTube)) music.Open(link, true); }), DispatcherPriority.ContextIdle);
                });
                if (target == null && IsVisible) window.Owner = this;
                musicSearch = window;
                window.Closed += (sender, args) =>
                {
                    if (YouTubeLink.Parse(window.SearchTerm) == null && !window.SearchTerm.Contains("://"))
                        lastMusicSearch = window.SearchTerm;
                    musicSearch = null;
                };
                window.Show();
            }

            if (target != null)
            {
                IntPtr handle = new WindowInteropHelper(musicSearch).Handle;
                WindowRect bounds;
                if (GetWindowRect(handle, out bounds))
                {
                    var workArea = target.WorkingArea;
                    int x = workArea.X + Math.Max(0, (workArea.Width - (bounds.Right - bounds.Left)) / 2);
                    int y = workArea.Y + Math.Max(0, (workArea.Height - (bounds.Bottom - bounds.Top)) / 2);
                    SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015);
                }
            }
            musicSearch.Activate();
            if (watchUrl != null)
            {
                music.SendMedia("pause");
                musicSearch.Watch(watchUrl);
            }
            else if (account) musicSearch.ShowAccount();
            else if (library) musicSearch.ShowLibrary();
            else musicSearch.FocusQuery();
        }

        private IntPtr WindowMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == HotKeyMessage && wParam.ToInt32() == VoiceHotKeyId && voiceHotKeyWindow == handle)
            {
                Dispatcher.BeginInvoke(new Action(StartVoiceShortcut), DispatcherPriority.Input);
                handled = true;
                return IntPtr.Zero;
            }
            if (message == HotKeyMessage && wParam.ToInt32() == MusicHotKeyId && musicHotKeyWindow == handle)
            {
                Screen target = Screen.FromHandle(GetForegroundWindow());
                Dispatcher.BeginInvoke(new Action(() => OpenMusicSearch(null, target)));
                handled = true;
                return IntPtr.Zero;
            }
            if (message == 0x007E && verificationPath == null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (closing) return;
                    Screen target = Screen.AllScreens.FirstOrDefault(item => item.DeviceName == activeScreen);
                    if (fullscreen && target == null) { LeaveFullscreen(); waitingForSecondary = true; }
                    else if (fullscreen) PlaceFullscreen(target);
                    if (settings.DashboardEnabled && waitingForSecondary)
                    {
                        Screen secondary = Screen.AllScreens.FirstOrDefault(item => !item.Primary);
                        if (secondary != null) EnterFullscreen(secondary);
                    }
                    UpdateScreenCaption();
                    UpdateIslandPlacement();
                }), DispatcherPriority.Background);
            return IntPtr.Zero;
        }

        private void ConfigureGemini()
        {
            string shortcut = voiceHotKeyWindow == IntPtr.Zero ? null : voiceWithShift ? "Ctrl+Alt+Shift+G" : "Ctrl+Alt+G";
            island.ConfigureGemini(() => GeminiKey.Read(settings.GeminiKeyProtected), RunGeminiAction,
                () => EditSettings(true), shortcut, settings.GeminiReadVoiceReplies);
        }

        private void StartVoiceShortcut()
        {
            if (closing || !settings.UsesVoice || island.VoiceRecording || !VoiceKeysHeld()) return;
            if (!NativeHost.Active && settings.DashboardEnabled && !IsVisible && islandWindow == null)
            {
                bool activate = ShowActivated;
                ShowActivated = false;
                try { Show(); }
                finally { ShowActivated = activate; }
            }
            if (island.StartGeminiVoice()) voiceTimer.Start();
        }

        private bool VoiceKeysHeld()
        {
            return GetAsyncKeyState(VoiceKey) < 0 && GetAsyncKeyState(0x11) < 0 && GetAsyncKeyState(0x12) < 0 &&
                (!voiceWithShift || GetAsyncKeyState(0x10) < 0);
        }

        private void WatchVoiceRelease()
        {
            if (!island.VoiceRecording) { voiceTimer.Stop(); return; }
            if (VoiceKeysHeld() && !island.VoiceTimeLimit) return;
            voiceTimer.Stop();
            island.FinishGeminiVoice();
        }

        private async Task<string> RunGeminiAction(GeminiReply reply, GeminiPanel panel, CancellationToken token)
        {
            if (closing) return "Ứng dụng đang đóng.";
            if (!settings.NotchOn(Feature.Gemini) || !settings.On(Feature.GeminiActions))
                return "Điều khiển bằng Gemini đang tắt trong Cài đặt.";
            token.ThrowIfCancellationRequested();
            if (reply.Action.Contains("music") && !settings.On(Feature.YouTube))
                return "Anh bật YouTube trong Cài đặt → Màn hình phụ để điều khiển nhạc.";
            if (NativeHost.Active && reply.Action != "play_music") {
                if (reply.Action=="start_pomodoro"){
                    if(!settings.On(Feature.Timer)&&!settings.NotchOn(Feature.NotchTimer))return "Pomodoro đang tắt trong Cài đặt.";
                    var current=Settings.Load().Timer;
                    if(current!=null && current.EndUtcTicks>DateTime.UtcNow.Ticks)return "Pomodoro đang chạy.";
                }
                string cmd = NativeHost.MediaCommand(reply);
                if (cmd != null) { NativeHost.Send(cmd); return "Đã gửi lệnh tới Màn hình phụ."; }
            }
            switch (reply.Action)
            {
                case "play_music":
                    if (!settings.On(Feature.MusicSearch)) return "Tìm nhạc đang tắt trong Cài đặt.";
                    var item = await panel.FindMusicAsync(reply, token);
                    token.ThrowIfCancellationRequested();
                    if (closing || !settings.NotchOn(Feature.Gemini) || !settings.On(Feature.GeminiActions) ||
                        !settings.On(Feature.YouTube) || !settings.On(Feature.MusicSearch)) return "Đã dừng tìm nhạc.";
                    if (NativeHost.Active) { NativeHost.Send("play-id:" + item.Id); return "Đang mở " + item.Label + "."; }
                    if (musicSearch != null && musicSearch.Watching) musicSearch.Close();
                    if (settings.DashboardEnabled && !IsVisible && verificationPath == null)
                    {
                        bool activate = ShowActivated;
                        try { ShowActivated = false; Show(); UpdateLayout(); }
                        finally { ShowActivated = activate; }
                    }
                    if (settings.DashboardEnabled && PresentationSource.FromVisual(music) == null) return "Mở Dashboard để phát nhạc YouTube.";
                    island.ExpectMusic(item.Id);
                    music.PlayTrack(item);
                    return "Đang mở " + item.Label + ".";
                case "next_music":
                    if (!music.CanNext) return "Chưa có bài kế tiếp. Anh có thể yêu cầu mở bài khác hoặc thêm bài vào hàng đợi.";
                    music.SendMedia("next");
                    return "Đang chuyển sang bài tiếp theo.";
                case "previous_music":
                    if (!music.CanPrevious) return "Chưa có bài trước trong phiên nghe này.";
                    music.SendMedia("previous");
                    return "Đang quay lại bài trước.";
                case "restart_music":
                    if (music.Playback == null) return "Chưa có bài để phát lại.";
                    music.SendMedia("seek:0");
                    music.SendMedia("play");
                    return "Đang phát lại từ đầu.";
                case "resume_music":
                    if (music.Playback == null) return "Anh cho em tên bài cần mở nhé.";
                    if (music.Playback.Playing) return "Nhạc đang phát.";
                    music.SendMedia("play");
                    return "Đã gửi lệnh phát tiếp.";
                case "favorite_music":
                    return music.SaveCurrentFavorite();
                case "music_volume":
                    if (music.Playback == null) return "Chưa có bài YouTube để chỉnh âm lượng.";
                    music.SetVolume(reply.Volume);
                    return "Đã gửi lệnh đặt âm lượng YouTube ở mức " + reply.Volume + "%.";
                case "pause_music":
                    if (music.Playback == null) return "Chưa có bài YouTube trong bảng.";
                    music.SendMedia("pause");
                    return "Đã gửi lệnh tạm dừng nhạc YouTube.";
                case "start_pomodoro":
                    if (!settings.On(Feature.Timer) && !settings.NotchOn(Feature.NotchTimer)) return "Pomodoro đang tắt trong Cài đặt.";
                    if (focus.EndUtcTicks > 0) return "Pomodoro đang chạy.";
                    ToggleTimer();
                    return "Đã bắt đầu " + (focus.OnBreak ? "phiên nghỉ" : "phiên tập trung") + ".";
                case "set_volume":
                    var volume = SystemVolume.SetLevel(reply.Volume / 100f);
                    return volume == null ? "Chưa chỉnh được âm lượng Windows." : "Âm lượng hệ thống đang ở " + Math.Round(volume.Level * 100) + "%.";
                default: return "Chưa có thao tác phù hợp.";
            }
        }

        private void ChangeIslandDisplay(string device)
        {
            if (closing || settings.NotchDisplay == device) return;
            island.Collapse(true);
            settings.NotchDisplay = device;
            if(NativeHost.Active){SaveSettings();return;}
            UpdateIslandPlacement();
            if (verificationPath == null) SaveSettings();
        }

        private async void UpdateWindowsNotices(bool requestAccess)
        {
            bool enabled = settings.NotchEnabled && settings.NotchWindowsNotifications;
            island.SetWindowsNoticesEnabled(enabled);
            if (enabled) await windowsNotices.StartAsync(requestAccess);
            else windowsNotices.Stop();
        }

        private void UpdateIslandPlacement()
        {
            Screen target = settings.NotchEnabled ? Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName == settings.NotchDisplay) : null;
            if (settings.NotchEnabled && !settings.DashboardEnabled && target == null) target = Screen.PrimaryScreen;
            island.Visibility = settings.NotchEnabled ? Visibility.Visible : Visibility.Collapsed;
            music.KeepPlayingWhenHidden(target != null && settings.On(Feature.YouTube));
            if (target == null)
            {
                CloseIslandWindow();
                if (!dashboardRoot.Children.Contains(island)) dashboardRoot.Children.Add(island);
                ScaleDockedIsland();
                return;
            }

            if (islandWindow == null)
            {
                dashboardRoot.Children.Remove(island);
                island.LayoutTransform = Transform.Identity;
                islandWindow = new IslandWindow(island, () => ChangeIslandDisplay(null));
                if (verificationPath != null) islandWindow.Opacity = 0;
            }
            islandWindow.MoveTo(target);
        }

        private void ApplyBoardVisibility(bool wasEnabled)
        {
            if (!settings.DashboardEnabled)
            {
                waitingForSecondary = false;
                if (IsVisible) Hide();
                if (fullscreen) LeaveFullscreen();
            }
            else if (!wasEnabled)
            {
                Opacity = verificationPath == null ? 1 : 0;
                ShowActivated = false;
                Show();
                ShowActivated = true;
                var secondary = Screen.AllScreens.FirstOrDefault(s => !s.Primary);
                if (secondary == null) waitingForSecondary = true;
                else EnterFullscreen(secondary);
            }
            UpdateTrayLabel();
        }

        private void ScaleDockedIsland()
        {
            if (islandWindow != null) return;
            double scale = Math.Min(1, Math.Min(dashboardRoot.ActualWidth / CanvasWidth, dashboardRoot.ActualHeight / CanvasHeight));
            if (scale > 0) island.LayoutTransform = new ScaleTransform(scale, scale);
        }

        private void CloseIslandWindow()
        {
            if (islandWindow == null) return;
            var window = islandWindow;
            islandWindow = null;
            window.ReleaseIsland();
        }

        private void NextScreen()
        {
            Screen[] screens = Screen.AllScreens.OrderByDescending(item => item.Primary).ThenBy(item => item.DeviceName).ToArray();
            if (screens.Length < 2) { UpdateScreenCaption(); return; }
            Screen current = fullscreen ? screens.FirstOrDefault(item => item.DeviceName == activeScreen) : Screen.FromHandle(new WindowInteropHelper(this).Handle);
            int currentIndex = Array.FindIndex(screens, item => current != null && item.DeviceName == current.DeviceName);
            EnterFullscreen(screens[(currentIndex + 1) % screens.Length]);
        }

        private void ToggleFullscreen()
        {
            if (fullscreen) LeaveFullscreen();
            else EnterFullscreen(Screen.FromHandle(new WindowInteropHelper(this).Handle));
        }

        private void EnterFullscreen(Screen target)
        {
            waitingForSecondary = false;
            if (!fullscreen)
            {
                windowedBounds = RestoreBounds;
                WindowState = WindowState.Normal;
                fullscreen = true;
                WindowStyle = WindowStyle.None;
                ResizeMode = ResizeMode.NoResize;
                UpdateFullscreenControl();
            }
            PlaceFullscreen(target);
            Dispatcher.BeginInvoke(new Action(() => { if (fullscreen && activeScreen == target.DeviceName) PlaceFullscreen(target); }), DispatcherPriority.Loaded);
            UpdateScreenCaption();
        }

        private void PlaceFullscreen(Screen target)
        {
            activeScreen = target.DeviceName;
            Topmost = !target.Primary;
            var bounds = target.Bounds;
            SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0014);
        }

        private void LeaveFullscreen()
        {
            fullscreen = false;
            activeScreen = null;
            Topmost = false;
            ResizeMode = ResizeMode.CanResize;
            WindowStyle = WindowStyle.SingleBorderWindow;
            UpdateFullscreenControl();
            if (!windowedBounds.IsEmpty && windowedBounds.Width > 0 && windowedBounds.Height > 0)
            {
                Left = windowedBounds.Left; Top = windowedBounds.Top;
                Width = windowedBounds.Width; Height = windowedBounds.Height;
            }
            UpdateScreenCaption();
        }

        private void UpdateFullscreenControl()
        {
            fullscreenButton.Content = Ui.Icon(fullscreen ? "M4,9 H9 V4 M20,9 H15 V4 M15,20 V15 H20 M9,20 V15 H4" :
                "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15", Ui.Ink, 15);
            string label = fullscreen ? "Thu về cửa sổ (F11)" : "Toàn màn hình (F11)";
            fullscreenButton.ToolTip = label;
            System.Windows.Automation.AutomationProperties.SetName(fullscreenButton, label);
        }

        private void UpdateScreenCaption()
        {
            Screen[] screens = Screen.AllScreens;
            screenButton.IsEnabled = screens.Length > 1;
            screenCaption.Text = screens.Length == 1 ? "Windows đang nhận 1 màn hình" : "Windows đang nhận " + screens.Length + " màn hình";
        }

        private void SessionChanged(object sender, Microsoft.Win32.SessionSwitchEventArgs args)
        {
            bool locked = args.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock;
            if (!locked && args.Reason != Microsoft.Win32.SessionSwitchReason.SessionUnlock) return;
            Dispatcher.BeginInvoke(new Action(() => {
                if (closing) return;
                sessionLocked = locked;
                island.PauseUpdates(locked);
                music.PauseUpdates(locked);
                if (islandWindow != null) islandWindow.PauseTabChecks(locked);
                if (locked) windowsNotices.Stop(); else UpdateWindowsNotices(false);
                nextMachine = nextCliCheck = DateTime.MinValue;
                Tick();
            }));
        }

        private void Tick()
        {
            if (closing) return;
            DateTime now = DateTime.UtcNow;
            if (focus.EndUtcTicks > 0 && focus.EndUtcTicks <= now.Ticks) CompleteTimer(true);
            bool board = settings.DashboardEnabled && IsVisible && WindowState != WindowState.Minimized;
            bool visible = !sessionLocked && (board || island.IsVisible);
            if (focus.EndUtcTicks > 0 && visible) RenderTimer();
            // Align the displayed seconds to the system clock without polling at 4 Hz.
            int delay = visible || focus.EndUtcTicks > 0 ? Math.Max(50, 1010 - now.Millisecond) : 10000;
            if (timer.Interval.TotalMilliseconds != delay) timer.Interval = TimeSpan.FromMilliseconds(delay);
            if (!visible) return;
            RenderClock();
            bool computer = board && settings.On(Feature.Computer);
            if (now >= nextMachine && (computer || settings.NotchOn(Feature.GpuAlert) ||
                settings.NotchOn(Feature.CpuAlert) || settings.NotchOn(Feature.RamAlert))) RefreshMachine(computer);
            if (now >= nextWeather && board && settings.On(Feature.Weather)) RefreshWeather();
            if (settings.UsesAi && ((board && settings.On(Feature.Ai)) || settings.NotchOn(Feature.NotchAi) || settings.NotchOn(Feature.AiAlert)))
            {
                if (now >= nextCodex) RefreshCodex();
                if (refreshAi.IsEnabled && !settings.ManualAiRefresh && !agyBusy && !claudeCliBusy && now >= nextCliCheck &&
                    (now >= nextAgy || (settings.ClaudeCliEnabled && settings.On(Feature.Claude) && now >= nextClaudeCli)))
                {
                    bool idle = Inactive();
                    nextCliCheck = now.AddSeconds(idle ? 30 : 4);
                    if (!idle)
                    {
                        if (now >= nextAgy) RefreshAgy();
                        else if (claudeUsage != null && claudeUsage.Time > DateTimeOffset.UtcNow.AddMinutes(-15))
                            nextClaudeCli = claudeUsage.Time.UtcDateTime.AddMinutes(15);
                        else RefreshClaudeCli();
                    }
                }
            }
            if ((board && settings.On(Feature.Vps)) || settings.NotchOn(Feature.VpsAlert))
            {
                if (UsesOracleTunnel && !settings.Oracle.Direct) oracleTunnel.KeepOpen(settings.Oracle);
                if (now >= nextVps && !string.IsNullOrEmpty(settings.VpsUrl)) RefreshVps();
            }
        }

        private void RenderClock()
        {
            DateTimeOffset now = DateTimeOffset.Now;
            bool sameMinute = lastClockMinute.Ticks / TimeSpan.TicksPerMinute == now.Ticks / TimeSpan.TicksPerMinute &&
                lastClockMinute.Offset == now.Offset;
            if (settings.DashboardEnabled && (IsVisible || verificationPath != null || seconds.Text == ""))
            {
                string value = now.ToString(":ss");
                if (seconds.Text != value) seconds.Text = value;
            }
            if (sameMinute) return;
            lastClockMinute = now;
            string time = now.ToString("HH:mm");
            if (clock.Text != time) clock.Text = time;
            island.SetClock(time, now.Date);
            string offset = (now.Offset < TimeSpan.Zero ? "−" : "+") + now.Offset.Duration().ToString("hh\\:mm");
            city.Text = "Giờ địa phương · GMT" + offset;
            dayPart.Text = now.Hour < 5 || now.Hour >= 22 ? "Đêm" : now.Hour < 12 ? "Sáng" : now.Hour < 18 ? "Chiều" : "Tối";
            weekday.Text = Vietnamese.TextInfo.ToTitleCase(now.ToString("dddd", Vietnamese));
            date.Text = now.ToString("d 'tháng' M, yyyy", Vietnamese);
            DateTime dayInVietnam = now.ToOffset(TimeSpan.FromHours(7)).Date;
            if (displayedLunarDay != dayInVietnam)
            {
                lunarDate.Text = VietnameseLunarCalendar.Display(dayInVietnam);
                displayedLunarDay = dayInVietnam;
            }
            double elapsed = now.TimeOfDay.TotalDays * 100;
            dayPercent.Text = Ui.Format(elapsed, "0", "%");
            dayMeter.Set(elapsed);
        }

        private TimerState NewFocus() { return new TimerState { Seconds = SafeMinutes(settings.FocusMinutes, 25) * 60 }; }
        private static int SafeMinutes(int value, int fallback) { return value >= 1 && value <= 180 ? value : fallback; }
        private int Duration() { return !focus.OnBreak ? SafeMinutes(settings.FocusMinutes, 25) : focus.Completed == 4 ? SafeMinutes(settings.LongBreakMinutes, 15) : SafeMinutes(settings.BreakMinutes, 5); }
        private int LeftSeconds() { return focus.EndUtcTicks > 0 ? Math.Max(0, (int)Math.Ceiling((focus.EndUtcTicks - DateTime.UtcNow.Ticks) / (double)TimeSpan.TicksPerSecond)) : focus.Seconds; }

        private void RenderTimer()
        {
            int left = LeftSeconds();
            string label = string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", left / 60, left % 60);
            if (timeRemaining.Text != label) timeRemaining.Text = label;
            string phase = focus.OnBreak ? (focus.Completed == 4 ? "Nghỉ dài" : "Nghỉ ngắn") : "Tập trung";
            timerStatus.Text = phase + (focus.EndUtcTicks > 0 ? " · Đang chạy" : left == Duration() * 60 ? " · Sẵn sàng" : " · Tạm dừng");
            island.SetTimer(label, phase, focus.EndUtcTicks > 0, focus.EndUtcTicks == 0 && left < Duration() * 60,
                Math.Max(0, Math.Min(100, 100.0 * (1 - left / (Duration() * 60.0)))));
            timerButton.Content = focus.EndUtcTicks > 0 ? "Tạm dừng" : left < Duration() * 60 ? "Tiếp tục" : "Bắt đầu";
            timerRound.Text = Math.Max(1, Math.Min(4, focus.Completed + (focus.OnBreak ? 0 : 1))) + "/4";
            for (int i = 0; i < dots.Length; i++)
                ((System.Windows.Shapes.Ellipse)dots[i]).Fill = i < focus.Completed ? Ui.Green : i == focus.Completed && !focus.OnBreak ? Ui.Blue : Ui.Line;
        }

        private void ToggleTimer()
        {
            if (focus.EndUtcTicks > 0)
            {
                int remaining = LeftSeconds();
                if (remaining == 0) { CompleteTimer(true); return; }
                focus.Seconds = remaining;
                focus.EndUtcTicks = 0;
            }
            else focus.EndUtcTicks = DateTime.UtcNow.AddSeconds(focus.Seconds).Ticks;
            SaveTimer();
        }

        private void ResetTimer() { focus.Seconds = Duration() * 60; focus.EndUtcTicks = 0; SaveTimer(); }
        private void SkipTimer() { CompleteTimer(false); }

        private void CompleteTimer(bool completed)
        {
            if (focus.OnBreak && focus.Completed >= 4) focus.Completed = 0;
            if (!focus.OnBreak && completed) focus.Completed++;
            focus.OnBreak = !focus.OnBreak;
            focus.EndUtcTicks = 0;
            focus.Seconds = Duration() * 60;
            if (completed && verificationPath == null)
            {
                if (settings.On(Feature.TimerSound)) System.Media.SystemSounds.Asterisk.Play();
                island.Publish("pomodoro", focus.OnBreak ? "Đã hết giờ tập trung" : "Đã hết giờ nghỉ",
                    focus.OnBreak ? "Bắt đầu phiên nghỉ khi sẵn sàng" : "Đến phiên tập trung tiếp theo", 2);
            }
            SaveTimer();
        }

        private void SaveTimer()
        {
            settings.Timer = focus;
            if (verificationPath == null) SaveSettings();
            RenderTimer();
        }

        private void SaveSettings()
        {
            if (verificationPath != null) return;
            try { settings.Save(); }
            catch (Exception error)
            {
                if (!(error is IOException) && !(error is UnauthorizedAccessException)) throw;
                screenCaption.Text = "Windows chưa lưu được cài đặt.";
            }
        }

        private async void RefreshMachine(bool computer)
        {
            if (machineBusy) return;
            machineBusy = true;
            bool diskEnabled = computer && settings.On(Feature.Disk);
            bool networkEnabled = computer && settings.On(Feature.Network);
            bool gpuEnabled = settings.NotchOn(Feature.GpuAlert) ||
                (computer && (settings.On(Feature.Gpu) || settings.On(Feature.Temperature) || settings.On(Feature.Uptime)));
            nextMachine = DateTime.UtcNow.AddMilliseconds(computer ? 1900 : 4900);
            try
            {
                lastMachine = await Task.Run(() => machine.Sample(diskEnabled, networkEnabled, gpuEnabled));
                if (closing) return;
                if (computer) RenderMachine(lastMachine); else CheckMachineAlerts(lastMachine);
            }
            finally { machineBusy = false; }
        }

        private void RenderMachine(MachineSample sample)
        {
            computerStatus.Text = "●  Trực tuyến";
            computerStatus.Foreground = Ui.Green;
            readouts[0].Set(sample.Cpu, Ui.Format(sample.Cpu, "0", "%"), Environment.ProcessorCount + " luồng");
            readouts[1].Set(Ui.Percent(sample.MemoryUsed, sample.MemoryTotal), Ui.Format(Ui.Percent(sample.MemoryUsed, sample.MemoryTotal), "0", "%"), Ui.Capacity(sample.MemoryUsed, sample.MemoryTotal));
            readouts[2].Set(sample.Gpu, Ui.Format(sample.Gpu, "0", "%"), Ui.Capacity(sample.GpuUsed, sample.GpuTotal));
            readouts[3].Set(sample.Temperature, Ui.Format(sample.Temperature, "0", "°"), "GPU · °C");
            disk.Text = (sample.Drive ?? "") + "  " + Ui.Capacity(sample.DiskUsed, sample.DiskTotal);
            diskMeter.Set(Ui.Percent(sample.DiskUsed, sample.DiskTotal));
            networkDown.Text = "↓ " + Ui.Speed(sample.Down);
            networkUp.Text = "↑ " + Ui.Speed(sample.Up);
            uptime.Text = string.Format("{0} ngày {1:00} giờ", sample.Uptime.Days, sample.Uptime.Hours);
            fan.Text = "Quạt GPU  " + Ui.Format(sample.Fan, "0", "%");
            CheckMachineAlerts(sample);
        }

        private void CheckMachineAlerts(MachineSample sample)
        {
            ObserveWarning("gpu-hot", "Nhiệt độ GPU cao", sample.Temperature, 85, "°C", 3, 3);
            ObserveWarning("cpu-high", "CPU tải cao", sample.Cpu, 95, "%", 3, 2);
            ObserveWarning("ram-high", "RAM gần đầy", Ui.Percent(sample.MemoryUsed, sample.MemoryTotal), 90, "%", 3, 2);
        }

        private void ObserveWarning(string key, string title, double? value, double limit, string unit, int samples, int priority)
        {
            if (!value.HasValue || verificationPath != null || !settings.NotchOn(key == "cpu-high" ? Feature.CpuAlert :
                key == "ram-high" ? Feature.RamAlert : Feature.GpuAlert)) return;
            int count;
            warningSamples.TryGetValue(key, out count);
            if (value >= limit && count < samples)
            {
                count++;
                if (count == samples) island.Publish(key, title, Ui.Format(value, "0.#", " " + unit), priority);
            }
            else if (value < limit - 4 || (value < limit && count < samples)) count = 0;
            warningSamples[key] = count;
        }

        private async void RefreshWeather()
        {
            if (weatherBusy) return;
            weatherBusy = true;
            double lat = settings.Latitude, lon = settings.Longitude;
            nextWeather = DateTime.UtcNow.AddMinutes(15);
            try
            {
                WeatherSample sample = await Data.Weather(settings);
                if (lat != settings.Latitude || lon != settings.Longitude || closing) return;
                lastWeather = sample; weatherError = false;
            }
            catch (Exception error)
            {
                if (!Data.IsRemoteError(error)) throw;
                if (lat != settings.Latitude || lon != settings.Longitude || closing) return;
                weatherError = true;
                nextWeather = DateTime.UtcNow.AddMinutes(2);
            }
            finally { weatherBusy = false; }
            RenderWeather();
        }

        private void ChooseWeatherLocation()
        {
            var chooser = new WeatherLocationWindow(settings.Location) { Owner = this };
            if (chooser.ShowDialog() != true) return;
            WeatherLocation previous = settings.Location;
            settings.Location = chooser.Result;
            SaveSettings();
            UpdateWeatherLocation(previous);
            Tick();
        }

        private void UpdateWeatherLocation(WeatherLocation previous)
        {
            if (previous.Latitude != settings.Latitude || previous.Longitude != settings.Longitude)
            {
                lastWeather = null; weatherError = false; nextWeather = DateTime.MinValue;
            }
            RenderWeather();
        }

        private void RenderWeather()
        {
            if (lastWeather == null)
            {
                temperature.Text = "—"; highLow.Text = "—"; humidity.Text = "—"; wind.Text = "—"; uv.Text = "—";
                weatherDescription.Text = weatherError ? "Chưa có dữ liệu" : "Đang tải";
                weatherStatus.Text = settings.City + (weatherError ? " · Mất kết nối" : " · Open-Meteo");
                weatherIcon.Content = Ui.Icon(Ui.CloudIcon, Ui.Blue, 36);
                return;
            }
            int code = lastWeather.Code;
            string icon = Ui.CloudIcon;
            Brush color = Ui.Blue;
            string label = "Có mây";
            if (code == 0)
            {
                label = lastWeather.IsDay ? "Trời quang" : "Đêm quang";
                color = lastWeather.IsDay ? Ui.Yellow : Ui.Purple;
                icon = lastWeather.IsDay ? "M12,7 A5,5 0 1 1 11.99,7 M12,1 V4 M12,20 V23 M1,12 H4 M20,12 H23 M4,4 L6,6 M18,18 L20,20 M4,20 L6,18 M18,6 L20,4" : "M20,15 A9,9 0 1 1 9,4 A8,8 0 0 0 20,15 Z";
            }
            else if (code == 45 || code == 48) label = "Sương mù";
            else if (code >= 95) label = "Dông";
            else if (code >= 71 && code <= 77 || code == 85 || code == 86) label = "Tuyết";
            else if (code >= 51) label = code < 60 ? "Mưa phùn" : "Mưa";
            else if (code < 0) label = "Thời tiết";
            if (code >= 51 && label != "Tuyết") icon = "M7,15 H18 A4,4 0 0 0 19,7 A7,7 0 0 0 6,6 A4.5,4.5 0 0 0 7,15 Z M8,18 L7,21 M13,18 L12,21 M18,18 L17,21";
            weatherIcon.Content = Ui.Icon(icon, color, 36);
            temperature.Text = Ui.Format(lastWeather.Temperature, "0", "°");
            weatherDescription.Text = label;
            highLow.Text = "C " + Ui.Format(lastWeather.High, "0", "°") + "  ·  T " + Ui.Format(lastWeather.Low, "0", "°");
            humidity.Text = Ui.Format(lastWeather.Humidity, "0", "%");
            wind.Text = Ui.Format(lastWeather.Wind, "0", " km/h");
            uv.Text = Ui.Format(lastWeather.Uv, "0.#");
            weatherStatus.Text = settings.City + (weatherError ? " · Dữ liệu lần trước" : " · Open-Meteo");
        }

        private async void RefreshQuotas()
        {
            if (!refreshAi.IsEnabled || closing) return;
            refreshAi.IsEnabled = island.RefreshAiButton.IsEnabled = false;
            refreshLabel.Text = "Đang đọc…";
            try
            {
                RefreshCodex();
                bool readingClaude = claudeCliBusy;
                while (!closing && claudeCliBusy) await Task.Delay(150);
                if (!closing && !sessionLocked && !agyBusy) RefreshAgy();
                while (!closing && agyBusy) await Task.Delay(150);
                if (!closing && !readingClaude && !sessionLocked) RefreshClaudeCli();
                await Task.Delay(450);
                while (!closing && (codexBusy || agyBusy || claudeCliBusy)) await Task.Delay(150);
            }
            finally { refreshLabel.Text = "Làm mới"; refreshAi.IsEnabled = island.RefreshAiButton.IsEnabled = true; }
        }

        private async void RefreshCodex()
        {
            if (codexBusy) return;
            if (!settings.On(Feature.Codex) && !settings.On(Feature.Claude)) { nextCodex = DateTime.MaxValue; return; }
            codexBusy = true;
            nextCodex = DateTime.UtcNow.AddSeconds(45);
            try
            {
                bool hadCodex = lastCodex != null;
                if (settings.On(Feature.Codex)) lastCodex = await Task.Run(new Func<CodexSample>(Data.Codex));
                if (hadCodex && lastCodex == null && !closing)
                    island.Publish("codex-status", "Codex chưa có dữ liệu", "Chưa đọc được hạn mức từ nhật ký trên máy", 1);
                if (settings.On(Feature.Claude)) claudeUsage = Usage.ReadClaude();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { codexBusy = false; }
            if (!closing) RenderAi();
        }

        private void RenderAi()
        {
            if (settings.ClaudeCliEnabled && claudeCliUsage != null && (claudeUsage == null || claudeCliUsage.Time >= claudeUsage.Time))
                claude.Apply(claudeCliUsage.Five, claudeCliUsage.Week, "Claude Code", claudeCliStatus ?? "Usage · Cập nhật " + claudeCliUsage.Time.ToLocalTime().ToString("dd/MM HH:mm"));
            else if (claudeUsage == null) claude.SetManual(settings.ClaudeFive, settings.ClaudeWeek,
                settings.ClaudeCliEnabled ? (claudeCliStatus ?? (claudeCliBusy ? "Đang đọc Usage của Claude Code…" : "Bấm Làm mới để đọc hạn mức.")) : "Bật đọc Usage của Claude Code trong Cài đặt.");
            else claude.Apply(claudeUsage.Five, claudeUsage.Week, "Claude Code", "Cập nhật " + claudeUsage.Time.ToLocalTime().ToString("dd/MM HH:mm"));
            if (agyUsage == null && agyBusy) gemini.Apply(null, null, "Đang đọc", "Đang kiểm tra hạn mức Antigravity…");
            else if (agyUsage == null && !settings.GeminiFive.HasValue && !settings.GeminiWeek.HasValue &&
                agyStatus != null && agyStatus.StartsWith("Google yêu cầu", StringComparison.Ordinal))
                gemini.Apply(null, null, "Cần xác minh", agyStatus);
            else if (agyUsage == null) gemini.SetManual(settings.GeminiFive, settings.GeminiWeek, agyStatus ?? (settings.ManualAiRefresh ? "Bấm Làm mới để đọc hạn mức." : "Tự động qua Antigravity CLI sau khi đăng nhập."));
            else gemini.Apply(agyUsage.Five, agyUsage.Week, "Antigravity CLI", agyStatus ?? ("Nhóm Gemini · Cập nhật " + agyUsage.Time.ToLocalTime().ToString("dd/MM HH:mm")));
            if (lastCodex == null)
            {
                aiUpdated.Text = "";
                codex.Apply(null, null, "Chưa có dữ liệu", "Đọc hạn mức từ nhật ký Codex trên máy.");
            }
            else
            {
                aiUpdated.Text = "Codex " + lastCodex.Time.ToLocalTime().ToString("dd/MM HH:mm");
                codex.Apply(lastCodex.Five, lastCodex.Week, "Tự động", "Nhật ký Codex · " + lastCodex.Time.ToLocalTime().ToString("dd/MM HH:mm"));
            }
            island.SetAi(claude.IslandSummary, codex.IslandSummary, gemini.IslandSummary);
            CheckAiLimit("claude-quota", "Claude Code", claude);
            CheckAiLimit("codex-quota", "Codex", codex);
            CheckAiLimit("gemini-quota", "Antigravity", gemini);
        }

        private void CheckAiLimit(string key, string name, Provider provider)
        {
            if (verificationPath != null || !settings.NotchOn(Feature.AiAlert) ||
                !settings.On(provider == claude ? Feature.Claude : provider == codex ? Feature.Codex : Feature.Antigravity)) return;
            double? lowest = provider.LowestRemaining;
            if (lowest <= 10 && !warningSamples.ContainsKey(key))
            {
                warningSamples[key] = 1;
                island.Publish(key, name + " sắp hết hạn mức", provider.IslandSummary, 1);
            }
            else if (lowest > 15) warningSamples.Remove(key);
        }

        private void EnableClaudeCli()
        {
            if (closing) return;
            settings.ClaudeCliEnabled = true;
            SaveSettings();
            nextClaudeCli = DateTime.MinValue;
            if (!settings.ManualAiRefresh && !sessionLocked) RefreshClaudeCli();
            else RenderAi();
        }

        private async void RefreshClaudeCli()
        {
            if (!settings.ClaudeCliEnabled || claudeCliBusy || !settings.On(Feature.Claude) || !settings.UsesAi) return;
            claudeCliBusy = true;
            claudeCliStatus = null;
            nextClaudeCli = DateTime.UtcNow.AddMinutes(15);
            RenderAi();
            try
            {
                ClaudeCliResult result = await Task.Run(new Func<ClaudeCliResult>(ClaudeCli.Read));
                if (closing || !settings.ClaudeCliEnabled) return;
                if (result.Snapshot != null) claudeCliUsage = result.Snapshot;
                claudeCliStatus = result.Status == null || claudeCliUsage == null ? result.Status :
                    "Dữ liệu lần đọc trước · " + claudeCliUsage.Time.ToLocalTime().ToString("dd/MM HH:mm");
                if (result.Status != null && result.Status != lastClaudeNotice)
                    island.Publish("claude-status", "Claude Code chưa cập nhật", result.Status, 1);
                else if (result.Status == null && lastClaudeNotice != null && result.Snapshot != null)
                    island.Publish("claude-status", "Claude Code đã cập nhật", "Hạn mức hiện tại đã được đọc", 1);
                lastClaudeNotice = result.Status;
                RenderAi();
            }
            finally { claudeCliBusy = false; }
        }

        private async void RefreshAgy()
        {
            if (agyBusy) return;
            if (!settings.On(Feature.Antigravity)) { nextAgy = DateTime.MaxValue; return; }
            agyBusy = true;
            nextAgy = DateTime.UtcNow.AddMinutes(15);
            RenderAi();
            try
            {
                AgyResult result = await Task.Run(new Func<AgyResult>(Usage.Antigravity));
                if (result.Snapshot != null) agyUsage = result.Snapshot;
                agyStatus = result.Snapshot == null && agyUsage != null ? "Dữ liệu cũ · " + result.Status : result.Status;
            }
            finally { agyBusy = false; }
            if (!closing) RenderAi();
        }

        private async void RefreshVps()
        {
            string url = settings.VpsUrl;
            if (vpsBusy || string.IsNullOrEmpty(url)) return;
            var profile = settings.Oracle;
            vpsBusy = true;
            nextVps = DateTime.UtcNow.AddSeconds(20);
            try
            {
                VpsSample response = UsesOracleTunnel && profile.Direct ? await oracleTunnel.ReadDirect(profile) : await Data.Vps(url);
                if (url != settings.VpsUrl || profile != settings.Oracle || closing || !settings.UsesVps) return;
                lastVps = response; vpsError = false;
                if (missedVpsSamples >= 2) island.Publish("vps", "VPS đã kết nối lại", vpsName.Text, 1);
                missedVpsSamples = 0;
                if (response.Cpu.HasValue) vpsChart.Add(response.Cpu.Value);
            }
            catch (Exception error)
            {
                if (!Data.IsRemoteError(error)) throw;
                if (url != settings.VpsUrl || profile != settings.Oracle || closing || !settings.UsesVps) return;
                vpsError = true;
                if (++missedVpsSamples == 2) island.Publish("vps", "VPS mất kết nối", "Chưa nhận được số liệu từ máy chủ", 3);
                if (UsesOracleTunnel && !profile.Direct && lastVps == null) nextVps = DateTime.UtcNow.AddSeconds(5);
            }
            finally { vpsBusy = false; }
            RenderVps();
        }

        private void RenderVps()
        {
            bool configured = !string.IsNullOrEmpty(settings.VpsUrl);
            var data = lastVps ?? new VpsSample();
            vpsName.Text = settings.VpsName ?? data.Name ?? "";
            vpsName.MaxWidth = 125;
            vpsStatus.Text = !configured ? "Chưa kết nối" : vpsError ? "Mất kết nối" : lastVps == null ? "Đang kết nối" : "●  " + (data.UptimeDays.HasValue ? Ui.Format(data.UptimeDays, "0.#", " ngày") : "Trực tuyến");
            vpsStatus.Foreground = vpsError ? Ui.Orange : lastVps != null ? Ui.Green : Ui.Muted;
            vpsCores.Text = "CPU" + (data.Vcpu.HasValue ? " · " + Ui.Format(data.Vcpu, "0", " vCPU") : "");
            vpsCpu.Text = Ui.Format(data.Cpu, "0", "%");
            vpsRam.Text = Ui.Capacity(data.MemoryUsed, data.MemoryTotal);
            vpsDisk.Text = Ui.Capacity(data.DiskUsed, data.DiskTotal);
            vpsRamMeter.Set(Ui.Percent(data.MemoryUsed, data.MemoryTotal));
            vpsDiskMeter.Set(Ui.Percent(data.DiskUsed, data.DiskTotal));
            vpsRx.Text = "↓ " + Ui.Speed(data.Down);
            vpsTx.Text = "↑ " + Ui.Speed(data.Up);
            vpsLatency.Text = (UsesOracleTunnel && settings.Oracle.Direct ? "SSH  " : "HTTP  ") + Ui.Format(data.Latency, "0", " ms");
            vpsServices.Children.Clear();
            foreach (var service in data.Services)
            {
                var label = Ui.Text(service.Key, 12, Ui.Ink);
                label.MaxWidth = 70;
                var badge = Ui.Pill(Ui.Horizontal(Ui.Dot(service.Value ? Ui.Green : Ui.Red, 5), Ui.Space(4), label));
                badge.Padding = new Thickness(6, 3, 6, 3);
                badge.Margin = new Thickness(0, 4, 4, 0);
                vpsServices.Children.Add(badge);
            }
            vpsHint.Margin = new Thickness(0, 0, 5, 0);
            vpsHint.Text = !configured ? "SSH hoặc URL JSON" : vpsError ?
                (UsesOracleTunnel && oracleTunnel.LastError != null ? oracleTunnel.LastError : lastVps == null ? "Chưa đọc được dữ liệu từ VPS." : "Đang hiển thị dữ liệu từ lần kết nối trước.") :
                lastVps == null ? "Đang đọc số liệu VPS…" : UsesOracleTunnel ? (settings.Oracle.Direct ?
                    (settings.Oracle.Mode == "windows" ? "Windows Server · SSH" : "Linux · SSH") : "Dịch vụ Linux · SSH") : data.Services.Count == 0 ? "URL chưa cung cấp trạng thái dịch vụ." : "";
            vpsHint.ToolTip = vpsHint.Text;
        }

        private bool UsesOracleTunnel { get { return settings.Oracle != null && settings.VpsUrl == settings.Oracle.MetricsUrl; } }

        private void SetupOracle()
        {
            if (closing || vpsSetupOpen) return;
            vpsSetupOpen = true;
            try
            {
                var setup = new OracleSetupWindow(settings.Oracle);
                if (setup.ShowDialog() != true) return;
                settings.Oracle = setup.Result;
                settings.VpsUrl = setup.Result.MetricsUrl;
                SaveSettings();
                ResetVpsConnection();
                Tick();
            }
            finally { vpsSetupOpen = false; }
        }

        private void ResetVpsConnection()
        {
            oracleTunnel.Restart();
            lastVps = null; vpsError = false; missedVpsSamples = 0; vpsChart.Clear(); nextVps = DateTime.MinValue;
            RenderVps();
        }

        private void OpenGuide()
        {
            if (closing) return;
            var editor = OwnedWindows.OfType<SettingsWindow>().FirstOrDefault(window => window.IsVisible);
            if (editor != null)
            {
                if (editor.IsEnabled) { editor.Activate(); editor.ShowGuide(); }
                return;
            }
            if (!IsEnabled || OwnedWindows.OfType<Window>().Any(window => window.IsVisible && window.IsActive)) return;
            EditSettings(false, true);
        }

        private void EditSettings() { EditSettings(false); }

        private void EditSettings(bool openGemini, bool welcome = false)
        {
            if(NativeHost.Active){
                var form=new SettingsWindow(settings,openGemini,welcome);
                if(form.ShowDialog()==true)settings.Save();
                return;
            }
            if (closing) return;
            var existing = Application.Current == null ? null : Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(w => w.IsVisible);
            if (existing != null) { existing.Activate(); if (welcome) existing.ShowGuide(); return; }
            bool wasEnabled = settings.DashboardEnabled;
            WeatherLocation previous = settings.Location;
            string url = settings.VpsUrl;
            bool claudeEnabled = settings.ClaudeCliEnabled;
            bool vpsWasActive = settings.UsesVps;
            bool hadTimer = settings.On(Feature.Timer) || settings.NotchOn(Feature.NotchTimer);
            bool hadClaude = settings.UsesAi && settings.On(Feature.Claude);
            bool hadCodex = settings.UsesAi && settings.On(Feature.Codex);
            bool hadAgy = settings.UsesAi && settings.On(Feature.Antigravity);
            bool focusReady = focus.EndUtcTicks == 0 && focus.Seconds == Duration() * 60;
            var oldOracle = settings.Oracle;
            var editor = new SettingsWindow(settings, openGemini, welcome);
            if (IsVisible) editor.Owner = this;
            else editor.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            if (welcome) editor.ContentRendered += (s, e) => Settings.MarkWelcomed();
            if (editor.ShowDialog() != true) return;
            if (hadTimer && !settings.On(Feature.Timer) && !settings.NotchOn(Feature.NotchTimer) && focus.EndUtcTicks > 0)
            {
                focus.Seconds = Math.Max(1, LeftSeconds());
                focus.EndUtcTicks = 0;
            }
            if (island.ScreenRecording && !settings.NotchOn(Feature.Recording)) island.StopScreenRecording();
            ApplyFeatures();
            UpdateShortcuts();
            ConfigureGemini();
            // Show the new video host before releasing the separate Notch window.
            if (!wasEnabled && settings.DashboardEnabled) ApplyBoardVisibility(false);
            UpdateIslandPlacement();
            if (wasEnabled || !settings.DashboardEnabled) ApplyBoardVisibility(wasEnabled);
            if (focusReady) focus.Seconds = Duration() * 60;
            SaveTimer();
            UpdateWindowsNotices(true);
            UpdateWeatherLocation(previous);
            if (url != settings.VpsUrl || oldOracle != settings.Oracle || vpsWasActive != settings.UsesVps) ResetVpsConnection();
            if (claudeEnabled != settings.ClaudeCliEnabled || !hadClaude) nextClaudeCli = DateTime.MinValue;
            if (!hadCodex || !hadClaude) nextCodex = DateTime.MinValue;
            if (!hadAgy) nextAgy = DateTime.MinValue;
            nextMachine = nextCliCheck = DateTime.MinValue;
            foreach (var key in warningSamples.Keys.Where(key => !island.AllowsNotice(key)).ToArray()) warningSamples.Remove(key);
            seconds.Text = "";
            RenderClock(); RenderAi(); RenderVps(); Tick();
            if (editor.SearchAfterSave && settings.On(Feature.YouTube)) OpenMusicSearch(null);
        }

        private async void Verify()
        {
            try
            {
                string expectedToast = Environment.GetEnvironmentVariable("DASHBOARD_VERIFY_WINDOWS_TOAST");
                if (!string.IsNullOrEmpty(expectedToast))
                {
                    await VerifyWindowsToast(expectedToast);
                    Close();
                    return;
                }
                await Task.Run(new Func<MachineSample>(machine.Read));
                await Task.Delay(1200);
                MachineSample sample = await Task.Run(new Func<MachineSample>(machine.Read));
                RenderMachine(sample);
                var weatherTask = Data.Weather(settings);
                lastCodex = await Task.Run(new Func<CodexSample>(Data.Codex));
                RenderAi();
                string weatherErrorType = "";
                try { lastWeather = await weatherTask; }
                catch (Exception error) { if (!Data.IsRemoteError(error)) throw; weatherError = true; weatherErrorType = " (" + error.GetBaseException().Message + ")"; }
                RenderWeather();
                focus.Seconds = 2;
                ToggleTimer();
                bool running = focus.EndUtcTicks > 0;
                ToggleTimer();
                bool paused = focus.EndUtcTicks == 0 && focus.Seconds == 2;
                CompleteTimer(true);
                bool advanced = focus.OnBreak && focus.Completed == 1;
                focus = NewFocus(); RenderTimer(); RenderClock(); UpdateScreenCaption();
                Screen screen = Screen.AllScreens.FirstOrDefault(item => !item.Primary) ?? Screen.PrimaryScreen;
                EnterFullscreen(screen);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
                WindowRect rect;
                bool fullSize = GetWindowRect(new WindowInteropHelper(this).Handle, out rect) && rect.Left == screen.Bounds.Left && rect.Top == screen.Bounds.Top && rect.Right == screen.Bounds.Right && rect.Bottom == screen.Bounds.Bottom;
                Point beforeIsland = surface.TranslatePoint(new Point(), dashboardRoot);
                Point notchPosition = island.TranslatePoint(new Point(), dashboardRoot);
                bool islandCentered = Math.Abs(notchPosition.X + island.ActualWidth * ((ScaleTransform)island.LayoutTransform).ScaleX / 2 - dashboardRoot.ActualWidth / 2) <= 2 && notchPosition.Y < 20;
                CaptureDashboard(verificationPath + ".png");
                island.Expand();
                await Task.Delay(600);
                bool expanded = island.Height > 200;
                bool overlayStable = beforeIsland == surface.TranslatePoint(new Point(), dashboardRoot);
                CaptureDashboard(verificationPath + "-notch.png");
                island.OpenGemini(false);
                await Task.Delay(530);
                bool geminiOpens = island.GeminiVisible;
                CaptureDashboard(verificationPath + "-gemini.png");
                island.ToggleControlCenter();
                await Task.Delay(520);
                bool controlsOpened = island.ControlCenterVisible;
                var systemVolume = SystemVolume.Read();
                bool systemVolumeRead = systemVolume != null && systemVolume.Level >= 0 && systemVolume.Level <= 1;
                CaptureDashboard(verificationPath + "-control-center.png");
                themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool switchedToLight = Ui.IsLight && settings.UseLightTheme && Ui.Ink.Color.R < 60;
                CaptureDashboard(verificationPath + "-sang.png");
                themeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                bool switchedToDark = !Ui.IsLight && !settings.UseLightTheme && Ui.Ink.Color.R > 200;
                island.ToggleControlCenter();
                bool controlsReturned = !island.ControlCenterVisible;
                island.Collapse(false);
                await Task.Delay(550);
                bool collapsed = island.Height < 38;
                island.Visibility = Visibility.Collapsed;
                bool notchCanHide = !island.IsVisible;
                island.Visibility = Visibility.Visible;
                Screen other = Screen.AllScreens.FirstOrDefault(item => item.DeviceName != screen.DeviceName) ?? screen;
                ChangeIslandDisplay(other.DeviceName);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                IntPtr notchHandle = islandWindow == null ? IntPtr.Zero : new WindowInteropHelper(islandWindow).Handle;
                bool notchDetached = islandWindow != null && ReferenceEquals(islandWindow.Content, island) &&
                    notchHandle != IntPtr.Zero && Screen.FromHandle(notchHandle).DeviceName == other.DeviceName;
                island.Expand();
                island.ToggleControlCenter();
                await Task.Delay(580);
                bool floatingControls = island.ControlCenterVisible;
                var workArea = other.WorkingArea;
                WindowRect expandedNotch;
                bool floatingCentered = GetWindowRect(notchHandle, out expandedNotch) && expandedNotch.Top == workArea.Top &&
                    Math.Abs(expandedNotch.Left + expandedNotch.Right - (workArea.Left * 2 + workArea.Width)) <= 4;
                WindowRect unchangedDashboard;
                bool dashboardStayed = GetWindowRect(new WindowInteropHelper(this).Handle, out unchangedDashboard) &&
                    unchangedDashboard.Left == rect.Left && unchangedDashboard.Top == rect.Top &&
                    unchangedDashboard.Right == rect.Right && unchangedDashboard.Bottom == rect.Bottom;
                dashboardRoot.Visibility = Visibility.Collapsed;
                bool detachedIndependent = island.IsVisible;
                dashboardRoot.Visibility = Visibility.Visible;
                ChangeIslandDisplay(@"\\.\DISPLAY-TEST-MISSING");
                bool missingDisplayFallback = islandWindow == null && dashboardRoot.Children.Contains(island) && settings.NotchDisplay.EndsWith("-MISSING");
                ChangeIslandDisplay(null);
                File.WriteAllLines(verificationPath + ".txt", new[] { "screens=" + Screen.AllScreens.Length, "cpu=" + sample.Cpu,
                    "ram=" + sample.MemoryTotal, "gpu=" + sample.Gpu, "gpu_temp=" + sample.Temperature, "disk=" + sample.DiskTotal,
                    "network_counters=" + sample.Down.HasValue, "weather=" + (lastWeather != null) + weatherErrorType, "codex=" + (lastCodex != null),
                    "timer_start_pause_advance=" + (running && paused && advanced), "fullscreen_matches_screen=" + fullSize,
                    "day_meter_width=" + dayMeter.ActualWidth, "theme_light=" + switchedToLight, "theme_dark=" + switchedToDark,
                    "notch_centered=" + islandCentered, "notch_expanded=" + expanded, "notch_collapsed=" + collapsed,
                    "notch_overlay_stable=" + overlayStable, "notch_can_hide=" + notchCanHide,
                    "notch_detached=" + notchDetached, "notch_floating_centered=" + floatingCentered, "dashboard_stayed=" + dashboardStayed,
                    "notch_independent=" + detachedIndependent, "notch_missing_display_fallback=" + missingDisplayFallback,
                    "control_center_opened=" + controlsOpened, "control_center_returned=" + controlsReturned,
                    "control_center_floating=" + floatingControls, "system_volume_read=" + systemVolumeRead, "gemini_opens=" + geminiOpens });
            }
            catch (Exception error) { File.WriteAllText(verificationPath + ".txt", error.ToString()); }
            Close();
        }

        private async Task VerifyWindowsToast(string marker)
        {
            var result = new TaskCompletionSource<WindowsNotice>();
            string status = "";
            island.SetWindowsNoticesEnabled(true);
            using (var probe = new WindowsNotices((notice, isNew) =>
            {
                if (!isNew || notice.Title != marker) return;
                island.AddWindowsNotice(notice, true);
                result.TrySetResult(notice);
            }, message => { status = message; }))
            {
                await probe.StartAsync(false);
                File.WriteAllText(verificationPath + ".ready", status);
                bool received = await Task.WhenAny(result.Task, Task.Delay(10500)) == result.Task;
                bool initialBanner = received && island.HasWindowsToast;
                bool afterFourSeconds = false, expired = false, retained = false;
                if (received)
                {
                    await Task.Delay(4300);
                    afterFourSeconds = island.HasWindowsToast;
                    await Task.Delay(1000);
                    expired = !island.HasWindowsToast;
                    island.Expand();
                    await Task.Delay(550);
                    retained = island.ShowingWindowsHistory;
                    CaptureDashboard(verificationPath + "-lich-su.png");
                }
                File.WriteAllLines(verificationPath + ".txt", new[] { "received_live_windows_toast=" + received,
                    "banner_initial=" + initialBanner, "banner_at_4s=" + afterFourSeconds, "banner_expired_at_5s=" + expired,
                    "hover_history=" + retained, "api_status=" + status });
            }
        }

        private void CaptureDashboard(string path)
        {
            dashboardRoot.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(dashboardRoot.ActualWidth), (int)Math.Ceiling(dashboardRoot.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(dashboardRoot);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }

        private sealed class Readout
        {
            public readonly FrameworkElement Root;
            private readonly Gauge gauge;
            private readonly TextBlock value, details;

            public Readout(string name, Brush color)
            {
                gauge = new Gauge(color);
                value = Ui.Text("—", 22, Ui.Ink, true);
                value.HorizontalAlignment = HorizontalAlignment.Center;
                var ring = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
                ring.Children.Add(gauge); ring.Children.Add(value);
                var caption = Ui.Text(name, 15, Ui.Ink, true);
                caption.HorizontalAlignment = HorizontalAlignment.Center;
                details = Ui.Text("—", 12, Ui.Muted);
                details.HorizontalAlignment = HorizontalAlignment.Center;
                Root = Ui.Well(Ui.Vertical(ring, Ui.Space(0, 4), caption, Ui.Space(0, 1), details), new Thickness(5, 4, 5, 4));
                Root.Margin = new Thickness(3, 0, 3, 0);
            }

            public void Set(double? amount, string label, string detail) { gauge.Set(amount); value.Text = label; details.Text = detail; }
        }

        private sealed class Provider
        {
            public readonly FrameworkElement Root;
            private readonly TextBlock tag, hint, fiveValue, weekValue;
            private readonly Meter fiveMeter, weekMeter;
            private readonly Brush accent;
            private double? fiveRemaining, weekRemaining;
            public double? LowestRemaining
            {
                get { return fiveRemaining.HasValue && weekRemaining.HasValue ? Math.Min(fiveRemaining.Value, weekRemaining.Value) : fiveRemaining ?? weekRemaining; }
            }
            public string IslandSummary
            {
                get
                {
                    if (!LowestRemaining.HasValue) return fiveValue.Text != "—" ? fiveValue.Text : weekValue.Text != "—" ? weekValue.Text : tag.Text;
                    return "5h " + Ui.Format(fiveRemaining, "0", "%") + "   ·   Tuần " + Ui.Format(weekRemaining, "0", "%");
                }
            }

            public Provider(string name, string badge, Brush color)
            {
                accent = color;
                tag = Ui.Text("", 11, Ui.Muted, true);
                hint = Ui.Text("", 11, Ui.Muted);
                fiveValue = Ui.Text("—", 12, color, true);
                weekValue = Ui.Text("—", 12, color, true);
                fiveMeter = new Meter(color, true) { Height = 5 };
                weekMeter = new Meter(color, true) { Height = 5 };
                var mark = Ui.Pill(Ui.Text(badge, 11, Ui.Background, true), color);
                mark.Padding = new Thickness(0, 2, 0, 2);
                mark.CornerRadius = new CornerRadius(7);
                mark.Width = 23;
                ((TextBlock)mark.Child).HorizontalAlignment = HorizontalAlignment.Center;
                var heading = Ui.Row(Ui.Horizontal(mark, Ui.Space(7), Ui.Text(name, 14, Ui.Ink, true)), tag);
                var quotas = Ui.Columns(-1, 16, -1);
                Ui.Put(quotas, Ui.Vertical(Ui.Row(Ui.Text("5 giờ", 12, Ui.Muted), fiveValue), Ui.Space(0, 4), fiveMeter));
                Ui.Put(quotas, Ui.Vertical(Ui.Row(Ui.Text("Tuần", 12, Ui.Muted), weekValue), Ui.Space(0, 4), weekMeter), 2);
                var content = Ui.Vertical(heading, Ui.Space(0, 4), quotas, Ui.Space(0, 4), hint);
                content.VerticalAlignment = VerticalAlignment.Center;
                Root = Ui.Well(content, new Thickness(10, 4, 10, 4));
            }

            public void SetManual(double? five, double? week, string setup)
            {
                bool manual = five.HasValue || week.HasValue;
                Apply(new Quota { Remaining = five }, new Quota { Remaining = week }, manual ? "Nhập tay" : "Chưa kết nối",
                    manual ? "Số liệu nhập trong Cài đặt." : setup);
            }

            public void Apply(Quota five, Quota week, string source, string description)
            {
                tag.Text = source; hint.Text = description; hint.ToolTip = description;
                tag.Foreground = source == "Cần xác minh" ? Ui.Orange : Ui.Muted;
                fiveRemaining = ApplyQuota(five, fiveValue, fiveMeter);
                weekRemaining = ApplyQuota(week, weekValue, weekMeter);
            }

            private double? ApplyQuota(Quota quota, TextBlock value, Meter meter)
            {
                bool unavailable = quota != null && quota.Unavailable;
                bool expired = quota != null && quota.Reset.HasValue && quota.Reset.Value <= DateTimeOffset.UtcNow;
                double? remaining = quota == null || unavailable || expired ? null : quota.Remaining;
                value.Text = unavailable ? "Tạm khóa" : expired ? "Chờ cập nhật" : !remaining.HasValue ? "—" : "Còn " + Ui.Format(remaining, "0.#", "%");
                meter.ToolTip = value.ToolTip = quota != null && quota.Reset.HasValue ?
                    value.Text + " · Đặt lại " + quota.Reset.Value.ToLocalTime().ToString("dd/MM HH:mm") : value.Text;
                value.Foreground = !remaining.HasValue ? Ui.Muted : remaining < 15 ? Ui.Red : accent;
                meter.Set(remaining);
                return remaining;
            }
        }
    }
}

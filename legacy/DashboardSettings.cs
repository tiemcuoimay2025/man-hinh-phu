using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SecondScreen
{
    internal sealed partial class SettingsWindow : Window
    {
        private readonly Settings settings;
        private readonly TextBox focus, shortBreak, longBreak, claudeFive, claudeWeek, geminiFive, geminiWeek, vpsName, vpsUrl;
        private readonly CheckBox autoStart, readClaude, manualAi, notch, notchEdge, windowsNotices, readGeminiReplies;
        private readonly Button paletteButton;
        private int notchPalette;
        private readonly TextBlock error;
        private readonly PasswordBox geminiKey;
        private bool removeGeminiKey;
        private WeatherLocation weatherLocation;
        private IslandDisplay notchDisplay;
        private readonly DisplayChoices displayChoices = new DisplayChoices { Margin = new Thickness(0, 7, 0, 0) };
        private readonly StartupRegistration startup = new StartupRegistration();
        private readonly bool? startupInitiallyEnabled;

        internal void ShowClaudeSettings() { SelectTab(3);readClaude.BringIntoView();readClaude.Focus(); }

        internal void ShowGuide()
        {
            SelectTab(6);
            pages[6].ScrollToTop();
            tabs[6].Focus();
        }

        public SettingsWindow(Settings settings) : this(settings, false) { }

        public SettingsWindow(Settings settings, bool openGemini) : this(settings, openGemini, false) { }

        public SettingsWindow(Settings settings, bool openGemini, bool welcome)
        {
            this.settings = settings;
            Title = "Cài đặt màn hình phụ";
            Icon = Ui.AppIcon;
            Width = 998; Height = 710;
            MinWidth = 610; MinHeight = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            Ui.ThemeWindow(this);

            var overview = NewPage();
            var form = NewPage();
            var dashboardPage = NewPage();
            var notchPage = NewPage();
            var aiPage = NewPage();
            shortcutDraft = new Settings { QuickLaunchHidden = settings.QuickLaunchHidden, QuickLaunchName = settings.QuickLaunchName,
                QuickLaunchTarget = settings.QuickLaunchTarget };
            try { startupInitiallyEnabled = startup.IsEnabled(); }
            catch (Exception exception) { if (!StartupRegistration.IsAccessError(exception)) throw; }
            autoStart = Ui.Switch("Khởi động cùng Windows", startupInitiallyEnabled == true);
            autoStart.IsEnabled = startupInitiallyEnabled.HasValue;
            autoStart.ToolTip = startupInitiallyEnabled.HasValue ? "Tự mở bảng sau khi đăng nhập Windows" : "Chưa đọc được thư mục Startup của Windows";
            Group(form, "Windows", autoStart);
            dashboardSwitch = Ui.Switch("Dashboard màn hình 2", settings.DashboardEnabled);
            notch = Ui.Switch("Notch (Dynamic Island)", settings.NotchEnabled);
            string savedDisplay = string.IsNullOrWhiteSpace(settings.NotchDisplay) ? null : settings.NotchDisplay;
            notchDisplay = IslandDisplay.Options(savedDisplay).First(item => item.Device == savedDisplay);
            Button chooseDisplay = null;
            chooseDisplay = Ui.Button(notchDisplay.Label, () =>
            {
                displayChoices.Toggle(notchDisplay.Device, choice =>
                {
                    notchDisplay = choice;
                    chooseDisplay.Content = choice.Label;
                });
            }, Ui.Blue, "Chọn màn hình riêng cho Notch");
            PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == Key.F1 && Keyboard.Modifiers == ModifierKeys.None)
                { args.Handled = true; if (!args.IsRepeat) ShowGuide(); return; }
                if (args.Key == Key.Escape && displayChoices.Dismiss())
                { args.Handled = true; chooseDisplay.Focus(); }
            };
            chooseDisplay.IsEnabled = notch.IsChecked == true;
            notch.Checked += (sender, args) => chooseDisplay.IsEnabled = true;
            notch.Unchecked += (sender, args) => { displayChoices.Dismiss(); chooseDisplay.IsEnabled = false; };
            notchEdge = Ui.Switch("Viền phát sáng", settings.NotchEdgeLight);
            notchPalette = NotchTools.PaletteIndex(settings.NotchPalette);
            paletteButton = Ui.Button("", ChoosePalette, Ui.Purple, "Chọn màu viền Notch");
            UpdatePaletteButton();
            windowsNotices = Ui.Switch("Thông báo Windows trên Notch", settings.NotchWindowsNotifications);
            BuildOverview(overview, chooseDisplay);
            notchEdge.Checked += (s, e) => UpdateChoices();
            notchEdge.Unchecked += (s, e) => UpdateChoices();

            geminiKey = new PasswordBox { MaxLength = 300, Background = Ui.Control, Foreground = Ui.Ink,
                BorderBrush = Ui.Line, Padding = new Thickness(8, 5, 8, 5), MinHeight = 32 };
            System.Windows.Automation.AutomationProperties.SetName(geminiKey, "Gemini API key");
            var keyState = Ui.Wrap(string.IsNullOrEmpty(GeminiKey.Read(settings.GeminiKeyProtected)) ?
                "Dán API key từ Google AI Studio. Khóa được lưu cho tài khoản Windows này." :
                "Đã lưu Gemini API key. Để trống để tiếp tục dùng khóa hiện tại.", 12, Ui.Muted);
            var removeKey = Ui.Button("Xóa key", () =>
            {
                geminiKey.Clear();
                removeGeminiKey = true;
                keyState.Text = "Khóa sẽ được xóa khi anh lưu cài đặt.";
            }, Ui.Red);
            removeKey.IsEnabled = !string.IsNullOrEmpty(settings.GeminiKeyProtected);
            removeKey.HorizontalAlignment = HorizontalAlignment.Right;
            readGeminiReplies = Ui.Switch("Tự đọc khi anh hỏi bằng giọng nói", settings.GeminiReadVoiceReplies);
            readClaude = Ui.Switch("Tự đọc Usage của Claude Code", settings.ClaudeCliEnabled);
            manualAi = Ui.Switch("Chỉ chạy CLI khi bấm Làm mới", settings.ManualAiRefresh);
            AddFeatureGroups(dashboardPage, notchPage, aiPage);
            Group(aiPage, "Khóa và giọng đọc Gemini", Ui.Vertical(keyState, Ui.Space(0, 7), geminiKey, Ui.Space(0, 7), removeKey,
                Ui.Space(0, 8), readGeminiReplies));
            weatherLocation = settings.Location;
            var currentWeather = Ui.Text(weatherLocation.Name, 15, Ui.Muted);
            Action pickWeather = () =>
            {
                var chooser = new WeatherLocationWindow(weatherLocation) { Owner = this };
                if (chooser.ShowDialog() != true) return;
                weatherLocation = chooser.Result;
                currentWeather.Text = weatherLocation.Name;
            };
            var chooseWeather = Ui.Button("Ghim vị trí", pickWeather, Ui.Blue);
            Group(form, "Thời tiết", Ui.Row(currentWeather, chooseWeather));

            focus = Field("Tập trung (phút)", settings.FocusMinutes.ToString(CultureInfo.InvariantCulture));
            shortBreak = Field("Nghỉ ngắn (phút)", settings.BreakMinutes.ToString(CultureInfo.InvariantCulture));
            longBreak = Field("Nghỉ dài (phút)", settings.LongBreakMinutes.ToString(CultureInfo.InvariantCulture));
            Group(form, "Pomodoro", Ui.Vertical(Join(focus, shortBreak, longBreak), Ui.Space(0, 10),
                Toggle(Feature.TimerSound, "Âm báo hết phiên")));

            claudeFive = Field("Claude · 5 giờ", InputPercent(settings.ClaudeFive));
            claudeWeek = Field("Claude · Tuần", InputPercent(settings.ClaudeWeek));
            geminiFive = Field("Gemini · 5 giờ", InputPercent(settings.GeminiFive));
            geminiWeek = Field("Gemini · Tuần", InputPercent(settings.GeminiWeek));
            var copyClaude = Ui.Button("Sao chép cấu hình Claude Code", () =>
            {
                try { Clipboard.SetText(Usage.ClaudeSettingsSnippet()); error.Text = "Đã chép mục statusLine vào clipboard."; }
                catch (System.Runtime.InteropServices.ExternalException) { error.Text = "Chưa mở được clipboard. Anh thử lại sau."; }
            }, Ui.Blue);
            copyClaude.HorizontalAlignment = HorizontalAlignment.Left;
            Group(aiPage, "Hạn mức AI", Ui.Vertical(readClaude, Ui.Space(0, 9), manualAi, Ui.Space(0, 5),
                Ui.Wrap("Áp dụng cho Claude Code và Antigravity. Khi tắt tùy chọn này, ứng dụng tự kiểm tra sau mỗi 15 phút sử dụng máy. Codex vẫn đọc nhật ký cục bộ.", 12, Ui.Muted),
                Ui.Space(0, 9), copyClaude, Ui.Space(0, 7),
                Ui.Wrap("Antigravity đọc nhóm Gemini nếu agy đã cài và đăng nhập. Các ô dưới dùng để nhập % khi chưa kết nối.", 12, Ui.Muted),
                Ui.Space(0, 7), Join(claudeFive, claudeWeek), Ui.Space(0, 7), Join(geminiFive, geminiWeek)));

            vpsName = Field("Tên hiển thị", settings.VpsName, 60);
            vpsUrl = Field("Nguồn số liệu · Thiết lập SSH hoặc dán URL JSON", settings.VpsUrl, 1500);
            Group(form, "VPS", Ui.Vertical(Join(vpsName), Ui.Space(0, 7), Join(vpsUrl), Ui.Space(0, 8),
                Actions(GuideButton("Thiết lập SSH", GuideVps, true), GuideButton("Xem hướng dẫn", ShowGuide))));

            error = Ui.Wrap("", 13, Ui.Red);
            var save = Ui.Button("Lưu cài đặt", Save, accent, filled: true);
            save.Foreground = System.Windows.Media.Brushes.White;
            save.Padding = new Thickness(18, 8, 18, 8);
            save.IsDefault = true;
            var cancel = Ui.Button(welcome ? "Để sau" : "Hủy", () => DialogResult = false);
            cancel.IsCancel = true;
            var buttons = Ui.Horizontal(cancel, Ui.Space(8), save);
            buttons.HorizontalAlignment = HorizontalAlignment.Right;
            var grid = Ui.Rows(56, -1, 65);
            AddNavigation(grid, new[] { overview, dashboardPage, notchPage, aiPage, form, AboutPage(), GuidePage(pickWeather) },
                welcome ? 6 : openGemini ? 3 : 0);
            Ui.Put(grid, new Border { Child = Ui.Row(error, buttons), Padding = new Thickness(22, 8, 22, 8),
                BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = Ui.Line }, row: 2);
            Loaded += (sender, args) =>
            {
                if (openGemini) { geminiKey.BringIntoView(); Keyboard.Focus(geminiKey); }
                else Keyboard.Focus(tabs[activeTab]);
            };
        }

        private void UpdatePaletteButton()
        {
            string name = NotchTools.PaletteNames[notchPalette];
            var swatch = new Border { Width = 28, Height = 9, CornerRadius = new CornerRadius(5),
                Background = NotchTools.PaletteBrush(notchPalette), VerticalAlignment = VerticalAlignment.Center };
            paletteButton.Content = Ui.Horizontal(swatch, Ui.Space(7), Ui.Text(name, 13, Ui.Ink, true),
                Ui.Space(6), Ui.Icon("M6,9 L12,15 L18,9", Ui.Muted, 14));
            System.Windows.Automation.AutomationProperties.SetName(paletteButton, "Màu viền Notch · " + name);
        }

        private void ChoosePalette()
        {
            var menu = new ContextMenu { PlacementTarget = paletteButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                Background = Ui.Card, BorderBrush = Ui.Line, FontFamily = Ui.AppFont };
            for (int i = 0; i < NotchTools.PaletteNames.Length; i++)
            {
                int choice = i;
                var item = new MenuItem { Header = NotchTools.PaletteNames[i], Icon = Ui.Dot(NotchTools.PaletteBrush(i), 12),
                    IsCheckable = true, IsChecked = i == notchPalette, Foreground = Ui.Ink };
                item.Click += (sender, args) =>
                {
                    notchPalette = choice;
                    notchEdge.IsChecked = true;
                    UpdatePaletteButton();
                    UpdateChoices();
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        private static string InputPercent(double? percent) { return percent.HasValue ? Ui.Format(percent, "0.##") : ""; }

        private static TextBox Field(string label, string value, int max = 25)
        {
            return new TextBox { Tag = label, Text = value ?? "", Background = Ui.Control, Foreground = Ui.Ink,
                CaretBrush = Ui.Ink, BorderBrush = Ui.Line, BorderThickness = new Thickness(1), FontSize = 14,
                Padding = new Thickness(7, 4, 7, 4), MaxLength = max, MinHeight = 31 };
        }

        private static FrameworkElement Join(params TextBox[] fields)
        {
            var row = new Grid();
            for (int i = 0; i < fields.Length; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition());
                TextBox field = fields[i];
                var label = new Label { Content = field.Tag, Foreground = Ui.Muted, FontSize = 12, Padding = new Thickness(0, 0, 0, 3), Target = field };
                var block = Ui.Vertical(label, field);
                block.Margin = new Thickness(0, 0, i == fields.Length - 1 ? 0 : 11, 0);
                Ui.Put(row, block, i);
            }
            return row;
        }

        private static void Group(StackPanel form, string title, FrameworkElement fields)
        {
            form.Children.Add(Ui.Space(0, 12));
            Border card = Ui.Panel(Ui.Vertical(Ui.Text(title, 16, Ui.Ink, true), Ui.Space(0, 7), fields));
            card.Padding = new Thickness(14, 11, 14, 12);
            card.CornerRadius = new CornerRadius(12);
            form.Children.Add(card);
        }

        private static double Parse(TextBox field, double min, double max)
        {
            double? value = Data.Number(field.Text.Trim().Replace(',', '.'));
            if (!value.HasValue || value < min || value > max) throw new ArgumentException(field.Tag + " phải từ " + min + " đến " + max + ".");
            return value.Value;
        }

        private static int Minutes(TextBox field)
        {
            double value = Parse(field, 1, 180);
            if (value != Math.Truncate(value)) throw new ArgumentException(field.Tag + " phải là số phút nguyên.");
            return (int)value;
        }

        private static double? Optional(TextBox field) { return string.IsNullOrWhiteSpace(field.Text) ? (double?)null : Parse(field, 0, 100); }

        private void Save()
        {
            try
            {
                int focusTime = Minutes(focus), shortTime = Minutes(shortBreak), longTime = Minutes(longBreak);
                double? cf = Optional(claudeFive), cw = Optional(claudeWeek), gf = Optional(geminiFive), gw = Optional(geminiWeek);
                string endpoint = vpsUrl.Text.Trim();
                Uri uri;
                var profile = guideOracle ?? settings.Oracle;
                bool direct = profile != null && profile.Direct && endpoint == profile.MetricsUrl;
                if (endpoint.Length > 0 && !direct && (!Uri.TryCreate(endpoint, UriKind.Absolute, out uri) || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback)) || uri.UserInfo.Length > 0))
                    throw new ArgumentException("URL VPS cần dùng HTTPS, hoặc HTTP nếu là địa chỉ localhost.");
                string key = geminiKey.Password.Trim();
                if (key.Any(char.IsWhiteSpace)) throw new ArgumentException("Gemini API key không được có khoảng trắng ở giữa.");
                string protectedKey = key.Length != 0 ? GeminiKey.Protect(key) : removeGeminiKey ? null : settings.GeminiKeyProtected;
                if (startupInitiallyEnabled.HasValue && startupInitiallyEnabled != autoStart.IsChecked)
                    startup.SetEnabled(autoStart.IsChecked == true);
                CommitFeatures();
                settings.Location = weatherLocation;
                settings.NotchEnabled = notch.IsChecked == true;
                settings.DashboardEnabled = dashboardSwitch.IsChecked == true;
                settings.PetMotion = petMotion.IsChecked == true;
                settings.PetMeals = petMeals.IsChecked == true;
                settings.NotchAttached = attached;
                settings.NotchSlim = slim.IsChecked == true;
                settings.NotchAvoidBrowserTabs = avoidTabs.IsChecked == true;
                settings.NotchPet = pet;
                settings.NotchDisplay = notchDisplay.Device;
                settings.NotchEdgeLight = notchEdge.IsChecked == true;
                settings.NotchPalette = notchPalette;
                settings.NotchWindowsNotifications = windowsNotices.IsChecked == true;
                settings.GeminiKeyProtected = protectedKey;
                settings.GeminiReadVoiceReplies = readGeminiReplies.IsChecked == true;
                settings.FocusMinutes = focusTime; settings.BreakMinutes = shortTime; settings.LongBreakMinutes = longTime;
                settings.ClaudeFive = cf; settings.ClaudeWeek = cw; settings.GeminiFive = gf; settings.GeminiWeek = gw;
                settings.ClaudeCliEnabled = readClaude.IsChecked == true;
                settings.ManualAiRefresh = manualAi.IsChecked == true;
                settings.VpsUrl = endpoint.Length == 0 ? null : endpoint;
                if (guideOracle != null && endpoint == guideOracle.MetricsUrl) settings.Oracle = guideOracle;
                settings.VpsName = string.IsNullOrWhiteSpace(vpsName.Text) ? null : vpsName.Text.Trim();
                DialogResult = true;
            }
            catch (ArgumentException exception) { error.Text = exception.Message; }
            catch (System.Security.Cryptography.CryptographicException) { error.Text = "Windows chưa bảo vệ được Gemini API key. Anh thử lại."; }
            catch (Exception exception)
            {
                if (!StartupRegistration.IsAccessError(exception)) throw;
                error.Text = "Windows chưa lưu được tùy chọn tự khởi động. Anh thử lại.";
            }
        }
    }
}

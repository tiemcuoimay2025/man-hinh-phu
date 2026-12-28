using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Screen = System.Windows.Forms.Screen;

namespace SecondScreen
{
    internal sealed partial class SettingsWindow
    {
        private readonly Brush accent = new SolidColorBrush(Color.FromRgb(42, 100, 221));
        private readonly Brush selectedFill = new SolidColorBrush(Color.FromRgb(30, 63, 132));
        private readonly string[] sectionNames = { "Tổng quan", "Màn hình phụ", "Notch", "Gemini và AI", "Chung", "Giới thiệu", "Hướng dẫn" };
        private readonly string[] navIcons = {
            "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z",
            Ui.MonitorIcon, "M7,7 H17 A5,5 0 0 1 17,17 H7 A5,5 0 0 1 7,7 Z M8,12 H9 M15,12 H16",
            Ui.SparkIcon, "M3,7 H21 M3,17 H21 M8,4 V10 M16,14 V20",
            "M12,2.5 A9.5,9.5 0 1 1 11.99,2.5 M12,7.5 V8 M11,11 H12 V16 M10.5,16 H13.5",
            "M12,6 Q7,3 2,5 V19 Q7,17 12,20 Q17,17 22,19 V5 Q17,3 12,6 V20" };
        private readonly Button[] styles = new Button[2], pets = new Button[4];
        private TextBlock sectionTitle;
        private bool narrowMenu, smallMenu, attached;
        private int pet;
        private CheckBox slim, avoidTabs, dashboardSwitch, petMotion, petMeals;

        private StackPanel BuildShell(Grid content)
        {
            WindowStyle = WindowStyle.None;
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 48, ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(12), UseAeroCaptionButtons = false });
            var shell = Ui.Columns(218, -1);
            var rail = Ui.Rows(76, -1, 50);
            var brandText = Ui.Vertical(Ui.Text("Màn hình phụ", 16, Ui.Ink, true), Ui.Text("Cài đặt", 12, Ui.Muted));
            brandText.Margin = new Thickness(11, 0, 0, 0);
            var brand = Ui.Horizontal(new Image { Source = Ui.AppIcon, Width = 32, Height = 32 }, brandText);
            brand.HorizontalAlignment = HorizontalAlignment.Center;
            Ui.Put(rail, brand);
            var bar = new StackPanel { Margin = new Thickness(11, 6, 11, 0) };
            Ui.Put(rail, bar, row: 1);
            var railNote = Ui.Horizontal(Ui.Dot(Ui.Green, 7), Ui.Space(8), Ui.Text("Lưu trên máy này", 12, Ui.Muted));
            railNote.Margin = new Thickness(22, 0, 0, 0);
            Ui.Put(rail, railNote, row: 2);
            Ui.Put(shell, new Border { Child = rail, Background = Ui.Inset, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 1, 0) });
            Ui.Put(shell, content, 1);
            var max = DynamicIsland.IconButton("M5,5 H19 V19 H5 Z", "Phóng to hoặc khôi phục", () =>
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized, Ui.Muted, 32);
            var close = DynamicIsland.IconButton("M5,5 L19,19 M19,5 L5,19", "Đóng cài đặt", Close, Ui.Muted, 32);
            var buttons = Ui.Horizontal(max, Ui.Space(7), close);
            WindowChrome.SetIsHitTestVisibleInChrome(buttons, true);
            sectionTitle = Ui.Text("", 18, Ui.Ink, true);
            var title = Ui.Row(sectionTitle, buttons);
            title.Margin = new Thickness(22, 4, 19, 0);
            Ui.Put(content, title);
            Content = new Border { Child = shell, Background = Ui.Background, BorderBrush = Ui.Line, BorderThickness = new Thickness(1) };
            SourceInitialized += (s, e) =>
            {
                var owner = Owner ?? this;
                var handle = new WindowInteropHelper(owner).Handle;
                var bounds = Screen.FromHandle(handle).WorkingArea;
                var dpi = VisualTreeHelper.GetDpi(owner);
                Width = Math.Min(Width, bounds.Width / dpi.DpiScaleX - 24);
                Height = Math.Min(Height, Math.Min(Width * 0.83, bounds.Height / dpi.DpiScaleY - 30));
            };
            SizeChanged += (s, e) =>
            {
                bool narrow = ActualWidth < 685, small = ActualWidth < 810;
                double rowHeight = Math.Min(43, Math.Max(32, (ActualHeight - 140) / tabs.Length - 5));
                foreach (var button in tabs) if (button != null) button.Height = rowHeight;
                if (narrow == narrowMenu && small == smallMenu) return;
                narrowMenu = narrow;
                smallMenu = small;
                shell.ColumnDefinitions[0].Width = new GridLength(narrow ? 72 : small ? 168 : 218);
                brandText.Visibility = railNote.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
                for (int i = 0; i < tabs.Length; i++)
                    tabs[i].Content = NavigationFace(i, tabs[i].Foreground);
            };
            return bar;
        }

        private Button NavigationButton(int index)
        {
            var button = Ui.Button("", () => SelectTab(index), Ui.Blue, sectionNames[index]);
            button.Height = 43;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(0, 0, 0, 5);
            button.BorderBrush = Brushes.Transparent;
            AutomationProperties.SetName(button, sectionNames[index]);
            return button;
        }

        private FrameworkElement NavigationFace(int index, Brush color)
        {
            var icon = Ui.Icon(navIcons[index], color, 19);
            if (narrowMenu) return icon;
            var face = Ui.Horizontal(icon, Ui.Space(11), Ui.Text(sectionNames[index], 14, color, true));
            face.Width = smallMenu ? 132 : 162;
            return face;
        }

        private void BuildOverview(StackPanel form, Button display)
        {
            attached = settings.NotchAttached;
            pet = settings.NotchPet >= 0 && settings.NotchPet < pets.Length ? settings.NotchPet : 0;
            slim = Ui.Switch("Thu thành thanh mảnh khi rảnh", settings.NotchSlim);
            avoidTabs = Ui.Switch("Chỉ thu Notch khi che tab ứng dụng", settings.NotchAvoidBrowserTabs);
            foreach (var toggle in new[] { dashboardSwitch, notch, notchEdge, windowsNotices, slim, avoidTabs }) toggle.Tag = accent;
            windowsNotices.Content = "Thông báo Windows";
            foreach (var toggle in new[] { dashboardSwitch, notch, windowsNotices }) toggle.FontSize = 13;
            windowsNotices.ToolTip = "Hiện trong 5 giây. Bấm chuông để xem lại, bấm thẻ để mở ứng dụng gửi.";
            Group(form, "Hiển thị", Ui.Vertical(Pairs(dashboardSwitch, notch), Ui.Space(0, 6),
                Ui.Wrap("Có thể bật riêng từng phần. Khi tắt cả hai, mở Cài đặt từ biểu tượng cạnh đồng hồ Windows.", 12, Ui.Muted)));
            Group(form, "Notch", Ui.Vertical(windowsNotices, Ui.Space(0, 10),
                Ui.Row(Ui.Text("Màn hình hiển thị", 13, Ui.Muted), display), displayChoices, Ui.Space(0, 8), Ui.Row(notchEdge, paletteButton)));

            var choices = new UniformGrid { Columns = 2, Margin = new Thickness(-4, 0, -4, 0) };
            for (int i = 0; i < styles.Length; i++)
            {
                int index = i;
                styles[i] = Choice(i == 0 ? "Nổi" : "Dính mép trên", () => { attached = index == 1; UpdateChoices(); });
                choices.Children.Add(styles[i]);
            }
            slim.Checked += (s, e) => UpdateChoices();
            slim.Unchecked += (s, e) => UpdateChoices();
            Group(form, "Kiểu Notch", Ui.Vertical(choices, Ui.Space(0, 12), slim, Ui.Space(0, 5),
                Ui.Wrap("Thông báo, Pomodoro và phiên quay đang chạy vẫn hiện khi thanh rảnh.", 12, Ui.Muted),
                Ui.Space(0, 12), Ui.Rule(), Ui.Space(0, 12), avoidTabs, Ui.Space(0, 5),
                Ui.Wrap("Áp dụng khi Windows nhận diện được vị trí tab. Bấm xuyên qua vạch mảnh để chọn tab, hoặc dừng chuột ở giữa mép trên nửa giây để mở Notch.", 12, Ui.Muted)));

            var petChoices = new UniformGrid { Columns = 4, Margin = new Thickness(-4, 0, -4, 0) };
            for (int i = 0; i < pets.Length; i++)
            {
                int index = i;
                pets[i] = Choice(PixelPet.Names[i], () => { pet = index; UpdateChoices(); });
                petChoices.Children.Add(pets[i]);
            }
            petMotion = Ui.Switch("Chạy nhảy", settings.PetMotion);
            petMeals = Ui.Switch("Nhắc cho ăn", settings.PetMeals);
            petMotion.Tag = petMeals.Tag = accent;
            Group(form, "Thú cưng pixel", Ui.Vertical(petChoices, Ui.Space(0, 10), Pairs(petMotion, petMeals), Ui.Space(0, 7),
                Ui.Wrap("Giờ ăn lúc 7h, 12h và 18h. Mở trang chủ Notch để cho ăn hoặc bấm vào thú cưng trên thanh tiêu đề.", 12, Ui.Muted)));
            UpdateChoices();
        }

        private Button Choice(string name, Action click)
        {
            var button = Ui.Button("", click, Ui.Blue);
            button.Padding = new Thickness(3, 9, 3, 9);
            button.Margin = new Thickness(4, 0, 4, 0);
            AutomationProperties.SetName(button, name);
            return button;
        }

        private void StyleChoice(Button button, bool active, FrameworkElement preview, string name)
        {
            button.Background = active ? selectedFill : Ui.Control;
            button.BorderBrush = active ? accent : Ui.Line;
            var label = Ui.Text(name, 13, active ? Brushes.White : Ui.Ink, true);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            button.Content = Ui.Vertical(preview, Ui.Space(0, 6), label);
            AutomationProperties.SetItemStatus(button, active ? "Đã chọn" : "");
        }

        private void UpdateChoices()
        {
            petMotion.IsEnabled = petMeals.IsEnabled = pet != 0;
            bool thin = slim.IsChecked == true;
            for (int i = 0; i < styles.Length; i++)
            {
                bool dock = i == 1;
                var shape = new NotchFrame {
                    Background = Brushes.Black, BorderBrush = notchEdge.IsChecked == true ? (Brush)NotchTools.PaletteBrush(notchPalette) : Ui.Muted,
                    BorderThickness = new Thickness(1, dock ? 0 : 1, 1, 1),
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, dock ? 0 : 8, 0, 0) };
                double side = shape.SetFrame(dock, 78, thin ? 5 : 18, thin ? 2.5 : 9);
                if (!thin && pet != 0)
                {
                    var mini = new PixelPet(15, false) { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 8 + side, 0) };
                    mini.Choose(pet);
                    shape.Child = mini;
                }
                var screen = new Border { Width = 164, Height = 47, CornerRadius = new CornerRadius(8),
                    Background = new SolidColorBrush(Color.FromRgb(13, 17, 26)), BorderBrush = new SolidColorBrush(Color.FromRgb(62, 71, 90)),
                    BorderThickness = new Thickness(1), Child = shape };
                StyleChoice(styles[i], attached == dock, screen, dock ? "Dính mép trên" : "Nổi");
            }
            for (int i = 0; i < pets.Length; i++)
            {
                var slot = new Grid { Height = 38 };
                if (i == 0) slot.Children.Add(Ui.Icon("M3,12 A9,9 0 1 1 21,12 A9,9 0 1 1 3,12 M6,6 L18,18", pet == 0 ? Brushes.White : Ui.Muted, 26));
                else
                {
                    var sprite = new PixelPet(40, false);
                    sprite.Choose(i);
                    slot.Children.Add(sprite);
                }
                StyleChoice(pets[i], pet == i, slot, PixelPet.Names[i]);
            }
        }
    }
}

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace SecondScreen
{
    internal sealed class ControlCenter : StackPanel, IDisposable
    {
        private const string WifiIcon = "M3,9 Q12,2 21,9 M6,13 Q12,8 18,13 M9,17 Q12,14 15,17 M12,21 H12.1";
        private const string BluetoothIcon = "M6,7 L17,17 L12,22 V2 L17,7 L6,17";
        private const string BellOffIcon = "M4,17 H20 L18,14 V10 A6,6 0 0 0 14,4 M8,6 A6,6 0 0 0 6,10 V14 L4,17 M10,20 H14 M3,3 L21,21";
        private const string AudioIcon = "M4,9 H8 L13,5 V19 L8,15 H4 Z M16,9 Q20,12 16,15 M19,6 Q25,12 19,18";
        private const string MutedIcon = "M4,9 H8 L13,5 V19 L8,15 H4 Z M17,9 L22,15 M22,9 L17,15";
        private const string OutputIcon = "M4,13 V11 A8,8 0 0 1 20,11 V13 M4,12 H8 V20 H4 Z M16,12 H20 V20 H16 Z";
        private readonly Action collapse;
        private readonly Slider volume;
        private readonly Button mute, appearance;
        private readonly Border sound;
        private readonly Grid grid;
        private readonly Button[] tiles;
        private readonly Feature[] tileFeatures = { Feature.Wifi, Feature.Bluetooth, Feature.Quiet, Feature.Theme, Feature.Monitor, Feature.Output };
        private readonly TextBlock amount, status;
        private readonly DispatcherTimer refresh, writeVolume;
        private bool updating;

        public ControlCenter(Action changeTheme, Action collapse)
        {
            this.collapse = collapse;
            volume = DynamicIsland.MakeSlider(Ui.Blue);
            volume.LargeChange = 10;
            volume.SmallChange = 2;
            amount = Ui.Text("—", NotchType.Body, Ui.Blue, true);
            mute = DynamicIsland.IconButton(AudioIcon, "Tắt hoặc bật tiếng hệ thống", ToggleMute, Ui.Blue, 31);
            AutomationProperties.SetName(volume, "Âm lượng hệ thống");
            volume.ToolTip = "Âm lượng thiết bị đầu ra mặc định của Windows";
            sound = Ui.Well(Ui.Vertical(Ui.Row(Ui.Horizontal(mute, Ui.Space(8),
                Ui.Text("Âm lượng hệ thống", NotchType.Section, Ui.Ink, true)), amount), Ui.Space(0, 4), volume), new Thickness(10, 7, 10, 7));
            Children.Add(sound);
            MinHeight = 76;

            var wifi = Tile(WifiIcon, "Wi-Fi", "Mạng không dây", Ui.Blue, () => OpenSettings("network-wifi"));
            var bluetooth = Tile(BluetoothIcon, "Bluetooth", "Ghép nối thiết bị", Ui.Blue, () => OpenSettings("bluetooth"));
            var quiet = Tile(BellOffIcon, "Không làm phiền", "Thông báo Windows", Ui.Purple, () => OpenSettings("notifications"));
            appearance = Tile(Ui.MoonIcon, "Giao diện", "", Ui.Yellow, changeTheme);
            var monitor = Tile(Ui.MonitorIcon, "Màn hình", "Độ sáng và hiển thị", Ui.Yellow, () => OpenSettings("display"));
            var output = Tile(OutputIcon, "Thiết bị âm thanh", "Đổi đầu ra", Ui.Green, () => OpenSettings("sound"));
            grid = Ui.Columns(-1, 7, -1);
            tiles = new[] { wifi, bluetooth, quiet, appearance, monitor, output };
            foreach (var tile in tiles) grid.Children.Add(tile);
            Children.Add(grid);

            status = Ui.Wrap("", NotchType.Caption, Ui.Muted);
            status.Margin = new Thickness(1, 6, 1, 0);
            status.Visibility = Visibility.Collapsed;
            Children.Add(status);
            refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
            refresh.Tick += (sender, args) =>
            {
                if (!writeVolume.IsEnabled && !volume.IsMouseCaptureWithin) ReadVolume();
            };
            writeVolume = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(95) };
            writeVolume.Tick += (sender, args) => ApplyVolume();
            volume.ValueChanged += (sender, args) =>
            {
                if (updating || !volume.IsEnabled || !IsVisible) return;
                if (!writeVolume.IsEnabled) writeVolume.Start();
            };
            sound.IsVisibleChanged += (sender, args) =>
            {
                if (sound.IsVisible) { SetStatus(""); ReadVolume(); refresh.Start(); }
                else
                {
                    refresh.Stop();
                    if (writeVolume.IsEnabled) ApplyVolume();
                }
            };
            Configure(new Settings());
            ApplyTheme();
        }

        public bool Configure(Settings settings)
        {
            bool showVolume = settings.On(Feature.Volume);
            sound.Visibility = showVolume ? Visibility.Visible : Visibility.Collapsed;
            int count = 0;
            grid.RowDefinitions.Clear();
            for (int i = 0; i < tiles.Length; i++)
            {
                var tile = tiles[i];
                bool show = settings.On(tileFeatures[i]);
                tile.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (!show) continue;
                if (count % 2 == 0)
                    grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(count == 0 ? 50 : 56) });
                tile.Margin = new Thickness(0, count < 2 ? 0 : 6, 0, 0);
                Grid.SetRow(tile, count / 2);
                Grid.SetColumn(tile, (count % 2) * 2);
                count++;
            }
            grid.Margin = new Thickness(0, showVolume && count > 0 ? 7 : 0, 0, 0);
            return showVolume || count > 0;
        }

        private static Button Tile(string icon, string label, string subtitle, Brush accent, Action click)
        {
            var button = Ui.Button("", click, accent, label);
            button.Padding = new Thickness(6, 3, 6, 3);
            button.Content = TileFace(icon, label, subtitle, accent);
            AutomationProperties.SetName(button, label);
            return button;
        }

        private static Grid TileFace(string icon, string label, string subtitle, Brush accent)
        {
            var tile = Ui.Columns(30, 7, -1);
            tile.Width = 164;
            var emblem = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(10), Background = Ui.Inset,
                Child = Ui.Icon(icon, accent, 16), VerticalAlignment = VerticalAlignment.Center };
            Ui.Put(tile, emblem);
            var words = Ui.Vertical(Ui.Text(label, NotchType.Label, Ui.Ink, true), Ui.Text(subtitle, 10, Ui.Muted));
            words.VerticalAlignment = VerticalAlignment.Center;
            Ui.Put(tile, words, 2);
            return tile;
        }

        public void ApplyTheme()
        {
            appearance.Content = TileFace(Ui.IsLight ? Ui.SunIcon : Ui.MoonIcon, "Giao diện Notch",
                Ui.IsLight ? "Chế độ sáng" : "Chế độ tối", Ui.Yellow);
        }

        private void OpenSettings(string page)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("ms-settings:" + page) { UseShellExecute = true })) { }
                collapse();
            }
            catch (Win32Exception) { SetStatus("Chưa mở được trang cài đặt Windows."); }
        }

        private void SetStatus(string message)
        {
            if (status.Text == message) return;
            status.Text = message;
            status.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (LayoutChanged != null) LayoutChanged();
        }

        public event Action LayoutChanged;

        private void ReadVolume() { ShowVolume(SystemVolume.Read()); }

        private void ApplyVolume()
        {
            writeVolume.Stop();
            ShowVolume(SystemVolume.SetLevel((float)(volume.Value / 100)));
        }

        private void ToggleMute()
        {
            if (writeVolume.IsEnabled) ApplyVolume();
            ShowVolume(SystemVolume.ToggleMute());
        }

        private void ShowVolume(SystemVolumeState sample)
        {
            volume.IsEnabled = mute.IsEnabled = sample != null;
            if (sample == null)
            {
                amount.Text = "Chưa có đầu ra";
                return;
            }
            updating = true;
            int level = (int)Math.Round(sample.Level * 100);
            if (!volume.IsMouseCaptureWithin) volume.Value = level;
            amount.Text = sample.Muted ? "Tắt tiếng" : level + "%";
            mute.Content = Ui.Icon(sample.Muted ? MutedIcon : AudioIcon, Ui.Blue, 15);
            string action = sample.Muted ? "Bật tiếng hệ thống" : "Tắt tiếng hệ thống";
            AutomationProperties.SetName(mute, action);
            mute.ToolTip = action;
            updating = false;
        }

        public void Dispose()
        {
            refresh.Stop();
            writeVolume.Stop();
        }
    }
}

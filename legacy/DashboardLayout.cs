using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace SecondScreen
{
    internal sealed partial class Dashboard
    {
        private readonly Grid frame, top, topRight, ai, gauges, computerStats, bottom, musicArea;
        private readonly Border clockCard, weatherCard, timerCard, aiCard, computerCard, vpsCard;
        private readonly FrameworkElement footer, lunarBlock, progressBlock, statsSection;
        private readonly Border emptyBoard;
        private readonly Button expandMusic;
        private bool musicExpanded;

        private void ToggleMusicSize()
        {
            musicExpanded = !musicExpanded;
            UpdateMusicSize();
        }

        private void UpdateMusicSize()
        {
            bool hasDetails = aiCard.Visibility == Visibility.Visible || vpsCard.Visibility == Visibility.Visible;
            if (!hasDetails || musicArea.Visibility != Visibility.Visible) musicExpanded = false;
            ShowPart(bottom, hasDetails && !musicExpanded);
            Grid.SetRow(musicArea, musicExpanded ? 5 : 7);
            Grid.SetRowSpan(musicArea, musicExpanded ? 3 : 1);
            var header = (Grid)expandMusic.Parent;
            header.ColumnDefinitions[1].Width = new GridLength(hasDetails ? 8 : 0);
            header.ColumnDefinitions[2].Width = new GridLength(hasDetails ? 117 : 0);
            ShowPart(expandMusic, hasDetails);
            string label = musicExpanded ? "Thu gọn" : "Mở rộng";
            expandMusic.Content = Ui.Horizontal(Ui.Icon(musicExpanded ?
                "M4,9 H9 V4 M20,9 H15 V4 M20,15 H15 V20 M4,15 H9 V20" :
                "M4,9 V4 H9 M15,4 H20 V9 M20,15 V20 H15 M9,20 H4 V15", Ui.Blue, 15), Ui.Space(7), Ui.Text(label, 13, Ui.Blue, true));
            expandMusic.ToolTip = musicExpanded ? "Hiện lại AI và VPS" : "Tạm ẩn hàng AI và VPS để xem video lớn hơn";
            System.Windows.Automation.AutomationProperties.SetName(expandMusic, label + " YouTube");
        }

        private static void ShowPart(UIElement element, bool visible)
        {
            element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private static GridLength Flex(double weight)
        {
            return weight == 0 ? new GridLength(0) : new GridLength(weight, GridUnitType.Star);
        }

        private static void Split(Grid grid, bool left, bool right, double first, double second)
        {
            grid.ColumnDefinitions[0].Width = Flex(left ? first : 0);
            grid.ColumnDefinitions[1].Width = new GridLength(left && right ? 14 : 0);
            grid.ColumnDefinitions[2].Width = Flex(right ? second : 0);
        }

        private bool SetColumns(Grid grid, int step, params Feature[] features)
        {
            bool any = false;
            for (int i = 0; i < features.Length; i++)
            {
                bool show = settings.On(features[i]);
                ShowPart(grid.Children[i], show);
                grid.ColumnDefinitions[i * step].Width = Flex(show ? (step == 2 && i == 0 ? 1.4 : 1) : 0);
                if (step == 2 && i > 0) grid.ColumnDefinitions[i * step - 1].Width = new GridLength(show && any ? 18 : 0);
                any |= show;
            }
            ShowPart(grid, any);
            return any;
        }

        private void ApplyFeatures()
        {
            bool hasClock = settings.On(Feature.Clock), weather = settings.On(Feature.Weather), pomodoro = settings.On(Feature.Timer);
            bool right = weather || pomodoro;
            ShowPart(clockCard, hasClock);
            ShowPart(lunarBlock, settings.On(Feature.Lunar));
            ShowPart(progressBlock, settings.On(Feature.DayProgress));
            ShowPart(top, hasClock || right);
            ShowPart(topRight, right);
            ShowPart(weatherCard, weather);
            ShowPart(timerCard, pomodoro);
            Split(top, hasClock, right, 390, 358);
            bool sideBySide = !hasClock && weather && pomodoro;
            if (topRight.ColumnDefinitions.Count == 0)
                for (int i = 0; i < 3; i++) topRight.ColumnDefinitions.Add(new ColumnDefinition());
            Split(topRight, true, sideBySide, 1, 1);
            Grid.SetColumn(timerCard, sideBySide ? 2 : 0);
            Grid.SetRow(timerCard, sideBySide ? 0 : 2);
            topRight.RowDefinitions[0].Height = Flex(weather ? 132 : 0);
            topRight.RowDefinitions[1].Height = new GridLength(hasClock && weather && pomodoro ? 12 : 0);
            topRight.RowDefinitions[2].Height = Flex(pomodoro && !sideBySide ? 138 : 0);
            foreach (var card in new[] { clockCard, weatherCard, timerCard, computerCard })
                ((FrameworkElement)card.Child).VerticalAlignment = VerticalAlignment.Center;

            bool rings = SetColumns(gauges, 1, Feature.Cpu, Feature.Ram, Feature.Gpu, Feature.Temperature);
            bool stats = SetColumns(computerStats, 2, Feature.Disk, Feature.Network, Feature.Uptime);
            ShowPart(statsSection, stats);
            bool computer = settings.On(Feature.Computer) && (rings || stats);
            ShowPart(computerCard, computer);
            int count = 0;
            foreach (var feature in new[] { Feature.Claude, Feature.Codex, Feature.Antigravity })
            {
                int row = feature == Feature.Claude ? 1 : feature == Feature.Codex ? 3 : 5;
                bool show = settings.On(feature);
                ShowPart(ai.Children[(row + 1) / 2], show);
                ai.RowDefinitions[row].Height = Flex(show ? 1 : 0);
                if (row > 1) ai.RowDefinitions[row - 1].Height = new GridLength(show && count > 0 ? 6 : 0);
                if (show) count++;
            }
            ShowPart(aiUpdated, settings.On(Feature.Codex) && !settings.On(Feature.Vps));
            bool quotas = settings.On(Feature.Ai) && count > 0;
            ShowPart(aiCard, quotas);
            bool server = settings.On(Feature.Vps), player = settings.On(Feature.YouTube);
            if (!player)
            {
                if (quickMusic != null) quickMusic.Close();
                if (musicSearch != null) musicSearch.Close();
                music.KeepPlayingWhenHidden(false);
            }
            ShowPart(vpsCard, server);
            ShowPart(musicArea, player);
            Split(bottom, quotas, server, 1, 1);
            UpdateMusicSize();
            ShowPart(footer, settings.On(Feature.Footer));
            // The two monitoring cards share one row. YouTube receives spare height first.
            double[] heights = { hasClock ? 282 : right ? 138 : 0,
                computer ? 270 - (rings ? 0 : 139) - (stats ? 0 : 72) : 0,
                server ? 324 : quotas ? 324 - (3 - count) * 91 : 0, player ? 409 : 0 };
            int rows = heights.Count(h => h > 0);
            ShowPart(emptyBoard, rows == 0);
            double room = 1327 - heights.Sum() - Math.Max(0, rows - 1) * 14;
            if (player) { double add = Math.Min(room, 350); heights[3] += add; room -= add; }
            bool previous = false;
            for (int i = 0; i < heights.Length; i++)
            {
                bool active = heights[i] > 0;
                if (i > 0) frame.RowDefinitions[i * 2].Height = new GridLength(active && previous ? 14 : 0);
                double extra = active ? Math.Min(room / rows, i == 2 ? 58 * count : 85) : 0;
                frame.RowDefinitions[i * 2 + 1].Height = new GridLength(heights[i] + extra);
                previous |= active;
            }
            frame.RowDefinitions[8].Height = Flex(1);
            island.ConfigureTools(settings, () => { if (verificationPath == null) SaveSettings(); });
        }
    }
}

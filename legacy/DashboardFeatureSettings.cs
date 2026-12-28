using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace SecondScreen
{
    internal sealed partial class SettingsWindow
    {
        private readonly Dictionary<Feature, CheckBox> switches = new Dictionary<Feature, CheckBox>();
        private readonly Settings shortcutDraft;
        private Button[] tabs;
        private int activeTab = -1;
        private ScrollViewer[] pages;

        private static StackPanel NewPage() { return new StackPanel { Margin = new Thickness(20, 0, 20, 12) }; }

        internal static Style CreateScrollStyle()
        {
            return (Style)XamlReader.Parse(@"
                <Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                       xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ScrollBar'>
                  <Style.Triggers>
                    <Trigger Property='Orientation' Value='Vertical'>
                      <Setter Property='Width' Value='16'/>
                      <Setter Property='Template'>
                        <Setter.Value>
                          <ControlTemplate TargetType='ScrollBar'>
                            <ControlTemplate.Resources>
                              <ControlTemplate x:Key='PageArea' TargetType='RepeatButton'>
                                <Border Background='Transparent'/>
                              </ControlTemplate>
                            </ControlTemplate.Resources>
                            <Grid Background='Transparent' Margin='0,6,2,6'>
                              <Track x:Name='PART_Track' IsDirectionReversed='True' Orientation='Vertical'>
                                <Track.DecreaseRepeatButton>
                                  <RepeatButton Command='ScrollBar.PageUpCommand' Focusable='False' Template='{StaticResource PageArea}'/>
                                </Track.DecreaseRepeatButton>
                                <Track.Thumb>
                                  <Thumb>
                                    <Thumb.Template>
                                      <ControlTemplate TargetType='Thumb'>
                                        <Grid Background='Transparent'>
                                          <Border x:Name='Grip' CornerRadius='4' Margin='4,0'
                                                  Background='{Binding Foreground, RelativeSource={RelativeSource AncestorType=ScrollViewer}}' Opacity='0.46'/>
                                        </Grid>
                                        <ControlTemplate.Triggers>
                                          <Trigger Property='IsMouseOver' Value='True'>
                                            <Setter TargetName='Grip' Property='Opacity' Value='0.78'/>
                                          </Trigger>
                                          <Trigger Property='IsDragging' Value='True'>
                                            <Setter TargetName='Grip' Property='Opacity' Value='1'/>
                                          </Trigger>
                                        </ControlTemplate.Triggers>
                                      </ControlTemplate>
                                    </Thumb.Template>
                                  </Thumb>
                                </Track.Thumb>
                                <Track.IncreaseRepeatButton>
                                  <RepeatButton Command='ScrollBar.PageDownCommand' Focusable='False' Template='{StaticResource PageArea}'/>
                                </Track.IncreaseRepeatButton>
                              </Track>
                            </Grid>
                          </ControlTemplate>
                        </Setter.Value>
                      </Setter>
                    </Trigger>
                  </Style.Triggers>
                </Style>");
        }

        private void AddNavigation(Grid grid, StackPanel[] forms, int selected)
        {
            Resources[typeof(ScrollBar)] = CreateScrollStyle();
            tabs = new Button[forms.Length];
            pages = new ScrollViewer[forms.Length];
            var bar = BuildShell(grid);
            for (int i = 0; i < tabs.Length; i++)
            {
                tabs[i] = NavigationButton(i);
                bar.Children.Add(tabs[i]);
                pages[i] = new ScrollViewer { Content = forms[i], Foreground = Ui.Muted, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
                Ui.Put(grid, pages[i], row: 1);
            }
            SelectTab(selected);
        }

        private void SelectTab(int page)
        {
            if (activeTab == page) return;
            displayChoices.Dismiss();
            sectionTitle.Text = sectionNames[page];
            for (int i = 0; i < tabs.Length; i++)
            {
                if (activeTab >= 0 && i != activeTab && i != page) continue;
                bool active = i == page;
                tabs[i].Background = active ? accent : System.Windows.Media.Brushes.Transparent;
                tabs[i].Foreground = active ? System.Windows.Media.Brushes.White : Ui.Muted;
                tabs[i].Content = NavigationFace(i, tabs[i].Foreground);
                pages[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            }
            if (activeTab >= 0) Ui.AnimateTab(pages[page], page - activeTab);
            activeTab = page;
        }

        private CheckBox Toggle(Feature feature, string text)
        {
            var toggle = Ui.Switch(text, settings.On(feature));
            toggle.FontSize = 13;
            toggle.Margin = new Thickness(0, 5, 4, 5);
            switches.Add(feature, toggle);
            return toggle;
        }

        private static UniformGrid Pairs(params UIElement[] items)
        {
            var grid = new UniformGrid { Columns = 2 };
            foreach (var item in items) grid.Children.Add(item);
            return grid;
        }

        private static void DependsOn(CheckBox parent, params UIElement[] items)
        {
            Action update = () => { foreach (var item in items) item.IsEnabled = parent.IsChecked == true && parent.IsEnabled; };
            parent.Checked += (s, e) => update();
            parent.Unchecked += (s, e) => update();
            parent.IsEnabledChanged += (s, e) => update();
            update();
        }

        private void AddFeatureGroups(StackPanel board, StackPanel island, StackPanel ai)
        {
            Group(board, "Các khối trên màn hình phụ", Ui.Vertical(
                Pairs(Toggle(Feature.Clock, "Đồng hồ và ngày"), Toggle(Feature.Weather, "Thời tiết"),
                    Toggle(Feature.Timer, "Pomodoro"), Toggle(Feature.Computer, "Máy tính"),
                    Toggle(Feature.Ai, "Mức sử dụng AI"), Toggle(Feature.Vps, "VPS"),
                    Toggle(Feature.YouTube, "Trình phát YouTube"), Toggle(Feature.Footer, "Thanh phím tắt")),
                Ui.Space(0, 5), Ui.Wrap("Bảng tự sắp xếp lại khi ẩn khối. Tắt trình phát sẽ dừng nhạc và ẩn các nút YouTube trên Notch.", 12, Ui.Muted)));
            Group(board, "Đồng hồ và lịch", Pairs(Toggle(Feature.Lunar, "Lịch âm"), Toggle(Feature.DayProgress, "Tiến độ ngày")));
            Group(board, "Chỉ số máy tính", Pairs(Toggle(Feature.Cpu, "CPU"), Toggle(Feature.Ram, "RAM"),
                Toggle(Feature.Gpu, "GPU"), Toggle(Feature.Temperature, "Nhiệt độ GPU"), Toggle(Feature.Disk, "Ổ hệ thống"),
                Toggle(Feature.Network, "Mạng"), Toggle(Feature.Uptime, "Thời gian chạy và quạt")));
            Group(board, "Tìm nhạc", Toggle(Feature.MusicShortcut, "Phím tắt toàn hệ thống Ctrl+Alt+N"));

            var description = Ui.Wrap("", 12, Ui.Muted);
            Action preview = () =>
            {
                var hidden = shortcutDraft.QuickLaunchHidden ?? new string[0];
                var names = QuickLaunchEditor.Presets.Where(item => !hidden.Contains(item.Key)).Select(item => item.Value).ToList();
                if (!string.IsNullOrWhiteSpace(shortcutDraft.QuickLaunchTarget)) names.Add(shortcutDraft.QuickLaunchName);
                description.Text = names.Count == 0 ? "Chưa chọn lối tắt nào." : string.Join("  ·  ", names);
            };
            preview();
            var customize = Ui.Button("Tùy chỉnh mở nhanh", () =>
            {
                var editor = new QuickLaunchEditor(shortcutDraft) { Owner = this };
                if (editor.ShowDialog() == true) preview();
            }, Ui.Blue);
            Group(island, "Trang chủ Notch", Ui.Vertical(Ui.Row(Toggle(Feature.QuickLaunch, "Mở nhanh"), customize),
                Ui.Space(0, 5), description, Ui.Space(0, 7), Ui.Rule(), Ui.Space(0, 4),
                Pairs(Toggle(Feature.NotchTimer, "Pomodoro"), Toggle(Feature.NotchAi, "Hạn mức AI"),
                    Toggle(Feature.NotchMusic, "Điều khiển YouTube"), Toggle(Feature.Visualizer, "Sóng âm nhạc")),
                Ui.Space(0, 5), Ui.Wrap("Pomodoro tạm dừng khi anh tắt ở cả hai nơi. Tắt quay màn hình sẽ lưu video đang quay.", 12, Ui.Muted)));
            Group(island, "Khi thu gọn", Pairs(Toggle(Feature.NotchTime, "Giờ"), Toggle(Feature.NotchDate, "Ngày tháng")));
            Group(island, "Thanh công cụ", Pairs(Toggle(Feature.Controls, "Trung tâm điều khiển"),
                Toggle(Feature.DisplayPicker, "Chọn màn hình"), Toggle(Feature.Screenshot, "Chụp ảnh"),
                Toggle(Feature.Recording, "Quay màn hình"), Toggle(Feature.MusicSearch, "Tìm nhạc YouTube"),
                Toggle(Feature.ClipboardHistory, "Clipboard"), Toggle(Feature.NotchDrop, "Notch Drop · Gửi tệp")));
            Group(island, "Thông báo và cảnh báo", Ui.Vertical(Pairs(
                Toggle(Feature.TimerAlert, "Hết phiên Pomodoro"), Toggle(Feature.AiAlert, "Trạng thái và hạn mức AI"),
                Toggle(Feature.GpuAlert, "Nhiệt độ GPU cao"), Toggle(Feature.CpuAlert, "CPU tải cao"),
                Toggle(Feature.RamAlert, "RAM gần đầy"), Toggle(Feature.VpsAlert, "Kết nối VPS")),
                Ui.Space(0, 4), Ui.Wrap("Cảnh báo vẫn theo dõi dữ liệu khi ẩn khối trên bảng. Thông báo Windows và viền nằm trong Tổng quan.", 12, Ui.Muted)));

            Group(island, "Trung tâm điều khiển", Pairs(Toggle(Feature.Volume, "Âm lượng hệ thống"),
                Toggle(Feature.Wifi, "Wi-Fi"), Toggle(Feature.Bluetooth, "Bluetooth"), Toggle(Feature.Quiet, "Không làm phiền"),
                Toggle(Feature.Theme, "Đổi giao diện"), Toggle(Feature.Monitor, "Màn hình"), Toggle(Feature.Output, "Thiết bị âm thanh")));
            Group(ai, "Trợ lý trên Notch", Ui.Vertical(Toggle(Feature.Gemini, "Gemini và Dịch"),
                Pairs(Toggle(Feature.Ask, "Gõ để hỏi"), Toggle(Feature.GeminiActions, "Điều khiển bằng Gemini"),
                    Toggle(Feature.Voice, "Giữ để nói"), Toggle(Feature.LiveCaptions, "Phụ đề trực tiếp"),
                    Toggle(Feature.Speech, "Đọc câu trả lời"),
                    Toggle(Feature.Translation, "Dịch văn bản"), Toggle(Feature.Region, "Dịch vùng màn hình"))));
            Group(ai, "Nguồn hạn mức trên bảng và Notch", Pairs(Toggle(Feature.Claude, "Claude Code"),
                Toggle(Feature.Codex, "Codex"), Toggle(Feature.Antigravity, "Gemini / Antigravity")));
            DependsOn(switches[Feature.Clock], switches[Feature.Lunar], switches[Feature.DayProgress]);
            DependsOn(switches[Feature.Computer], switches[Feature.Cpu], switches[Feature.Ram], switches[Feature.Gpu],
                switches[Feature.Temperature], switches[Feature.Disk], switches[Feature.Network], switches[Feature.Uptime]);
            DependsOn(switches[Feature.YouTube], switches[Feature.NotchMusic], switches[Feature.MusicSearch], switches[Feature.MusicShortcut]);
            DependsOn(switches[Feature.NotchMusic], switches[Feature.Visualizer]);
            DependsOn(switches[Feature.Controls], switches[Feature.Volume], switches[Feature.Wifi], switches[Feature.Bluetooth],
                switches[Feature.Quiet], switches[Feature.Theme], switches[Feature.Monitor], switches[Feature.Output]);
            DependsOn(switches[Feature.Gemini], switches[Feature.Ask], switches[Feature.GeminiActions], switches[Feature.Voice],
                switches[Feature.Speech], switches[Feature.Translation], switches[Feature.Region]);
            DependsOn(switches[Feature.Voice], switches[Feature.LiveCaptions]);
            DependsOn(switches[Feature.Speech], readGeminiReplies);
            DependsOn(switches[Feature.Claude], readClaude);
        }

        private void CommitFeatures()
        {
            settings.DisabledFeatures = switches.Where(pair => pair.Value.IsChecked != true).Select(pair => pair.Key.ToString()).ToArray();
            settings.QuickLaunchName = shortcutDraft.QuickLaunchName;
            settings.QuickLaunchTarget = shortcutDraft.QuickLaunchTarget;
            settings.QuickLaunchHidden = shortcutDraft.QuickLaunchHidden;
        }
    }
}

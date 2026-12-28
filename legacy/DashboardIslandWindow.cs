using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Screen = System.Windows.Forms.Screen;

namespace SecondScreen
{
    internal sealed class IslandDisplay
    {
        public string Device { get; private set; }
        public string Title { get; private set; }
        public string Resolution { get; private set; }
        public bool Primary { get; private set; }
        public bool Portrait { get; private set; }
        public bool Offline { get { return Device != null && Resolution == null; } }
        public string Label { get { return Device == null ? Title : Title + " · " +
            (Offline ? "Đang ngắt kết nối" : Resolution + (Primary ? " (chính)" : "")); } }

        private IslandDisplay(string device, string title) { Device = device; Title = title; }

        public static IEnumerable<IslandDisplay> Options(string saved)
        {
            yield return new IslandDisplay(null, "Đi cùng bảng Màn hình phụ");
            var screens = Screen.AllScreens.OrderByDescending(screen => screen.Primary).ThenBy(screen => screen.DeviceName).ToArray();
            foreach (var screen in screens)
            {
                yield return new IslandDisplay(screen.DeviceName, DisplayLabel(screen.DeviceName)) {
                    Resolution = screen.Bounds.Width + "×" + screen.Bounds.Height,
                    Primary = screen.Primary, Portrait = screen.Bounds.Height > screen.Bounds.Width
                };
            }
            if (!string.IsNullOrEmpty(saved) && !screens.Any(screen => screen.DeviceName == saved))
                yield return new IslandDisplay(saved, DisplayLabel(saved));
        }

        private static string DisplayLabel(string name)
        {
            const string prefix = @"\\.\DISPLAY";
            return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? "Màn hình " + name.Substring(prefix.Length) : name;
        }

    }

    // Keep display choices inside the owner. A native context menu can outlive a
    // collapsing island and handles a second click on the anchor as an outside click.
    internal sealed class DisplayChoices : Border
    {
        private readonly StackPanel rows = Ui.Vertical();
        private readonly ScrollViewer scroll;
        private const string LinkIcon = "M10,13 Q13,16 16,13 L20,9 A4.25,4.25 0 0 0 14,3 L11,6 M14,11 Q11,8 8,11 L4,15 A4.25,4.25 0 0 0 10,21 L13,18";
        private const string PortraitIcon = "M6,2 H18 V19 H6 Z M12,19 V22 M8,22 H16";

        private readonly bool notch;
        public DisplayChoices(bool notch = false)
        {
            this.notch = notch;
            Visibility = Visibility.Collapsed;
            Background = Ui.Inset;
            BorderBrush = Ui.Line;
            BorderThickness = new Thickness(1);
            CornerRadius = new CornerRadius(16);
            Padding = new Thickness(5);
            scroll = new ScrollViewer { Content = rows, MaxHeight = 240, Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Child = scroll;
        }

        internal void Populate(string selected, Action<IslandDisplay> choose, bool captureOnly = false)
        {
            rows.Children.Clear();
            foreach (var display in IslandDisplay.Options(selected))
            {
                if (captureOnly && (display.Device == null || display.Offline)) continue;
                bool active = display.Device == selected;
                var button = Ui.Button("", () => choose(display), Ui.Blue, stretch: true);
                button.Height = 44;
                button.Margin = new Thickness(0, rows.Children.Count == 0 ? 0 : 3, 0, 0);
                button.Padding = new Thickness(10, 0, 10, 0);
                button.Background = active ? Ui.Control : Brushes.Transparent;
                button.BorderBrush = active ? Ui.Blue : Brushes.Transparent;
                button.IsEnabled = !display.Offline;
                AutomationProperties.SetName(button, display.Label + (active ? " · Đã chọn" : ""));
                var icon = display.Device == null ? LinkIcon : display.Portrait ? PortraitIcon : Ui.MonitorIcon;
                var name = Ui.Text(display.Title, notch ? NotchType.Body : 13, Ui.Ink, true);
                var label = Ui.Horizontal(Ui.Icon(icon, active ? Ui.Blue : Ui.Muted, 18), Ui.Space(11), name);
                if (display.Primary)
                {
                    label.Children.Add(Ui.Space(7));
                    var badge = Ui.Pill(Ui.Text("Chính", 10, Ui.Blue, true), active ? Ui.Inset : Ui.Control);
                    badge.Padding = new Thickness(7, 2, 7, 2);
                    label.Children.Add(badge);
                }
                var value = Ui.Text(display.Offline ? "Đang ngắt kết nối" : display.Resolution ?? "", notch ? NotchType.Label : 12, Ui.Muted);
                var check = Ui.Icon("M5,12 L10,17 L20,6", Ui.Blue, 17);
                check.Visibility = active ? Visibility.Visible : Visibility.Hidden;
                button.Content = Ui.Row(label, Ui.Horizontal(value, Ui.Space(12), check));
                rows.Children.Add(button);
            }
            scroll.ScrollToTop();
        }

        internal bool Dismiss()
        {
            if (Visibility != Visibility.Visible) return false;
            Visibility = Visibility.Collapsed;
            return true;
        }

        internal void Toggle(string selected, Action<IslandDisplay> choose, bool captureOnly = false)
        {
            if (Dismiss()) return;
            Populate(selected, choice => { Dismiss(); choose(choice); }, captureOnly);
            Visibility = Visibility.Visible;
            Ui.AnimateTab(this, 1);
        }
    }

    internal sealed partial class IslandWindow : Window
    {
        private const uint NoSize = 0x0001, NoZOrder = 0x0004, NoActivate = 0x0010;
        private Screen display;
        private bool releasing;
        private IntPtr handle;

        [StructLayout(LayoutKind.Sequential)]
        internal struct RectPixels { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr window, out RectPixels bounds);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        public IslandWindow(DynamicIsland island, Action moveBack)
        {
            Title = "Dynamic Island · Màn hình phụ";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = Ui.AppFont;
            Content = island;
            island.PassThroughChanged += SetTabPassThrough;
            tabTimer.Tick += (s, e) => MonitorTabs();

            SourceInitialized += (sender, args) =>
            {
                handle = new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(handle).AddHook(WindowMessage);
            };
            SizeChanged += (sender, args) => Center();
            Closing += (sender, args) =>
            {
                if (releasing) return;
                args.Cancel = true;
                Dispatcher.BeginInvoke(moveBack, DispatcherPriority.Normal);
            };
            Closed += (sender, args) => handle = IntPtr.Zero;
            PreviewKeyDown += (sender, args) =>
            {
                if (args.Key == System.Windows.Input.Key.Escape && island.IsExpanded)
                { if (!island.DismissDisplayChoices()) island.Collapse(true); args.Handled = true; }
            };
        }

        public void MoveTo(Screen screen)
        {
            tabGeneration++;
            display = screen;
            if (handle == IntPtr.Zero) new WindowInteropHelper(this).EnsureHandle();
            Center();
            if (!IsVisible) Show();
            Center();
            CheckBrowserTabs();
        }

        private void Center()
        {
            RectPixels bounds;
            if (handle == IntPtr.Zero || display == null || !GetWindowRect(handle, out bounds)) return;
            var island = Content as DynamicIsland;
            var target = island != null && island.Attached ? display.Bounds : display.WorkingArea;
            int left = target.Left + (target.Width - (bounds.Right - bounds.Left)) / 2;
            if (bounds.Left != left || bounds.Top != target.Top)
                SetWindowPos(handle, IntPtr.Zero, left, target.Top, 0, 0, NoActivate | NoZOrder | NoSize);
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x02E0) Dispatcher.BeginInvoke(new Action(Center), DispatcherPriority.Loaded); // WM_DPICHANGED
            return IntPtr.Zero;
        }

        public void ReleaseIsland()
        {
            releasing = true;
            tabTimer.Stop();
            var island = Content as DynamicIsland;
            if (island != null)
            {
                island.PassThroughChanged -= SetTabPassThrough;
                island.SetBrowserOverlap(false);
            }
            Content = null;
            Close();
        }
    }
}

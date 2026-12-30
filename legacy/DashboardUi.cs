using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Web.WebView2.Core;

namespace SecondScreen
{
    internal static class Ui
    {
        internal static void AnimateTab(FrameworkElement panel, int direction)
        {
            if (!SystemParameters.ClientAreaAnimation || !panel.IsVisible || direction == 0) return;
            var slide = panel.RenderTransform as TranslateTransform;
            if (slide == null) panel.RenderTransform = slide = new TranslateTransform();
            // Render-only transforms keep the header and layout measurements stable.
            slide.BeginAnimation(TranslateTransform.XProperty, TabMotion(Math.Sign(direction) * 9, 0, 185),
                HandoffBehavior.SnapshotAndReplace);
            panel.BeginAnimation(UIElement.OpacityProperty, TabMotion(.48, 1, 145),
                HandoffBehavior.SnapshotAndReplace);
        }

        private static DoubleAnimation TabMotion(double from, double to, int ms)
        {
            var motion = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
            };
            Timeline.SetDesiredFrameRate(motion, 120);
            motion.Freeze();
            return motion;
        }

        private static readonly List<Action<bool>> Palette = new List<Action<bool>>();
        public static readonly SolidColorBrush Background = Tone("#07080A", "#EDF1F7");
        public static readonly LinearGradientBrush Backdrop = Gradient("#0E1013", "#060709", "#F6F8FD", "#DCE4EF");
        public static readonly LinearGradientBrush Card = Gradient("#16181C", "#0D0F12", "#FCFDFF", "#EEF2F8");
        public static readonly LinearGradientBrush Hero = Gradient("#1A1C21", "#101115", "#FFFFFF", "#E6EDF8");
        public static readonly LinearGradientBrush Chrome = Gradient("#181A1F", "#0F1114", "#FFFFFF", "#EAF0F7");
        public static readonly LinearGradientBrush Edge = Gradient("#34373F", "#202328", "#FFFFFF", "#B8C6D7");
        public static readonly SolidColorBrush Inset = Tone("#101115", "#E8EEF6");
        public static readonly SolidColorBrush Control = Tone("#1A1C21", "#F1F5FB");
        public static readonly SolidColorBrush Line = Tone("#292C33", "#C5CFDE");
        public static readonly SolidColorBrush Track = Tone("#272A31", "#D2DCEB");
        public static readonly SolidColorBrush Ink = Tone("#E5E7EB", "#192538");
        public static readonly SolidColorBrush Muted = Tone("#A4A8B2", "#4D5C72");
        public static readonly SolidColorBrush Blue = Tone("#91AED9", "#255F9B");
        public static readonly SolidColorBrush Green = Tone("#76BDA7", "#207659");
        public static readonly SolidColorBrush Purple = Tone("#B2A2D8", "#6646A2");
        public static readonly SolidColorBrush Orange = Tone("#D8A187", "#8C4B2D");
        public static readonly SolidColorBrush Yellow = Tone("#DDB57B", "#88551C");
        public static readonly SolidColorBrush Red = Tone("#DD8F9E", "#9C3150");
        internal static readonly FontFamily AppFont = new FontFamily(new Uri("pack://application:,,,/"),
            "/Man-hinh-phu;component/fonts/#Be Vietnam Pro");
        public static readonly ImageSource AppIcon = LoadAppIcon();
        public static bool IsLight { get; private set; }

        private static Color ParseColor(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }

        private static SolidColorBrush Tone(string darkHex, string lightHex)
        {
            Color dark = ParseColor(darkHex), light = ParseColor(lightHex);
            var brush = new SolidColorBrush(dark);
            Palette.Add(isLight => brush.Color = isLight ? light : dark);
            return brush;
        }

        private static GradientStop Shade(string darkHex, string lightHex, double offset)
        {
            Color dark = ParseColor(darkHex), light = ParseColor(lightHex);
            var stop = new GradientStop(dark, offset);
            Palette.Add(isLight => stop.Color = isLight ? light : dark);
            return stop;
        }

        private static LinearGradientBrush Gradient(string darkTop, string darkBottom, string lightTop, string lightBottom)
        {
            return new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0.82, 1),
                GradientStops = { Shade(darkTop, lightTop, 0), Shade(darkBottom, lightBottom, 1) } };
        }

        public static void SetTheme(bool isLight)
        {
            if (IsLight == isLight) return;
            IsLight = isLight;
            foreach (var apply in Palette) apply(isLight);
            if (Application.Current != null)
                foreach (Window window in Application.Current.Windows) ApplyChrome(window);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);

        public static void ThemeWindow(Window window)
        {
            window.Background = Background;
            window.FontFamily = AppFont;
            window.SourceInitialized += (sender, args) => ApplyChrome(window);
        }

        private static void ApplyChrome(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            int dark = IsLight ? 0 : 1, caption = ColorRef(Background.Color), text = ColorRef(Ink.Color);
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            if (window is QuickMusic)
            {
                int rounded = 2;
                DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int));
            }
            if (window is SettingsWindow || window is YouTubeSearchWindow || window is QuickMusic)
            {
                // Suppress the Windows accent outline without replacing the native resize frame.
                HideAccentBorder(handle);
            }
            DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
        }

        private static int HideAccentBorder(IntPtr handle)
        {
            const int DwmwaBorderColor = 34;
            int noBorder = unchecked((int)0xFFFFFFFE);
            return DwmSetWindowAttribute(handle, DwmwaBorderColor, ref noBorder, sizeof(int));
        }

        private static int ColorRef(Color color) { return color.R | (color.G << 8) | (color.B << 16); }

        public static void ApplyWebTheme(CoreWebView2 browser)
        {
            if (browser == null) return;
            try { browser.Profile.PreferredColorScheme = IsLight ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark; }
            catch (COMException) { }
            catch (InvalidOperationException) { }
        }

        private static ImageSource LoadAppIcon()
        {
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("DashboardIcon"))
            {
                var decoder = new IconBitmapDecoder(resource, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapFrame largest = decoder.Frames[0];
                foreach (BitmapFrame frame in decoder.Frames)
                    if (frame.PixelWidth > largest.PixelWidth) largest = frame;
                largest.Freeze();
                return largest;
            }
        }

        public static System.Drawing.Icon TrayIcon()
        {
            using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("DashboardIcon"))
                return new System.Drawing.Icon(resource, System.Windows.Forms.SystemInformation.SmallIconSize);
        }

        public static TextBlock Text(string text, double size = 15, Brush color = null, bool bold = false)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = color ?? Ink,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, FontFamily = AppFont,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        }

        public static TextBlock Wrap(string text, double size = 15, Brush color = null)
        {
            var label = Text(text, size, color);
            label.TextWrapping = TextWrapping.Wrap;
            label.TextTrimming = TextTrimming.None;
            return label;
        }

        public static Border Panel(UIElement content)
        {
            return new Border { Background = Card, BorderBrush = Edge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(24), Padding = new Thickness(21), Child = content };
        }

        public static Border Well(UIElement content, Thickness padding)
        {
            return new Border { Background = Inset, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14),
                Padding = padding, Child = content };
        }

        public static Border Pill(UIElement content, Brush fill = null)
        {
            return new Border { Background = fill ?? Control, CornerRadius = new CornerRadius(14), Padding = new Thickness(9, 5, 9, 5), Child = content, VerticalAlignment = VerticalAlignment.Center };
        }

        public static StackPanel Horizontal(params UIElement[] children)
        {
            var panel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var child in children) panel.Children.Add(child);
            return panel;
        }

        public static StackPanel Vertical(params UIElement[] children)
        {
            var panel = new StackPanel();
            foreach (var child in children) panel.Children.Add(child);
            return panel;
        }

        public static DockPanel Row(UIElement left, UIElement right)
        {
            var panel = new DockPanel();
            DockPanel.SetDock(right, Dock.Right);
            panel.Children.Add(right);
            panel.Children.Add(left);
            return panel;
        }

        public static Grid Columns(params double[] widths)
        {
            var grid = new Grid();
            foreach (double w in widths) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w < 0 ? new GridLength(-w, GridUnitType.Star) : new GridLength(w) });
            return grid;
        }

        public static Grid Rows(params double[] heights)
        {
            var grid = new Grid();
            foreach (double h in heights) grid.RowDefinitions.Add(new RowDefinition { Height = h < 0 ? new GridLength(-h, GridUnitType.Star) : new GridLength(h) });
            return grid;
        }

        public static T Put<T>(Grid grid, T element, int column = 0, int row = 0) where T : UIElement
        {
            Grid.SetColumn(element, column);
            Grid.SetRow(element, row);
            grid.Children.Add(element);
            return element;
        }

        public static FrameworkElement Space(double width, double height = 0) { return new Border { Width = width, Height = height }; }
        public static FrameworkElement Rule() { return new Border { Height = 1, Background = Line }; }
        public static FrameworkElement Dot(Brush color, double size = 7) { return new Ellipse { Width = size, Height = size, Fill = color, VerticalAlignment = VerticalAlignment.Center }; }

        public static FrameworkElement Icon(string data, Brush color, double size = 18)
        {
            return new Viewbox { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Child = new Canvas {
                Width = 24, Height = 24, Children = { new Path { Data = Geometry.Parse(data), Stroke = color, StrokeThickness = 1.65,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round } }
            } };
        }

        public const string MonitorIcon = "M3,4 H21 V17 H3 Z M12,17 V21 M8,21 H16";
        public const string ServerIcon = "M3,4 H21 V11 H3 Z M3,13 H21 V20 H3 Z M6,7.5 H7 M6,16.5 H7 M15,7.5 H18 M15,16.5 H18";
        public const string ClockIcon = "M12,3 A9,9 0 1 1 11.99,3 M12,7 V12 L15,14";
        public const string SparkIcon = "M12,2 L14.5,9.5 L22,12 L14.5,14.5 L12,22 L9.5,14.5 L2,12 L9.5,9.5 Z";
        public const string CloudIcon = "M7,19 H18 A4,4 0 0 0 19,11 A7,7 0 0 0 6,10 A4.5,4.5 0 0 0 7,19 Z";
        public const string SunIcon = "M12,7 A5,5 0 1 1 11.99,7 M12,2 V4 M12,20 V22 M2,12 H4 M20,12 H22 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5";
        public const string MoonIcon = "M20,14.5 A8.6,8.6 0 1 1 9.5,4 A7.4,7.4 0 0 0 20,14.5 Z";

        public static FrameworkElement Heading(string icon, string title, Brush accent)
        {
            return Horizontal(Icon(icon, accent), Space(9), Text(title, 18, Ink, true));
        }

        public static Button Button(string label, Action click, Brush accent = null, string tooltip = null, bool filled = false, bool stretch = false)
        {
            var button = new Button { Content = label, Padding = new Thickness(11, 6, 11, 6), BorderThickness = new Thickness(1),
                Background = filled ? (accent ?? Blue) : Control, Foreground = filled ? Background : (accent ?? Ink), BorderBrush = Line,
                FontSize = 13, FontWeight = FontWeights.SemiBold, FontFamily = AppFont, Cursor = Cursors.Hand, ToolTip = tooltip, Tag = accent ?? Yellow };
            var template = new ControlTemplate(typeof(Button));
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.Name = "Frame";
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(16));
            frame.SetValue(Border.SnapsToDevicePixelsProperty, true);
            frame.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding("BorderThickness") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            frame.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Center);
            presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            frame.AppendChild(presenter);
            template.VisualTree = frame;
            foreach (DependencyProperty property in new[] { UIElement.IsMouseOverProperty, UIElement.IsKeyboardFocusedProperty })
            {
                var trigger = new Trigger { Property = property, Value = true };
                trigger.Setters.Add(new Setter(Border.BorderBrushProperty, new System.Windows.Data.Binding("Tag") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }, "Frame"));
                trigger.Setters.Add(new Setter(Border.OpacityProperty, 0.86, "Frame"));
                template.Triggers.Add(trigger);
            }
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(Border.OpacityProperty, 0.45, "Frame"));
            template.Triggers.Add(disabled);
            button.Template = template;
            button.Click += (sender, args) => click();
            return button;
        }

        private static System.Windows.Data.Binding FromControl(string property)
        {
            return new System.Windows.Data.Binding(property) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent };
        }

        public static CheckBox Switch(string label, bool enabled)
        {
            var control = new CheckBox { Content = label, IsChecked = enabled, Background = Inset, BorderBrush = Line, Foreground = Ink,
                Tag = Yellow, FontSize = 14, FontFamily = AppFont, Cursor = Cursors.Hand };
            var template = new ControlTemplate(typeof(CheckBox));
            var row = new FrameworkElementFactory(typeof(StackPanel));
            row.Name = "Row";
            row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            var track = new FrameworkElementFactory(typeof(Border));
            track.Name = "Track";
            track.SetValue(FrameworkElement.WidthProperty, 38.0);
            track.SetValue(FrameworkElement.HeightProperty, 21.0);
            track.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            track.SetValue(Border.CornerRadiusProperty, new CornerRadius(11));
            track.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            track.SetValue(Border.PaddingProperty, new Thickness(3));
            track.SetBinding(Border.BackgroundProperty, FromControl("Background"));
            track.SetBinding(Border.BorderBrushProperty, FromControl("BorderBrush"));
            var thumb = new FrameworkElementFactory(typeof(Ellipse));
            thumb.Name = "Thumb";
            thumb.SetValue(FrameworkElement.WidthProperty, 13.0);
            thumb.SetValue(FrameworkElement.HeightProperty, 13.0);
            thumb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
            thumb.SetBinding(Shape.FillProperty, FromControl("Foreground"));
            track.AppendChild(thumb);
            row.AppendChild(track);
            var caption = new FrameworkElementFactory(typeof(ContentPresenter));
            caption.SetValue(FrameworkElement.MarginProperty, new Thickness(9, 0, 0, 0));
            caption.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            row.AppendChild(caption);
            template.VisualTree = row;
            var active = new Trigger { Property = CheckBox.IsCheckedProperty, Value = true };
            active.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right, "Thumb"));
            active.Setters.Add(new Setter(Shape.FillProperty, FromControl("Tag"), "Thumb"));
            active.Setters.Add(new Setter(Border.BorderBrushProperty, FromControl("Tag"), "Track"));
            template.Triggers.Add(active);
            var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(UIElement.OpacityProperty, 0.48, "Row"));
            template.Triggers.Add(disabled);
            control.Template = template;
            return control;
        }

        public static double? Percent(double? value, double? total) { return total > 0 && value.HasValue ? value / total * 100 : null; }
        public static string Format(double? value, string format = "0", string unit = "")
        {
            return value.HasValue ? value.Value.ToString(format, CultureInfo.InvariantCulture) + unit : "—";
        }

        public static string Capacity(double? used, double? total) { return used.HasValue && total.HasValue ? Format(used, "0.#") + " / " + Format(total, "0.#") + " GiB" : "—"; }
        public static string Speed(double? bytes)
        {
            if (!bytes.HasValue) return "—";
            if (bytes >= 1000000) return Format(bytes / 1000000, "0.#", " MB/s");
            if (bytes >= 1000) return Format(bytes / 1000, "0.#", " kB/s");
            return Format(bytes, "0", " B/s");
        }
    }

    internal sealed class ClockText : StackPanel
    {
        private readonly double size, digitWidth;
        private readonly Brush ink;
        private string text = "";

        public ClockText(string initial, double size, Brush ink)
        {
            this.size = size;
            this.ink = ink;
            Orientation = Orientation.Horizontal;
            VerticalAlignment = VerticalAlignment.Center;

            // Be Vietnam Pro has proportional digits. Equal-width cells keep the clock steady.
            var sample = Ui.Text("", size, ink, true);
            var available = new Size(double.PositiveInfinity, double.PositiveInfinity);
            double widestDigit = 0;
            foreach (char digit in "0123456789")
            {
                sample.Text = digit.ToString();
                sample.Measure(available);
                widestDigit = Math.Max(widestDigit, sample.DesiredSize.Width);
            }
            digitWidth = Math.Ceiling(widestDigit) + 1;
            Text = initial;
        }

        public string Text
        {
            get { return text; }
            set
            {
                if (text == value) return;
                text = value;
                if (Children.Count != value.Length)
                {
                    Children.Clear();
                    for (int i = 0; i < value.Length; i++)
                        Children.Add(Ui.Text("", size, ink, true));
                }
                for (int i = 0; i < value.Length; i++)
                {
                    var cell = (TextBlock)Children[i];
                    cell.Text = value[i].ToString();
                    cell.Width = char.IsDigit(value[i]) ? digitWidth : double.NaN;
                    cell.TextAlignment = TextAlignment.Center;
                }
                AutomationProperties.SetName(this, value);
            }
        }
    }

    internal sealed class Meter : FrameworkElement
    {
        private readonly Brush brush;
        private readonly bool quota;
        private double? percent;
        public Meter(Brush brush, bool quota = false) { this.brush = brush; this.quota = quota; Height = 7; }
        public void Set(double? value) { if (percent == value) return; percent = value; InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            double w = ActualWidth, h = ActualHeight;
            drawing.DrawRoundedRectangle(Ui.Track, null, new Rect(0, 0, w, h), h / 2, h / 2);
            if (percent > 0)
                drawing.DrawRoundedRectangle(quota && percent < 15 ? Ui.Red : brush,
                    null, new Rect(0, 0, Math.Min(w, Math.Max(h, w * percent.Value / 100)), h), h / 2, h / 2);
        }
    }

    internal sealed class Gauge : FrameworkElement
    {
        private readonly Brush brush;
        private double? percent;
        public Gauge(Brush brush) { this.brush = brush; Width = 88; Height = 88; }
        public void Set(double? value) { if (value == percent) return; percent = value; InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            const double radius = 38, center = 44, thickness = 6;
            var pen = new Pen(brush, thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            drawing.DrawEllipse(null, new Pen(Ui.Track, thickness), new Point(center, center), radius, radius);
            if (percent >= 100) drawing.DrawEllipse(null, pen, new Point(center, center), radius, radius);
            else if (percent > 0)
            {
                double radians = percent.Value * Math.PI / 50;
                var arc = new StreamGeometry();
                using (var path = arc.Open())
                {
                    path.BeginFigure(new Point(center, center - radius), false, false);
                    path.ArcTo(new Point(center + Math.Sin(radians) * radius, center - Math.Cos(radians) * radius),
                        new Size(radius, radius), 0, percent > 50, SweepDirection.Clockwise, true, false);
                }
                drawing.DrawGeometry(null, pen, arc);
            }
        }
    }

    internal sealed class Sparkline : FrameworkElement
    {
        private readonly System.Collections.Generic.List<double> values = new System.Collections.Generic.List<double>();
        public Sparkline() { Height = 57; }
        public void Add(double value) { if (values.Count == 28) values.RemoveAt(0); values.Add(Math.Max(0, Math.Min(100, value))); InvalidateVisual(); }
        public void Clear() { values.Clear(); InvalidateVisual(); }
        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            double width = ActualWidth, height = ActualHeight;
            var grid = new Pen(Ui.Line, 1);
            for (int i = 0; i < 3; i++) drawing.DrawLine(grid, new Point(0, 3 + (height - 6) * i / 2), new Point(width, 3 + (height - 6) * i / 2));
            if (values.Count == 0) return;
            var pen = new Pen(Ui.Blue, 2) { LineJoin = PenLineJoin.Round };
            if (values.Count == 1)
            {
                drawing.DrawEllipse(Ui.Blue, null, new Point(width - 3, 3 + (height - 6) * (1 - values[0] / 100)), 3, 3);
                return;
            }
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                double step = (width - 4) / (values.Count - 1);
                path.BeginFigure(new Point(2, 3 + (height - 6) * (1 - values[0] / 100)), false, false);
                for (int i = 1; i < values.Count; i++) path.LineTo(new Point(2 + step * i, 3 + (height - 6) * (1 - values[i] / 100)), true, false);
            }
            drawing.DrawGeometry(null, pen, line);
        }
    }
}

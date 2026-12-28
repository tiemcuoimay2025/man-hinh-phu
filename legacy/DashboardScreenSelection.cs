using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;
using Forms = System.Windows.Forms;

namespace SecondScreen
{
    internal static class ScreenSelection
    {
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);

        public static async Task<byte[]> CaptureAsync()
        {
            var selected = await PickAsync("Kéo để chọn vùng dịch  ·  Esc để hủy");
            return selected.HasValue ? await Task.Run(() => Encode(selected.Value)) : null;
        }

        public static async Task<Drawing.Rectangle?> PickAsync(string hint)
        {
            var picked = new TaskCompletionSource<Drawing.Rectangle?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var windows = new List<SelectionWindow>();
            Drawing.Rectangle? selected;
            try
            {
                foreach (var screen in Forms.Screen.AllScreens)
                {
                    var window = new SelectionWindow(screen.Bounds, hint, box => picked.TrySetResult(box));
                    windows.Add(window);
                    window.Place();
                    window.Show();
                    window.Place();
                }
                var active = windows.FirstOrDefault(window => window.Bounds.Contains(Forms.Cursor.Position)) ?? windows.FirstOrDefault();
                if (active == null) return null;
                active.Activate();
                selected = await picked.Task;
            }
            finally
            {
                foreach (var window in windows) window.Dismiss();
            }
            if (selected.HasValue) await Task.Delay(100);
            return selected;
        }

        public static void SavePng(Drawing.Rectangle bounds, string file)
        {
            using (var captured = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format24bppRgb))
            {
                using (var surface = Drawing.Graphics.FromImage(captured))
                    surface.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
                using (var stream = File.Open(file, FileMode.CreateNew, FileAccess.Write))
                    captured.Save(stream, Imaging.ImageFormat.Png);
            }
        }

        private static byte[] Encode(Drawing.Rectangle bounds)
        {
            using (var captured = new Drawing.Bitmap(bounds.Width, bounds.Height, Imaging.PixelFormat.Format24bppRgb))
            {
                using (var drawing = Drawing.Graphics.FromImage(captured))
                    drawing.CopyFromScreen(bounds.Location, Drawing.Point.Empty, bounds.Size, Drawing.CopyPixelOperation.SourceCopy);
                double scale = Math.Min(1, 2000.0 / Math.Max(bounds.Width, bounds.Height));
                if (scale >= 1) return Jpeg(captured);
                using (var reduced = new Drawing.Bitmap(Math.Max(1, (int)(bounds.Width * scale)), Math.Max(1, (int)(bounds.Height * scale))))
                {
                    using (var drawing = Drawing.Graphics.FromImage(reduced))
                    {
                        drawing.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        drawing.DrawImage(captured, 0, 0, reduced.Width, reduced.Height);
                    }
                    return Jpeg(reduced);
                }
            }
        }

        private static byte[] Jpeg(Drawing.Bitmap image)
        {
            using (var stream = new MemoryStream())
            using (var options = new Imaging.EncoderParameters(1))
            {
                options.Param[0] = new Imaging.EncoderParameter(Imaging.Encoder.Quality, 90L);
                var encoder = Imaging.ImageCodecInfo.GetImageEncoders().First(item => item.FormatID == Imaging.ImageFormat.Jpeg.Guid);
                image.Save(stream, encoder, options);
                return stream.ToArray();
            }
        }

        private sealed class SelectionWindow : Window
        {
            private readonly Canvas canvas = new Canvas();
            private readonly Rectangle box;
            private readonly Action<Drawing.Rectangle?> pick;
            private Point? anchor;
            private bool dismissed;
            public Drawing.Rectangle Bounds { get; private set; }

            public SelectionWindow(Drawing.Rectangle bounds, string instruction, Action<Drawing.Rectangle?> pick)
            {
                Bounds = bounds;
                this.pick = pick;
                Title = "Chọn vùng màn hình";
                WindowStyle = WindowStyle.None;
                AllowsTransparency = true;
                Background = Brushes.Transparent;
                ResizeMode = ResizeMode.NoResize;
                ShowInTaskbar = false;
                ShowActivated = false;
                Topmost = true;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Width = 200; Height = 160;
                Cursor = Cursors.Cross;

                canvas.Background = new SolidColorBrush(Color.FromArgb(50, 0, 0, 0));
                box = new Rectangle { Stroke = Brushes.CornflowerBlue, StrokeThickness = 2,
                    Fill = new SolidColorBrush(Color.FromArgb(22, 100, 149, 237)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
                canvas.Children.Add(box);
                var hint = new Border { Background = new SolidColorBrush(Color.FromRgb(14, 18, 27)), CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(14, 7, 14, 7), IsHitTestVisible = false,
                    Child = Ui.Text(instruction, 14, Brushes.White, true) };
                var root = new Grid();
                root.Children.Add(canvas);
                root.Children.Add(hint);
                hint.HorizontalAlignment = HorizontalAlignment.Center;
                hint.VerticalAlignment = VerticalAlignment.Top;
                hint.Margin = new Thickness(0, 12, 0, 0);
                Content = root;
                canvas.MouseLeftButtonDown += (sender, args) =>
                {
                    anchor = Clamp(args.GetPosition(canvas));
                    canvas.CaptureMouse();
                    DrawBox(anchor.Value);
                    args.Handled = true;
                };
                canvas.MouseMove += (sender, args) => { if (anchor.HasValue) DrawBox(Clamp(args.GetPosition(canvas))); };
                canvas.MouseLeftButtonUp += (sender, args) =>
                {
                    if (!anchor.HasValue) return;
                    Point start = canvas.PointToScreen(anchor.Value), end = canvas.PointToScreen(Clamp(args.GetPosition(canvas)));
                    var region = Drawing.Rectangle.FromLTRB((int)Math.Floor(Math.Min(start.X, end.X)), (int)Math.Floor(Math.Min(start.Y, end.Y)),
                        (int)Math.Ceiling(Math.Max(start.X, end.X)), (int)Math.Ceiling(Math.Max(start.Y, end.Y)));
                    region = Drawing.Rectangle.Intersect(region, Bounds);
                    anchor = null;
                    canvas.ReleaseMouseCapture();
                    pick(region.Width >= 8 && region.Height >= 8 ? (Drawing.Rectangle?)region : null);
                };
                canvas.LostMouseCapture += (sender, args) => { if (anchor.HasValue) { anchor = null; if (!dismissed) pick(null); } };
                PreviewMouseRightButtonDown += (sender, args) => { pick(null); args.Handled = true; };
                PreviewKeyDown += (sender, args) => { if (args.Key == Key.Escape) { pick(null); args.Handled = true; } };
                Closed += (sender, args) => { if (!dismissed) { dismissed = true; pick(null); } };
            }

            public void Place()
            {
                IntPtr handle = new WindowInteropHelper(this).EnsureHandle();
                SetWindowPos(handle, IntPtr.Zero, Bounds.Left, Bounds.Top, Bounds.Width, Bounds.Height, 0x0014);
            }

            public void Dismiss()
            {
                if (dismissed) return;
                dismissed = true;
                Close();
            }

            private Point Clamp(Point value)
            {
                return new Point(Math.Max(0, Math.Min(canvas.ActualWidth, value.X)), Math.Max(0, Math.Min(canvas.ActualHeight, value.Y)));
            }

            private void DrawBox(Point cursor)
            {
                Point from = anchor.Value;
                Canvas.SetLeft(box, Math.Min(from.X, cursor.X)); Canvas.SetTop(box, Math.Min(from.Y, cursor.Y));
                box.Width = Math.Abs(from.X - cursor.X); box.Height = Math.Abs(from.Y - cursor.Y);
                box.Visibility = Visibility.Visible;
            }
        }
    }
}

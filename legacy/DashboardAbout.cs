using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SecondScreen
{
    internal sealed partial class SettingsWindow
    {
        private const string CoffeeAccount = "0938498077";
        private const string CoffeeIcon = "M3,9 H17 V14 A6,6 0 0 1 11,20 H9 A6,6 0 0 1 3,14 Z M17,10 H19 A3,3 0 0 1 19,16 H17 M6,3 Q8,4 6,6 M10,2 Q12,3.5 10,6 M14,3 Q16,4 14,6";

        private static Border CoffeeCode()
        {
            // Keep the supplied VietQR PNG intact in the executable. Display only the
            // code area here, with a white quiet zone independent of the window theme.
            BitmapFrame image;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("CoffeeVietQR"))
                image = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            var code = new ImageBrush(image) {
                ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
                Viewbox = new Rect(11.0 / image.PixelWidth, 0, 360.0 / image.PixelWidth, 360.0 / image.PixelHeight),
                Stretch = Stretch.Fill
            };
            code.Freeze();
            var square = new Border { Width = 202, Height = 202, Background = code };
            RenderOptions.SetBitmapScalingMode(square, BitmapScalingMode.HighQuality);
            var frame = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14),
                Padding = new Thickness(9), Child = square, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
            AutomationProperties.SetName(frame, "Mã VietQR mời tác giả cà phê, ngân hàng MB");
            return frame;
        }

        private static Grid BankRow(string label, string value, Button action = null)
        {
            var row = Ui.Columns(114, -1, action == null ? 0 : 30);
            row.MinHeight = 31;
            Ui.Put(row, Ui.Text(label, 12, Ui.Muted));
            Ui.Put(row, Ui.Text(value, 13, Ui.Ink, true), 1);
            if (action != null) Ui.Put(row, action, 2);
            return row;
        }

        private static StackPanel AboutPage()
        {
            var page = NewPage();
            var brand = Ui.Columns(58, 16, -1);
            Ui.Put(brand, new Image { Source = Ui.AppIcon, Width = 58, Height = 58 });
            Ui.Put(brand, Ui.Vertical(Ui.Text("Màn hình phụ", 23, Ui.Ink, true), Ui.Space(0, 3),
                Ui.Horizontal(Ui.Text("Tác giả", 13, Ui.Muted), Ui.Space(7), Ui.Text("Minh Tâm Đoàn", 13, Ui.Blue, true))), 2);
            var intro = Ui.Wrap("Theo dõi thời tiết, máy tính, VPS và hạn mức AI. Mở Notch để điều khiển nhạc, hẹn giờ Pomodoro, hỏi Gemini hoặc dịch màn hình.", 14, Ui.Muted);
            intro.LineHeight = 22;
            var hero = Ui.Panel(Ui.Vertical(brand, Ui.Space(0, 14), intro));
            hero.Background = Ui.Hero;
            hero.Margin = new Thickness(0, 10, 0, 14);
            page.Children.Add(hero);

            var feedback = Ui.Text("VietQR  ·  MB Bank", 12, Ui.Muted, true);
            feedback.HorizontalAlignment = HorizontalAlignment.Center;
            var copy = DynamicIsland.IconButton("M9,8 H20 V21 H9 Z M15,5 V3 H4 V16 H6", "Sao chép số tài khoản", () =>
            {
                try
                {
                    Clipboard.SetText(CoffeeAccount);
                    feedback.Text = "Đã sao chép số tài khoản";
                    feedback.Foreground = Ui.Green;
                }
                catch (ExternalException)
                {
                    feedback.Text = "Chưa sao chép được";
                    feedback.Foreground = Ui.Orange;
                }
            }, Ui.Blue, 28);

            var heading = Ui.Horizontal(Ui.Icon(CoffeeIcon, Ui.Yellow, 23), Ui.Space(10),
                Ui.Text("Mời tác giả một ly cà phê", 17, Ui.Ink, true));
            var thanks = Ui.Wrap("Nếu thấy ứng dụng hữu ích, bạn có thể quét mã bằng ứng dụng ngân hàng. Cảm ơn bạn!", 13, Ui.Muted);
            thanks.LineHeight = 20;
            var details = Ui.Vertical(heading, Ui.Space(0, 10), thanks, Ui.Space(0, 16), Ui.Rule(), Ui.Space(0, 9),
                BankRow("Ngân hàng", "MB Bank"), BankRow("Chủ tài khoản", "DOAN MINH TAM"),
                BankRow("Số tài khoản", CoffeeAccount, copy), BankRow("Nội dung", "Moi tac gia ly cafe"));
            details.VerticalAlignment = VerticalAlignment.Center;
            var qr = Ui.Vertical(CoffeeCode(), Ui.Space(0, 8), feedback);
            qr.VerticalAlignment = VerticalAlignment.Center;
            var layout = Ui.Columns(-1, 248);
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Ui.Put(layout, details);
            Ui.Put(layout, qr, 1);
            layout.SizeChanged += (sender, args) =>
            {
                if (!args.WidthChanged) return;
                bool stack = args.NewSize.Width < 554;
                layout.ColumnDefinitions[1].Width = new GridLength(stack ? 0 : 248);
                Grid.SetColumn(qr, stack ? 0 : 1);
                Grid.SetRow(qr, stack ? 1 : 0);
                qr.Margin = stack ? new Thickness(0, 18, 0, 0) : new Thickness(28, 0, 0, 0);
            };
            page.Children.Add(Ui.Panel(layout));
            return page;
        }
    }
}

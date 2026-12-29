using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace SecondScreen
{
    internal sealed partial class SettingsWindow
    {
        private OracleSshProfile guideOracle;
        internal bool SearchAfterSave { get; private set; }
        private const string WebViewPage = "https://developer.microsoft.com/microsoft-edge/webview2/#download-section";

        private void Visit(string url)
        {
            try { using (Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })) { } }
            catch (Win32Exception) { error.Text = "Không mở được trình duyệt. Thử lại từ Windows."; }
            catch (InvalidOperationException) { error.Text = "Hãy kiểm tra trình duyệt mặc định của Windows."; }
        }

        private static Button GuideButton(string label, Action action, bool primary = false)
        {
            var button = Ui.Button(label, action, primary ? Ui.Blue : Ui.Ink, filled:primary);
            button.Padding = new Thickness(12, 6, 12, 6);
            button.FontSize = 12;
            button.Margin = new Thickness(0, 4, 7, 1);
            return button;
        }

        private static WrapPanel Actions(params Button[] buttons)
        {
            var panel = new WrapPanel();
            foreach (var button in buttons) panel.Children.Add(button);
            return panel;
        }

        private void Jump(int page, FrameworkElement field = null)
        {
            SelectTab(page);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (field == null) pages[page].ScrollToTop();
                else { field.BringIntoView(); if (field.IsEnabled) field.Focus(); }
            }), DispatcherPriority.Loaded);
        }

        private static void Topic(StackPanel page, string icon, Brush color, string heading, string state,
            string[] steps, params Button[] actions)
        {
            var content = Ui.Vertical();
            content.Visibility = Visibility.Collapsed;
            content.Margin = new Thickness(12,0,12,12);
            content.Children.Add(Ui.Rule());
            for (int i = 0; i < steps.Length; i++)
            {
                var row = Ui.Columns(23,7,-1);
                row.Margin = new Thickness(0,9,0,0);
                var number = Ui.Text((i+1).ToString(), 12, color, true);
                number.HorizontalAlignment = HorizontalAlignment.Center;
                Ui.Put(row,new Border { Width=22, Height=22, Background=Ui.Control,CornerRadius=new CornerRadius(11),
                    VerticalAlignment=VerticalAlignment.Top,Child=number });
                var body = Ui.Wrap(steps[i],13,Ui.Ink);
                body.LineHeight = 21;
                Ui.Put(row,body,2);
                content.Children.Add(row);
            }
            if (actions.Length != 0)
            {
                var bar = Actions(actions); bar.Margin = new Thickness(30,6,0,0);
                content.Children.Add(bar);
            }
            var arrow = Ui.Icon("M6,9 L12,15 L18,9",Ui.Muted,16);
            arrow.RenderTransformOrigin = new Point(.5,.5);
            var header = Ui.Columns(24,10,-1,8,0,9,18);
            header.ColumnDefinitions[4].Width = GridLength.Auto;
            Ui.Put(header,Ui.Icon(icon,color,20));
            Ui.Put(header,Ui.Text(heading,14,Ui.Ink,true),2);
            var badge = Ui.Pill(Ui.Text(state,11,Ui.Muted,true));
            badge.Padding = new Thickness(9,3,9,3);
            Ui.Put(header,badge,4); Ui.Put(header,arrow,6);
            header.SizeChanged += (s,e) => badge.Visibility = header.ActualWidth < 398 ? Visibility.Collapsed : Visibility.Visible;
            var toggle = Ui.Button("",() =>
            {
                bool show = content.Visibility != Visibility.Visible;
                content.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                arrow.RenderTransform = new RotateTransform(show ? 180 : 0);
                if (show)
                {
                    Ui.AnimateTab(content, 1);
                    content.Dispatcher.BeginInvoke(new Action(() => content.BringIntoView()), DispatcherPriority.Loaded);
                }
            },Ui.Blue,heading,stretch:true);
            toggle.Background = Brushes.Transparent;
            toggle.BorderBrush = Brushes.Transparent;
            toggle.Height = 49; toggle.Padding = new Thickness(12,3,12,3);
            toggle.Content = header;
            AutomationProperties.SetName(toggle, heading);
            var card = Ui.Well(Ui.Vertical(toggle,content),new Thickness(0));
            card.Background = Ui.Card;
            card.Margin = new Thickness(0,0,0,7);
            page.Children.Add(card);
        }

        private void GuideVps()
        {
            var dialog = new OracleSetupWindow(guideOracle ?? settings.Oracle) { Owner=this, WindowStartupLocation=WindowStartupLocation.CenterOwner };
            if (dialog.ShowDialog() != true) return;
            guideOracle = dialog.Result;
            vpsUrl.Text = guideOracle.MetricsUrl;
            switches[Feature.Vps].IsChecked = true;
            Jump(4,vpsName);
            error.Text = "Đã kết nối VPS. Chọn Lưu cài đặt để dùng trên bảng.";
        }

        private static bool WebViewInstalled()
        {
            try { return !string.IsNullOrWhiteSpace(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
            catch (WebView2RuntimeNotFoundException) { return false; }
            catch (System.Runtime.InteropServices.COMException) { return false; }
            catch (DllNotFoundException) { return false; }
        }

        private static string FindCli(Func<string> probe, string tool)
        {
            try { return probe() == null ? "Chưa thấy " + tool : "Có " + tool; }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is ArgumentException || ex is NotSupportedException || ex is UnauthorizedAccessException)) throw;
                return "Kiểm tra cài đặt";
            }
        }

        private StackPanel GuidePage(Action pickWeather)
        {
            var page = NewPage();
            var intro = Ui.Wrap("Giờ, lịch âm và chỉ số máy tính tự cập nhật. Chọn những mục bạn cần bên dưới, rồi bấm Lưu cài đặt. Bạn có thể quay lại đây bất cứ lúc nào.",13,Ui.Muted);
            intro.LineHeight = 21;
            var brand = Ui.Row(Ui.Text("Bắt đầu với Màn hình phụ",20,Ui.Ink,true),
                new Image { Source=Ui.AppIcon, Width=32,Height=32 });
            var town = Ui.Text("Thời tiết  ·  " + weatherLocation.Name,12,Ui.Blue,true);
            var hero = Ui.Panel(Ui.Vertical(brand,Ui.Space(0,3),intro,Ui.Space(0,9),town,Ui.Space(0,3),
                Actions(GuideButton("Ghim vị trí",() => { pickWeather(); town.Text = "Thời tiết  ·  " + weatherLocation.Name; },true),
                    GuideButton("Chọn khối hiển thị",() => Jump(1)),GuideButton("Tự mở cùng Windows",() => Jump(4,autoStart)))));
            hero.Background = Ui.Hero;
            hero.Padding = new Thickness(17,13,17,14);
            hero.CornerRadius = new CornerRadius(16); hero.Margin = new Thickness(0,5,0,14);
            page.Children.Add(hero);
            page.Children.Add(Ui.Text("Chọn một mục để xem cách thiết lập",13,Ui.Muted,true));
            page.Children.Add(Ui.Space(0,9));

            Topic(page,Ui.MonitorIcon,Ui.Blue,"Màn hình, Notch và khay hệ thống","F10  ·  F11",new[] {
                "Nhấn Windows + P và chọn Mở rộng (Extend). Trong cài đặt hiển thị của Windows, chọn màn hình phụ rồi chọn Dọc (Portrait) nếu đã xoay màn hình.",
                "Bật Tự né tab và nút ứng dụng trong Kiểu Notch để bấm xuyên qua vạch mảnh. Giữ chuột ở giữa mép trên nửa giây để mở Notch. F10 đổi màn hình. F11 bật hoặc tắt toàn màn hình. Esc trở về cửa sổ. Trong Tổng quan, chọn màn hình riêng cho Notch và bật thông báo nếu muốn.",
                "Tin mới hiện trên Notch 5 giây. Rê chuột để giữ, bấm thẻ để mở ứng dụng gửi. Bấm chuông để xem lại. Trả lời ↗ mở Trung tâm thông báo Windows. Chọn tin gốc và nhập câu trả lời nếu ứng dụng hỗ trợ. Xóa tất cả chỉ xóa lịch sử trên Notch.",
                "Vào Tổng quan → Hiển thị để bật riêng Dashboard màn hình 2 và Notch. Khi Dashboard tắt, Notch dùng màn hình đã chọn hoặc màn hình chính. Nếu tắt cả hai, bấm phải biểu tượng cạnh đồng hồ Windows rồi chọn Cài đặt.",
                "Trong Tổng quan → Thú cưng pixel, chọn loài và bật Chạy nhảy hoặc Nhắc cho ăn. Bấm Cho ăn trên trang chủ Notch vào các bữa 7h, 12h và 18h. Mỗi bữa cho ăn một lần.",
                "Trên Notch, bấm biểu tượng Clipboard để tìm văn bản, liên kết hoặc ảnh trong Win + V. Chọn một mục để sao chép rồi nhấn Ctrl + V ở nơi cần dán. Bật lịch sử trong Cài đặt Windows → Hệ thống → Clipboard nếu cần.",
                "Ghim tối đa 12 mục riêng trên máy. Xóa lịch sử Windows vẫn giữ các bản ghim trên Notch. Để xóa bản ghim, vào Đã ghim và bấm bỏ ghim. Ẩn công cụ ở Cài đặt → Notch → Thanh công cụ.",
                "Đóng cửa sổ sẽ ẩn bảng. Nhấp đúp biểu tượng cạnh đồng hồ Windows để mở lại, hoặc nhấp phải và chọn Thoát để tắt hẳn."
            },GuideButton("Màn hình Windows",() => Visit("ms-settings:display")),GuideButton("Chọn vị trí Notch",() => Jump(0)));

            Topic(page,DropPanel.Symbol,Ui.Green,"Notch Drop · Gửi và nhận tệp","Cùng mạng LAN",new[] {
                "Kết nối hai thiết bị cùng mạng LAN. Kéo tối đa 100 tệp từ Explorer lên Notch, hoặc bấm biểu tượng bốn ô → Notch Drop → Chọn tệp. Nếu Notch chỉ là một nét nhỏ, kéo tệp đến giữa mép trên và chờ khung mở.",
                "Khi bấm Notch Drop, khung giữ nguyên chiều cao dưới con trỏ. Di chuột lên để chọn cách gửi. Rời Notch chỉ thu gọn khung, phiên truyền vẫn tiếp tục. Bấm Dừng để kết thúc.",
                "LocalSend · Mở LocalSend trên thiết bị kia và bật HTTPS. Chọn đúng tên và IP trên Notch rồi bấm Gửi. Nếu không thấy thiết bị, nhập IP. Để nhận, mở LocalSend trong Notch Drop khi chưa chọn tệp, rồi chọn tên Notch trên máy gửi.",
                "Web Drop · Trên máy kia, mở địa chỉ hiện trên Notch, nhập mã 6 số rồi xác nhận trên Notch. Tải từng tệp hoặc kéo tệp vào trang để gửi ngược lại.",
                "QR Drop · Chọn tệp trước, quét mã bằng camera điện thoại rồi xác nhận trên Notch. Một thiết bị được tải mỗi tệp một lần.",
                "Web và QR dùng HTTP chưa mã hóa. Chỉ dùng trên mạng tin cậy. Nếu Windows báo mạng công cộng hoặc chưa xác định, hai mục này sẽ bị chặn. Bạn vẫn có thể dùng LocalSend sau khi kiểm tra người nhận.",
                "Tệp nhận lưu trong Downloads → Notch Drop, tối đa 16 GB mỗi tệp. Phiên tự đóng khi đổi mạng hoặc sau 5 phút không truyền tệp."
            },GuideButton("Cài đặt Notch Drop",() => Jump(2,switches[Feature.NotchDrop]),true),
              GuideButton("Tải LocalSend",() => Visit("https://localsend.org/download")));

            Topic(page,"M4,4 H20 V20 H4 Z M8,8 H16 V16 H8 Z M9,1 V4 M15,1 V4 M9,20 V23 M15,20 V23",Ui.Green,
                "Máy tính, thời tiết và Pomodoro","Windows · WDDM",new[] {
                "CPU, RAM, ổ hệ thống và tốc độ mạng lấy trực tiếp từ Windows. Nhiệt độ và tốc độ quạt lấy từ trình điều khiển GPU qua WDDM nếu được hỗ trợ. Dấu gạch ngang nghĩa là chưa có số liệu.",
                "Chọn Ghim vị trí, nhập tên thành phố, bấm Tìm rồi chọn kết quả. Nếu trùng tên, dùng Nhập tọa độ. Dự báo cần Internet.",
                "Chọn thời lượng tập trung và nghỉ trong Chung. Bấm Bắt đầu trên bảng hoặc Notch để chạy Pomodoro."
            },GuideButton("Thời tiết và hẹn giờ",() => Jump(4,focus)),GuideButton("Ẩn chỉ số không dùng",() => Jump(1,switches[Feature.Gpu])));

            bool web = WebViewInstalled();
            Topic(page,"M9,17 V5 L20,3 V15 M9,17 A3.5,3 0 1 1 8.99,17 M20,15 A3.5,3 0 1 1 19.99,15",Ui.Red,
                "YouTube và hàng đợi",web ? "Ctrl + Alt + N" : "Cần WebView2",new[] {
                web ? "Bấm Tìm trên Notch hoặc nhấn Ctrl + Alt + N. Tìm theo tên hoặc dán link YouTube. Bấm kết quả để xem ngay. Dùng ↑ ↓ và Enter để phát rồi đóng cửa sổ." :
                    "Tải Evergreen Bootstrapper từ Microsoft, cài WebView2 rồi mở lại ứng dụng. Các khối khác vẫn dùng được.",
                "Chọn Xem tại đây để chuyển video vào thư viện. Bấm Ẩn để nghe nền. Chọn Dừng và đóng YouTube từ khay hệ thống để giải phóng WebView2.",
                "Shift + Enter phát kế tiếp. Ctrl + Enter hoặc dấu + thêm vào hàng đợi. Vào Hàng đợi → Lưu danh sách, đặt tên rồi mở lại ở Đã lưu. Chọn Phát tất cả để xem lần lượt.",
                "Gần đây, Xem nhiều nhất và Yêu thích được lưu trên máy. Mục Xem nhiều nhất bắt đầu tính từ khi dùng phiên bản này. Bấm biểu tượng ngôi sao để tìm thêm theo kênh.",
                "Bấm Mở rộng cạnh ô tìm kiếm để xem video lớn hơn. Bấm Thu gọn để xem lại hàng AI và VPS. Bạn cũng có thể chọn bài ngay từ danh sách cạnh video.",
                "Khi chỉ bật Notch, trình phát mở ở trang chủ Notch sau khi bạn chọn bài. Nhạc vẫn phát khi Notch thu gọn.",
                "Bấm Thư viện trên Dashboard để mở thư viện YouTube. Nút Trang chủ và Đăng nhập nằm cạnh ô tìm nhanh và trong cửa sổ YouTube. Sau khi YouTube xác nhận đăng nhập, nút đổi thành Tài khoản. Nếu video bị chặn phát nhúng, bấm ↗ cạnh trái tim."
            }, web ? GuideButton("Lưu và tìm nhạc",() => { switches[Feature.YouTube].IsChecked = true; SearchAfterSave=true; Save(); if (DialogResult != true) SearchAfterSave=false; },true)
                   : GuideButton("Tải WebView2",() => Visit(WebViewPage),true));

            string codexRoot = Environment.GetEnvironmentVariable("CODEX_HOME");
            if (string.IsNullOrWhiteSpace(codexRoot)) codexRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            Topic(page,"M4,6 L10,12 L4,18 M12,18 H21",Ui.Blue,"Hạn mức Codex",
                Directory.Exists(Path.Combine(codexRoot,"sessions")) ? "Có thư mục phiên" : "Chưa thấy phiên",new[] {
                "Mở Codex trên máy này, đăng nhập và gửi một yêu cầu. Chờ Codex trả lời rồi nhấn Làm mới ở khối Mức sử dụng AI.",
                "Ứng dụng đọc hạn mức từ nhật ký phiên trên máy mỗi 45 giây. Nếu chưa hiện, kiểm tra mục Codex đã bật và phiên gần đây có dữ liệu hạn mức. Không cần nhập API key."
            },GuideButton("Kiểm tra nguồn Codex",() => Jump(3,switches[Feature.Codex])));

            Topic(page,"M12,2 V22 M2,12 H22 M5,5 L19,19 M5,19 L19,5",Ui.Orange,"Hạn mức Claude Code",
                FindCli(ClaudeCli.Locate, "Claude Code"),new[] {
                "Cài Claude Code trên Windows, chạy claude trong một thư mục bạn tin cậy và đăng nhập. Gõ /usage để kiểm tra tài khoản có hiển thị hạn mức.",
                "Bật Tự đọc Usage của Claude Code trong Gemini và AI rồi lưu. Ứng dụng kiểm tra mỗi 15 phút khi bạn dùng máy. Bật Chỉ chạy CLI khi bấm Làm mới để tự chọn lúc cập nhật.",
                "Nếu không dùng dòng lệnh, bạn có thể nhập thủ công phần trăm còn lại cho 5 giờ và tuần."
            },GuideButton("Mở tùy chọn Claude",() => Jump(3,readClaude)),GuideButton("Cài Claude Code ↗",() => Visit("https://code.claude.com/docs/en/setup")));

            Topic(page,Ui.SparkIcon,Ui.Purple,"Hạn mức Antigravity",FindCli(Usage.FindAgy, "agy"),new[] {
                "Cài Antigravity CLI, mở PowerShell mới và chạy agy. Đăng nhập bằng tài khoản Google đang dùng cho Antigravity.",
                "Chạy agy usage --json. Nếu Google yêu cầu xác minh, làm theo liên kết trong cửa sổ AGY hoặc chọn tài khoản đủ điều kiện.",
                "Bấm Làm mới ở góc phải khối Mức sử dụng AI. Ứng dụng đọc nhóm Gemini Models mỗi 15 phút khi bạn dùng máy, trừ khi chọn cập nhật thủ công. Khóa API Gemini không cung cấp hạn mức này."
            },GuideButton("Cài Antigravity CLI ↗",() => Visit("https://antigravity.google/docs/getting-started/?app=antigravity&tab=cli")),
                GuideButton("Tùy chọn hạn mức",() => Jump(3,geminiFive)));

            Topic(page,Ui.SparkIcon,Ui.Blue,"Hỏi Gemini, giọng nói và dịch",
                string.IsNullOrWhiteSpace(settings.GeminiKeyProtected) ? "Cần API key" : "Đã lưu khóa",new[] {
                "Mở Google AI Studio, đăng nhập và tạo API key của bạn. Dán khóa vào ô Gemini API key trong Gemini và AI rồi lưu. Không gửi khóa cho người khác.",
                "Mở biểu tượng Gemini trên Notch để gõ câu hỏi hoặc dán văn bản. Giữ Ctrl + Alt + G để nói, thả phím để gửi. Dùng Dịch vùng để khoanh phần cần dịch.",
                "Bật Điều khiển bằng Gemini, YouTube và Tìm nhạc. Thử “Mở YouTube bài Nơi này có anh”, “Mở nhạc lofi”, “Tạm dừng nhạc”, “Phát tiếp nhạc” hoặc “Âm lượng YouTube 30%”. Nếu có nhiều bản, chọn một bản trên Notch.",
                "Nói “Thêm bài này vào yêu thích” để lưu trên máy. “Bài trước” và “Bài tiếp theo” dùng lịch sử phiên nghe, hàng đợi hoặc playlist. Nếu video không cho phát nhúng, bấm ↗ cạnh trái tim trên Dashboard.",
                "Văn bản, ảnh vùng chọn hoặc âm thanh khi bạn sử dụng tính năng này được gửi đến Gemini. Kiểm tra nội dung trước khi gửi."
            },GuideButton("Lấy API key ↗",() => Visit("https://aistudio.google.com/apikey")),GuideButton("Nhập khóa",() => Jump(3,geminiKey),true));

            Topic(page,"M3,4 H21 V10 H3 Z M3,14 H21 V20 H3 Z M7,7 H8 M7,17 H8",Ui.Green,"Kết nối VPS",
                !string.IsNullOrWhiteSpace(settings.VpsUrl) ? "Đã cấu hình" : "Tùy chọn",new[] {
                "Mở trang quản lý của nhà cung cấp VPS. Tìm địa chỉ IP hoặc tên máy, tài khoản và cổng SSH (thường là 22). Máy tính cần OpenSSH Client.",
                "Bấm Thiết lập VPS. Chọn Linux nếu có Python 3 và /proc, hoặc Windows Server nếu có OpenSSH Server, PowerShell và quyền đọc CIM. Hai chế độ này không cài gì lên VPS.",
                "Nhập thông tin SSH và chọn khóa riêng hoặc dùng ssh-agent. Bấm Kết nối, đối chiếu vân tay máy chủ khi được hỏi, rồi Lưu cài đặt.",
                "Đã dùng bộ thu thập cũ? Chọn Dịch vụ Linux. Chỉ bật cài đặt khi cần và có quyền root hoặc sudo trên máy dùng systemd.",
                "Có URL số liệu riêng? Dán URL HTTPS trả về JSON ở Chung → VPS. Ví dụ các trường được hỗ trợ gồm cpu_percent, ram_total_gib và uptime_days."
            },GuideButton("Thiết lập VPS",GuideVps,true),GuideButton("Nhập URL có sẵn",() => Jump(4,vpsUrl)));
            return page;
        }
    }
}

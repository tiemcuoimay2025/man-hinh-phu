# Màn hình phụ 1.1.10

[Trang giới thiệu](https://tiemcuoimay2025.github.io/man-hinh-phu/) · [Tải bộ cài Windows x64](https://github.com/tiemcuoimay2025/man-hinh-phu/releases/download/v1.1.10/Man-hinh-phu-Setup.exe) · [Tải bản portable](https://github.com/tiemcuoimay2025/man-hinh-phu/releases/download/v1.1.10/Man-hinh-phu-Native-win-x64.zip) · [Ghi chú và SHA-256](RELEASE-1.1.10.md)

Dashboard hiển thị lịch âm, thời tiết, Pomodoro, chỉ số máy tính, hạn mức AI, VPS và YouTube. Notch giúp điều khiển nhạc, xem thông báo, dùng Gemini, dịch nội dung và chuyển tệp trong mạng LAN.

![Trang giới thiệu Màn hình phụ](assets/preview.jpg)

## Có gì mới trong bản 1.1.10?

Bật **Tự né tab và nút** trong Cài đặt nhanh để Notch thu thành vạch mảnh khi che vùng cần bấm. Bạn có thể bấm xuyên qua vạch hoặc giữ chuột ở giữa mép trên khoảng nửa giây để mở Notch. Tính năng này hoạt động với cả kiểu nổi và kiểu dính mép.

Thông báo Windows hiện trong 5 giây. Rê chuột để giữ thẻ, bấm để mở ứng dụng gửi. Khi nhận diện được popup riêng của Telegram Desktop, Notch báo có tin mới và lưu thời điểm trong tab **Tin báo**. Nội dung tin nhắn riêng không hiển thị trong trường hợp này.

Giao diện Dashboard, trang chính Notch và cài đặt nhanh sử dụng Rust và Slint. Một số tiện ích vẫn dùng WPF trên .NET Framework 4.8 và được mở theo nhu cầu. WebView2 chỉ chạy khi cần duyệt hoặc phát YouTube. Chọn **Ẩn** để nghe nền hoặc **Dừng và đóng YouTube** từ khay hệ thống để giải phóng trình phát.

Phần minh họa trên web dùng dữ liệu mẫu và âm thanh tạo trong trình duyệt. Giao diện Native có một số khác biệt với hình minh họa và bản 1.0.6. Xem [hướng dẫn sử dụng và giới hạn hiện tại](README-native.md).

## Bắt đầu

1. Tải **Man-hinh-phu-Setup.exe**. Khi cập nhật, hãy kết thúc truyền tệp, quay màn hình và thoát bản cũ từ khay hệ thống.
2. Chọn **Mở rộng** trong Windows bằng **Win + P**. Dùng **F10** đổi màn hình, **F11** bật toàn màn hình và **F1** mở hướng dẫn.
3. Vào **Cài đặt → Tất cả cài đặt** để chọn các khối theo dõi, cấu hình VPS, Gemini và tùy chỉnh Notch. Bật **Đọc hạn mức CLI thủ công** để giới hạn việc gọi Claude Code và Antigravity vào lúc bấm **Làm mới**.
4. Nhấn **Ctrl + Alt + N** để tìm video. Bấm **+** để thêm vào hàng đợi và **Lưu danh sách** để phát lại.
5. Giữ **Ctrl + Alt + G**, chờ báo thu âm rồi nói và thả phím. Có thể gõ lệnh hoặc dán văn bản vào Gemini. Giọng nói và yêu cầu tự do cần khóa API riêng.

Web Drop và QR Drop dùng HTTP không mã hóa, chỉ dùng với tệp không nhạy cảm trong mạng riêng tin cậy. Với LocalSend, kiểm tra đúng người nhận trước khi gửi.

## Biên dịch trên Windows x64

Cần Rust MSVC hỗ trợ edition 2024, Visual Studio Build Tools với C++, Windows SDK, .NET Framework 4.8 và PowerShell 7. Giải nén các gói NuGet Microsoft.Web.WebView2 1.0.4402.50 và QRCoder 1.6.0 thành hai thư mục riêng.

```powershell
.\build-native.ps1 -WebViewSdk C:\SDK\webview2 -QrSdk C:\SDK\qrcoder
cargo test --release --locked
```

Bản chạy được tạo trong `bundle`. Gói portable nằm trong `..\outputs`. Bộ cài dùng `Man-hinh-phu.nsi` với NSIS Unicode và tệp giấy phép NSIS ở thư mục cha của `NSISDIR`. Thư mục `bench` chứa công cụ kiểm thử. Các bài kiểm thử phát nhạc cần mạng và WebView2.

Phông chữ Be Vietnam Pro dùng [SIL Open Font License](assets/OFL.txt). Thông tin Slint có tại **Khay hệ thống → Giới thiệu Slint**. Giấy phép bổ sung đi kèm bản cài và bản portable.

Tác giả ứng dụng **Minh Tâm Đoàn**.

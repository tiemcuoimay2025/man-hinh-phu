## Màn hình phụ 1.1.0 · Native cho Windows x64

- Dashboard, trang chính Notch và cài đặt nhanh chuyển sang Rust + Slint. Các chức năng chuyên dụng như Gemini, Clipboard, Notch Drop, trình phát và cài đặt nâng cao vẫn dùng WPF khi mở.
- GPU lấy số liệu từ Windows qua WDDM, tùy mức hỗ trợ của trình điều khiển. Đường hầm VPS dùng OpenSSH tách khỏi cửa sổ console.
- Nhấn **Ctrl + Alt + N** để tìm video. Chọn **Ẩn** để nghe nền hoặc **Dừng và đóng YouTube** trong menu khay để giải phóng WebView2. Trình duyệt không được tải sẵn lúc khởi động.
- Vào **Cài đặt → Tất cả cài đặt** để tùy chỉnh chi tiết. Nhấn **F1** để mở hướng dẫn.

### Cài đặt và cập nhật

Chọn **Man-hinh-phu-Setup.exe** để cài đặt. Nếu đang dùng bản cũ, hãy kết thúc các phiên truyền tệp và quay màn hình rồi chọn **Thoát** từ khay hệ thống. Bản ZIP dùng trực tiếp sau khi giải nén đầy đủ thư mục.

Ứng dụng cần Windows 10 phiên bản 2004 trở lên hoặc Windows 11 x64 và .NET Framework 4.8. YouTube cần WebView2 Runtime. Các cấu hình có sẵn được sao chép sang hồ sơ Native trong cùng tài khoản Windows. Phiên đăng nhập YouTube dùng lại hồ sơ WebView2 của ứng dụng.

### Những điểm cần lưu ý

Giao diện Native có một số khác biệt về bố cục, ảnh bìa, visualizer, thú cưng, chọn màn hình và ưu tiên thông báo. Nếu cần quay lại, hãy thoát ứng dụng và dùng [bản 1.0.6](https://github.com/tiemcuoimay2025/man-hinh-phu/releases/tag/v1.0.6). Thiết lập đã đổi trong bản Native không tự chuyển ngược sang hồ sơ cũ.

### SHA-256

- **Man-hinh-phu-Setup.exe**  `1CAF54D7C2CD5D163066D263D651B31E414DE591C9865749EC20C943F4B6A584`
- **Man-hinh-phu-Native-win-x64.zip**  `D33FFA693E51614F487FDED207E359F53322C8B235E9C6D685369CA683352E1F`

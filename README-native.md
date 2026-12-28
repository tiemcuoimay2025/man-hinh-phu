# Màn hình phụ · Native

Bản trải nghiệm Windows x64 của Minh Tâm Đoàn. Nhánh cục bộ `port/rust-slint` dựa trên bản 1.0.6.

## Chạy trên máy anh

1. Thoát Màn hình phụ cũ từ khay hệ thống để nhường cổng SSH và phím nóng.
2. Nếu dùng ZIP, giải nén cả thư mục. Mở **Man-hinh-phu-Native.exe** ngay cạnh thư mục **components**. Không tách riêng tệp EXE.
3. Dashboard ưu tiên màn hình phụ dọc. Dùng F10 để đổi màn hình, F11 để bật toàn màn hình, Esc để thu về cửa sổ. Biểu tượng bánh răng mở cài đặt nhanh. Chọn **Tất cả cài đặt** để sửa cấu hình nâng cao, Gemini, tính năng riêng lẻ, ứng dụng mở nhanh và tùy chọn khởi động.
4. Rê chuột lên Notch để mở. Có thể chuyển Notch sang màn hình kế tiếp bằng biểu tượng màn hình. Nhấp phải biểu tượng khay để hiện, ẩn, mở hướng dẫn hoặc thoát.
5. **Ctrl + Alt + N** mở thư viện YouTube. Chọn video, bấm **Ẩn** để tiếp tục nghe nền. Bấm dấu **×** trên bộ phát, **■** ở Notch hoặc **Dừng và đóng YouTube** trong menu khay để kết thúc hẳn. Đóng riêng hộp tìm kiếm khi đang phát sẽ giữ bài đang nghe.
6. **Ctrl + Alt + G** mở chế độ nói. Giữ phím đến khi thấy báo thu âm rồi thả để gửi. Gemini cần API key của anh. Có thể gõ, dán văn bản hoặc chọn vùng dịch trong bảng Gemini.
7. Gạt **Đọc hạn mức CLI thủ công** sang bật nếu chỉ muốn gọi Claude Code và Antigravity khi bấm **Làm mới**. Codex đọc nhật ký cục bộ. Dấu gạch ngang là dữ liệu chưa có.

## Hồ sơ và quay lại bản cũ

Lần đầu chạy, bản Native sao chép cấu hình, thư viện nhạc và các mục Clipboard đã ghim sang `%LOCALAPPDATA%\ManHinhPhu.Native` khi có sẵn. Khóa Gemini tiếp tục được Windows bảo vệ theo tài khoản hiện tại. Không cần sao chép khóa thủ công trên cùng tài khoản. Phiên YouTube thật dùng lại thư mục đăng nhập WebView2 của ứng dụng cũ. Bài thử dùng thư mục riêng.

Muốn quay lại, tắt tự khởi động của bản Native nếu anh đã bật, chọn **Thoát** từ khay rồi chạy lại bản 1.0.6. Hai bản dùng shortcut Startup khác nhau. Tránh cho cả hai cùng khởi động. Bản thử không tự thay thế chương trình đang dùng.

## Phạm vi bản thử

Dashboard, trang chính Notch, cài đặt nhanh, khay hệ thống, Pomodoro, lịch âm, cảm biến Windows, thời tiết, Codex và đường hầm OpenSSH chạy trong Rust, Slint và Win32. Một lớp nhỏ biên dịch từ C++ dùng kiểu dữ liệu của Windows SDK để hỏi WDDM về GPU. Nhiệt độ, quạt và VRAM tùy thuộc trình điều khiển. Tốc độ quạt hiển thị theo RPM. Số liệu tải GPU dùng engine bận nhất nên có thể khác NVML.

Các bảng chuyên dụng dùng lại mã .NET Framework 4.8 của bản 1.0.6 theo yêu cầu, gồm cài đặt nâng cao, hướng dẫn, Gemini, thông báo, Clipboard, Drop, công cụ, điều khiển, trình phát và một số nguồn dữ liệu. Giao diện chính không chạy trình duyệt. WebView2 chỉ được tạo khi cần phát hoặc duyệt YouTube. Không có backend mới. Máy khác cần Windows x64, .NET Framework 4.8, WebView2 Runtime để xem video và OpenSSH Client nếu dùng SSH.

Đây là bản chuyển đổi chưa đạt tương đương hoàn toàn. Trang chính Notch và bố cục tùy biến được dựng lại. Ảnh bìa, visualizer, hàng đợi cảnh báo, hiệu ứng thú cưng, chọn màn hình và cách tránh tab chưa giống hệt bản cũ. Những hộp chức năng mở lần đầu có thể mất thêm thời gian. Tính năng thông báo Windows cần được hệ điều hành cấp quyền. Nên giữ bản cũ để đối chiếu.

Thông tin Slint có trong **Khay hệ thống → Giới thiệu Slint**. Thư mục **licenses** chứa giấy phép đi kèm.

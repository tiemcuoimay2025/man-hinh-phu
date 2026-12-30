# Màn hình phụ · Native

Phiên bản 1.1.11 cho Windows x64 · Minh Tâm Đoàn.

## Cài đặt và sử dụng

1. Thoát Màn hình phụ cũ từ khay hệ thống để nhường cổng SSH và phím nóng.
2. Mở **Man-hinh-phu-Setup.exe** và làm theo hướng dẫn. Nếu dùng ZIP, giải nén cả thư mục. Mở **Man-hinh-phu-Native.exe** ngay cạnh thư mục **components**. Không tách riêng tệp EXE.
3. Dashboard ưu tiên màn hình phụ dọc. Dùng F10 để đổi màn hình, F11 để bật toàn màn hình, Esc để thu về cửa sổ. Biểu tượng bánh răng mở cài đặt nhanh. Chọn **Tất cả cài đặt** để sửa cấu hình nâng cao, Gemini, tính năng riêng lẻ, ứng dụng mở nhanh và tùy chọn khởi động.
4. Rê chuột lên Notch để xem YouTube, Pomodoro, hạn mức AI và Mở nhanh cùng trên Trang chủ. Các mục đã tắt trong Cài đặt sẽ ẩn. Bấm biểu tượng hoặc tên tiện ích ở hàng trên để mở, bấm hình ngôi nhà để trở về. Nếu muốn luôn thấy đồng hồ khi có cửa sổ phía sau, tắt **Tự né tab và nút** và **Notch tối giản** trong Cài đặt. Nhấp phải biểu tượng khay để hiện, ẩn, mở hướng dẫn hoặc thoát.
5. **Ctrl + Alt + N** mở tìm nhanh. Bấm **Thư viện** trên Dashboard để xem thư viện YouTube của anh. Cả hai cửa sổ đều có **Trang chủ** và **Đăng nhập**. Khi YouTube xác nhận đã đăng nhập, nút đổi thành **Tài khoản**. Chọn video, bấm **Ẩn** để tiếp tục nghe nền. Bấm dấu **×** trên bộ phát, **■** ở Notch hoặc **Dừng và đóng YouTube** trong menu khay để kết thúc hẳn. Đóng riêng hộp tìm kiếm khi đang phát sẽ giữ bài đang nghe.
6. **Ctrl + Alt + G** mở chế độ nói. Giữ phím đến khi thấy báo thu âm rồi thả để gửi. Gemini cần API key của bạn. Có thể gõ, dán văn bản hoặc chọn vùng dịch trong bảng Gemini.
7. Bật **Đọc hạn mức CLI thủ công** nếu chỉ muốn gọi Claude Code và Antigravity khi bấm **Làm mới**. Claude Code giữ số liệu gần nhất đến khi từng hạn mức đặt lại. Nếu thấy lỗi, mở Claude Code, kiểm tra lệnh `/usage` rồi bấm **Làm mới**. Codex đọc nhật ký cục bộ.

8. Bật **Thú cưng chuyển động** để thú cưng chớp mắt và chạy nhảy. Mở Notch rồi bấm vào thú cưng để cho ăn. Khi thú cưng chạy ngang, ngày tháng tạm ẩn và tự hiện lại sau khoảng hai giây.

## Hồ sơ và quay lại bản cũ

Lần đầu chạy, bản Native sao chép cấu hình, thư viện nhạc và các mục Clipboard đã ghim sang `%LOCALAPPDATA%\ManHinhPhu.Native` khi có sẵn. Khóa Gemini tiếp tục được Windows bảo vệ theo tài khoản hiện tại. Không cần sao chép khóa thủ công trên cùng tài khoản. Phiên YouTube thật dùng lại thư mục đăng nhập WebView2 của ứng dụng cũ.

Muốn quay lại, chọn **Thoát** từ khay rồi chạy bộ cài 1.0.6. Cấu hình mới trong hồ sơ Native không tự đồng bộ về 1.0.6. Nếu chuyển từ thư mục portable sang vị trí khác, kiểm tra lại mục khởi động cùng Windows trong **Tất cả cài đặt**.

## Thành phần và giới hạn

Dashboard, trang chính Notch, cài đặt nhanh, khay hệ thống, Pomodoro, lịch âm, cảm biến Windows, thời tiết, Codex và đường hầm OpenSSH chạy trong Rust, Slint và Win32. Một lớp nhỏ biên dịch từ C++ dùng kiểu dữ liệu của Windows SDK để hỏi WDDM về GPU. Nhiệt độ, quạt và VRAM tùy thuộc trình điều khiển. Tốc độ quạt hiển thị theo RPM. Số liệu tải GPU dùng engine bận nhất nên có thể khác NVML.

Các bảng chuyên dụng dùng lại mã .NET Framework 4.8 của bản 1.0.6 theo yêu cầu, gồm cài đặt nâng cao, hướng dẫn, Gemini, thông báo, Clipboard, Drop, công cụ, điều khiển, trình phát và một số nguồn dữ liệu. Giao diện chính không chạy trình duyệt. WebView2 chỉ được tạo khi cần phát hoặc duyệt YouTube. Không có backend mới. Máy khác cần Windows x64, .NET Framework 4.8, WebView2 Runtime để xem video và OpenSSH Client nếu dùng SSH.

Bật **Tự né tab và nút ứng dụng** trong phần **Kiểu Notch** để bấm xuyên qua vạch mảnh khi có vùng cần thao tác bên dưới. Giữ chuột ở giữa cạnh trên khoảng nửa giây để mở Notch.

Trang chính Notch và bố cục tùy biến được dựng lại. Ảnh bìa, visualizer, hàng đợi cảnh báo, hiệu ứng thú cưng, chọn màn hình và cách tránh tab chưa giống hệt bản cũ. Những hộp chức năng mở lần đầu có thể mất thêm thời gian. Bật thông báo Windows trong Cài đặt và cấp quyền nếu được hỏi. Tin mới hiện 5 giây trên Notch. Rê chuột để giữ tin, bấm thẻ để mở ứng dụng gửi, bấm chuông để xem lại. Với ứng dụng nhắn tin, nút **Trả lời ↗** mở Trung tâm thông báo Windows. Chọn thông báo gốc còn lưu và trả lời nếu ứng dụng có ô nhập. Khi Telegram Desktop hiện cửa sổ thông báo riêng, Notch nhận diện cửa sổ và báo có tin mới. Bấm thẻ để mở Telegram. Chỉ thời điểm hiện thẻ được giữ trong bộ nhớ, tối đa 8 mục đến khi xóa, tắt thông báo hoặc thoát ứng dụng. Chế độ này không đọc nội dung và không có nút trả lời qua Windows. Nên giữ bản cũ để đối chiếu.

Hình dáng và chuyển động Notch tham khảo [PUW Notch](https://github.com/erikpuw/puw_notch/tree/c198827) của erikpuw. Bản Windows dùng bộ đệm softbuffer 0.4.8 có chỉnh sửa để giữ độ trong suốt từng pixel. Giấy phép MIT của cả hai nằm trong thư mục **licenses**.

Thông tin Slint có trong **Khay hệ thống → Giới thiệu Slint**. Thư mục **licenses** chứa giấy phép đi kèm.

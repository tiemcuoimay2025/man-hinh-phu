# Màn hình phụ

[Trang giới thiệu và bản dùng thử](https://tiemcuoimay2025.github.io/man-hinh-phu/) · [Tải bộ cài Windows x64](https://tiemcuoimay2025.github.io/man-hinh-phu/downloads/Man-hinh-phu-Setup.exe?v=1.0.6) · [Các bản phát hành](https://github.com/tiemcuoimay2025/man-hinh-phu/releases)

[Xem Dashboard trên màn hình phụ](https://tiemcuoimay2025.github.io/man-hinh-phu/#dashboard) ở chế độ sáng hoặc tối. Chọn từng khối để xem lịch âm, thời tiết, Pomodoro, hiệu năng máy tính, hạn mức AI, VPS và YouTube. Ảnh giao diện dùng số liệu minh họa.

Trên màn hình chính, bạn có thể dùng Notch để điều khiển nhạc, xem thông báo, dịch văn bản và chia sẻ tệp trong mạng LAN.

![Giao diện trang giới thiệu Màn hình phụ](assets/preview.jpg)

## Điểm mới trong [bản 1.0.6](https://github.com/tiemcuoimay2025/man-hinh-phu/releases/tag/v1.0.6)

- Nhấn **Ctrl + Alt + N** hoặc bấm ảnh, tên video hay kính lúp trên Notch. Bấm một kết quả để vừa xem vừa tìm tiếp. Nhấn **Enter** nếu muốn phát video rồi đóng cửa sổ tìm kiếm.
- Chọn **Xem tại đây** để chuyển video đang phát vào thư viện. Ghim cửa sổ khi làm việc khác. Bấm biểu tượng màn hình hoặc nhấn **Esc** để đưa video về Dashboard hay Notch mà vẫn giữ vị trí phát.
- Bấm **+** để xếp video vào hàng đợi. Chọn **Hàng đợi → Lưu danh sách**, đặt tên rồi mở lại trong **Đã lưu**. Chọn **Phát tất cả** để xem lần lượt hoặc **Thêm tất cả** để nối vào cuối hàng đợi.
- Xem lại video trong **Gần đây**, **Yêu thích** và **Xem nhiều nhất**. Gợi ý dựa trên thư viện lưu trên máy. Lượt phát bắt đầu được tính từ bản 1.0.6.

Một số video chỉ cho xem trên YouTube. Bấm **↗** cạnh trái tim để mở trang YouTube trong ứng dụng.

![Thư viện video YouTube trong Màn hình phụ](assets/video.png)

## Thông báo trên Notch

- Bấm vào thông báo đang hiện trong 5 giây hoặc mở biểu tượng chuông trên Notch rồi bấm vào một thẻ trong danh sách. Notch thu gọn khi mở ứng dụng gửi.
- Chọn **Mở trong Windows** để xem thông báo gốc trong Trung tâm thông báo. Nếu không tìm thấy ứng dụng gửi, Notch cũng sẽ thử mở trung tâm này.
- Với Zalo, bấm thẻ sẽ mở ứng dụng. Để vào đúng cuộc trò chuyện, hãy bấm thông báo gốc nếu thông báo đó vẫn còn và Zalo hỗ trợ mở trực tiếp.

## Tùy chọn chạy nền

- **Hạn mức AI theo yêu cầu.** Vào **Cài đặt → Gemini và AI → Hạn mức AI**, bật **Chỉ chạy CLI khi bấm Làm mới** để ngừng tự khởi chạy Claude Code và Antigravity. Bấm **Làm mới** trên Dashboard hoặc mũi tên tròn trong khối AI trên Notch khi cần.
- **Giảm hoạt động nền.** Ở chế độ tự động, ứng dụng kiểm tra hạn mức khoảng 15 phút một lần, lần lượt cho Antigravity và Claude Code. Ứng dụng hoãn kiểm tra khi Windows bị khóa hoặc sau 5 phút không dùng chuột và bàn phím.
- **Theo dõi máy tính.** Ứng dụng ưu tiên đọc GPU trực tiếp qua thư viện NVML của NVIDIA, giảm số lần mở tiến trình dòng lệnh. Codex dùng lại kết quả khi nhật ký phiên giữ nguyên.
- **YouTube.** Cải thiện đồng bộ trạng thái phát và giải phóng trình duyệt nhúng khi tắt trình phát.

## Dashboard và Notch

- Bật hoặc tắt riêng Dashboard và Notch trong **Cài đặt → Tổng quan → Hiển thị**. Khi tắt cả hai, mở lại Cài đặt từ khay hệ thống.
- Xem hạn mức AI và VPS trên cùng một hàng. Bấm **Mở rộng** bên cạnh ô tìm kiếm YouTube để xem video lớn hơn. Khi chỉ dùng Notch, bạn vẫn có thể tìm và phát nhạc ngay trên đó.
- Bật **Chạy nhảy** và **Nhắc cho ăn** trong **Tổng quan → Thú cưng pixel**. Đến 7h, 12h và 18h theo giờ máy, bấm **Cho ăn** trên trang chủ Notch.

## Điều khiển YouTube từ Notch

Bật **YouTube**, **Tìm nhạc** và **Điều khiển bằng Gemini**. Giữ **Ctrl + Alt + G**, nói “Mở YouTube bài Nơi này có anh” rồi thả phím. Nếu có nhiều bản gần giống nhau, Notch sẽ hiện tối đa ba lựa chọn.

Bạn có thể gõ “Tạm dừng nhạc”, “Âm lượng YouTube 30%” hoặc “Thêm bài này vào yêu thích” trong tab **Hỏi Gemini**. Các lệnh gõ theo mẫu hoạt động khi chưa có khóa API. Giọng nói và yêu cầu tự do cần khóa Gemini của bạn.

## Cài đặt

1. Tải và mở **Man-hinh-phu-Setup.exe** trên Windows 10 phiên bản 2004 trở lên hoặc Windows 11, bản 64-bit.
2. Nếu đang dùng phiên bản cũ, hãy kết thúc các phiên truyền tệp, quay màn hình và chọn **Thoát** từ khay hệ thống trước khi cập nhật.
3. Mở ứng dụng, nhấn **F1** để xem hướng dẫn. **F10** chuyển màn hình và **F11** bật hoặc tắt toàn màn hình.

Phiên bản 1.0.6 có dung lượng 882.921 byte. Mã SHA-256 của bộ cài là `F01012230990B8C479725CAC47D88A36AF408B446B7ACB869AF535E67C7C125C`.

Web Drop và QR Drop dùng HTTP chưa mã hóa, chỉ dùng với dữ liệu không nhạy cảm trên mạng tin cậy. YouTube cần WebView2. Gemini cần khóa API riêng.

Kho này chứa trang giới thiệu và bộ cài Windows. Bản dùng thử trên web dùng nhạc mẫu tạo trong trình duyệt. Phông chữ Be Vietnam Pro được phân phối theo [SIL Open Font License](assets/OFL.txt).

Tác giả ứng dụng **Minh Tâm Đoàn**.

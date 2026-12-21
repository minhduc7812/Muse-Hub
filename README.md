# Muse Hub v15 — thẻ hồ sơ trạm khung trái

- Khung trái thay toàn bộ thành thẻ hồ sơ như ảnh Cậu: avatar tròn lớn, tên trạm, trạng thái **is working/idle**, hàng nút (sảnh chung / làm mới trạng thái / đăng nhập trạm), danh sách **scheduled tasks** của trạm đang chọn.
- Scheduled tasks đọc trường `lich` (hoặc `lịch`/`scheduledTasks`) trong `%LOCALAPPDATA%\MuseHub\data\trang-thai-tram.json`: mảng object `{ "ten": "...", "chiTiet": "in 3 min · Every 5 minutes" }` hoặc mảng chuỗi. Thiếu trường hiện **0 scheduled tasks**. Mẫu kèm gói: `trang-thai-tram.mau.json` (Ember có 2 lịch ví dụ).
- Dưới thẻ: danh sách 9 trạm gọn (Chính/Quan/Beacon/Ember/Milo/Rocky/PA2/TTS/Local) bấm đổi thẻ + mở chat riêng; trạng thái thật 3 đường + nút sửa giữ cuối khung trái.
- Giữ nguyên v14: trạm Chính minhduc7812@gmail.com, sảnh chung thẳng muse.ai không Telegram, Local Hermes 8642, panel phải gọn chỉ dữ liệu thật, cập nhật GitHub.
- is working: trường `trangThai` trong file trạng thái, hoặc có việc đang làm, hoặc trạm đang thức + đã có phiên; còn lại idle.

# Muse Hub — repo phát hành + tự cập nhật

App native Windows quản lý nhiều trạm Muse. Từ v10 app tự kiểm bản mới
GitHub Releases, bấm 1 lần **Cập nhật Muse Hub** là tự tải, kiểm SHA-256,
sao lưu bản cũ `.old`, thay bản mới, khởi động lại. Cậu không tải từng tệp nữa.

## Cậu làm 1 lần duy nhất
1. Đăng nhập GitHub, tạo repo mới tên `muse-hub` (riêng tư hoặc công khai).
2. Đẩy thư mục này lên repo đó (Quản gia làm giúp khi có quyền/đăng nhập).
3. Trong Muse Hub, khung phải mục Cập nhật: điền URL
   `https://github.com/minhduc7812/Muse-Hub/releases/latest/download/latest.json`
   rồi bấm **Lưu URL cập nhật + kiểm bản mới**.
   - Repo riêng tư: app cần token đọc Releases, điền `UpdateToken` trong
     `%LOCALAPPDATA%\MuseHub\data\settings.json` (không gửi token qua chat).
   - Repo công khai: không cần token.

## Phát hành bản mới (Quản gia)
`./phat-hanh.sh 10.1.0` hoặc `.\phat-hanh.ps1 10.1.0` — gắn tag `v10.1.0`,
GitHub Actions trên windows-latest tự test, build WPF win-x64, đóng
exe + zip + latest.json + SHA256, tạo Release. App tại máy Cậu tự thấy bản mới.

## Trạm
9 trạm Chính/Quan/Beacon/Ember/Milo/Rocky/PA2/TTS/Local (v11: bỏ Video,
đổi thành PA2 vì Video nằm trong tài khoản PA2; v14: thêm trạm Chính
mail minhduc7812@gmail.com, sảnh gọi @chinh, sảnh thẳng muse.ai từng
trạm không qua Telegram, trạng thái thật từng đường, bỏ tab lọc thừa,
panel phải ẩn trường chưa có dữ liệu thật). Bản hiện tại 14.0.0.

## Nguồn
`src/MuseHub` (WPF), `src/MuseHub.Core` (logic + Updater), `src/MuseHub.Tests`.

## AI Local
Khung Local nhúng n8n http://127.0.0.1:5678 tại máy, kiểm cổng mở/đóng,
nút mở Hermes qua bot Telegram. Hub chưa gửi lệnh thẳng Hermes khi chưa
có API tại máy. Thanh cập nhật cố định đầu khung phải, luôn thấy.

# Phiếu đo RAM Hub — nhãn mẫu/script/thật

- Nhãn: **SCRIPT** (`do-ram-hub.ps1` kèm gói). Số RAM thật chỉ có khi
  Quản chạy script trên Windows thật với exe đúng SHA; Rocky Linux
  không đo được, **không bịa số RAM**.
- Chốt gom 27/12/2026: tối ưu RAM rồi phát hành **một bản Hub duy
  nhất**, không phát hành 1.1.54 riêng. Nền 1.1.54 thanh trái 12 mục
  + đảo quota; gói cuối một bản, Milo ký lại đúng SHA, Trạm Chính
  nghiệm thu, kiểm Windows thật rồi mới phát hành tự cập nhật.

## Đo trước/sau trên Windows (cùng máy, cùng SHA ghi kèm)

| Mốc | Cách đo | Trước (MB) | Sau (MB) |
|---|---|---|---|
| Mở lạnh | Mở Hub, chờ 60 giây, `.\do-ram-hub.ps1 -Moc mo-lanh -ShaExe <sha>` | chưa đo | chưa đo |
| Mở Sổ/chat | Mở trang Sổ (WebView2) + Chat trạm, chờ 60 giây, `-Moc mo-so-chat` | chưa đo | chưa đo |
| Thu khay 5 phút | Bấm «Thu xuống khay», chờ 5 phút, `-Moc thu-khay-5-phut -ChoGiay 300` | chưa đo | chưa đo |

- Mỗi mốc ghi: giờ đo, pid, WorkingSet MB, Private MB, SHA exe,
  số tiến trình Hub (mong đợi **1** — một bản chạy duy nhất; mở Hub
  lần hai phải kích hoạt bản đầu, không sinh tiến trình mới).
- Kết quả script ghi vào `phieu-do-ram.json` cạnh script; đính kèm
  file đó vào biên nhận build/Milo ký.
- Tiêu chí đạt do Quản/Milo/Trạm Chính chốt trên số thật; phiếu này
  không tự đặt ngưỡng.

Đo RAM cây tiến trình (Hub + WebView2 con/cháu), chưa đo ghi chưa đo.

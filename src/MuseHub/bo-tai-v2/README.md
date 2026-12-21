# Bộ tải truyện V2 — hợp nhất TLS + Ember/Beacon (20/12/2026)

Cậu phán hợp nhất thành bộ tải V2. Lõi cổng chuẩn: `cao-sach-nha.py` của Ember/Beacon.
Module nghề thực chiến: 26 file công cụ TLS đã nạp Vault `wiki/concepts/cong-cu-tai-truyen-tls/`,
bản chạy thật tại trạm TLS `~/workspace/tls/cong-cu/` và thư mục từng bộ.

## Phân vai
- Ember: ghế tải chính, nạp V2 trước, biên nhận SHA-256 từng module.
- Beacon: ghế dự phòng trượt chuông 15/30/45, nạp cùng một bản V2, không rẽ nhánh.
- TLS: cấp module gốc + mã băm, không giữ bản riêng lệch lõi.
- Milo: chấm độc lập hai vòng.

## Cổng cứng giữ nguyên từ lõi Ember/Beacon
- Chỉ tải bộ Cậu/Quản gia giao đích danh. Neo cứng tên Việt–Trung/tác giả/số chương/ISBN/book_id,
  đối chiếu >=2 nguồn hợp pháp độc lập; khớp cứng mới tải, lệch/thiếu -> HOI-PHAN.
- Resume checkpoint, tuần tự 1 tiến trình, cổng RAM/MemAvailable theo phán hiện hành, thử lại tối đa 2.
- Kiểm đếm chương + SHA-256 + MANIFEST; chương thiếu/rỗng ghi rõ.
- Fanqie ghim version/mã băm trong `fanqie-pin.json`, chỉ nội bộ, không tài khoản chính vào app lạ.
- Proxy Fanqie content: khớp cứng book_id/item_id mới gọi, nhịp vừa phải, biên nhận mã băm.

## Module TLS nạp vào V2 (xem modules.json)
- Lõi kiểm/sổ nguồn: quet-goi-tai.py, so-nguon-truyen.tsv, cap-nhat-so-nguon.py,
  quet-nonbl-lop1.py, kiem-goi-drive.py, kiem-claim.py, so-tin-tiep.py.
- Tải/xử lý: crawl-xmotan.py, tai-haitang.py, tai-qbxsw.py, va-phan-trang.py,
  tach-chuong.py, doc-trang-cong-khai.py, trich-khung.py, plugin tải v0.1.
- Script riêng 10 bộ: giữ làm module theo bộ, chỉ chạy khi neo cứng khớp bộ đó.

## Hợp đồng module
Mỗi module TLS khi nạp phải khai trong modules.json: tên file, vai trò, SHA-256 tại nguồn,
lệnh chạy, đầu vào/đầu ra, cổng kiểm sau chạy. Module chưa có SHA-256 tại nguồn ghi
`cho-cap-hash`, chưa gọi là đã nạp. Sửa module phải báo Bus kèm SHA mới.

## Kiểm
```
python3 test-cao-sach-nha.py
python3 test-v2.py
```

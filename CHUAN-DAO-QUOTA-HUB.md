# Chuẩn đảo quota Muse Hub — chưng cất cơ chế Smooth, 27/12/2026

Phán Cậu 18:52 27/12/2026 chọn A. Không cài Smooth (chỉ Windows 11 x64,
exe chưa ký, bản 0.6 sớm), không chép code GPL-3.0 vào Hub. Chỉ lấy cơ
chế: đảo hạn mức vòng tròn rỗng dần + bấm mở chi tiết + số đọc từ file
JSON tự cấp đọc lại định kỳ; tiến trình gác khôi phục khi bản mới sập.

## 1. Schema quota-hub.json (quota-hub/1)

File tại `data/quota-hub.json` cạnh Hub, sinh bằng `tao-quota-json.py`
từ phiếu quota trạm. Hub đọc lại mỗi lượt làm mới trạm (ReloadStationStatus),
gộp vào quota sẵn có `data/quota-tram.json`; file thiếu/hỏng giữ số cũ.

```json
{"schema": "quota-hub/1", "accounts": [
  {"name": "Beacon", "source": "nguồn số, bắt buộc",
   "measured_at": "2026-12-27T11:23:39+07:00",
   "windows": [
     {"pool": "tuan", "label": "Miễn phí tuần", "used": 100,
      "resets_at": "2026-12-30T14:40:00+07:00", "minutes": 10080},
     {"pool": "bo_sung", "label": "Token bổ sung", "used": 22,
      "con_lai": "1,5B"}]}]}
```

- `used` không kèm `of` là phần trăm đã dùng 0–100; có `of` thì phần
  trăm = used/of. Ngoài khoảng = phiếu sai, script FAIL, không ghi đè.
- `resets_at` ISO 8601 kèm múi giờ; `minutes` độ dài cửa sổ hạn mức.
- Mỗi trạm bắt buộc `source` + `measured_at`; thiếu là phiếu sai.
  Trạm chưa đo bể nào không ghi vào file — không mục rỗng.
- Phiếu vào của script dùng tên trường nhà: `tram[].ten/nguon/do_luc/
  tuan/bo_sung`. Ghi nguyên tử: file tạm rồi thay, sai không đụng file cũ.

## 2. Hiển thị đảo quota trong cột chi tiết trạm

- Hai vòng tròn cạnh nhau: bể miễn phí tuần, bể bổ sung. Cung màu là
  phần **còn lại**, rỗng dần khi tiêu; bắt đầu từ đỉnh vòng, chiều kim đồng hồ.
- Dải màu nhà theo phần **đã dùng**: dưới 70 xanh, 70–85 vàng,
  85–95 cam, từ 95 đỏ. Chưa đo: vòng xám rỗng + chữ "chưa kiểm" kèm
  giờ đo gần nhất, không để mục trống, không bịa số.
- Cạnh vòng là nhãn một dòng: đã dùng bao nhiêu %, bể bổ sung, giờ đo.
- Bấm "Chi tiết hạn mức" mở: nhãn tuần, chi tiết đã dùng, reset,
  bổ sung còn lại, giờ đo — đúng số candidate 1.1.54 đã có, không đẻ số mới.
- Giữ nguyên cấu trúc tổng thể Hub và candidate 1.1.54: chỉ thêm đảo
  vào thẻ chi tiết trạm cột phải, bảng trạm 4 cột không đổi.

## 3. Tiến trình gác khôi phục cập nhật Hub

Hiện có (kiểm tại nguồn 1.1.53): tải streaming kiểm SHA-256, sao lưu
exe cũ thành `.old`, script thay exe thử tối đa 60 lần, cầu chì lượt
tự động chống vòng lặp. Còn thiếu so cơ chế gác của Smooth:

1. Trước khi thay bản: ghi trạng thái `data/cap-nhat-trang-thai.json`
   {version_cu, version_moi, sha_cu, sha_moi, luc_bat_dau, buoc}.
2. Sau khi mở bản mới: bản mới tự ghi cờ sống `data/hub-song.json`
   {version, luc} trong 60 giây đầu khi giao diện lên xong.
3. Tiến trình gác nhỏ (script thay exe mở rộng vai): chờ cờ sống tối đa
   90 giây; bản mới sập/không ghi cờ thì trả `.old` về exe chính, mở lại
   bản cũ, ghi log + cắm cờ báo Quản gia, không thử lại bản hỏng đó nữa
   (cầu chì lượt đã có giữ nguyên).
4. Lệnh khôi phục một chạm: `MuseHub.exe --restore` trả `.old` về và mở
   lại, dùng khi gác cũng hỏng. Chưa có trong 1.1.53 — mục build kế tiếp,
   ghi ở đây làm chuẩn, chưa gọi là đã nhúng.
5. Không đụng dữ liệu/Sổ/hồ sơ khi khôi phục; chỉ thay exe.

## 4. Cổng trước phát hành

Milo ký QA gói này + candidate 1.1.54, Trạm Chính nghiệm thu/thủ thư,
build exe Windows thật đúng SHA, kiểm đảo quota trên máy thật với
quota-hub.json số thật, thử sập bản mới để gác trả bản cũ. Chưa đủ
không phát hành/deploy.

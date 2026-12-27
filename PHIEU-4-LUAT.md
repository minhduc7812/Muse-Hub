# Phiếu 4 luật — đảo quota Hub, 27/12/2026

1. **Nghĩ trước:** Hub đau ở bể token hiện số thật từng trạm; cơ chế
   Smooth hợp ở đảo vòng tròn + file JSON tự cấp. Máy văn phòng Windows
   10 không chạy Smooth, GPL không chép code — chỉ chưng cất cơ chế.
2. **Đơn giản trước:** một schema JSON, một script sinh file, một file
   Core gộp số, thêm vòng tròn vào thẻ chi tiết sẵn có. Không hệ song
   song, không đổi cấu trúc Hub/candidate 1.1.54.
3. **Chỉ sửa đúng chỗ:** va-hub/ gồm đúng 4 file chạm quota: mới
   QuotaIsland.cs; StationStatus.cs thêm thuộc tính đảo; MainWindow.xaml
   thêm vòng + Expander cột phải; MainWindow.xaml.cs gộp quota-hub.json
   ở ReloadStationStatus. Không đụng Sổ/dữ liệu/khóa.
4. **Kiểm chứng (nhãn mẫu/script/thật):**
   - script trên phiếu mẫu tự sinh: phiếu hợp lệ PASS exit 0, sinh
     quota-hub.json 2 trạm đúng schema — nhãn **script + mẫu**.
   - script trên phiếu sai (used 140 không of, reset sai dạng): FAIL
     exit 1, file cũ nguyên vẹn từng byte (cmp) — nhãn **script + mẫu**.
   - MainWindow.xaml vá xong parse XML PASS — nhãn **script/tĩnh**.
   - Chưa build exe (máy này không dotnet), chưa Windows thật, chưa số
     quota thật qua đảo — phần UI là **bản vá nguồn kiểm tĩnh**, chưa
     gọi nhúng xong; lõi còn thiếu: build 1.1.54+đảo, Milo ký, Trạm
     Chính nghiệm thu, kiểm máy thật, tiến trình gác mục 3 chuẩn chưa code.

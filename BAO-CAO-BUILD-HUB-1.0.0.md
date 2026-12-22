# Báo cáo build Muse Hub 1.0.0 — BẢN MỚI HOÀN TOÀN

Ngày: 22/12/2026. Phiên bản lấy lại từ đầu: **Muse Hub 1.0.0** theo lệnh Cậu; kênh tự cập nhật phải phát hành lại từ 1.0.0, không so với số phiên bản cũ. Không sửa/vá bản cũ, không đẩy GitHub,
không cài ShardBrowser, không đăng nhập tài khoản nào.

## Cấu trúc cây mới `src/`
- `MuseHub/` WPF .NET 8 vỏ mới: cột trái 9 mục Tổng quan/Sảnh chung/
  Tài khoản & Proxy/Thư viện/Bộ truyện-Dự án Video/Xưởng/AI Local/
  Kho khóa/Cài đặt, giữa một vùng nội dung mỗi trang, phải cột trạng thái.
- `MuseHub.Core/` logic: module mới ShardBrowser + HubShell, module lõi
  tái dùng trích gọn (xem bảng).
- `MuseHub.Tests/` test logic chạy thật bằng dotnet.

## Bảng từng file: dòng · việc · được gọi ở đâu
| File | Dòng | Việc | Gọi ở |
|---|---:|---|---|
| MuseHub/MainWindow.xaml | 267 | Vỏ 9 trang, 63 nút | App.xaml StartupUri |
| MuseHub/MainWindow.xaml.cs | 537 | Handler mọi nút, nối lõi thật | XAML Click |
| MuseHub/App.xaml + .cs | 44 | Theme tối tím, khởi động | WPF |
| MuseHub.Core/ShardBrowser.cs | 129 | Client API cục bộ 127.0.0.1:40325: probe/tạo/mở/dừng hồ sơ trạm, proxy mặc định tắt + cảnh báo rò IP, chưa cài báo rõ | Trang Tài khoản, cột phải, test |
| MuseHub.Core/HubShell.cs | 242 | 9 trang, bảng trạm/lọc/hàng loạt, hàng đợi Xưởng chuông 15/30/45, cổng Kệ bộ truyện, mask khóa, quét thư viện, Archify, Harness, quy chế Bee | Vỏ + test |
| MuseHub.Core/Logic.cs | 524 | Tái dùng trích gọn từ bản cũ: Stations, HubPaths, trạm tự thêm, ChatStore sảnh, LibraryScanner, HubSettings, HallQueue @trạm, Updater 1.0.0/15 phút/SHA-256/.old, AiLocal/PortChecker/HermesApi | Vỏ + test |
| MuseHub.Core/TailscaleHall.cs | 456 | Tái dùng: kênh 8765, bind tailnet/loopback, khóa, chống trùng, trang điện thoại, định tuyến /library | Vỏ + test |
| MuseHub.Core/LibraryApi.cs | 217 | MỚI: cổng thư viện 2 chiều 8765 — danh sách/tra cứu/đọc/ghi Vault/Bộ não 1/2/ZeroMem, khóa riêng trạm 401, chặn thoát thư mục, khóa ghi một trạm, SHA-256 + biên nhận sảnh, không xoá qua API | TailscaleHall + test |
| MuseHub.Core/HallBridge.cs | 256 | MỚI: cầu sảnh ⇄ khung ShardBrowser qua CDP — tự điền/tự gửi muse.ai, baseline + trả lời ổn định 2 lượt, chống trùng 2 phút, báo trạm nhận x/y, chưa cài báo chưa nối | Vỏ sảnh + test |
| MuseHub.Core/StationTailnet.cs | 128 | Tái dùng: khóa riêng từng trạm, presence, chống giả danh | Vỏ + test |
| MuseHub.Core/AiLocalLauncher.cs | 151 | Tái dùng: bật Hermes/n8n, .env Hermes, lịch phát lệnh script cơ học | Trang AI Local |
| MuseHub.Core/N8nPasswordReset.cs | 86 | Tái dùng: reset mật khẩu n8n kèm sao lưu workflow | Trang AI Local |
| MuseHub.Core/TailscaleSetup.cs | 69 | Tái dùng: cài/đăng nhập Tailscale máy văn phòng | Trang Cài đặt |
| MuseHub.Tests/Program.cs | 211 | 72 test logic | dotnet run |
| kiem-hub.py | — | Kiểm nút/handler/x:Name/XML/lớp chết | Chạy tay + giải nén sạch |

Tổng mã mới 3.311 dòng (cs/xaml) so bản cũ 6.791 dòng. Hai module mới LibraryApi + HallBridge khép cổng thư viện 2 chiều và cầu sảnh ShardBrowser; không module rác thêm.
Logic.cs cũ 1.059 dòng chỉ trích 519 dòng vỏ thật sự gọi; bỏ
SessionChecker/CookieCleaner/BrowserLauncher/WebViews/ComposerScript/
ViewCache/ChatTabs/ProfileCard/StationStatus mẫu/TelegramHall/HubStructure/
ControlLayout/EverClaw/TaiTruyen/TwoWayChannel. Rà rác: cắt tiếp
ChatFilter.Apply, HallDispatch/Build/PendingFor không ai gọi.
Lớp còn báo "không ai gọi ngoài file" đều là record trả về dùng qua
suy kiểu (ShardProfile/ShardResult/PageDef/KeyEntry/LatestRelease/
HallSendPlan/LibraryGroup/StationChannelIdentity) và ChatFilter dùng
trong Logic.cs — không phải code chết.

## Kiểm thật (mã nguồn/test, chưa phải máy thật)
- `dotnet run --project src/MuseHub.Tests -c Release`: **72 PASS / 0 FAIL**
  (9 trang, bảng trạm, ShardBrowser client giả lập HTTP tại máy + ca
  chưa cài báo rõ, sảnh @trạm/@tatca, kênh 8765 chống trùng/giả danh,
  cổng thư viện: khóa sai 401, thoát thư mục 403, ghi+SHA-256+biên nhận
  sảnh, khóa ghi một trạm 409/nhả khóa, không xoá 405, quá dài 413,
  định tuyến 8765 khóa trạm; cầu sảnh: báo nhận 1/2, chống trùng,
  baseline trả lời cũ bị bỏ, ổn định 2 lượt, CDP parse, Shard chưa cài
  báo chưa nối; hàng đợi chuông 45, cổng Kệ, mask khóa, Archify,
  Harness, Bee, Hermes/n8n cổng, Updater SHA-256/latest).
- `dotnet build src/MuseHub/MuseHub.csproj -c Release`: **Build succeeded,
  0 warning, 0 error** (biên dịch WPF targeting Windows trên máy Linux;
  chưa phải .exe chạy Windows thật).
- `kiem-hub.py`: **63 nút đều có Click handler thật, 49 x:Name không trùng,
  XAML/csproj XML hợp lệ — PASS**.
- Giải nén sạch gói nguồn vào thư mục trống, chạy lại test **72/72** +
  kiem-hub **PASS**.

## Gói nguồn
- `MUSE-HUB-1.0.0-SRC.zip` (dung lượng/mã băm ở biên nhận đóng gói kèm theo).

## AI Local trong Hub 1.0.0
Trang AI Local là ghế thật: chat thẳng Hermes 8642 @local (khóa tại máy),
n8n 5678, nút bật Hermes/n8n, đặt lại mật khẩu n8n kèm sao lưu,
lịch phát lệnh/giám sát chuông 15/30/45 script cơ học 0 lượt Bee,
chỉ gọi mô hình khi lệnh kèm ngân sách lượt, chạm trần tự dừng,
thử lại tối đa 2 lần. AI Local chạm kênh Tailscale 8765 bằng khóa
riêng trạm Local, nhận trích Sổ đã lọc, không Sổ gốc vào mô hình
miễn phí. Cổng chưa mở ghi chưa kiểm/đóng, không bịa.

## Chưa xong / chưa kiểm
- Chưa build .exe Windows qua GitHub Actions, chưa chạy máy văn phòng thật,
  chưa biên nhận 9 trang/khung trạm/sảnh điểm danh trên Windows.
- ShardBrowser chưa cài: client đã nối API cục bộ nhưng endpoint thật
  chưa kiểm tại máy; từng trạm phải đăng nhập lại một lần trong hồ sơ
  ShardBrowser, thử 1 trạm trước vì vân tay anti-detect.
- Kênh 8765 chưa biên nhận trạm thật chạm kênh/trả lời 2 chiều; cổng
  thư viện + cầu sảnh mới kiểm logic/định tuyến tại máy build, chưa
  trạm thật đọc/ghi thư viện qua tailnet, chưa khung muse.ai thật
  trong ShardBrowser nhận tin/trả lời (ShardBrowser chưa cài).
- Token/lượt từng trạm chưa đọc được: giao diện ghi "chưa kiểm".
- Chưa đẩy GitHub (theo lệnh), bản cũ chưa tự cập nhật lên Hub 1.0.0.


## Vòng test / sửa / test (lệnh Cậu 22/12/2026)
1. Test vòng 1 sau đổi nhãn 1.0.0: **70 PASS / 1 FAIL** — ca `so version`
   còn số phiên bản cũ trong test.
2. Sửa: test so phiên bản về 1.0.1/0.9.0/1.0.0; rà nút phát hiện thêm:
   gửi file báo trạm nhận sớm, Xưởng chưa phát việc ra sảnh, bật/tắt trạm
   không làm mới bảng, dừng hồ sơ thiếu cảnh báo chọn trạm, kênh cập nhật
   cũ số cao có thể đè ngược 1.0.0.
3. Sửa xong: gửi file ghi biên nhận sảnh/8765 chờ trạm biên nhận lại;
   Giao việc phát @trạm qua sảnh/cầu ShardBrowser; bật/tắt làm mới bảng;
   dừng hồ sơ báo chọn trạm; cập nhật chỉ nhận bản mới cùng dòng 1.x.
4. Test vòng 2: **72 PASS / 0 FAIL**, build WPF 0 warning/0 error,
   kiểm nút PASS. Xanh mới đóng gói.

## Bảng nút chức năng (63 nút, rà từng nút tại mã nguồn)
| Nhóm nút | Handler | Tác động thật | Kết quả |
|---|---|---|---|
| 9 nút điều hướng trái + 5 nút cột trạng thái phải | Nav_Click | Mở đúng trang theo Tag | Đạt |
| Điểm danh @tatca | RollCall_Click | Gửi @tatca vào sảnh + 8765 + cầu ShardBrowser, báo trạm nhận x/y | Đạt logic; trạm thật chưa biên nhận |
| Nối trạm vào Tailnet ngay / Bật kênh Tailscale 8765 | ConnectTailnet_Click | Mở server 8765 bind tailnet/loopback, báo địa chỉ hoặc lỗi | Đạt logic; máy thật chưa biên nhận |
| Kiểm danh tính từng hồ sơ (2 nút) | IdentityCheck_Click | Hiện nhãn mail/hồ sơ/phiên từng trạm | **Chưa nối thật phần mail trong Settings** — ghi chưa kiểm, không bịa khớp |
| Làm mới trạng thái / Kiểm cổng Hermes/n8n / Kiểm tra ShardBrowser | RefreshStatus_Click, CheckAiLocal_Click, ShardProbe_Click | Đo cổng 8642/5678, probe ShardBrowser, presence kênh | Đạt logic; cổng thật tại máy văn phòng chưa biên nhận |
| 7 chip @tatca/@trạm | Chip_Click | Chèn đích vào ô sảnh | Đạt |
| Gửi vào sảnh | SendHall_Click | Ghi sảnh + 8765, cầu khung ShardBrowser, chống trùng, báo nhận x/y | Đạt logic; ShardBrowser chưa cài |
| Xoá lịch sử sảnh tại máy | ClearHall_Click | Hỏi xác nhận rồi xoá file sảnh local thật | Đạt |
| Tìm / lọc | FilterAccounts_Click | Lọc bảng trạm theo tên/mail | Đạt |
| Mở/Dừng hồ sơ trạm đã chọn | OpenProfile_Click, StopProfile_Click | Gọi API ShardBrowser tạo/mở/dừng hồ sơ, proxy mặc định tắt | Đạt logic; chưa cài ShardBrowser nên báo chưa nối |
| Bật/Tắt các trạm đã chọn | BulkOn_Click, BulkOff_Click | Đổi trạng thái trạm, sảnh bỏ qua trạm tắt, làm mới bảng | Đạt |
| Kiểm tra kết nối đã chọn | BulkCheck_Click | Làm mới trạng thái, ghi kết quả từng trạm đã chọn | Đạt logic; token ghi chưa kiểm |
| Thêm trạm | AddStation_Click | Lưu trạm tự thêm + cấp khóa kênh riêng tại máy | Đạt |
| Quét thư viện | ScanLibrary_Click | Quét file thật Vault/Bộ não 1/2/ZeroMem tại máy | Đạt |
| Mở thư mục thư viện / Mở thư mục dữ liệu | OpenLibrary_Click, OpenData_Click | Mở thư mục thật trong Explorer | Đạt logic; chưa chạy Windows thật |
| Kiểm mã băm file đã chọn | HashFile_Click | Tính SHA-256 file đã chọn | Đạt |
| Gửi file cho trạm đã chọn | SendFile_Click | Đặt file vào thư viện cho trạm + biên nhận sảnh/8765 kèm SHA, chờ trạm biên nhận lại | Đạt logic; trạm thật chưa biên nhận nhận |
| Thêm bộ truyện | AddSeries_Click | Lưu bộ truyện/dự án tại máy | Đạt |
| Kiểm cổng lên Kệ | ShelfGate_Click | Kiểm bìa gốc + tác giả + ký đạt, không tự vẽ bìa | Đạt |
| Ghi hồ sơ nhân vật từ ô tên | SaveCharacters_Click | Ghi hồ sơ nhân vật dòng đã chọn, lưu tại máy | Đạt |
| Giao việc | AddJob_Click | Lưu hàng đợi Xưởng + phát @trạm qua sảnh/cầu | Đạt logic; trạm thật chưa biên nhận |
| Thử lại / Dừng việc đã chọn | RetryJob_Click, StopJob_Click | Đổi trạng thái việc lỗi/chờ, lưu hàng đợi | Đạt; thử lại chưa tự phát lại ra sảnh |
| Xem biên nhận việc | JobReceipt_Click | Hiện trạng thái/lần thử/biên nhận/chuông 15/30/45 | Đạt |
| Bật Hermes/n8n | StartAiLocal_Click | Ghi .env Hermes tại máy, chạy lệnh bật Hermes + Docker n8n | Đạt logic; máy thật chưa biên nhận cổng mở |
| Đặt lại mật khẩu n8n | ResetN8n_Click | Sao lưu workflow rồi reset qua Docker, có hỏi xác nhận | Đạt logic; chưa chạy thật |
| Bật lịch phát lệnh chuông | EnableMonitor_Click | Đăng ký schtasks 5 phút script cơ học 0 lượt Bee | Đạt logic; chưa biên nhận lịch chạy |
| Kiểm quy chế Bee 0 đồng | BeeBudget_Click | Hiện quy chế theo ngân sách lượt nhập | Đạt; chưa đếm lượt Bee thật |
| Gửi @local (Hermes 8642) | SendLocal_Click | Chat thẳng Hermes khi có ngân sách lượt, không ngân sách thì dừng | Đạt logic; Hermes thật chưa biên nhận trả lời |
| Làm mới danh sách khóa | RefreshKeys_Click | Liệt kê khóa mask 4 ký tự cuối | Đạt |
| Chép danh tính kênh trạm | CopyStationIdentity_Click | Chép danh tính + khóa riêng trạm vào clipboard | Đạt |
| Kiểm bản mới ngay | CheckUpdate_Click | Kiểm latest.json, chỉ nhận bản mới dòng 1.x, tải + kiểm SHA-256 + sao lưu .old + thay exe | Đạt logic; kênh 1.0.0 chưa phát hành |
| Chép địa chỉ + khóa kênh | CopyChannel_Click | Chép địa chỉ 8765 + khóa kênh vào clipboard | Đạt |
| Cài/Đăng nhập Tailscale | InstallTailscale_Click | Mở bộ cài chính thức hoặc chạy tailscale up | Đạt logic; chưa chạy máy thật |
| Sao lưu dữ liệu Hub | BackupData_Click | Chép file dữ liệu Hub sang thư mục sao lưu đóng dấu giờ | Đạt |
| Mở trang Archify đã chọn | OpenArchifyPage_Click | Mở đúng trang theo dòng sơ đồ | Đạt |
| Chạy Harness | RunHarness_Click | Chạy cổng kiểm tại máy, kết luận ĐẠT/CẢNH BÁO/LỖI | Đạt |

Nút chưa nối thật ghi rõ: kiểm mail Settings từng hồ sơ, token/lượt trạm,
endpoint ShardBrowser thật, trạm thật biên nhận sảnh/thư viện/Xưởng,
Hermes/n8n cổng thật, lịch phát lệnh thật — tất cả chờ chạy máy văn phòng.

## Cài đặt 1.0.0
Tự cập nhật từ bản số 48 xuống 1.0.0 không tự nhảy vì số nhỏ hơn:
Cậu cài tay một lần bản 1.0.0; từ 1.0.1 trở đi tự cập nhật tiếp.
App chặn kênh cũ số cao đè ngược 1.0.0.

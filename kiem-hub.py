#!/usr/bin/env python3
"""Kiểm cấu trúc Hub 1.0.0: nút có handler, x:Name không trùng, XML hợp lệ, lớp chết."""
import pathlib, re, sys, xml.etree.ElementTree as ET
root = pathlib.Path(__file__).parent / "src"
xaml = (root/"MuseHub/MainWindow.xaml").read_text()
code = (root/"MuseHub/MainWindow.xaml.cs").read_text()
fails=[]
buttons = re.findall(r"<Button\b[^>]*>", xaml)
for b in buttons:
    m = re.search(r'Click="(\w+)"', b)
    if not m: fails.append(f"nút không Click: {b[:80]}")
    elif f"void {m.group(1)}(" not in code: fails.append(f"handler thiếu: {m.group(1)}")
names = re.findall(r'x:Name="(\w+)"', xaml)
dups = {n for n in names if names.count(n)>1}
if dups: fails.append(f"x:Name trùng: {dups}")
for f in list(root.rglob("*.xaml"))+list(root.rglob("*.csproj")):
    try: ET.parse(f)
    except Exception as e: fails.append(f"XML hỏng {f.name}: {e}")
# lớp public trong Core phải được gọi ngoài file định nghĩa (vỏ/test/module khác)
allcs = {p: p.read_text() for p in root.rglob("*.cs")}
dead=[]
for p, s in allcs.items():
    if "MuseHub.Core" not in str(p): continue
    for cls in re.findall(r"public (?:static |sealed )?(?:class|record) (\w+)", s):
        used = any(cls in t for q,t in allcs.items() if q != p)
        if not used: dead.append(f"{cls} ({p.name})")

# Sổ nhúng thật trong Hub: cấm đường mở web App Script/trình duyệt ngoài,
# bắt buộc chặn cửa sổ mới + điều hướng http(s) trong WebView2 Sổ.
all_src = xaml + code + "".join(
    p.read_text() for p in root.rglob("*.cs") if "obj" not in p.parts)
if "script.google.com" in all_src: fails.append("Sổ còn đường mở web App Script ngoài")
if "OpenSo_Click" in all_src: fails.append("còn nút/handler mở Sổ web ngoài")
if "ImportSoPkg" in all_src or "Nạp gói dữ liệu Sổ" in all_src: fails.append("còn nạp gói Sổ rời")
for needle in ("NewWindowRequested", "NavigationStarting", "NavigateToString",
               'Content="▤  Sổ" Tag="so-da-loc"', "SyncBundledData", "SoSupervisor", "/so-giam-sat",
               "so-pkg-offline.json", "HubModules", "HubProfiles", "Track(",
               "NotifyWindows", "ShowBalloonTip", "ReportKey", "unchanged"):
    if needle not in all_src: fails.append(f"Sổ nhúng thiếu {needle}")

# 1.1.30: version dong bo moi noi (lech CurrentVersion lam updater tu tai/
# thay exe/khoi dong lai vong lap, trong nhu sap app); chuong 15/30/45
# phai chay thang schtasks.exe co boc loi, khong qua cmd, khong bao khong.
import re as _re
_versions = set()
for _f in ("MuseHub/MuseHub.csproj", "MuseHub.Core/MuseHub.Core.csproj"):
    _m = _re.search(r"<Version>([^<]+)</Version>", (root/_f).read_text())
    if _m: _versions.add(_m.group(1))
_m = _re.search(r'CurrentVersion = "([^"]+)"', (root/"MuseHub.Core/Logic.cs").read_text())
if _m: _versions.add(_m.group(1))
if len(_versions) != 1: fails.append(f"version Hub lech nhau: {_versions}")
elif next(iter(_versions)) not in xaml: fails.append("nhan version giao dien lech ban")
for _old in ("1.1.27", "1.1.28", "1.1.29", "1.1.30", "1.1.31", "1.1.32", "1.1.33", "1.1.34", "1.1.39", "1.1.41"):
    if _old in xaml: fails.append(f"giao dien con nhan version cu {_old}")
for needle in ("MonitorTaskArgs", "DescribeMonitorResult", "schtasks.exe",
               "_monitorBusy", "Hub vẫn chạy, không thoát"):
    if needle not in all_src: fails.append(f"chuong 15/30/45 thieu {needle}")
if "RunCmd($\"schtasks" in all_src: fails.append("chuong con chay schtasks qua cmd")

# 1.1.31 workflow ben (chung cat Sim): run/checkpoint/chong trung/human
# block/trace/im lang + sanh luu ben; cam bo co che khi sua ban sau.
for needle in ("DurableRunStore", "RunIdFor", "SilenceAlerts", "cho-duyet",
               "workflow-ben.json", "sanh-tailnet.json", '"/runs"',
               "alreadyDone", "hub:runs"):
    if needle not in all_src: fails.append(f"workflow ben thieu {needle}")

# 1.1.32: So treo "Dang mo cuon so" vi shim gui chuoi JSON con vo chi
# doc object + nuot loi im lang. Bat buoc doc ca hai dang phong bi,
# shim gui object, co timeout chong treo, loi phai bao ro.
for needle in ("TryParseWebMessage", "TryGetWebMessageAsString",
               "Hub không trả lời dữ liệu Sổ sau 30 giây"):
    if needle not in all_src: fails.append(f"cau noi So thieu {needle}")
if "postMessage(JSON.stringify" in (root/"MuseHub.Core/SoLiveBridge.cs").read_text():
    fails.append("shim So con gui chuoi JSON (treo Dang mo cuon so)")

# 1.1.33: o tim kiem So "chua hoat dong" — khoi phieu khong nap
# truoc, go moi xin khoi, khoi ve render lai mat focus + xoa dong
# ket qua. Shim phai nap truoc 4 khoi + giu focus o dang go.
for needle in ("startPreload", "['lp','ccht','vnvc','phieu']",
               "blockCache", "MutationObserver", "focusCap"):
    if needle not in all_src: fails.append(f"shim tim kiem So thieu {needle}")
# 1.1.34: 3 diem repo (radar/ho quyet dinh, API viec quyen muc,
# quota/reset + chuyen viec) — cam bo co che khi sua ban sau.
for needle in ("RadarQuota", "DecisionBox", "JobApiPolicy", "QuotaStore",
               '"/jobs"', '"/jobs/transfer"', '"/radar"', '"/quota/report"',
               "hub:radar", "radar-quyet-dinh", "quota-tram.json",
               "TransferAtCap_Click", "chưa đo"):
    if needle not in all_src: fails.append(f"radar/quota/jobs thieu {needle}")
# 1.1.35: menu 5 nhom theo viec + o tim muc + muc dang mo noi ro.
for needle in ("HubNav", "NavGroupHeader", "NavSearch", "MarkActiveNav",
               "KHÔNG GIAN LÀM VIỆC", "QUẢN LÝ", "CÀI ĐẶT", "Ctrl+K"):
    if needle not in all_src: fails.append(f"menu nhom thieu {needle}")
# 1.1.35 sua nut duyet: hop quyet dinh phai co nut Duyet/Tu choi bam
# that (1.1.34 chi mo trang/chat, Cậu khong bam duyet duoc) + chon san
# viec cho dau tien + handler quyet dung 3 nguon viec.
for needle in ("ApproveDecision_Click", "RejectDecision_Click",
               "DecideDecision", "DecisionNote", "SelectedIndex = 0",
               "_runStore.DecideApproval", "DUYET-LUOT-BEN"):
    if needle not in all_src: fails.append(f"nut duyet hop quyet dinh thieu {needle}")
# 1.1.36: tieu de nhom menu la nut so/thu gon tab nho, nho ben
# settings, tim kiem tam so nhom thu, nut thu/so tat ca.
for needle in ("NavGroup_Click", "NavCollapseAll_Click", "ApplyNavState",
               "ToggleCollapsed", "CollapsedNavGroups",                "nav-group:cai-dat", "nav-group:khong-gian", "Thu gọn tất cả nhóm", "▸", "▾"):
    if needle not in all_src: fails.append(f"menu so/thu gon thieu {needle}")
# 1.1.37 gom loi y Rustrak: fingerprint + loc bi mat + tai phat +
# suc khoe ban + API /errors + nut dong loi, khong gui loi ra ngoai.
for needle in ("ErrorStore", "Fingerprint", "Scrub",
               '"/errors/report"', '"/errors/resolve"', "ReleaseHealth",
               "ResolveError_Click", "loi-hub.json", "TÁI PHÁT"):
    if needle not in all_src: fails.append(f"gom loi Rustrak thieu {needle}")
# 1.1.40 duyet lenh AI: de xuat qua API, hop quyet dinh Radar,
# chi lenh da duyet moi nhan chay, tu choi bat buoc ly do, thong bao.
for needle in ("CommandGateStore", "CommandProposal", '"/commands"',
               '"/commands/decide"', '"/commands/execute"',
               '"/commands/receipt"', "duyet-lenh", "duyet-lenh-ai.json",
               "XIN-DUYET-LENH", "từ chối lệnh phải ghi lý do",
               "chưa được duyệt", "Lệnh AI chờ Cậu duyệt"):
    if needle not in all_src: fails.append(f"duyet lenh AI thieu {needle}")
# 1.1.40 quota 2 be dang anh: thanh tuan/bo sung tren cot Radar,
# % da dung + con lai + reset + gio do, chua bao ghi chua do.
for needle in ("WeeklyBarPercent", "ExtraBarPercent", "WeeklyPoolLabel",
               "ExtraPoolLabel", "QuotaMeasuredLabel", "Gói miễn phí",
               "Token bổ sung", "Không bao giờ hết hạn",
               "Mức sử dụng token", "<ProgressBar"):
    if needle not in all_src: fails.append(f"quota 2 be dang anh thieu {needle}")
# 1.1.40 cau Muse Network qua Quan: hang doi ben seq, chi Quan cham
# /bridge, bien nhan ghi nguoc khung chat, CDP ShardBrowser chi du phong.
for needle in ("MuseNetworkBridgeStore", "BridgeCommand", '"/bridge/pending"',
               '"/bridge/sent"', '"/bridge/receipt"', "cau-muse-network.json",
               "pendingBridge", "CAU-MUSE-NETWORK", "ChatCdpFallback_Click",
               "Dự phòng ShardBrowser (CDP)", "cầu Muse Network qua Quan",
               "gọi bất kể trạng thái trạm"):
    if needle not in all_src: fails.append(f"cau Muse Network thieu {needle}")
# 1.1.41 su kien day: hang ben seq/cursor, long-poll /events wait
# toi da 25 giay, 6 loai su kien, health/Radar, script nghe 0 token.
for needle in ("EventStore", "HubEvent", '"/events"', "WaitSince",
               "station.done", "station.waiting", "command.pending",
               "command.decided", "local.alert", "bridge.receipt",
               "pendingEvents", "latestEventSeq", "su-kien-hub.json",
               "Sự kiện gần nhất"):
    if needle not in all_src: fails.append(f"su kien day thieu {needle}")

# 1.1.42 xuong dong (Cau phan A 08:06 25/12): dong su kien/bien nhan/
# sanh/chat dai tu wrap, bo thanh ngang o ListBox/ScrollViewer/TextBox,
# hang DataGrid tu cao theo noi dung, cot phai cuon doc.
app_xaml = (root/"MuseHub/App.xaml").read_text()
for needle in ("ScrollViewer.HorizontalScrollBarVisibility",
               "HorizontalContentAlignment", "MinRowHeight",
               'TextWrapping" Value="Wrap"'):
    if needle not in app_xaml: fails.append(f"xuong dong App.xaml thieu {needle}")
for name in ("HallList", "LocalList"):
    if f'x:Name="{name}" ScrollViewer.HorizontalScrollBarVisibility="Disabled"' not in xaml:
        fails.append(f"xuong dong {name} con thanh ngang")
if 'x:Name="RailLog" Text="" Margin="12" TextWrapping="Wrap"' not in xaml:
    fails.append("xuong dong RailLog thieu wrap")
if " RowHeight=" in xaml or 'Property="RowHeight"' in app_xaml:
    fails.append("xuong dong con RowHeight co dinh cat chu")
# 1.1.43 gop menu gon khoa hoc (Cau phan A 08:16 25/12): 5 nhom
# Dieu hanh/So & Duyet/Tram/Thu vien/Cai dat, radar-quota-su kien o
# Tram, tai khoan & proxy o Cai dat, chuyen trang thai thu gon cu.
for needle in ("nav-group:khong-gian", "Radar · Quota · Sự kiện",
               "Vault · ZeroMem · Bộ não", "Cài đặt · Giao diện",
               "MigrateCollapsed", '"noi-dung" or "dieu-hanh" or "thu-vien" => "khong-gian"',
               '"he-thong" or "tram" => "cai-dat"'):
    if needle not in all_src: fails.append(f"menu gon 1.1.43 thieu {needle}")
for old in ("nav-group:noi-dung", "nav-group:he-thong", "nav-group:dieu-hanh", "nav-group:tram", "▾  ĐIỀU HÀNH", "▾  TRẠM"):
    if old in xaml: fails.append(f"menu gon 1.1.43 con nhom cu {old}")
_nav_tags = re.findall(r'Style="\{StaticResource NavButton\}"[^>]*Tag="([\w-]+)"', xaml)
if len(_nav_tags) != 17 or len(set(_nav_tags)) != 17:  # 1.1.53 them Bao cao ngay
    fails.append(f"menu gon 1.1.43 muc menu {_nav_tags}")
# 1.1.44 Desk tram (chung cat Muse Desk/Hoat Asahi, Cau phan A
# 08:20 25/12): bang ho so bam mo khung chat trong Hub, dien thoai
# qua Hub khong nhan mat khau/cookie, loi Windows giu phien/khoa,
# giu cau Muse Network, khong mo web ngoai.
for needle in ("StationDesk", "DeskCard", "DeskCards", "DeskCard_Click",
               "Bảng hồ sơ trạm — bấm trạm mở khung chat trong Hub",
               "không nhận mật khẩu/cookie", "giữ tại lõi Windows",
               "PhoneCards", "deskNote", "pickStation",
               "Mở khung chat", "SanhChatTabs"):
    if needle not in all_src: fails.append(f"desk tram 1.1.44 thieu {needle}")

# 1.1.45 cua so chat rieng tung tram realtime (y muse2api, Cau
# phan A 08:48 25/12): tab rieng tung tram, badge chua doc, su
# kien day long-poll, khong pool cookie/cai goc, giu Desk/cau.
for needle in ("StationChatWindows", "StationChatWindow",
               "StationChatTabs", "ChatRealtimeStatus",
               "Cửa sổ chat riêng từng trạm", "không pool cookie",
               "không cài muse2api gốc", "WatchChatEventsAsync",
               "WaitSince(cursor, 25)", "NextUnread", "chatWindows",
               "chatRealtimeNote", "OpenChatWindow"):
    if needle not in all_src: fails.append(f"chat tram realtime 1.1.45 thieu {needle}")

# 1.1.46 giao dien muse2api (Cau phan A 08:51 25/12): menu Tong
# quan/Chat tram/Thu vien/Tai khoan tram, kiem soat Tailnet/
# ShardBrowser/Hermes/n8n/duyet quyen/Radar gom Cai dat, toi gon.
for needle in ("KHÔNG GIAN LÀM VIỆC", "Chat trạm", "Thư viện",
               "Tài khoản trạm", "Kiểm soát gom tại đây",
               "Kiểm soát Tailnet · ShardBrowser · Hermes/n8n · Duyệt quyền · Radar",
               "nav-group:quan-ly", "nav-group:so",
               '"khong-gian"', '"quan-ly"'):
    if needle not in all_src: fails.append(f"giao dien muse2api 1.1.46 thieu {needle}")
# 1.1.47 muc rieng Tram Token Nhip tim (Cau phan A 08:54 25/12):
# bang han muc tuan kieu muse2api, loc, nhip tim/RAM, bat/tat,
# thao tac chat, chua bao ghi chua do.
for needle in ("StationStatusBoard", "StationStatusRow", "Page_tram",
               "StationStatusGrid", "HẠN MỨC TUẦN", "Token tuần còn lại",
               "Nhịp tim · RAM", "Làm mới hạn mức", "ToggleStation_Click",
               "OpenStationChat_Click", "ram_kb", "chưa đo"):
    if needle not in all_src: fails.append(f"muc tram token nhip tim 1.1.47 thieu {needle}")
# 1.1.49 bang Tram gon trong khung: cot star co theo khung,
# cam cuon ngang DataGrid Tram, khong cot px cung gay tran.
_station = xaml[xaml.index('x:Name="StationStatusGrid"'):xaml.index('x:Name="StationStatusNote"')]
for needle in ('HorizontalScrollBarVisibility="Disabled"', 'Width="1.15*"', 'Width="1.55*"', 'Width="1.45*"'):
    if needle not in _station: fails.append(f"bang Tram gon khung thieu {needle}")
if re.search(r'DataGrid(?:Template|Text)Column[^>]*(?<![A-Za-z])Width="\d+"', _station):
    fails.append("bang Tram con cot px cung gay tran khung")
# 1.1.51 tuong phan chat tram: TabControl mac dinh WPF nen trang
# lam chu sang trang mo khong doc duoc (anh Cau 14:50 25/12).
# Bat buoc style nen toi/chu sang TabControl/TabItem/CheckBox/ComboBox.
_app = (root/"MuseHub/App.xaml").read_text()
for needle in ('TargetType="TabControl"', 'TargetType="TabItem"',
               'TargetType="CheckBox"', 'TargetType="ComboBox"',
               'Property="IsSelected"'):
    if needle not in _app: fails.append(f"tuong phan tab 1.1.51 thieu {needle}")
# 1.1.53 tab Bao cao hang ngay tai Quan (Cau phan 16:25 25/12):
# Tram Chinh gui POST /daily-reports, Quan trinh Cau, kho ben
# bao-cao-ngay.json, cho trinh len truoc, khong troi theo chat.
for needle in ("DailyReportStore", "DailyReportItem", "Page_bao_cao_ngay",
               "DailyReportGrid", "Báo cáo hàng ngày", "/daily-reports",
               "bao-cao-ngay.json", "pendingDailyReports",
               "MarkDailyReportPresented_Click", "NavDailyReports"):
    if needle not in all_src: fails.append(f"bao cao ngay 1.1.53 thieu {needle}")
print(f"nút: {len(buttons)} · x:Name: {len(names)} · trùng: {len(dups)}")
print("lớp Core không ai gọi ngoài file:", ", ".join(dead) if dead else "không có")
for f in fails: print("FAIL", f)
print("KET QUA:", "FAIL" if fails else "PASS")
sys.exit(1 if fails else 0)

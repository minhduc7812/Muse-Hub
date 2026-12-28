#!/usr/bin/env python3
"""kiem-hub 1.1.55 + dao quota Smooth + quy hoach thanh trai 8 muc tich hop Hub-So 27/12/2026 — test TINH tren nguon
that cua goi + gia lap logic dao/Merge bang phieu mau/sai (nhan MAU/SCRIPT,
khong phai kiem Windows that, so trong phieu mau khong phai so that).
Dieu kien Milo ky dat co dieu kien: Merge so measured_at, moi hon moi ghi de."""
import xml.etree.ElementTree as ET, pathlib, sys, json, subprocess, tempfile, os
from datetime import datetime
base = pathlib.Path(__file__).parent
xaml = (base/'src/MuseHub/MainWindow.xaml').read_text(encoding='utf-8')
cs_files = sorted((base/'src/MuseHub').glob('MainWindow*.cs'))
cs = '\n'.join(f.read_text(encoding='utf-8') for f in cs_files)
core = (base/'src/MuseHub.Core/StationStatus/StationStatus.cs').read_text(encoding='utf-8')
island = (base/'src/MuseHub.Core/Quota/QuotaIsland.cs').read_text(encoding='utf-8')
single = (base/'src/MuseHub/SingleInstance.cs').read_text(encoding='utf-8')
ps1 = (base/'do-ram-hub.ps1').read_text(encoding='utf-8')
phieu_ram = (base/'phieu-do-ram.md').read_text(encoding='utf-8')
checks = []
def ck(n, ok): checks.append((n, bool(ok)))
try: ET.fromstring(xaml); ck('XAML parse XML', True)
except Exception as e: ck('XAML parse XML: '+str(e), False)
for h in ['Trạm', 'Token: miễn phí tuần · bổ sung', 'Nhịp tim · RAM', 'Thao tác']:
    ck(f'Header moi "{h}"', f'Header="{h}"' in xaml)
ck('Version hien thi 1.1.55 dong bo (Title/Nav/Rail/VersionStatus), khong lui 1.1.54',
   all(s in xaml for s in ['Title="Muse Hub 1.1.55"', 'Điều hành trạm nhà · 1.1.55',
       'Cập nhật: 1.1.55', 'Muse Hub 1.1.55 —']) and 'Muse Hub 1.1.54' not in xaml)
ck('Hai dong token tach Weekly/Reset/Extra', all(s in xaml for s in ['WeeklyLabel', 'Reset: ', 'ExtraLabel']))
ck('Tuan con % + da dung + gio do / chua do',
   'Miễn phí tuần: {remaining}% còn lại' in core and 'Miễn phí tuần: chưa đo' in core)
ck('Bo sung con % tuong minh (giu va 1.1.55) + chua do',
   'Bổ sung: còn {100 - q.ExtraPercent}% · đã dùng {q.ExtraPercent}%' in core and 'Bổ sung: chưa đo' in core)
ck('Kiem soat trong Cai dat', 'Cài đặt — kiểm soát gom tại đây' in xaml)
ck('Cot phai chi tiet tram + nhiem vu chua bao % + nhip tim + hai be',
   all(s in xaml for s in ['Chi tiết trạm', 'StationDetailRail', 'Nhiệm vụ: chưa báo %',
       'HeartbeatLabel', 'WeeklyLabel', 'ExtraLabel']))
ck('Dao: 2 vong WeeklyRingDash/ExtraRingDash + nhan QuotaIslandLabel o cot phai',
   all(s in xaml for s in ['WeeklyRingDash', 'ExtraRingDash', 'QuotaIslandLabel']))
ck('Dao: dai mau xanh/vang/cam/do/chua-kiem ca hai vong',
   xaml.count('QuotaBandKey') >= 4 and xaml.count('ExtraBandKey') >= 4
   and all(c in xaml for c in ['#2E9E5B', '#D9A400', '#E07B24', '#D64545', '#8A8A8A']))
ck('Dao: Expander Chi tiet han muc mo Weekly/Reset/Extra/Gio do',
   'Expander Header="Chi tiết hạn mức"' in xaml and 'Giờ đo: {0}' in xaml)
ck('Dao: chua do -> chua kiem kem gio do, khong bia so',
   'Đảo quota: chưa kiểm · ' in core and 'bổ sung chưa đo' in core)
ck('Dao: doc data/quota-hub.json gop vao quota san co (Merge), hong/thieu giu so cu',
   'QuotaIsland.Merge(_quotaStore.Load()' in cs and '"quota-hub.json"' in cs
   and 'catch' in island and 'File.Exists(quotaHubFile)' in island)
ck('Dao: Percent ngoai 0-100 -> -1 chua do, khong kep so',
   'pct is >= 0 and <= 100' in island)
ck('Merge Milo: so measured_at, moi hon moi ghi de (<= giu so cu), thieu/sai dang khong ghi de',
   'measuredAt <= currentAt' in island and 'DateTimeOffset.TryParse(measured' in island
   and 'DateTimeOffset.TryParse(q.MeasuredAt' in island)
ck('Ngoac nhon C# can (moi file module)',
   all(f.read_text(encoding='utf-8').count('{') == f.read_text(encoding='utf-8').count('}') for f in cs_files)
   and core.count('{') == core.count('}') and island.count('{') == island.count('}') and single.count('{') == single.count('}'))
ck('x:Name trung 0',
   len(__import__('re').findall(r'x:Name="([^"]+)"', xaml))
   == len(set(__import__('re').findall(r'x:Name="([^"]+)"', xaml))))
def ring(used):
    remain = 0 if used < 0 else 100 - min(100, used)
    arc = remain * 18.85 / 100.0
    return f"{arc:.2f} {18.85-arc:.2f}"
def band(u): return 'chua-kiem' if u < 0 else 'do' if u >= 95 else 'cam' if u >= 85 else 'vang' if u >= 70 else 'xanh'
ck('Gia lap vong: dung 100% -> vong rong 0.00; dung 0% -> tron 18.85; chua do -> rong',
   ring(100) == '0.00 18.85' and ring(0) == '18.85 0.00' and ring(-1) == '0.00 18.85')
ck('Gia lap dai mau: 69 xanh/70 vang/85 cam/95 do/-1 chua-kiem',
   [band(u) for u in (69, 70, 85, 95, -1)] == ['xanh', 'vang', 'cam', 'do', 'chua-kiem'])
# Gia lap Merge measured_at dung luat C# vua va (MAU/SCRIPT)
def merge_sim(current, accounts):
    allq = [dict(q) for q in current]
    for acc in accounts:
        try: measured_at = datetime.fromisoformat(acc.get('measured_at', ''))
        except ValueError: continue
        q = next((x for x in allq if x['station'] == acc['name']), None)
        if q is not None:
            try: current_at = datetime.fromisoformat(q.get('measured_at', ''))
            except ValueError: current_at = None
            if current_at is not None and measured_at <= current_at: continue
        if q is None:
            q = {'station': acc['name']}; allq.append(q)
        q['measured_at'] = acc['measured_at']
        for w in acc.get('windows', []):
            if 0 <= w['used'] <= 100: q[w['pool']] = w['used']
    return {q['station']: q for q in allq}
cur = [{'station': 'Beacon', 'measured_at': '2026-12-27T11:23:39+07:00', 'tuan': 100, 'bo_sung': 22}]
older = [{'name': 'Beacon', 'measured_at': '2026-12-27T10:00:00+07:00',
          'windows': [{'pool': 'tuan', 'used': 50}, {'pool': 'bo_sung', 'used': 5}]}]
equal = [{'name': 'Beacon', 'measured_at': '2026-12-27T11:23:39+07:00',
          'windows': [{'pool': 'tuan', 'used': 50}]}]
newer = [{'name': 'Beacon', 'measured_at': '2026-12-27T12:00:00+07:00',
          'windows': [{'pool': 'tuan', 'used': 50}, {'pool': 'bo_sung', 'used': 5}]}]
bad = [{'name': 'Beacon', 'measured_at': '27/12/2026',
        'windows': [{'pool': 'tuan', 'used': 50}]}]
ck('Gia lap Merge: so cu hon khong ghi de (giu tuan 100/bo sung 22)',
   merge_sim(cur, older)['Beacon']['tuan'] == 100 and merge_sim(cur, older)['Beacon']['bo_sung'] == 22)
ck('Gia lap Merge: measured_at bang nhau khong ghi de',
   merge_sim(cur, equal)['Beacon']['tuan'] == 100)
ck('Gia lap Merge: so moi hon ghi de (tuan 50/bo sung 5, gio do moi)',
   merge_sim(cur, newer)['Beacon']['tuan'] == 50
   and merge_sim(cur, newer)['Beacon']['measured_at'] == '2026-12-27T12:00:00+07:00')
ck('Gia lap Merge: measured_at sai dang khong ghi de, tram moi khong muc rong',
   merge_sim(cur, bad)['Beacon']['tuan'] == 100 and 'Ember' not in merge_sim(cur, bad))
with tempfile.TemporaryDirectory() as d:
    out = os.path.join(d, 'quota-hub.json')
    r1 = subprocess.run([sys.executable, str(base/'tao-quota-json.py'),
                         str(base/'phieu-mau.json'), out], capture_output=True, text=True)
    data = json.load(open(out, encoding='utf-8')) if r1.returncode == 0 else {}
    acc = {a['name']: a for a in data.get('accounts', [])}
    ck('tao-quota-json phieu mau PASS, schema quota-hub/1, 2 tram kem nguon+gio do',
       r1.returncode == 0 and data.get('schema') == 'quota-hub/1' and len(acc) == 2
       and all(a.get('source') and a.get('measured_at') for a in acc.values()))
    ck('So mau hien dung: Beacon tuan 100% bo sung 22% con 1,5B; Ember 3%/1% con 29B',
       acc.get('Beacon', {}).get('windows', [{}])[0].get('used') == 100
       and acc['Beacon']['windows'][1]['used'] == 22
       and acc['Beacon']['windows'][1]['con_lai'] == '1,5B'
       and acc['Ember']['windows'][0]['used'] == 3
       and acc['Ember']['windows'][1]['con_lai'] == '29B')
    before = open(out, encoding='utf-8').read()
    r2 = subprocess.run([sys.executable, str(base/'tao-quota-json.py'),
                         str(base/'phieu-sai.json'), out], capture_output=True, text=True)
    ck('tao-quota-json phieu sai (used 140, reset sai dang) FAIL, khong ghi de file cu',
       r2.returncode == 1 and open(out, encoding='utf-8').read() == before)

# ---- Quy hoach thanh trai 8 muc tich hop Hub-So 27/12/2026 ----
import re as _re
nav_sec = xaml[xaml.index('x:Name="NavPanel"'):xaml.index('x:Name="NavAvatar"')]
nav_items = _re.findall(r'Style="\{StaticResource NavButton\}" Content="([^"]+)"(?: x:Name="[^"]+")? Tag="([^"]+)"', nav_sec)
ck('Thanh trai dung 8 muc tich hop (Can Cau phan tren cung)',
   [tag for _, tag in nav_items] == ['duyet-quyen','tong-quan','sanh-chat','so-da-loc',
   'tram','thu-vien','bao-cao-ngay','cai-dat'])
ck('Nhan 8 muc dung quy hoach tich hop',
   [_re.sub(r'^\S+\s+','',lb).split(' · chưa kiểm')[0] for lb,_ in nav_items] ==
   ['Cần Cậu phán','Tổng quan','Điều hành','Sổ','Trạm · quota · proxy','Thư viện','Báo cáo ngày','Cài đặt'])
ck('Bo muc rieng khoi thanh trai 8 muc (tab con giu trong trang)',
   not any(tag in nav_sec for tag in ['Tag="xuong"','Tag="bo-truyen"','Tag="radar-quyet-dinh"',
   'Tag="mang-tram"','Tag="kho-khoa"','Tag="kiem-duyet-so"','Tag="tai-khoan"','Tag="ai-local"','Tag="dieu-phoi"']))
ck('Khong nhom thanh trai rieng, 8 muc phang',
   'nav-group:' not in nav_sec)
ck('Tab con: Hang doi/Duyet quyen-Viec cho phan/Radar-Quota/Kho khoa-Mang/Truyen-Video du trang cha+con',
   xaml.count('Content="Hàng đợi" Tag="xuong"') == 3
   and xaml.count('Content="Việc chờ phán" Tag="radar-quyet-dinh"') == 2
   and xaml.count('Content="Radar · Quota" Tag="radar-quyet-dinh"') == 1
   and xaml.count('Content="Kho khóa" Tag="kho-khoa"') == 4
   and xaml.count('Content="Mạng/Tailnet" Tag="mang-tram"') == 4
   and xaml.count('Content="Truyện/Video" Tag="bo-truyen"') == 4
   and all(f'["{tag}"] = Page_' in cs for tag in
       ['xuong','radar-quyet-dinh','kho-khoa','mang-tram','bo-truyen','duyet-quyen']))
ck('Trang tab con sang muc cha 8 muc (alias MarkActiveNav)',
   all(s in cs for s in ['"radar-quyet-dinh" => "tram"','"xuong" or "dieu-phoi" or "room" => "sanh-chat"',
   '"kho-khoa" or "mang-tram" or "tai-khoan" => "tram"','"bo-truyen" or "san-xuat-video" or "youtube" => "thu-vien"',
   '"kiem-duyet-so" or "so-workflow" => "so-da-loc"','"ai-local" => "cai-dat"']))
ck('Can Cau phan so that hop quyet dinh, chua do chua kiem; Kiem duyet So kem so cho',
   'Cần Cậu phán · chưa kiểm' in xaml and 'Cần Cậu phán ({decisions.Count} chờ)' in cs
   and 'Sổ ({pending} chờ kiểm duyệt)' in cs)
ck('Chan thanh dao quota mini + phien ban/cap nhat, so that kem gio do, chua do chua kiem',
   'x:Name="NavQuotaMini" Text="Đảo quota mini: chưa kiểm"' in xaml
   and 'Phiên bản 1.1.55 · Cập nhật' in xaml and 'NavVersion_Click' in cs
   and 'Đảo quota mini: {measured.Count} trạm đã đo' in cs
   and 'Đảo quota mini: chưa kiểm' in cs)
ck('Giu Ctrl+K tim muc + thu gon bieu tuong + thu gon nhom',
   'System.Windows.Input.Key.K' in cs and 'NavSearch.Focus()' in cs
   and 'x:Name="NavToggle"' in xaml and '_sidebarCollapsed ? 68 : 248' in cs
   and 'x:Name="NavCollapseAll"' in xaml)

# ---- Toi uu RAM build ke tiep sau 1.1.54, chot gom mot ban duy nhat ----
ck('Lazy: trang nang chi nap lan mo dau (EnsurePageLoaded), ctor khong nap san',
   'EnsurePageLoaded(id)' in cs and '_lazyLoaded.Add(id)' in cs
   and 'case "sanh-chat":' in cs and cs.count('BuildStationChatTabs();') == 1
   and 'RefreshKeys(); RefreshQueueStatus(); RefreshDesk(); BuildStationChatTabs();' not in cs)
ck('Lazy: WebView2 So chi khoi tao khi trang So hien (giu nguyen)',
   'if (id == "so-da-loc" && !_soLiveReady) _ = InitSoLiveAsync();' in cs)
ck('Quet nen: chi quet lai trang da mo, Radar giu so Can Cau phan/dao mini',
   'if (_lazyLoaded.Contains("duyet-quyen")) ReloadApprovals();' in cs
   and 'if (_lazyLoaded.Contains("kiem-duyet-so")) ReloadSo();' in cs)
ck('An/thu khay giam nhip: status 30s->5ph, update 15ph->60ph, hien lai khoi phuc + quet ngay',
   'StatusIntervalHidden = TimeSpan.FromMinutes(5)' in cs
   and 'UpdateIntervalHidden = TimeSpan.FromMinutes(60)' in cs
   and '_ = RefreshStatusAsync();' in cs and 'ApplyPowerMode' in cs)
ck('Thu khay nha bo nho: GC + EmptyWorkingSet, nut thu khay + menu mo/thoat + nhay dup mo lai',
   'EmptyWorkingSet(Process.GetCurrentProcess().Handle)' in cs
   and 'Content="Thu xuống khay (ăn RAM ít)" Click="NavTray_Click"' in xaml
   and 'MinimizeToTray()' in cs and '_tray.DoubleClick' in cs
   and 'Mở Muse Hub' in cs)
ck('Long-poll chat gian khi an (30s), khong quet nen lien tuc',
   'if (_lowPower) await Task.Delay(TimeSpan.FromSeconds(30));' in cs)
ck('Mot ban duy nhat: Mutex + EventWaitHandle kich hoat ban dau, diem noi App.xaml.cs',
   'new Mutex(initiallyOwned: true, MutexName, out bool createdNew)' in single
   and 'EventWaitHandle.OpenExisting(SignalName)' in single
   and 'SingleInstance.StartListening' in cs
   and 'SingleInstance.TryAcquire()' in (base/'DIEM-NOI-App.xaml.cs.txt').read_text(encoding='utf-8'))
ck('Phieu/script do RAM: 3 moc mo-lanh/mo-so-chat/thu-khay-5-phut, nhan script, khong bia so',
   all(m in ps1 for m in ['mo-lanh','mo-so-chat','thu-khay-5-phut','WorkingSet64','PrivateMemorySize64'])
   and 'chưa đo' in phieu_ram and 'một bản Hub duy' in phieu_ram)
ck('Khong nut gia: nut thu khay noi handler that, thanh trai van 8 muc',
   'private void NavTray_Click(object sender, RoutedEventArgs e) => MinimizeToTray();' in cs
   and len(nav_items) == 8)

# ---- Module sach 27/12/2026: dung va chong va ----
import re as _re
_mod = {f.name: f.read_text(encoding='utf-8') for f in cs_files}
ck('Module sach: 8 partial + SoWorkflow + YouTube + Sanh + Room + SleepTabs, moi file <700 dong',
   set(_mod) == {'MainWindow.xaml.cs','MainWindow.Navigation.cs','MainWindow.RamTray.cs','MainWindow.Chat.cs','MainWindow.Pages.cs','MainWindow.StationQuota.cs','MainWindow.So.cs','MainWindow.SoWorkflow.cs','MainWindow.YouTube.cs','MainWindow.Sanh.cs','MainWindow.Room.cs','MainWindow.SleepTabs.cs'}
   and all(len(t.splitlines()) < 700 for t in _mod.values())
   and all('public partial class MainWindow' in t for t in _mod.values()))
ck('Module sach: Quota/StationStatus tach thu muc Core, SingleInstance rieng',
   (base/'src/MuseHub.Core/Quota/QuotaIsland.cs').exists()
   and (base/'src/MuseHub.Core/StationStatus/StationStatus.cs').exists()
   and 'public static class SingleInstance' in single)
ck('Code chet da bo: UpdateChat 0, handler XAML nao cung co method',
   'UpdateChat' not in cs
   and all(('void '+h+'(') in cs or ('Task '+h+'(') in cs
           for h in set(_re.findall(r'(?:Click|TextChanged|PreviewKeyDown|SelectionChanged|DoubleClick)="([A-Za-z_]+)"', xaml))))
ck('Code trung da gop: BandKey mot ham cho hai vong, khong lap dai mau',
   core.count('private static string BandKey') == 1 and core.count('"chua-kiem"') == 1
   and 'BandKey(WeeklyUsedPercent)' in core and 'BandKey(ExtraUsedPercent)' in core)
ck('Module sach giu hanh vi: dao measured_at + thanh trai 8 + lazy/RAM + mot ban',
   'measuredAt <= currentAt' in island and len(nav_items) == 8
   and 'EnsurePageLoaded(id)' in _mod['MainWindow.Navigation.cs']
   and 'TrimMemory' in _mod['MainWindow.RamTray.cs']
   and 'InitSoLiveAsync' in _mod['MainWindow.So.cs'])


# ---- Tich hop sau Hub-So 27/12/2026 ----
ck('So workflow lien chuoi du buoc Hub-So-khach/CN/PGD-HD/PL-quan so/phi/CCHT-canh bao-de xuat-Chinh tien duyet-Cau chot-cap nhat-bien nhan',
   all(s in xaml+cs for s in ['khách/CN/PGD','HĐ/PL','quân số/phí/CCHT','cảnh báo việc sắp tới',
   'Trạm Chính tiền duyệt','Cậu chốt','đọc lại biên nhận','TTS quản lý chính Sổ'])
   and 'RunSoWorkflow_Click' in cs and 'ReadSoReceipt_Click' in cs
   and 'Page_so_workflow' in xaml and '["so-workflow"] = Page_so_workflow' in cs)
ck('Bao cao ngay viec sap toi: khoi viec sap toi + lam moi tu du lieu that tai may',
   'x:Name="UpcomingWork"' in xaml and 'RefreshUpcomingWork_Click' in cs
   and '_dailyReportStore.PendingCount' in cs and '07:30/12:00/20:00' in cs)
ck('San xuat video trong Thu vien: trang rieng noi Hang doi/Truyen-Video/Phan viec that',
   'Page_san_xuat_video' in xaml and xaml.count('Content="Sản xuất video" Tag="san-xuat-video"') == 4
   and '["san-xuat-video"] = Page_san_xuat_video' in cs)
ck('Tram quota proxy mot muc: tab tram/tai khoan/kho khoa/mang/radar trong trang Tram',
   all(s in xaml for s in ['Content="Trạm · quota" Tag="tram"','Content="Tài khoản và proxy" Tag="tai-khoan"']))
ck('Khong sua So goc/khong deploy trong workflow, so chua do ghi chua kiem',
   'Hub không sửa dữ liệu Sổ gốc, không deploy' in xaml and 'chưa kiểm' in cs)

# ---- YouTube trong San xuat video 27/12/2026: chung cat AutoGPT, khong phong rieng ----
ck('YouTube tab trong Thu vien/San xuat video, alias muc cha thu-vien, lazy', 
   'Page_youtube' in xaml and '["youtube"] = Page_youtube' in cs
   and '"bo-truyen" or "san-xuat-video" or "youtube" => "thu-vien"' in cs
   and 'case "youtube":' in cs and len(nav_items) == 8)
ck('Day chuyen YouTube du 7 chang ngach-kich ban-prompt/clip-thumbnail-dang lich-khan gia-so lieu',
   all(s in xaml+cs for s in ['nghiên cứu ngách','kịch bản tập','prompt/clip','thumbnail','đăng lịch','chăm sóc khán giả','số liệu tối ưu'])
   and 'RunYouTubePipeline_Click' in cs and 'ReadYouTubeReceipt_Click' in cs)
ck('Khong cai AutoGPT goc/khong dang that, cho khoa YouTube, dung chung Hang doi/bien nhan',
   'không cài AutoGPT gốc' in xaml+cs and 'Chưa đăng video thật' in xaml
   and 'chờ cấp khoá/quyền kênh' in xaml and '_jobs.Count' in cs and 'biên nhận' in cs)

# ---- Sanh dieu phoi nhieu tram 28/12/2026: hoc cau truc, khong copy ----
ck('Sanh mot man hinh o Tong quan, thanh trai giu 8 muc, khong muc sanh rieng',
   'Sảnh điều phối nhiều trạm' in xaml and len(nav_items) == 8
   and 'Page_sanh_dieu_phoi' not in xaml)
ck('Sanh du khoi worker/hang viec/san pham/cho quyet/quota-token/chat/phan cong',
   all(f'x:Name="Sanh{n}"' in xaml for n in
       ['Workers','Queue','Products','Decisions','Quota','Chat','Assign','Status'])
   and all(s in xaml+cs for s in ['Worker/trạm','Hàng việc','Sản phẩm','Chờ quyết',
       'Quota/token','Chat trạm','Phân công việc']))
ck('Sanh du lieu that tai may, chua do chua kiem, khong nut gia',
   'QuotaIsland.Merge(_quotaStore.Load()' in cs and '_decisions.Count' in cs
   and '_jobs.Count(j => j.Receipt.Length > 0)' in cs
   and 'chưa kiểm' in cs and 'RefreshSanh_Click' in cs)
ck('Phan cong noi Phan viec/Hang doi that, cho quyet/chat noi trang that',
   'ShowPage("dieu-phoi")' in cs and 'ShowPage("xuong")' in cs
   and 'ShowPage("duyet-quyen")' in cs and 'ShowPage("sanh-chat")' in cs
   and 'không tạo hàng việc riêng' in cs)
ck('Sanh lam moi khi mo Tong quan + nhip trang thai, giu lazy/RAM/dao quota',
   'if (id == "tong-quan") RefreshSanh();' in cs
   and 'RefreshDesk(); RefreshSanh();' in cs
   and 'EnsurePageLoaded(id)' in cs and 'TrimMemory' in cs
   and 'measuredAt <= currentAt' in island)

# ---- Room nhieu tram 28/12/2026: hoc y Quorum, khong copy/khong cai goc ----
ck('Room tab trong Dieu hanh, alias muc cha sanh-chat, lazy, thanh trai giu 8 muc',
   'Page_room' in xaml and '["room"] = Page_room' in cs
   and '"xuong" or "dieu-phoi" or "room" => "sanh-chat"' in cs
   and 'case "room": RefreshRoom();' in cs and len(nav_items) == 8
   and xaml.count('Content="Room nhiều trạm" Tag="room"') == 3)
ck('Room lead chia viec vao Phan viec that, tram CLAIM, cham round thi chan',
   'RoomAssign_Click' in cs and '_taskStore.Save(_tasks)' in cs
   and 'State = "chờ CLAIM"' in cs and 'cfg.RoundUsed >= cfg.RoundLimit' in cs
   and 'lead {cfg.Lead}' in cs)
ck('Rules/skills rieng tung tram luu tai may room-dieu-phoi.json',
   'RoomSaveRules_Click' in cs and 'cfg.Rules[station]' in cs
   and 'cfg.Skills[station]' in cs and '"room-dieu-phoi.json"' in cs)
ck('Shared memory/folder/todo + nhac viec/hen gio that tai may',
   all(s in xaml+cs for s in ['Shared memory','shared folder','Todo room','nhắc việc','hẹn giờ'])
   and 'RoomSaveShared_Click' in cs and 'DispatcherTimer' in cs
   and 'RoomReminderTick' in cs and 'Directory.CreateDirectory(RoomSharedRoot(cfg))' in cs)
ck('Ngan sach token + gioi han round, chua do chua kiem, dat lai luot',
   'RoomTokenBudget' in xaml and 'RoomRoundLimit' in xaml
   and 'Ngân sách token room' in cs and 'Giới hạn round' in cs
   and 'chưa kiểm tại máy' in cs and 'RoomResetRounds_Click' in cs)
ck('Editor file shared folder: mo/luu that, sao luu .bak, chan ngoai goc, khong xoa',
   'RoomEditorOpen_Click' in cs and 'RoomEditorSave_Click' in cs
   and 'File.ReadAllText(path)' in cs and '".bak-"' in cs
   and 'đường dẫn ngoài gốc bị chặn' in cs and 'không xoá dữ liệu' in cs
   and 'không copy giao diện/thương hiệu/code, không cài gốc' in xaml)

# ---- Ban sua Hub 28/12/2026: 8 muc + mac dinh thu khay + ngu dong WebView2 ----
ck('Ban sua: thanh trai 8 muc dung thiet ke, chu Cai dat het stale 12 muc',
   len(nav_items) == 8 and 'Thanh trái 8 mục:' in xaml and 'Thanh trái 12 mục' not in xaml
   and all(s in xaml for s in ['Tổng quan (sảnh)','Điều hành (Chat/Phân việc/Hàng đợi/Room)',
   'Sổ (Live/Kiểm duyệt/Workflow)','Trạm · quota · proxy','Thư viện (Truyện/Video/Sản xuất video/YouTube)']))
ck('Mac dinh thu khay: StartInTray + diem noi App khong Show, mo lai qua khay/SingleInstance',
   'public void StartInTray()' in cs and 'EnsureTrayIcon();' in cs
   and 'new MainWindow().StartInTray();' in (base/'DIEM-NOI-App.xaml.cs.txt').read_text(encoding='utf-8')
   and 'new MainWindow().Show();' not in (base/'DIEM-NOI-App.xaml.cs.txt').read_text(encoding='utf-8')
   and '_tray.DoubleClick' in cs and 'SingleInstance.StartListening' in cs
   and 'if (!IsVisible) Show();' in cs)
ck('Ngu dong WebView2 tab nen: roi So/an khay TrySuspendAsync an control truoc, khong Dispose',
   'await SoLiveView.CoreWebView2.TrySuspendAsync()' in cs
   and 'SoLiveView.Visibility = Visibility.Collapsed;' in cs
   and 'else _ = SuspendSoLiveAsync();' in cs
   and cs.count('SoLiveView.Dispose()') == 1)
ck('Khoi phuc WebView2: mo lai So/cua so Resume + hien control, Tai lai So Resume truoc',
   'SoLiveView.CoreWebView2?.Resume()' in cs
   and 'SoLiveView.Visibility = Visibility.Visible;' in cs
   and 'if (_currentPageId == "so-da-loc") ResumeSoLive();' in cs
   and cs.count('ResumeSoLive();') >= 3)
ck('Thoat that giai phong WebView2, suspend loi giu trang khong danh dau suspended',
   'DisposeSoLive(); Close();' in cs and '_soLiveSuspended = false;' in cs
   and 'khong Dispose (tranh mat trang thai' in cs)
ck('Do RAM cay tien trinh: goc + con/chau ParentProcessId + tong cay 3 moc, chua do ghi ro',
   all(s in ps1 for s in ['Win32_Process','ParentProcessId','tong_cay','so_tien_trinh_cay',
   'mo-lanh','mo-so-chat','thu-khay-5-phut','WorkingSet64','PrivateMemorySize64'])
   and 'cây tiến trình' in phieu_ram and 'chưa đo' in phieu_ram)



# ---- Icon B Sanh 8 tram nen toi 28/12/2026: exe/taskbar/tray ----
import hashlib as _hl, struct as _st
_ico = base/'src/MuseHub/Assets/hub.ico'
_ico_bytes = _ico.read_bytes() if _ico.exists() else b''
_ico_sizes = []
if len(_ico_bytes) >= 6:
    _res, _typ, _cnt = _st.unpack('<HHH', _ico_bytes[:6])
    for _i in range(_cnt):
        _e = _ico_bytes[6+16*_i:6+16*(_i+1)]
        if len(_e) == 16:
            _ico_sizes.append(_e[0] or 256)
ck('Icon B: Assets/hub.ico dung mau duyet (SHA-256) + ICO du 7 co 16..256',
   _hl.sha256(_ico_bytes).hexdigest() == '687736268b1bfa802b6425f611372f798e9423eccfb5b6c8c475dbb04b6eb254'
   and sorted(_ico_sizes) == [16, 24, 32, 48, 64, 128, 256])
ck('Icon B taskbar: Window Icon=Assets/hub.ico trong MainWindow.xaml',
   'Icon="Assets/hub.ico"' in xaml.split('>', 1)[0])
ck('Icon B tray: NotifyIcon LoadHubTrayIcon ExtractAssociatedIcon(exe), fallback he thong',
   'Icon = LoadHubTrayIcon(),' in cs
   and 'System.Drawing.Icon.ExtractAssociatedIcon(exe)' in cs
   and 'return System.Drawing.SystemIcons.Application;' in cs
   and 'Icon = System.Drawing.SystemIcons.Application,' not in cs)
_diem_csproj = (base/'DIEM-NOI-csproj-icon.txt').read_text(encoding='utf-8') \
    if (base/'DIEM-NOI-csproj-icon.txt').exists() else ''
ck('Icon B exe: diem noi csproj ApplicationIcon + Resource Assets\\hub.ico',
   '<ApplicationIcon>Assets\\hub.ico</ApplicationIcon>' in _diem_csproj
   and '<Resource Include="Assets\\hub.ico" />' in _diem_csproj)


for n, ok in checks: print(('PASS' if ok else 'FAIL'), n)
print(f"{sum(o for _, o in checks)} PASS / {sum(not o for _, o in checks)} FAIL")
sys.exit(0 if all(o for _, o in checks) else 1)

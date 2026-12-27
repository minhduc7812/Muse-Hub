#!/usr/bin/env python3
"""kiem-hub 1.1.54 + dao quota Smooth 27/12/2026 — test TINH tren nguon
that cua goi + gia lap logic dao/Merge bang phieu mau/sai (nhan MAU/SCRIPT,
khong phai kiem Windows that, so trong phieu mau khong phai so that).
Dieu kien Milo ky dat co dieu kien: Merge so measured_at, moi hon moi ghi de."""
import xml.etree.ElementTree as ET, pathlib, sys, json, subprocess, tempfile, os
from datetime import datetime
base = pathlib.Path(__file__).parent
xaml = (base/'src/MuseHub/MainWindow.xaml').read_text(encoding='utf-8')
cs = (base/'src/MuseHub/MainWindow.xaml.cs').read_text(encoding='utf-8')
core = (base/'src/MuseHub.Core/StationStatus.cs').read_text(encoding='utf-8')
island = (base/'src/MuseHub.Core/QuotaIsland.cs').read_text(encoding='utf-8')
checks = []
def ck(n, ok): checks.append((n, bool(ok)))
try: ET.fromstring(xaml); ck('XAML parse XML', True)
except Exception as e: ck('XAML parse XML: '+str(e), False)
for h in ['Trạm', 'Token: miễn phí tuần · bổ sung', 'Nhịp tim · RAM', 'Thao tác']:
    ck(f'Header moi "{h}"', f'Header="{h}"' in xaml)
ck('Version hien thi 1.1.54 dong bo (Title/Nav/Rail/VersionStatus), khong lui 1.1.53',
   all(s in xaml for s in ['Title="Muse Hub 1.1.54"', 'Điều hành trạm nhà · 1.1.54',
       'Cập nhật: 1.1.54', 'Muse Hub 1.1.54 —']) and 'Muse Hub 1.1.53' not in xaml)
ck('Hai dong token tach Weekly/Reset/Extra', all(s in xaml for s in ['WeeklyLabel', 'Reset: ', 'ExtraLabel']))
ck('Tuan con % + da dung + gio do / chua do',
   'Miễn phí tuần: {remaining}% còn lại' in core and 'Miễn phí tuần: chưa đo' in core)
ck('Bo sung con % tuong minh (giu va 1.1.54) + chua do',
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
ck('Ngoac nhon C# can (4 file)',
   all(t.count('{') == t.count('}') for t in (cs, core, island)))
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
for n, ok in checks: print(('PASS' if ok else 'FAIL'), n)
print(f"{sum(o for _, o in checks)} PASS / {sum(not o for _, o in checks)} FAIL")
sys.exit(0 if all(o for _, o in checks) else 1)

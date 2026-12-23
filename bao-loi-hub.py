#!/usr/bin/env python3
"""Báo lỗi về Hub gom fingerprint (ý Rustrak nhúng Hub 1.1.37).
Khóa riêng trạm đọc từ file, không in khóa. Lỗi được Hub lọc bí mật
trước ghi; script cũng không gửi nguyên Sổ/hợp đồng.
Dùng: bao-loi-hub.py --khoa-file <file> --tieu-de "..." [--chi-tiet "..."]
     [--nguon Hub|Ember|...] [--muc error|warning|info] [--hub http://100.83.33.62:8765]
"""
import argparse, json, sys, urllib.request
ap = argparse.ArgumentParser()
ap.add_argument("--khoa-file", required=True)
ap.add_argument("--tieu-de", required=True)
ap.add_argument("--chi-tiet", default="")
ap.add_argument("--nguon", default="")
ap.add_argument("--muc", default="error")
ap.add_argument("--hub", default="http://100.83.33.62:8765")
a = ap.parse_args()
key = open(a.khoa_file).read().strip()
body = json.dumps({"source": a.nguon, "title": a.tieu_de,
                   "detail": a.chi_tiet[:500], "level": a.muc}).encode()
req = urllib.request.Request(a.hub.rstrip("/") + "/errors/report", data=body,
    headers={"X-Hub-Token": key, "Content-Type": "application/json"})
try:
    with urllib.request.urlopen(req, timeout=15) as r:
        print(r.read().decode())
except Exception as e:
    print(f"bao loi that bai: {e}", file=sys.stderr); sys.exit(1)

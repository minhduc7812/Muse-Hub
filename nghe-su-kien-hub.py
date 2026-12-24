#!/usr/bin/env python3
"""Nghe sự kiện đẩy Hub 1.1.41, cơ học 0 token.

Giữ một yêu cầu GET /events?since=<cursor>&wait=25 (long-poll), có
sự kiện Hub trả ngay; ghi biên nhận JSONL + cursor bền, không quét
vòng, không gọi Bee/mô hình, không Cloudflare/D1.

Biến môi trường tại máy (khóa riêng không qua chat):
  HUB_URL   vd http://100.83.33.62:8765
  HUB_TOKEN khóa riêng trạm/Quan tại máy
  EVENT_CURSOR_FILE / EVENT_RECEIPT_FILE (tùy chọn)
Chạy thử: python3 nghe-su-kien-hub.py --dry-run
Chạy thật 1 lượt chờ: python3 nghe-su-kien-hub.py --once
Nghe liên tục: python3 nghe-su-kien-hub.py
"""
import argparse
import json
import os
import sys
import time
import urllib.request
from datetime import datetime, timezone


def load_cursor(path):
    try:
        return int(open(path, encoding="utf-8").read().strip() or 0)
    except Exception:
        return 0


def save_cursor(path, cursor):
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        f.write(str(cursor))
    os.replace(tmp, path)


def fetch(hub, token, cursor, wait):
    url = f"{hub.rstrip('/')}/events?since={cursor}&wait={wait}"
    req = urllib.request.Request(url, headers={"X-Hub-Token": token})
    with urllib.request.urlopen(req, timeout=wait + 10) as r:
        return json.loads(r.read().decode("utf-8"))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--once", action="store_true")
    ap.add_argument("--wait", type=int, default=25)
    args = ap.parse_args()
    wait = max(0, min(25, args.wait))
    hub = os.environ.get("HUB_URL", "http://100.83.33.62:8765")
    cursor_file = os.environ.get("EVENT_CURSOR_FILE", "su-kien-cursor.txt")
    receipt_file = os.environ.get("EVENT_RECEIPT_FILE", "su-kien-bien-nhan.jsonl")
    cursor = load_cursor(cursor_file)
    if args.dry_run:
        print(json.dumps({"dryRun": True, "url": f"{hub.rstrip('/')}/events?since={cursor}&wait={wait}",
                          "cursor": cursor, "token": "khóa riêng tại máy, không in"},
                         ensure_ascii=False))
        return 0
    token = os.environ.get("HUB_TOKEN", "")
    if not token:
        print("LOI: thiếu HUB_TOKEN khóa riêng tại máy", file=sys.stderr)
        return 2
    while True:
        try:
            data = fetch(hub, token, cursor, wait)
        except Exception as e:  # mất mạng: chờ ngắn rồi nối lại cursor cũ
            print(f"LOI nghe sự kiện: {e}", file=sys.stderr)
            if args.once:
                return 1
            time.sleep(5)
            continue
        events = data.get("events") or []
        for ev in events:
            receipt = {"receivedAt": datetime.now(timezone.utc).isoformat(),
                       "seq": ev.get("seq"), "type": ev.get("type"),
                       "station": ev.get("station"), "title": ev.get("title"),
                       "refId": ev.get("refId")}
            with open(receipt_file, "a", encoding="utf-8") as f:
                f.write(json.dumps(receipt, ensure_ascii=False) + "\n")
            print(json.dumps(receipt, ensure_ascii=False), flush=True)
        new_cursor = int(data.get("cursor") or cursor)
        if new_cursor != cursor:
            cursor = new_cursor
            save_cursor(cursor_file, cursor)
        if args.once:
            return 0


if __name__ == "__main__":
    raise SystemExit(main())

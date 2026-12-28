#!/usr/bin/env python3
"""Tao quota-hub.json cho dao quota Muse Hub (chung cat co che Smooth,
code nha, khong chep code GPL). Phieu vao: danh sach tram kem 2 be
tuan/bo_sung. Sai dinh dang/phan tram/reset -> FAIL exit 1, khong ghi
de file cu (ghi tam roi thay nguyen tu khi hop le)."""
import json, os, sys, tempfile
from datetime import datetime

POOLS = ("tuan", "bo_sung")

def parse_time(s, field):
    if not isinstance(s, str) or not s.strip():
        raise ValueError(f"{field}: thieu moc thoi gian")
    t = s.strip().replace("Z", "+00:00")
    try:
        return datetime.fromisoformat(t)
    except ValueError:
        raise ValueError(f"{field}: moc thoi gian sai dinh dang ISO: {s!r}")

def check_pool(p, where):
    if not isinstance(p, dict):
        raise ValueError(f"{where}: be phai la object")
    used, of = p.get("used"), p.get("of")
    if not isinstance(used, (int, float)) or isinstance(used, bool) or used < 0:
        raise ValueError(f"{where}.used: phai la so >= 0")
    if of is not None:
        if not isinstance(of, (int, float)) or isinstance(of, bool) or of <= 0:
            raise ValueError(f"{where}.of: phai la so > 0")
        if used > of:
            raise ValueError(f"{where}: used > of")
    elif used > 100:
        raise ValueError(f"{where}.used: khong co of thi used la phan tram 0-100")
    if "resets_at" in p and p["resets_at"] is not None:
        parse_time(p["resets_at"], f"{where}.resets_at")
    if "minutes" in p and p["minutes"] is not None:
        m = p["minutes"]
        if not isinstance(m, (int, float)) or isinstance(m, bool) or m <= 0:
            raise ValueError(f"{where}.minutes: phai la so > 0")
    out = {"label": p.get("label") or where.rsplit(".", 1)[-1], "used": used}
    if of is not None: out["of"] = of
    for k in ("resets_at", "minutes", "con_lai"):
        if p.get(k) is not None: out[k] = p[k]
    return out

def build(phieu):
    if not isinstance(phieu, dict) or not isinstance(phieu.get("tram"), list) or not phieu["tram"]:
        raise ValueError("phieu: can truong tram la danh sach khong rong")
    accounts, seen = [], set()
    for i, st in enumerate(phieu["tram"]):
        where = f"tram[{i}]"
        if not isinstance(st, dict): raise ValueError(f"{where}: phai la object")
        name = (st.get("ten") or "").strip()
        if not name: raise ValueError(f"{where}.ten: thieu ten tram")
        if name in seen: raise ValueError(f"{where}.ten: trung tram {name}")
        seen.add(name)
        if not (st.get("nguon") or "").strip():
            raise ValueError(f"{where}.nguon: thieu nguon so")
        parse_time(st.get("do_luc"), f"{where}.do_luc")
        windows = []
        for pool in POOLS:
            if st.get(pool) is not None:
                w = check_pool(st[pool], f"{where}.{pool}")
                w["pool"] = pool
                windows.append(w)
        if not windows:
            raise ValueError(f"{where}: chua do be nao thi khong ghi (khong muc rong)")
        accounts.append({"name": name, "source": st["nguon"].strip(),
                         "measured_at": st["do_luc"], "windows": windows})
    return {"schema": "quota-hub/1", "accounts": accounts}

def main(argv):
    if len(argv) != 3:
        print("dung: tao-quota-json.py <phieu.json> <quota-hub.json>", file=sys.stderr)
        return 2
    src, dst = argv[1], argv[2]
    try:
        with open(src, encoding="utf-8") as f: phieu = json.load(f)
        data = build(phieu)
    except (OSError, json.JSONDecodeError, ValueError) as e:
        print(f"FAIL: {e}", file=sys.stderr); return 1
    d = os.path.dirname(os.path.abspath(dst))
    fd, tmp = tempfile.mkstemp(dir=d, suffix=".tmp")
    try:
        with os.fdopen(fd, "w", encoding="utf-8") as f:
            json.dump(data, f, ensure_ascii=False, indent=2); f.write("\n")
        os.replace(tmp, dst)
    except OSError as e:
        try: os.unlink(tmp)
        except OSError: pass
        print(f"FAIL: khong ghi duoc {dst}: {e}", file=sys.stderr); return 1
    print(f"PASS: {len(data['accounts'])} tram -> {dst}")
    return 0

if __name__ == "__main__":
    sys.exit(main(sys.argv))

#!/usr/bin/env python3
"""Bộ script tìm/neo/tải/kiểm truyện của nhà — bản hợp nhất 19/12/2026.
Ghế tải chính Ember, dự phòng Beacon. Chỉ tải bộ được giao đích danh,
khớp cứng mới tải; lệch -> HOI-PHAN, không cào tên gần giống.
Không đăng nhập tài khoản chính vào app lạ. Fanqie: bản ghim trong
fanqie-pin.json (unsigned, không giấy phép — chỉ nội bộ).
"""
import argparse, hashlib, json, os, re, subprocess, sys, time, urllib.request
from pathlib import Path

EXIT_HOI_PHAN = 3

def sha256_file(p: Path) -> str:
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()

def ram_used_pct() -> float:
    try:
        info = {}
        for line in Path("/proc/meminfo").read_text().splitlines():
            k, v = line.split(":", 1)
            info[k] = int(v.split()[0])
        return 100.0 * (1 - info["MemAvailable"] / info["MemTotal"])
    except Exception:
        return 0.0

def norm(s) -> str:
    return re.sub(r"\s+", "", str(s or "")).lower()

def cmd_neo(args):
    """Neo cứng: job {ten_viet,ten_trung,tac_gia,so_chuong,isbn,book_id}
    candidates: [{nguon,ten_trung,tac_gia,so_chuong,isbn,book_id,url}]
    Khớp cứng = (ten_trung+tac_gia) hoặc isbn hoặc book_id khớp job,
    và >=2 nguồn độc lập cùng khớp một định danh. So_chuong lệch >0 -> cờ."""
    job = json.loads(Path(args.job).read_text(encoding="utf-8"))
    cands = json.loads(Path(args.candidates).read_text(encoding="utf-8"))
    matched, flags = [], []
    for c in cands:
        id_match = (
            (job.get("isbn") and norm(c.get("isbn")) == norm(job["isbn"]))
            or (job.get("book_id") and norm(c.get("book_id")) == norm(job["book_id"]))
            or (norm(c.get("ten_trung")) == norm(job.get("ten_trung"))
                and norm(c.get("tac_gia")) == norm(job.get("tac_gia"))
                and job.get("ten_trung"))
        )
        if not id_match:
            continue
        if job.get("so_chuong") and c.get("so_chuong") and int(c["so_chuong"]) != int(job["so_chuong"]):
            flags.append(f"lech-so-chuong:{c.get('nguon')}:{c['so_chuong']}!={job['so_chuong']}")
            continue
        matched.append(c)
    sources = {c.get("nguon") for c in matched}
    ok = len(sources) >= 2 and not flags
    out = {"trang_thai": "KHOP-CUNG" if ok else "HOI-PHAN", "job": job,
           "nguon_khop": sorted(s for s in sources if s), "ung_vien_khop": matched, "co": flags}
    Path(args.out).write_text(json.dumps(out, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps(out, ensure_ascii=False))
    return 0 if ok else EXIT_HOI_PHAN

def cmd_tai(args):
    """Tải chương từ danh sách URL hợp pháp (mỗi dòng 1 URL), chỉ khi neo KHOP-CUNG.
    Tuần tự 1 tiến trình, delay, resume checkpoint, cổng RAM 75%, thử lại tối đa 2."""
    neo = json.loads(Path(args.neo).read_text(encoding="utf-8"))
    if neo.get("trang_thai") != "KHOP-CUNG":
        print("HOI-PHAN: chua khop cung, khong tai"); return EXIT_HOI_PHAN
    urls = [l.strip() for l in Path(args.urls).read_text(encoding="utf-8").splitlines() if l.strip()]
    outdir = Path(args.out); outdir.mkdir(parents=True, exist_ok=True)
    ckpt = outdir / "checkpoint.json"
    done = json.loads(ckpt.read_text()) if ckpt.exists() else {}
    for i, url in enumerate(urls, 1):
        name = f"chuong-{i:05d}.txt"; dest = outdir / name
        if done.get(name) == "ok" and dest.exists() and dest.stat().st_size > 0:
            continue
        if ram_used_pct() > args.ram_tran:
            print(f"DUNG-RAM {ram_used_pct():.1f}% > {args.ram_tran}% tai chuong {i}")
            ckpt.write_text(json.dumps(done)); return 4
        for attempt in range(3):  # lần đầu + tối đa 2 thử lại
            try:
                if url.startswith("file://"):
                    data = Path(url[7:]).read_bytes()
                else:
                    req = urllib.request.Request(url, headers={"User-Agent": "nha-cao-sach/1.0"})
                    data = urllib.request.urlopen(req, timeout=30).read()
                if not data.strip():
                    raise ValueError("rong")
                dest.write_bytes(data); done[name] = "ok"; break
            except Exception as e:
                if attempt == 2:
                    done[name] = f"loi:{e}"; print(f"LOI {name}: {e}")
                time.sleep(args.delay)
        ckpt.write_text(json.dumps(done))
        time.sleep(args.delay)
    ok = sum(1 for v in done.values() if v == "ok")
    print(f"TAI {ok}/{len(urls)} chuong -> {outdir}")
    return 0 if ok == len(urls) else 5

def cmd_kiem(args):
    """Kiểm đếm chương + SHA-256 từng file + MANIFEST + hash file gộp."""
    d = Path(args.dir)
    files = sorted(p for p in d.glob("chuong-*.txt"))
    rows, empty = [], []
    merged = hashlib.sha256()
    for p in files:
        data = p.read_bytes(); merged.update(data)
        if not data.strip(): empty.append(p.name)
        rows.append({"file": p.name, "bytes": len(data), "sha256": hashlib.sha256(data).hexdigest()})
    report = {"so_chuong": len(files), "ky_vong": args.ky_vong, "rong": empty,
              "sha256_gop": merged.hexdigest(), "files": rows,
              "dat": (not empty) and (args.ky_vong is None or len(files) == args.ky_vong)}
    (d / "MANIFEST.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({k: report[k] for k in ("so_chuong", "ky_vong", "rong", "sha256_gop", "dat")}, ensure_ascii=False))
    return 0 if report["dat"] else 6

def load_pin():
    return json.loads((Path(__file__).parent / "fanqie-pin.json").read_text(encoding="utf-8"))

def cmd_fanqie_tai(args):
    """Tải asset Fanqie đã ghim từ Releases chính thức + đối chiếu SHA-256.
    CẢNH BÁO: unsigned, repo không giấy phép — chỉ nội bộ, không phân phối,
    không đăng nhập tài khoản chính vào app."""
    pin = load_pin(); asset = pin["asset_linux_amd64_appimage"]
    dest = Path(args.out) / asset["name"]; dest.parent.mkdir(parents=True, exist_ok=True)
    if not dest.exists():
        print(f"Tai {asset['url']}")
        urllib.request.urlretrieve(asset["url"], dest)
    got = sha256_file(dest)
    ok = got == asset["sha256"]
    print(f"Fanqie {pin['version']} sha256={got} khop_ghim={ok}")
    if ok: dest.chmod(0o755)
    return 0 if ok else 7

def cmd_fanqie_kiem(args):
    """Đối chiếu kết quả Fanqie xuất ra (TXT/EPUB): đếm chương, hash, manifest."""
    p = Path(args.file)
    if p.suffix.lower() == ".epub":
        import zipfile
        with zipfile.ZipFile(p) as z:
            names = [n for n in z.namelist() if n.lower().endswith((".xhtml", ".html"))]
        count = len(names)
    else:
        text = p.read_text(encoding="utf-8", errors="ignore")
        count = len(re.findall(r"(?m)^\s*(?:第[0-9一二三四五六七八九十百千]+[章回]|Chương\s+\d+)", text))
    report = {"file": p.name, "bytes": p.stat().st_size, "sha256": sha256_file(p),
              "so_chuong_dem": count, "ky_vong": args.ky_vong,
              "dat": args.ky_vong is None or count == args.ky_vong}
    print(json.dumps(report, ensure_ascii=False))
    return 0 if report["dat"] else 6

def main():
    ap = argparse.ArgumentParser(description=__doc__)
    sub = ap.add_subparsers(dest="cmd", required=True)
    p = sub.add_parser("neo"); p.add_argument("--job", required=True); p.add_argument("--candidates", required=True); p.add_argument("--out", default="neo.json"); p.set_defaults(f=cmd_neo)
    p = sub.add_parser("tai"); p.add_argument("--neo", required=True); p.add_argument("--urls", required=True); p.add_argument("--out", required=True); p.add_argument("--delay", type=float, default=1.0); p.add_argument("--ram-tran", type=float, default=75.0); p.set_defaults(f=cmd_tai)
    p = sub.add_parser("kiem"); p.add_argument("--dir", required=True); p.add_argument("--ky-vong", type=int); p.set_defaults(f=cmd_kiem)
    p = sub.add_parser("fanqie-tai"); p.add_argument("--out", default="fanqie"); p.set_defaults(f=cmd_fanqie_tai)
    p = sub.add_parser("fanqie-kiem"); p.add_argument("--file", required=True); p.add_argument("--ky-vong", type=int); p.set_defaults(f=cmd_fanqie_kiem)
    args = ap.parse_args()
    sys.exit(args.f(args))

if __name__ == "__main__":
    main()

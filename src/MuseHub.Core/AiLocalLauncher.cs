// Module lõi tái dùng từ bản cũ (AiLocalLauncher.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
namespace MuseHub.Core;

// V34: tích hợp AI Local vào Hub — nút Bật Hermes/n8n tự chạy logic gói v2
// (bật Hermes gateway 8642, Docker/n8n 5678, chờ cổng 60 giây, đăng ký lịch
// giám sát 5 phút chuông 15/30/45), không tải/giải nén gói rời nữa.
public static class AiLocalLauncher
{
    public const int HermesPort = 8642;
    public const int N8nPort = 5678;
    public const int WaitSeconds = 60;
    public const int PollSeconds = 5;
    public const string TaskName = "AI-Local-Phat-Lenh";
    public const string ScriptFileName = "phat-lenh-tram.py";
    public const string StateFileName = "trang-thai-phat-lenh.json";

    public static string Dir(string dataDir) => Path.Combine(dataDir, "ai-local");
    public static string ScriptPath(string dataDir) => Path.Combine(Dir(dataDir), ScriptFileName);
    public static string StatePath(string dataDir) => Path.Combine(Dir(dataDir), StateFileName);

    public static string StatusLine(bool hermesOpen, bool n8nOpen) =>
        $"Hermes {HermesPort}={(hermesOpen ? "MỞ" : "ĐÓNG")} · n8n {N8nPort}={(n8nOpen ? "MỞ" : "ĐÓNG")}";

    public static bool AllOpen(bool hermesOpen, bool n8nOpen) => hermesOpen && n8nOpen;

    // Kết quả kiểm cổng hiện rõ kèm giờ (1.1.1): bấm Kiểm cổng phải thấy đổi,
    // không chỉ cập nhật thầm dòng trạng thái như 1.1.0.
    public static string DescribeCheck(bool hermesOpen, bool n8nOpen, DateTime at) =>
        $"Kiểm cổng lúc {at:HH:mm:ss} — Hermes 8642: {(hermesOpen ? "MỞ" : "ĐÓNG")} · " +
        $"n8n 5678: {(n8nOpen ? "MỞ" : "ĐÓNG")}." +
        (hermesOpen ? " Chat @local dùng được."
                    : " Hermes chưa mở API: bấm Bật Hermes/n8n (Hub ghi .env 2 đường + khởi động lại gateway, chờ tối đa 60 giây).");

    // Lệnh PowerShell bật Hermes gateway nếu cổng 8642 chưa nghe (cửa sổ thu nhỏ, giữ chạy nền).
    public static string HermesStartCommand() =>
        "if(-not (Get-NetTCPConnection -LocalPort 8642 -State Listen -ErrorAction SilentlyContinue))" +
        "{ Start-Process hermes -ArgumentList 'gateway' -WindowStyle Minimized }";

    // Gateway đang chạy mà 8642 đóng = API chưa bật trong .env: phải khởi động lại
    // gateway sau khi ghi .env mới cổng mở. Chỉ chạy khi 8642 đóng.
    // 1.1.1: lệnh này là PowerShell, vỏ phải chạy bằng powershell.exe (1.1.0 chạy
    // qua cmd.exe nên hỏng im lặng). In mốc ASCII để vỏ hiện kết quả/lỗi rõ.
    public static string HermesRestartCommand() =>
        "$ErrorActionPreference='Continue';" +
        "if(Get-NetTCPConnection -LocalPort 8642 -State Listen -ErrorAction SilentlyContinue)" +
        "{ Write-Output 'HERMES_ALREADY_OPEN'; exit 0 };" +
        "$h=Get-Command hermes -ErrorAction SilentlyContinue;" +
        "if(-not $h){ foreach($p in @((Join-Path $env:LOCALAPPDATA 'hermes\\hermes.exe')," +
        "(Join-Path $env:USERPROFILE '.hermes\\hermes.exe')," +
        "(Join-Path $env:LOCALAPPDATA 'Programs\\hermes\\hermes.exe')))" +
        "{ if(Test-Path $p){ $h=[pscustomobject]@{Source=$p}; break } } };" +
        "if(-not $h){ Write-Output 'HERMES_NOT_FOUND'; exit 2 };" +
        "Write-Output ('HERMES_EXE=' + $h.Source);" +
        "try { $j=Start-Job -ScriptBlock { param($e) & $e gateway stop 2>$null } -ArgumentList $h.Source;" +
        " Wait-Job $j -Timeout 15 | Out-Null; Remove-Job $j -Force -ErrorAction SilentlyContinue } catch {};" +
        "Start-Sleep 2;" +
        "Start-Process -FilePath $h.Source -ArgumentList 'gateway' -WindowStyle Minimized;" +
        "Write-Output 'HERMES_RESTART_SENT'";

    // --- .env Hermes: API_SERVER_ENABLED/KEY/HOST/PORT đúng chuẩn Hermes API Server ---
    public static string? ParseEnvKey(string? envText)
    {
        if (string.IsNullOrEmpty(envText)) return null;
        foreach (var line in envText.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith("API_SERVER_KEY=", StringComparison.OrdinalIgnoreCase))
            {
                var v = t["API_SERVER_KEY=".Length..].Trim().Trim('"', '\'');
                return v.Length > 0 ? v : null;
            }
        }
        return null;
    }

    // Giữ mọi dòng khác, thay 4 dòng API_SERVER_*.
    public static string MergeEnv(string? existing, string key)
    {
        var lines = new List<string>();
        foreach (var line in (existing ?? "").Split('\n'))
        {
            var t = line.TrimEnd('\r');
            var u = t.TrimStart();
            if (u.StartsWith("API_SERVER_ENABLED=", StringComparison.OrdinalIgnoreCase) ||
                u.StartsWith("API_SERVER_KEY=", StringComparison.OrdinalIgnoreCase) ||
                u.StartsWith("API_SERVER_HOST=", StringComparison.OrdinalIgnoreCase) ||
                u.StartsWith("API_SERVER_PORT=", StringComparison.OrdinalIgnoreCase)) continue;
            if (t.Trim().Length > 0) lines.Add(t);
        }
        lines.Add("API_SERVER_ENABLED=true");
        lines.Add($"API_SERVER_KEY={key}");
        lines.Add("API_SERVER_HOST=127.0.0.1");
        lines.Add("API_SERVER_PORT=8642");
        return string.Join("\n", lines) + "\n";
    }

    public static string GenerateKey() =>
        Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    // Ghi %USERPROFILE%\.hermes\.env (sao lưu .bak-<giờ> trước sửa, không xoá dữ liệu).
    // Khóa: ưu tiên khóa đã có trong .env, rồi khóa settings Hub, cuối cùng sinh mới.
    // Trả khóa dùng chung .env + settings để Hub chat thẳng được ngay.
    public static string EnsureHermesEnv(string userProfile, string? settingsKey)
    {
        // Hermes Windows thật đọc %LOCALAPPDATA%\hermes\.env (doctor 22/12/2026);
        // bản cũ ghi %USERPROFILE%\.hermes\.env nên cổng 8642 không mở.
        var dirs = new[]
        {
            Path.Combine(userProfile, "AppData", "Local", "hermes"),
            Path.Combine(userProfile, ".hermes"),
        };
        string? existing = null;
        foreach (var d in dirs)
        {
            var f = Path.Combine(d, ".env");
            if (File.Exists(f)) { existing = File.ReadAllText(f); break; }
        }
        var key = ParseEnvKey(existing)
                  ?? (string.IsNullOrWhiteSpace(settingsKey) ? GenerateKey() : settingsKey.Trim());
        foreach (var dir in dirs)
        {
            Directory.CreateDirectory(dir);
            var envFile = Path.Combine(dir, ".env");
            var cur = File.Exists(envFile) ? File.ReadAllText(envFile) : null;
            var merged = MergeEnv(cur, key);
            if (!string.Equals(cur, merged, StringComparison.Ordinal))
            {
                if (cur is not null)
                    File.Copy(envFile, envFile + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"), overwrite: true);
                File.WriteAllText(envFile, merged);
            }
        }
        return key;
    }


    // 1.1.2: chẩn đoán thật — status -> restart -> status, thu stdout/stderr,
    // hiện đường hermes/HERMES_HOME/.env (khóa chỉ độ dài, không in giá trị).
    public static string HermesDiagnoseCommand() =>
        "$ErrorActionPreference='Continue';" +
        "Write-Output ('HERMES_HOME=' + $env:HERMES_HOME);" +
        "foreach($f in @((Join-Path $env:LOCALAPPDATA 'hermes\\.env'),(Join-Path $env:USERPROFILE '.hermes\\.env')))" +
        "{ if(Test-Path $f){ $k=(Select-String -Path $f -Pattern '^API_SERVER_KEY=(.*)$').Matches.Groups[1].Value;" +
        " $e=(Select-String -Path $f -Pattern '^API_SERVER_ENABLED=(.*)$').Matches.Groups[1].Value;" +
        " Write-Output ('ENV ' + $f + ' ENABLED=' + $e + ' KEY_LEN=' + $k.Length) }" +
        " else { Write-Output ('ENV_THIEU ' + $f) } };" +
        "$h=Get-Command hermes -ErrorAction SilentlyContinue;" +
        "if(-not $h){ foreach($p in @((Join-Path $env:LOCALAPPDATA 'hermes\\hermes.exe')," +
        "(Join-Path $env:USERPROFILE '.hermes\\hermes.exe')," +
        "(Join-Path $env:LOCALAPPDATA 'Programs\\hermes\\hermes.exe')))" +
        "{ if(Test-Path $p){ $h=[pscustomobject]@{Source=$p}; break } } };" +
        "if(-not $h){ Write-Output 'HERMES_NOT_FOUND'; exit 2 };" +
        "Write-Output ('HERMES_EXE=' + $h.Source);" +
        "Write-Output '--- gateway status (truoc) ---';" +
        "& $h.Source gateway status 2>&1 | ForEach-Object { Write-Output $_ };" +
        "Write-Output ('STATUS_TRUOC_EXIT=' + $LASTEXITCODE);" +
        "Write-Output '--- gateway restart ---';" +
        "& $h.Source gateway restart 2>&1 | ForEach-Object { Write-Output $_ };" +
        "Write-Output ('RESTART_EXIT=' + $LASTEXITCODE);" +
        "Start-Sleep 3;" +
        "Write-Output '--- gateway status (sau) ---';" +
        "& $h.Source gateway status 2>&1 | ForEach-Object { Write-Output $_ };" +
        "Write-Output ('STATUS_SAU_EXIT=' + $LASTEXITCODE);" +
        "foreach($lg in @((Join-Path $env:LOCALAPPDATA 'hermes\\logs\\gateway.log')," +
        "(Join-Path $env:USERPROFILE '.hermes\\logs\\gateway.log')))" +
        "{ if(Test-Path $lg){ Write-Output ('LOG ' + $lg);" +
        " Get-Content $lg -Tail 15 | ForEach-Object { Write-Output $_ } } };" +
        "Write-Output 'HERMES_DIAGNOSE_DONE'";

    public static string MaskSecrets(string text, string? key) =>
        string.IsNullOrEmpty(key) ? text : text.Replace(key, "***");

    public static string LogPath(string dataDir) => Path.Combine(Dir(dataDir), "ai-local.log");
    public static void AppendLog(string dataDir, string text)
    {
        try { Directory.CreateDirectory(Dir(dataDir));
              File.AppendAllText(LogPath(dataDir),
                  DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + "\n"); }
        catch { }
    }

    // Lệnh PowerShell bật Docker Desktop + container n8n nếu cổng 5678 chưa nghe.
    public static string N8nStartCommand() =>
        "$ErrorActionPreference='Continue';" +
        "if(Get-NetTCPConnection -LocalPort 5678 -State Listen -ErrorAction SilentlyContinue)" +
        "{ Write-Output 'N8N_ALREADY_OPEN'; exit 0 };" +
        "Start-Process 'C:\\Program Files\\Docker\\Docker\\Docker Desktop.exe' -ErrorAction SilentlyContinue;" +
        "Start-Sleep 10; docker start n8n;" +
        "Write-Output 'N8N_START_SENT'";

    // Đăng ký lịch giám sát 5 phút chạy script cơ học 0 Bee (chuông 15/30/45 trong script).
    // 1.1.30: chạy thẳng schtasks.exe bằng ArgumentList, không qua cmd.exe /c
    // (dấu ngoặc đường dẫn qua cmd dễ vỡ; handler cũ không bọc lỗi nên bấm
    // chuông có thể làm sập/thoát app, lại báo thành công trước khi kiểm mã thoát).
    public static string[] MonitorTaskArgs(string scriptPath) => new[]
    {
        "/Create", "/TN", TaskName,
        "/TR", $"python \"{scriptPath}\"",
        "/SC", "MINUTE", "/MO", "5", "/F",
    };
    public static string DescribeMonitorResult(int exitCode, string? output)
    {
        var detail = (output ?? "").Trim().Replace("\r", " ").Replace("\n", " · ");
        if (detail.Length > 300) detail = detail[..300];
        return exitCode == 0
            ? "Đã đăng ký lịch phát lệnh/giám sát 5 phút, script cơ học 0 lượt Bee, chuông 15/30/45."
              + (detail.Length > 0 ? " " + detail : "")
            : $"Đăng ký lịch chuông 15/30/45 chưa được (schtasks thoát mã {exitCode})"
              + (detail.Length > 0 ? ": " + detail : "")
              + " — Hub vẫn chạy, không thoát.";
    }

    // Script giám sát nhúng trong exe, Hub tự ghi ra data\ai-local khi bấm nút.
    public const string MonitorScript = """
        #!/usr/bin/env python3
        # AI Local phat lenh tram tu dong - co hoc 0 Bee (nhung trong Muse Hub v34)
        import json,pathlib,datetime,socket
        BASE=pathlib.Path(__file__).parent
        STATE=BASE/"trang-thai-phat-lenh.json"
        def now(): return datetime.datetime.now().isoformat(timespec="seconds")
        def load():
            try: return json.loads(STATE.read_text(encoding="utf-8"))
            except Exception: return {"lenh":[]}
        def save(s): STATE.write_text(json.dumps(s,ensure_ascii=False,indent=2),encoding="utf-8")
        def check_port(port):
            s=socket.socket(); s.settimeout(2)
            try: return s.connect_ex(("127.0.0.1",port))==0
            finally: s.close()
        def main():
            s=load()
            print(f"[{now()}] Hermes 8642={'MO' if check_port(8642) else 'DONG'} n8n 5678={'MO' if check_port(5678) else 'DONG'}")
            for l in s.get("lenh",[]):
                age=(datetime.datetime.now()-datetime.datetime.fromisoformat(l["gui"])).total_seconds()/60
                if l["trang_thai"]=="cho CLAIM" and age>=15 and not l.get("nhac15"):
                    l["nhac15"]=now(); print(f"CHUONG 15: {l['id']} @{l['tram']} chua CLAIM")
                if l["trang_thai"]=="cho CLAIM" and age>=30 and not l.get("truot30"):
                    l["truot30"]=now(); l["trang_thai"]="truot du phong"; print(f"CHUONG 30: {l['id']} truot du phong")
                if age>=45 and l["trang_thai"] not in ("xong","huy"):
                    l["trang_thai"]="huy"; print(f"CHUONG 45: {l['id']} tu huy bao Quan gia")
            save(s)
        if __name__=="__main__": main()
        """;

    public const string InitialState = "{\n  \"lenh\": []\n}\n";

    // Ghi script + trạng thái vào data\ai-local (không ghi đè trạng thái đã có).
    public static string EnsureFiles(string dataDir)
    {
        Directory.CreateDirectory(Dir(dataDir));
        File.WriteAllText(ScriptPath(dataDir), MonitorScript);
        if (!File.Exists(StatePath(dataDir))) File.WriteAllText(StatePath(dataDir), InitialState);
        return ScriptPath(dataDir);
    }
}

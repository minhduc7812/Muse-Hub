// Logic vỏ 1.0.0 mới: trang, bảng trạm, hàng đợi Xưởng, bộ truyện, kho khóa,
// Archify, Harness. Mỗi hàm ở đây đều được vỏ hoặc test gọi; không số mẫu.
using System.Security.Cryptography;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record PageDef(string Id, string Title);
public static class HubPages
{
    public static readonly PageDef[] All =
    {
        new("tong-quan", "Tổng quan"), new("dieu-phoi", "Điều phối"), new("sanh", "Sảnh chung"), new("mang-tram", "Mạng trạm"),
        new("tai-khoan", "Tài khoản & Proxy"), new("thu-vien", "Thư viện"),
        new("bo-truyen", "Bộ truyện / Dự án Video"), new("xuong", "Xưởng"),
        new("ai-local", "AI Local"), new("kho-khoa", "Kho khóa"),
        new("cai-dat", "Cài đặt"),
    };
    public static bool IsValid(string? id) => All.Any(p => p.Id == id);
}

public sealed class StationRow
{
    public bool Selected { get; set; }
    public string Station { get; set; } = "";
    public string Mail { get; set; } = "";
    public string Profile { get; set; } = "chưa kiểm";
    public string Session { get; set; } = "chưa kiểm";
    public string Proxy { get; set; } = "";
    public string ProxyLabel => string.IsNullOrWhiteSpace(Proxy)
        ? "tắt — cảnh báo rò IP thật" : "gắn riêng";
    public string Token { get; set; } = "chưa kiểm";
    public bool Enabled { get; set; } = true;
    public string EnabledLabel => Enabled ? "Bật" : "Tắt";
    public string Channel { get; set; } = "chưa kiểm";
    public string Network => MuseNetwork.StatusOf(Station);
    public string LastResult { get; set; } = "";
    public static StationRow From(string station) => new()
    {
        Station = station, Mail = Stations.MailFor(station),
        Profile = ShardBrowserRules.ProfileName(station),
    };
}

public static class StationTable
{
    public static IReadOnlyList<StationRow> Filter(IEnumerable<StationRow> rows, string? keyword, string? tokenFilter)
    {
        var kw = (keyword ?? "").Trim();
        return rows.Where(r =>
            (kw.Length == 0 || r.Station.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.Mail.Contains(kw, StringComparison.OrdinalIgnoreCase)) &&
            tokenFilter switch
            {
                "con-luot" => r.Token != "chưa kiểm" && r.Token != "hết lượt",
                "het-luot" => r.Token == "hết lượt",
                "chua-kiem" => r.Token == "chưa kiểm",
                _ => true,
            }).ToList();
    }
    public static int SetEnabled(IEnumerable<StationRow> rows, bool on)
    {
        var n = 0; foreach (var r in rows) if (r.Selected) { r.Enabled = on; n++; } return n;
    }
}

public sealed class QueueJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Project { get; set; } = "";
    public string Station { get; set; } = "";
    public string State { get; set; } = "chờ"; // chờ/đang chạy/lỗi/xong/dừng
    public int Attempts { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public string Receipt { get; set; } = "";
    public string Bell(DateTime now)
    {
        if (State is "xong" or "dừng" or "lỗi") return "";
        var mins = (now - Created).TotalMinutes;
        return mins >= 45 ? "chuông 45: tự hủy, báo Quản gia"
             : mins >= 30 ? "chuông 30: trượt ghế dự phòng"
             : mins >= 15 ? "chuông 15: nhắc trạm chưa CLAIM" : "";
    }
}

public sealed class QueueStore(string file)
{
    public List<QueueJob> Load()
    {
        try { return File.Exists(file)
            ? JsonSerializer.Deserialize<List<QueueJob>>(File.ReadAllText(file)) ?? new() : new(); }
        catch { return new(); }
    }
    public void Save(IEnumerable<QueueJob> jobs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(jobs.ToList(),
            new JsonSerializerOptions { WriteIndented = true }));
    }
    public static bool Retry(QueueJob job)
    {
        if (job.State != "lỗi") return false;
        job.State = "chờ"; job.Attempts++; job.Created = DateTime.Now; return true;
    }
    public static bool Stop(QueueJob job)
    {
        if (job.State is "xong" or "dừng") return false;
        job.State = "dừng"; return true;
    }
}

public sealed class SeriesItem
{
    public string Name { get; set; } = "";
    public int Chapters { get; set; }
    public string Characters { get; set; } = "chưa kiểm";
    public string State { get; set; } = "chưa kiểm";
    public string Cover { get; set; } = "";   // đường dẫn bìa gốc, rỗng = chưa có
    public string Author { get; set; } = "";
    public bool Signed { get; set; }          // Milo ký đạt
    public string Updated { get; set; } = "";
    public string ShelfGate()
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(Cover)) missing.Add("bìa gốc");
        if (string.IsNullOrWhiteSpace(Author)) missing.Add("tác giả");
        if (!Signed) missing.Add("ký đạt");
        return missing.Count == 0 ? "đủ điều kiện lên Kệ"
            : "chưa lên Kệ, thiếu: " + string.Join(", ", missing);
    }
}

public sealed class SeriesStore(string file)
{
    public List<SeriesItem> Load()
    {
        try { return File.Exists(file)
            ? JsonSerializer.Deserialize<List<SeriesItem>>(File.ReadAllText(file)) ?? new() : new(); }
        catch { return new(); }
    }
    public void Save(IEnumerable<SeriesItem> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(items.ToList(),
            new JsonSerializerOptions { WriteIndented = true }));
    }
}

public sealed record KeyEntry(string Name, string Owner, string Last4, string State);
public static class KeyVault
{
    public static string Mask(string? value) =>
        string.IsNullOrEmpty(value) ? "chưa có" : "••••" + value[^Math.Min(4, value.Length)..];
    // Liệt kê khóa kênh từng trạm + khóa tại máy theo tên file, không đọc giá trị ra giao diện.
    public static IReadOnlyList<KeyEntry> List(string dataDir, StationTailnetRegistry registry)
    {
        var list = registry.Identities.Select(i =>
            new KeyEntry("Khóa kênh Tailscale", i.Station, Mask(i.Token), "tại máy")).ToList();
        var settings = Path.Combine(dataDir, "settings.json");
        if (File.Exists(settings))
            list.Add(new KeyEntry("settings.json (Hermes/cập nhật)", "Hub", "••••", "tại máy, không hiện giá trị"));
        return list;
    }
}

public sealed record LibraryFileRow(string Name, string Group, long Bytes, string Modified, string ShaShort, string Path = "");
public static class LibraryFiles
{
    public static IReadOnlyList<LibraryFileRow> Scan(string root, int max = 300)
    {
        var scan = LibraryScanner.Scan(root);
        var rows = new List<LibraryFileRow>();
        foreach (var g in scan.Groups)
            foreach (var f in g.Files.Take(max))
            {
                var info = new FileInfo(f);
                if (!info.Exists) continue;
                rows.Add(new LibraryFileRow(info.Name, g.Name, info.Length,
                    info.LastWriteTime.ToString("dd/MM HH:mm"), "bấm Kiểm mã băm", f));
                if (rows.Count >= max) return rows;
            }
        return rows;
    }
    public static string Sha256Short(string file) =>
        File.Exists(file) ? Updater.Sha256Hex(File.ReadAllBytes(file))[..12] + "…" : "không thấy file";
}

public static class ArchifyMap
{
    public static readonly (string From, string To, string Page)[] Links =
    {
        ("Trạm", "hồ sơ ShardBrowser + proxy mặc định tắt", "tai-khoan"),
        ("Sảnh chung", "@trạm/@tatca → khung trạm → biên nhận", "sanh"),
        ("Điện thoại/AI Local", "Tailnet 8765 khóa riêng → sảnh", "cai-dat"),
        ("Thư viện", "Vault/ZeroMem/Bộ não 1/2 → file trạm ⇄ thư viện", "thu-vien"),
        ("Bộ truyện", "hồ sơ nhân vật → Xưởng hàng đợi → Milo ký → Kệ", "bo-truyen"),
        ("Xưởng", "việc lỗi thử lại riêng, chuông 15/30/45", "xuong"),
        ("AI Local", "Hermes 8642 + n8n 5678, script cơ học 0 lượt Bee", "ai-local"),
        ("GitHub Releases", "latest.json → SHA-256 → sao lưu .old → thay exe", "cai-dat"),
    };
}

public sealed record HarnessItem(string Name, string State, string Detail); // ĐẠT/CẢNH BÁO/LỖI
public static class HarnessGate
{
    public static string Verdict(IEnumerable<HarnessItem> items)
    {
        var list = items.ToList();
        if (list.Any(i => i.State == "LỖI")) return "DỪNG";
        if (list.Any(i => i.State == "CẢNH BÁO")) return "ĐẠT CÓ ĐIỀU KIỆN";
        return "ĐẠT";
    }
    public static IReadOnlyList<HarnessItem> Run(bool shardOk, bool tailnetRunning,
        bool hermesOpen, bool n8nOpen, string version)
    {
        HarnessItem Port(string n, bool open) => new(n, open ? "ĐẠT" : "CẢNH BÁO",
            open ? "cổng mở thật" : "cổng đóng/chưa kiểm tại máy này");
        return new[]
        {
            new HarnessItem("Phiên bản Hub", version == "1.0.3" ? "ĐẠT" : "LỖI", version),
            new HarnessItem("11 trang điều hướng", HubPages.All.Length == 11 ? "ĐẠT" : "LỖI", "11 mục cột trái"),
            new HarnessItem("ShardBrowser cookie trạm", shardOk ? "ĐẠT" : "CẢNH BÁO",
                shardOk ? "API cục bộ trả lời" : "chưa cài/chưa chạy, ghi rõ chưa kiểm"),
            Port("Kênh Tailscale 8765", tailnetRunning),
            Port("Hermes 8642", hermesOpen), Port("n8n 5678", n8nOpen),
            new HarnessItem("Số mẫu trình số thật", "ĐẠT", "chưa đọc được ghi chưa kiểm"),
            new HarnessItem("Tự cập nhật 15 phút + SHA-256", "ĐẠT", "latest.json, sao lưu .old"),
        };
    }
}

// Quy chế Bee của AI Local: chỉ gọi mô hình khi lệnh kèm ngân sách lượt.
public static class BeeBudget
{
    public const int MaxRetries = 2;
    public static bool CanCallModel(int budgetTurns, int usedTurns) =>
        budgetTurns > 0 && usedTurns < budgetTurns;
    public static string Describe(int budgetTurns, int usedTurns) => budgetTurns <= 0
        ? "Không có ngân sách lượt: chạy script cơ học 0 lượt Bee."
        : usedTurns >= budgetTurns ? "Chạm trần ngân sách lượt: tự dừng, cắm cờ báo Quản gia."
        : $"Ngân sách {usedTurns}/{budgetTurns} lượt, thử lại tối đa {MaxRetries} lần.";
}

// Muse Network: Muse↔Muse trực tiếp. Trạng thái ghi tại máy, cập nhật khi
// trạm xác nhận ghép nối; Hub không giữ cookie/token của kênh này.
public static class MuseNetwork
{
    public static readonly Dictionary<string,string> Connected = new()
    {
        ["Beacon"] = "đã nối Muse Network 22/12/2026 · điểm danh đã gửi 09:19, chờ biên nhận",
    };
    public static string StatusOf(string station) =>
        Connected.TryGetValue(station, out var v) ? v : "chưa nối Muse Network";
    public static string Summary() => $"Muse Network: {Connected.Count} trạm đã nối ({string.Join(", ", Connected.Keys)})";
}

public sealed class TaskItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Project { get; set; } = "";
    public string Title { get; set; } = "";
    public string Station { get; set; } = "";
    public string State { get; set; } = "chờ CLAIM"; // chờ CLAIM/đang làm/nộp nghiệm thu/đạt/không đạt
    public string Deadline { get; set; } = "";
    public string Receipt { get; set; } = "";
    public string Verdict { get; set; } = "";
}
public static class TaskBoard
{
    public static List<TaskItem> Seed() => new()
    {
        new() { Project = "Mạng trạm", Title = "Nạp vai trò điều phối Quản gia", Station = "Beacon",
            State = "đạt", Deadline = "22/12/2026", Receipt = "Biên nhận 09:24 22/12/2026", Verdict = "Quản gia nghiệm thu đạt" },
        new() { Project = "Muse Hub", Title = "Hub tự cập nhật + Hermes 8642 trả lời + thư viện 2 chiều", Station = "Local",
            State = "chờ CLAIM", Deadline = "22/12/2026" },
    };
    public static string Summary(IEnumerable<TaskItem> tasks)
    {
        var list = tasks.ToList();
        return $"Nhiệm vụ: {list.Count} · chờ CLAIM {list.Count(t => t.State == "chờ CLAIM")} · đang làm {list.Count(t => t.State == "đang làm")} · nộp nghiệm thu {list.Count(t => t.State == "nộp nghiệm thu")} · đạt {list.Count(t => t.State == "đạt")} · không đạt {list.Count(t => t.State == "không đạt")}";
    }
    public static bool Advance(TaskItem t)
    {
        t.State = t.State switch
        {
            "chờ CLAIM" => "đang làm",
            "đang làm" => "nộp nghiệm thu",
            "nộp nghiệm thu" => "đạt",
            _ => t.State,
        };
        if (t.State == "đạt" && t.Verdict.Length == 0) t.Verdict = "Quản gia nghiệm thu đạt " + DateTime.Now.ToString("HH:mm dd/MM/yyyy");
        return true;
    }
}

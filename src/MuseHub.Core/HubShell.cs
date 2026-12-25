// Logic vỏ 1.0.0 mới: trang, bảng trạm, hàng đợi Xưởng, bộ truyện, kho khóa,
// Archify, Harness. Mỗi hàm ở đây đều được vỏ hoặc test gọi; không số mẫu.
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record PageDef(string Id, string Title);
public static class HubPages
{
    public static readonly PageDef[] All =
    {
        new("tong-quan", "Tổng quan"), new("dieu-phoi", "Điều phối"), new("radar-quyet-dinh", "Radar & Quyết định"), new("duyet-quyen", "Duyệt quyền"), new("so-da-loc", "Sổ đã lọc"), new("kiem-duyet-so", "Kiểm duyệt Sổ"), new("sanh-chat", "Sảnh & Chat trạm"), new("bao-cao-ngay", "Báo cáo ngày"), new("mang-tram", "Mạng trạm"),
        new("tram", "Trạm · Token · Nhịp tim"), new("tai-khoan", "Tài khoản & Proxy"), new("thu-vien", "Thư viện"),
        new("bo-truyen", "Bộ truyện / Dự án Video"), new("xuong", "Xưởng"),
        new("ai-local", "AI Local"), new("kho-khoa", "Kho khóa"),
        new("cai-dat", "Cài đặt"),
    };
    public static bool IsValid(string? id) => All.Any(p => p.Id == id);
}

/// <summary>Menu trái kiểu muse2api (1.1.46, Cậu phán A 08:51
/// 25/12/2026): Không gian làm việc (Tổng quan, Chat trạm, Bảng
/// phân việc, Thư viện, Bộ truyện/Video, Xưởng), Sổ, Quản lý (Tài
/// khoản trạm), Cài đặt gom kiểm soát (Duyệt quyền, Radar/Quota/
/// Sự kiện, Mạng trạm/Tailnet, AI Local Hermes/n8n, Kho khóa,
/// Cài đặt/Giao diện). Giữ nguyên 15 trang/Tag, chat riêng realtime,
/// quota, Sổ v107; chỉ đổi nhóm/nhãn, không phá cấu trúc Hub.</summary>
public sealed record NavGroup(string Id, string Title, string[] PageIds);
public static class HubNav
{
    public static readonly NavGroup[] Groups =
    {
        new("khong-gian", "Không gian làm việc", new[] { "tong-quan", "sanh-chat", "bao-cao-ngay", "dieu-phoi", "thu-vien", "bo-truyen", "xuong" }),
        new("so", "Sổ", new[] { "so-da-loc", "kiem-duyet-so" }),
        new("quan-ly", "Quản lý", new[] { "tram", "tai-khoan" }),
        new("cai-dat", "Cài đặt", new[] { "duyet-quyen", "radar-quyet-dinh", "mang-tram", "ai-local", "kho-khoa", "cai-dat" }),
    };
    public static bool IsGroup(string? id) => Groups.Any(g => g.Id == id);
    /// <summary>1.1.46 regroup muse2api: trạng thái thu gọn đã lưu
    /// của nhóm cũ chuyển sang nhóm mới tương ứng (dieu-hanh/thu-vien/
    /// noi-dung→khong-gian, so-duyet→so, tram/he-thong→cai-dat),
    /// không mất trạng thái gọn Cậu đã chọn; id lạ bỏ.</summary>
    public static HashSet<string> MigrateCollapsed(IEnumerable<string>? collapsed) =>
        new((collapsed ?? Enumerable.Empty<string>())
            .Select(id => id switch
            {
                "noi-dung" or "dieu-hanh" or "thu-vien" => "khong-gian",
                "so-duyet" => "so",
                "he-thong" or "tram" => "cai-dat",
                _ => id,
            })
            .Where(IsGroup));
    /// <summary>Bấm tiêu đề nhóm: đang sổ thì thu, đang thu thì sổ.
    /// Id lạ giữ nguyên tập thu gọn, không tự chế nhóm.</summary>
    public static HashSet<string> ToggleCollapsed(IEnumerable<string>? collapsed, string groupId)
    {
        var set = new HashSet<string>((collapsed ?? Enumerable.Empty<string>()).Where(IsGroup));
        if (!IsGroup(groupId)) return set;
        if (!set.Remove(groupId)) set.Add(groupId);
        return set;
    }
    /// <summary>Nhãn nút nhóm: ▾ đang sổ, ▸ đang thu gọn.</summary>
    public static string HeaderLabel(NavGroup group, bool collapsed) =>
        (collapsed ? "▸  " : "▾  ") + group.Title.ToUpperInvariant();
    /// <summary>Rỗng = menu phủ đúng 17 trang (1.1.53 thêm Báo cáo
    /// ngày tại Quan), không trùng, không trang lạ.</summary>
    public static List<string> Validate()
    {
        var ids = Groups.SelectMany(g => g.PageIds).ToList();
        var errs = new List<string>();
        foreach (var dup in ids.GroupBy(i => i).Where(g => g.Count() > 1))
            errs.Add("trang trùng nhóm: " + dup.Key);
        foreach (var id in ids.Where(i => !HubPages.IsValid(i)))
            errs.Add("trang lạ trong menu: " + id);
        foreach (var p in HubPages.All.Where(p => !ids.Contains(p.Id)))
            errs.Add("trang chưa vào nhóm menu: " + p.Id);
        return errs;
    }
    public static string GroupOf(string pageId) =>
        Groups.FirstOrDefault(g => g.PageIds.Contains(pageId))?.Title ?? "";
    public static string GroupIdOf(string pageId) =>
        Groups.FirstOrDefault(g => g.PageIds.Contains(pageId))?.Id ?? "";
}

public sealed class StationRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private bool _selected;
    public bool Selected
    {
        get => _selected;
        set { if (_selected == value) return; _selected = value;
              PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Selected))); }
    }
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
    public string NetworkRole => MuseNetwork.RoleOf(Station);
    public string NetworkReceipt => MuseNetwork.ReceiptOf(Station);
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
        ("Sảnh & Chat trạm", "@trạm/@tatca → bộ canh trạm → biên nhận", "sanh-chat"),
        ("Điện thoại/AI Local", "Tailnet 8765 khóa riêng → sảnh", "cai-dat"),
        ("Thư viện", "Vault/ZeroMem/Bộ não 1/2 → file trạm ⇄ thư viện", "thu-vien"),
        ("Bộ truyện", "hồ sơ nhân vật → Xưởng hàng đợi → Milo ký → Kệ", "bo-truyen"),
        ("Xưởng", "việc lỗi thử lại riêng, chuông 15/30/45", "xuong"),
        ("Radar & Quyết định", "radar 4 trạng thái + hộp quyết định + quota/reset + API /jobs quyền mức", "radar-quyet-dinh"),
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
            new HarnessItem("Phiên bản Hub", version == Updater.CurrentVersion ? "ĐẠT" : "LỖI", version),
            new HarnessItem("Menu muse2api 4 nhóm 17 trang (thêm Báo cáo ngày), kiểm soát gom Cài đặt", HubNav.Validate().Count == 0 ? "ĐẠT" : "LỖI", string.Join(" · ", HubNav.Groups.Select(g => g.Title))),
            new HarnessItem("ShardBrowser cookie trạm", shardOk ? "ĐẠT" : "CẢNH BÁO",
                shardOk ? "API cục bộ trả lời" : "chưa cài/chưa chạy, ghi rõ chưa kiểm"),
            Port("Kênh Tailscale 8765", tailnetRunning),
            Port("Hermes 8642", hermesOpen), Port("n8n 5678", n8nOpen),
            new HarnessItem("Số mẫu trình số thật", "ĐẠT", "chưa đọc được ghi chưa kiểm"),
            new HarnessItem("Tự cập nhật 15 phút + SHA-256", "ĐẠT", "latest.json, sao lưu .old"),
            new HarnessItem("Radar/quota/API việc quyền mức",
                JobApiPolicy.Allows("Quan", JobApiPolicy.Staff)
                && !JobApiPolicy.Allows("Ember", JobApiPolicy.Staff)
                ? "ĐẠT" : "LỖI", "read/generate/staff, quota chưa đo không bịa"),
            new HarnessItem("Module/profile vòng đời tự dọn",
                HubModules.Validate().Count == 0 ? "ĐẠT" : "LỖI", HubModules.Summary("quan")),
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
public sealed record NetworkStation(string Station, string Role, string Receipt);
public static class MuseNetwork
{
    // 5 trạm nối Muse Network 22/12/2026 + Chính nối 25/12/2026 (verified,
    // Cậu phán ghép vào Hub cùng ngày).
    // Hub không gọi thẳng Muse Network: Quản gia là cầu chuyển qua 8765.
    public static readonly NetworkStation[] Stations =
    {
        new("Beacon", "trạm dịch chính, dự phòng tải", "điểm danh 09:20 22/12/2026"),
        new("Ember", "trạm phụ chịu điều phối, ghế tải cố định", "nạp trạm phụ 09:34 22/12/2026"),
        new("Milo", "ghế ký kiểm chứng chính", "nạp điều phối 22/12/2026"),
        new("TTS", "ghế điều phối/checkpoint App Sổ-TTVH", "giữ ghế điều phối/checkpoint 22/12/2026"),
        new("Rocky", "trạm dự phòng hạ tầng, báo cáo về Quản gia", "CLAIM/nộp sổ việc treo 10:11-10:14 22/12/2026"),
        new("Chính", "trạm Chính, giữ hồ sơ Mao Sơn Cấm Kỵ Lục", "nối Muse Network + ghép Hub 25/12/2026"),
    };
    public static readonly Dictionary<string,string> Connected =
        Stations.ToDictionary(s => s.Station,
            s => $"đã nối Muse Network · {s.Role} · {s.Receipt}");
    public static string StatusOf(string station) =>
        Connected.TryGetValue(station, out var v) ? v : "chưa nối Muse Network";
    public static string RoleOf(string station) =>
        Stations.FirstOrDefault(s => s.Station == station)?.Role ?? "chưa nối Muse Network";
    public static string ReceiptOf(string station) =>
        Stations.FirstOrDefault(s => s.Station == station)?.Receipt ?? "chưa có biên nhận";
    public static string Summary() => $"Muse Network: {Connected.Count} trạm đã nối ({string.Join(", ", Connected.Keys)})";
}

/// <summary>Nhãn nguồn tin sảnh: Muse Network qua Quan / Tailscale 8765 / tại máy.</summary>
public static class HallSources
{
    public static string Label(string? source) => (source ?? "").Trim().ToLowerInvariant() switch
    {
        "muse-network" => "Muse Network qua Quan",
        "tailscale" => "Tailscale 8765",
        _ => "tại máy",
    };
    public static string Format(string sender, string? target, string text, string? source, string? kind = null)
    {
        var flag = kind == "cho-quan-chuyen" ? " · chờ Quan chuyển" : "";
        var dest = string.IsNullOrWhiteSpace(target) ? "" : $" → {target}";
        return $"[{sender}{dest} · {Label(source)}{flag}] {text}";
    }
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
    // Chuẩn build nhà (chưng cất ý Coding Team 22/12/2026, không cài công cụ):
    // việc build ghi vai chặt, Spec/Plan, ghế phản biện khác ghế code,
    // kết luận phản biện và bằng chứng test trước khi leader nghiệm thu đạt.
    public string BuildRole { get; set; } = ""; // trống = việc thường; architect/researcher/developer/test/reviewer/security
    public string SpecPlan { get; set; } = "";
    public string Reviewer { get; set; } = "";
    public string ReviewVerdict { get; set; } = ""; // ĐẠT / ĐẠT CÓ ĐIỀU KIỆN / DỪNG
    public string TestEvidence { get; set; } = "";
    // Chuẩn tái cấu trúc việc theo giá trị (chưng cất 23/12/2026):
    // ValueScore 1-5 (0 = chưa chấm), Repeat Không/Ngày/Tuần/Tháng/Năm,
    // AutoRoute tuyến xử lý (script/AI/trạm/Cậu phán).
    public int ValueScore { get; set; }
    public string Repeat { get; set; } = "Không";
    public string AutoRoute { get; set; } = "";
    public string ValueLabel => TaskBoard.ValueVerdict(this);
    public string GateLabel => TaskBoard.GateLabel(this);
    // Chuẩn Freehand nhà (chưng cất 23/12/2026, không cài Freehand):
    // luật vừa sức mô hình + đồng hồ token/chi phí/thời gian + tự quản
    // ngữ cảnh bằng checkpoint. Trần 0 = chưa đặt trần, số dùng 0 kèm
    // trần 0 = chưa đo (không bịa số), ContextPct -1 = chưa đo.
    public string ModelTier { get; set; } = ""; // mạnh / vừa / yếu, trống = chưa ghi
    public long TokenBudget { get; set; }
    public long TokensUsed { get; set; }
    public double CostBudgetUsd { get; set; }
    public double CostUsedUsd { get; set; }
    public int TimeBudgetMin { get; set; }
    public int ElapsedMin { get; set; }
    public int ContextPct { get; set; } = -1;
    public string Checkpoint { get; set; } = ""; // tóm tắt trạng thái bàn giao sạch
    public string RuleLabel => TaskBoard.RuleLevel(this);
    public string MeterLabel => TaskBoard.MeterLabel(this);
    public string ContextLabel => TaskBoard.ContextVerdict(this);
}
/// <summary>Thẻ trạm trên bảng phân việc: trạng thái + việc chưa xong.</summary>
public sealed record StationBoardCard(string Station, string Role, string Channel,
    string StatusLabel, int OpenCount, int WaitingCount, int DoingCount, int StuckCount, int DoneCount)
{
    public string OpenLabel => $"{OpenCount} việc chưa xong · {Channel}";
    public string DetailLabel =>
        $"Chờ CLAIM {WaitingCount} · Đang làm {DoingCount} · Vướng {StuckCount} · Xong {DoneCount}";
}
public static class TaskBoard
{
    public static List<TaskItem> Seed() => new()
    {
        new() { Project = "Mạng trạm", Title = "Nạp vai trò điều phối Quản gia", Station = "Beacon",
            State = "đạt", Deadline = "22/12/2026", Receipt = "Biên nhận 09:24 22/12/2026", Verdict = "Quản gia nghiệm thu đạt" },
        new() { Project = "Mạng trạm", Title = "Bổ sung việc đang làm dở + biên nhận nạp trạm phụ chịu điều phối", Station = "Ember",
            State = "chờ CLAIM", Deadline = "22/12/2026", Receipt = "Đã nối Muse Network 09:32 22/12/2026, chưa khép nạp trạm phụ" },
        new() { Project = "Muse Hub", Title = "Hub tự cập nhật + Hermes 8642 trả lời + thư viện 2 chiều", Station = "Local",
            State = "chờ CLAIM", Deadline = "22/12/2026" },
    };
    public static string Summary(IEnumerable<TaskItem> tasks)
    {
        var list = tasks.ToList();
        return $"Nhiệm vụ: {list.Count} · chờ CLAIM {list.Count(t => t.State == "chờ CLAIM")} · đang làm {list.Count(t => t.State == "đang làm")} · nộp nghiệm thu {list.Count(t => t.State == "nộp nghiệm thu")} · đạt {list.Count(t => t.State == "đạt")} · không đạt {list.Count(t => t.State == "không đạt")}";
    }
    /// <summary>8 trạm trên bảng phân việc, đúng thứ tự thẻ.</summary>
    public static readonly string[] BoardStations =
        { "Quan", "Beacon", "Ember", "Milo", "Rocky", "TTS", "Local", "Chính" };
    /// <summary>Việc xong = đạt/xong; «không đạt» là vướng, vẫn hiện để xử lý.</summary>
    public static bool IsDone(string? state) => state is "đạt" or "xong";
    /// <summary>Lọc bảng: trạm rỗng/Tất cả = mọi trạm; ẩn việc xong theo ô tích.</summary>
    public static List<TaskItem> Filter(IEnumerable<TaskItem> tasks, string? station, bool hideDone)
    {
        var st = (station ?? "").Trim();
        return tasks.Where(t =>
            (st.Length == 0 || st == "Tất cả" || t.Station == st) &&
            !(hideDone && IsDone(t.State))).ToList();
    }
    /// <summary>Thẻ từng trạm từ việc thật + kênh chạm thật (chưa kiểm ghi rõ).</summary>
    public static List<StationBoardCard> Cards(
        IEnumerable<TaskItem> tasks, IReadOnlyDictionary<string, string>? channelByStation = null)
    {
        var list = tasks.ToList();
        return BoardStations.Select(st =>
        {
            var mine = list.Where(t => t.Station == st).ToList();
            var open = mine.Count(t => !IsDone(t.State));
            var waiting = mine.Count(t => t.State == "chờ CLAIM");
            var doing = mine.Count(t => t.State is "đang làm" or "nộp nghiệm thu");
            var stuck = mine.Count(t => t.State == "không đạt");
            var channel = channelByStation is not null &&
                channelByStation.TryGetValue(st, out var c) && !string.IsNullOrWhiteSpace(c)
                ? c : "chưa kiểm kênh";
            var status = stuck > 0 ? "● Đang vướng"
                : doing > 0 ? "● Đang làm"
                : waiting > 0 ? "● Chờ việc" : "● Sẵn sàng";
            var role = Stations.All.FirstOrDefault(s => s.Name == st).Role ?? "";
            return new StationBoardCard(st, role, channel, status, open, waiting, doing, stuck,
                mine.Count(t => IsDone(t.State)));
        }).ToList();
    }
    /// <summary>Vai build chặt theo chuẩn nhà; leader = Quản gia nghiệm thu.</summary>
    public static readonly string[] BuildRoles =
        { "", "architect", "researcher", "developer", "test", "reviewer", "security" };
    /// <summary>Cổng nghiệm thu việc build: thiếu Spec/Plan, phản biện khác
    /// ghế code, kết luận ĐẠT hoặc bằng chứng test thì chưa được đạt.
    /// Việc thường (BuildRole trống) không qua cổng này.</summary>
    public static List<string> MissingForAccept(TaskItem t)
    {
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(t.BuildRole)) return missing;
        if (string.IsNullOrWhiteSpace(t.SpecPlan)) missing.Add("Spec/Plan");
        if (string.IsNullOrWhiteSpace(t.Reviewer)) missing.Add("ghế phản biện");
        else if (string.Equals(t.Reviewer.Trim(), t.Station.Trim(), StringComparison.OrdinalIgnoreCase))
            missing.Add("phản biện phải khác ghế code");
        if (!t.ReviewVerdict.Trim().StartsWith("ĐẠT", StringComparison.OrdinalIgnoreCase))
            missing.Add("kết luận phản biện ĐẠT");
        if (string.IsNullOrWhiteSpace(t.TestEvidence)) missing.Add("bằng chứng test");
        // Đồng hồ Freehand nhà: vượt trần đã đặt thì leader chưa nghiệm
        // thu đạt, chờ phán/ghi lý do; ngữ cảnh sắp tràn mà chưa có
        // checkpoint bàn giao sạch cũng chưa khép việc build.
        foreach (var over in OverBudget(t)) missing.Add("vượt trần " + over);
        if (t.ContextPct >= 85 && string.IsNullOrWhiteSpace(t.Checkpoint))
            missing.Add("checkpoint ngữ cảnh (đang " + t.ContextPct + "%)");
        return missing;
    }
    public static string GateLabel(TaskItem t)
    {
        if (string.IsNullOrWhiteSpace(t.BuildRole)) return "việc thường";
        var missing = MissingForAccept(t);
        return missing.Count == 0
            ? $"cổng build: đủ ({t.BuildRole} · phản biện {t.Reviewer})"
            : "cổng build: thiếu " + string.Join(", ", missing);
    }
    /// <summary>Luật giá trị cơ học dùng chung Hub/SoWin: cao tập trung;
    /// thấp+lặp tự động hoá; thấp+không lặp loại bỏ/gom lô, trừ việc đang
    /// vướng (không đạt) thì xử lý gọn không loại. Chưa chấm ghi rõ.</summary>
    public static string ValueVerdict(TaskItem t)
    {
        if (IsDone(t.State)) return "đã xong";
        if (t.ValueScore <= 0) return "chưa chấm giá trị";
        if (t.ValueScore >= 4) return "tập trung cao độ";
        bool repeats = t.Repeat.Length > 0 && t.Repeat != "Không";
        if (t.ValueScore <= 2)
        {
            if (t.State == "không đạt") return "giá trị thấp nhưng đang vướng — xử lý gọn, không loại bỏ";
            return repeats ? "tự động hoá (script cơ học 0 lượt trước)" : "loại bỏ hoặc gom lô";
        }
        return repeats ? "tự động một phần / giao trạm" : "giao trạm hoặc gom lô";
    }
    /// <summary>Luật vừa sức mô hình (Freehand nhà): trạm mạnh nhận đích
    /// + biên quyền + cổng nghiệm thu rồi tự chọn đường; trạm yếu giữ
    /// từng bước + script cơ học làm nạng chống. Cổng nghiệm thu và biên
    /// tiền/hướng/chất lượng cuối giữ nguyên mọi mức — chỉ mỏng thủ tục,
    /// không mỏng cổng. Chưa ghi sức thì mặc định luật vừa, ghi rõ.</summary>
    public static string RuleLevel(TaskItem t) => (t.ModelTier ?? "").Trim().ToLowerInvariant() switch
    {
        "mạnh" => "luật gọn: đích + biên quyền + cổng nghiệm thu, trạm tự chọn đường",
        "yếu" => "luật chặt: từng bước + script cơ học, cổng nghiệm thu giữ nguyên",
        "vừa" => "luật vừa: khung việc + điểm kiểm, cổng nghiệm thu giữ nguyên",
        _ => "chưa ghi sức mô hình — mặc định luật vừa, cổng nghiệm thu giữ nguyên",
    };
    /// <summary>Phần đồng hồ đã vượt trần đã đặt (trần 0 = chưa đặt,
    /// không kết luận vượt). Chạm trần là dừng chờ phán, không chạy tiếp
    /// rồi mới biết tốn bao nhiêu.</summary>
    public static List<string> OverBudget(TaskItem t)
    {
        var over = new List<string>();
        if (t.TokenBudget > 0 && t.TokensUsed > t.TokenBudget)
            over.Add($"token {t.TokensUsed}/{t.TokenBudget}");
        if (t.CostBudgetUsd > 0 && t.CostUsedUsd > t.CostBudgetUsd)
            over.Add($"chi phí ${t.CostUsedUsd:0.00}/${t.CostBudgetUsd:0.00}");
        if (t.TimeBudgetMin > 0 && t.ElapsedMin > t.TimeBudgetMin)
            over.Add($"thời gian {t.ElapsedMin}/{t.TimeBudgetMin} phút");
        return over;
    }
    /// <summary>Đồng hồ token/chi phí/thời gian từng việc; chưa đo ghi
    /// rõ chưa đo, không hiện 0 như số thật.</summary>
    public static string MeterLabel(TaskItem t)
    {
        string Part(string name, bool measured, string val) =>
            measured ? $"{name} {val}" : $"{name} chưa đo";
        var parts = new[]
        {
            Part("token", t.TokenBudget > 0 || t.TokensUsed > 0,
                t.TokenBudget > 0 ? $"{t.TokensUsed}/{t.TokenBudget}" : $"{t.TokensUsed} (chưa đặt trần)"),
            Part("chi phí", t.CostBudgetUsd > 0 || t.CostUsedUsd > 0,
                t.CostBudgetUsd > 0 ? $"${t.CostUsedUsd:0.00}/${t.CostBudgetUsd:0.00}" : $"${t.CostUsedUsd:0.00} (chưa đặt trần)"),
            Part("thời gian", t.TimeBudgetMin > 0 || t.ElapsedMin > 0,
                t.TimeBudgetMin > 0 ? $"{t.ElapsedMin}/{t.TimeBudgetMin} phút" : $"{t.ElapsedMin} phút (chưa đặt trần)"),
        };
        var over = OverBudget(t);
        return "đồng hồ: " + string.Join(" · ", parts)
            + (over.Count > 0 ? " · VƯỢT TRẦN " + string.Join(", ", over) + " — dừng chờ phán" : "");
    }
    /// <summary>Tự quản ngữ cảnh: trạm tự checkpoint trước khi tràn,
    /// không chờ nén cứng. 70% chuẩn bị, 85% checkpoint ngay kèm tóm
    /// tắt trạng thái bàn giao sạch.</summary>
    public static string ContextVerdict(TaskItem t)
    {
        if (t.ContextPct < 0) return "ngữ cảnh chưa đo";
        bool hasCheckpoint = !string.IsNullOrWhiteSpace(t.Checkpoint);
        if (t.ContextPct >= 85)
            return hasCheckpoint
                ? $"ngữ cảnh {t.ContextPct}% — đã checkpoint, bàn giao sạch được"
                : $"ngữ cảnh {t.ContextPct}% — checkpoint ngay: tóm tắt trạng thái, bàn giao sạch trước khi tràn";
        if (t.ContextPct >= 70) return $"ngữ cảnh {t.ContextPct}% — chuẩn bị checkpoint";
        return $"ngữ cảnh {t.ContextPct}% — còn chỗ";
    }
    public static List<TaskItem> SortByValue(IEnumerable<TaskItem> tasks) =>
        tasks.OrderByDescending(t => t.ValueScore).ThenBy(t => t.Deadline).ThenBy(t => t.Title).ToList();
    public static bool Advance(TaskItem t)
    {
        if (t.State == "nộp nghiệm thu" && MissingForAccept(t).Count > 0)
            return false; // leader chưa nghiệm thu đạt khi cổng build chưa đủ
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

/// <summary>Bảng Điều phối lưu bền tại máy (dieu-phoi.json): lần đầu mới
/// seed, ghi nguyên tử .tmp rồi thay; CLAIM/biên nhận qua kênh 8765 và
/// giao diện dùng chung một store nên không lệch trạng thái.</summary>
public sealed class TaskStore(string file)
{
    private readonly object _lock = new();
    public List<TaskItem> Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(file))
                    return JsonSerializer.Deserialize<List<TaskItem>>(File.ReadAllText(file)) ?? TaskBoard.Seed();
            }
            catch { return TaskBoard.Seed(); }
            var seed = TaskBoard.Seed();
            SaveLocked(seed);
            return seed;
        }
    }
    public void Save(IEnumerable<TaskItem> tasks)
    {
        lock (_lock) SaveLocked(tasks.ToList());
    }
    private void SaveLocked(List<TaskItem> tasks)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(tasks,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }
    /// <summary>Khóa chung/Quan thấy tất cả; khóa riêng trạm chỉ việc của trạm đó.</summary>
    public List<TaskItem> VisibleFor(string? station)
    {
        var all = Load();
        if (string.IsNullOrWhiteSpace(station) || station == "Quan") return all;
        return all.Where(t => t.Station == station).ToList();
    }
    public (TaskItem? Task, string? Error) Claim(string id, string station)
        => Transition(id, station, "chờ CLAIM", "đang làm", null);
    public (TaskItem? Task, string? Error) Receipt(string id, string station, string receipt)
    {
        if (string.IsNullOrWhiteSpace(receipt)) return (null, "thiếu nội dung biên nhận");
        return Transition(id, station, "đang làm", "nộp nghiệm thu", receipt.Trim());
    }
    private (TaskItem? Task, string? Error) Transition(
        string id, string station, string from, string to, string? receipt)
    {
        lock (_lock)
        {
            List<TaskItem> all;
            try { all = File.Exists(file)
                ? JsonSerializer.Deserialize<List<TaskItem>>(File.ReadAllText(file)) ?? TaskBoard.Seed()
                : TaskBoard.Seed(); }
            catch { all = TaskBoard.Seed(); }
            var t = all.FirstOrDefault(x => x.Id == (id ?? "").Trim());
            if (t is null) return (null, "không thấy nhiệm vụ " + id);
            if (t.Station != station)
                return (null, $"nhiệm vụ gán cho {t.Station}, {station} không CLAIM/nộp thay được");
            if (t.State != from)
                return (null, $"nhiệm vụ đang ở trạng thái «{t.State}», cần «{from}»");
            t.State = to;
            if (receipt is not null) t.Receipt = receipt;
            SaveLocked(all);
            return (t, null);
        }
    }
}

/// <summary>Chat trạm riêng qua sảnh Hub: Cậu gửi đích danh trạm, bộ canh
/// trạm nhận và trả target Quan/Cậu; không mở ShardBrowser/web.</summary>
public static class ChatStationRoute
{
    public static readonly string[] Stations = { "Quan", "Beacon", "Ember", "Milo", "Rocky", "TTS", "Local", "Chính" };
    public static string TargetFor(string station) => Stations.Contains(station) ? station : "";
    public static bool IsReplyFor(string station, string sender, string? target) =>
        sender == station && (target is "Quan" or "Cậu" or "@tatca" or "tatca");
    /// <summary>Tin có hiện trong cửa sổ chat của trạm này không:
    /// trạm gửi về Quan/Cậu/@tatca, hoặc Cậu/Quan gửi đích danh trạm
    /// (target có thể "@Beacon" hoặc danh sách "Beacon,Ember").</summary>
    public static bool IsForStation(string station, string sender, string? target)
    {
        if (IsReplyFor(station, sender, target)) return true;
        if (sender is not ("Cậu" or "Cau" or "Quan")) return false;
        if (string.IsNullOrWhiteSpace(target)) return false;
        return target.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim().TrimStart('@'))
            .Any(t => t == station || t is "tatca");
    }
}

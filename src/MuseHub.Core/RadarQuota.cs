// Chưng cất 3 ý từ 4 repo Muse (lọc 23/12/2026, không cài repo ngoài):
// 1) radar trạm 4 trạng thái + hộp quyết định chờ Cậu phán gom một chỗ
//    (ý muse-deck); 2) API việc theo ghế khóa riêng, quyền theo mức
//    read/generate/staff, mã việc + request-id chống trùng (ý muse4ai,
//    chạy trên DurableRunStore sẵn có, không đẻ hệ việc song song);
// 3) bảng quota/reset từng trạm + chuyển việc kèm tóm tắt khi chạm trần
//    (ý muse-switcher). Loại bỏ: nhập cookie, proxy từng tài khoản,
//    tự duyệt toàn quyền, giả lập dấu vết trình duyệt — trái luật nhà.
using System.Text.Json;

namespace MuseHub.Core;

/// <summary>Quota một trạm do chính trạm/Quan báo kèm nguồn + giờ đo.
/// Chưa báo = chưa đo, Hub không bịa số quota.</summary>
public sealed class StationQuota
{
    public string Station { get; set; } = "";
    public long Used { get; set; }
    public long Limit { get; set; }
    public string Unit { get; set; } = "lượt";
    public string ResetAt { get; set; } = "";   // mốc reset trạm báo, rỗng = chưa ghi
    public string UpdatedAt { get; set; } = "";
    public string Source { get; set; } = "";
    // 1.1.39 quota 2 bể (phiếu script 12h): -1/rỗng = chưa đo bể đó.
    public int WeeklyPercent { get; set; } = -1;
    public string WeeklyReset { get; set; } = "";
    public int ExtraPercent { get; set; } = -1;
    public string ExtraRemaining { get; set; } = "";
    public string MeasuredAt { get; set; } = "";
    // 1.1.47 RAM khả dụng trạm báo kèm phiếu quota (ram_kb), 0 = chưa đo.
    public long RamKb { get; set; }
    public int Percent => Limit > 0 ? (int)Math.Min(999, Used * 100 / Limit) : -1;
    public bool AtCap => Limit > 0 && Used >= Limit;
    public bool NearCap => Limit > 0 && !AtCap && Percent >= 80;
    public string Label => Limit <= 0
        ? "quota chưa đo"
        : $"{Used}/{Limit} {Unit} ({Percent}%)" +
          (AtCap ? " · CHẠM TRẦN" : NearCap ? " · sắp chạm trần" : "") +
          (ResetAt.Length > 0 ? $" · reset {ResetAt}" : " · chưa ghi mốc reset");
    /// <summary>1.1.38 quota chi tiết (ý 1DevTool): còn lại + nguồn +
    /// giờ đo từ chính số trạm đã báo; thiếu ghi chưa đo/chưa ghi.</summary>
    public long Remaining => Limit > 0 ? Math.Max(0, Limit - Used) : -1;
    public bool HasTwoPools => WeeklyPercent >= 0 || ExtraPercent >= 0;
    public string TwoPoolLabel =>
        "Tuần: " + (WeeklyPercent >= 0
            ? $"đã dùng {WeeklyPercent}%" + (WeeklyReset.Length > 0 ? $" · reset {WeeklyReset}" : " · chưa ghi reset")
            : "chưa đo") +
        " | Bổ sung: " + (ExtraPercent >= 0
            ? $"đã dùng {ExtraPercent}%" + (ExtraRemaining.Length > 0 ? $" · còn {ExtraRemaining}" : "")
            : "chưa đo") +
        (MeasuredAt.Length > 0 ? $" · đo {MeasuredAt}" : UpdatedAt.Length > 0 ? $" · đo {UpdatedAt}" : " · chưa ghi giờ đo");
    public string DetailLabel => HasTwoPools ? TwoPoolLabel
        : Limit <= 0
        ? "quota chưa đo · trạm chưa báo số kèm nguồn"
        : Label + $" · còn {Remaining} {Unit}" +
          (UpdatedAt.Length > 0 ? $" · đo {UpdatedAt}" : " · chưa ghi giờ đo") +
          (Source.Length > 0 ? $" · nguồn {Source}" : " · chưa ghi nguồn");

    // 1.1.40 quota 2 bể dạng ảnh Cậu gửi 13:15 24/12/2026: thanh tiến
    // trình tuần/bổ sung trên cột quota Radar. Chưa báo = thanh 0 +
    // chữ chưa đo, không bịa số. Số cũ used/limit hiện ở thanh tuần.
    public int WeeklyBarPercent => WeeklyPercent >= 0 ? WeeklyPercent
        : Percent >= 0 ? Math.Min(100, Percent) : 0;
    public int ExtraBarPercent => ExtraPercent >= 0 ? ExtraPercent : 0;
    public string WeeklyPoolLabel => WeeklyPercent >= 0
        ? $"Gói miễn phí — Đã dùng {WeeklyPercent}%"
        : Percent >= 0
            ? $"Quota — Đã dùng {Percent}% ({Used}/{Limit} {Unit}, còn {Remaining})"
            : "Gói miễn phí — chưa đo";
    public string WeeklyPoolDetail => WeeklyPercent >= 0
        ? WeeklyReset.Length > 0
            ? $"Giới hạn hàng tuần sẽ đặt lại vào {ResetLabel(WeeklyReset)}"
            : "Giới hạn hàng tuần · chưa ghi ngày reset"
        : Percent >= 0
            ? ResetAt.Length > 0 ? $"reset {ResetAt}" : "chưa ghi mốc reset"
            : "trạm chưa báo số kèm nguồn";
    public string ExtraPoolLabel => ExtraPercent >= 0
        ? $"Token bổ sung — Đã dùng {ExtraPercent}%" +
          (ExtraRemaining.Length > 0 ? $" (còn {ExtraRemaining})" : "")
        : "Token bổ sung — chưa đo";
    public string ExtraPoolDetail => ExtraPercent >= 0
        ? "Không bao giờ hết hạn" : "trạm chưa báo số kèm nguồn";
    public string MeasuredLabel =>
        MeasuredAt.Length > 0 ? $"đo {MeasuredAt}"
        : UpdatedAt.Length > 0 ? $"đo {UpdatedAt}" : "chưa ghi giờ đo";

    /// <summary>Reset ISO trạm báo → "30 tháng 12" như ảnh Cậu; không
    /// parse được thì giữ nguyên chữ trạm báo, không tự chế ngày.</summary>
    internal static string ResetLabel(string reset) =>
        DateTimeOffset.TryParse(reset, out var d)
            ? $"{d.Day} tháng {d.Month}" : reset;
}

/// <summary>Kho quota bền data/quota-tram.json, ghi nguyên tử .tmp rồi thay.</summary>
public sealed class QuotaStore(string file)
{
    private readonly object _lock = new();

    public List<StationQuota> Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(file))
                    return JsonSerializer.Deserialize<List<StationQuota>>(
                        File.ReadAllText(file)) ?? new();
            }
            catch { }
            return new();
        }
    }

    private void SaveLocked(List<StationQuota> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    private static string Cut(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>Báo quota: used >= 0, limit > 0 mới nhận (limit 0 là chưa
    /// đo, không ghi đè số thật bằng số rỗng).</summary>
    public (StationQuota? Quota, string? Error) Report(string station,
        long used, long limit, string? unit, string? resetAt, string? source,
        DateTime? now = null)
    {
        if (used < 0) return (null, "used quota không âm");
        if (limit <= 0) return (null, "limit quota phải > 0 (chưa đo thì không báo)");
        lock (_lock)
        {
            var all = Load();
            var q = all.FirstOrDefault(x => x.Station == station);
            if (q is null) { q = new StationQuota { Station = station }; all.Add(q); }
            q.Used = used; q.Limit = limit;
            q.Unit = Cut(unit, 40) is { Length: > 0 } u ? u : "lượt";
            q.ResetAt = Cut(resetAt, 60);
            q.Source = Cut(source, 2000);
            q.UpdatedAt = (now ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
            ParseTwoPools(q, source);
            SaveLocked(all);
            return (q, null);
        }
    }

    /// <summary>Phiếu script 12h: source = "script-12h {json 2 bể}".
    /// Parse hỏng/thiếu bể thì giữ số cũ, không bịa, không chặn báo cũ.</summary>
    internal static void ParseTwoPools(StationQuota q, string? source)
    {
        var t = (source ?? "").Trim();
        var i = t.IndexOf('{');
        if (i < 0) return;
        try
        {
            using var doc = JsonDocument.Parse(t[i..]);
            var r = doc.RootElement;
            int Pct(string pool) => r.TryGetProperty(pool, out var p)
                && p.TryGetProperty("da_dung_phan_tram", out var v)
                && v.TryGetInt32(out var n) && n is >= 0 and <= 100 ? n : -1;
            string Str(string pool, string key) => r.TryGetProperty(pool, out var p)
                && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
                ? Cut(v.GetString(), 60) : "";
            var w = Pct("tuan"); if (w >= 0) { q.WeeklyPercent = w; q.WeeklyReset = Str("tuan", "reset"); }
            var x = Pct("bo_sung"); if (x >= 0) { q.ExtraPercent = x; q.ExtraRemaining = Str("bo_sung", "con_lai"); }
            if (r.TryGetProperty("do_luc", out var d) && d.ValueKind == JsonValueKind.String)
                q.MeasuredAt = Cut(d.GetString(), 60);
            if (r.TryGetProperty("ram_kb", out var ram) && ram.TryGetInt64(out var ramKb)
                && ramKb > 0 && ramKb < 1024L * 1024 * 1024)
                q.RamKb = ramKb;
        }
        catch { }
    }

    public StationQuota? For(string station) =>
        Load().FirstOrDefault(q => q.Station == station);

    /// <summary>Trạm còn quota tốt nhất để nhận việc chuyển: phần trăm dùng
    /// thấp nhất trong các trạm đã đo, chưa chạm trần, khác trạm nguồn.
    /// Chưa trạm nào đo quota thì null — không đoán trạm còn lượt.</summary>
    public string? BestStation(string excludeStation) => Load()
        .Where(q => q.Station != excludeStation && q.Limit > 0 && !q.AtCap)
        .OrderBy(q => q.Percent).ThenBy(q => q.Station)
        .FirstOrDefault()?.Station;
}

/// <summary>Một mục trong hộp quyết định: việc chờ Cậu/Quan phán gom từ
/// hàng duyệt quyền, human block workflow bền, đề xuất sửa Sổ.
/// Page = trang Hub mở đúng chỗ xử lý, Station = chat trạm liên quan.</summary>
public sealed record DecisionItem(string Source, string Id, string Station,
    string Title, string Detail, string CreatedAt, string Page)
{
    public string SourceLabel => Source switch
    {
        "duyet-quyen" => "Duyệt quyền",
        "workflow-ben" => "Lượt bền chờ duyệt",
        "kiem-duyet-so" => "Kiểm duyệt Sổ",
        "duyet-lenh" => "Duyệt lệnh AI",
        _ => Source,
    };
}

/// <summary>Thẻ radar một trạm: 4 trạng thái đang chạy / xong-sẵn sàng /
/// chờ duyệt / có thể kẹt, kèm quota và đếm việc thật.</summary>
public sealed record RadarCard(string Station, string State, string StateLabel,
    int OpenRuns, int WaitingDecision, int SilenceLevel, string QuotaLabel,
    string Detail)
{
    /// <summary>Quota chi tiết 1.1.38, gắn thêm không đổi cấu trúc thẻ.</summary>
    public string QuotaDetail { get; init; } = "quota chưa đo";
    /// <summary>1.1.40 thanh quota 2 bể dạng ảnh trên cột quota Radar.</summary>
    public int WeeklyBarPercent { get; init; }
    public int ExtraBarPercent { get; init; }
    public string WeeklyPoolLabel { get; init; } = "Gói miễn phí — chưa đo";
    public string WeeklyPoolDetail { get; init; } = "trạm chưa báo số kèm nguồn";
    public string ExtraPoolLabel { get; init; } = "Token bổ sung — chưa đo";
    public string ExtraPoolDetail { get; init; } = "trạm chưa báo số kèm nguồn";
    public string QuotaMeasuredLabel { get; init; } = "chưa ghi giờ đo";
}

public static class RadarQuota
{
    /// <summary>Gom hộp quyết định, cũ trước (chờ lâu nhất lên đầu).</summary>
    public static List<DecisionItem> DecisionBox(
        IEnumerable<ApprovalItem> approvals,
        IEnumerable<DurableRun> runs,
        IEnumerable<SoProposalItem> soProposals,
        IEnumerable<CommandProposal>? commands = null)
    {
        var box = new List<DecisionItem>();
        foreach (var c in (commands ?? Enumerable.Empty<CommandProposal>())
                     .Where(c => c.State == "pending"))
            box.Add(new DecisionItem("duyet-lenh", c.Id, c.Station,
                c.Title, c.Command + (c.Detail.Length > 0 ? " · " + c.Detail : ""),
                c.CreatedAt, "radar-quyet-dinh"));
        foreach (var a in approvals.Where(a => a.State == "pending"))
            box.Add(new DecisionItem("duyet-quyen", a.Id, a.Station,
                a.Title, a.Detail, a.CreatedAt, "duyet-quyen"));
        foreach (var r in runs.Where(r => r.State == "cho-duyet"))
            box.Add(new DecisionItem("workflow-ben", r.RunId, r.Station,
                r.ApprovalTitle.Length > 0 ? r.ApprovalTitle : r.Title,
                r.ApprovalDetail, r.UpdatedAt, "radar-quyet-dinh"));
        foreach (var s in soProposals.Where(s => s.State == "pending"))
            box.Add(new DecisionItem("kiem-duyet-so", s.Id, s.Station,
                $"Sửa Sổ tab {s.Tab} ô {s.Range}",
                $"{s.OldValue} → {s.NewValue}" +
                (s.Reason.Length > 0 ? " · " + s.Reason : ""),
                s.CreatedAt, "kiem-duyet-so"));
        return box.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToList();
    }

    /// <summary>Radar 4 trạng thái từ dữ liệu thật: chờ duyệt thắng trước,
    /// rồi có thể kẹt (im lặng 15+ / việc không đạt / quota chạm trần),
    /// rồi đang chạy, còn lại xong-sẵn sàng. Không suy diễn ngoài số đo.</summary>
    public static List<RadarCard> Radar(
        IEnumerable<string> stations,
        IEnumerable<TaskItem> tasks,
        IEnumerable<DurableRun> runs,
        IEnumerable<DecisionItem> decisions,
        IEnumerable<SilenceAlert> silence,
        IEnumerable<StationQuota> quotas)
    {
        var taskList = tasks.ToList();
        var runList = runs.ToList();
        var decisionList = decisions.ToList();
        var silenceList = silence.ToList();
        var quotaList = quotas.ToList();
        return stations.Select(st =>
        {
            var openRuns = runList.Count(r => r.Station == st && r.IsActive);
            var waiting = decisionList.Count(d => d.Station == st);
            var level = silenceList.Where(a => a.Station == st)
                .Select(a => a.Level).DefaultIfEmpty(0).Max();
            var quota = quotaList.FirstOrDefault(q => q.Station == st);
            var doing = runList.Any(r => r.Station == st && r.State is "dang-chay" or "cho-claim")
                || taskList.Any(t => t.Station == st && t.State is "đang làm" or "nộp nghiệm thu" or "chờ CLAIM");
            var stuckTask = taskList.Any(t => t.Station == st && t.State == "không đạt");
            var (state, label) =
                waiting > 0 ? ("cho-duyet", "● Chờ Cậu phán")
                : level >= 15 || stuckTask || quota?.AtCap == true
                    ? ("co-the-ket", "● Có thể kẹt")
                : doing ? ("dang-chay", "● Đang chạy")
                : ("xong", "● Xong / sẵn sàng");
            var reasons = new List<string>();
            if (waiting > 0) reasons.Add($"{waiting} việc chờ phán");
            if (level >= 15) reasons.Add($"im lặng mức {level} phút");
            if (stuckTask) reasons.Add("có việc không đạt");
            if (quota?.AtCap == true) reasons.Add("quota chạm trần");
            else if (quota?.NearCap == true) reasons.Add("quota sắp chạm trần");
            if (openRuns > 0) reasons.Add($"{openRuns} lượt bền đang sống");
            return new RadarCard(st, state, label, openRuns, waiting, level,
                quota?.Label ?? "quota chưa đo",
                reasons.Count > 0 ? string.Join(" · ", reasons) : "không việc treo ghi nhận")
            {
                QuotaDetail = quota?.DetailLabel ?? "quota chưa đo · trạm chưa báo số kèm nguồn",
                WeeklyBarPercent = quota?.WeeklyBarPercent ?? 0,
                ExtraBarPercent = quota?.ExtraBarPercent ?? 0,
                WeeklyPoolLabel = quota?.WeeklyPoolLabel ?? "Gói miễn phí — chưa đo",
                WeeklyPoolDetail = quota?.WeeklyPoolDetail ?? "trạm chưa báo số kèm nguồn",
                ExtraPoolLabel = quota?.ExtraPoolLabel ?? "Token bổ sung — chưa đo",
                ExtraPoolDetail = quota?.ExtraPoolDetail ?? "trạm chưa báo số kèm nguồn",
                QuotaMeasuredLabel = quota?.MeasuredLabel ?? "chưa ghi giờ đo",
            };
        }).ToList();
    }

    public static string Summary(IEnumerable<RadarCard> cards,
        IEnumerable<DecisionItem> decisions)
    {
        var list = cards.ToList();
        return $"Radar: đang chạy {list.Count(c => c.State == "dang-chay")}" +
            $" · chờ Cậu phán {list.Count(c => c.State == "cho-duyet")}" +
            $" · có thể kẹt {list.Count(c => c.State == "co-the-ket")}" +
            $" · xong/sẵn sàng {list.Count(c => c.State == "xong")}" +
            $" · hộp quyết định {decisions.Count()} việc chờ";
    }
}

/// <summary>Quyền API việc theo mức (ý muse4ai): read = đọc việc/radar/
/// quota của mình; generate = giao việc cho chính ghế mình + CLAIM/
/// checkpoint/biên nhận; staff = Quan giao mọi ghế, quyết cổng duyệt,
/// chuyển việc. Khóa riêng từng trạm là danh tính, không khóa chung.</summary>
public static class JobApiPolicy
{
    public const string Read = "read";
    public const string Generate = "generate";
    public const string Staff = "staff";

    public static string LevelFor(string? identityStation) =>
        identityStation == "Quan" ? Staff
        : string.IsNullOrWhiteSpace(identityStation) ? ""
        : Generate;

    public static int Rank(string? level) => level switch
    {
        Read => 1, Generate => 2, Staff => 3, _ => 0,
    };

    public static bool Allows(string? identityStation, string required) =>
        Rank(LevelFor(identityStation)) >= Rank(required);

    /// <summary>Ghế đích của lệnh giao việc: staff giao ghế nào cũng được,
    /// generate chỉ giao chính mình (không mượn khóa trạm này giao trạm kia).</summary>
    public static (string? Seat, string? Error) SeatFor(
        string? identityStation, string? requestedSeat)
    {
        if (string.IsNullOrWhiteSpace(identityStation))
            return (null, "API việc cần khóa riêng của trạm");
        if (identityStation != "Quan")
        {
            var req = Stations.Canonical(requestedSeat ?? "");
            if (req is not null && req != identityStation)
                return (null, $"quyền generate chỉ giao việc cho chính ghế {identityStation}, không giao {req}");
            return (identityStation, null);
        }
        var seat = Stations.Canonical(requestedSeat ?? "");
        return seat is null
            ? (null, "thiếu ghế đích (seat/station) hợp lệ")
            : (seat, null);
    }
}

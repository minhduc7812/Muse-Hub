// Chưng cất 4 ý từ 1DevTool 2.0.0-alpha.6 (Cậu phán A 24/12/2026,
// không cài app, không sao chép code/giao diện): thẻ việc con trên
// Radar, quota chi tiết, danh sách "/" trong ô chat, thẻ lệnh lưu sẵn.
// Chỉ gắn thêm vào chỗ sẵn có, không đổi cấu trúc tổng thể Hub.
namespace MuseHub.Core;

/// <summary>Thẻ việc con (pill) gắn trạm cha trên Radar: một việc/lượt
/// đang sống của trạm, trạng thái đang chạy/kẹt/chờ nhìn một lượt.</summary>
public sealed record SubAgentPill(string Parent, string Title,
    string StateLabel, string Detail)
{
    public string PillLabel => $"{Parent} · {StateLabel} · {Title}";
}

public static class SubAgentPills
{
    /// <summary>Dựng thẻ từ việc bảng phân việc chưa xong + lượt bền đang
    /// sống. Việc xong/không đạt đã khép không hiện thẻ; không bịa việc.</summary>
    public static List<SubAgentPill> Build(
        IEnumerable<TaskItem> tasks, IEnumerable<DurableRun> runs)
    {
        var pills = new List<SubAgentPill>();
        foreach (var r in runs.Where(r => r.IsActive))
            pills.Add(new SubAgentPill(r.Station, r.Title,
                r.State == "cho-duyet" ? "⏳ chờ Cậu phán"
                : r.State == "cho-claim" ? "⏳ chờ CLAIM" : "▶ đang chạy",
                r.CheckpointStep.Length > 0
                    ? "checkpoint: " + r.CheckpointStep : "lượt bền " + r.RunId));
        foreach (var t in tasks.Where(t => t.State is
                     "đang làm" or "chờ CLAIM" or "nộp nghiệm thu" or "không đạt"))
            pills.Add(new SubAgentPill(t.Station, t.Title,
                t.State == "không đạt" ? "⛔ kẹt (không đạt)"
                : t.State == "chờ CLAIM" ? "⏳ chờ CLAIM"
                : t.State == "nộp nghiệm thu" ? "⏳ chờ nghiệm thu"
                : "▶ đang chạy",
                t.Deadline.Length > 0 ? "hạn " + t.Deadline : "bảng phân việc"));
        return pills.OrderBy(p => p.Parent).ThenBy(p => p.Title).ToList();
    }
}

/// <summary>Một mục trong danh sách gõ "/" ở ô chat: lệnh mẫu hoặc kỹ
/// năng nhà của trạm đang chọn; chọn thì chèn Insert vào ô nhập.</summary>
public sealed record SlashItem(string Name, string Kind, string Insert)
{
    public string Label => $"/{Name} · {Kind}";
}

public static class SlashCatalog
{
    private static readonly SlashItem[] Common =
    {
        new("diem-danh", "lệnh", "điểm danh: báo RAM khả dụng kèm giờ đo, việc đang làm, điểm tắc"),
        new("bien-nhan", "lệnh", "biên nhận việc vừa giao kèm mã băm/nguồn/giờ đo"),
        new("bao-tac", "lệnh", "báo điểm tắc rõ: thiếu gì, cần ai cấp, hạn mốc kế"),
        new("quota", "lệnh", "báo quota/reset hiện tại kèm nguồn + giờ đo qua POST /quota/report"),
    };

    private static readonly Dictionary<string, SlashItem[]> ByStation = new()
    {
        ["Beacon"] = new[]
        {
            new SlashItem("dich-lo", "lệnh dịch", "mở lô dịch kế kèm nguồn/bảng khóa/SHA-256, biên nhận mốc đầu"),
            new SlashItem("gan-bia", "lệnh dịch", "gắn bìa gốc, chạy cổng EPUB, gửi Milo ký lại, cập nhật kệ"),
        },
        ["Ember"] = new[]
        {
            new SlashItem("tai-nguon", "lệnh dịch", "tải nguồn khớp cứng kèm SHA-256 + bìa gốc, biên nhận"),
            new SlashItem("dich-lo", "lệnh dịch", "mở lô dịch kế kèm nguồn/bảng khóa/SHA-256, biên nhận mốc đầu"),
        },
        ["Milo"] = new[]
        {
            new SlashItem("ky-qa", "lệnh ký", "ký QA độc lập ĐẠT/ĐẠT CÓ ĐIỀU KIỆN/DỪNG kèm bằng chứng"),
            new SlashItem("kiem-so-loi", "kỹ năng", "chạy sổ lỗi 8 ca + hội đồng phản biện trước khi ký"),
        },
        ["Rocky"] = new[]
        {
            new SlashItem("build", "lệnh build", "build kèm gói chỉ dẫn/script/mã băm, test xanh mới giao"),
            new SlashItem("bao-cao", "lệnh", "báo cáo mốc kèm số thật + nguồn + giờ đo"),
        },
        ["TTS"] = new[]
        {
            new SlashItem("kiem-giong", "lệnh", "kiểm giọng đọc mẫu, biên nhận kèm file nghe thử"),
        },
        ["Local"] = new[]
        {
            new SlashItem("so-ngay", "lệnh Sổ", "báo việc Sổ trong ngày + đồng bộ gói mốc vào Hub"),
            new SlashItem("script-0-luot", "lệnh", "chạy script cơ học 0 lượt, không gọi mô hình khi chưa có ngân sách lượt"),
        },
        ["Quan"] = new[]
        {
            new SlashItem("tong-hop", "lệnh", "tổng hợp biên nhận trạm, điểm treo, việc chờ Cậu phán"),
        },
    };

    private static readonly SlashItem[] HouseSkills =
    {
        new("harness", "kỹ năng nhà", "áp Harness nhà: cổng nghiệm thu + đồng hồ token/thời gian có trần"),
        new("archify", "kỹ năng nhà", "vẽ sơ đồ Archify cho phần đang sửa, kèm biên nhận"),
        new("graphify", "kỹ năng nhà", "chạy Graphify kiểm liên kết code trước khi sửa"),
        new("freehand", "kỹ năng nhà", "luật vừa sức trạm + checkpoint ngữ cảnh 70%/85%"),
    };

    /// <summary>Danh sách cho trạm đang chọn, lọc theo chữ sau dấu "/"
    /// (không dấu cũng khớp). Trạm lạ chỉ có lệnh chung + kỹ năng nhà.</summary>
    public static List<SlashItem> For(string? station, string? query)
    {
        var items = new List<SlashItem>(Common);
        if (station is not null && ByStation.TryGetValue(station, out var own))
            items.InsertRange(0, own);
        items.AddRange(HouseSkills);
        var q = Stations.StripDiacritics((query ?? "").Trim().TrimStart('/'))
            .ToLowerInvariant();
        if (q.Length == 0) return items;
        return items.Where(i => Stations.StripDiacritics(i.Name)
            .ToLowerInvariant().Contains(q)).ToList();
    }

    /// <summary>Chữ sau dấu "/" cuối ô nhập nếu đang gõ lệnh, null nếu
    /// không (dấu / giữa câu thường không mở danh sách).</summary>
    public static string? QueryOf(string? text)
    {
        var t = text ?? "";
        var i = t.LastIndexOf('/');
        if (i < 0) return null;
        if (i > 0 && !char.IsWhiteSpace(t[i - 1])) return null;
        var tail = t[(i + 1)..];
        return tail.Any(char.IsWhiteSpace) ? null : tail;
    }

    /// <summary>Thay phần "/..." đang gõ bằng nội dung mục đã chọn.</summary>
    public static string Apply(string? text, SlashItem item)
    {
        var t = text ?? "";
        var i = t.LastIndexOf('/');
        var head = i >= 0 ? t[..i] : t;
        return head + item.Insert + " ";
    }
}

/// <summary>Thẻ lệnh khởi động lưu sẵn: tên + trạm đích + nội dung lệnh
/// mẫu. Bấm thẻ chèn vào ô chat trạm (hoặc gửi ngay theo đường sảnh).</summary>
public sealed class StartupCard
{
    public string Name { get; set; } = "";
    public string Station { get; set; } = "";
    public string Text { get; set; } = "";
    public string Label => $"{Name} → {Station}";
}

public static class StartupCards
{
    public const int MaxCards = 30;

    /// <summary>Thêm/sửa thẻ theo tên (không phân biệt hoa thường);
    /// tên/nội dung trống hoặc trạm lạ thì báo lỗi, không lưu thẻ giả.</summary>
    public static (List<StartupCard>? Cards, string? Error) Upsert(
        IEnumerable<StartupCard> current, string? name, string? station,
        string? text)
    {
        var n = (name ?? "").Trim();
        var body = (text ?? "").Trim();
        var st = Stations.Canonical(station ?? "");
        if (n.Length == 0) return (null, "thẻ lệnh thiếu tên");
        if (body.Length == 0) return (null, "thẻ lệnh thiếu nội dung");
        if (st is null) return (null, "thẻ lệnh thiếu trạm đích hợp lệ");
        var cards = current.ToList();
        var old = cards.FirstOrDefault(c =>
            string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
        if (old is null && cards.Count >= MaxCards)
            return (null, $"đã đủ {MaxCards} thẻ lệnh, xoá bớt trước khi thêm");
        if (old is null) cards.Add(new StartupCard { Name = n, Station = st, Text = body });
        else { old.Station = st; old.Text = body; }
        return (cards, null);
    }

    public static (List<StartupCard> Cards, bool Removed) Remove(
        IEnumerable<StartupCard> current, string? name)
    {
        var cards = current.ToList();
        var removed = cards.RemoveAll(c => string.Equals(c.Name,
            (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) > 0;
        return (cards, removed);
    }
}

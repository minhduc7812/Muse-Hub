// Báo cáo hàng ngày 1.1.53 (Cậu phán 16:25 25/12/2026): Trạm Chính
// soạn/gom báo cáo ngày gửi về Quan; Quan trình Cậu 07:30/12:00/20:00.
// Tab riêng tại Quan + kho bền data/bao-cao-ngay.json để báo cáo
// không trôi theo chat/sảnh. Không tự xoá bản cũ; trùng requestId
// hoặc trùng nguồn+ngày+mốc+hash thì trả bản đã có, không nhân bản.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MuseHub.Core;

public sealed class DailyReportItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..12];
    public string RequestId { get; set; } = "";
    public string Date { get; set; } = "";        // yyyy-MM-dd
    public string Slot { get; set; } = "";        // 07:30/12:00/20:00/...
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string SourceStation { get; set; } = "";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string Sha256 { get; set; } = "";
    public string State { get; set; } = "cho-trinh"; // cho-trinh/da-trinh
    public string PresentedAt { get; set; } = "";
    public string PresentedBy { get; set; } = "";
    public string StateLabel => State == "da-trinh" ? "ĐÃ TRÌNH CẬU" : "CHỜ TRÌNH CẬU";
    public string ShaShort => Sha256.Length >= 12 ? Sha256[..12] + "…" : Sha256;
    public string DateSlotLabel => $"{Date} · {Slot}";
}

/// <summary>Kho báo cáo ngày lưu bền, ghi nguyên tử .tmp rồi thay;
/// giao diện Hub và API 8765 dùng chung một store.</summary>
public sealed class DailyReportStore(string file)
{
    private readonly object _lock = new();
    public static readonly string[] Slots =
        { "07:30", "08:00", "12:00", "20:00", "bổ sung", "tuần" };

    public List<DailyReportItem> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<DailyReportItem> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<DailyReportItem>>(
                    File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<DailyReportItem> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    public int PendingCount => Load().Count(i => i.State == "cho-trinh");

    /// <summary>Chờ trình lên trước; trong mỗi nhóm mới nhất trước
    /// (ngày, mốc, giờ nhận) để Quan không phải mò trong chat.</summary>
    public static List<DailyReportItem> Sorted(IEnumerable<DailyReportItem> items) => items
        .OrderBy(i => i.State == "cho-trinh" ? 0 : 1)
        .ThenByDescending(i => i.Date)
        .ThenByDescending(i => i.Slot)
        .ThenByDescending(i => i.CreatedAt)
        .ToList();

    public List<DailyReportItem> List(string? date = null, string? query = null,
        string? state = null)
    {
        var d = (date ?? "").Trim();
        var q = (query ?? "").Trim();
        var s = (state ?? "").Trim();
        return Sorted(Load().Where(i =>
            (d.Length == 0 || i.Date == d) &&
            (s.Length == 0 || i.State == s) &&
            (q.Length == 0
                || i.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || i.Body.Contains(q, StringComparison.OrdinalIgnoreCase)
                || i.SourceStation.Contains(q, StringComparison.OrdinalIgnoreCase)
                || i.Date.Contains(q, StringComparison.OrdinalIgnoreCase)
                || i.Slot.Contains(q, StringComparison.OrdinalIgnoreCase))));
    }

    public (DailyReportItem? Item, bool Duplicate, string? Error) Create(
        string sourceStation, string? date, string? slot, string? title,
        string? body, string? requestId)
    {
        var src = (sourceStation ?? "").Trim();
        if (src is not ("Chính" or "Quan"))
            return (null, false, "báo cáo ngày chỉ nhận từ Trạm Chính hoặc Quan");
        var d = (date ?? "").Trim();
        if (!DateOnly.TryParseExact(d, "yyyy-MM-dd", out _))
            return (null, false, "date phải dạng yyyy-MM-dd");
        var sl = (slot ?? "").Trim();
        if (!Slots.Contains(sl))
            return (null, false, "slot phải là 07:30, 08:00, 12:00, 20:00, bổ sung hoặc tuần");
        var b = (body ?? "").Trim();
        if (b.Length == 0) return (null, false, "thiếu body báo cáo");
        if (b.Length > 60000) return (null, false, "body báo cáo quá 60000 ký tự");
        var t = (title ?? "").Trim();
        if (t.Length == 0) t = $"Báo cáo {sl} ngày {d}";
        if (t.Length > 300) t = t[..300];
        var req = (requestId ?? "").Trim();
        if (req.Length > 120) req = req[..120];
        var sha = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(b))).ToLowerInvariant();
        lock (_lock)
        {
            var all = LoadLocked();
            var dup = req.Length > 0
                ? all.FirstOrDefault(i => i.RequestId == req)
                : all.FirstOrDefault(i => i.SourceStation == src && i.Date == d
                    && i.Slot == sl && i.Sha256 == sha);
            if (dup is not null) return (dup, true, null);
            var item = new DailyReportItem
            {
                RequestId = req, Date = d, Slot = sl, Title = t, Body = b,
                SourceStation = src, Sha256 = sha,
            };
            all.Add(item);
            SaveLocked(all);
            return (item, false, null);
        }
    }

    /// <summary>Quan đánh dấu đã trình Cậu; đã trình rồi giữ nguyên
    /// mốc đầu, không ghi đè lịch sử.</summary>
    public (DailyReportItem? Item, string? Error) MarkPresented(
        string? id, string presentedBy)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy báo cáo " + id);
            if (item.State == "da-trinh") return (item, null);
            item.State = "da-trinh";
            item.PresentedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            item.PresentedBy = (presentedBy ?? "").Trim();
            SaveLocked(all);
            return (item, null);
        }
    }
}

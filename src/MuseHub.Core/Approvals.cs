// Hàng duyệt quyền nghiệp vụ 1.1.4: trạm đăng yêu cầu qua kênh 8765 bằng
// khóa riêng, Cậu bấm Duyệt/Từ chối trong Hub tại máy (hoặc Quan quyết qua
// API bằng khóa Quan), kết quả ghi tin sảnh target trạm để bộ canh nhận.
// Trạm không tự duyệt yêu cầu của mình; thẻ quyền hệ thống Muse vẫn ở trạm.
using System.Text.Json;

namespace MuseHub.Core;

public sealed class ApprovalItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Station { get; set; } = "";
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string Kind { get; set; } = "nghiệp vụ";
    public string State { get; set; } = "pending"; // pending/approved/rejected
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string DecidedAt { get; set; } = "";
    public string DecidedBy { get; set; } = "";
    public string Note { get; set; } = "";
    public string StateLabel => State switch
    {
        "approved" => "ĐÃ DUYỆT",
        "rejected" => "ĐÃ TỪ CHỐI",
        _ => "CHỜ DUYỆT",
    };
}

/// <summary>Hàng duyệt lưu bền data/duyet-quyen.json, ghi nguyên tử .tmp
/// rồi thay; giao diện Hub và API 8765 dùng chung một store.</summary>
public sealed class ApprovalStore(string file)
{
    private readonly object _lock = new();

    public List<ApprovalItem> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<ApprovalItem> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<ApprovalItem>>(File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<ApprovalItem> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Pending lên đầu (cũ trước), đã quyết xếp sau (mới trước).</summary>
    public static List<ApprovalItem> Sorted(IEnumerable<ApprovalItem> items) => items
        .OrderBy(i => i.State == "pending" ? 0 : 1)
        .ThenBy(i => i.State == "pending" ? i.CreatedAt : "")
        .ThenByDescending(i => i.State == "pending" ? "" : i.DecidedAt)
        .ToList();

    /// <summary>Quan thấy tất cả; trạm khác chỉ yêu cầu của chính trạm.</summary>
    public List<ApprovalItem> VisibleFor(string? station)
    {
        var all = Load();
        if (string.IsNullOrWhiteSpace(station) || station == "Quan") return Sorted(all);
        return Sorted(all.Where(i => i.Station == station));
    }

    public int PendingCount => Load().Count(i => i.State == "pending");

    public (ApprovalItem? Item, string? Error) Create(
        string station, string? title, string? detail, string? kind)
    {
        var t = (title ?? "").Trim();
        if (t.Length == 0) return (null, "thiếu title yêu cầu duyệt");
        if (t.Length > 300) t = t[..300];
        var d = (detail ?? "").Trim();
        if (d.Length > 4000) d = d[..4000];
        var k = (kind ?? "").Trim();
        if (k.Length == 0) k = "nghiệp vụ";
        if (k.Length > 60) k = k[..60];
        lock (_lock)
        {
            var all = LoadLocked();
            var item = new ApprovalItem
            { Station = station, Title = t, Detail = d, Kind = k };
            all.Add(item);
            if (all.Count > 500) all.RemoveRange(0, all.Count - 500);
            SaveLocked(all);
            return (item, null);
        }
    }

    /// <summary>Chỉ quyết yêu cầu còn pending; quyết rồi không đổi lại.</summary>
    public (ApprovalItem? Item, string? Error) Decide(
        string? id, bool approve, string? note, string decidedBy)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy yêu cầu duyệt " + id);
            if (item.State != "pending")
                return (null, $"yêu cầu đã quyết ({item.StateLabel}), không đổi lại được");
            item.State = approve ? "approved" : "rejected";
            item.DecidedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            item.DecidedBy = decidedBy;
            item.Note = (note ?? "").Trim();
            if (item.Note.Length > 1000) item.Note = item.Note[..1000];
            SaveLocked(all);
            return (item, null);
        }
    }
}

// Sự kiện đẩy Hub 1.1.41 (ý Events over MCP, Cậu phán A 18:40
// 24/12/2026): hàng sự kiện bền seq/cursor tại máy, người nghe giữ
// một yêu cầu GET /events?since=&wait= tối đa 25 giây, có sự kiện mới
// Hub trả ngay, không quét vòng/polling, không Cloudflare/D1. Script
// cơ học 0 token nghe sự kiện ghi biên nhận, không gọi Bee/mô hình.
using System.Text.Json;

namespace MuseHub.Core;

public sealed class HubEvent
{
    public long Seq { get; set; }
    public string ClientId { get; set; } = "";
    public string Type { get; set; } = "";
    public string Station { get; set; } = ""; // trạm chủ sự kiện
    public string Source { get; set; } = ""; // danh tính khóa phát sự kiện
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";
    public string RefId { get; set; } = "";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string Label => $"#{Seq} [{Type}] {Station}: {Title}" +
        (Detail.Length > 0 ? " — " + Detail : "") + $" ({CreatedAt})";
}

/// <summary>Hàng sự kiện lưu bền data/su-kien-hub.json, ghi nguyên tử
/// .tmp rồi thay; seq tăng bền, chống trùng clientId, tín hiệu thức
/// người nghe long-poll ngay khi có sự kiện mới.</summary>
public sealed class EventStore(string file)
{
    private readonly object _lock = new();
    private readonly ManualResetEventSlim _signal = new(false);

    public static readonly string[] Types =
    {
        "station.done", "station.waiting", "command.pending",
        "command.decided", "local.alert", "bridge.receipt",
    };
    public static bool IsType(string? type) =>
        type is not null && Types.Contains(type.Trim());

    private static string Clip(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    public List<HubEvent> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<HubEvent> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<HubEvent>>(
                    File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<HubEvent> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    public long LatestSeq => Load().Select(e => e.Seq).DefaultIfEmpty(0).Max();
    /// <summary>Sự kiện chưa ai xác nhận đọc tại Hub (toàn hàng gần
    /// nhất); người nghe giữ cursor riêng, Hub không xoá theo cursor.</summary>
    public int PendingCount => Load().Count;
    public HubEvent? Latest => Load().OrderBy(e => e.Seq).LastOrDefault();

    public List<HubEvent> Since(long since, string? station = null) => Load()
        .Where(e => e.Seq > since &&
            (station is null || e.Station == station || e.Source == station))
        .OrderBy(e => e.Seq).ToList();

    /// <summary>Long-poll: có sự kiện sau cursor trả ngay; chưa có thì
    /// chờ tín hiệu tối đa waitSeconds (kẹp 0–25), sự kiện mới thức
    /// ngay, không quét vòng. Hết chờ trả rỗng kèm cursor hiện tại.</summary>
    public List<HubEvent> WaitSince(long since, int waitSeconds,
        string? station = null)
    {
        var wait = Math.Clamp(waitSeconds, 0, 25);
        var deadline = DateTime.UtcNow.AddSeconds(wait);
        while (true)
        {
            var items = Since(since, station);
            if (items.Count > 0 || wait == 0) return items;
            var remain = deadline - DateTime.UtcNow;
            if (remain <= TimeSpan.Zero) return items;
            _signal.Reset();
            // Kiểm lại sau Reset để không lỡ sự kiện vừa tới.
            items = Since(since, station);
            if (items.Count > 0) return items;
            _signal.Wait(remain);
        }
    }

    /// <summary>Phát sự kiện; clientId trùng trả sự kiện cũ, không
    /// nhân đôi. Nguồn ép danh tính khóa, không nhận source tự khai.</summary>
    public (HubEvent? Item, bool Added, string? Error) Emit(
        string? clientId, string? type, string station, string source,
        string? title, string? detail, string? refId)
    {
        var t = (type ?? "").Trim();
        if (!IsType(t)) return (null, false, "loại sự kiện chưa hỗ trợ: " + t);
        var subject = Stations.Canonical(station);
        if (subject is null) return (null, false, "trạm sự kiện chưa rõ: " + station);
        var head = Clip(title, 300);
        if (head.Length == 0) return (null, false, "thiếu tiêu đề sự kiện");
        lock (_lock)
        {
            var all = LoadLocked();
            var key = string.IsNullOrWhiteSpace(clientId)
                ? Guid.NewGuid().ToString("N") : Clip(clientId, 200);
            var old = all.FirstOrDefault(e => e.ClientId == key);
            if (old is not null) return (old, false, null);
            var item = new HubEvent
            {
                Seq = all.Select(e => e.Seq).DefaultIfEmpty(0).Max() + 1,
                ClientId = key, Type = t, Station = subject,
                Source = source, Title = head,
                Detail = Clip(detail, 4000), RefId = Clip(refId, 200),
            };
            all.Add(item);
            if (all.Count > 1000) all.RemoveRange(0, all.Count - 1000);
            SaveLocked(all);
            _signal.Set();
            return (item, true, null);
        }
    }

    /// <summary>Quyền phát qua API: trạm chỉ phát sự kiện của chính
    /// mình (station.done/waiting); local.alert chỉ Local/Quan;
    /// command.*/bridge.receipt do Hub tự phát hoặc Quan ghi.</summary>
    public static string? PostError(string identity, string? type,
        string? station)
    {
        var t = (type ?? "").Trim();
        if (!IsType(t)) return "loại sự kiện chưa hỗ trợ: " + t;
        var subject = Stations.Canonical(station) ?? identity;
        if (identity == "Quan") return null;
        if (t == "local.alert")
            return identity == "Local" && subject == "Local"
                ? null : "local.alert chỉ khóa Local hoặc Quan";
        if (t is "station.done" or "station.waiting")
            return subject == identity
                ? null : "trạm chỉ phát sự kiện của chính mình, không mạo danh";
        return t + " do Hub tự phát hoặc Quan ghi, trạm không tự khai";
    }
}

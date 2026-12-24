// Cầu Muse Network qua Quản gia (Cậu phán A 14:36 24/12/2026): khung
// chat riêng từng trạm trong Hub ghi lệnh vào hàng đợi bền kèm seq sảnh,
// Quản gia (Quan) đọc hàng chờ qua API 8765 bằng khóa riêng, gửi qua
// connection Muse Network chính chủ Beacon/Ember/Milo/Rocky/TTS, rồi ghi
// ngược trạng thái đã gửi + biên nhận trạm vào đúng khung chat. Hub
// không giữ cookie/token Muse Network, không gọi thẳng kênh chính chủ
// (không có API công khai cho app ngoài); CDP ShardBrowser chỉ dự phòng
// khi Cậu bấm nút dự phòng. Lệnh nằm hàng đợi nên gọi được bất kể trạm
// đang làm/reset/ngủ: trạm thức nhận qua Quản gia, không mất lệnh.
using System.Text.Json;

namespace MuseHub.Core;

public sealed class BridgeCommand
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public long Seq { get; set; } // seq sảnh bền của tin lệnh gốc
    public string Station { get; set; } = "";
    public string Text { get; set; } = "";
    // pending (chờ Quan chuyển) / sent (Quan đã gửi Muse Network) /
    // receipt (trạm đã biên nhận qua Quan)
    public string State { get; set; } = "pending";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string SentAt { get; set; } = "";
    public string Receipt { get; set; } = "";
    public string ReceiptAt { get; set; } = "";
    public string StateLabel => State switch
    {
        "sent" => "ĐÃ GỬI MUSE NETWORK — CHỜ BIÊN NHẬN",
        "receipt" => "TRẠM ĐÃ BIÊN NHẬN",
        _ => "CHỜ QUAN CHUYỂN",
    };
}

/// <summary>Hàng đợi cầu lưu bền data/cau-muse-network.json, ghi nguyên
/// tử .tmp rồi thay; chống trùng theo Id lệnh (gửi lại không nhân đôi).</summary>
public sealed class MuseNetworkBridgeStore(string file)
{
    private readonly object _lock = new();
    private static string Clip(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>Chỉ 5 trạm đã nối Muse Network mới qua cầu; Quan là cầu,
    /// Local đi Tailnet/Hermes tại máy, không xếp hàng cầu.</summary>
    public static bool IsBridgeStation(string? station) =>
        station is not null && MuseNetwork.Connected.ContainsKey(station);

    public List<BridgeCommand> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<BridgeCommand> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<BridgeCommand>>(
                    File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<BridgeCommand> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    public int PendingCount => Load().Count(i => i.State == "pending");
    public List<BridgeCommand> Pending() => Load()
        .Where(i => i.State == "pending").OrderBy(i => i.Seq).ToList();

    /// <summary>Xếp lệnh vào hàng đợi; Id trùng trả lệnh cũ, không trùng.</summary>
    public (BridgeCommand? Item, bool Added, string? Error) Enqueue(
        string? id, long seq, string station, string? text)
    {
        if (!IsBridgeStation(station))
            return (null, false, $"{station} chưa nối Muse Network, không qua cầu Quan");
        var t = Clip(text, 8000);
        if (t.Length == 0) return (null, false, "thiếu nội dung lệnh");
        lock (_lock)
        {
            var all = LoadLocked();
            var key = string.IsNullOrWhiteSpace(id)
                ? Guid.NewGuid().ToString("N") : id.Trim();
            var old = all.FirstOrDefault(i => i.Id == key);
            if (old is not null) return (old, false, null);
            var item = new BridgeCommand
            { Id = key, Seq = seq, Station = station, Text = t };
            all.Add(item);
            if (all.Count > 500) all.RemoveRange(0, all.Count - 500);
            SaveLocked(all);
            return (item, true, null);
        }
    }

    /// <summary>Quan ghi đã gửi qua Muse Network; gửi lại cùng Id không
    /// đổi trạng thái đã biên nhận, không gửi trùng.</summary>
    public (BridgeCommand? Item, string? Error) MarkSent(string? id)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy lệnh cầu " + id);
            if (item.State == "pending")
            {
                item.State = "sent";
                item.SentAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                SaveLocked(all);
            }
            return (item, null);
        }
    }

    /// <summary>Biên nhận trạm qua Quan: đúng trạm chủ của lệnh, ghi một
    /// lần; biên nhận lại giữ nguyên bản đầu, không ghi đè.</summary>
    public (BridgeCommand? Item, bool Added, string? Error) MarkReceipt(
        string? id, string station, string? receipt)
    {
        var r = Clip(receipt, 8000);
        if (r.Length == 0) return (null, false, "thiếu nội dung biên nhận");
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, false, "không thấy lệnh cầu " + id);
            if (item.Station != station)
                return (null, false, "biên nhận của trạm khác, không ghi thay");
            if (item.State == "receipt") return (item, false, null);
            item.State = "receipt";
            item.Receipt = r;
            item.ReceiptAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (item.SentAt.Length == 0) item.SentAt = item.ReceiptAt;
            SaveLocked(all);
            return (item, true, null);
        }
    }
}

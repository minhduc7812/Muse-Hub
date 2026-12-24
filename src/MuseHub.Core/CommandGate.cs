// Duyệt lệnh AI 1.1.40 (ý Bionic/LM Studio, Cậu phán 13:13 24/12/2026):
// trạm/AI Local đề xuất lệnh qua API 8765 bằng khóa riêng, lệnh nằm chờ
// trong hộp quyết định Radar, Cậu bấm Duyệt/Từ chối trong Hub (hoặc Quan
// quyết qua API). Chỉ lệnh ĐÃ DUYỆT mới được trạm chủ nhận chạy qua
// /commands/execute; từ chối bắt buộc ghi lý do; chạy xong trạm biên
// nhận kết quả. Trạm không tự duyệt lệnh của mình.
using System.Text.Json;

namespace MuseHub.Core;

public sealed class CommandProposal
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Station { get; set; } = "";
    public string Title { get; set; } = "";
    public string Command { get; set; } = "";
    public string Detail { get; set; } = "";
    // pending/approved/rejected/executing/executed/failed
    public string State { get; set; } = "pending";
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string DecidedAt { get; set; } = "";
    public string DecidedBy { get; set; } = "";
    public string Note { get; set; } = "";
    public string Receipt { get; set; } = "";
    public string StateLabel => State switch
    {
        "approved" => "ĐÃ DUYỆT — CHỜ CHẠY",
        "rejected" => "ĐÃ TỪ CHỐI",
        "executing" => "ĐANG CHẠY",
        "executed" => "ĐÃ CHẠY XONG",
        "failed" => "CHẠY LỖI",
        _ => "CHỜ DUYỆT LỆNH",
    };
}

/// <summary>Hàng duyệt lệnh lưu bền data/duyet-lenh-ai.json, ghi nguyên
/// tử .tmp rồi thay; giao diện Hub và API 8765 dùng chung một store.</summary>
public sealed class CommandGateStore(string file)
{
    private readonly object _lock = new();
    private static string Clip(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    public List<CommandProposal> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<CommandProposal> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<CommandProposal>>(
                    File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<CommandProposal> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Quan thấy tất cả; trạm khác chỉ lệnh của chính trạm.</summary>
    public List<CommandProposal> VisibleFor(string? station)
    {
        var all = Load();
        var list = string.IsNullOrWhiteSpace(station) || station == "Quan"
            ? all : all.Where(i => i.Station == station).ToList();
        return list.OrderBy(i => i.State == "pending" ? 0 : 1)
            .ThenBy(i => i.CreatedAt).ToList();
    }

    public int PendingCount => Load().Count(i => i.State == "pending");

    public (CommandProposal? Item, string? Error) Propose(
        string station, string? title, string? command, string? detail)
    {
        var t = Clip(title, 300);
        if (t.Length == 0) return (null, "thiếu title lệnh đề xuất");
        var c = Clip(command, 4000);
        if (c.Length == 0) return (null, "thiếu command nội dung lệnh");
        lock (_lock)
        {
            var all = LoadLocked();
            var item = new CommandProposal
            { Station = station, Title = t, Command = c, Detail = Clip(detail, 4000) };
            all.Add(item);
            if (all.Count > 500) all.RemoveRange(0, all.Count - 500);
            SaveLocked(all);
            return (item, null);
        }
    }

    /// <summary>Chỉ quyết lệnh còn pending; từ chối bắt buộc lý do.</summary>
    public (CommandProposal? Item, string? Error) Decide(
        string? id, bool approve, string? note, string decidedBy)
    {
        var n = Clip(note, 1000);
        if (!approve && n.Length == 0)
            return (null, "từ chối lệnh phải ghi lý do");
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy lệnh đề xuất " + id);
            if (item.State != "pending")
                return (null, $"lệnh đã quyết ({item.StateLabel}), không đổi lại được");
            item.State = approve ? "approved" : "rejected";
            item.DecidedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            item.DecidedBy = decidedBy;
            item.Note = n;
            SaveLocked(all);
            return (item, null);
        }
    }

    /// <summary>Cổng chạy: chỉ trạm chủ, chỉ lệnh đã duyệt, nhận một lần.</summary>
    public (CommandProposal? Item, string? Error) ClaimExecute(
        string? id, string station)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy lệnh đề xuất " + id);
            if (item.Station != station)
                return (null, "lệnh của trạm khác, không nhận chạy thay");
            if (item.State != "approved")
                return (null, $"lệnh chưa được duyệt ({item.StateLabel}), cấm chạy");
            item.State = "executing";
            SaveLocked(all);
            return (item, null);
        }
    }

    /// <summary>Biên nhận sau chạy: trạm chủ ghi kết quả executed/failed.</summary>
    public (CommandProposal? Item, string? Error) Receipt(
        string? id, string station, bool ok, string? receipt)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy lệnh đề xuất " + id);
            if (item.Station != station)
                return (null, "lệnh của trạm khác, không biên nhận thay");
            if (item.State != "executing")
                return (null, $"lệnh chưa nhận chạy ({item.StateLabel})");
            item.State = ok ? "executed" : "failed";
            item.Receipt = Clip(receipt, 4000);
            SaveLocked(all);
            return (item, null);
        }
    }
}

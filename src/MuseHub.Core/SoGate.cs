// Cổng kiểm duyệt Sổ 1.1.8: Sổ gốc vẫn Google, trạm chỉ gửi đề xuất sửa
// qua kênh 8765 bằng khóa riêng; AI Local (khóa Local) hoặc Quan kiểm duyệt.
// Hub KHÔNG ghi thẳng Google Sổ: Cậu duyệt Quản gia mới sửa gốc kèm sao lưu/mã băm/
// nhật ký. Kho Sổ local data/so/so-goc.xlsx là kho sẵn sàng để AI Local nạp
// bản sao lưu đã kiểm, trạm thường không tải file Sổ gốc local.
using System.Security.Cryptography;
using System.Text.Json;

namespace MuseHub.Core;

public sealed class SoProposalItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Station { get; set; } = "";
    public string Tab { get; set; } = "";
    public string Range { get; set; } = "";
    public string OldValue { get; set; } = "";
    public string NewValue { get; set; } = "";
    public string Source { get; set; } = "";
    public string Reason { get; set; } = "";
    public string State { get; set; } = "pending"; // pending/approved/rejected
    public string CreatedAt { get; set; } = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
    public string DecidedAt { get; set; } = "";
    public string DecidedBy { get; set; } = "";
    public string Note { get; set; } = "";
    public string StateLabel => State switch
    {
        "approved" => "ĐÃ DUYỆT",
        "rejected" => "ĐÃ TỪ CHỐI",
        _ => "CHỜ KIỂM DUYỆT",
    };
    public string ChangeLabel => $"{OldValue} → {NewValue}";
}

/// <summary>Đề xuất sửa Sổ lưu bền data/so-de-xuat.json, ghi nguyên tử .tmp.</summary>
public sealed class SoProposalStore(string file)
{
    private readonly object _lock = new();

    public List<SoProposalItem> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<SoProposalItem> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<SoProposalItem>>(File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<SoProposalItem> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    public static List<SoProposalItem> Sorted(IEnumerable<SoProposalItem> items) => items
        .OrderBy(i => i.State == "pending" ? 0 : 1)
        .ThenBy(i => i.State == "pending" ? i.CreatedAt : "")
        .ThenByDescending(i => i.State == "pending" ? "" : i.DecidedAt)
        .ToList();

    /// <summary>Local/Quan thấy tất cả; trạm khác chỉ đề xuất của chính trạm.</summary>
    public List<SoProposalItem> VisibleFor(string? station)
    {
        var all = Load();
        if (string.IsNullOrWhiteSpace(station) || station is "Quan" or "Local")
            return Sorted(all);
        return Sorted(all.Where(i => i.Station == station));
    }

    public int PendingCount => Load().Count(i => i.State == "pending");

    private static string Cut(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    public (SoProposalItem? Item, string? Error) Create(string station,
        string? tab, string? range, string? oldValue, string? newValue,
        string? source, string? reason)
    {
        var t = Cut(tab, 200);
        var r = Cut(range, 200);
        if (t.Length == 0) return (null, "thiếu tab Sổ");
        if (r.Length == 0) return (null, "thiếu range/ô Sổ");
        if (string.IsNullOrWhiteSpace(newValue)) return (null, "thiếu giá trị mới");
        lock (_lock)
        {
            var all = LoadLocked();
            var item = new SoProposalItem
            {
                Station = station, Tab = t, Range = r,
                OldValue = Cut(oldValue, 2000), NewValue = Cut(newValue, 2000),
                Source = Cut(source, 1000), Reason = Cut(reason, 2000),
            };
            all.Add(item);
            if (all.Count > 500) all.RemoveRange(0, all.Count - 500);
            SaveLocked(all);
            return (item, null);
        }
    }

    /// <summary>Chỉ quyết đề xuất còn pending; quyết rồi không đổi lại.</summary>
    public (SoProposalItem? Item, string? Error) Decide(
        string? id, bool approve, string? note, string decidedBy)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var item = all.FirstOrDefault(i => i.Id == (id ?? "").Trim());
            if (item is null) return (null, "không thấy đề xuất sửa Sổ " + id);
            if (item.State != "pending")
                return (null, $"đề xuất đã quyết ({item.StateLabel}), không đổi lại được");
            item.State = approve ? "approved" : "rejected";
            item.DecidedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            item.DecidedBy = decidedBy;
            item.Note = Cut(note, 1000);
            SaveLocked(all);
            return (item, null);
        }
    }
}

public sealed record SoLocalStatus(bool Exists, long Bytes, string Sha256, string ModifiedAt);

/// <summary>Kho Sổ local data/so/so-goc.xlsx. Nạp file mới: kiểm magic ZIP
/// PK, tối đa 32 MB, sao lưu bản cũ theo mốc giờ trong data/so/sao-luu/
/// trước khi ghi đè, ghi nguyên tử .tmp rồi thay. Không tự chuyển dữ liệu
/// Sổ thật, không xoá Google.</summary>
public sealed class SoLocalStore(string soDir)
{
    public const int MaxBytes = 32 * 1024 * 1024;
    public string Dir => soDir;
    public string FilePath => Path.Combine(soDir, "so-goc.xlsx");
    public string BackupDir => Path.Combine(soDir, "sao-luu");
    private readonly object _lock = new();

    public SoLocalStatus Status()
    {
        lock (_lock)
        {
            if (!File.Exists(FilePath)) return new SoLocalStatus(false, 0, "", "");
            var bytes = File.ReadAllBytes(FilePath);
            return new SoLocalStatus(true, bytes.LongLength,
                Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                File.GetLastWriteTime(FilePath).ToString("yyyy-MM-dd HH:mm:ss"));
        }
    }

    public (SoLocalStatus? Status, string? BackupName, string? Error) Save(byte[] bytes)
    {
        if (bytes.Length == 0) return (null, null, "file Sổ local rỗng");
        if (bytes.Length > MaxBytes) return (null, null, "file Sổ local quá 32 MB");
        if (bytes.Length < 2 || bytes[0] != (byte)'P' || bytes[1] != (byte)'K')
            return (null, null, "file không phải xlsx (thiếu magic ZIP PK)");
        lock (_lock)
        {
            Directory.CreateDirectory(soDir);
            string? backupName = null;
            if (File.Exists(FilePath))
            {
                Directory.CreateDirectory(BackupDir);
                backupName = "so-goc-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xlsx";
                var dest = Path.Combine(BackupDir, backupName);
                for (var n = 2; File.Exists(dest); n++)
                {
                    backupName = "so-goc-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + n + ".xlsx";
                    dest = Path.Combine(BackupDir, backupName);
                }
                File.Copy(FilePath, dest);
            }
            var tmp = FilePath + ".tmp";
            File.WriteAllBytes(tmp, bytes);
            File.Move(tmp, FilePath, overwrite: true);
            return (Status(), backupName, null);
        }
    }
}

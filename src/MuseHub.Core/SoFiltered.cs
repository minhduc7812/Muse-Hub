// Sổ đã lọc trong Hub 1.1.24: cùng lược đồ JSON với SoWin
// (du-lieu-so-da-loc.json) để hai app dùng chung một nguồn đã lọc.
// Hub chỉ ĐỌC/tra cứu dữ liệu đã lọc và nhận bản cập nhật từ khóa
// Local/Quan; KHÔNG sửa Sổ gốc. Mọi sửa Sổ vẫn đi cổng kiểm duyệt
// /so-de-xuat (SoGate.cs), Cậu duyệt Quản gia mới sửa gốc kèm sao lưu/mã băm.
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MuseHub.Core;

/// <summary>Một dòng dữ liệu Sổ ĐÃ LỌC (không phải Sổ gốc).</summary>
public sealed class SoFilteredRecord
{
    public string Id { get; set; } = "";
    public string Tab { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Branch { get; set; } = "";
    public string Pgd { get; set; } = "";
    public string Status { get; set; } = "";
    public string Expiry { get; set; } = ""; // yyyy-MM-dd nếu có hạn
    public Dictionary<string, string> Fields { get; set; } = new();

    [JsonIgnore] public string SearchText => string.Join(" ",
        new[] { Tab, Code, Name, Branch, Pgd, Status }
            .Concat(Fields.Select(kv => kv.Key + " " + kv.Value)));
    [JsonIgnore] public string DetailLabel => string.Join(" · ",
        Fields.Take(8).Select(kv => $"{kv.Key}: {kv.Value}"));
    public int? DaysToExpiry(DateOnly today) =>
        DateOnly.TryParseExact(Expiry, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var d) ? d.DayNumber - today.DayNumber : null;
    public string ExpiryLabel(DateOnly today) => DaysToExpiry(today) switch
    {
        null => Expiry.Length == 0 ? "" : "hạn chưa rõ định dạng",
        < 0 => "ĐÃ HẾT HẠN",
        <= 30 => "SẮP HẾT HẠN ≤30 ngày",
        _ => "Còn hạn",
    };
    [JsonIgnore] public string ExpiryLabelNow =>
        ExpiryLabel(DateOnly.FromDateTime(DateTime.Today));
}

public sealed class SoFilteredDataset
{
    public string UpdatedAt { get; set; } = "";
    public string Source { get; set; } = "so-da-loc";
    public List<SoFilteredRecord> Records { get; set; } = new();
}

public sealed record SoFilteredStatus(bool Exists, long Bytes, string Sha256,
    string ModifiedAt, int Records, string UpdatedAt, string Error);

public static class SoFilteredLogic
{
    public const int MaxRecords = 10000;
    public const int MaxJsonChars = 8 * 1024 * 1024;
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true, WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };
    static readonly string[] Forbidden =
        { "password", "token", "secret", "api_key", "apikey", "so_goc",
          "contract_text", "cccd", "cmnd" };

    /// <summary>Bỏ dấu tiếng Việt + thường hoá để tra cứu không dấu.</summary>
    public static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(c == 'đ' ? 'd' : c == 'Đ' ? 'D' : c);
        }
        return sb.ToString().ToLowerInvariant().Trim();
    }

    static void CheckForbidden(JsonElement el, string path)
    {
        if (el.ValueKind == JsonValueKind.Object)
            foreach (var p in el.EnumerateObject())
            {
                if (Forbidden.Any(f => p.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("Dữ liệu đã lọc chứa trường cấm: " + path + p.Name);
                CheckForbidden(p.Value, path + p.Name + ".");
            }
        else if (el.ValueKind == JsonValueKind.Array)
            foreach (var i in el.EnumerateArray()) CheckForbidden(i, path);
    }

    /// <summary>Đọc + kiểm dữ liệu đã lọc: trường cấm, id/tên, trùng id,
    /// hạn đúng yyyy-MM-dd. Ném InvalidDataException khi không đạt —
    /// bản cũ tại máy giữ nguyên, không ghi đè dữ liệu hỏng.</summary>
    public static SoFilteredDataset Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) throw new InvalidDataException("JSON rỗng");
        if (json.Length > MaxJsonChars) throw new InvalidDataException("JSON quá 8 MB");
        using var doc = JsonDocument.Parse(json);
        CheckForbidden(doc.RootElement, "");
        var data = JsonSerializer.Deserialize<SoFilteredDataset>(json, Json)
                   ?? throw new InvalidDataException("JSON rỗng");
        if (data.Records.Count > MaxRecords)
            throw new InvalidDataException($"Quá {MaxRecords} bản ghi đã lọc");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in data.Records)
        {
            if (string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.Name))
                throw new InvalidDataException("Bản ghi thiếu id/tên: " + r.Id);
            if (!ids.Add(r.Id.Trim()))
                throw new InvalidDataException("Trùng id bản ghi: " + r.Id);
            if (r.Expiry.Length > 0 && !DateOnly.TryParseExact(r.Expiry, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                throw new InvalidDataException("Hạn không đúng yyyy-MM-dd: " + r.Id);
            r.Fields ??= new();
        }
        data.Source = "so-da-loc";
        return data;
    }

    /// <summary>Tra cứu: mọi từ khoá phải khớp (không dấu); mã khớp
    /// tuyệt đối xếp đầu — cùng luật SoWin.</summary>
    public static List<SoFilteredRecord> Search(
        IEnumerable<SoFilteredRecord> records, string? query, string? tab = null)
    {
        var q = Norm(query);
        var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var hits = new List<SoFilteredRecord>();
        foreach (var r in records)
        {
            if (!string.IsNullOrEmpty(tab) && tab != "Tất cả" && r.Tab != tab) continue;
            var text = Norm(r.SearchText);
            if (tokens.All(t => text.Contains(t))) hits.Add(r);
        }
        hits.Sort((a, b) =>
        {
            int c = (q.Length > 0 && Norm(b.Code) == q)
                .CompareTo(q.Length > 0 && Norm(a.Code) == q);
            if (c != 0) return c;
            c = (q.Length > 0 && Norm(b.Name).StartsWith(q))
                .CompareTo(q.Length > 0 && Norm(a.Name).StartsWith(q));
            if (c != 0) return c;
            c = string.Compare(a.Tab, b.Tab, StringComparison.Ordinal);
            return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });
        return hits;
    }

    public static List<string> Tabs(IEnumerable<SoFilteredRecord> records) =>
        new[] { "Tất cả" }.Concat(records.Select(r => r.Tab)
            .Where(t => t.Length > 0).Distinct().OrderBy(t => t)).ToList();

    public static (int Total, int Expired, int Expiring30, Dictionary<string, int> ByTab)
        Stats(IEnumerable<SoFilteredRecord> records, DateOnly today)
    {
        int total = 0, expired = 0, expiring = 0; var byTab = new Dictionary<string, int>();
        foreach (var r in records)
        {
            total++; byTab[r.Tab] = byTab.GetValueOrDefault(r.Tab) + 1;
            var d = r.DaysToExpiry(today);
            if (d < 0) expired++; else if (d is >= 0 and <= 30) expiring++;
        }
        return (total, expired, expiring, byTab);
    }
}

/// <summary>Kho dữ liệu Sổ đã lọc tại máy Hub:
/// data/so/du-lieu-so-da-loc.json. Nạp bản mới (khóa Local/Quan qua
/// /so-da-loc): kiểm lược đồ/trường cấm trước, sao lưu bản cũ theo mốc
/// giờ trong data/so/sao-luu-da-loc/, ghi nguyên tử .tmp rồi thay.</summary>
public sealed class SoFilteredStore(string soDir)
{
    public string Dir => soDir;
    public string FilePath => Path.Combine(soDir, "du-lieu-so-da-loc.json");
    public string BackupDir => Path.Combine(soDir, "sao-luu-da-loc");
    private readonly object _lock = new();

    public (SoFilteredDataset Data, SoFilteredStatus Status) Load()
    {
        lock (_lock) return LoadLocked();
    }

    private (SoFilteredDataset Data, SoFilteredStatus Status) LoadLocked()
    {
        if (!File.Exists(FilePath))
            return (new SoFilteredDataset(),
                new SoFilteredStatus(false, 0, "", "", 0, "", ""));
        var bytes = File.ReadAllBytes(FilePath);
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var modified = File.GetLastWriteTime(FilePath).ToString("yyyy-MM-dd HH:mm:ss");
        try
        {
            var data = SoFilteredLogic.Parse(Encoding.UTF8.GetString(bytes));
            return (data, new SoFilteredStatus(true, bytes.LongLength, sha,
                modified, data.Records.Count, data.UpdatedAt, ""));
        }
        catch (Exception ex)
        {
            // File tại máy hỏng: báo rõ, không bịa bản ghi, không tự xoá.
            return (new SoFilteredDataset(), new SoFilteredStatus(true,
                bytes.LongLength, sha, modified, 0, "", ex.Message));
        }
    }

    public SoFilteredStatus Status() => Load().Status;

    public (SoFilteredStatus? Status, string? BackupName, string? Error) Save(string json)
    {
        SoFilteredDataset data;
        try { data = SoFilteredLogic.Parse(json); }
        catch (Exception ex) { return (null, null, ex.Message); }
        lock (_lock)
        {
            Directory.CreateDirectory(soDir);
            string? backupName = null;
            if (File.Exists(FilePath))
            {
                Directory.CreateDirectory(BackupDir);
                backupName = "du-lieu-so-da-loc-"
                    + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
                var dest = Path.Combine(BackupDir, backupName);
                for (var n = 2; File.Exists(dest); n++)
                {
                    backupName = "du-lieu-so-da-loc-"
                        + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + n + ".json";
                    dest = Path.Combine(BackupDir, backupName);
                }
                File.Copy(FilePath, dest);
            }
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp,
                JsonSerializer.Serialize(data, SoFilteredLogic.Json), new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
            return (LoadLocked().Status, backupName, null);
        }
    }
}

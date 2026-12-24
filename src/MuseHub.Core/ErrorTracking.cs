// Chưng cất ý Rustrak (lọc reel 23/12/2026, KHÔNG cài Rustrak/Sentry,
// không gửi lỗi ra ngoài): gom lỗi Hub/trạm theo fingerprint, lọc bí
// mật trước khi ghi, nạp 2 pha (ghi thô JSONL ngay rồi mới gom), sức
// khỏe theo version, cờ lỗi mới/tái phát cho Milo QA ký duyệt.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

public sealed class ErrorGroup
{
    public string Fingerprint { get; set; } = "";
    public string Title { get; set; } = "";
    public string Source { get; set; } = "";      // Hub / trạm / AI Local...
    public string Level { get; set; } = "error";  // error|warning|info
    public long Count { get; set; }
    public string FirstSeen { get; set; } = "";
    public string LastSeen { get; set; } = "";
    public string FirstVersion { get; set; } = "";
    public string LastVersion { get; set; } = "";
    public List<string> Versions { get; set; } = new();
    public List<string> Stations { get; set; } = new();
    public string Status { get; set; } = "open";  // open|resolved
    public string ResolvedAt { get; set; } = "";
    public bool Regression { get; set; }
    public string Sample { get; set; } = "";      // mẫu đã lọc bí mật
    public string Label => $"{(Regression ? "TÁI PHÁT · " : "")}{Title} ×{Count} · {Source} · bản {LastVersion} · {Status}";
}

/// <summary>Kho lỗi bền: data/loi-hub.json (nhóm) + data/loi-tho.jsonl
/// (pha 1 ghi thô đã lọc, pha 2 gom nhóm). Ghi nguyên tử .tmp.</summary>
public sealed class ErrorStore(string file, string? rawFile = null)
{
    private readonly object _lock = new();
    private string RawFile => rawFile ?? Path.Combine(
        Path.GetDirectoryName(file) ?? ".", "loi-tho.jsonl");

    private static readonly Regex[] SecretPatterns =
    {
        // JSON dạng {"token": "abc123"} — Milo DỪNG 1.1.38 bắt lọt, lọc trước.
        new(@"(?i)[""']?(token|password|passwd|secret|api[_-]?key|authorization|bearer)[""']?\s*[:=]\s*[""'][^""']*[""']"),
        new(@"(?i)(token|password|passwd|secret|api[_-]?key|authorization|bearer)\s*[:=]?\s*\S+"),
        new(@"\b[A-Za-z0-9_\-]{32,}\b"),                 // khóa dài
        new(@"(?i)[A-Z]:\\[^\s""']+"),                   // đường dẫn Windows
        new(@"/home/[^\s""']+"),                          // đường dẫn nhà
        new(@"\b\d{9,}\b"),                               // số dài (MST/tài khoản)
    };

    public static string Scrub(string? s, int max = 500)
    {
        var t = (s ?? "").Trim();
        foreach (var rx in SecretPatterns) t = rx.Replace(t, "[đã lọc]");
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>Fingerprint: chuẩn hoá bỏ số/guid/đường dẫn rồi SHA-256
    /// ngắn — cùng một lỗi khác số liệu vẫn gom một nhóm.</summary>
    public static string Fingerprint(string source, string title, string? detail)
    {
        var norm = Regex.Replace(title.ToLowerInvariant(), // chi tieu de: chi tiet doi so khong tach nhom
            @"[0-9a-f]{8}-[0-9a-f-]{27,}|\d+|[a-z]:\\[^\s]+|/home/[^\s]+", "#");
        norm = Regex.Replace(norm, @"\s+", " ").Trim();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(source + "|" + norm));
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public List<ErrorGroup> Load()
    {
        lock (_lock)
        {
            try
            {
                if (File.Exists(file))
                    return JsonSerializer.Deserialize<List<ErrorGroup>>(
                        File.ReadAllText(file)) ?? new();
            }
            catch { }
            return new();
        }
    }

    private void SaveLocked(List<ErrorGroup> items)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(items,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    /// <summary>Báo lỗi: pha 1 ghi thô đã lọc vào JSONL ngay, pha 2 gom
    /// nhóm. Trả (nhóm, là lỗi mới, là tái phát).</summary>
    public (ErrorGroup Group, bool IsNew, bool IsRegression) Report(
        string source, string title, string? detail = null,
        string level = "error", string? version = null,
        string? station = null, DateTime? now = null)
    {
        var at = (now ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
        var ver = string.IsNullOrWhiteSpace(version) ? Updater.CurrentVersion : version.Trim();
        var cleanTitle = Scrub(title, 200);
        if (cleanTitle.Length == 0) cleanTitle = "(lỗi không tiêu đề)";
        var sample = Scrub(detail);
        var fp = Fingerprint(source, cleanTitle, sample);
        lock (_lock)
        {
            // Pha 1: ghi thô đã lọc, không chờ gom.
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RawFile)!);
                File.AppendAllText(RawFile, JsonSerializer.Serialize(new
                { at, source, station = station ?? "", level, version = ver,
                  fingerprint = fp, title = cleanTitle, sample }) + "\n");
            }
            catch { /* pha 2 vẫn gom được */ }
            // Pha 2: gom nhóm.
            var all = Load();
            var g = all.FirstOrDefault(x => x.Fingerprint == fp);
            bool isNew = g is null, regression = false;
            if (g is null)
            {
                g = new ErrorGroup { Fingerprint = fp, Title = cleanTitle,
                    Source = source, Level = level, FirstSeen = at,
                    FirstVersion = ver };
                all.Add(g);
            }
            else if (g.Status == "resolved")
            {
                regression = true; g.Regression = true;
                g.Status = "open"; g.ResolvedAt = "";
            }
            g.Count++; g.LastSeen = at; g.LastVersion = ver; g.Sample = sample;
            if (!g.Versions.Contains(ver)) g.Versions.Add(ver);
            var st = (station ?? "").Trim();
            if (st.Length > 0 && !g.Stations.Contains(st)) g.Stations.Add(st);
            SaveLocked(all);
            return (g, isNew, regression);
        }
    }

    public bool Resolve(string fingerprint, DateTime? now = null)
    {
        lock (_lock)
        {
            var all = Load();
            var g = all.FirstOrDefault(x => x.Fingerprint == fingerprint);
            if (g is null) return false;
            g.Status = "resolved"; g.Regression = false;
            g.ResolvedAt = (now ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss");
            SaveLocked(all);
            return true;
        }
    }

    /// <summary>Sức khỏe theo version: số nhóm/lượt lỗi từng bản Hub.</summary>
    public List<(string Version, int Groups, long Events, int Open)> ReleaseHealth() =>
        Load().SelectMany(g => g.Versions.Select(v => (v, g)))
            .GroupBy(x => x.v)
            .Select(gr => (gr.Key, gr.Count(),
                gr.Sum(x => x.g.Count),
                gr.Count(x => x.g.Status == "open")))
            .OrderBy(x => x.Key).ToList();

    public string Summary()
    {
        var all = Load();
        if (all.Count == 0) return "Lỗi gom: chưa có lỗi nào ghi nhận.";
        return $"Lỗi gom: {all.Count} nhóm · {all.Sum(g => g.Count)} lượt · " +
               $"{all.Count(g => g.Status == "open")} đang mở · " +
               $"{all.Count(g => g.Regression)} tái phát.";
    }
}

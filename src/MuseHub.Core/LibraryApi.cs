// Cổng thư viện 2 chiều qua Tailscale 8765 (bản mới 1.0.0, 22/12/2026).
// Trạm tra/đọc/ghi Vault/Bộ não 1/Bộ não 2/ZeroMem bằng khóa riêng trạm.
// Không xoá file qua API. Ghi: khóa một trạm, mã băm, biên nhận sảnh chung.
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record LibraryApiResult(string Status, string Payload, TailMessage? Receipt = null);

public sealed class LibraryGate(Func<string> rootOf, TailscaleHallStore? hall = null)
{
    public const int MaxContentChars = 512 * 1024;
    public const int MaxBinaryBytes = 32 * 1024 * 1024;
    private static readonly string[] Exts = { ".md", ".txt", ".json", ".epub" };
    private readonly object _writeLock = new();
    private string? _writer;

    /// <summary>Khóa ghi một trạm: trạm khác đang ghi thì từ chối (409).</summary>
    public bool TryEnterWrite(string station)
    {
        lock (_writeLock)
        {
            if (_writer is not null && _writer != station) return false;
            _writer = station; return true;
        }
    }
    public void ExitWrite(string station)
    {
        lock (_writeLock) { if (_writer == station) _writer = null; }
    }
    public string? CurrentWriter { get { lock (_writeLock) return _writer; } }

    private static string Json(object o) => JsonSerializer.Serialize(o,
        new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private static LibraryApiResult Err(string status, string error) =>
        new(status, Json(new { ok = false, error }));

    /// <summary>Nhóm thư viện chuẩn từ tên/alias không dấu: vault, zeromem,
    /// bo-nao-1, bo-nao-2. Ngoài 4 nhóm = null.</summary>
    public static string? CanonicalGroup(string? group)
    {
        var flat = Stations.StripDiacritics((group ?? "").Trim()).ToLowerInvariant()
            .Replace(' ', '-').Replace('_', '-');
        return flat switch
        {
            "vault" or "bo-nao-thu-2" => "Vault",
            "zeromem" or "zero-mem" => "ZeroMem",
            "bo-nao-1" or "memory" => "Bộ não 1",
            "bo-nao-2" => "Bộ não 2",
            "bo-truyen" or "truyen" or "sach" => "Bộ truyện",
            "du-an-video" or "video" => "Dự án Video",
            _ => null,
        };
    }

    private string? GroupDir(string group, bool create = false)
    {
        var root = rootOf();
        if (string.IsNullOrWhiteSpace(root)) return null;
        var def = LibraryScanner.GroupDefs.First(g => g.Name == group);
        foreach (var alias in def.Aliases)
        {
            var dir = Path.Combine(root, alias);
            if (Directory.Exists(dir)) return dir;
        }
        if (!create) return null;
        var fresh = Path.Combine(root, group);
        Directory.CreateDirectory(fresh);
        return fresh;
    }

    /// <summary>Đường dẫn tương đối an toàn trong nhóm: chặn rooted, ..,
    /// thoát thư mục, loại file ngoài .md/.txt/.json. Null = bị chặn.</summary>
    public string? ResolvePath(string group, string? rel, bool createDir = false)
    {
        var dir = GroupDir(group, createDir);
        if (dir is null) return null;
        var clean = (rel ?? "").Trim().Replace('\\', '/');
        if (clean.Length == 0 || clean.StartsWith('/') || clean.Contains(':')) return null;
        var parts = clean.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p is "." or "..")) return null;
        if (!Exts.Contains(Path.GetExtension(parts[^1]), StringComparer.OrdinalIgnoreCase)) return null;
        var full = Path.GetFullPath(Path.Combine(new[] { dir }.Concat(parts).ToArray()));
        var rootFull = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar)
            + Path.DirectorySeparatorChar;
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private IEnumerable<(string Rel, string Full)> Files(string group)
    {
        var dir = GroupDir(group);
        if (dir is null) return Array.Empty<(string, string)>();
        try
        {
            return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Where(f => Exts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .Select(f => (Path.GetRelativePath(dir, f).Replace('\\', '/'), f)).ToList();
        }
        catch { return Array.Empty<(string, string)>(); }
    }

    private static object FileJson(string group, string rel, string full) => new
    {
        group, path = rel, bytes = new FileInfo(full).Length,
        modified = File.GetLastWriteTime(full).ToString("yyyy-MM-dd HH:mm:ss"),
    };

    /// <summary>Định tuyến /library*. station = danh tính theo khóa riêng;
    /// null (khóa chung/sai) bị 401 — thư viện chỉ mở cho khóa trạm.</summary>
    public LibraryApiResult Route(string method, string path,
        IReadOnlyDictionary<string, string> query, string body, string? station)
    {
        if (station is null)
            return Err("401 Unauthorized", "thư viện cần khóa riêng của trạm (X-Hub-Token)");
        if (method == "DELETE")
            return Err("405 Method Not Allowed", "không xoá file thư viện qua API");
        if (method == "GET" && path == "/library")
        {
            var groups = LibraryScanner.GroupDefs.Select(g => new
            { group = g.Name, count = Files(g.Name).Count() }).ToList();
            return new("200 OK", Json(new { ok = true, groups, total = groups.Sum(g => g.count) }));
        }
        if (method == "GET" && path == "/library/search")
        {
            var q = query.TryGetValue("q", out var v) ? v.Trim() : "";
            if (q.Length == 0) return Err("400 Bad Request", "thiếu q tra cứu");
            var only = query.TryGetValue("group", out var gv) ? CanonicalGroup(gv) : null;
            if (query.ContainsKey("group") && only is null)
                return Err("400 Bad Request", "nhóm không phải Vault/Bộ não 1/Bộ não 2/ZeroMem/Bộ truyện/Dự án Video");
            var hits = new List<object>();
            foreach (var g in LibraryScanner.GroupDefs.Where(g => only is null || g.Name == only))
                foreach (var (rel, full) in Files(g.Name))
                {
                    if (hits.Count >= 100) break;
                    var nameHit = rel.Contains(q, StringComparison.OrdinalIgnoreCase);
                    var contentHit = !nameHit && !full.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) && SafeRead(full).Contains(q, StringComparison.OrdinalIgnoreCase);
                    if (nameHit || contentHit) hits.Add(FileJson(g.Name, rel, full));
                }
            return new("200 OK", Json(new { ok = true, q, hits }));
        }
        if (method == "GET" && path == "/library/file")
        {
            var group = CanonicalGroup(query.TryGetValue("group", out var g) ? g : null);
            var rel = query.TryGetValue("path", out var p) ? p : null;
            if (group is null) return Err("400 Bad Request", "nhóm không hợp lệ");
            var full = ResolvePath(group, rel);
            if (full is null) return Err("403 Forbidden", "đường dẫn bị chặn (thoát thư mục/loại file)");
            if (!File.Exists(full)) return Err("404 Not Found", "không có file này trong thư viện");
            if (full.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
            {
                var data = File.ReadAllBytes(full);
                return new("200 OK", Json(new
                {
                    ok = true, group, path = rel!.Replace('\\', '/'),
                    contentBase64 = Convert.ToBase64String(data),
                    bytes = data.Length, sha256 = Sha256Bytes(data),
                }));
            }
            var content = SafeRead(full);
            return new("200 OK", Json(new
            {
                ok = true, group, path = rel!.Replace('\\', '/'), content,
                bytes = Encoding.UTF8.GetByteCount(content), sha256 = Sha256(content),
            }));
        }
        if (method == "POST" && path == "/library/file") return Write(body, station);
        return Err("404 Not Found", "không có đường thư viện này");
    }

    private LibraryApiResult Write(string body, string station)
    {
        string groupRaw = "", rel = "", content = "", contentBase64 = "", expectedSha = "", clientId = "";
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            var r = doc.RootElement;
            string Get(string k) => r.TryGetProperty(k, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            groupRaw = Get("group"); rel = Get("path"); content = Get("content"); contentBase64 = Get("contentBase64"); expectedSha = Get("sha256"); clientId = Get("clientId");
        }
        catch { return Err("400 Bad Request", "JSON không đọc được"); }
        var group = CanonicalGroup(groupRaw);
        if (group is null) return Err("400 Bad Request", "nhóm không hợp lệ");
        var isEpub = rel.EndsWith(".epub", StringComparison.OrdinalIgnoreCase);
        byte[]? binary = null;
        if (isEpub)
        {
            if (contentBase64.Length == 0) return Err("400 Bad Request", "EPUB cần contentBase64");
            try { binary = Convert.FromBase64String(contentBase64); }
            catch { return Err("400 Bad Request", "contentBase64 không hợp lệ"); }
            if (binary.Length == 0 || binary.Length > MaxBinaryBytes)
                return Err("413 Payload Too Large", $"EPUB tối đa {MaxBinaryBytes} byte");
            if (binary.Length < 4 || binary[0] != 0x50 || binary[1] != 0x4B)
                return Err("400 Bad Request", "file .epub không đúng định dạng ZIP/EPUB");
            if (expectedSha.Length > 0 && !string.Equals(expectedSha, Sha256Bytes(binary), StringComparison.OrdinalIgnoreCase))
                return Err("400 Bad Request", "SHA-256 gửi kèm không khớp nội dung EPUB");
        }
        else
        {
            if (content.Length == 0) return Err("400 Bad Request", "thiếu content");
            if (content.Length > MaxContentChars)
                return Err("413 Payload Too Large", $"file chữ tối đa {MaxContentChars} ký tự");
        }
        if (!TryEnterWrite(station))
            return Err("409 Conflict", $"thư viện đang được {CurrentWriter} ghi, thử lại sau");
        try
        {
            var full = ResolvePath(group, rel, createDir: true);
            if (full is null) return Err("403 Forbidden", "đường dẫn bị chặn (thoát thư mục/loại file)");
            if (File.Exists(full))
                return Err("409 Conflict", "file đã tồn tại trong thư viện, không ghi đè im lặng");
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            var tmp = full + ".tmp-" + Guid.NewGuid().ToString("N")[..8];
            if (binary is not null) File.WriteAllBytes(tmp, binary);
            else File.WriteAllText(tmp, content, new UTF8Encoding(false));
            File.Move(tmp, full, overwrite: false);
            var writtenBytes = File.ReadAllBytes(full);
            var sha = Sha256Bytes(writtenBytes);
            var bytes = writtenBytes.Length;
            var cleanRel = rel.Replace('\\', '/');
            TailMessage? receipt = null;
            if (hall is not null)
            {
                var id = clientId.Length > 0 ? "lib-" + clientId : "lib-" + Guid.NewGuid().ToString("N");
                (receipt, _) = hall.Add(station, "@tatca",
                    $"BIEN-NHAN thư viện: {station} ghi {group}/{cleanRel} · {bytes} byte · SHA-256 {sha}",
                    "library", "tailscale", id);
            }
            return new("200 OK", Json(new
            { ok = true, group, path = cleanRel, bytes, sha256 = sha, writer = station }), receipt);
        }
        finally { ExitWrite(station); }
    }

    private static string SafeRead(string full)
    {
        try
        {
            var info = new FileInfo(full);
            if (info.Length > MaxContentChars * 4) return "";
            return File.ReadAllText(full);
        }
        catch { return ""; }
    }
    public static string Sha256(string content) => Sha256Bytes(Encoding.UTF8.GetBytes(content));
    public static string Sha256Bytes(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}

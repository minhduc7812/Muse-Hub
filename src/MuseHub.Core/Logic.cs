// Module lõi tái dùng từ bản cũ (Logic.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

// Trích gọn từ Logic.cs bản cũ: chỉ phần vỏ 1.0.0 thật sự gọi. Bỏ SessionChecker/CookieCleaner/
// BrowserLauncher/WebViews/ComposerScript/ViewCache/ChatTabs/ProfileCard/StationStatus (mẫu/cũ).
public sealed record CustomStation(string Name, string Mail);

public static class Stations
{
    // V16: trạm Cậu tự thêm bằng nút Thêm trạm, nạp từ data/tram-tuy-chinh.json.
    private static readonly List<CustomStation> _custom = new();
    public static IReadOnlyList<CustomStation> Custom => _custom;
    public static bool IsCustom(string? name) => name is not null && _custom.Any(c => c.Name == name);
    /// <summary>Mail đăng nhập trạm hiện dưới tên, trạm tự thêm theo form.</summary>
    public static string MailFor(string? name) => name switch
    {
        "Quan" => "tongquan7812@outlook.com.vn",
        "TTS" => "daoduc7812@gmail.com",
        "Beacon" => "ducdao7812@outlook.com.vn",
        "Ember" => "minhduc.anhhao78@outlook.com.vn",
        "Milo" => "minhducdao7812@outlook.com.vn",
        "Chính" => "minhduc7812@gmail.com",
        _ => _custom.FirstOrDefault(c => c.Name == name)?.Mail ?? "",
    };
    public static void SetCustom(IEnumerable<CustomStation> custom)
    {
        _custom.Clear();
        foreach (var c in custom ?? Array.Empty<CustomStation>())
            if (ValidateCustom(c.Name, c.Mail) is null && Canonical(c.Name) is null) _custom.Add(c);
    }
    /// <summary>Kiểm tên/mail trạm mới: null = đạt, ngược lại lý do lỗi hiện cho Cậu.</summary>
    public static string? ValidateCustom(string? name, string? mail)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "Chưa nhập tên trạm.";
        if (n.Any(char.IsWhiteSpace) || n.Contains('@')) return "Tên trạm 1 từ, không khoảng trắng/@ để gọi @tên trong sảnh.";
        if (Canonical(n) is not null) return $"Đã có trạm {Canonical(n)} rồi.";
        if (string.Equals(n, "PA2", StringComparison.OrdinalIgnoreCase)) return "Trạm này đã bỏ theo phán Cậu.";
        var m = (mail ?? "").Trim();
        if (!Regex.IsMatch(m, @"^[^@\s]+@[^@\s]+\.[^@\s]+$")) return "Mail chưa đúng dạng ten@domain.";
        return null;
    }
    public static (string Name, string Role, string State)[] All =>
        Defaults.Concat(_custom.Select(c => (c.Name, $"Trạm tự thêm · {c.Mail}", "Cần đăng nhập"))).ToArray();
    private static readonly (string Name, string Role, string State)[] Defaults =
    {
        ("Quan", "Điều phối · báo cáo · tongquan7812@outlook.com.vn", "Đang thức"),
        ("Beacon", "Dịch Mao Sơn Quỷ Vương", "Đang thức"),
        ("Ember", "Tải nguồn · dịch Âm Gian", "Đang thức"),
        ("Milo", "Ghế ký", "Đang thức"),
        ("Rocky", "Build TTVH", "Đóng băng"),
        ("TTS", "Giọng đọc", "Cần đăng nhập"),
        ("Local", "AI Local · Hermes/n8n", "Đang thức"),
        ("Chính", "Trạm Chính · minhduc7812@gmail.com", "Đang thức"),
    };
    public static bool IsValid(string? name) => name is not null && All.Any(s => s.Name == name);
    /// <summary>Chuẩn hoá tên trạm không phân biệt hoa thường/dấu: @ember/@EMBER -> Ember, @quan -> Quan.</summary>
    public static string? Canonical(string? name)
        => name is null ? null : All.FirstOrDefault(s => string.Equals(
            StripDiacritics(s.Name), StripDiacritics(name.Trim()), StringComparison.OrdinalIgnoreCase)).Name;
    /// <summary>Bỏ dấu tiếng Việt để nhận @tấtcả như @tatca.</summary>
    /// <summary>V25: tên QA/QS hiện nguyên, thư mục/file dùng QA-QS.</summary>
    public static string PathSegment(string name)
    {
        var seg = Regex.Replace((name ?? "").Trim(), @"[/\\:*?""<>|]", "-");
        return seg.Length == 0 || seg is "." or ".." ? "tram" : seg;
    }
    public static string StripDiacritics(string text)
    {
        var normalized = (text ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in normalized)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}

/// <summary>Đường dẫn dữ liệu Hub dưới thư mục gốc (mặc định %LOCALAPPDATA%\MuseHub).</summary>
public sealed class HubPaths(string root)
{
    public string Root { get; } = root;
    public string ProfileDir(string station)
    {
        if (!Stations.IsValid(station)) throw new ArgumentException($"Trạm không hợp lệ: {station}");
        return Path.Combine(Root, "profiles", Stations.PathSegment(station));
    }
    public string DataDir => Path.Combine(Root, "data");
    public string HallFile => Path.Combine(DataDir, "sanh-chung.json");
    public string ChatFile(string station)
    {
        if (!Stations.IsValid(station)) throw new ArgumentException($"Trạm không hợp lệ: {station}");
        return Path.Combine(DataDir, $"chat-{Stations.PathSegment(station).ToLowerInvariant()}.json");
    }
    public string SettingsFile => Path.Combine(DataDir, "settings.json");
    public string CustomStationsFile => Path.Combine(DataDir, "tram-tuy-chinh.json");
    public string DefaultLibrary => Path.Combine(Root, "library");
}


/// <summary>V16 lưu bền trạm tự thêm: data/tram-tuy-chinh.json [{name, mail}].</summary>
public static class CustomStationStore
{
    public static List<CustomStation> Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return new();
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var list = new List<CustomStation>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var mail = el.TryGetProperty("mail", out var m) ? m.GetString() ?? "" : "";
                list.Add(new CustomStation(name.Trim(), mail.Trim()));
            }
            return list;
        }
        catch { return new(); }
    }
    public static void Save(string file, IEnumerable<CustomStation> custom)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var json = JsonSerializer.Serialize(custom.Select(c => new { name = c.Name, mail = c.Mail }),
            new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        File.WriteAllText(file, json);
    }
    public static string? Add(string file, string name, string mail)
    {
        Stations.SetCustom(Load(file));
        var err = Stations.ValidateCustom(name, mail);
        if (err is not null) return err;
        var list = Load(file); list.Add(new CustomStation(name.Trim(), mail.Trim()));
        Save(file, list); Stations.SetCustom(list); return null;
    }
    /// <summary>V20 gỡ PA2 khỏi trạm tự thêm; 1.1.53 Chính là trạm mặc định
    /// theo phán Cậu 25/12/2026 nên không gỡ nữa.</summary>
    public static bool RemoveLegacyPa2(string file)
    {
        var list = Load(file);
        var kept = list.Where(c => !string.Equals(c.Name, "PA2", StringComparison.OrdinalIgnoreCase)).ToList();
        if (kept.Count == list.Count) return false;
        Save(file, kept); Stations.SetCustom(kept); return true;
    }
    public static bool Remove(string file, string name)
    {
        var list = Load(file);
        var kept = list.Where(c => c.Name != name).ToList();
        if (kept.Count == list.Count) return false;
        Save(file, kept); Stations.SetCustom(kept); return true;
    }
}


public sealed record ChatMessage(string Id, string Sender, string Text, DateTime Time, string Kind, string Source = "local")
{
    public IReadOnlyList<string> Mentions => ChatFilter.ExtractMentions(Text);
}

public static class ChatFilter
{
    private static readonly Regex MentionRx = new(@"@([\p{L}\p{N}]+(?:/[\p{L}\p{N}]+)*)", RegexOptions.Compiled);
    public static IReadOnlyList<string> ExtractMentions(string text)
        => MentionRx.Matches(text ?? "")
            .Select(m => Stations.Canonical(m.Groups[1].Value))
            .Where(n => n is not null)
            .Select(n => n!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

}

public sealed class ChatStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };
    public string FilePath { get; } = filePath;

    public List<ChatMessage> Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new();
            var json = File.ReadAllText(FilePath);
            return JsonSerializer.Deserialize<List<ChatMessage>>(json) ?? new();
        }
        catch { return new(); }
    }

    public void Save(IEnumerable<ChatMessage> messages)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(messages.ToList(), JsonOpts));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public ChatMessage Append(string sender, string text, string kind, string source = "local")
    {
        var all = Load();
        var msg = new ChatMessage(Guid.NewGuid().ToString("N"), sender, text.Trim(), DateTime.Now, kind, source);
        all.Add(msg);
        Save(all);
        return msg;
    }

    /// <summary>V37: thêm tin từ kênh Tailscale giữ nguyên Id, chống trùng.</summary>
    public bool AppendExisting(ChatMessage msg)
    {
        var all = Load();
        if (all.Any(m => m.Id == msg.Id)) return false;
        all.Add(msg);
        Save(all.OrderBy(m => m.Time).ToList());
        return true;
    }
}

public sealed record LibraryGroup(string Name, string? Dir, int Count, IReadOnlyList<string> Files);
public sealed record LibraryScan(string Root, bool RootExists, IReadOnlyList<LibraryGroup> Groups, int Total);

public static class LibraryScanner
{
    public static readonly (string Name, string[] Aliases)[] GroupDefs =
    {
        ("Vault", new[] { "Vault", "vault", "bo-nao-thu-2" }),
        ("ZeroMem", new[] { "ZeroMem", "zeromem", "zero-mem" }),
        ("Bộ não 1", new[] { "Bộ não 1", "bo-nao-1", "memory", "Memory" }),
        ("Bộ não 2", new[] { "Bộ não 2", "bo-nao-2", "bo-nao-thu-2" }),
        ("Bộ truyện", new[] { "Bộ truyện", "bo-truyen", "truyen", "sach" }),
        ("Dự án Video", new[] { "Dự án Video", "du-an-video", "video" }),
    };
    private static readonly string[] Exts = { ".md", ".txt", ".json", ".epub" };

    // Quét chỉ đọc: không sửa/xoá file thư viện.
    public static LibraryScan Scan(string root)
    {
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            return new LibraryScan(root ?? "", false,
                GroupDefs.Select(g => new LibraryGroup(g.Name, null, 0, Array.Empty<string>())).ToList(), 0);

        var groups = new List<LibraryGroup>();
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, aliases) in GroupDefs)
        {
            var dir = aliases.Select(a => Path.Combine(root, a))
                .FirstOrDefault(d => Directory.Exists(d) && !claimed.Contains(Path.GetFullPath(d)));
            if (dir is null) { groups.Add(new LibraryGroup(name, null, 0, Array.Empty<string>())); continue; }
            claimed.Add(Path.GetFullPath(dir));
            var files = SafeEnumerate(dir)
                .Where(f => Exts.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
            groups.Add(new LibraryGroup(name, dir, files.Count, files));
        }
        return new LibraryScan(root, true, groups, groups.Sum(g => g.Count));
    }

    public static IReadOnlyList<string> Search(LibraryScan scan, string keyword)
    {
        if (string.IsNullOrWhiteSpace(keyword)) return Array.Empty<string>();
        return scan.Groups.SelectMany(g => g.Files)
            .Where(f => Path.GetFileName(f).Contains(keyword.Trim(), StringComparison.OrdinalIgnoreCase))
            .Take(100).ToList();
    }

    private static IEnumerable<string> SafeEnumerate(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).ToList(); }
        catch { return Array.Empty<string>(); }
    }
}

public sealed class HubSettings
{
    public string? LibraryRoot { get; set; }
    public string? UpdateLatestUrl { get; set; }
    public string? UpdateToken { get; set; }
    /// <summary>Khóa API Hermes tại máy (API_SERVER_KEY). Chỉ đọc từ settings.json tại máy,
    /// không hiện trong giao diện/chat. Gói bật API ghi khóa này kèm .env Hermes.</summary>
    public string? HermesApiKey { get; set; }
    public string? HermesApiUrl { get; set; }
    /// <summary>V26 nút Tự động thật: bật = đọc trả lời sảnh mỗi 10 giây, tắt = ngừng đọc tự động.
    /// Mặc định bật giữ đúng hành vi thật v23 (v23 nhãn tắt nhưng vẫn đọc).</summary>
    public bool AutoMode { get; set; } = true;
    /// <summary>1.1.37: các nhóm menu trái Cậu đã thu gọn (id nhóm
    /// HubNav), lưu bền để mở lại Hub vẫn gọn như lần trước.</summary>
    public List<string> CollapsedNavGroups { get; set; } = new();
    /// <summary>1.1.38: thẻ lệnh khởi động lưu sẵn (ý 1DevTool), lưu bền
    /// trong settings tại máy, bấm thẻ chèn/gửi qua sảnh như chat thường.</summary>
    public List<StartupCard> StartupCards { get; set; } = new();
    /// <summary>1.1.39 Glass Sidebar: thanh điều hướng thu gọn cột biểu
    /// tượng, nhớ bền tại máy; mặc định sổ ra như cũ.</summary>
    public bool SidebarCollapsed { get; set; }
    /// <summary>1.1.59 lột xác: giao diện sáng (true) / tối (false,
    /// mặc định), nhớ bền tại máy; đổi màu tại chỗ, không khởi động lại.</summary>
    public bool LightTheme { get; set; }
    public static HubSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<HubSettings>(File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }
    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}


/// <summary>Kế hoạch gửi 1 tin sảnh: @trạm không phân biệt hoa thường (@ember/@EMBER), @tatca/@tấtcả = mọi trạm.
/// Chỉ có @trạm chưa nội dung thì HasContent=false để giao diện báo thiếu nội dung ngay, không im lặng.</summary>
public sealed record HallSendPlan(bool HasTarget, IReadOnlyList<string> Targets, string Draft)
{
    public bool HasContent => Draft.Trim().Length > 0;
    public bool CanDispatch => HasTarget && HasContent;
}

public static class HallQueue
{
    private static readonly Regex TokenRx = new(@"@([\p{L}\p{N}]+(?:/[\p{L}\p{N}]+)*)", RegexOptions.Compiled);
    private static bool IsAllToken(string token)
    {
        var t = Stations.StripDiacritics(token).ToLowerInvariant();
        return t is "tatca" or "all";
    }
    public static HallSendPlan PlanSend(string text)
    {
        var targets = Targets(text ?? "");
        return new HallSendPlan(targets.Count > 0, targets, DraftFor(text ?? ""));
    }
    public static IReadOnlyList<string> Targets(string text)
    {
        var tokens = TokenRx.Matches(text ?? "").Select(m => m.Groups[1].Value).ToList();
        if (tokens.Any(IsAllToken))
            return Stations.All.Select(s => s.Name).ToList();
        return ChatFilter.ExtractMentions(text ?? "");
    }
    public static string DraftFor(string text)
    {
        // Chỉ bỏ token @trạm hợp lệ/@tatca; @trạm lạ giữ nguyên trong nội dung.
        var draft = TokenRx.Replace(text ?? "", m =>
            IsAllToken(m.Groups[1].Value) || Stations.Canonical(m.Groups[1].Value) is not null ? " " : m.Value);
        return Regex.Replace(draft, @"\s+", " ").Trim();
    }
}

public sealed record LatestRelease(string Version, string ExeUrl, string Sha256, string? Notes);
public static class Updater
{
    public const string CurrentVersion = "1.1.59";
    public const string DefaultLatestUrl =
        "https://github.com/minhduc7812/Muse-Hub/releases/latest/download/latest.json";
    // Chỉ tin đường latest.json của đúng repo nhà; URL đã lưu cũ/lạ bị bỏ, dùng mặc định.
    public static bool IsRepoLatestUrl(string? url) =>
        Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var u)
        && u.Scheme == "https" && u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.StartsWith("/minhduc7812/Muse-Hub/releases/", StringComparison.OrdinalIgnoreCase)
        && u.AbsolutePath.EndsWith("/latest.json", StringComparison.OrdinalIgnoreCase);
    public static string ResolveLatestUrl(string? saved) =>
        IsRepoLatestUrl(saved) ? saved!.Trim() : DefaultLatestUrl;
    // GET 404 ở URL đã lưu (khác mặc định) thì thử lại đúng 1 lần bằng URL mặc định.
    public static bool ShouldFallbackToDefault(string? url, int statusCode) =>
        statusCode == 404 && !string.Equals((url ?? "").Trim(), DefaultLatestUrl, StringComparison.OrdinalIgnoreCase);
    public const int AutoCheckIntervalMinutes = 15;
    public static int[] ParseVersion(string? v) =>
        (v ?? "").Trim().TrimStart('v', 'V').Split('.')
            .Select(x => int.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out var n) ? n : 0)
            .ToArray();
    public static int CompareVersions(string? a, string? b)
    {
        var x = ParseVersion(a); var y = ParseVersion(b);
        for (var i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            var d = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (d != 0) return d;
        }
        return 0;
    }
    public static bool IsNewer(string? latest, string? current = null) =>
        CompareVersions(latest, current ?? CurrentVersion) > 0;
    // Phiên bản lấy lại từ đầu 1.0.0: chỉ nhận bản mới cùng dòng 1.x,
    // chặn kênh cũ số phiên bản cao đè ngược app mới.
    public static bool IsAcceptableUpdate(string? latest) =>
        IsNewer(latest) && ParseVersion(latest).FirstOrDefault() == 1;
    public static LatestRelease? ParseLatest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string Get(params string[] names)
            {
                foreach (var n in names)
                    if (r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
                        return v.GetString() ?? "";
                return "";
            }
            var version = Get("version", "tag", "tag_name");
            var exe = Get("exeUrl", "exe_url", "downloadUrl", "url");
            var sha = Get("sha256", "sha", "hash");
            if (version == "" || exe == "" || sha.Length != 64) return null;
            if (!exe.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return null;
            return new LatestRelease(version.TrimStart('v', 'V'), exe, sha.ToLowerInvariant(),
                Get("notes", "ghiChu") is { Length: > 0 } n ? n : null);
        }
        catch { return null; }
    }
    public static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
    public static bool VerifySha256(byte[] data, string? expected) =>
        expected is { Length: 64 } && string.Equals(Sha256Hex(data), expected, StringComparison.OrdinalIgnoreCase);
    // 1.1.48: kiểm SHA file theo streaming, không nạp cả exe vào RAM.
    public static bool VerifyFileSha256(string file, string? expected) =>
        UpdateDownload.VerifyFileSha256Streaming(file, expected);
    /// <summary>Đường file .bat thay exe trong thư mục dữ liệu. Phải ghi ra file rồi chạy file:
    /// truyền script nhiều dòng thẳng vào cmd.exe /c thì cmd chỉ chạy dòng đầu (@echo off),
    /// app đóng mà không thay exe, không mở lại bản mới (lỗi thật 14:40 22/12/2026).</summary>
    public static string ReplaceScriptPath(string dataDir) =>
        Path.Combine(dataDir, "cap-nhat-thay-exe.bat");
    public static string UpdateLogPath(string dataDir) =>
        Path.Combine(dataDir, "cap-nhat.log");
    /// <summary>Lệnh chạy file .bat tách rời: cmd.exe /c "&lt;file.bat&gt;", một dòng duy nhất.</summary>
    public static (string FileName, string Arguments) ReplaceCommand(string batPath) =>
        ("cmd.exe", "/c \"" + batPath + "\"");
    /// <summary>Script .bat chờ app cũ thoát (thử thay tối đa 60 lần, mỗi lần cách 1 giây),
    /// thay exe mới, mở lại exe; thay không được thì mở lại bản cũ. Ghi log, không chứa khóa.
    /// Bản sao lưu .old do app chép trước khi chạy script. Không xoá dữ liệu/hồ sơ.</summary>
    public static string BuildReplaceScript(string currentExe, string newExe, string logPath)
    {
        return "@echo off\r\n"
            + "chcp 65001 >nul\r\n"
            + $"echo %date% %time% bat dau thay exe cap nhat >> \"{logPath}\"\r\n"
            + "timeout /t 2 /nobreak >nul\r\n"
            + "set /a LAN=0\r\n"
            + ":lap\r\n"
            + "set /a LAN+=1\r\n"
            + $"move /y \"{newExe}\" \"{currentExe}\" >> \"{logPath}\" 2>&1\r\n"
            + $"if not exist \"{newExe}\" goto xong\r\n"
            + "if %LAN% GEQ 60 goto loi\r\n"
            + "timeout /t 1 /nobreak >nul\r\n"
            + "goto lap\r\n"
            + ":xong\r\n"
            + $"echo %date% %time% thay exe xong, mo lai ban moi >> \"{logPath}\"\r\n"
            + $"start \"\" \"{currentExe}\"\r\n"
            + "exit /b 0\r\n"
            + ":loi\r\n"
            + $"echo %date% %time% thay exe khong duoc sau 60 lan, mo lai ban cu >> \"{logPath}\"\r\n"
            + $"start \"\" \"{currentExe}\"\r\n"
            + "exit /b 1\r\n";
    }
    public static string LatestJson(string version, string exeUrl, string sha256, string? notes = null) =>
        JsonSerializer.Serialize(new { version, exeUrl, sha256, notes },
            new JsonSerializerOptions { WriteIndented = true });
}

/// <summary>AI Local tại máy văn phòng: Hermes API Server 127.0.0.1:8642 chat thẳng,
/// n8n bind 127.0.0.1:5678 nút phụ; thư viện/trạng thái trạm
/// dùng chung thư mục Hub (%LOCALAPPDATA%\MuseHub\library + data\trang-thai-tram.json).</summary>
public static class AiLocal
{
    public const string Station = "Local";
    public const string Host = "127.0.0.1";
    public const int N8nPort = 5678;
    public const string N8nUrl = "http://127.0.0.1:5678";
    public const string HermesBotUrl = "https://t.me/ai_local_nhan_lenh_bot";
    public static string DescribePort(bool open) => open
        ? "n8n tại máy: cổng 127.0.0.1:5678 đang MỞ — AI Local/n8n đang chạy."
        : "n8n tại máy: cổng 127.0.0.1:5678 đang ĐÓNG — mở Docker/n8n tại máy văn phòng rồi làm mới.";
    public const int HermesPort = 8642;
    public const string HermesApiUrl = "http://127.0.0.1:8642/v1/chat/completions";
    public const string HermesNote =
        "Hermes nối thẳng tại máy qua API Server 127.0.0.1:8642 (OpenAI-compatible), " +
        "không qua Telegram. Chưa bật API thì chạy gói BAM-DUP-BAT-API-HERMES kèm Hub.";
    public static string DescribeHermesPort(bool open) => open
        ? "Hermes API tại máy: cổng 127.0.0.1:8642 đang MỞ — chat thẳng trong khung Local."
        : "Hermes API tại máy: cổng 127.0.0.1:8642 đang ĐÓNG — chạy gói bấm-đúp bật API Hermes rồi làm mới.";
    public static string DescribePorts(bool hermesOpen, bool n8nOpen)
        => DescribeHermesPort(hermesOpen) + "\n" + DescribePort(n8nOpen);
}

/// <summary>Kiểm cổng TCP tại máy (mở/đóng), không gửi dữ liệu.</summary>
public static class PortChecker
{
    public static async Task<bool> IsOpenAsync(string host, int port, int timeoutMs = 800,
        Func<System.Net.Sockets.TcpClient, Task>? connectOverride = null)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            var connect = connectOverride is not null ? connectOverride(client) : client.ConnectAsync(host, port);
            var done = await Task.WhenAny(connect, Task.Delay(timeoutMs));
            if (done != connect) return false;
            await connect; // cổng đóng: ném SocketException -> catch trả false
            // Chặn tự-nối-chính-mình khi cổng nguồn trùng cổng đích vừa đóng.
            return client.Connected && !Equals(client.Client.LocalEndPoint, client.Client.RemoteEndPoint);
        }
        catch { return false; }
    }
}


/// <summary>V12: chat thẳng Hermes API Server tại máy văn phòng.
/// POST http://127.0.0.1:8642/v1/chat/completions, OpenAI-compatible, Bearer API_SERVER_KEY.
/// Khóa chỉ đọc từ settings.json tại máy, không hiện trong giao diện/chat/log.</summary>
public static class HermesApi
{
    public const string DefaultUrl = AiLocal.HermesApiUrl;
    public const string DefaultModel = "hermes-agent";

    /// <summary>Chỉ chấp nhận URL loopback tại máy (127.0.0.1/localhost), chặn gửi khóa ra ngoài.</summary>
    public static bool IsLoopbackUrl(string? url)
        => Uri.TryCreate(url, UriKind.Absolute, out var u)
           && (u.Scheme == "http" || u.Scheme == "https")
           && (u.Host == "127.0.0.1" || u.Host == "localhost" || u.Host == "::1");

    public static string ResolveUrl(string? configured)
        => IsLoopbackUrl(configured) ? configured!.Trim() : DefaultUrl;

    public sealed record Turn(string Role, string Content);

    /// <summary>Dựng body chat completions từ lịch sử khung Local (kind cau -> user, hermes -> assistant).
    /// Tin mẫu/ghi chú khác bị loại. Giữ tối đa 20 lượt gần nhất.</summary>
    public static IReadOnlyList<Turn> HistoryTurns(IEnumerable<ChatMessage> messages, string newText)
    {
        var turns = messages
            .Where(m => m.Kind is "cau" or "hermes")
            .Select(m => new Turn(m.Kind == "cau" ? "user" : "assistant", m.Text))
            .ToList();
        turns.Add(new Turn("user", (newText ?? "").Trim()));
        return turns.TakeLast(20).ToList();
    }

    public static string BuildRequestJson(IEnumerable<Turn> turns, string model = DefaultModel)
        => JsonSerializer.Serialize(new
        {
            model,
            messages = turns.Select(t => new { role = t.Role, content = t.Content }).ToArray(),
            stream = false,
        });

    /// <summary>Đọc choices[0].message.content; lỗi/thiếu -> null, không ném.</summary>
    public static string? ParseReply(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var choices = doc.RootElement.GetProperty("choices");
            if (choices.GetArrayLength() == 0) return null;
            var content = choices[0].GetProperty("message").GetProperty("content");
            var s = content.ValueKind == JsonValueKind.String ? content.GetString() : null;
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }
        catch { return null; }
    }

    /// <summary>Thông báo lỗi an toàn: không chứa khóa API.</summary>
    public static string DescribeError(int? statusCode, string? detail = null)
        => statusCode switch
        {
            401 or 403 => "Hermes API từ chối khóa (401/403) — chạy lại gói bấm-đúp bật API Hermes để đồng bộ khóa .env và settings Hub.",
            404 => "Hermes API không thấy đường /v1/chat/completions (404) — kiểm bản Hermes/gateway đã khởi động lại sau khi bật API chưa.",
            null => "Không nối được Hermes API 127.0.0.1:8642 tại máy — gateway chưa chạy hoặc API chưa bật. Chạy gói BAM-DUP-BAT-API-HERMES kèm Hub.",
            _ => $"Hermes API trả lỗi {statusCode}" + (string.IsNullOrWhiteSpace(detail) ? "." : $": {detail}"),
        };
}

// Bảng màu lột xác 1.1.59: một hệ màu/chữ/khoảng cách duy nhất cho
// sáng + tối (App.xaml dùng đúng các mã tối này; sáng đổi màu brush
// tại chỗ trong MainWindow.LotXac.cs). Không bê mã/giao diện của ai.
public static class HubTheme
{
    public const string Bg = "#0E1216";
    public const string Panel = "#141A20";
    public const string Card = "#1B232C";
    public const string CardHover = "#24303C";
    public const string TextMain = "#EEF3F6";
    public const string TextMuted = "#9FB0BC";
    public const string Accent = "#9BE7B4";
    public const string AccentSoft = "#1D3328";
    public const string Line = "#2A3642";
    public const string InputBg = "#121A21";
    public const string OnAccent = "#0B1710";
    public const string Danger = "#FF7A72";
    public const string Warning = "#F2B544";
    public const string LightBg = "#F4F6F5";
    public const string LightPanel = "#FFFFFF";
    public const string LightCard = "#FFFFFF";
    public const string LightTextMain = "#17211B";
    public const string LightAccent = "#1E9E5A";
    public const string FontFamily = "Segoe UI Variable Text, Segoe UI";
    public static bool IsLight(string hex)
    {
        var h = (hex ?? "").TrimStart('#');
        if (h.Length != 6 || !int.TryParse(h, System.Globalization.NumberStyles.HexNumber, null, out var v)) return false;
        var r = (v >> 16) & 255; var g = (v >> 8) & 255; var b = v & 255;
        return 0.2126 * r + 0.7152 * g + 0.0722 * b > 180;
    }
}

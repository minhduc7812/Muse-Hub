using System.Globalization;
using System.Text.Encodings.Web;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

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
        if (string.Equals(StripDiacritics(n), "Chinh", StringComparison.OrdinalIgnoreCase) || string.Equals(n, "PA2", StringComparison.OrdinalIgnoreCase)) return "Trạm này đã bỏ theo phán Cậu.";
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
    /// <summary>V20: gỡ Chính/minhduc7812 + PA2/daominhduc7812 khỏi trạm tự thêm.</summary>
    public static bool RemoveLegacyPa2(string file)
    {
        var list = Load(file);
        var kept = list.Where(c => !string.Equals(c.Name, "PA2", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Stations.StripDiacritics(c.Name), "Chinh", StringComparison.OrdinalIgnoreCase)).ToList();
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


public static class SessionChecker
{
    // Chỉ xem file Cookies tồn tại/dung lượng/thời gian sửa; không đọc nội dung cookie.
    // V9: một trạm có 2 hồ sơ độc lập — Chrome/Edge ngoài (profiles\<tram>) và
    // WebView2 nhúng trong Hub (profiles-webview2\<tram>). Có dấu hiệu phiên ở
    // một trong hai hồ sơ là Đã có phiên (ca Milo: chat nhúng mở thật nhưng
    // hồ sơ Chrome trống nên v8 ghi nhầm Chưa đăng nhập).
    private static string[] CookieCandidates(string profileDir) => new[]
    {
        // Hồ sơ Chrome/Edge (--user-data-dir) và WebView2 khi trỏ thẳng thư mục hồ sơ.
        Path.Combine(profileDir, "Default", "Network", "Cookies"),
        Path.Combine(profileDir, "Network", "Cookies"),
        Path.Combine(profileDir, "Default", "Cookies"),
        Path.Combine(profileDir, "Cookies"),
        // WebView2 UserDataFolder thật: dữ liệu nằm dưới EBWebView\.
        Path.Combine(profileDir, "EBWebView", "Default", "Network", "Cookies"),
        Path.Combine(profileDir, "EBWebView", "Network", "Cookies"),
        Path.Combine(profileDir, "EBWebView", "Default", "Cookies"),
        Path.Combine(profileDir, "EBWebView", "Cookies"),
    };

    private static bool IsFresh(FileInfo info, DateTime now)
    {
        var age = now - info.LastWriteTime;
        return age <= TimeSpan.FromDays(180) && age >= TimeSpan.FromDays(-1);
    }

    public static (bool HasSession, DateTime? Modified) Check(string profileDir, DateTime? now = null)
    {
        var (has, modified, _) = CheckAny(new[] { profileDir }, now);
        return (has, modified);
    }

    /// <summary>Kiểm nhiều hồ sơ của cùng một trạm: hồ sơ nào có Cookies >0 còn hạn
    /// là có phiên; trả thời gian sửa mới nhất trong các hồ sơ đạt + thư mục hồ sơ nguồn.
    /// Hồ sơ trống/rỗng/cũ không che được hồ sơ còn lại đang có phiên.</summary>
    public static (bool HasSession, DateTime? Modified, string? SourceDir) CheckAny(
        IEnumerable<string> profileDirs, DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        DateTime? newestValid = null;
        string? sourceDir = null;
        DateTime? newestSeen = null;
        string? seenDir = null;
        foreach (var profileDir in profileDirs ?? Array.Empty<string>())
        {
            try
            {
                if (string.IsNullOrWhiteSpace(profileDir) || !Directory.Exists(profileDir)) continue;
                foreach (var f in CookieCandidates(profileDir))
                {
                    var info = new FileInfo(f);
                    if (!info.Exists || info.Length <= 0) continue;
                    if (newestSeen is null || info.LastWriteTime > newestSeen)
                    {
                        newestSeen = info.LastWriteTime;
                        seenDir = profileDir;
                    }
                    if (IsFresh(info, at) && (newestValid is null || info.LastWriteTime > newestValid))
                    {
                        newestValid = info.LastWriteTime;
                        sourceDir = profileDir;
                    }
                }
            }
            catch { /* hồ sơ lỗi đọc thì bỏ qua, vẫn xét hồ sơ còn lại */ }
        }
        return newestValid is not null
            ? (true, newestValid, sourceDir)
            : (false, newestSeen, seenDir);
    }

    /// <summary>Hai hồ sơ của một trạm theo thứ tự Chrome ngoài -> WebView2 nhúng.</summary>
    public static string[] StationProfileDirs(string root, string station) => new[]
    {
        new HubPaths(root).ProfileDir(station),
        WebViews.ProfileDir(root, station),
    };

    public static (bool HasSession, DateTime? Modified, string? SourceDir) CheckStation(
        string root, string station, DateTime? now = null)
        => CheckAny(StationProfileDirs(root, station), now);
}


/// <summary>V19 xoá cookie/phiên trạm: xoá cả hồ sơ Chrome ngoài (profiles\<tram>)
/// lẫn WebView2 nhúng (profiles-webview2\<tram>) trong gốc Hub. Lần mở đầu v18 tự
/// xoá phiên Chính (minhduc7812@gmail.com) + PA2 cũ (daominhduc7812@gmail.com,
/// trạm đã bỏ) đúng 1 lần theo marker; Quan tongquan7812@outlook.com.vn giữ nguyên.</summary>
public static class CookieCleaner
{
    public static readonly string[] BlockedSessionMails = { "minhduc7812@gmail.com", "daominhduc7812@gmail.com" };
    public static readonly string[] LegacyStationsToClear = { "Chính", "PA2" };
    public static string MarkerFile(string root) => Path.Combine(root, "data", "da-xoa-cookie-v20.json");
    public static string[] DirsFor(string root, string station)
    {
        var name = (station ?? "").Trim();
        if (name.Length == 0 || name.Contains(".."))
            throw new ArgumentException($"Tên trạm không hợp lệ: {station}");
        var seg = Stations.PathSegment(name);
        return new[] { Path.Combine(root, "profiles", seg), Path.Combine(root, "profiles-webview2", seg) };
    }
    public static (int Deleted, List<string> Errors) Clear(string root, string station)
    {
        var rootFull = Path.GetFullPath(root);
        var deleted = 0; var errors = new List<string>();
        foreach (var dir in DirsFor(root, station))
        {
            var full = Path.GetFullPath(dir);
            if (!full.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            { errors.Add($"Bỏ qua đường ngoài gốc Hub: {dir}"); continue; }
            try { if (Directory.Exists(full)) { Directory.Delete(full, recursive: true); deleted++; } }
            catch (Exception ex) { errors.Add($"{dir}: {ex.Message}"); }
        }
        return (deleted, errors);
    }
    /// <returns>true nếu vừa xoá phiên cũ lần đầu v19.</returns>
    public static bool ClearLegacyOnce(string root)
    {
        var marker = MarkerFile(root);
        if (File.Exists(marker)) return false;
        var errors = new List<string>();
        foreach (var st in LegacyStationsToClear) errors.AddRange(Clear(root, st).Errors);
        if (errors.Count > 0) return false; // còn file khoá: thử lại lần mở sau, chưa ghi marker
        Directory.CreateDirectory(Path.GetDirectoryName(marker)!);
        File.WriteAllText(marker, JsonSerializer.Serialize(new
        {
            version = "20.0.0", cleared = LegacyStationsToClear, mails = BlockedSessionMails,
            time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
        }, new JsonSerializerOptions { WriteIndented = true }));
        return true;
    }
}

public static class BrowserLauncher
{
    public static string[] CandidatePaths(string localAppData) => new[]
    {
        @"C:\Program Files\Google\Chrome\Application\chrome.exe",
        @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe",
        Path.Combine(localAppData, @"Google\Chrome\Application\chrome.exe"),
        @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
        @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
    };
    public static string? Find(string localAppData, Func<string, bool>? exists = null)
        => CandidatePaths(localAppData).FirstOrDefault(exists ?? File.Exists);
    public static string[] BuildArgs(string profileDir, string url = "https://muse.ai", string? proxy = null)
        => string.IsNullOrWhiteSpace(proxy)
            ? new[] { $"--user-data-dir={profileDir}", "--no-proxy-server", "--no-first-run", url }
            : new[] { $"--user-data-dir={profileDir}", $"--proxy-server={proxy}", "--no-first-run", url };
    public static string ProxyWarning(string? proxy)
        => string.IsNullOrWhiteSpace(proxy) ? "Cảnh báo rò IP thật: hồ sơ chưa gắn proxy" : "Proxy đã gắn cho hồ sơ";
}

/// <summary>Kind: "cau" (Cậu gửi), "claim" (CLAIM/biên nhận), "mau" (tin trạm mẫu).</summary>
public sealed record ChatMessage(string Id, string Sender, string Text, DateTime Time, string Kind)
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

    /// <summary>mode: "all" | "claim" | "cau".</summary>
    public static IReadOnlyList<ChatMessage> Apply(IEnumerable<ChatMessage> messages, string mode)
        => mode switch
        {
            "claim" => messages.Where(m => m.Kind == "claim"
                        || m.Text.Contains("CLAIM", StringComparison.OrdinalIgnoreCase)
                        || m.Text.Contains("biên nhận", StringComparison.OrdinalIgnoreCase)).ToList(),
            "cau" => messages.Where(m => m.Kind == "cau" || m.Mentions.Count > 0).ToList(),
            _ => messages.ToList(),
        };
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

    public ChatMessage Append(string sender, string text, string kind)
    {
        var all = Load();
        var msg = new ChatMessage(Guid.NewGuid().ToString("N"), sender, text.Trim(), DateTime.Now, kind);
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
    };
    private static readonly string[] Exts = { ".md", ".txt", ".json" };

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
    /// <summary>Token bot Quản gia cho sảnh chung Telegram hai chiều. Chỉ tại máy, không hiện/log.</summary>
    public string? TelegramBotToken { get; set; }
    /// <summary>V26 nút Tự động thật: bật = đọc trả lời sảnh mỗi 10 giây, tắt = ngừng đọc tự động.
    /// Mặc định bật giữ đúng hành vi thật v23 (v23 nhãn tắt nhưng vẫn đọc).</summary>
    public bool AutoMode { get; set; } = true;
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

/// <summary>WebView2 nhúng muse.ai từng trạm + Telegram sảnh chung, hồ sơ riêng từng khung.</summary>
public static class WebViews
{
    public const string MuseUrl = "https://muse.ai";
    public const string TelegramUrl = "https://web.telegram.org";
    public const string HallView = "sanh-chung";
    public const string RuntimeDownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/";

    public static bool IsValidView(string? view) => view == HallView || Stations.IsValid(view);

    public static string ProfileDir(string root, string view)
    {
        if (!IsValidView(view)) throw new ArgumentException($"Khung không hợp lệ: {view}");
        return Path.Combine(root, "profiles-webview2", Stations.PathSegment(view));
    }

    /// <summary>V42: mọi khung (trạm + sảnh) hồ sơ WebView2 riêng, không khung nào
    /// dùng chung phiên của khung khác (lỗi trạm nào cũng hiện Ember).</summary>
    public static bool AllProfileDirsDistinct(string root, IEnumerable<string> views)
    {
        var dirs = views.Select(v => ProfileDir(root, v)).ToList();
        return dirs.Distinct(StringComparer.OrdinalIgnoreCase).Count() == dirs.Count;
    }

    public static string UrlFor(string view)
    {
        if (!IsValidView(view)) throw new ArgumentException($"Khung không hợp lệ: {view}");
        // Khung Local là AI Local tại máy văn phòng: n8n localhost, không phải muse.ai.
        return view == HallView ? TelegramUrl : view == AiLocal.Station ? AiLocal.N8nUrl : MuseUrl;
    }
}

/// <summary>Hàng đợi tin sảnh chung -> trạm đích. Hub không tự tiêm DOM/gửi thay muse.ai.</summary>
public sealed record HallDispatch(string MessageId, string Station, string Draft, bool Sent);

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
    public static IReadOnlyList<HallDispatch> Build(IEnumerable<ChatMessage> hall)
        => hall.Where(m => m.Kind == "cau")
               .Select(m => (m, plan: PlanSend(m.Text)))
               .Where(x => x.plan.CanDispatch)
               .SelectMany(x => x.plan.Targets.Select(st => new HallDispatch(x.m.Id, st, x.plan.Draft, false)))
               .ToList();
    public static IReadOnlyList<HallDispatch> PendingFor(IEnumerable<HallDispatch> queue, string station)
        => queue.Where(q => q.Station == station && !q.Sent).ToList();
}

/// <summary>Script điền tin vào ô nhập muse.ai trong WebView2. Chỉ điền + dispatch input event,
/// KHÔNG tự bấm gửi thay Cậu. Trả 'filled' khi điền được, 'notfound' khi không thấy ô nhập.</summary>
public static class ComposerScript
{
    public static string BuildFillScript(string text)
    {
        var json = JsonSerializer.Serialize(text ?? "", new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
        (() => {
          const text = {{json}};
          const selectors = [
            'textarea[placeholder]',
            'textarea',
            'div[contenteditable="true"][role="textbox"]',
            '[contenteditable="true"]',
            'input[type="text"]'
          ];
          const visible = el => {
            const r = el.getBoundingClientRect();
            const st = window.getComputedStyle(el);
            return r.width > 0 && r.height > 0 && st.visibility !== 'hidden' && st.display !== 'none' && !el.disabled && !el.readOnly;
          };
          let el = null;
          for (const sel of selectors) {
            const found = Array.from(document.querySelectorAll(sel)).filter(visible);
            if (found.length) { el = found[found.length - 1]; break; }
          }
          if (!el) return 'notfound';
          el.focus();
          if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
            const proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype;
            const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
            if (setter) setter.call(el, text); else el.value = text;
          } else {
            el.textContent = text;
            const sel = window.getSelection();
            if (sel) { sel.selectAllChildren(el); sel.collapseToEnd(); }
          }
          el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
          el.dispatchEvent(new Event('change', { bubbles: true }));
          return 'filled';
        })()
        """;
    }
}


/// <summary>Bộ nhớ đệm khung WebView2 từng trạm: tạo 1 lần rồi ẩn/hiện khi đổi trạm,
/// không tạo lại/nạp lại muse.ai mỗi lần chuyển (chữa lag đổi khung).</summary>
public sealed class ViewCache<T> where T : class
{
    private readonly Dictionary<string, T> _views = new(StringComparer.Ordinal);
    public int Count => _views.Count;
    public IReadOnlyCollection<string> Views => _views.Keys.ToList();
    public bool Contains(string view) => _views.ContainsKey(view);
    /// <summary>V18: gỡ khung khỏi đệm khi xoá cookie trạm, trả khung để Dispose.</summary>
    public T? Remove(string view) => _views.Remove(view, out var v) ? v : null;
    /// <returns>(khung, created=true nếu vừa tạo lần đầu, false nếu lấy từ đệm)</returns>
    public (T View, bool Created) GetOrCreate(string view, Func<T> factory)
    {
        if (!WebViews.IsValidView(view)) throw new ArgumentException($"Khung không hợp lệ: {view}");
        if (_views.TryGetValue(view, out var existing)) return (existing, false);
        var created = factory();
        _views[view] = created;
        return (created, true);
    }
}

/// <summary>Trạng thái tab khung chat: tab lọc (all/claim/cau) + khung đang xem (web muse.ai thật / tin lưu tại máy).
/// Bấm tab lọc luôn chuyển về tin lưu tại máy đã lọc; bấm Chat thật chuyển khung web; Tin lưu tại máy giữ nguyên bộ lọc.</summary>
public sealed record ChatTabState(string Filter, bool WebViewActive);
public static class ChatTabs
{
    public static ChatTabState Initial => new("all", false);
    public static string NormalizeFilter(string? mode) => mode is "claim" or "cau" ? mode : "all";
    public static ChatTabState SelectFilter(ChatTabState state, string? mode)
        => new(NormalizeFilter(mode), false);
    public static ChatTabState SelectWeb(ChatTabState state) => state with { WebViewActive = true };
    public static ChatTabState SelectLocal(ChatTabState state) => state with { WebViewActive = false };
    public static bool IsFilterActive(ChatTabState state, string mode)
        => !state.WebViewActive && state.Filter == NormalizeFilter(mode);
    public static bool IsWebActive(ChatTabState state) => state.WebViewActive;
    public static bool IsLocalActive(ChatTabState state) => !state.WebViewActive;
    /// <summary>V7: ô nhập Hub chỉ hiện ở sảnh chung + tin lưu tại máy.
    /// Ở khung muse.ai thật từng trạm thì ẩn hẳn, chỉ dùng ô Message của muse.ai trong khung.</summary>
    public static bool ShowHubInput(string? currentStation, ChatTabState state)
        => currentStation is null || !state.WebViewActive;
    public const string HubInputLabel = "Ô soạn tin sảnh chung — @TênTrạm nội dung, Gửi tới trạm";
    public static string FilterLabel(string? mode) => NormalizeFilter(mode) switch
    {
        "claim" => "CLAIM · biên nhận",
        "cau" => "Cậu gọi",
        _ => "Tất cả",
    };
}

/// <summary>V8/V14: trạng thái hoạt động trạm đang mở ở panel phải.
/// Đọc %LOCALAPPDATA%\MuseHub\data\trang-thai-tram.json nếu có; trường chưa có
/// dữ liệu thật ẩn hẳn, không placeholder, không bịa số.</summary>
public sealed record ScheduledTask(string Name, string? Detail);

public sealed record StationStatusData(
    string? Ram, string? Gpu, string? TokenMienPhiTuan, string? TokenBoSung,
    string? TienTrinh, string? TinHieuCuoi, string? ViecChoPhan,
    IReadOnlyList<ScheduledTask>? Lich = null, string? TrangThai = null)
{
    public static readonly StationStatusData Empty = new(null, null, null, null, null, null, null);
    public IReadOnlyList<ScheduledTask> Scheduled => Lich ?? Array.Empty<ScheduledTask>();
}

/// <summary>V15 thẻ hồ sơ trạm khung trái như ảnh Cậu: avatar tròn, tên,
/// is working/idle, scheduled tasks đọc trường lich/lịch trong trang-thai-tram.json.</summary>
public static class ProfileCard
{
    public static string AvatarInitial(string station)
        => Stations.IsValid(station) ? station[..1].ToUpperInvariant() : "?";
    // V27 avatar thật: data/avatar(s)/<tram>.png|jpg|jpeg|webp, thư viện avatar(s)/ tương tự; thiếu trả null hiện chữ đầu.
    public static string? AvatarFile(string station, string dataDir, string? libraryRoot)
    {
        if (!Stations.IsValid(station)) return null;
        var seg = Stations.PathSegment(station);
        var names = new[] { seg, seg.ToLowerInvariant(), station, station.ToLowerInvariant() }.Distinct();
        var dirs = new List<string> { Path.Combine(dataDir, "avatar"), Path.Combine(dataDir, "avatars"), dataDir };
        if (!string.IsNullOrWhiteSpace(libraryRoot))
        { dirs.Add(Path.Combine(libraryRoot, "avatar")); dirs.Add(Path.Combine(libraryRoot, "avatars")); dirs.Add(libraryRoot); }
        foreach (var d in dirs) foreach (var n in names) foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp" })
        { var f = Path.Combine(d, n + ext); if (File.Exists(f)) return f; }
        return null;
    }
    public static bool IsWorking(string station, StationStatusData data, bool hasSession)
    {
        var t = (data.TrangThai ?? "").ToLowerInvariant();
        if (t.Contains("working") || t.Contains("đang làm") || t.Contains("dang lam")) return true;
        if (t.Contains("idle") || t.Contains("nghỉ") || t.Contains("đóng băng")) return false;
        if (!string.IsNullOrWhiteSpace(data.TienTrinh)) return true;
        var state = Stations.All.FirstOrDefault(x => x.Name == station).State;
        return hasSession && state == "Đang thức";
    }
    public static string WorkingLabel(string station, StationStatusData data, bool hasSession)
        => IsWorking(station, data, hasSession) ? "⌘ is working" : "○ idle";
    public static string ScheduledHeader(StationStatusData data) => $"{data.Scheduled.Count} scheduled tasks";
    public static IReadOnlyList<string> ScheduledLines(StationStatusData data)
        => data.Scheduled.Select(x => string.IsNullOrWhiteSpace(x.Detail) ? x.Name : $"{x.Name}\n{x.Detail}").ToList();
}

public sealed record StationStatusFile(bool FileExists, string? CapNhatLuc,
    IReadOnlyDictionary<string, StationStatusData> Tram)
{
    public static readonly StationStatusFile Missing =
        new(false, null, new Dictionary<string, StationStatusData>());
    public StationStatusData For(string station)
        => Tram.TryGetValue(station, out var d) ? d : StationStatusData.Empty;
}

public static class StationStatus
{
    public const string FileName = "trang-thai-tram.json";
    public const string SampleFileName = "trang-thai-tram.mau.json";

    public static string FilePath(string dataDir) => Path.Combine(dataDir, FileName);
    public static string SamplePath(string dataDir) => Path.Combine(dataDir, SampleFileName);

    private static string? Str(JsonElement obj, params string[] keys)
    {
        foreach (var prop in obj.EnumerateObject())
            if (keys.Any(k => string.Equals(prop.Name, k, StringComparison.OrdinalIgnoreCase)))
            {
                var v = prop.Value;
                var s = v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString(),
                    JsonValueKind.Number => v.GetRawText(),
                    JsonValueKind.True => "có",
                    JsonValueKind.False => "không",
                    _ => null,
                };
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            }
        return null;
    }

    /// <summary>Đọc file trạng thái. File thiếu/hỏng -> Missing, không ném lỗi, không bịa số.</summary>
    public static StationStatusFile Load(string dataDir)
    {
        try
        {
            var path = FilePath(dataDir);
            if (!File.Exists(path)) return StationStatusFile.Missing;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return StationStatusFile.Missing;
            string? capNhat = Str(root, "capNhatLuc", "updatedAt", "cap_nhat_luc");
            var tram = new Dictionary<string, StationStatusData>(StringComparer.Ordinal);
            foreach (var prop in root.EnumerateObject())
            {
                if (!string.Equals(prop.Name, "tram", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(prop.Name, "stations", StringComparison.OrdinalIgnoreCase)) continue;
                if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                foreach (var st in prop.Value.EnumerateObject())
                {
                    var name = Stations.Canonical(st.Name);
                    if (name is null || st.Value.ValueKind != JsonValueKind.Object) continue;
                    var o = st.Value;
                    tram[name] = new StationStatusData(
                        Str(o, "ram", "RAM"),
                        Str(o, "gpu", "GPU"),
                        Str(o, "tokenMienPhiTuan", "token_mien_phi_tuan", "tokenFree"),
                        Str(o, "tokenBoSung", "token_bo_sung", "tokenExtra"),
                        Str(o, "tienTrinh", "tien_trinh", "nhiemVu", "progress"),
                        Str(o, "tinHieuCuoi", "tin_hieu_cuoi", "lastSignal"),
                        Str(o, "viecChoPhan", "viec_cho_phan", "pending"),
                        ParseLich(o),
                        Str(o, "trangThai", "trang_thai", "status", "working"));
                }
            }
            return new StationStatusFile(true, capNhat, tram);
        }
        catch { return StationStatusFile.Missing; }
    }

    /// <summary>V15: trường lich/lịch/scheduledTasks — mảng chuỗi hoặc object {ten, chiTiet}.</summary>
    private static IReadOnlyList<ScheduledTask> ParseLich(JsonElement o)
    {
        foreach (var prop in o.EnumerateObject())
        {
            if (!new[] { "lich", "lịch", "scheduledTasks", "scheduled_tasks", "tasks" }
                .Any(k => string.Equals(prop.Name, k, StringComparison.OrdinalIgnoreCase))) continue;
            var list = new List<ScheduledTask>();
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var one = prop.Value.GetString();
                if (!string.IsNullOrWhiteSpace(one)) list.Add(new ScheduledTask(one.Trim(), null));
            }
            else if (prop.Value.ValueKind == JsonValueKind.Array)
                foreach (var item in prop.Value.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        var n = item.GetString();
                        if (!string.IsNullOrWhiteSpace(n)) list.Add(new ScheduledTask(n.Trim(), null));
                    }
                    else if (item.ValueKind == JsonValueKind.Object)
                    {
                        var n = Str(item, "ten", "name", "title", "viec");
                        if (n is null) continue;
                        var detail = Str(item, "chiTiet", "detail", "cadence", "every", "lanKe", "next", "in", "moTa");
                        list.Add(new ScheduledTask(n, detail));
                    }
                }
            return list;
        }
        return Array.Empty<ScheduledTask>();
    }

    /// <summary>V14 panel phải: chỉ hiện trường có dữ liệu thật. Trường chưa có
    /// (RAM/GPU/token/việc/tín hiệu) ẩn hẳn, không placeholder "chờ dữ liệu".</summary>
    public static IReadOnlyList<string> LinesForStation(string station, StationStatusFile data, bool hasSession)
    {
        if (!Stations.IsValid(station)) throw new ArgumentException($"Trạm không hợp lệ: {station}");
        var d = data.For(station);
        var role = Stations.All.First(s => s.Name == station).Role;
        var lines = new List<string>
        {
            $"Trạm: {station} · {role}",
            $"Phiên đăng nhập: {(hasSession ? "● Đã có phiên đăng nhập" : "○ Chưa đăng nhập")}",
        };
        if (!string.IsNullOrWhiteSpace(d.TienTrinh)) lines.Add($"Việc đang làm: {d.TienTrinh}");
        if (!string.IsNullOrWhiteSpace(d.TinHieuCuoi)) lines.Add($"Tín hiệu cuối: {d.TinHieuCuoi}");
        if (!string.IsNullOrWhiteSpace(d.ViecChoPhan)) lines.Add($"Việc chờ phán: {d.ViecChoPhan}");
        if (!string.IsNullOrWhiteSpace(d.Ram)) lines.Add($"RAM: {d.Ram}");
        if (!string.IsNullOrWhiteSpace(d.Gpu)) lines.Add($"GPU: {d.Gpu}");
        if (!string.IsNullOrWhiteSpace(d.TokenMienPhiTuan)) lines.Add($"Token miễn phí tuần: {d.TokenMienPhiTuan}");
        if (!string.IsNullOrWhiteSpace(d.TokenBoSung)) lines.Add($"Token bổ sung: {d.TokenBoSung}");
        if (data.FileExists && lines.Count > 2)
            lines.Add($"Nguồn: data\\{FileName}" + (data.CapNhatLuc is null ? "" : $" · cập nhật {data.CapNhatLuc}"));
        return lines;
    }

    /// <summary>Sảnh chung: tổng 9 trạm, mỗi trạm 1 dòng phiên; có việc/tín hiệu thật mới kèm.</summary>
    public static IReadOnlyList<string> LinesForHall(StationStatusFile data,
        IReadOnlyDictionary<string, bool> sessions)
    {
        var lines = new List<string> { $"Tổng {Stations.All.Length} trạm" };
        var anyData = false;
        foreach (var s in Stations.All)
        {
            var has = sessions.TryGetValue(s.Name, out var h) && h;
            var d = data.For(s.Name);
            var extra = new List<string>();
            if (!string.IsNullOrWhiteSpace(d.TienTrinh)) extra.Add(d.TienTrinh!);
            if (!string.IsNullOrWhiteSpace(d.TinHieuCuoi)) extra.Add("tín hiệu cuối " + d.TinHieuCuoi);
            if (extra.Count > 0) anyData = true;
            lines.Add($"{(has ? "●" : "○")} {s.Name}: {(has ? "đã có phiên" : "chưa đăng nhập")}"
                + (extra.Count > 0 ? " · " + string.Join(" · ", extra) : ""));
        }
        if (data.FileExists && anyData)
            lines.Add($"Nguồn: data\\{FileName}" + (data.CapNhatLuc is null ? "" : $" · cập nhật {data.CapNhatLuc}"));
        return lines;
    }

    public static string TitleFor(string? currentStation)
        => currentStation is null ? "Trạng thái hoạt động — sảnh chung" : $"Trạng thái hoạt động — {currentStation}";

    /// <summary>File mẫu để trạm/Quản gia điền số thật rồi đổi tên thành trang-thai-tram.json.</summary>
    public static string SampleJson() => """
    {
      "capNhatLuc": "2026-12-21 10:00",
      "tram": {
        "Quan": {
          "ram": "ví dụ: dùng 6.1/8.0 GB (76%)",
          "gpu": "ví dụ: dùng chung RAM",
          "tokenMienPhiTuan": "ví dụ: còn 62%",
          "tokenBoSung": "ví dụ: chưa nạp",
          "tienTrinh": "ví dụ: điều phối hàng dịch",
          "tinHieuCuoi": "ví dụ: 09:58 21/12/2026",
          "viecChoPhan": "ví dụ: không có"
        },
        "Beacon": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "" },
        "Ember": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "", "trangThai": "is working", "lich": [ { "ten": "ví dụ: Nhịp tim Ember trên kênh riêng cố định", "chiTiet": "in 3 min · Every 5 minutes" }, { "ten": "ví dụ: Gác listener Telegram Ember 15 phút", "chiTiet": "in 14 min" } ] },
        "Milo": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "" },
        "Rocky": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "" },
        "TTS": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "" },
        "Local": { "ram": "", "gpu": "", "tokenMienPhiTuan": "", "tokenBoSung": "", "tienTrinh": "", "tinHieuCuoi": "", "viecChoPhan": "" }
      }
    }
    """;
}


/// <summary>V10: tự cập nhật từ GitHub Releases latest.json, kiểm SHA-256 trước khi thay bản cũ.</summary>
public sealed record LatestRelease(string Version, string ExeUrl, string Sha256, string? Notes);
public static class Updater
{
    public const string CurrentVersion = "48.0.0";
    /// <summary>V47: tự kiểm latest.json khi mở app và mỗi 15 phút, có bản mới tự cài không chờ bấm.</summary>
    public const int AutoCheckIntervalMinutes = 15;
    public const string PlaceholderUrl = "https://github.com/CHUA-DIEN-TEN/muse-hub/releases/latest/download/latest.json";
    public static bool IsPlaceholderUrl(string? url) =>
        string.IsNullOrWhiteSpace(url) || url.Contains("CHUA-DIEN-TEN", StringComparison.OrdinalIgnoreCase);
    public static int[] ParseVersion(string? v) =>
        (v ?? "").Trim().TrimStart('v', 'V').Split('-')[0].Split('.')
            .Select(x => int.TryParse(x, out var n) ? n : 0).ToArray();
    public static int CompareVersions(string? a, string? b)
    {
        var x = ParseVersion(a); var y = ParseVersion(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int d = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
            if (d != 0) return d;
        }
        return 0;
    }
    public static bool IsNewer(string? latest, string? current = null) =>
        CompareVersions(latest, current ?? CurrentVersion) > 0;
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
    public static bool VerifyFileSha256(string file, string? expected)
    {
        try { return File.Exists(file) && VerifySha256(File.ReadAllBytes(file), expected); }
        catch { return false; }
    }
    /// <summary>Script .bat chờ app tắt, sao lưu .old, thay exe mới, mở lại. Không xoá dữ liệu/hồ sơ.</summary>
    public static string BuildReplaceScript(string currentExe, string newExe)
    {
        var old = currentExe + ".old";
        return "@echo off\r\n"
            + "timeout /t 2 /nobreak >nul\r\n"
            + $":lap\r\ncopy /y \"{currentExe}\" \"{old}\" >nul 2>&1\r\n"
            + $"move /y \"{newExe}\" \"{currentExe}\" >nul 2>&1\r\n"
            + $"if exist \"{newExe}\" (timeout /t 1 /nobreak >nul & goto lap)\r\n"
            + $"start \"\" \"{currentExe}\"\r\n";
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

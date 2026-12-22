// ShardBrowser client — cookie trạm (bổ sung đặc tả 08:25 22/12/2026).
// API cục bộ 127.0.0.1:40325. Chưa cài/chưa chạy thì báo rõ, không giả lập phiên.
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record ShardProfile(string Id, string Name, string? Proxy, bool Running, string? CdpUrl);
public sealed record ShardResult(bool Ok, string Message, ShardProfile? Profile = null,
    IReadOnlyList<ShardProfile>? Profiles = null);

public static class ShardBrowserRules
{
    public const string DefaultBaseUrl = "http://127.0.0.1:40325";
    public const string NotInstalledMessage =
        "Chưa thấy ShardBrowser tại 127.0.0.1:40325 — cài/mở ShardBrowser trên máy văn phòng rồi bấm Kiểm tra lại. " +
        "Cookie WebView2 cũ không chuyển thẳng được: trạm đăng nhập lại một lần trong hồ sơ ShardBrowser.";
    public const string TokenMissingMessage =
        "ShardBrowser đang chạy (API :40325 trả lời) nhưng Hub chưa có token API nên chưa đọc được hồ sơ. " +
        "Trong ShardBrowser mở Settings → Automation API, chép token, dán vào ô Token ShardBrowser ở trang Tài khoản & Proxy rồi bấm Lưu token.";
    public static bool MatchesStation(string profileName, string station) =>
        profileName.Equals(station, StringComparison.OrdinalIgnoreCase) ||
        profileName.Equals(ProfileName(station), StringComparison.OrdinalIgnoreCase);
    public static string ProfileName(string station) => "MuseHub-" + Stations.PathSegment(station);
    public static string ProxyWarning(string? proxy) => string.IsNullOrWhiteSpace(proxy)
        ? "Chưa gắn proxy (mặc định tắt): IP thật của máy văn phòng lộ ra ngoài."
        : "Đang gắn proxy riêng cho trạm này.";
    public static bool IsLoopbackBase(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsLoopback;
    /// <summary>Đường mở hồ sơ: tự động headless=true (API ShardBrowser
    /// hỗ trợ start headless kèm CDP, không cửa sổ); mở tay headless=false
    /// để Cậu thấy cửa sổ đăng nhập.</summary>
    /// <summary>Hồ sơ đang mở + gửi tự động: không start lại, lệnh start
    /// kéo cửa sổ ShardBrowser lên trước (lỗi thật 1.1.16). Mở tay
    /// (automated=false) vẫn start để Cậu thấy cửa sổ đăng nhập.</summary>
    public static bool ShouldStart(bool running, bool automated) =>
        !running || !automated;
    public static string StartPath(string profileId, bool headless) =>
        $"/profiles/{Uri.EscapeDataString(profileId)}/start?cdp=true&headless={(headless ? "true" : "false")}";
    /// <summary>Payload CDP thu nhỏ cửa sổ hồ sơ (Browser.setWindowBounds).</summary>
    public static string MinimizeWindowPayload(int id, int windowId) =>
        JsonSerializer.Serialize(new { id, method = "Browser.setWindowBounds",
            @params = new { windowId, bounds = new { windowState = "minimized" } } });
    public static string GetWindowPayload(int id, string targetId) =>
        JsonSerializer.Serialize(new { id, method = "Browser.getWindowForTarget",
            @params = new { targetId } });
    public static string CreateProfileJson(string station, string? proxy)
    {
        var body = new Dictionary<string, object?> { ["name"] = ProfileName(station) };
        if (!string.IsNullOrWhiteSpace(proxy)) body["proxy"] = proxy.Trim();
        return JsonSerializer.Serialize(body);
    }
    /// <summary>CDP trong một object API: cdp_url/cdpUrl/wsEndpoint chuỗi,
    /// hoặc cdp chuỗi, hoặc cdp{web_socket_debugger_url,http_url}.</summary>
    public static string? ExtractCdp(JsonElement e)
    {
        string? Get(string k) => e.TryGetProperty(k, out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var direct = Get("cdp_url") ?? Get("cdpUrl") ?? Get("wsEndpoint")
            ?? Get("web_socket_debugger_url") ?? Get("cdp");
        if (!string.IsNullOrWhiteSpace(direct)) return direct;
        if (e.TryGetProperty("cdp", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            string? CG(string k) => c.TryGetProperty(k, out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return CG("web_socket_debugger_url") ?? CG("http_url") ?? CG("cdp_url");
        }
        return null;
    }
    /// <summary>Response POST /profiles/{id}/start thật: {id,cdp_url,pid}
    /// hoặc {pid,cdp:{...}} — không có name, parser hồ sơ cũ bỏ mất CDP.</summary>
    public static string? ParseStartCdp(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                ? ExtractCdp(doc.RootElement) : null;
        }
        catch (JsonException) { return null; }
    }
    /// <summary>GET /running thật: [{pid,profile_id,cdp}] — không có name.</summary>
    public static IReadOnlyList<ShardProfile> ParseRunning(string json)
    {
        var list = new List<ShardProfile>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var arr = root.ValueKind == JsonValueKind.Array ? root
                : root.TryGetProperty("running", out var r) ? r
                : root.TryGetProperty("data", out var d) ? d : default;
            if (arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in arr.EnumerateArray())
            {
                string? Get(string k) => e.TryGetProperty(k, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var id = Get("profile_id") ?? Get("id") ?? Get("name");
                if (string.IsNullOrWhiteSpace(id)) continue;
                list.Add(new ShardProfile(id, Get("name") ?? id, null, true, ExtractCdp(e)));
            }
        }
        catch (JsonException) { }
        return list;
    }
    public static IReadOnlyList<ShardProfile> ParseProfiles(string json)
    {
        var list = new List<ShardProfile>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var arr = root.ValueKind == JsonValueKind.Array ? root
                : root.TryGetProperty("profiles", out var p) ? p
                : root.TryGetProperty("data", out var d) ? d : default;
            if (arr.ValueKind != JsonValueKind.Array) return list;
            foreach (var e in arr.EnumerateArray())
            {
                string? Get(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var name = Get("name") ?? "";
                if (name.Length == 0) continue;
                var running = (e.TryGetProperty("running", out var r) && r.ValueKind == JsonValueKind.True)
                    || Get("status")?.Equals("running", StringComparison.OrdinalIgnoreCase) == true;
                var cdp = ExtractCdp(e);
                list.Add(new ShardProfile(Get("id") ?? Get("profile_id") ?? name, name, Get("proxy") ?? Get("proxy_id"), running, cdp));
            }
        }
        catch (JsonException) { }
        return list;
    }
}

public sealed class ShardBrowserClient(HttpMessageHandler? handler = null, string? baseUrl = null, string? token = null)
{
    private readonly HttpClient _http = new(handler ?? new HttpClientHandler())
        { Timeout = TimeSpan.FromSeconds(8) };
    public string BaseUrl { get; } = ShardBrowserRules.IsLoopbackBase(baseUrl)
        ? baseUrl!.TrimEnd('/') : ShardBrowserRules.DefaultBaseUrl;

    private string? _token = token;
    public void SetToken(string? t) => _token = string.IsNullOrWhiteSpace(t) ? null : t.Trim();
    private async Task<(bool Ok, int Status, string Body)> Send(HttpMethod m, string path, string? json = null)
    {
        try
        {
            using var req = new HttpRequestMessage(m, BaseUrl + path);
            if (!string.IsNullOrWhiteSpace(_token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (json is not null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            return (res.IsSuccessStatusCode, (int)res.StatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        { return (false, 0, ex.Message); }
    }
    private static string HttpErr(int status, string body) =>
        status == 0 ? $"không nối được ({Trim(body)})" : $"HTTP {status}: {Trim(body)}";

    public async Task<ShardResult> ProbeAsync()
    {
        // API thật v2.1.9: GET /health không cần token; còn lại Bearer JWT
        // (Settings → Automation API). Endpoint không có tiền tố /api.
        var (hok, hstatus, hbody) = await Send(HttpMethod.Get, "/health");
        if (!hok) return new ShardResult(false,
            ShardBrowserRules.NotInstalledMessage + $" (GET /health: {HttpErr(hstatus, hbody)})");
        var (ok, status, body) = await Send(HttpMethod.Get, "/profiles");
        if (!ok) return new ShardResult(true,
            status is 401 or 403 ? ShardBrowserRules.TokenMissingMessage + $" (GET /profiles: HTTP {status})"
                : $"ShardBrowser đang chạy nhưng đọc hồ sơ lỗi: GET /profiles {HttpErr(status, body)}");
        var profiles = ShardBrowserRules.ParseProfiles(body).ToList();
        var (rok, _, rbody) = await Send(HttpMethod.Get, "/running");
        if (rok)
        {
            var running = ShardBrowserRules.ParseRunning(rbody);
            profiles = profiles.Select(x =>
            {
                var hit = running.FirstOrDefault(r =>
                    r.Id.Equals(x.Id, StringComparison.OrdinalIgnoreCase)
                    || r.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase));
                return hit is null ? x : x with
                    { Running = true, CdpUrl = hit.CdpUrl ?? x.CdpUrl };
            }).ToList();
        }
        return new ShardResult(true, $"ShardBrowser đang chạy: {profiles.Count} hồ sơ.", Profiles: profiles);
    }

    public async Task<ShardResult> EnsureProfileAsync(string station, string? proxy)
    {
        var probe = await ProbeAsync();
        if (!probe.Ok) return probe;
        var name = ShardBrowserRules.ProfileName(station);
        var found = probe.Profiles?.FirstOrDefault(p => ShardBrowserRules.MatchesStation(p.Name, station));
        if (found is not null) return new ShardResult(true, $"Hồ sơ {name} đã có.", found);
        if (probe.Profiles is null) return probe;
        var (ok, status, body) = await Send(HttpMethod.Post, "/profiles",
            ShardBrowserRules.CreateProfileJson(station, proxy));
        if (!ok) return new ShardResult(false, $"ShardBrowser từ chối tạo hồ sơ {name}: {HttpErr(status, body)}");
        var created = ShardBrowserRules.ParseProfiles("[" + body + "]").FirstOrDefault()
            ?? new ShardProfile(name, name, proxy, false, null);
        return new ShardResult(true, $"Đã tạo hồ sơ {name}. {ShardBrowserRules.ProxyWarning(proxy)}", created);
    }

    public async Task<ShardResult> StartAsync(string station, string? proxy, bool headless = false)
    {
        var ensured = await EnsureProfileAsync(station, proxy);
        if (!ensured.Ok || ensured.Profile is null) return ensured;
        // headless=true ở đây nghĩa gửi/đọc tự động: hồ sơ đang mở thì
        // không start lại dù chưa thấy CDP, tránh kéo cửa sổ lên trước.
        if (!ShardBrowserRules.ShouldStart(ensured.Profile.Running, automated: headless))
            return new ShardResult(true,
                $"Hồ sơ {ensured.Profile.Name} đang mở, không start lại.", ensured.Profile);
        var (ok, status, body) = await Send(HttpMethod.Post,
            ShardBrowserRules.StartPath(ensured.Profile.Id, headless), "{}");
        var cdp = ShardBrowserRules.ParseStartCdp(body);
        return ok
            ? new ShardResult(true, headless
                ? $"Đã mở hồ sơ {ensured.Profile.Name} ẩn (headless) có CDP, không cửa sổ."
                : $"Đã mở hồ sơ {ensured.Profile.Name}. Đăng nhập đúng mail trạm nếu chưa có phiên.",
                ensured.Profile with { Running = true, CdpUrl = cdp ?? ensured.Profile.CdpUrl })
            : new ShardResult(false, $"Không mở được hồ sơ {ensured.Profile.Name}: {HttpErr(status, body)}");
    }

    public async Task<ShardResult> StopAsync(string station)
    {
        var probe = await ProbeAsync();
        if (!probe.Ok) return probe;
        var name = ShardBrowserRules.ProfileName(station);
        var found = probe.Profiles?.FirstOrDefault(p => ShardBrowserRules.MatchesStation(p.Name, station));
        if (found is null) return new ShardResult(false, $"Chưa có hồ sơ {name} để dừng.");
        var (ok, status, body) = await Send(HttpMethod.Post,
            $"/profiles/{Uri.EscapeDataString(found.Id)}/stop");
        return ok ? new ShardResult(true, $"Đã dừng hồ sơ {name}; cookie giữ nguyên trong hồ sơ.", found with { Running = false })
                  : new ShardResult(false, $"Không dừng được hồ sơ {name}: {HttpErr(status, body)}");
    }

    private static string Trim(string s) => s.Length <= 200 ? s : s[..200];
}

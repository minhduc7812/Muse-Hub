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
    public static string ProfileName(string station) => "MuseHub-" + Stations.PathSegment(station);
    public static string ProxyWarning(string? proxy) => string.IsNullOrWhiteSpace(proxy)
        ? "Chưa gắn proxy (mặc định tắt): IP thật của máy văn phòng lộ ra ngoài."
        : "Đang gắn proxy riêng cho trạm này.";
    public static bool IsLoopbackBase(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.IsLoopback;
    public static string CreateProfileJson(string station, string? proxy)
    {
        var body = new Dictionary<string, object?> { ["name"] = ProfileName(station) };
        if (!string.IsNullOrWhiteSpace(proxy)) body["proxy"] = proxy.Trim();
        return JsonSerializer.Serialize(body);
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
                var running = e.TryGetProperty("running", out var r) && r.ValueKind == JsonValueKind.True;
                list.Add(new ShardProfile(Get("id") ?? name, name, Get("proxy"), running,
                    Get("cdpUrl") ?? Get("cdp_url") ?? Get("wsEndpoint")));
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

    private async Task<(bool Ok, string Body)> Send(HttpMethod m, string path, string? json = null)
    {
        try
        {
            using var req = new HttpRequestMessage(m, BaseUrl + path);
            if (!string.IsNullOrWhiteSpace(token))
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (json is not null) req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var res = await _http.SendAsync(req);
            var body = await res.Content.ReadAsStringAsync();
            return (res.IsSuccessStatusCode, body);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException) { return (false, ""); }
    }

    public async Task<ShardResult> ProbeAsync()
    {
        var (ok, body) = await Send(HttpMethod.Get, "/api/profiles");
        if (!ok) return new ShardResult(false, ShardBrowserRules.NotInstalledMessage);
        var profiles = ShardBrowserRules.ParseProfiles(body);
        return new ShardResult(true, $"ShardBrowser đang chạy: {profiles.Count} hồ sơ.", Profiles: profiles);
    }

    public async Task<ShardResult> EnsureProfileAsync(string station, string? proxy)
    {
        var probe = await ProbeAsync();
        if (!probe.Ok) return probe;
        var name = ShardBrowserRules.ProfileName(station);
        var found = probe.Profiles!.FirstOrDefault(p => p.Name == name);
        if (found is not null) return new ShardResult(true, $"Hồ sơ {name} đã có.", found);
        var (ok, body) = await Send(HttpMethod.Post, "/api/profiles",
            ShardBrowserRules.CreateProfileJson(station, proxy));
        if (!ok) return new ShardResult(false, $"ShardBrowser từ chối tạo hồ sơ {name}: {Trim(body)}");
        var created = ShardBrowserRules.ParseProfiles("[" + body + "]").FirstOrDefault()
            ?? new ShardProfile(name, name, proxy, false, null);
        return new ShardResult(true, $"Đã tạo hồ sơ {name}. {ShardBrowserRules.ProxyWarning(proxy)}", created);
    }

    public async Task<ShardResult> StartAsync(string station, string? proxy)
    {
        var ensured = await EnsureProfileAsync(station, proxy);
        if (!ensured.Ok || ensured.Profile is null) return ensured;
        var (ok, body) = await Send(HttpMethod.Post,
            $"/api/profiles/{Uri.EscapeDataString(ensured.Profile.Id)}/start",
            JsonSerializer.Serialize(new { url = "https://muse.ai" }));
        return ok
            ? new ShardResult(true, $"Đã mở hồ sơ {ensured.Profile.Name} (muse.ai). Đăng nhập đúng mail trạm nếu chưa có phiên.",
                ensured.Profile with { Running = true })
            : new ShardResult(false, $"Không mở được hồ sơ {ensured.Profile.Name}: {Trim(body)}");
    }

    public async Task<ShardResult> StopAsync(string station)
    {
        var probe = await ProbeAsync();
        if (!probe.Ok) return probe;
        var name = ShardBrowserRules.ProfileName(station);
        var found = probe.Profiles!.FirstOrDefault(p => p.Name == name);
        if (found is null) return new ShardResult(false, $"Chưa có hồ sơ {name} để dừng.");
        var (ok, body) = await Send(HttpMethod.Post,
            $"/api/profiles/{Uri.EscapeDataString(found.Id)}/stop");
        return ok ? new ShardResult(true, $"Đã dừng hồ sơ {name}; cookie giữ nguyên trong hồ sơ.", found with { Running = false })
                  : new ShardResult(false, $"Không dừng được hồ sơ {name}: {Trim(body)}");
    }

    private static string Trim(string s) => s.Length <= 200 ? s : s[..200];
}

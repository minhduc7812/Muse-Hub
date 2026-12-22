// Cầu sảnh chung ⇄ khung trạm ShardBrowser (bản mới 1.0.0, 22/12/2026).
// Gửi @trạm/@tatca: tự điền + tự gửi vào chat muse.ai trong hồ sơ
// ShardBrowser qua CDP; đọc trả lời ổn định hiện sảnh + đồng bộ 8765.
// ShardBrowser chưa cài/chưa mở hồ sơ: báo rõ chưa nối, không giả thành công.
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record BridgeSendResult(bool Received, string Detail);
public sealed record BridgeReport(IReadOnlyList<string> Received,
    IReadOnlyList<string> Missed, bool Duplicate, string Summary);

/// <summary>Đường chạm khung chat một trạm. Bản thật: CDP ShardBrowser.</summary>
public interface IStationChatDriver
{
    Task<BridgeSendResult> SendAsync(string station, string text, CancellationToken ct = default);
    Task<string?> ReadReplyAsync(string station, CancellationToken ct = default);
}

/// <summary>Trả lời ổn định = cùng nội dung 2 lượt đọc liên tiếp, khác tin đã gửi.</summary>
public sealed class ReplyStability(string sentDraft, string? baseline = null)
{
    private string? _last;
    public string? Observe(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t == sentDraft.Trim() || t == (baseline ?? "").Trim())
        { _last = null; return null; }
        if (t == _last) return t;
        _last = t; return null;
    }
}

/// <summary>Hiện trả lời đang viết dở trong Chat trạm: khác baseline/tin
/// đã gửi là hiện ngay lần đầu, nội dung đổi thì cập nhật tại chỗ,
/// 2 lượt giống nhau liên tiếp là ổn định (đã nhận xong).</summary>
public sealed class ReplyPreview(string sentDraft, string? baseline = null)
{
    private string? _shown;
    public (string? Text, bool Stable) Observe(string? text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0 || t == sentDraft.Trim() || t == (baseline ?? "").Trim())
            return (null, false);
        if (t == _shown) return (null, true);
        _shown = t; return (t, false);
    }
}

public sealed class HallBridgeCoordinator(IStationChatDriver driver,
    TailscaleHallStore hall, Action<TailMessage>? onReply = null)
{
    private readonly Dictionary<string, DateTime> _sent = new();
    private readonly object _lock = new();
    public static readonly TimeSpan DedupeWindow = TimeSpan.FromMinutes(2);

    private bool IsDuplicate(string sender, IReadOnlyList<string> targets, string draft, DateTime now)
    {
        var key = sender + "|" + string.Join(",", targets.OrderBy(t => t)) + "|" + draft.Trim();
        lock (_lock)
        {
            foreach (var k in _sent.Where(kv => now - kv.Value > DedupeWindow).Select(kv => kv.Key).ToList())
                _sent.Remove(k);
            if (_sent.ContainsKey(key)) return true;
            _sent[key] = now; return false;
        }
    }

    /// <summary>Gửi tới từng trạm đích, báo trạm nhận x/y; đọc trả lời ổn
    /// định trong hạn rồi ghi sảnh + kênh 8765 (sender = trạm trả lời).</summary>
    public async Task<BridgeReport> DispatchAsync(string sender, IReadOnlyList<string> targets,
        string draft, TimeSpan? replyTimeout = null, CancellationToken ct = default)
    {
        var clean = targets.Distinct().ToList();
        if (IsDuplicate(sender, clean, draft, DateTime.Now))
            return new BridgeReport(Array.Empty<string>(), clean, true,
                "Tin trùng trong 2 phút, bỏ qua không gửi lại.");
        var received = new List<string>(); var missed = new List<string>();
        var baselines = new Dictionary<string, string?>();
        foreach (var station in clean)
        {
            try { baselines[station] = await driver.ReadReplyAsync(station, ct); }
            catch { baselines[station] = null; }
            BridgeSendResult r;
            try { r = await driver.SendAsync(station, draft, ct); }
            catch (Exception ex) { r = new BridgeSendResult(false, ex.Message); }
            if (r.Received) received.Add(station);
            else missed.Add($"{station} ({r.Detail})");
        }
        var summary = $"Trạm nhận {received.Count}/{clean.Count}" +
            (missed.Count > 0 ? $"; chưa nhận: {string.Join(", ", missed)}" : "") + ".";
        var timeout = replyTimeout ?? TimeSpan.FromSeconds(90);
        if (timeout > TimeSpan.Zero)
            foreach (var station in received)
                await CollectReplyAsync(sender, station, draft, timeout, baselines.GetValueOrDefault(station), ct);
        return new BridgeReport(received, missed, false, summary);
    }

    private async Task CollectReplyAsync(string sender, string station, string draft,
        TimeSpan timeout, string? baseline, CancellationToken ct)
    {
        var stability = new ReplyStability(draft, baseline);
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            string? text = null;
            try { text = await driver.ReadReplyAsync(station, ct); } catch { }
            if (stability.Observe(text) is { } reply)
            {
                var id = "bridge-" + LibraryGate.Sha256(station + "|" + reply)[..24];
                var (msg, added) = hall.Add(station, sender, reply, "tram", "shardbrowser", id);
                if (added) { try { onReply?.Invoke(msg); } catch { } }
                return;
            }
            try { await Task.Delay(5000, ct); } catch { return; }
        }
    }
}

/// <summary>Driver thật: hồ sơ ShardBrowser + CDP (Runtime.evaluate).
/// Chưa cài/chưa có CDP: Received=false kèm lý do, không giả lập.</summary>
public sealed class CdpStationChatDriver(ShardBrowserClient shard,
    Func<string, string?>? proxyOf = null,
    Action? bringHubToFront = null) : IStationChatDriver
{
    private readonly Dictionary<string, string> _cdpByStation = new();
    /// <summary>Ghi chú thu nhỏ cửa sổ lần mở gần nhất, hiện ở dòng trạng thái.</summary>
    public string LastMinimizeNote { get; private set; } = "";

    public async Task<BridgeSendResult> SendAsync(string station, string text, CancellationToken ct = default)
    {
        if (station == "Local")
            return new(false, "Local đi Hermes/n8n, không qua ShardBrowser");
        var ws = await ResolveCdpAsync(station, ct);
        if (ws is null)
            return new(false, "chưa nối ShardBrowser/hồ sơ chưa mở có CDP; bấm Mở hồ sơ trạm kiểm đăng nhập rồi thử lại");
        await KeepProfileBehindAsync(ws, ct);
        var js = ComposerScript.FillAndSend(text);
        var result = await CdpEvalAsync(ws, js, ct);
        await KeepProfileBehindAsync(ws, ct);
        return result is "sent"
            ? new(true, $"đã tự điền + tự gửi vào khung muse.ai; {LastMinimizeNote}")
            : new(false, $"khung muse.ai chưa nhận (kết quả: {result ?? "không đọc được"}; kiểm đăng nhập đúng mail trạm)");
    }

    public async Task<string?> ReadReplyAsync(string station, CancellationToken ct = default)
    {
        if (station == "Local") return null;
        // Chưa có CDP thì mở hồ sơ có CDP rồi thu nhỏ ngay.
        if (!_cdpByStation.TryGetValue(station, out var ws))
            ws = await ResolveCdpAsync(station, ct);
        if (ws is null) return null;
        await KeepProfileBehindAsync(ws, ct);
        var reply = await CdpEvalAsync(ws, ComposerScript.ReadLastReply, ct);
        await KeepProfileBehindAsync(ws, ct);
        return reply;
    }

    private async Task<string?> ResolveCdpAsync(string station, CancellationToken ct)
    {
        // Đã có CDP thì không gọi mở hồ sơ lại: lệnh start kéo cửa sổ
        // ShardBrowser nhảy ra mặt trước (lỗi thật 14:50 22/12/2026).
        if (_cdpByStation.TryGetValue(station, out var cached))
        {
            await KeepProfileBehindAsync(cached, ct);
            return cached;
        }
        var started = await shard.StartAsync(station, proxyOf?.Invoke(station), headless: false);
        bringHubToFront?.Invoke();
        if (!started.Ok || started.Profile is null) return null;
        var cdp = started.Profile.CdpUrl;
        if (string.IsNullOrWhiteSpace(cdp))
        {
            var probe = await shard.ProbeAsync();
            cdp = probe.Profiles?.FirstOrDefault(p =>
                ShardBrowserRules.MatchesStation(p.Name, station))?.CdpUrl;
        }
        if (string.IsNullOrWhiteSpace(cdp)) return null;
        var ws = await ToWebSocketUrlAsync(cdp, ct);
        if (ws is not null)
        {
            _cdpByStation[station] = ws;
            await KeepProfileBehindAsync(ws, ct);
        }
        return ws;
    }

    /// <summary>CDP có thể là ws:// trực tiếp hoặc http://127.0.0.1:port
    /// (DevTools): đường http thì đọc /json/list lấy webSocketDebuggerUrl
    /// của trang muse.ai. Chỉ loopback.</summary>
    public static async Task<string?> ToWebSocketUrlAsync(string cdp, CancellationToken ct = default,
        HttpMessageHandler? handler = null)
    {
        if (cdp.StartsWith("ws://127.0.0.1") || cdp.StartsWith("ws://localhost")) return cdp;
        if (!ShardBrowserRules.IsLoopbackBase(cdp)) return null;
        try
        {
            using var http = new HttpClient(handler ?? new HttpClientHandler())
                { Timeout = TimeSpan.FromSeconds(5) };
            var json = await http.GetStringAsync(cdp.TrimEnd('/') + "/json/list", ct);
            return ParseDevToolsList(json);
        }
        catch { return null; }
    }

    public static string? ParseDevToolsList(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            string? fallback = null;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                string? Get(string k) => e.TryGetProperty(k, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var ws = Get("webSocketDebuggerUrl");
                if (ws is null) continue;
                if ((Get("url") ?? "").Contains("muse.ai")) return ws;
                fallback ??= ws;
            }
            return fallback;
        }
        catch { return null; }
    }

    /// <summary>Thu nhỏ hồ sơ + đưa Hub lên trước, lặp mỗi gửi/đọc.
    /// Thất bại ghi rõ ở LastMinimizeNote, không giấu.</summary>
    public async Task KeepProfileBehindAsync(string wsUrl, CancellationToken ct = default)
    {
        var ok = await MinimizeWindowAsync(wsUrl, ct);
        bringHubToFront?.Invoke();
        LastMinimizeNote = ok
            ? "cửa sổ hồ sơ đã thu nhỏ, Hub ở mặt trước"
            : "chưa thu nhỏ được cửa sổ hồ sơ; cửa sổ trạm có thể đang hiện";
    }

    /// <summary>Thu nhỏ cửa sổ hồ sơ qua CDP Browser.getWindowForTarget
    /// + Browser.setWindowBounds minimized. Thất bại trả false, không ném.</summary>
    public static async Task<bool> MinimizeWindowAsync(string wsUrl, CancellationToken ct = default)
    {
        try
        {
            using var ws = new ClientWebSocket();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(new Uri(wsUrl), timeout.Token);
            async Task<JsonDocument?> RoundTrip(string payload, int id)
            {
                await ws.SendAsync(Encoding.UTF8.GetBytes(payload),
                    WebSocketMessageType.Text, true, timeout.Token);
                var buf = new byte[65536]; var data = new List<byte>();
                while (true)
                {
                    var r = await ws.ReceiveAsync(buf, timeout.Token);
                    data.AddRange(buf.Take(r.Count));
                    if (!r.EndOfMessage) continue;
                    var doc = JsonDocument.Parse(Encoding.UTF8.GetString(data.ToArray()));
                    data.Clear();
                    if (doc.RootElement.TryGetProperty("id", out var rid) && rid.GetInt32() == id)
                        return doc;
                    doc.Dispose();
                }
            }
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var win = await RoundTrip(ShardBrowserRules.GetWindowPayload(1 + attempt * 2), 1 + attempt * 2);
                if (win is null || !win.RootElement.TryGetProperty("result", out var res)
                    || !res.TryGetProperty("windowId", out var wid)) return false;
                if (res.TryGetProperty("bounds", out var b)
                    && b.TryGetProperty("windowState", out var state)
                    && state.GetString() == "minimized") return true;
                using var done = await RoundTrip(
                    ShardBrowserRules.MinimizeWindowPayload(2 + attempt * 2, wid.GetInt32()), 2 + attempt * 2);
                if (done is null || done.RootElement.TryGetProperty("error", out _))
                    await Task.Delay(300, timeout.Token);
                else
                    await Task.Delay(300, timeout.Token);
            }
            using var check = await RoundTrip(ShardBrowserRules.GetWindowPayload(99), 99);
            return check is not null
                && check.RootElement.TryGetProperty("result", out var cres)
                && cres.TryGetProperty("bounds", out var cb)
                && cb.TryGetProperty("windowState", out var cstate)
                && cstate.GetString() == "minimized";
        }
        catch { return false; }
    }

    private static async Task<string?> CdpEvalAsync(string wsUrl, string expression, CancellationToken ct)
    {
        try
        {
            using var ws = new ClientWebSocket();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            await ws.ConnectAsync(new Uri(wsUrl), timeout.Token);
            var payload = JsonSerializer.Serialize(new
            {
                id = 1, method = "Runtime.evaluate",
                @params = new { expression, returnByValue = true, awaitPromise = true },
            });
            await ws.SendAsync(Encoding.UTF8.GetBytes(payload),
                WebSocketMessageType.Text, true, timeout.Token);
            var buf = new byte[65536]; var data = new List<byte>();
            while (true)
            {
                var r = await ws.ReceiveAsync(buf, timeout.Token);
                data.AddRange(buf.Take(r.Count));
                if (!r.EndOfMessage) continue;
                var text = Encoding.UTF8.GetString(data.ToArray()); data.Clear();
                using var doc = JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty("id", out var id) || id.GetInt32() != 1) continue;
                var value = doc.RootElement.GetProperty("result").GetProperty("result");
                return value.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString() : null;
            }
        }
        catch { return null; }
    }
}

/// <summary>Script khung soạn muse.ai: điền + bấm gửi/Enter, đọc khối
/// trả lời cuối. Trả "sent"/"notfound"/"notsent" để báo nhận thật.</summary>
public static class ComposerScript
{
    public static string FillAndSend(string text)
    {
        var literal = JsonSerializer.Serialize(text);
        return $$"""
        (() => {
          const text = {{literal}};
          const box = document.querySelector('textarea, div[contenteditable="true"], [role="textbox"]');
          if (!box) return 'notfound';
          box.focus();
          if (box.tagName === 'TEXTAREA') {
            const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set;
            setter.call(box, text);
          } else { document.execCommand('selectAll', false, null); document.execCommand('insertText', false, text); }
          box.dispatchEvent(new InputEvent('input', {bubbles: true}));
          const btn = [...document.querySelectorAll('button')].find(b =>
            /send|gửi/i.test(b.getAttribute('aria-label') || b.textContent || ''));
          if (btn && !btn.disabled) btn.click();
          else box.dispatchEvent(new KeyboardEvent('keydown',
            {key: 'Enter', code: 'Enter', bubbles: true}));
          return 'sent';
        })()
        """;
    }

    public const string ReadLastReply = """
        (() => {
          const blocks = [...document.querySelectorAll('main p, main li, main pre, [class*="message"] p')]
            .map(e => (e.innerText || '').trim()).filter(t => t.length > 1);
          return blocks.length ? blocks[blocks.length - 1].slice(0, 4000) : '';
        })()
        """;
}

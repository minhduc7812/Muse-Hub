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
    private readonly HashSet<string> _readyStations = new();
    /// <summary>Ghi chú thu nhỏ cửa sổ lần mở gần nhất, hiện ở dòng trạng thái.</summary>
    public string LastMinimizeNote { get; private set; } = "";

    public async Task<BridgeSendResult> SendAsync(string station, string text, CancellationToken ct = default)
    {
        if (station == "Local")
            return new(false, "Local đi Hermes/n8n, không qua ShardBrowser");
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var (ws, state) = await WaitReadyAsync(station, TimeSpan.FromSeconds(30), ct);
            if (ws is null)
                return new(false, "chưa nối ShardBrowser/hồ sơ chưa mở có CDP; bấm Mở hồ sơ trạm kiểm đăng nhập rồi thử lại");
            if (state == "login")
                return new(false, $"hồ sơ {station} chưa đăng nhập muse.ai hoặc phiên hết hạn; bấm Mở hồ sơ trạm đăng nhập đúng mail trạm rồi gửi lại");
            if (state != "ready")
            {
                if (attempt == 0) { _cdpByStation.Remove(station); _readyStations.Remove(station); continue; }
                return new(false, $"trang muse.ai trong hồ sơ {station} chưa tải xong khung soạn sau 30 giây (trạng thái: {state}); kiểm mạng/proxy hồ sơ rồi thử lại");
            }
            _readyStations.Add(station);
            await KeepProfileBehindAsync(ws, ct);
            var result = await SendViaCdpAsync(ws, text, ct);
            await KeepProfileBehindAsync(ws, ct);
            if (result is null && attempt == 0) { _cdpByStation.Remove(station); _readyStations.Remove(station); continue; }
            return result switch
            {
                "sent" => new(true, $"đã tự điền + tự gửi vào khung muse.ai; {LastMinimizeNote}"),
                "login" => new(false, $"hồ sơ {station} chưa đăng nhập muse.ai hoặc phiên hết hạn; bấm Mở hồ sơ trạm đăng nhập đúng mail trạm rồi gửi lại"),
                "notfound" => new(false, $"không thấy khung soạn muse.ai trong hồ sơ {station}; trang có thể chưa tải xong hoặc giao diện đổi, bấm Mở hồ sơ trạm kiểm tra"),
                "notsent" => new(false, $"đã điền nhưng muse.ai chưa nhận tin trong hồ sơ {station}; bấm Mở hồ sơ trạm kiểm tra rồi gửi lại"),
                _ => new(false, $"không đọc được kết quả gửi tới {station} qua CDP (kết quả: {result ?? "không đọc được"}); hồ sơ có thể vừa đóng, thử gửi lại"),
            };
        }
        return new(false, $"không gửi được tới {station} sau 2 lượt thử CDP");
    }

    /// <summary>Chờ trang muse.ai trong hồ sơ tải tới khung soạn sẵn sàng.
    /// Hồ sơ mới mở thường ở about:blank/trang chủ: Probe tự điều hướng
    /// sang muse.ai rồi poll mỗi 1 giây. CDP cũ chết (eval null) thì xoá
    /// cache, mở lại hồ sơ một lần.</summary>
    private async Task<(string? Ws, string State)> WaitReadyAsync(
        string station, TimeSpan timeout, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var ws = await ResolveCdpAsync(station, ct);
            if (ws is null) return (null, "nocdp");
            var deadline = DateTime.UtcNow + timeout;
            var stale = false;
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                var state = await CdpEvalAsync(ws, ComposerScript.Probe, ct);
                if (state is null) { stale = true; break; }
                if (state is "ready" or "login") return (ws, state);
                try { await Task.Delay(1000, ct); } catch { return (ws, state); }
            }
            if (!stale) return (ws, "loading");
            _cdpByStation.Remove(station); _readyStations.Remove(station);
        }
        return (null, "nocdp");
    }

    public async Task<string?> ReadReplyAsync(string station, CancellationToken ct = default)
    {
        if (station == "Local") return null;
        // Đọc lặp 3 giây: đã ready thì 1 eval duy nhất, không probe,
        // không thu nhỏ/Hub-front lặp lại (gọi web liên tục 1.1.17).
        if (_readyStations.Contains(station)
            && _cdpByStation.TryGetValue(station, out var cached))
        {
            var fast = await CdpEvalAsync(cached, ComposerScript.ReadLastReply, ct);
            if (fast is not null) return fast;
            _readyStations.Remove(station); _cdpByStation.Remove(station);
        }
        var (ws, state) = await WaitReadyAsync(station, TimeSpan.FromSeconds(10), ct);
        if (ws is null || state != "ready") return null;
        _readyStations.Add(station);
        var reply = await CdpEvalAsync(ws, ComposerScript.ReadLastReply, ct);
        if (reply is null) { _cdpByStation.Remove(station); _readyStations.Remove(station); }
        return reply;
    }

    private async Task<string?> ResolveCdpAsync(string station, CancellationToken ct)
    {
        // Đã có CDP thì không gọi mở hồ sơ lại: lệnh start kéo cửa sổ
        // ShardBrowser nhảy ra mặt trước (lỗi thật 14:50 22/12/2026).
        if (_cdpByStation.TryGetValue(station, out var cached)) return cached;
        var started = await shard.StartAsync(station, proxyOf?.Invoke(station), headless: true);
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
        if (ws is not null) _cdpByStation[station] = ws;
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
                var type = Get("type");
                if (type is not null && type != "page") continue;
                if ((Get("url") ?? "").Contains("muse.ai")) return ws;
                fallback ??= ws;
            }
            return fallback;
        }
        catch { return null; }
    }

    // Khung soạn muse.ai là contenteditable React: execCommand +
    // KeyboardEvent/click tổng hợp (isTrusted=false) bị editor bỏ qua
    // -> điền thấy chữ mà muse.ai chưa nhận (lỗi thật 1.1.15).
    // Phải dùng Input CDP tin cậy: insertText + Enter/chuột thật.
    public static string InputInsertTextPayload(int id, string text, string? sessionId = null)
    {
        var o = new Dictionary<string, object?> { ["id"] = id,
            ["method"] = "Input.insertText", ["params"] = new { text } };
        if (sessionId is not null) o["sessionId"] = sessionId;
        return JsonSerializer.Serialize(o);
    }
    public static string EnterKeyPayload(int id, bool down, string? sessionId = null)
    {
        var o = new Dictionary<string, object?> { ["id"] = id,
            ["method"] = "Input.dispatchKeyEvent",
            ["params"] = new { type = down ? "keyDown" : "keyUp", key = "Enter",
                code = "Enter", windowsVirtualKeyCode = 13, nativeVirtualKeyCode = 13 } };
        if (sessionId is not null) o["sessionId"] = sessionId;
        return JsonSerializer.Serialize(o);
    }
    /// <summary>Focus giả lập CDP: khung soạn nhận focus/input mà cửa sổ
    /// hồ sơ đã thu nhỏ không bị Chrome kéo lên trước (lỗi thật 1.1.16:
    /// box.focus() + chuột CDP bật cửa sổ ShardBrowser).</summary>
    public static string FocusEmulationPayload(int id, string? sessionId = null)
    {
        var o = new Dictionary<string, object?> { ["id"] = id,
            ["method"] = "Emulation.setFocusEmulationEnabled",
            ["params"] = new { enabled = true } };
        if (sessionId is not null) o["sessionId"] = sessionId;
        return JsonSerializer.Serialize(o);
    }
    public static string CreateTargetPayload(int id) =>
        JsonSerializer.Serialize(new { id, method = "Target.createTarget",
            @params = new { url = "about:blank", background = true } });
    private static async Task<string?> EvalInSessionAsync(CdpSession session, string expression)
    {
        using var doc = await session.CallAsync("Runtime.evaluate",
            new { expression, returnByValue = true, awaitPromise = true }, inSession: true);
        if (doc is null || !doc.RootElement.TryGetProperty("result", out var res)
            || !res.TryGetProperty("result", out var value)) return null;
        return value.TryGetProperty("value", out var v)
            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    /// <summary>Gửi một phiên CDP duy nhất: focus+chọn hết -> Input.insertText
    /// -> bấm nút gửi bằng chuột CDP (không có nút thì Enter CDP) ->
    /// xác minh khung trống; chưa trống thử Enter một lần nữa.</summary>
    private static async Task<string?> SendViaCdpAsync(string wsUrl, string text, CancellationToken ct)
    {
        try
        {
            using var session = await ConnectTargetAsync(wsUrl, ct);
            if (session is null) return null;
            var fid = 400;
            using (await session.SendAsync(
                FocusEmulationPayload(++fid, session.SessionId), fid)) { }
            var focus = await EvalInSessionAsync(session, ComposerScript.FocusComposer);
            if (focus is null) return null;
            if (focus != "ready") return focus;
            var id = 500;
            using (await session.SendAsync(
                InputInsertTextPayload(++id, text, session.SessionId), id)) { }
            await Task.Delay(400, ct);
            for (var press = 0; press < 2; press++)
            {
                var state = await EvalInSessionAsync(session, ComposerScript.SendState(text));
                if (state is null) return null;
                if (state == "empty") return "sent";
                using (await session.SendAsync(EnterKeyPayload(++id, true, session.SessionId), id)) { }
                using (await session.SendAsync(EnterKeyPayload(++id, false, session.SessionId), id)) { }
                await Task.Delay(900, ct);
            }
            var last = await EvalInSessionAsync(session, ComposerScript.SendState(text));
            return last == "empty" ? "sent" : "notsent";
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

    public static string AttachPayload(int id, string targetId) =>
        JsonSerializer.Serialize(new { id, method = "Target.attachToTarget",
            @params = new { targetId, flatten = true } });
    public static string EvalPayload(int id, string expression, string sessionId) =>
        JsonSerializer.Serialize(new { id, sessionId, method = "Runtime.evaluate",
            @params = new { expression, returnByValue = true, awaitPromise = true } });

    /// <summary>CDP ShardBrowser trả ws cấp browser: Runtime.evaluate
    /// trực tiếp bị từ chối. Phải Target.getTargets → attachToTarget
    /// (flatten) lấy sessionId rồi mới evaluate trong session trang.</summary>
    private sealed class CdpSession(ClientWebSocket ws, string sessionId,
        string targetId, CancellationToken token) : IDisposable
    {
        private int _id;
        public string TargetId => targetId;
        public string SessionId => sessionId;
        public async Task<JsonDocument?> SendAsync(string payload, int id)
        {
            await ws.SendAsync(Encoding.UTF8.GetBytes(payload),
                WebSocketMessageType.Text, true, token);
            var buf = new byte[65536]; var data = new List<byte>();
            while (true)
            {
                var r = await ws.ReceiveAsync(buf, token);
                data.AddRange(buf.Take(r.Count));
                if (!r.EndOfMessage) continue;
                var doc = JsonDocument.Parse(Encoding.UTF8.GetString(data.ToArray()));
                data.Clear();
                if (doc.RootElement.TryGetProperty("id", out var rid)
                    && rid.ValueKind == JsonValueKind.Number && rid.GetInt32() == id)
                    return doc;
                doc.Dispose();
            }
        }
        public async Task<JsonDocument?> CallAsync(string method, object? @params = null,
            bool inSession = false)
        {
            var id = ++_id;
            var payload = inSession
                ? JsonSerializer.Serialize(new { id, sessionId, method, @params = @params ?? new { } })
                : JsonSerializer.Serialize(new { id, method, @params = @params ?? new { } });
            return await SendAsync(payload, id);
        }
        public void Dispose() => ws.Dispose();
    }

    private static async Task<CdpSession?> ConnectTargetAsync(string wsUrl, CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await ws.ConnectAsync(new Uri(wsUrl), timeout.Token);
            var probe = new CdpSession(ws, "", "", timeout.Token);
            string? targetId = null;
            using (var targets = await probe.CallAsync("Target.getTargets"))
            {
                if (targets is not null
                    && targets.RootElement.TryGetProperty("result", out var res)
                    && res.TryGetProperty("targetInfos", out var infos))
                {
                    string? fallback = null;
                    foreach (var t in infos.EnumerateArray())
                    {
                        string? G(string k) => t.TryGetProperty(k, out var v)
                            && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                        if (G("type") != "page") continue;
                        if ((G("url") ?? "").Contains("muse.ai")) { targetId = G("targetId"); break; }
                        fallback ??= G("targetId");
                    }
                    targetId ??= fallback;
                }
            }
            if (targetId is null)
            {
                using var created = await probe.SendAsync(CreateTargetPayload(901), 901);
                if (created is not null
                    && created.RootElement.TryGetProperty("result", out var cres)
                    && cres.TryGetProperty("targetId", out var tid))
                    targetId = tid.GetString();
            }
            if (targetId is null) { ws.Dispose(); return null; }
            var attachId = 900;
            using var attach = await probe.SendAsync(AttachPayload(attachId, targetId), attachId);
            var sessionId = attach is not null
                && attach.RootElement.TryGetProperty("result", out var ares)
                && ares.TryGetProperty("sessionId", out var sid) ? sid.GetString() : null;
            if (sessionId is null) { ws.Dispose(); return null; }
            return new CdpSession(ws, sessionId, targetId, timeout.Token);
        }
        catch { ws.Dispose(); return null; }
    }

    /// <summary>Thu nhỏ cửa sổ hồ sơ qua CDP Browser.getWindowForTarget
    /// (kèm targetId) + Browser.setWindowBounds minimized.</summary>
    public static async Task<bool> MinimizeWindowAsync(string wsUrl, CancellationToken ct = default)
    {
        try
        {
            using var session = await ConnectTargetAsync(wsUrl, ct);
            if (session is null) return false;
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var win = await session.SendAsync(
                    ShardBrowserRules.GetWindowPayload(100 + attempt * 2, session.TargetId),
                    100 + attempt * 2);
                if (win is null || !win.RootElement.TryGetProperty("result", out var res)
                    || !res.TryGetProperty("windowId", out var wid)) return false;
                if (res.TryGetProperty("bounds", out var b)
                    && b.TryGetProperty("windowState", out var state)
                    && state.GetString() == "minimized") return true;
                using var done = await session.SendAsync(
                    ShardBrowserRules.MinimizeWindowPayload(101 + attempt * 2, wid.GetInt32()),
                    101 + attempt * 2);
                await Task.Delay(300, ct);
            }
            using var check = await session.SendAsync(
                ShardBrowserRules.GetWindowPayload(199, session.TargetId), 199);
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
            using var session = await ConnectTargetAsync(wsUrl, ct);
            if (session is null) return null;
            using var doc = await session.CallAsync("Runtime.evaluate",
                new { expression, returnByValue = true, awaitPromise = true }, inSession: true);
            if (doc is null || !doc.RootElement.TryGetProperty("result", out var res)
                || !res.TryGetProperty("result", out var value)) return null;
            return value.TryGetProperty("value", out var v)
                && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        }
        catch { return null; }
    }
}

/// <summary>Script khung soạn muse.ai: điền + bấm gửi/Enter, đọc khối
/// trả lời cuối. Trả "sent"/"notfound"/"notsent" để báo nhận thật.</summary>
public static class ComposerScript
{
    private const string VisibleComposer = """
        [...document.querySelectorAll('textarea, div[contenteditable="true"], [role="textbox"]')]
          .find(e => { const r = e.getBoundingClientRect();
            return r.width > 80 && r.height > 10 && getComputedStyle(e).visibility !== 'hidden'; })
        """;

    /// <summary>Trạng thái trang trong hồ sơ: ready/login/loading/navigate.
    /// Chưa ở muse.ai thì tự điều hướng sang muse.ai.</summary>
    public const string Probe = $$"""
        (() => {
          if (!/(^|\.)muse\.ai$/.test(location.hostname)) {
            location.assign('https://muse.ai/'); return 'navigate';
          }
          const box = {{VisibleComposer}};
          if (box) return 'ready';
          if (document.querySelector('input[type="password"]')
            || /sign in|log in|đăng nhập/i.test(document.body?.innerText || '')) return 'login';
          return 'loading';
        })()
        """;

    public static string FillAndSend(string text)
    {
        var literal = JsonSerializer.Serialize(text);
        return $$"""
        (async () => {
          const text = {{literal}};
          const box = {{VisibleComposer}};
          if (!box) return document.querySelector('input[type="password"]') ? 'login' : 'notfound';
          box.focus();
          if (box.tagName === 'TEXTAREA') {
            const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value').set;
            setter.call(box, text);
          } else { document.execCommand('selectAll', false, null); document.execCommand('insertText', false, text); }
          box.dispatchEvent(new InputEvent('input', {bubbles: true}));
          const boxText = () => (box.value ?? box.innerText ?? '').trim();
          const trySend = () => {
            const btn = [...document.querySelectorAll('button')].find(b =>
              /send|gửi/i.test(b.getAttribute('aria-label') || b.textContent || ''));
            if (btn && !btn.disabled) btn.click();
            else box.dispatchEvent(new KeyboardEvent('keydown',
              {key: 'Enter', code: 'Enter', bubbles: true}));
          };
          trySend();
          await new Promise(r => setTimeout(r, 900));
          if (!boxText().includes(text.trim())) return 'sent';
          trySend();
          await new Promise(r => setTimeout(r, 900));
          return boxText().includes(text.trim()) ? 'notsent' : 'sent';
        })()
        """;
    }

    /// <summary>Focus khung soạn đang hiện + chọn hết nội dung cũ,
    /// sẵn sàng cho Input.insertText (CDP tin cậy).</summary>
    public const string FocusComposer = $$"""
        (() => {
          const box = {{VisibleComposer}};
          if (!box) return document.querySelector('input[type="password"]') ? 'login' : 'notfound';
          box.focus();
          if (box.tagName === 'TEXTAREA') box.select();
          else document.execCommand('selectAll', false, null);
          return 'ready';
        })()
        """;

    /// <summary>Sau insertText/Enter: 'empty' = muse.ai đã nhận;
    /// 'filled' = còn tin. Không tìm nút, không chuột.</summary>
    public static string SendState(string text)
    {
        var literal = JsonSerializer.Serialize(text);
        return $$"""
        (() => {
          const text = {{literal}};
          const box = {{VisibleComposer}};
          if (!box) return 'notfound';
          const boxText = (box.value ?? box.innerText ?? '').trim();
          return boxText.includes(text.trim()) ? 'filled' : 'empty';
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

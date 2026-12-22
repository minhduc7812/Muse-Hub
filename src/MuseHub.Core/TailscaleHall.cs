// Module lõi tái dùng từ bản cũ (TailscaleHall.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MuseHub.Core;

/// <summary>V37 kênh chung qua Tailscale: Hub mở máy chủ HTTP nhỏ CHỈ bind IP
/// Tailscale 100.64.0.0/10 của máy văn phòng (chưa có Tailscale thì chỉ
/// 127.0.0.1), không bind 0.0.0.0/LAN/internet. Điện thoại/Local/trạm cùng
/// tailnet gửi + đọc tin sảnh qua HTTP kèm khóa X-Hub-Token (khóa sinh tại
/// máy, lưu data/, không hiện trong giao diện/chat). Tin từ tailnet được
/// MainWindow chuyển vào muse.ai trạm đích; tin sảnh/trả lời muse.ai
/// được đồng bộ ra đây để tailnet đọc. Trạm Muse đám mây không nằm trong
/// tailnet nên vẫn qua muse.ai như v36 — hai đường gặp nhau tại sảnh Hub.</summary>
public sealed record TailMessage(string Id, long Seq, string Sender, string Target,
    string Text, DateTime Time, string Kind, string Source);

public sealed class TailscaleHallStore
{
    private readonly object _lock = new();
    private readonly List<TailMessage> _messages = new();
    private long _seq;

    public long LatestSeq { get { lock (_lock) return _seq; } }
    public int Count { get { lock (_lock) return _messages.Count; } }

    /// <summary>Thêm tin mới; clientId trùng (gửi lại) trả tin cũ, không trùng.</summary>
    public (TailMessage Message, bool Added) Add(string sender, string target, string text,
        string kind = "tailnet", string source = "tailscale", string? clientId = null, DateTime? now = null)
    {
        lock (_lock)
        {
            var id = string.IsNullOrWhiteSpace(clientId)
                ? Guid.NewGuid().ToString("N") : clientId.Trim();
            var old = _messages.FirstOrDefault(m => m.Id == id);
            if (old is not null) return (old, false);
            var msg = new TailMessage(id, ++_seq,
                TailscaleHall.CanonicalSender(sender) ?? sender,
                TailscaleHall.CanonicalTarget(target) ?? target, (text ?? "").Trim(),
                now ?? DateTime.Now, kind, source);
            _messages.Add(msg);
            if (_messages.Count > 1000) _messages.RemoveRange(0, _messages.Count - 1000);
            return (msg, true);
        }
    }

    /// <summary>Đồng bộ tin sảnh Hub/muse.ai ra tailnet, chống trùng theo Id sảnh.</summary>
    public bool AddExisting(ChatMessage m)
    {
        var target = m.Mentions.Count == 1 ? m.Mentions[0] : "@tatca";
        return Add(m.Sender, target, m.Text, m.Kind, "hub", "hall-" + m.Id, m.Time).Added;
    }

    /// <summary>Tin sau mốc seq; station rỗng/@tatca = tất cả, có tên trạm =
    /// tin gọi trạm đó, tin @tatca, và tin chính trạm đó gửi.</summary>
    public IReadOnlyList<TailMessage> Since(long seq, string? station = null)
    {
        lock (_lock)
        {
            var canon = string.IsNullOrWhiteSpace(station) ? null : Stations.Canonical(station);
            return _messages.Where(m => m.Seq > seq && (canon is null
                || m.Target == "@tatca" || m.Target == canon || m.Sender == canon)).ToList();
        }
    }
}

public static class TailscaleHall
{
    public const int Port = 8765;
    public const int MaxTextChars = 8000;

    /// <summary>IP Tailscale nằm dải CGNAT 100.64.0.0/10.</summary>
    public static bool IsTailscaleIp(string? ip)
    {
        if (!IPAddress.TryParse((ip ?? "").Trim(), out var addr)) return false;
        var b = addr.GetAddressBytes();
        return b.Length == 4 && b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    /// <summary>V46: chọn IP tailnet thật trong danh sách ứng viên (CLI,
    /// card mạng); IP 100.x ngoài dải 100.64.0.0/10 không phải tailnet.</summary>
    public static string? PickTailnetIp(IEnumerable<string?> candidates)
    {
        foreach (var c in candidates)
            if (IsTailscaleIp(c)) return c!.Trim();
        return null;
    }

    /// <summary>V46: kênh đang bind loopback/IP cũ mà máy đã có IP tailnet
    /// khác thì phải mở lại kênh trên IP tailnet, trạm mới gọi tới được.</summary>
    public static bool NeedsRebind(string? bindIp, string? detectedIp)
        => IsTailscaleIp(detectedIp)
           && !string.Equals((bindIp ?? "").Trim(), detectedIp!.Trim(), StringComparison.Ordinal);

    /// <summary>Chọn IP bind: ưu tiên IP Tailscale thật; chưa có thì loopback
    /// (chỉ máy này), TUYỆT ĐỐI không 0.0.0.0 để không lộ ra LAN/internet.</summary>
    public static IPAddress ChooseBindIp(IEnumerable<string?> candidates)
    {
        foreach (var c in candidates)
            if (IsTailscaleIp(c)) return IPAddress.Parse(c!.Trim());
        return IPAddress.Loopback;
    }

    public static string Url(string ip, int port = Port) => $"http://{ip}:{port}/";

    public static string Describe(string? ip, bool running, int port = Port)
        => !running ? "Kênh chung Tailscale: CHƯA MỞ — bấm Bật kênh chung Tailscale."
        : IsTailscaleIp(ip)
            ? $"Kênh chung Tailscale: ĐÃ MỞ {Url(ip!, port)} — điện thoại/Local cùng tailnet mở địa chỉ này gửi/đọc sảnh; trạm Muse đám mây qua muse.ai chuyển vào cùng sảnh."
            : $"Kênh chung Tailscale: máy chủ chỉ mở tại máy {Url("127.0.0.1", port)} — chưa thấy IP Tailscale 100.x, cài/mở Tailscale đăng nhập cùng tài khoản điện thoại rồi bấm lại.";

    /// <summary>Người gửi hợp lệ: trạm nhà, Cậu, điện thoại, Local, Hub.</summary>
    public static string? CanonicalSender(string? sender)
    {
        var s = (sender ?? "").Trim();
        var canon = Stations.Canonical(s);
        if (canon is not null) return canon;
        var flat = Stations.StripDiacritics(s).Replace(" ", "").Replace("đ", "d").Replace("Đ", "d").ToLowerInvariant();
        return flat switch
        {
            "cau" => "Cậu",
            "dienthoai" or "phone" or "iphone" => "Điện thoại",
            "hub" => "Hub",
            _ => null,
        };
    }

    /// <summary>Đích hợp lệ: @tatca hoặc tên trạm chuẩn; rỗng = @tatca.</summary>
    public static string? CanonicalTarget(string? target)
    {
        var t = (target ?? "").Trim().TrimStart('@');
        if (t.Length == 0) return "@tatca";
        var flat = Stations.StripDiacritics(t).ToLowerInvariant();
        if (flat is "tatca" or "all") return "@tatca";
        return Stations.Canonical(t);
    }

    public static (string? Sender, string? Target, string Text, string? ClientId, string? Error)
        ParsePost(string? json, string? forcedSender = null)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "");
            var r = doc.RootElement;
            string Get(string name) => r.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";
            // V43: khóa riêng trạm ép sender theo danh tính, không giả danh.
            var sender = forcedSender is not null ? CanonicalSender(forcedSender) : CanonicalSender(Get("sender"));
            if (sender is null) return (null, null, "", null, "sender không phải trạm/Cậu/điện thoại của nhà");
            var target = CanonicalTarget(Get("target"));
            if (target is null) return (null, null, "", null, "target không phải @tatca/tên trạm");
            var text = Get("text").Trim();
            if (text.Length == 0) return (null, null, "", null, "thiếu text");
            // V43: trạm nói nhau bằng @tram ngay đầu tin khi chưa ghi target.
            if (target == "@tatca" && text.StartsWith('@'))
            {
                var sp = text.IndexOf(' ');
                if (sp > 1 && CanonicalTarget(text[..sp]) is { } mention && mention != "@tatca")
                { target = mention; text = text[(sp + 1)..].Trim(); }
            }
            if (text.Length > MaxTextChars) text = text[..MaxTextChars];
            var clientId = Get("clientId");
            return (sender, target, text, clientId.Length == 0 ? null : clientId, null);
        }
        catch { return (null, null, "", null, "JSON không đọc được"); }
    }

    public static string NewToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(18)).ToLowerInvariant();

    /// <summary>Đọc/sinh khóa kênh tại máy (data/tailscale-hall-token.txt).</summary>
    public static string LoadOrCreateToken(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                var old = File.ReadAllText(file).Trim();
                if (old.Length >= 16) return old;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var token = NewToken();
            File.WriteAllText(file, token);
            return token;
        }
        catch { return NewToken(); }
    }

    /// <summary>Địa chỉ + khóa để chép sang điện thoại/Local (không hiện sẵn).</summary>
    public static string ClipboardText(string ip, string token, int port = Port)
        => $"Kênh chung Muse Hub qua Tailscale\nĐịa chỉ: {Url(ip, port)}\nKhóa X-Hub-Token: {token}\n" +
           $"Gửi tin: POST {Url(ip, port)}messages {{\"sender\":\"Điện thoại\",\"target\":\"@tatca\",\"text\":\"alo, trạm điểm danh\"}}\n" +
           $"Đọc tin: GET {Url(ip, port)}messages?since=0";

    /// <summary>Trang điện thoại cùng tailnet: nhập khóa 1 lần, gửi/đọc sảnh.</summary>
    public static string PhonePageHtml() => """
        <!doctype html><html lang="vi"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>Kênh chung Muse Hub</title><style>
        body{margin:0;background:#12101d;color:#f2f0fa;font-family:system-ui,sans-serif}
        header{padding:14px 16px;background:#1b1830}main{padding:12px 12px 120px;max-width:760px;margin:auto}
        .msg{background:#241f3d;border-radius:13px;padding:10px;margin:8px 0}.who{color:#c4b5fd;font-weight:700;font-size:13px}
        .bar{position:fixed;left:0;right:0;bottom:0;background:#17142a;padding:10px;display:flex;gap:8px}
        textarea{flex:1;border-radius:12px;background:#100e1d;color:#fff;border:1px solid #4c4380;padding:12px;font-size:16px}
        button{border:0;border-radius:12px;background:#7c5cff;color:#fff;font-weight:700;padding:0 18px}
        </style></head><body><header><b>Kênh chung Muse Hub — Tailscale</b><div id="st">Đang nối…</div></header>
        <main id="list"></main><div class="bar"><textarea id="text" placeholder="@tatca alo, trạm điểm danh"></textarea>
        <button onclick="send()">Gửi</button></div><script>
        let token=localStorage.getItem('hubToken')||prompt('Khóa kênh chung (chép từ Muse Hub)')||'';
        localStorage.setItem('hubToken',token);let since=0;
        const H={'X-Hub-Token':token,'Content-Type':'application/json'};
        const esc=s=>String(s||'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
        async function load(){try{const r=await fetch('messages?since='+since,{headers:H});
        if(!r.ok){st.textContent='Khóa chưa đúng hoặc Hub chưa mở kênh.';return}
        const d=await r.json();st.textContent='Đã nối kênh chung · '+d.messages.length+' tin mới';
        for(const m of d.messages){since=Math.max(since,m.seq);
        list.innerHTML+='<div class="msg"><div class="who">'+esc(m.sender)+' → '+esc(m.target)+'</div><div>'+esc(m.text)+'</div></div>'}
        window.scrollTo(0,document.body.scrollHeight)}catch(e){st.textContent='Chưa nối được Hub qua Tailscale.'}}
        async function send(){const v=text.value.trim();if(!v)return;let target='@tatca',body=v;
        const m=v.match(/^@(\S+)\s+([\s\S]*)$/);if(m){target='@'+m[1];body=m[2]}
        const r=await fetch('messages',{method:'POST',headers:H,body:JSON.stringify(
        {sender:'Điện thoại',target:target,text:body,clientId:Date.now()+'-'+Math.random()})});
        if(r.ok){text.value='';load()}else st.textContent='Gửi chưa được: kiểm khóa/đích.'}
        load();setInterval(load,5000);
        </script></body></html>
        """;
}

/// <summary>Máy chủ HTTP kênh chung trên TcpListener (không cần quyền admin
/// urlacl như HttpListener trên Windows). Chỉ bind IP được truyền vào.</summary>
public sealed class TailscaleHallServer : IDisposable
{
    private readonly TailscaleHallStore _store;
    private readonly string _token;
    private readonly Action<TailMessage>? _onMessage;
    private readonly StationTailnetRegistry? _stations; // V43 danh tính riêng từng trạm
    private readonly LibraryGate? _library; // cổng thư viện 2 chiều 8765
    private readonly PairingGate? _pairing;
    private readonly Action<string>? _onPairRequest;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public bool Running => _listener is not null;
    public string? BindIp { get; private set; }
    public int BoundPort { get; private set; }

    public TailscaleHallServer(TailscaleHallStore store, string token = "",
        Action<TailMessage>? onMessage = null, StationTailnetRegistry? stations = null,
        LibraryGate? library = null, PairingGate? pairing = null, Action<string>? onPairRequest = null)
    { _store = store; _token = token ?? ""; _onMessage = onMessage; _stations = stations; _library = library; _pairing = pairing; _onPairRequest = onPairRequest; }

    public void Start(IPAddress bindIp, int port = TailscaleHall.Port)
    {
        Stop();
        _listener = new TcpListener(bindIp, port);
        _listener.Start();
        BindIp = bindIp.ToString();
        BoundPort = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _cts = new CancellationTokenSource();
        _ = AcceptLoopAsync(_listener, _cts.Token);
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null; _cts = null;
    }

    public void Dispose() => Stop();

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(ct); }
            catch { break; }
            _ = HandleAsync(client);
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 10000; client.SendTimeout = 10000;
                using var stream = client.GetStream();
                var raw = await ReadRequestAsync(stream);
                if (raw is null) return;
                var (method, path, headers, body) = raw.Value;
                var (status, contentType, payload) = Route(method, path, headers, body);
                var bytes = Encoding.UTF8.GetBytes(payload);
                var head = $"HTTP/1.1 {status}\r\nContent-Type: {contentType}; charset=utf-8\r\n" +
                           $"Content-Length: {bytes.Length}\r\nAccess-Control-Allow-Origin: *\r\n" +
                           "Access-Control-Allow-Headers: X-Hub-Token, Content-Type\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
                await stream.WriteAsync(bytes);
            }
            catch { /* client ngắt: lượt sau nối lại */ }
        }
    }

    private static async Task<(string Method, string Path, Dictionary<string, string> Headers, string Body)?>
        ReadRequestAsync(NetworkStream stream)
    {
        var buf = new byte[65536];
        var data = new List<byte>();
        var headerEnd = -1;
        while (headerEnd < 0)
        {
            var n = await stream.ReadAsync(buf.AsMemory(0, buf.Length));
            if (n == 0) return null;
            data.AddRange(buf.Take(n));
            headerEnd = IndexOfHeaderEnd(data);
            if (data.Count > 131072) return null;
        }
        var headText = Encoding.ASCII.GetString(data.Take(headerEnd).ToArray());
        var lines = headText.Split("\r\n");
        var first = lines[0].Split(' ');
        if (first.Length < 2) return null;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var i = line.IndexOf(':');
            if (i > 0) headers[line[..i].Trim()] = line[(i + 1)..].Trim();
        }
        var length = headers.TryGetValue("Content-Length", out var cl)
            && int.TryParse(cl, out var parsed) ? Math.Clamp(parsed, 0, 1048576) : 0;
        var bodyBytes = data.Skip(headerEnd + 4).ToList();
        while (bodyBytes.Count < length)
        {
            var n = await stream.ReadAsync(buf.AsMemory(0, Math.Min(buf.Length, length - bodyBytes.Count)));
            if (n == 0) break;
            bodyBytes.AddRange(buf.Take(n));
        }
        return (first[0].ToUpperInvariant(), first[1], headers,
            Encoding.UTF8.GetString(bodyBytes.Take(length).ToArray()));
    }

    private static int IndexOfHeaderEnd(List<byte> data)
    {
        for (var i = 0; i + 3 < data.Count; i++)
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        return -1;
    }

    private (string Status, string ContentType, string Payload) Route(
        string method, string rawPath, Dictionary<string, string> headers, string body)
        => RouteRequest(_store, _token, method, rawPath, headers, body, _onMessage, _stations, _library, _pairing, _onPairRequest);

    /// <summary>Định tuyến HTTP kênh chung (tách khỏi socket để test thật
    /// routing/auth/store/callback ngay cả khi máy build chặn TCP).</summary>
    public static (string Status, string ContentType, string Payload) RouteRequest(
        TailscaleHallStore store, string token, string method, string rawPath,
        Dictionary<string, string> headers, string body, Action<TailMessage>? onMessage = null,
        StationTailnetRegistry? stations = null, LibraryGate? library = null, PairingGate? pairing = null, Action<string>? onPairRequest = null)
    {
        headers.TryGetValue("X-Hub-Token", out var presented);
        // V43: khóa riêng trạm -> danh tính trạm; khóa chung -> Cậu/điện thoại.
        var identityStation = stations?.StationForToken(presented);
        bool Authorized() => token.Length == 0 || presented == token || identityStation is not null;
        var path = rawPath.Split('?')[0].TrimEnd('/');
        if (path.Length == 0) path = "/";
        var query = ParseQuery(rawPath);
        string Json(object o) => JsonSerializer.Serialize(o,
            new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        if (method == "OPTIONS") return ("204 No Content", "text/plain", "");
        if (method == "GET" && path == "/")
            return ("200 OK", "text/html", TailscaleHall.PhonePageHtml());
        if (method == "GET" && path == "/health")
            return ("200 OK", "application/json", Json(new
            { ok = true, service = "muse-hub-tailscale-hall", version = Updater.CurrentVersion, latestSeq = store.LatestSeq }));
        if (method == "POST" && path == "/pair/request")
        {
            string station = "", nonce = "";
            try { using var doc = JsonDocument.Parse(body ?? ""); station = doc.RootElement.GetProperty("station").GetString() ?? ""; nonce = doc.RootElement.GetProperty("nonce").GetString() ?? ""; } catch { }
            if (pairing is null || !pairing.Request(station, nonce))
                return ("400 Bad Request", "application/json", Json(new { ok = false, error = "yêu cầu ghép chưa hợp lệ" }));
            try { onPairRequest?.Invoke(Stations.Canonical(station)!); } catch { }
            return ("200 OK", "application/json", Json(new { ok = true, pending = true, station = Stations.Canonical(station) }));
        }
        if (method == "POST" && path == "/pair/claim")
        {
            string nonce = "";
            try { using var doc = JsonDocument.Parse(body ?? ""); nonce = doc.RootElement.GetProperty("nonce").GetString() ?? ""; } catch { }
            var claim = pairing?.Claim(nonce);
            if (claim is null) return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có yêu cầu ghép/hết hạn" }));
            if (!claim.Value.Approved) return ("200 OK", "application/json", Json(new { ok = true, pending = true, station = claim.Value.Station }));
            var id = stations?.ForStation(claim.Value.Station);
            if (id is null) return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "trạm chưa có khóa" }));
            stations!.Touch(id.Station);
            return ("200 OK", "application/json", Json(new { ok = true, pending = false, station = id.Station, token = id.Token }));
        }
        if (path.StartsWith("/library"))
        {
            if (library is null)
                return ("503 Service Unavailable", "application/json",
                    Json(new { ok = false, error = "cổng thư viện chưa nối tại Hub" }));
            if (identityStation is not null) stations!.Touch(identityStation);
            var r = library.Route(method, path, query, body, identityStation);
            if (r.Receipt is not null) { try { onMessage?.Invoke(r.Receipt); } catch { } }
            return (r.Status, "application/json", r.Payload);
        }
        if ((path is "/messages" or "/stations" or "/presence") && !Authorized())
            return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
        if (method == "GET" && path == "/stations")
        {
            if (identityStation is not null) stations!.Touch(identityStation);
            var list = (stations?.Presence() ?? Array.Empty<(string, string, bool, DateTime?)>())
                .Select(x => new { station = x.Station, handle = x.Handle, online = x.Online,
                    lastSeen = x.LastSeen?.ToString("yyyy-MM-dd HH:mm:ss") }).ToList();
            return ("200 OK", "application/json", Json(new { ok = true, stations = list }));
        }
        if (method == "POST" && path == "/presence")
        {
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "heartbeat cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            return ("200 OK", "application/json", Json(new { ok = true, station = identityStation,
                handle = StationTailnetRegistry.Handle(identityStation), online = true }));
        }
        if (method == "GET" && path == "/messages")
        {
            var since = query.TryGetValue("since", out var s) && long.TryParse(s, out var v) ? v : 0;
            var station = query.TryGetValue("station", out var st) ? st : null;
            if (identityStation is not null)
            {
                stations!.Touch(identityStation);
                // Khóa trạm chỉ đọc hộp tin của chính trạm (+ @tatca).
                if (station is not null && Stations.Canonical(station) != identityStation)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "khóa trạm chỉ đọc tin của chính trạm" }));
                station = identityStation;
            }
            var messages = store.Since(since, station).Select(ToJson).ToList();
            return ("200 OK", "application/json", Json(new { ok = true, latestSeq = store.LatestSeq, messages }));
        }
        if (method == "POST" && path == "/messages")
        {
            var (sender, target, text, clientId, error) = TailscaleHall.ParsePost(body, identityStation);
            if (error is not null || sender is null || target is null)
                return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
            if (identityStation is not null) stations!.Touch(identityStation);
            var (msg, added) = store.Add(sender, target, text, "tailnet", "tailscale", clientId);
            if (added) { try { onMessage?.Invoke(msg); } catch { } }
            return ("200 OK", "application/json", Json(new { ok = true, added, message = ToJson(msg) }));
        }
        return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
    }

    private static object ToJson(TailMessage m) => new
    {
        id = m.Id, seq = m.Seq, sender = m.Sender, target = m.Target, text = m.Text,
        time = m.Time.ToString("yyyy-MM-dd HH:mm:ss"), kind = m.Kind, source = m.Source,
    };

    private static Dictionary<string, string> ParseQuery(string rawPath)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = rawPath.IndexOf('?');
        if (i < 0) return result;
        foreach (var pair in rawPath[(i + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = pair.Split('=', 2);
            result[Uri.UnescapeDataString(kv[0])] =
                kv.Length > 1 ? Uri.UnescapeDataString(kv[1].Replace('+', ' ')) : "";
        }
        return result;
    }
}

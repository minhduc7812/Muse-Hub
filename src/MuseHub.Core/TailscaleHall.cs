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
    private readonly string? _file;
    private long _seq;

    /// <summary>Workflow bền (chưng cất Sim 23/12/2026): cấp file thì sảnh
    /// + seq lưu bền tại máy, Hub khởi động lại không reset seq/mất lệnh;
    /// bộ canh giữ lastSeq cũ vẫn đọc đúng tin sau mốc. Không cấp file =
    /// trong RAM như cũ (test). Ghi nguyên tử .tmp rồi thay.</summary>
    public TailscaleHallStore(string? file = null)
    {
        _file = string.IsNullOrWhiteSpace(file) ? null : file;
        if (_file is null) return;
        try
        {
            if (!File.Exists(_file)) return;
            var saved = JsonSerializer.Deserialize<HallSnapshot>(File.ReadAllText(_file));
            if (saved is null) return;
            _messages.AddRange(saved.Messages);
            _seq = Math.Max(saved.Seq,
                _messages.Count > 0 ? _messages.Max(m => m.Seq) : 0);
        }
        catch { /* file hỏng: bắt đầu sảnh trống, không chặn Hub mở */ }
    }

    private sealed record HallSnapshot(long Seq, List<TailMessage> Messages);

    private void SaveLocked()
    {
        if (_file is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var tmp = _file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(
                new HallSnapshot(_seq, _messages.ToList())));
            File.Move(tmp, _file, overwrite: true);
        }
        catch { /* ghi sảnh lỗi không chặn gửi tin; lượt sau ghi lại */ }
    }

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
            SaveLocked();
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

    /// <summary>Quyết định sao chép khóa kênh chung: có khóa mới chép, thông báo không chứa giá trị.</summary>
    public static (bool Ok, string? Text, string Message) ChannelKeyCopy(string? token)
    {
        var t = (token ?? "").Trim();
        return t.Length == 0
            ? (false, null, "Chưa có khóa kênh chung để sao chép.")
            : (true, t, "Đã sao chép khóa kênh chung. Dán vào điện thoại, không hiện giá trị tại đây.");
    }

    /// <summary>Địa chỉ + khóa để chép sang điện thoại/Local (không hiện sẵn).</summary>
    public static string ClipboardText(string ip, string token, int port = Port)
        => $"Kênh chung Muse Hub qua Tailscale\nĐịa chỉ: {Url(ip, port)}\nKhóa X-Hub-Token: {token}\n" +
           $"Gửi tin: POST {Url(ip, port)}messages {{\"sender\":\"Điện thoại\",\"target\":\"@tatca\",\"text\":\"alo, trạm điểm danh\"}}\n" +
           $"Đọc tin: GET {Url(ip, port)}messages?since=0";

    /// <summary>Trang điện thoại cùng tailnet: nhập khóa 1 lần, gửi/đọc sảnh.</summary>
    public static string PhonePageHtml() => """
        <!doctype html><html lang="vi"><head><meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover">
        <meta name="apple-mobile-web-app-capable" content="yes"><meta name="apple-mobile-web-app-title" content="Muse Hub">
        <link rel="manifest" href="manifest.webmanifest"><title>Muse Hub điện thoại</title><style>
        body{margin:0;background:#12101d;color:#f2f0fa;font-family:system-ui,sans-serif}
        header{padding:14px 16px;background:#1b1830;position:sticky;top:0}main{padding:12px 12px 150px;max-width:760px;margin:auto}
        .msg{background:#241f3d;border-radius:13px;padding:10px;margin:8px 0}.who{color:#c4b5fd;font-weight:700;font-size:13px}
        .chips{display:flex;gap:6px;flex-wrap:wrap;margin:8px 0}.chip{background:#2c2650;border:1px solid #4c4380;color:#fff;border-radius:999px;padding:8px 12px}
        .tabs{display:flex;gap:6px}.tab{flex:1;background:#241f3d;color:#fff;border:0;border-radius:10px;padding:10px}
        .bar{position:fixed;left:0;right:0;bottom:0;background:#17142a;padding:10px}
        .row{display:flex;gap:8px}textarea,input{flex:1;border-radius:12px;background:#100e1d;color:#fff;border:1px solid #4c4380;padding:12px;font-size:16px}
        button.send{border:0;border-radius:12px;background:#7c5cff;color:#fff;font-weight:700;padding:0 18px}
        .card{background:#1b1830;border-radius:13px;padding:12px;margin:8px 0;white-space:pre-wrap;word-break:break-word}
        </style></head><body><header><b>Muse Hub điện thoại</b><div id="st">Đang nối…</div>
        <div class="tabs"><button class="tab" onclick="show('sanh')">Sảnh</button><button class="tab" onclick="show('viec')">Điều phối</button><button class="tab" onclick="show('tram')">Trạm</button><button class="tab" onclick="show('sach')">Thư viện</button></div></header>
        <main><section id="sanh"><div id="list"></div></section>
        <section id="viec" hidden></section><section id="tram" hidden></section>
        <section id="sach" hidden><div class="row"><input id="q" placeholder="Tìm trong Vault/Bộ não/ZeroMem"><button class="send" onclick="search()">Tìm</button></div><div id="hits"></div></section></main>
        <div class="bar" id="bar"><div class="chips" id="chips"></div><div class="row"><textarea id="text" rows="2" placeholder="Nội dung lệnh"></textarea><button class="send" onclick="send()">Gửi</button></div></div>
        <script>
        let token=localStorage.getItem('hubToken')||prompt('Khóa kênh chung (chép từ Muse Hub Kho khóa)')||'';
        localStorage.setItem('hubToken',token);let since=0,target='@tatca';
        const H={'X-Hub-Token':token,'Content-Type':'application/json'};
        const esc=s=>String(s||'').replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]));
        for(const t of ['@tatca','@Quan','@Beacon','@Ember','@Milo','@Rocky','@TTS','@Local','@Chính']){const b=document.createElement('button');b.className='chip';b.textContent=t;b.onclick=()=>{target=t;st.textContent='Gửi tới '+t};chips.appendChild(b)}
        function show(id){for(const s of ['sanh','viec','tram','sach'])document.getElementById(s).hidden=s!==id;bar.hidden=id!=='sanh';if(id==='viec')loadTasks();if(id==='tram')loadStatus()}
        async function load(){try{const r=await fetch('messages?since='+since,{headers:H});
        if(!r.ok){st.textContent='Khóa chưa đúng hoặc Hub chưa mở kênh.';return}
        const d=await r.json();st.textContent='Đã nối Hub · gửi tới '+target;
        for(const m of d.messages){since=Math.max(since,m.seq);
        list.innerHTML+='<div class="msg"><div class="who">'+esc(m.sender)+' → '+esc(m.target)+' · '+esc(m.source||'')+'</div><div>'+esc(m.text)+'</div></div>'}
        window.scrollTo(0,document.body.scrollHeight)}catch(e){st.textContent='Chưa nối được Hub qua Tailscale.'}}
        async function send(){const v=text.value.trim();if(!v)return;
        const r=await fetch('messages',{method:'POST',headers:H,body:JSON.stringify({sender:'Điện thoại',target:target,text:v,clientId:Date.now()+'-'+Math.random()})});
        if(r.ok){text.value='';st.textContent='Đã ghi sảnh '+target+', chờ Quan chuyển.';load()}else st.textContent='Gửi chưa được: kiểm khóa.'}
        async function loadTasks(){const r=await fetch('tasks',{headers:H});const d=await r.json();
        viec.innerHTML=(d.tasks||[]).map(t=>'<div class="card"><b>'+esc(t.title)+'</b>\n'+esc(t.station)+' · '+esc(t.state)+' · hạn '+esc(t.deadline)+'\n'+esc(t.receipt||'')+'</div>').join('')||'<div class="card">Chưa có việc.</div>'}
        function pickStation(t){target='@'+t;show('sanh');st.textContent='Gửi tới '+target+' qua Hub (phiên/khóa giữ tại lõi Windows)'}
        async function loadStatus(){const r=await fetch('phone/status',{headers:H});const d=await r.json();
        tram.innerHTML='<div class="card">Hub '+esc(d.version)+' · kênh Tailscale 8765 mở\n'+esc(d.deskNote||'')+'</div>'+(d.desk||[]).map(s=>'<div class="card"><b>'+esc(s.station)+'</b> · '+esc(s.network)+'\nHồ sơ: '+esc(s.profile)+' · Phiên: '+esc(s.session)+'\n'+esc(s.chatRoute)+'\n<button class="chip" onclick="pickStation(\''+esc(s.station)+'\')">Mở khung chat '+esc(s.station)+'</button></div>').join('')}
        async function search(){const r=await fetch('library/search?q='+encodeURIComponent(q.value),{headers:H});const d=await r.json();
        hits.innerHTML=(d.hits||[]).map(h=>'<div class="card">'+esc(h.group)+' · '+esc(h.path)+'</div>').join('')||'<div class="card">Không thấy.</div>'}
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
    private readonly TaskStore? _tasks;
    private readonly Action<TaskItem, string>? _onTask;
    private readonly ApprovalStore? _approvals;
    private readonly Action<ApprovalItem, string>? _onApproval;
    private readonly SoProposalStore? _soProposals;
    private readonly Action<SoProposalItem, string>? _onSoProposal;
    private readonly SoLocalStore? _soLocal;
    private readonly SoFilteredStore? _soFiltered;
    private readonly SoPkgStore? _soPkg;
    private readonly DurableRunStore? _runs; // workflow bền: run/checkpoint/duyệt/trace
    private readonly Action<DurableRun, string>? _onRun;
    private readonly QuotaStore? _quota; // quota/reset tung tram (1.1.34)
    private readonly ErrorStore? _errors; // gom loi fingerprint (1.1.37, y Rustrak)
    private readonly CommandGateStore? _commands; // duyet lenh AI (1.1.40)
    private readonly Action<CommandProposal, string>? _onCommand;
    private readonly MuseNetworkBridgeStore? _bridge; // cau Muse Network qua Quan (1.1.40)
    private readonly EventStore? _events; // su kien day long-poll (1.1.41)
    private readonly DailyReportStore? _dailyReports; // bao cao ngay Tram Chinh -> Quan (1.1.53)
    private readonly Action<DailyReportItem, string>? _onDailyReport;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public bool Running => _listener is not null;
    public string? BindIp { get; private set; }
    public int BoundPort { get; private set; }

    public TailscaleHallServer(TailscaleHallStore store, string token = "",
        Action<TailMessage>? onMessage = null, StationTailnetRegistry? stations = null,
        LibraryGate? library = null, PairingGate? pairing = null, Action<string>? onPairRequest = null,
        TaskStore? tasks = null, Action<TaskItem, string>? onTask = null,
        ApprovalStore? approvals = null, Action<ApprovalItem, string>? onApproval = null,
        SoProposalStore? soProposals = null, Action<SoProposalItem, string>? onSoProposal = null,
        SoLocalStore? soLocal = null, SoFilteredStore? soFiltered = null, SoPkgStore? soPkg = null,
        DurableRunStore? runs = null, Action<DurableRun, string>? onRun = null, QuotaStore? quota = null, ErrorStore? errors = null,
        CommandGateStore? commands = null, Action<CommandProposal, string>? onCommand = null,
        MuseNetworkBridgeStore? bridge = null, EventStore? events = null,
        DailyReportStore? dailyReports = null, Action<DailyReportItem, string>? onDailyReport = null)
    { _store = store; _token = token ?? ""; _onMessage = onMessage; _stations = stations; _library = library; _pairing = pairing; _onPairRequest = onPairRequest; _tasks = tasks; _onTask = onTask; _approvals = approvals; _onApproval = onApproval; _soProposals = soProposals; _onSoProposal = onSoProposal; _soLocal = soLocal; _soFiltered = soFiltered; _soPkg = soPkg; _runs = runs; _onRun = onRun; _quota = quota; _errors = errors; _commands = commands; _onCommand = onCommand; _bridge = bridge; _events = events; _dailyReports = dailyReports; _onDailyReport = onDailyReport; }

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
            && int.TryParse(cl, out var parsed) ? Math.Clamp(parsed, 0, 48 * 1024 * 1024) : 0;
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
        => RouteRequest(_store, _token, method, rawPath, headers, body, _onMessage, _stations, _library, _pairing, _onPairRequest, _tasks, _onTask, _approvals, _onApproval, _soProposals, _onSoProposal, _soLocal, _soFiltered, _soPkg, _runs, _onRun, _quota, _errors, _commands, _onCommand, _bridge, _events, _dailyReports, _onDailyReport);

    /// <summary>Định tuyến HTTP kênh chung (tách khỏi socket để test thật
    /// routing/auth/store/callback ngay cả khi máy build chặn TCP).</summary>
    public static (string Status, string ContentType, string Payload) RouteRequest(
        TailscaleHallStore store, string token, string method, string rawPath,
        Dictionary<string, string> headers, string body, Action<TailMessage>? onMessage = null,
        StationTailnetRegistry? stations = null, LibraryGate? library = null, PairingGate? pairing = null, Action<string>? onPairRequest = null,
        TaskStore? tasks = null, Action<TaskItem, string>? onTask = null,
        ApprovalStore? approvals = null, Action<ApprovalItem, string>? onApproval = null,
        SoProposalStore? soProposals = null, Action<SoProposalItem, string>? onSoProposal = null,
        SoLocalStore? soLocal = null, SoFilteredStore? soFiltered = null, SoPkgStore? soPkg = null,
        DurableRunStore? runs = null, Action<DurableRun, string>? onRun = null, QuotaStore? quota = null, ErrorStore? errors = null,
        CommandGateStore? commands = null, Action<CommandProposal, string>? onCommand = null,
        MuseNetworkBridgeStore? bridge = null, EventStore? events = null,
        DailyReportStore? dailyReports = null, Action<DailyReportItem, string>? onDailyReport = null)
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
        // 1.1.41 su kien day: Hub tu phat khi viec that xay ra, nguoi
        // nghe long-poll /events nhan ngay, khong quet vong.
        void Emit(string clientId, string type, string station, string source,
            string title, string detail, string refId)
        { try { events?.Emit(clientId, type, station, source, title, detail, refId); } catch { } }
        object EventJson(HubEvent e) => new { seq = e.Seq, clientId = e.ClientId,
            type = e.Type, station = e.Station, source = e.Source,
            title = e.Title, detail = e.Detail, refId = e.RefId,
            createdAt = e.CreatedAt, label = e.Label };

        if (method == "OPTIONS") return ("204 No Content", "text/plain", "");
        if (method == "GET" && (path == "/" || path == "/phone"))
            return ("200 OK", "text/html", TailscaleHall.PhonePageHtml());
        if (method == "GET" && path == "/manifest.webmanifest")
            return ("200 OK", "application/manifest+json",
                "{\"name\":\"Muse Hub\",\"short_name\":\"Muse Hub\",\"start_url\":\"/phone\",\"display\":\"standalone\",\"background_color\":\"#12101d\",\"theme_color\":\"#1b1830\"}");
        if (method == "GET" && path == "/phone/status")
        {
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            return ("200 OK", "application/json", Json(new { ok = true,
                version = Updater.CurrentVersion, latestSeq = store.LatestSeq,
                stations = MuseNetwork.Stations.Select(s => new
                    { station = s.Station, role = s.Role, receipt = s.Receipt }).ToList(),
                // 1.1.44 Desk điện thoại: chỉ nhãn trạm/hồ sơ/đường
                // chat; phiên/khóa giữ tại lõi Windows, điện thoại
                // không nhận mật khẩu/cookie trạm.
                desk = StationDesk.PhoneCards().Select(c => new
                    { station = c.Station, profile = c.Profile,
                      session = c.Session, network = c.NetworkLabel,
                      chatRoute = c.ChatRoute }).ToList(),
                deskNote = StationDesk.CoreKeepsSessionNote,
                // 1.1.45 cửa sổ chat riêng từng trạm cho điện thoại:
                // chỉ nhãn trạm/đường chat, không mật khẩu/cookie.
                chatWindows = StationChatWindows.PhoneWindows().Select(w => new
                    { station = w.Station, label = w.Label,
                      chatRoute = w.Route }).ToList(),
                chatRealtimeNote = StationChatWindows.RealtimeNote,
                tasks = tasks?.VisibleFor(identityStation).Count ?? 0,
                pendingApprovals = approvals?.PendingCount ?? 0,
                pendingSo = soProposals?.PendingCount ?? 0,
                pendingDailyReports = dailyReports?.PendingCount ?? 0,
                soFilteredRecords = soFiltered?.Status().Records ?? 0 }));
        }
        if (method == "GET" && path == "/health")
            return ("200 OK", "application/json", Json(new
            { ok = true, service = "muse-hub-tailscale-hall", version = Updater.CurrentVersion, latestSeq = store.LatestSeq,
              pendingApprovals = approvals?.PendingCount ?? 0,
              pendingSo = soProposals?.PendingCount ?? 0,
              activeRuns = runs?.ActiveCount ?? 0,
              silenceAlerts = runs?.SilenceAlerts().Count ?? 0,
              quotaAtCap = quota?.Load().Count(q => q.AtCap) ?? 0,
              openErrors = errors?.Load().Count(g => g.Status == "open") ?? 0,
              regressionErrors = errors?.Load().Count(g => g.Regression) ?? 0,
              pendingDailyReports = dailyReports?.PendingCount ?? 0,
              pendingCommands = commands?.PendingCount ?? 0,
              pendingBridge = bridge?.PendingCount ?? 0,
              pendingEvents = events?.PendingCount ?? 0,
              latestEventSeq = events?.LatestSeq ?? 0,
              decisionsWaiting = (approvals?.PendingCount ?? 0) + (soProposals?.PendingCount ?? 0) + (commands?.PendingCount ?? 0) + (runs?.Load().Count(r => r.State == "cho-duyet") ?? 0),
              soFilteredRecords = soFiltered?.Status().Records ?? 0 }));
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
        if (path.StartsWith("/daily-reports"))
        {
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (dailyReports is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "tab báo cáo ngày chưa nối tại Hub" }));
            // Báo cáo ngày là việc Trạm Chính -> Quan trình Cậu:
            // chỉ khóa Chính/Quan (hoặc khóa chung của Cậu/điện thoại
            // khi đọc) chạm được, trạm phụ không đọc/ghi thay.
            var commonKey = token.Length > 0 && presented == token;
            if (identityStation is not null) stations!.Touch(identityStation);
            object ReportJson(DailyReportItem r) => new { id = r.Id, requestId = r.RequestId,
                date = r.Date, slot = r.Slot, title = r.Title, body = r.Body,
                sourceStation = r.SourceStation, createdAt = r.CreatedAt,
                sha256 = r.Sha256, state = r.State, stateLabel = r.StateLabel,
                presentedAt = r.PresentedAt, presentedBy = r.PresentedBy };
            if (method == "GET" && path == "/daily-reports")
            {
                if (identityStation is not ("Chính" or "Quan") && !commonKey)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "báo cáo ngày chỉ Quan/Chính đọc" }));
                query.TryGetValue("date", out var qDate);
                query.TryGetValue("q", out var qText);
                query.TryGetValue("state", out var qState);
                var list = dailyReports.List(qDate, qText, qState).Select(ReportJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, reports = list,
                    pendingDailyReports = dailyReports.PendingCount }));
            }
            if (method == "POST" && path == "/daily-reports")
            {
                if (identityStation is not ("Chính" or "Quan"))
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "gửi báo cáo ngày cần khóa riêng Trạm Chính hoặc Quan" }));
                string date = "", slot = "", title = "", reportBody = "", requestId = "";
                try { using var doc = JsonDocument.Parse(body ?? "");
                    string G(string n) => doc.RootElement.TryGetProperty(n, out var v) ? v.GetString() ?? "" : "";
                    date = G("date"); slot = G("slot"); title = G("title");
                    reportBody = G("body"); requestId = G("requestId");
                } catch { }
                var (item, duplicate, error) = dailyReports.Create(
                    identityStation, date, slot, title, reportBody, requestId);
                if (item is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                if (!duplicate)
                {
                    Emit($"daily-report-{item.Id}", "daily-report.received",
                        identityStation, identityStation, item.Title,
                        $"{item.Date} {item.Slot} · SHA-256 {item.Sha256}", item.Id);
                    try { onDailyReport?.Invoke(item, "BAO-CAO-NGAY"); } catch { }
                }
                return ("200 OK", "application/json", Json(new { ok = true,
                    duplicate, report = ReportJson(item),
                    pendingDailyReports = dailyReports.PendingCount }));
            }
            if (method == "POST" && path == "/daily-reports/presented")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "đánh dấu đã trình Cậu cần khóa Quan" }));
                string id = "";
                try { using var doc = JsonDocument.Parse(body ?? "");
                    id = doc.RootElement.GetProperty("id").GetString() ?? "";
                } catch { }
                var (item, error) = dailyReports.MarkPresented(id, "Quan");
                if (item is null)
                    return ("404 Not Found", "application/json", Json(new { ok = false, error }));
                try { onDailyReport?.Invoke(item, "DA-TRINH"); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true,
                    report = ReportJson(item),
                    pendingDailyReports = dailyReports.PendingCount }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }
        if (path.StartsWith("/library"))
        {
            if (library is null)
                return ("503 Service Unavailable", "application/json",
                    Json(new { ok = false, error = "cổng thư viện chưa nối tại Hub" }));
            if (identityStation is not null) stations!.Touch(identityStation);
            var libIdentity = identityStation ??
                (method == "GET" && token.Length > 0 && presented == token ? "Điện thoại" : null);
            var r = library.Route(method, path, query, body, libIdentity);
            if (r.Receipt is not null) { try { onMessage?.Invoke(r.Receipt); } catch { } }
            return (r.Status, "application/json", r.Payload);
        }
        if (path.StartsWith("/tasks"))
        {
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (tasks is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "bảng điều phối chưa nối tại Hub" }));
            if (identityStation is not null) stations!.Touch(identityStation);
            // Kèm giá trị + Freehand nhà (luật vừa sức/đồng hồ/ngữ cảnh)
            // để SoWin đồng bộ không rơi số; chưa đo giữ nguyên chưa đo.
            object TaskJson(TaskItem t) => new { id = t.Id, project = t.Project, title = t.Title,
                station = t.Station, state = t.State, deadline = t.Deadline, receipt = t.Receipt, verdict = t.Verdict,
                valueScore = t.ValueScore, repeat = t.Repeat, autoRoute = t.AutoRoute,
                modelTier = t.ModelTier, tokenBudget = t.TokenBudget, tokensUsed = t.TokensUsed,
                costBudgetUsd = t.CostBudgetUsd, costUsedUsd = t.CostUsedUsd,
                timeBudgetMin = t.TimeBudgetMin, elapsedMin = t.ElapsedMin,
                contextPct = t.ContextPct, checkpoint = t.Checkpoint };
            if (method == "GET" && path == "/tasks")
            {
                var list = tasks.VisibleFor(identityStation).Select(TaskJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, tasks = list,
                    summary = TaskBoard.Summary(tasks.VisibleFor(identityStation)) }));
            }
            if (method == "POST" && path is "/tasks/claim" or "/tasks/receipt")
            {
                if (identityStation is null)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "CLAIM/biên nhận cần khóa riêng của trạm được gán" }));
                string id = "", receipt = "";
                try { using var doc = JsonDocument.Parse(body ?? "");
                    id = doc.RootElement.GetProperty("id").GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("receipt", out var rv)) receipt = rv.GetString() ?? "";
                } catch { }
                var (task, error) = path == "/tasks/claim"
                    ? tasks.Claim(id, identityStation)
                    : tasks.Receipt(id, identityStation, receipt);
                if (task is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var kind = path == "/tasks/claim" ? "CLAIM" : "BIEN-NHAN";
                var (msg, added) = store.Add(identityStation, "Quan",
                    $"{kind} [{task.Id}] {task.Title} → {task.State}" +
                    (kind == "BIEN-NHAN" ? ": " + task.Receipt : ""), "dieu-phoi", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                if (kind == "BIEN-NHAN")
                    Emit($"task-done-{task.Id}-{task.State}", "station.done",
                        identityStation, identityStation,
                        $"[{task.Id}] {task.Title}", task.Receipt, task.Id);
                try { onTask?.Invoke(task, kind); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, task = TaskJson(task) }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }

        if (path.StartsWith("/approvals"))
        {
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (approvals is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "hàng duyệt quyền chưa nối tại Hub" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "hàng duyệt quyền cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            object ApprovalJson(ApprovalItem a) => new { id = a.Id, station = a.Station,
                title = a.Title, detail = a.Detail, kind = a.Kind, state = a.State,
                createdAt = a.CreatedAt, decidedAt = a.DecidedAt,
                decidedBy = a.DecidedBy, note = a.Note };
            if (method == "GET" && path == "/approvals")
            {
                var list = approvals.VisibleFor(identityStation).Select(ApprovalJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, approvals = list,
                    pending = approvals.VisibleFor(identityStation).Count(a => a.State == "pending") }));
            }
            if (method == "POST" && path == "/approvals")
            {
                string title = "", detail = "", kind = "";
                try { using var doc = JsonDocument.Parse(body ?? "");
                    string Get(string n) => doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    title = Get("title"); detail = Get("detail"); kind = Get("kind");
                } catch { }
                var (item, error) = approvals.Create(identityStation, title, detail, kind);
                if (item is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add(identityStation, "Quan",
                    $"XIN-DUYET [{item.Id}] ({item.Kind}) {item.Title}" +
                    (item.Detail.Length > 0 ? " — " + item.Detail : "") +
                    ". Cậu duyệt trong Hub trang Duyệt quyền.", "duyet-quyen", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                try { onApproval?.Invoke(item, "XIN-DUYET"); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, approval = ApprovalJson(item) }));
            }
            if (method == "POST" && path == "/approvals/decide")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "quyết duyệt chỉ khóa Quan hoặc Cậu bấm trong Hub; trạm không tự duyệt" }));
                string id = "", decision = "", note = ""; bool? approved = null;
                try { using var doc = JsonDocument.Parse(body ?? "");
                    string Get(string n) => doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                    id = Get("id"); decision = Get("decision"); note = Get("note");
                    if (doc.RootElement.TryGetProperty("approved", out var av)
                        && av.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        approved = av.GetBoolean();
                } catch { }
                var flat = decision.Trim().ToLowerInvariant();
                bool? verdict = approved ?? (flat is "approve" or "approved" or "duyet" or "đã duyệt" ? true
                    : flat is "reject" or "rejected" or "tu-choi" or "từ chối" ? false : null);
                if (verdict is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error = "decision phải là approve/reject" }));
                var (item, error) = approvals.Decide(id, verdict.Value, note, "Quan");
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add("Quan", item.Station,
                    $"DUYET-QUYEN [{item.Id}] {item.StateLabel}: {item.Title}" +
                    (item.Note.Length > 0 ? ". Ghi chú: " + item.Note : "") +
                    ". Trạm thi hành theo quyết định này.", "duyet-quyen", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                try { onApproval?.Invoke(item, item.StateLabel); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, approval = ApprovalJson(item) }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }


        if (path.StartsWith("/commands"))
        {
            // Duyệt lệnh AI 1.1.40: trạm đề xuất, Cậu/Quan quyết, chỉ
            // lệnh đã duyệt trạm chủ mới nhận chạy + biên nhận.
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (commands is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "hàng duyệt lệnh AI chưa nối tại Hub" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "duyệt lệnh AI cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            object CommandJson(CommandProposal c) => new { id = c.Id, station = c.Station,
                title = c.Title, command = c.Command, detail = c.Detail, state = c.State,
                stateLabel = c.StateLabel, createdAt = c.CreatedAt, decidedAt = c.DecidedAt,
                decidedBy = c.DecidedBy, note = c.Note, receipt = c.Receipt };
            string CG(string n) { try { using var d = JsonDocument.Parse(body ?? "");
                return d.RootElement.TryGetProperty(n, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; } catch { return ""; } }
            if (method == "GET" && path == "/commands")
            {
                var list = commands.VisibleFor(identityStation).Select(CommandJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, commands = list,
                    pending = commands.VisibleFor(identityStation).Count(c => c.State == "pending") }));
            }
            if (method == "POST" && path == "/commands")
            {
                var (item, error) = commands.Propose(identityStation,
                    CG("title"), CG("command"), CG("detail"));
                if (item is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add(identityStation, "Quan",
                    $"XIN-DUYET-LENH [{item.Id}] {item.Title} — lệnh: {item.Command}" +
                    ". Cậu duyệt trong Hub Radar & Quyết định, chưa duyệt cấm chạy.",
                    "duyet-lenh", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                Emit($"command-pending-{item.Id}", "command.pending",
                    item.Station, identityStation,
                    $"[{item.Id}] {item.Title}", item.Command, item.Id);
                try { onCommand?.Invoke(item, "XIN-DUYET-LENH"); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, command = CommandJson(item) }));
            }
            if (method == "POST" && path == "/commands/decide")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "quyết duyệt lệnh chỉ khóa Quan hoặc Cậu bấm trong Hub; trạm không tự duyệt" }));
                bool? approved = null;
                try { using var d = JsonDocument.Parse(body ?? "");
                    if (d.RootElement.TryGetProperty("approved", out var av)
                        && av.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        approved = av.GetBoolean(); } catch { }
                var flat = CG("decision").Trim().ToLowerInvariant();
                bool? verdict = approved ?? (flat is "approve" or "approved" or "duyet" or "đã duyệt" ? true
                    : flat is "reject" or "rejected" or "tu-choi" or "từ chối" ? false : null);
                if (verdict is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error = "decision phải là approve/reject" }));
                var (item, error) = commands.Decide(CG("id"), verdict.Value, CG("note"), "Quan");
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add("Quan", item.Station,
                    $"DUYET-LENH [{item.Id}] {item.StateLabel}: {item.Title}" +
                    (item.Note.Length > 0 ? ". Lý do/ghi chú: " + item.Note : "") +
                    (verdict.Value ? ". Trạm nhận chạy qua POST /commands/execute rồi biên nhận."
                                   : ". Cấm chạy lệnh này."),
                    "duyet-lenh", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                Emit($"command-decided-{item.Id}-{item.State}", "command.decided",
                    item.Station, "Quan",
                    $"[{item.Id}] {item.StateLabel}: {item.Title}", item.Note, item.Id);
                try { onCommand?.Invoke(item, item.StateLabel); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, command = CommandJson(item) }));
            }
            if (method == "POST" && path == "/commands/execute")
            {
                var (item, error) = commands.ClaimExecute(CG("id"), identityStation);
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                try { onCommand?.Invoke(item, "DANG-CHAY"); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, command = CommandJson(item) }));
            }
            if (method == "POST" && path == "/commands/receipt")
            {
                bool ok = false;
                try { using var d = JsonDocument.Parse(body ?? "");
                    if (d.RootElement.TryGetProperty("ok", out var ov)
                        && ov.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        ok = ov.GetBoolean(); } catch { }
                var (item, error) = commands.Receipt(CG("id"), identityStation, ok, CG("receipt"));
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add(identityStation, "Quan",
                    $"BIEN-NHAN-LENH [{item.Id}] {item.StateLabel}: {item.Title}" +
                    (item.Receipt.Length > 0 ? " — " + item.Receipt : ""),
                    "duyet-lenh", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                Emit($"command-done-{item.Id}-{item.State}", "station.done",
                    item.Station, identityStation,
                    $"[{item.Id}] {item.StateLabel}: {item.Title}", item.Receipt, item.Id);
                try { onCommand?.Invoke(item, item.StateLabel); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, command = CommandJson(item) }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }

        if (path.StartsWith("/errors"))
        {
            // Gom loi fingerprint (y Rustrak, 1.1.37): tram bao loi da loc
            // bi mat truoc ghi; staff Quan doc/dong loi. Khong gui ra ngoai.
            if (!Authorized() || identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "API lỗi cần khóa riêng của trạm" }));
            if (errors is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho lỗi chưa nối tại Hub" }));
            string ES(string name) { try { using var d = JsonDocument.Parse(body ?? ""); return d.RootElement.TryGetProperty(name, out var v) ? v.GetString() ?? "" : ""; } catch { return ""; } }
            object ErrJson(ErrorGroup g) => new { fingerprint = g.Fingerprint, title = g.Title,
                source = g.Source, level = g.Level, count = g.Count, firstSeen = g.FirstSeen,
                lastSeen = g.LastSeen, firstVersion = g.FirstVersion, lastVersion = g.LastVersion,
                versions = g.Versions, stations = g.Stations, status = g.Status,
                regression = g.Regression, sample = g.Sample };
            if (method == "POST" && path == "/errors/report")
            {
                // Milo DỪNG 1.1.38: source ép danh tính khóa trạm,
                // không nhận source client tự khai (chặn mạo danh).
                var src = identityStation;
                var (g, isNew, isReg) = errors.Report(src, ES("title"), ES("detail"),
                    ES("level") is { Length: > 0 } lv ? lv : "error",
                    ES("version") is { Length: > 0 } vv ? vv : null, identityStation);
                if (isNew || isReg)
                    store.Add("Hub", "Quan", (isReg ? "LỖI TÁI PHÁT: " : "LỖI MỚI: ") + g.Label,
                        "gom-loi", "tailscale", $"loi-{g.Fingerprint}-{g.Count}");
                return ("200 OK", "application/json", Json(new { ok = true, isNew, isRegression = isReg, group = ErrJson(g) }));
            }
            if (method == "GET" && path == "/errors")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "đọc bảng lỗi cần quyền staff (Quan)" }));
                return ("200 OK", "application/json", Json(new { ok = true,
                    summary = errors.Summary(),
                    groups = errors.Load().OrderByDescending(g => g.LastSeen).Select(ErrJson).ToList(),
                    releaseHealth = errors.ReleaseHealth().Select(h => new
                        { version = h.Version, groups = h.Groups, events = h.Events, open = h.Open }).ToList() }));
            }
            if (method == "POST" && path == "/errors/resolve")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "đóng lỗi cần quyền staff (Quan)" }));
                return errors.Resolve(ES("fingerprint"))
                    ? ("200 OK", "application/json", Json(new { ok = true }))
                    : ("404 Not Found", "application/json", Json(new { ok = false, error = "không thấy fingerprint" }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "đường lỗi chưa có" }));
        }
        if (path.StartsWith("/jobs") || path.StartsWith("/radar") || path.StartsWith("/quota"))
        {
            // 1.1.34 chưng cất 3 ý repo: API việc theo ghế quyền mức
            // read/generate/staff (ý muse4ai) chạy trên lượt bền sẵn có;
            // radar + hộp quyết định (ý muse-deck); quota/reset + chuyển
            // việc khi chạm trần (ý muse-switcher). Khóa riêng bắt buộc.
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "API việc/radar/quota cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            var level = JobApiPolicy.LevelFor(identityStation);
            string JGet(string n)
            {
                try { using var doc = JsonDocument.Parse(body ?? "");
                    return doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                } catch { return ""; }
            }
            long JNum(string n)
            {
                try { using var doc = JsonDocument.Parse(body ?? "");
                    return doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var x) ? x : -1;
                } catch { return -1; }
            }
            object QuotaJson(StationQuota q) => new { station = q.Station, used = q.Used,
                limit = q.Limit, unit = q.Unit, percent = q.Percent, atCap = q.AtCap,
                nearCap = q.NearCap, resetAt = q.ResetAt, updatedAt = q.UpdatedAt,
                source = q.Source, label = q.Label, detail = q.DetailLabel,
                weeklyPercent = q.WeeklyPercent, weeklyReset = q.WeeklyReset,
                extraPercent = q.ExtraPercent, extraRemaining = q.ExtraRemaining,
                measuredAt = q.MeasuredAt };
            object JobJson(DurableRun r) => new { runId = r.RunId, title = r.Title,
                seat = r.Station, station = r.Station, state = r.State,
                stateLabel = r.StateLabel, createdBy = r.CreatedBy,
                requestId = r.IdempotencyKey, checkpointStep = r.CheckpointStep,
                checkpoint = r.Checkpoint, receipt = r.Receipt,
                updatedAt = r.UpdatedAt, lastSignalAt = r.LastSignalAt };
            if (method == "GET" && path == "/quota")
            {
                var all = quota?.Load() ?? new List<StationQuota>();
                var visible = identityStation == "Quan" ? all
                    : all.Where(q => q.Station == identityStation).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, level,
                    quotas = visible.Select(QuotaJson).ToList(),
                    bestStation = identityStation == "Quan" ? quota?.BestStation("") : null }));
            }
            if (method == "POST" && path == "/quota/report")
            {
                if (quota is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho quota chưa nối tại Hub" }));
                var target = identityStation == "Quan"
                    ? Stations.Canonical(JGet("station")) ?? identityStation
                    : identityStation;
                var (q, error) = quota.Report(target, JNum("used"), JNum("limit"),
                    JGet("unit"), JGet("resetAt"), JGet("source"));
                if (q is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                if (q.AtCap)
                {
                    var (msg, added) = store.Add(target, "Quan",
                        $"QUOTA-CHAM-TRAN {target}: {q.Label}. Chuyển việc kèm tóm tắt qua POST /jobs/transfer hoặc chờ reset.",
                        "quota", "tailscale", $"quota-cap-{target}-{q.UpdatedAt}");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                }
                return ("200 OK", "application/json", Json(new { ok = true, level, quota = QuotaJson(q) }));
            }
            if (method == "GET" && path == "/radar")
            {
                var decisions = RadarQuota.DecisionBox(
                    approvals?.Load() ?? new List<ApprovalItem>(),
                    runs?.Load() ?? new List<DurableRun>(),
                    soProposals?.Load() ?? new List<SoProposalItem>(),
                    commands?.Load() ?? new List<CommandProposal>());
                var cards = RadarQuota.Radar(TaskBoard.BoardStations,
                    tasks?.Load() ?? new List<TaskItem>(),
                    runs?.Load() ?? new List<DurableRun>(), decisions,
                    runs?.SilenceAlerts() ?? new List<SilenceAlert>(),
                    quota?.Load() ?? new List<StationQuota>());
                if (identityStation != "Quan")
                {
                    cards = cards.Where(c => c.Station == identityStation).ToList();
                    decisions = decisions.Where(d => d.Station == identityStation).ToList();
                }
                return ("200 OK", "application/json", Json(new { ok = true, level,
                    summary = RadarQuota.Summary(cards, decisions),
                    radar = cards.Select(c => new { station = c.Station, state = c.State,
                        stateLabel = c.StateLabel, openRuns = c.OpenRuns,
                        waitingDecision = c.WaitingDecision, silenceLevel = c.SilenceLevel,
                        quotaLabel = c.QuotaLabel, detail = c.Detail }).ToList(),
                    latestEvent = events?.Latest is { } le ? EventJson(le) : null,
                    recentEvents = (events?.Load() ?? new List<HubEvent>())
                        .Where(e => identityStation == "Quan" || e.Station == identityStation)
                        .OrderByDescending(e => e.Seq).Take(10)
                        .Select(EventJson).ToList(),
                    decisions = decisions.Select(d => new { source = d.Source,
                        sourceLabel = d.SourceLabel, id = d.Id, station = d.Station,
                        title = d.Title, detail = d.Detail, createdAt = d.CreatedAt,
                        page = d.Page }).ToList() }));
            }
            if (path.StartsWith("/jobs"))
            {
                if (runs is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho lượt chạy bền chưa nối tại Hub" }));
                if (method == "GET" && path == "/jobs")
                {
                    var list = runs.VisibleFor(identityStation);
                    return ("200 OK", "application/json", Json(new { ok = true, level,
                        jobs = list.Select(JobJson).ToList(),
                        summary = DurableRunStore.Summary(list) }));
                }
                if (method == "POST" && path == "/jobs")
                {
                    if (!JobApiPolicy.Allows(identityStation, JobApiPolicy.Generate))
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = "giao việc cần quyền generate trở lên" }));
                    var requested = JGet("seat").Length > 0 ? JGet("seat") : JGet("station");
                    var (seat, seatError) = JobApiPolicy.SeatFor(identityStation, requested);
                    if (seat is null)
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = seatError }));
                    var requestId = JGet("requestId").Length > 0
                        ? JGet("requestId") : JGet("idempotencyKey");
                    var (run, created, error) = runs.Create(requestId, JGet("title"), seat, identityStation);
                    if (run is null)
                        return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                    if (created)
                    {
                        var (msg, added) = store.Add(identityStation, seat,
                            $"GIAO-VIEC [{run.RunId}] {seat}: {run.Title} (requestId {run.IdempotencyKey})",
                            "jobs", "tailscale", $"job-{run.RunId}-tao");
                        if (added) { try { onMessage?.Invoke(msg); } catch { } }
                        try { onRun?.Invoke(run, "TAO-LUOT"); } catch { }
                    }
                    return ("200 OK", "application/json", Json(new { ok = true, level,
                        created, job = JobJson(run) }));
                }
                if (method == "POST" && path == "/jobs/transfer")
                {
                    // Chuyển việc: staff (Quan) chuyển mọi lượt; trạm tự
                    // chuyển lượt của mình khi quota chạm trần đã báo.
                    var runId = JGet("runId");
                    var current = runs.Load().FirstOrDefault(r => r.RunId == runId.Trim());
                    if (current is null)
                        return ("404 Not Found", "application/json", Json(new { ok = false, error = "không thấy lượt chạy " + runId }));
                    var ownAtCap = current.Station == identityStation
                        && quota?.For(identityStation)?.AtCap == true;
                    if (identityStation != "Quan" && !ownAtCap)
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = "chuyển việc cần quyền staff, hoặc trạm tự chuyển lượt của mình khi quota chạm trần đã báo" }));
                    var to = JGet("toStation").Length > 0 ? JGet("toStation") : JGet("seat");
                    if (to.Length == 0) to = quota?.BestStation(current.Station) ?? "";
                    if (to.Length == 0)
                        return ("409 Conflict", "application/json", Json(new { ok = false, error = "chưa trạm nào báo quota còn lượt để nhận việc chuyển" }));
                    var (run, error) = runs.Transfer(runId, to, JGet("summary"), identityStation);
                    if (run is null)
                        return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                    var (msg, added) = store.Add(identityStation, run.Station,
                        $"CHUYEN-VIEC [{run.RunId}] → {run.Station}: {run.Title}. Tóm tắt: {run.Checkpoint}",
                        "jobs", "tailscale", $"job-{run.RunId}-chuyen-{run.UpdatedAt}");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    try { onRun?.Invoke(run, "CHUYEN-VIEC"); } catch { }
                    return ("200 OK", "application/json", Json(new { ok = true, level, job = JobJson(run) }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }

        if (path.StartsWith("/runs"))
        {
            // Workflow bền (chưng cất Sim): run ID + checkpoint + chống
            // trùng + human block + trace/cảnh báo im lặng. Khóa riêng
            // trạm bắt buộc; Quan tạo lượt cho trạm đích, trạm tự tạo
            // lượt của mình; quyết duyệt chỉ Quan.
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (runs is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho lượt chạy bền chưa nối tại Hub" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "lượt chạy bền cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            object RunJson(DurableRun r) => new { runId = r.RunId, title = r.Title,
                station = r.Station, state = r.State, stateLabel = r.StateLabel,
                createdBy = r.CreatedBy, idempotencyKey = r.IdempotencyKey, createdAt = r.CreatedAt, updatedAt = r.UpdatedAt,
                lastSignalAt = r.LastSignalAt, checkpointStep = r.CheckpointStep,
                checkpoint = r.Checkpoint, approvalTitle = r.ApprovalTitle,
                approvalDetail = r.ApprovalDetail, receipt = r.Receipt,
                steps = r.Steps.Select(x => new { key = x.Key, state = x.State, result = x.Result, at = x.At }).ToList(),
                trace = r.Trace.Select(x => new { at = x.At, kind = x.Kind, station = x.Station, detail = x.Detail }).ToList() };
            string Get(string n)
            {
                try { using var doc = JsonDocument.Parse(body ?? "");
                    return doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                } catch { return ""; }
            }
            bool GetBool(string n, bool fallback)
            {
                try { using var doc = JsonDocument.Parse(body ?? "");
                    return doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind is JsonValueKind.True or JsonValueKind.False
                        ? v.GetBoolean() : fallback;
                } catch { return fallback; }
            }
            (string, string, string) RunReply(DurableRun? run, string? error, string kind,
                bool? created = null, bool? alreadyDone = null)
            {
                if (run is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                if (kind.Length > 0)
                {
                    var target = kind == "DUYET" || kind == "TU-CHOI" ? run.Station : "Quan";
                    var (msg, added) = store.Add(identityStation, target,
                        $"{kind} [{run.RunId}] {run.Station}: {run.Title} → {run.StateLabel}",
                        "workflow-ben", "tailscale", $"run-{run.RunId}-{kind}-{run.UpdatedAt}");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    try { onRun?.Invoke(run, kind); } catch { }
                }
                return ("200 OK", "application/json", Json(new { ok = true,
                    run = RunJson(run), created, alreadyDone }));
            }
            if (method == "GET" && path == "/runs")
            {
                var list = runs.VisibleFor(identityStation);
                return ("200 OK", "application/json", Json(new { ok = true,
                    runs = list.Select(RunJson).ToList(),
                    summary = DurableRunStore.Summary(list),
                    silenceAlerts = runs.SilenceAlerts()
                        .Where(a => identityStation == "Quan" || a.Station == identityStation)
                        .Select(a => new { runId = a.RunId, station = a.Station, title = a.Title,
                            silentMinutes = a.SilentMinutes, level = a.Level, state = a.State }).ToList() }));
            }
            if (method == "POST" && path == "/runs")
            {
                var station = Get("station");
                if (identityStation != "Quan") station = identityStation;
                else if (Stations.Canonical(station) is { } canon) station = canon;
                var (run, created, error) = runs.Create(
                    Get("idempotencyKey"), Get("title"), station, identityStation);
                return RunReply(run, error, created ? "TAO-LUOT" : "", created);
            }
            if (method == "POST" && path == "/runs/claim")
            {
                var (run, error) = runs.Claim(Get("runId"), identityStation);
                return RunReply(run, error, "CLAIM");
            }
            if (method == "POST" && path == "/runs/checkpoint")
            {
                var (run, already, error) = runs.Checkpoint(Get("runId"), identityStation,
                    Get("step"), Get("result"), Get("checkpoint"));
                return RunReply(run, error, already ? "" : "CHECKPOINT", alreadyDone: already);
            }
            if (method == "POST" && path == "/runs/approval")
            {
                var (run, error) = runs.RequestApproval(Get("runId"), identityStation,
                    Get("title"), Get("detail"));
                return RunReply(run, error, "XIN-DUYET");
            }
            if (method == "POST" && path == "/runs/decide")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "quyết cổng duyệt chỉ khóa Quan hoặc Cậu bấm trong Hub; trạm không tự duyệt" }));
                var approve = GetBool("approved", false);
                var (run, error) = runs.DecideApproval(Get("runId"), approve, Get("note"), "Quan");
                return RunReply(run, error, approve ? "DUYET" : "TU-CHOI");
            }
            if (method == "POST" && path == "/runs/complete")
            {
                var ok = GetBool("ok", true);
                var (run, error) = runs.Complete(Get("runId"), identityStation, ok, Get("receipt"));
                return RunReply(run, error, ok ? "XONG" : "THAT-BAI");
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }

        if (path.StartsWith("/so-de-xuat") || path.StartsWith("/so-local") || path.StartsWith("/so-da-loc") || path.StartsWith("/so-pkg") || path.StartsWith("/so-giam-sat") || path.StartsWith("/so-canh-bao"))
        {
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "cổng Sổ cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            bool gatekeeper = identityStation is "Local" or "Quan";
            string Get(string bodyText, string n)
            {
                try { using var doc = JsonDocument.Parse(bodyText ?? "");
                    return doc.RootElement.TryGetProperty(n, out var v)
                        && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                } catch { return ""; }
            }
            if (path.StartsWith("/so-pkg"))
            {
                // Gói dữ liệu Sổ đầy đủ cho giao diện Live trong Hub:
                // chỉ khóa Local/Quan đọc/nạp, trạm thường không tải.
                if (soPkg is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho gói Sổ chưa nối tại Hub" }));
                if (!gatekeeper)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "gói dữ liệu Sổ chỉ khóa Local/Quan" }));
                object PkgStatusJson(SoPkgStatus st) => new { exists = st.Exists,
                    bytes = st.Bytes, sha256 = st.Sha256, modifiedAt = st.ModifiedAt,
                    version = st.Version, metaFp = st.MetaFp,
                    metaUpdated = st.MetaUpdated, error = st.Error,
                    path = "data/so/so-pkg.json" };
                if (method == "GET" && path == "/so-pkg/status")
                    return ("200 OK", "application/json", Json(new { ok = true,
                        soPkg = PkgStatusJson(soPkg.Status()) }));
                if (method == "POST" && path == "/so-pkg")
                {
                    // Đồng bộ tự động sau sửa Sổ gốc: gói không đổi
                    // (cùng SHA-256 với kho) thì bỏ qua, không sao lưu/
                    // đăng tin lặp.
                    var curPkg = soPkg.Status();
                    var bodySha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        System.Text.Encoding.UTF8.GetBytes(body ?? ""))).ToLowerInvariant();
                    if (curPkg.Exists && curPkg.Error.Length == 0 && curPkg.Sha256 == bodySha)
                        return ("200 OK", "application/json", Json(new { ok = true,
                            unchanged = true, soPkg = PkgStatusJson(curPkg) }));
                    var (st, backup, error) = soPkg.Save(body ?? "");
                    if (st is null)
                        return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                    var (msg, added) = store.Add(identityStation, "Quan",
                        $"SO-PKG đã nạp gói dữ liệu Sổ v{st.Version} mốc {st.MetaUpdated}, {st.Bytes} byte SHA-256 {st.Sha256}" +
                        (backup is null ? "." : $"; bản cũ sao lưu data/so/sao-luu-pkg/{backup}.") +
                        " Giao diện Sổ Live trong Hub đọc gói này; không sửa Sổ gốc.",
                        "so-pkg", "tailscale");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    return ("200 OK", "application/json", Json(new { ok = true,
                        soPkg = PkgStatusJson(st), backup }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            if (path.StartsWith("/so-giam-sat") || path.StartsWith("/so-canh-bao"))
            {
                // AI Local giám sát Sổ: báo cáo việc ngày cơ học từ dữ
                // liệu kèm update; Local đăng báo cáo vào sảnh cho Quan.
                if (soPkg is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho Sổ chưa nối tại Hub" }));
                if (!gatekeeper)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "giám sát Sổ chỉ khóa Local/Quan" }));
                var report = SoSupervisor.DailyReport(soPkg, DateOnly.FromDateTime(DateTime.Today));
                object ReportJson() => new { date = report.Date, metaFp = report.MetaFp,
                    metaUpdated = report.MetaUpdated, openTasks = report.OpenTasks,
                    overdueTasks = report.OverdueTasks, activePlan = report.ActivePlan,
                    pendingSuadoi = report.PendingSuadoi, warnings = report.Warnings,
                    lines = report.Lines, text = report.Text };
                if (method == "GET" && path == "/so-giam-sat")
                    return ("200 OK", "application/json", Json(new { ok = true, report = ReportJson() }));
                if (method == "POST" && path == "/so-giam-sat/bao-cao")
                {
                    if (identityStation != "Local")
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = "báo cáo Sổ ngày do AI Local đăng" }));
                    var (msg, added) = store.Add("Local", "Quan", report.Text, "so-giam-sat", "tailscale",
                        SoSupervisor.ReportKey(report));
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    return ("200 OK", "application/json", Json(new { ok = true, posted = added,
                        notification = SoSupervisor.NotificationText(report), report = ReportJson() }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            if (path.StartsWith("/so-canh-bao"))
            {
                // Trigger cảnh báo Sổ 1.1.59: trạm đọc cảnh báo hạn
                // 90/60/30/7/quá hạn + độ phủ chưa đo bằng khóa riêng.
                // Chỉ đọc; sửa Sổ vẫn qua diff/kiểm duyệt/Cậu chốt.
                if (soFiltered is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho Sổ đã lọc chưa nối tại Hub" }));
                if (method == "GET" && path == "/so-canh-bao")
                {
                    var (data, st) = soFiltered.Load();
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    var (alerts, cov) = SoWorkflowEngine.Scan(data.Records, today);
                    return ("200 OK", "application/json", Json(new { ok = true,
                        anchorPkgSha256 = SoWorkflowEngine.AnchorPkgSha256,
                        anchorRecords = SoWorkflowEngine.AnchorRecords,
                        records = st.Records, updatedAt = st.UpdatedAt,
                        coverage = new { total = cov.Total,
                            expiryMeasured = cov.ExpiryMeasured,
                            expiryUnmeasured = cov.ExpiryUnmeasured,
                            closedSkipped = cov.ClosedSkipped,
                            byTab = cov.ByTab, unmeasuredByTab = cov.UnmeasuredByTab,
                            hasNvBvField = cov.HasNvBvField,
                            hasCchtField = cov.HasCchtField,
                            summary = cov.Summary },
                        chain = SoWorkflowEngine.Chain,
                        alerts = alerts.Select(a => new { band = a.Band,
                            kind = a.Kind, recordId = a.RecordId, name = a.Name,
                            tab = a.Tab, expiry = a.Expiry, days = a.Days,
                            action = a.Action }).ToList() }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            if (path.StartsWith("/so-da-loc"))
            {
                // Sổ đã lọc trong Hub: trạm đọc/tra cứu bằng khóa riêng;
                // chỉ Local/Quan nạp bản cập nhật. Không sửa Sổ gốc —
                // sửa vẫn qua /so-de-xuat + kiểm duyệt.
                if (soFiltered is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho Sổ đã lọc chưa nối tại Hub" }));
                object FilteredStatusJson(SoFilteredStatus st) => new { exists = st.Exists,
                    bytes = st.Bytes, sha256 = st.Sha256, modifiedAt = st.ModifiedAt,
                    records = st.Records, updatedAt = st.UpdatedAt, error = st.Error,
                    path = "data/so/du-lieu-so-da-loc.json" };
                if (method == "GET" && path == "/so-da-loc/status")
                    return ("200 OK", "application/json", Json(new { ok = true,
                        soFiltered = FilteredStatusJson(soFiltered.Status()) }));
                if (method == "GET" && path == "/so-da-loc")
                {
                    var (data, st) = soFiltered.Load();
                    query.TryGetValue("q", out var q); query.TryGetValue("tab", out var tab);
                    var hits = SoFilteredLogic.Search(data.Records, q, tab);
                    var today = DateOnly.FromDateTime(DateTime.Today);
                    var stats = SoFilteredLogic.Stats(data.Records, today);
                    return ("200 OK", "application/json", Json(new { ok = true,
                        source = "so-da-loc", updatedAt = data.UpdatedAt,
                        status = FilteredStatusJson(st),
                        stats = new { total = stats.Total, expired = stats.Expired,
                            expiring30 = stats.Expiring30, byTab = stats.ByTab },
                        tabs = SoFilteredLogic.Tabs(data.Records),
                        records = hits.Select(r => new { id = r.Id, tab = r.Tab,
                            code = r.Code, name = r.Name, branch = r.Branch, pgd = r.Pgd,
                            status = r.Status, expiry = r.Expiry,
                            expiryLabel = r.ExpiryLabel(today), fields = r.Fields }).ToList() }));
                }
                if (method == "POST" && path == "/so-da-loc")
                {
                    if (!gatekeeper)
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = "nạp Sổ đã lọc chỉ khóa Local/Quan; trạm đọc/tra cứu và gửi đề xuất sửa qua /so-de-xuat" }));
                    // Nhận dataset trực tiếp hoặc bọc {content|dataset: {...}|"..."}.
                    var json = body ?? "";
                    try { using var doc = JsonDocument.Parse(json);
                        foreach (var key in new[] { "content", "dataset" })
                            if (doc.RootElement.TryGetProperty(key, out var v))
                            { json = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText(); break; }
                    } catch { }
                    var expectedSha = Get(body, "sha256").Trim().ToLowerInvariant();
                    if (expectedSha.Length > 0)
                    {
                        var actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                            System.Text.Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
                        if (actual != expectedSha)
                            return ("400 Bad Request", "application/json", Json(new { ok = false, error = "SHA-256 Sổ đã lọc không khớp" }));
                    }
                    var (st, backup, error) = soFiltered.Save(json);
                    if (st is null)
                        return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                    var (msg, added) = store.Add(identityStation, "Quan",
                        $"SO-DA-LOC đã nạp {st.Records} bản ghi đã lọc, cập nhật {st.UpdatedAt}, SHA-256 {st.Sha256}" +
                        (backup is null ? "." : $"; bản cũ sao lưu data/so/sao-luu-da-loc/{backup}.") +
                        " Hub/SoWin đọc chung; không sửa Sổ gốc.",
                        "so-da-loc", "tailscale");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    return ("200 OK", "application/json", Json(new { ok = true,
                        soFiltered = FilteredStatusJson(st), backup }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            if (path.StartsWith("/so-local"))
            {
                if (soLocal is null)
                    return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "kho Sổ local chưa nối tại Hub" }));
                if (!gatekeeper)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "kho Sổ local chỉ khóa Local/Quan; trạm gửi đề xuất sửa qua /so-de-xuat" }));
                object StatusJson(SoLocalStatus st) => new { exists = st.Exists, bytes = st.Bytes,
                    sha256 = st.Sha256, modifiedAt = st.ModifiedAt, path = "data/so/so-goc.xlsx" };
                if (method == "GET" && path == "/so-local/status")
                    return ("200 OK", "application/json", Json(new { ok = true, soLocal = StatusJson(soLocal.Status()) }));
                if (method == "POST" && path == "/so-local/file")
                {
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(Get(body, "contentBase64")); }
                    catch { return ("400 Bad Request", "application/json", Json(new { ok = false, error = "contentBase64 không hợp lệ" })); }
                    var expectedSha = Get(body, "sha256").Trim().ToLowerInvariant();
                    if (expectedSha.Length > 0)
                    {
                        var actual = Convert.ToHexString(
                            System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
                        if (actual != expectedSha)
                            return ("400 Bad Request", "application/json", Json(new { ok = false, error = "SHA-256 file Sổ local không khớp" }));
                    }
                    var (st, backup, error) = soLocal.Save(bytes);
                    if (st is null)
                        return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                    var (msg, added) = store.Add(identityStation, "Quan",
                        $"SO-LOCAL đã nạp so-goc.xlsx {st.Bytes} byte SHA-256 {st.Sha256}" +
                        (backup is null ? "." : $"; bản cũ sao lưu data/so/sao-luu/{backup}."),
                        "so-local", "tailscale");
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    return ("200 OK", "application/json", Json(new { ok = true, soLocal = StatusJson(st), backup }));
                }
                return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
            }
            if (soProposals is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "cổng kiểm duyệt Sổ chưa nối tại Hub" }));
            object ProposalJson(SoProposalItem a) => new { id = a.Id, station = a.Station,
                tab = a.Tab, range = a.Range, oldValue = a.OldValue, newValue = a.NewValue,
                source = a.Source, reason = a.Reason, state = a.State,
                createdAt = a.CreatedAt, decidedAt = a.DecidedAt,
                decidedBy = a.DecidedBy, note = a.Note };
            if (method == "GET" && path == "/so-de-xuat")
            {
                var list = soProposals.VisibleFor(identityStation).Select(ProposalJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true, proposals = list,
                    pending = soProposals.VisibleFor(identityStation).Count(a => a.State == "pending") }));
            }
            if (method == "POST" && path == "/so-de-xuat")
            {
                var (item, error) = soProposals.Create(identityStation,
                    Get(body, "tab"), Get(body, "range"), Get(body, "oldValue"),
                    Get(body, "newValue"), Get(body, "source"), Get(body, "reason"));
                if (item is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add(identityStation, "Local",
                    $"SO-DE-XUAT [{item.Id}] tab {item.Tab} ô {item.Range}: {item.OldValue} → {item.NewValue}" +
                    (item.Source.Length > 0 ? ". Nguồn: " + item.Source : "") +
                    (item.Reason.Length > 0 ? ". Lý do: " + item.Reason : "") +
                    ". Quản gia đề xuất hướng xử lý, Cậu duyệt mới sửa Sổ gốc; Hub không ghi thẳng Google Sổ.",
                    "so-de-xuat", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                try { onSoProposal?.Invoke(item, "SO-DE-XUAT"); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, proposal = ProposalJson(item) }));
            }
            if (method == "POST" && path == "/so-de-xuat/decide")
            {
                if (!gatekeeper)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "kiểm duyệt Sổ chỉ khóa Local hoặc Quan; trạm không tự duyệt" }));
                var decision = Get(body, "decision");
                bool? approved = null;
                try { using var doc = JsonDocument.Parse(body ?? "");
                    if (doc.RootElement.TryGetProperty("approved", out var av)
                        && av.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        approved = av.GetBoolean();
                } catch { }
                var flat = decision.Trim().ToLowerInvariant();
                bool? verdict = approved ?? (flat is "approve" or "approved" or "duyet" or "đã duyệt" ? true
                    : flat is "reject" or "rejected" or "tu-choi" or "từ chối" ? false : null);
                if (verdict is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error = "decision phải là approve/reject" }));
                var (item, error) = soProposals.Decide(Get(body, "id"), verdict.Value,
                    Get(body, "note"), identityStation);
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add(identityStation, item.Station,
                    $"SO-KIEM-DUYET [{item.Id}] {item.StateLabel}: tab {item.Tab} ô {item.Range}: {item.OldValue} → {item.NewValue}" +
                    (item.Note.Length > 0 ? ". Ghi chú: " + item.Note : "") +
                    (item.State == "approved"
                        ? ". Quản gia sửa Google Sổ gốc kèm sao lưu/mã băm/nhật ký, AI Local đồng bộ kho Hub rồi biên nhận."
                        : ". Không ghi Sổ."),
                    "so-de-xuat", "tailscale");
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                try { onSoProposal?.Invoke(item, item.StateLabel); } catch { }
                return ("200 OK", "application/json", Json(new { ok = true, proposal = ProposalJson(item) }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }
        if (path.StartsWith("/bridge"))
        {
            // Cầu Muse Network qua Quản gia (Cậu phán A 14:36 24/12/2026):
            // chỉ khóa riêng Quan đọc hàng chờ/ghi đã gửi/ghi biên nhận;
            // trạm khác không chạm hàng cầu, không giả biên nhận.
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (bridge is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "cầu Muse Network chưa nối tại Hub" }));
            if (identityStation != "Quan")
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "cầu Muse Network chỉ khóa riêng Quan" }));
            stations!.Touch("Quan");
            object BridgeJson(BridgeCommand c) => new { id = c.Id, seq = c.Seq,
                station = c.Station, text = c.Text, state = c.State,
                stateLabel = c.StateLabel, createdAt = c.CreatedAt,
                sentAt = c.SentAt, receipt = c.Receipt, receiptAt = c.ReceiptAt };
            string BG(string n) { try { using var d = JsonDocument.Parse(body ?? "");
                return d.RootElement.TryGetProperty(n, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; } catch { return ""; } }
            if (method == "GET" && path == "/bridge/pending")
            {
                var list = bridge.Pending().Select(BridgeJson).ToList();
                return ("200 OK", "application/json", Json(new { ok = true,
                    pending = list.Count, commands = list }));
            }
            if (method == "POST" && path == "/bridge/sent")
            {
                var (item, error) = bridge.MarkSent(BG("id"));
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                var (msg, added) = store.Add("Quan", item.Station,
                    $"CAU-MUSE-NETWORK [{item.Id}] seq {item.Seq}: Quan đã gửi lệnh qua Muse Network chính chủ tới {item.Station}, chờ biên nhận trạm.",
                    "cau-muse-network", "muse-network", "bridge-sent-" + item.Id);
                if (added) { try { onMessage?.Invoke(msg); } catch { } }
                return ("200 OK", "application/json", Json(new { ok = true, command = BridgeJson(item) }));
            }
            if (method == "POST" && path == "/bridge/receipt")
            {
                var st = Stations.Canonical(BG("station")) ?? "";
                var (item, addedReceipt, error) = bridge.MarkReceipt(BG("id"), st, BG("text"));
                if (item is null)
                    return ("409 Conflict", "application/json", Json(new { ok = false, error }));
                if (addedReceipt)
                {
                    var (msg, added) = store.Add(item.Station, "Quan",
                        $"BIEN-NHAN CAU-MUSE-NETWORK [{item.Id}] seq {item.Seq}: {item.Receipt}",
                        "muse-network", "muse-network", "bridge-receipt-" + item.Id);
                    if (added) { try { onMessage?.Invoke(msg); } catch { } }
                    Emit($"bridge-receipt-{item.Id}", "bridge.receipt",
                        item.Station, "Quan",
                        $"[{item.Id}] seq {item.Seq} biên nhận Muse Network",
                        item.Receipt, item.Id);
                }
                return ("200 OK", "application/json", Json(new { ok = true,
                    added = addedReceipt, command = BridgeJson(item) }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
        }
        if (path.StartsWith("/events"))
        {
            // Su kien day 1.1.41: khoa rieng tram/Quan; GET long-poll
            // since/wait toi da 25 giay, co su kien tra ngay; POST chi
            // dung nguon, chong trung clientId, khong mao danh.
            if (!Authorized())
                return ("401 Unauthorized", "application/json", Json(new { ok = false, error = "thiếu/sai X-Hub-Token" }));
            if (events is null)
                return ("503 Service Unavailable", "application/json", Json(new { ok = false, error = "hàng sự kiện chưa nối tại Hub" }));
            if (identityStation is null)
                return ("403 Forbidden", "application/json", Json(new { ok = false, error = "sự kiện cần khóa riêng của trạm" }));
            stations!.Touch(identityStation);
            string EG(string n) { try { using var d = JsonDocument.Parse(body ?? "");
                return d.RootElement.TryGetProperty(n, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : ""; } catch { return ""; } }
            if (method == "GET" && path == "/events")
            {
                var since = query.TryGetValue("since", out var sv)
                    && long.TryParse(sv, out var sn) ? Math.Max(0, sn) : 0;
                var wait = query.TryGetValue("wait", out var wv)
                    && int.TryParse(wv, out var wn) ? Math.Clamp(wn, 0, 25) : 0;
                var scope = identityStation == "Quan" ? null : identityStation;
                var list = events.WaitSince(since, wait, scope);
                return ("200 OK", "application/json", Json(new { ok = true,
                    cursor = list.Count > 0 ? list[^1].Seq : since,
                    latestEventSeq = events.LatestSeq,
                    pendingEvents = events.PendingCount,
                    events = list.Select(EventJson).ToList() }));
            }
            if (method == "POST" && path == "/events")
            {
                var type = EG("type");
                var subject = Stations.Canonical(EG("station")) ?? identityStation;
                var postError = EventStore.PostError(identityStation, type, subject);
                if (postError is not null)
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = postError }));
                var (item, added, error) = events.Emit(EG("clientId"), type,
                    subject, identityStation, EG("title"), EG("detail"), EG("refId"));
                if (item is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error }));
                return ("200 OK", "application/json", Json(new { ok = true,
                    added, @event = EventJson(item),
                    latestEventSeq = events.LatestSeq }));
            }
            return ("404 Not Found", "application/json", Json(new { ok = false, error = "không có đường này" }));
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
                // Quan là cầu Muse Network: đọc tất cả để chuyển lệnh @trạm.
                // Khóa trạm khác chỉ đọc hộp tin của chính trạm (+ @tatca).
                if (identityStation == "Quan") station = null;
                else
                {
                    if (station is not null && Stations.Canonical(station) != identityStation)
                        return ("403 Forbidden", "application/json", Json(new { ok = false, error = "khóa trạm chỉ đọc tin của chính trạm" }));
                    station = identityStation;
                }
            }
            var messages = store.Since(since, station).Select(ToJson).ToList();
            return ("200 OK", "application/json", Json(new { ok = true, latestSeq = store.LatestSeq, messages }));
        }
        if (method == "POST" && path == "/messages")
        {
            // Relay Muse Network: chỉ khóa riêng Quan được chuyển biên nhận
            // trạm vào sảnh, kèm station đích danh + source=muse-network.
            string relaySource = "", relayStation = "";
            try { using var d0 = JsonDocument.Parse(body ?? "");
                if (d0.RootElement.TryGetProperty("source", out var sv)) relaySource = sv.GetString() ?? "";
                if (d0.RootElement.TryGetProperty("station", out var tv)) relayStation = tv.GetString() ?? "";
            } catch { }
            if (relaySource == "muse-network")
            {
                if (identityStation != "Quan")
                    return ("403 Forbidden", "application/json", Json(new { ok = false, error = "relay Muse Network chỉ khóa riêng Quan" }));
                var st = Stations.Canonical(relayStation);
                if (st is null || !MuseNetwork.Connected.ContainsKey(st))
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error = "station không phải trạm Muse Network đã nối" }));
                var (s2, t2, x2, c2, e2) = TailscaleHall.ParsePost(body, st);
                if (e2 is not null || s2 is null || t2 is null)
                    return ("400 Bad Request", "application/json", Json(new { ok = false, error = e2 }));
                stations!.Touch("Quan");
                var (rm, rAdded) = store.Add(st, t2, x2, "muse-network", "muse-network", c2);
                if (rAdded) { try { onMessage?.Invoke(rm); } catch { } }
                return ("200 OK", "application/json", Json(new { ok = true, added = rAdded, message = ToJson(rm) }));
            }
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

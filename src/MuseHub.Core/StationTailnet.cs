// Module lõi tái dùng từ bản cũ (StationTailnet.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
namespace MuseHub.Core;

/// <summary>V43 các trạm vào kênh Tailnet qua Hub: mỗi trạm danh tính kênh
/// riêng (khóa riêng từng trạm lưu data/tailscale-stations/&lt;tram&gt;.token,
/// không hiện giao diện/chat), gửi/đọc kênh chung Tailscale cổng 8765 bằng
/// khóa của chính trạm — sender bị ép theo danh tính khóa, trạm này không
/// giả danh trạm khác. Trạm nói nhau @tram/@tatca qua cùng kênh; Hub ghi
/// hiện diện (lần cuối chạm kênh) từng trạm. Khóa chung cũ giữ cho
/// Cậu/điện thoại. Trạm Muse đám mây không tự nằm trong tailnet vật lý:
/// danh tính kênh của trạm nằm tại Hub, tin @tram được Hub chuyển vào
/// muse.ai trạm đích và trả lời trạm đồng bộ ngược ra kênh.</summary>
public sealed record StationChannelIdentity(string Station, string Handle, string Token);

public sealed class StationTailnetRegistry
{
    private readonly object _lock = new();
    private readonly Dictionary<string, StationChannelIdentity> _byStation = new();
    private readonly Dictionary<string, DateTime> _lastSeen = new();

    public IReadOnlyList<StationChannelIdentity> Identities
    { get { lock (_lock) return _byStation.Values.OrderBy(i => i.Station).ToList(); } }

    /// <summary>Nạp/sinh khóa riêng từng trạm hiện hữu (gồm trạm tự thêm).</summary>
    public static StationTailnetRegistry LoadOrCreate(string dataDir, IEnumerable<string>? stations = null)
    {
        var reg = new StationTailnetRegistry();
        var dir = Path.Combine(dataDir, "tailscale-stations");
        foreach (var name in stations ?? Stations.All.Select(s => s.Name))
        {
            var canon = Stations.Canonical(name) ?? name;
            var token = TailscaleHall.LoadOrCreateToken(
                Path.Combine(dir, Stations.PathSegment(canon) + ".token"));
            reg._byStation[canon] = new StationChannelIdentity(canon, Handle(canon), token);
        }
        return reg;
    }

    /// <summary>Đăng ký tay (test/khóa cấp sẵn): khóa trùng trạm khác bị từ chối.</summary>
    public bool Register(string station, string token)
    {
        var canon = Stations.Canonical(station);
        if (canon is null || token is null || token.Trim().Length < 16) return false;
        lock (_lock)
        {
            if (_byStation.Values.Any(i => i.Token == token.Trim() && i.Station != canon)) return false;
            _byStation[canon] = new StationChannelIdentity(canon, Handle(canon), token.Trim());
            return true;
        }
    }

    public static string Handle(string station)
        => "@" + Stations.StripDiacritics(station).Replace(" ", "").Replace("/", "-").ToLowerInvariant();

    /// <summary>Khóa -> trạm chủ khóa; sai/rỗng = null.</summary>
    public string? StationForToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        lock (_lock)
            return _byStation.Values.FirstOrDefault(i => i.Token == token.Trim())?.Station;
    }

    public StationChannelIdentity? ForStation(string? station)
    {
        var canon = Stations.Canonical(station ?? "");
        if (canon is null) return null;
        lock (_lock) return _byStation.GetValueOrDefault(canon);
    }

    public bool AllTokensDistinct
    {
        get { lock (_lock) return _byStation.Values.Select(i => i.Token).Distinct().Count() == _byStation.Count; }
    }

    /// <summary>Ghi hiện diện khi trạm gửi/đọc/heartbeat kênh.</summary>
    public void Touch(string station, DateTime? now = null)
    {
        var canon = Stations.Canonical(station);
        if (canon is null) return;
        lock (_lock) _lastSeen[canon] = now ?? DateTime.Now;
    }

    public DateTime? LastSeen(string station)
    {
        var canon = Stations.Canonical(station);
        if (canon is null) return null;
        lock (_lock) return _lastSeen.TryGetValue(canon, out var t) ? t : null;
    }

    /// <summary>Đang trong kênh = chạm kênh trong 2 phút gần nhất.</summary>
    public bool IsOnline(string station, DateTime? now = null)
        => LastSeen(station) is { } t && (now ?? DateTime.Now) - t <= TimeSpan.FromMinutes(2);

    public IReadOnlyList<(string Station, string Handle, bool Online, DateTime? LastSeen)>
        Presence(DateTime? now = null)
        => Identities.Select(i => (i.Station, i.Handle, IsOnline(i.Station, now), LastSeen(i.Station))).ToList();

    /// <summary>Dòng trạng thái hiện panel: trạm nào đã vào kênh Tailnet.</summary>
    public string DescribePresence(DateTime? now = null)
    {
        var p = Presence(now);
        var online = p.Where(x => x.Online).Select(x => x.Station).ToList();
        var seen = p.Where(x => !x.Online && x.LastSeen is not null).Select(x => x.Station).ToList();
        var never = p.Where(x => x.LastSeen is null).Select(x => x.Station).ToList();
        return $"Trạm trong kênh Tailnet ({p.Count} danh tính riêng): " +
               $"đang chạm kênh [{string.Join(", ", online)}]; đã chạm [{string.Join(", ", seen)}]; " +
               $"chưa chạm [{string.Join(", ", never)}]. Gọi nhau bằng @tram/@tatca tại kênh chung cổng {TailscaleHall.Port}.";
    }

    /// <summary>Thẻ danh tính 1 trạm để chép cấp cho trạm đó (chỉ trạm đó).</summary>
    public string? ClipboardForStation(string station, string ip, int port = TailscaleHall.Port)
    {
        var id = ForStation(station);
        if (id is null) return null;
        var url = TailscaleHall.Url(ip, port);
        return $"Danh tính kênh Tailnet của trạm {id.Station} ({id.Handle}) qua Muse Hub\n" +
               $"Địa chỉ kênh chung: {url}\nKhóa riêng trạm (X-Hub-Token): {id.Token}\n" +
               $"Điểm danh/heartbeat: POST {url}presence (header X-Hub-Token: khóa riêng)\n" +
               $"Gửi @tram khác: POST {url}messages {{\"target\":\"@milo\",\"text\":\"alo\"}} (sender tự là {id.Station} theo khóa)\n" +
               $"Đọc tin của mình + @tatca: GET {url}messages?since=0&station={id.Station}\n" +
               $"Danh sách trạm trong kênh: GET {url}stations\n" +
               $"Thư viện 2 chiều (khóa riêng trạm): GET {url}library · GET {url}library/search?q=tu-khoa · " +
               $"GET {url}library/file?group=Vault&path=wiki/trang.md · " +
               $"POST {url}library/file {{\"group\":\"Vault\",\"path\":\"wiki/trang.md\",\"content\":\"...\"}} " +
               $"(ghi kèm SHA-256 + biên nhận sảnh; không xoá qua API)";
    }
}

/// <summary>Ghép trạm qua Tailnet không chép khóa qua chat: trạm gửi yêu cầu
/// kèm nonce bí mật của chính trạm, Cậu bấm Duyệt trong Hub, trạm hỏi lại
/// bằng nonce mới nhận khóa riêng đúng 1 lần. Yêu cầu hết hạn 10 phút.</summary>
public sealed class PairingGate
{
    private readonly object _lock = new();
    private readonly Dictionary<string, (string Station, DateTime Expires, bool Approved)> _pending = new();
    public string? PendingStation { get { lock (_lock) { Prune(); return _pending.Values.FirstOrDefault().Station; } } }
    private void Prune()
    {
        foreach (var k in _pending.Where(x => x.Value.Expires < DateTime.Now).Select(x => x.Key).ToList())
            _pending.Remove(k);
    }
    public bool Request(string? station, string? nonce)
    {
        var canon = Stations.Canonical(station ?? "");
        if (canon is null || string.IsNullOrWhiteSpace(nonce) || nonce.Trim().Length < 24) return false;
        lock (_lock) { Prune(); _pending[nonce.Trim()] = (canon, DateTime.Now.AddMinutes(10), false); }
        return true;
    }
    public string? ApprovePending()
    {
        lock (_lock)
        {
            Prune();
            var first = _pending.FirstOrDefault(x => !x.Value.Approved);
            if (first.Key is null) return null;
            _pending[first.Key] = (first.Value.Station, first.Value.Expires, true);
            return first.Value.Station;
        }
    }
    public (string Station, bool Approved)? Claim(string? nonce)
    {
        if (string.IsNullOrWhiteSpace(nonce)) return null;
        lock (_lock)
        {
            Prune();
            if (!_pending.TryGetValue(nonce.Trim(), out var v)) return null;
            if (v.Approved) _pending.Remove(nonce.Trim()); // nhận khóa 1 lần
            return (v.Station, v.Approved);
        }
    }
}

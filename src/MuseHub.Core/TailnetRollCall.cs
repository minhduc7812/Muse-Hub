namespace MuseHub.Core;

/// <summary>V45 nối trạm vào Tailnet ngay: khi kênh chung 8765 mở, Hub tự
/// điểm danh danh tính từng trạm vào kênh (Touch hiện diện từng trạm),
/// gửi "@tatca alo, trạm điểm danh" thẳng muse.ai từng trạm (+ Local qua
/// Hermes), trả lời trạm đọc về hiện kênh chung và ghi trạm đó chạm kênh
/// thật. Báo rõ trạm chạm kênh x/y + trạm chưa chạm, không im lặng.
/// Trạm Muse đám mây không nằm trong tailnet vật lý: danh tính kênh của
/// trạm nằm tại Hub, Hub là cầu 2 chiều muse.ai &lt;-&gt; kênh 8765.</summary>
public static class TailnetRollCall
{
    /// <summary>Tin điểm danh gửi @tatca (đầu tin là @tatca để sảnh hiểu đích).</summary>
    public const string Message =
        "@tatca alo, trạm điểm danh — trả lời đúng 1 dòng: <Tên trạm> điểm danh qua kênh chung Tailnet Hub.";

    /// <summary>Mọi trạm hiện hữu (gồm trạm tự thêm) nhận điểm danh.</summary>
    public static IReadOnlyList<string> Targets() => MuseHall.RollCallTargets();

    /// <summary>Hub điểm danh từng trạm vào kênh 8765: ghi hiện diện cho
    /// danh tính riêng của từng trạm. Trả danh sách trạm đã điểm danh.</summary>
    public static IReadOnlyList<string> TouchAll(StationTailnetRegistry registry, DateTime? now = null)
    {
        var touched = new List<string>();
        foreach (var id in registry.Identities)
        {
            registry.Touch(id.Station, now);
            touched.Add(id.Station);
        }
        return touched;
    }

    /// <summary>Trạm trả lời qua muse.ai/Hermes = chạm kênh thật.</summary>
    public static void TouchReply(StationTailnetRegistry? registry, string station, DateTime? now = null)
        => registry?.Touch(station, now);

    /// <summary>Dòng báo trạm chạm kênh: x/y + tên trạm chạm/chưa chạm.</summary>
    public static string DescribeTouched(StationTailnetRegistry registry, DateTime? now = null)
    {
        var p = registry.Presence(now);
        var touched = p.Where(x => x.Online).Select(x => x.Station).ToList();
        var notYet = p.Where(x => !x.Online).Select(x => x.Station).ToList();
        var line = $"Trạm chạm kênh Tailnet {touched.Count}/{p.Count} tại cổng {TailscaleHall.Port}: " +
                   $"[{string.Join(", ", touched)}]";
        if (notYet.Count > 0) line += $"; chưa chạm: {string.Join(", ", notYet)}";
        return line + ".";
    }

    /// <summary>Tin Hub ghi vào kênh chung/sảnh khi bắt đầu điểm danh.</summary>
    public static string StartText(string? bindIp, int port = TailscaleHall.Port)
        => $"Nối trạm vào Tailnet ngay: Hub điểm danh từng trạm vào kênh chung " +
           $"{(TailscaleHall.IsTailscaleIp(bindIp) ? TailscaleHall.Url(bindIp!, port) : $"cổng {port} tại máy")} " +
           $"và gửi {Message}";
}

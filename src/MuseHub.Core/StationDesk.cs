// 1.1.44 chưng cất Muse Desk/Hoạt Asahi (Cậu phán A 08:20
// 25/12/2026): bảng hồ sơ trạm, bấm trạm mở khung chat ngay trong
// Hub; điện thoại xem/điều khiển qua Hub (/phone), lõi Windows giữ
// phiên/khóa tại máy văn phòng, điện thoại không nhận mật
// khẩu/cookie trạm. Đường gửi giữ nguyên: cầu Muse Network qua
// Quan cho trạm đã nối, sảnh Hub/bộ canh cho trạm còn lại, CDP
// ShardBrowser chỉ dự phòng khi Cậu bấm. Không pool cookie, không
// mở web ngoài.
namespace MuseHub.Core;

/// <summary>Một thẻ hồ sơ trạm trên bảng Desk: chỉ nhãn hiển thị,
/// không chứa mật khẩu/cookie/token của trạm.</summary>
public sealed record DeskCard(string Station, string Mail, string Profile,
    string Session, string ProxyLabel, string NetworkLabel, string ChatRoute)
{
    public string Title => Station;
    public string Detail => $"{Mail}\nHồ sơ: {Profile} · Phiên: {Session}\n" +
        $"{NetworkLabel} · {ChatRoute}\nProxy: {ProxyLabel}";
    public string OpenHint => "Bấm mở khung chat trong Hub";
}

public static class StationDesk
{
    public const string CoreKeepsSessionNote =
        "Lõi Windows giữ phiên/khóa tại máy văn phòng; điện thoại " +
        "xem/điều khiển qua Hub, không nhận mật khẩu/cookie trạm.";

    /// <summary>Đường chat của trạm: cầu Muse Network qua Quan nếu
    /// trạm đã nối, còn lại sảnh Hub/bộ canh; không đường web ngoài.</summary>
    public static string ChatRouteFor(string? station)
    {
        var canon = Stations.Canonical(station ?? "");
        if (canon is null) return "";
        return MuseNetworkBridgeStore.IsBridgeStation(canon)
            ? "Cầu Muse Network qua Quan"
            : "Sảnh Hub/bộ canh tại máy";
    }

    /// <summary>Bấm thẻ Desk: đích khung chat trong Hub, tên trạm lạ
    /// trả rỗng để vỏ không mở nhầm cửa sổ.</summary>
    public static string OpenTarget(string? station) =>
        Stations.Canonical(station ?? "") ?? "";

    /// <summary>Bảng Desk từ hàng trạm thật của vỏ (phiên/proxy đã
    /// kiểm tại máy), giữ thứ tự trạm nhà, bỏ hàng trùng tên.</summary>
    public static IReadOnlyList<DeskCard> Build(IEnumerable<StationRow> rows)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cards = new List<DeskCard>();
        foreach (var r in rows ?? Enumerable.Empty<StationRow>())
        {
            var canon = Stations.Canonical(r.Station);
            if (canon is null || !seen.Add(canon)) continue;
            cards.Add(new DeskCard(canon, r.Mail, r.Profile, r.Session,
                r.ProxyLabel, r.Network, ChatRouteFor(canon)));
        }
        return cards;
    }

    /// <summary>Thẻ Desk cho điện thoại (/phone/status): chỉ nhãn
    /// trạm/hồ sơ/đường chat, không mail, không mật khẩu/cookie.</summary>
    public static IReadOnlyList<DeskCard> PhoneCards() =>
        Stations.All.Select(s => new DeskCard(s.Name, "",
            ShardBrowserRules.ProfileName(s.Name), "giữ tại lõi Windows",
            "mặc định tắt", MuseNetwork.StatusOf(s.Name),
            ChatRouteFor(s.Name))).ToList();

    /// <summary>Tóm tắt Desk an toàn cho điện thoại: nhãn trạng thái
    /// + ghi rõ phiên/khóa ở lõi Windows, không giá trị bí mật.</summary>
    public static string PhoneSummary(IEnumerable<DeskCard> cards)
    {
        var list = (cards ?? Enumerable.Empty<DeskCard>()).ToList();
        var lines = list.Select(c =>
            $"{c.Station} · {c.NetworkLabel} · {c.ChatRoute}");
        return string.Join("\n", lines.Append(CoreKeepsSessionNote));
    }

    /// <summary>Rỗng = bảng Desk phủ đúng các trạm, không trùng,
    /// mọi thẻ có hồ sơ + đường chat trong Hub.</summary>
    public static List<string> Validate(IEnumerable<DeskCard> cards)
    {
        var list = (cards ?? Enumerable.Empty<DeskCard>()).ToList();
        var errs = new List<string>();
        foreach (var dup in list.GroupBy(c => c.Station)
                     .Where(g => g.Count() > 1))
            errs.Add("thẻ Desk trùng trạm: " + dup.Key);
        foreach (var c in list)
        {
            if (OpenTarget(c.Station).Length == 0)
                errs.Add("thẻ Desk trạm lạ: " + c.Station);
            if (string.IsNullOrWhiteSpace(c.Profile))
                errs.Add("thẻ Desk thiếu hồ sơ: " + c.Station);
            if (c.ChatRoute.Length == 0)
                errs.Add("thẻ Desk thiếu đường chat: " + c.Station);
        }
        return errs;
    }
}

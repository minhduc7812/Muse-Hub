// 1.1.45 chưng cất ý muse2api (Cậu phán A 08:48 25/12/2026):
// cửa sổ chat riêng từng trạm ngay trong Hub, realtime qua hàng
// sự kiện đẩy/long-poll sẵn có (1.1.41) + tin sảnh định tuyến ngay
// vào cửa sổ trạm. Chỉ lấy ý cửa sổ riêng/badge chưa đọc/realtime;
// không cài muse2api gốc, không pool cookie, không bọc phiên
// muse.ai thành API, không mở web ngoài. Đường gửi giữ nguyên:
// cầu Muse Network qua Quan, sảnh Hub/bộ canh, CDP chỉ dự phòng.
namespace MuseHub.Core;

/// <summary>Một cửa sổ chat riêng của một trạm trong Hub: chỉ nhãn
/// trạm/đường chat/số chưa đọc, không mật khẩu/cookie/token.</summary>
public sealed record StationChatWindow(string Station, int Unread,
    long LastEventSeq, string Route)
{
    public string Label => Unread > 0 ? $"{Station} ({Unread})" : Station;
    public string Detail => $"{Route} · chưa đọc {Unread}" +
        (LastEventSeq > 0 ? $" · sự kiện #{LastEventSeq}" : "");
}

public static class StationChatWindows
{
    public const string RealtimeNote =
        "Realtime trong Hub: tin sảnh định tuyến ngay vào cửa sổ " +
        "trạm, sự kiện đẩy /events long-poll tối đa 25 giây; " +
        "không pool cookie, không cài muse2api gốc.";

    /// <summary>Đủ cửa sổ cho mọi trạm chat nhà, đúng thứ tự
    /// ChatStationRoute, badge chưa đọc + seq sự kiện gần nhất.</summary>
    public static IReadOnlyList<StationChatWindow> Build(
        IReadOnlyDictionary<string, int>? unread = null,
        IReadOnlyDictionary<string, long>? lastEventSeq = null) =>
        ChatStationRoute.Stations.Select(st => new StationChatWindow(
            st,
            unread is not null && unread.TryGetValue(st, out var u)
                ? Math.Max(0, u) : 0,
            lastEventSeq is not null &&
                lastEventSeq.TryGetValue(st, out var seq)
                ? Math.Max(0, seq) : 0,
            StationDesk.ChatRouteFor(st))).ToList();

    /// <summary>Tin đến cửa sổ không đang mở thì tăng chưa đọc;
    /// cửa sổ đang mở hoặc tin mình gửi không tăng badge.</summary>
    public static int NextUnread(int unread, bool isActive,
        bool isIncoming) =>
        isIncoming && !isActive ? Math.Max(0, unread) + 1
            : Math.Max(0, unread);

    /// <summary>Sự kiện đẩy có thuộc cửa sổ trạm này không (trạm
    /// chủ sự kiện); sự kiện trạm khác không badge nhầm cửa sổ.</summary>
    public static bool IsEventFor(string station, HubEvent? e) =>
        e is not null && e.Station == station;

    /// <summary>Nhãn cửa sổ cho điện thoại (/phone/status): chỉ
    /// trạm/đường chat, không mail/mật khẩu/cookie.</summary>
    public static IReadOnlyList<StationChatWindow> PhoneWindows() =>
        Build();

    /// <summary>Rỗng = đủ cửa sổ mọi trạm, không trùng, badge
    /// không âm, mọi cửa sổ có đường chat trong Hub.</summary>
    public static List<string> Validate(
        IEnumerable<StationChatWindow> windows)
    {
        var list = (windows ?? Enumerable.Empty<StationChatWindow>())
            .ToList();
        var errs = new List<string>();
        foreach (var st in ChatStationRoute.Stations)
            if (list.Count(w => w.Station == st) != 1)
                errs.Add("cửa sổ chat thiếu/trùng trạm: " + st);
        foreach (var w in list)
        {
            if (!ChatStationRoute.Stations.Contains(w.Station))
                errs.Add("cửa sổ chat trạm lạ: " + w.Station);
            if (w.Unread < 0)
                errs.Add("cửa sổ chat chưa đọc âm: " + w.Station);
            if (w.Route.Length == 0)
                errs.Add("cửa sổ chat thiếu đường chat: " + w.Station);
        }
        return errs;
    }
}

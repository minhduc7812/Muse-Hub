// 1.1.47 mục riêng Trạm · Token · Nhịp tim (Cậu phán A 08:54
// 25/12/2026, kiểu bảng HẠN MỨC TUẦN muse2api): trạng thái radar,
// token tuần còn lại/reset, token bổ sung, nhịp tim presence Tailnet,
// RAM trạm báo kèm phiếu quota, bật/tắt, thao tác mở chat trạm.
// Số thật trạm báo kèm giờ đo; chưa báo ghi chưa đo, không bịa số.
// Không pool cookie, không cài muse2api gốc, giữ chat realtime/Sổ.
namespace MuseHub.Core;

/// <summary>Một dòng bảng Trạm: gom radar + quota 2 bể + presence +
/// bật/tắt. WeeklyRemainingPercent -1 = chưa đo bể tuần.</summary>
public sealed record StationStatusRow(
    string Station, string Mail, string StateLabel,
    int WeeklyRemainingPercent, string WeeklyLabel, string WeeklyDetail,
    string ResetLabel, string ExtraLabel, string HeartbeatLabel,
    string RamLabel, string MeasuredLabel, bool Enabled, string FilterKey)
{
    public int WeeklyBarPercent => WeeklyRemainingPercent < 0
        ? 0 : Math.Min(100, WeeklyRemainingPercent);
    public string EnabledLabel => Enabled ? "● Bật" : "○ Tắt";
    // Dao quota 27/12/2026: vong tron rong dan theo phan con lai,
    // dai mau nha theo phan da dung. -1 = chua do, vong trong + chu.
    public int WeeklyUsedPercent { get; init; } = -1;
    public int ExtraUsedPercent { get; init; } = -1;
    public string QuotaBandKey => WeeklyUsedPercent < 0 ? "chua-kiem"
        : WeeklyUsedPercent >= 95 ? "do" : WeeklyUsedPercent >= 85 ? "cam"
        : WeeklyUsedPercent >= 70 ? "vang" : "xanh";
    public string ExtraBandKey => ExtraUsedPercent < 0 ? "chua-kiem"
        : ExtraUsedPercent >= 95 ? "do" : ExtraUsedPercent >= 85 ? "cam"
        : ExtraUsedPercent >= 70 ? "vang" : "xanh";
    // Chu vi vong r=15, net 5: dash don vi = chu vi/net = 18.85.
    public string WeeklyRingDash => RingDash(WeeklyUsedPercent);
    public string ExtraRingDash => RingDash(ExtraUsedPercent);
    private static string RingDash(int usedPercent)
    {
        var remain = usedPercent < 0 ? 0 : 100 - Math.Min(100, usedPercent);
        var arc = remain * 18.85 / 100.0;
        return FormattableString.Invariant($"{arc:0.00} {18.85 - arc:0.00}");
    }
    public string QuotaIslandLabel => WeeklyUsedPercent < 0
        ? "Đảo quota: chưa kiểm · " + MeasuredLabel
        : $"Đảo quota: tuần đã dùng {WeeklyUsedPercent}%"
          + (ExtraUsedPercent >= 0 ? $" · bổ sung {ExtraUsedPercent}%" : " · bổ sung chưa đo")
          + " · " + MeasuredLabel;
    public string FilterLabel => FilterKey switch
    {
        "sap-het" => "Sắp hết",
        "da-het" => "Đã hết",
        "chua-ro" => "Chưa rõ",
        _ => "Còn hạn mức",
    };
}

public static class StationStatusBoard
{
    /// <summary>Dựng bảng đủ trạm, không trùng. presence = lần cuối
    /// chạm kênh Tailnet (nhịp tim); enabled lấy từ bảng Tài khoản.</summary>
    public static List<StationStatusRow> Build(
        IEnumerable<string> stations,
        IEnumerable<RadarCard> radar,
        IEnumerable<StationQuota> quotas,
        IEnumerable<(string Station, string Handle, bool Online, DateTime? LastSeen)> presence,
        Func<string, bool> enabled,
        DateTime? now = null)
    {
        var radarList = radar.ToList();
        var quotaList = quotas.ToList();
        var presenceList = presence.ToList();
        var at = now ?? DateTime.Now;
        return stations.Distinct().Select(st =>
        {
            var card = radarList.FirstOrDefault(c => c.Station == st);
            var q = quotaList.FirstOrDefault(x => x.Station == st);
            var p = presenceList.FirstOrDefault(x => x.Station == st);
            var remaining = q is { WeeklyPercent: >= 0 }
                ? 100 - q.WeeklyPercent
                : q is { Percent: >= 0 } ? 100 - Math.Min(100, q.Percent) : -1;
            var filter = remaining < 0 ? "chua-ro"
                : remaining <= 0 || q?.AtCap == true ? "da-het"
                : remaining <= 20 ? "sap-het" : "con";
            var weeklyLabel = remaining >= 0
                ? $"Miễn phí tuần: {remaining}% còn lại" : "Miễn phí tuần: chưa đo";
            var weeklyDetail = q is null
                ? "chưa báo số"
                : q.WeeklyPercent >= 0
                    ? $"đã dùng {q.WeeklyPercent}% · {q.MeasuredLabel}"
                    : q.Percent >= 0
                        ? $"đã dùng {q.Percent}% ({q.Used}/{q.Limit} {q.Unit}) · {q.MeasuredLabel}"
                        : "chưa báo số";
            var reset = q is { WeeklyReset.Length: > 0 }
                ? StationQuota.ResetLabel(q.WeeklyReset)
                : q is { ResetAt.Length: > 0 } ? q.ResetAt : "chưa ghi";
            var extra = q is { ExtraPercent: >= 0 }
                ? $"Bổ sung: còn {100 - q.ExtraPercent}% · đã dùng {q.ExtraPercent}%" +
                  (q.ExtraRemaining.Length > 0 ? $" · còn {q.ExtraRemaining}" : "")
                : "Bổ sung: chưa đo";
            var heartbeat = p.LastSeen is { } seen
                ? p.Online
                    ? $"● chạm kênh {seen:HH:mm:ss}"
                    : $"nhịp tim cuối {seen:yyyy-MM-dd HH:mm:ss} " +
                      $"({Math.Max(0, (int)(at - seen).TotalMinutes)} phút trước)"
                : "chưa chạm kênh";
            var ram = q is { RamKb: > 0 }
                ? $"RAM {q.RamKb / 1024} MB · {q.MeasuredLabel}"
                : "RAM: chưa đo";
            return new StationStatusRow(st, Stations.MailFor(st),
                card?.StateLabel ?? "● Chưa kiểm", remaining,
                weeklyLabel, weeklyDetail, reset, extra, heartbeat, ram,
                q?.MeasuredLabel ?? "chưa ghi giờ đo",
                enabled(st), filter)
            {
                WeeklyUsedPercent = q is { WeeklyPercent: >= 0 } ? q.WeeklyPercent
                    : q is { Percent: >= 0 } ? Math.Min(100, q.Percent) : -1,
                ExtraUsedPercent = q?.ExtraPercent ?? -1,
            };
        }).ToList();
    }

    /// <summary>Lọc Tất cả/Sắp hết/Đã hết/Chưa rõ + tìm tên/mail.</summary>
    public static List<StationStatusRow> Filter(
        IEnumerable<StationStatusRow> rows, string? filterKey, string? keyword)
    {
        var kw = (keyword ?? "").Trim();
        return rows.Where(r =>
            (string.IsNullOrEmpty(filterKey) || filterKey == "tat-ca"
                || r.FilterKey == filterKey) &&
            (kw.Length == 0
                || r.Station.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || r.Mail.Contains(kw, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    /// <summary>Dòng đếm kiểu muse2api: Tất cả · Sắp hết · Đã hết ·
    /// Chưa rõ · đang hoạt động (nhịp tim chạm kênh).</summary>
    public static string Summary(IEnumerable<StationStatusRow> rows)
    {
        var list = rows.ToList();
        return $"Tất cả {list.Count}" +
            $" · Sắp hết {list.Count(r => r.FilterKey == "sap-het")}" +
            $" · Đã hết {list.Count(r => r.FilterKey == "da-het")}" +
            $" · Chưa rõ {list.Count(r => r.FilterKey == "chua-ro")}" +
            $" · Bật {list.Count(r => r.Enabled)}/{list.Count}" +
            " · số chưa báo ghi chưa đo, không bịa số.";
    }

    /// <summary>Rỗng = đủ trạm kỳ vọng, không trùng, nhãn chưa đo rõ.</summary>
    public static List<string> Validate(
        IEnumerable<StationStatusRow> rows, IEnumerable<string> expected)
    {
        var list = rows.ToList();
        var errs = new List<string>();
        foreach (var dup in list.GroupBy(r => r.Station).Where(g => g.Count() > 1))
            errs.Add("trạm trùng bảng Trạm: " + dup.Key);
        foreach (var st in expected.Where(s => list.All(r => r.Station != s)))
            errs.Add("thiếu trạm bảng Trạm: " + st);
        foreach (var r in list.Where(r => r.WeeklyRemainingPercent < 0
                     && !r.WeeklyLabel.Contains("chưa đo")))
            errs.Add("chưa đo mà nhãn không ghi chưa đo: " + r.Station);
        return errs;
    }
}

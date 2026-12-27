// Dao quota Hub (chung cat co che Smooth 27/12/2026, code nha, khong
// chep code GPL, khong cai Smooth): doc data/quota-hub.json schema
// quota-hub/1 do tao-quota-json.py sinh, gop vao quota tram san co.
// File hong/thieu -> giu so cu, khong bia so. So moi hon thang so cu
// theo measured_at; chua do be nao thi khong ghi de be do.
using System.Globalization;
using System.Text.Json;

namespace MuseHub.Core;

public static class QuotaIsland
{
    public static List<StationQuota> Merge(
        IEnumerable<StationQuota> current, string quotaHubFile)
    {
        var all = current.ToList();
        try
        {
            if (!File.Exists(quotaHubFile)) return all;
            using var doc = JsonDocument.Parse(File.ReadAllText(quotaHubFile));
            var root = doc.RootElement;
            if (!root.TryGetProperty("accounts", out var accounts)
                || accounts.ValueKind != JsonValueKind.Array) return all;
            foreach (var acc in accounts.EnumerateArray())
            {
                var name = Str(acc, "name");
                if (name.Length == 0) continue;
                // Dieu kien Milo ky dat co dieu kien 27/12/2026: so moi hon
                // moi ghi de theo measured_at; so cu hon/bang giu so dang co,
                // measured_at thieu/sai dang thi khong ghi de (phieu sai).
                var measured = Str(acc, "measured_at");
                if (!DateTimeOffset.TryParse(measured, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var measuredAt)) continue;
                var q = all.FirstOrDefault(x => x.Station == name);
                if (q is not null
                    && DateTimeOffset.TryParse(q.MeasuredAt, CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var currentAt)
                    && measuredAt <= currentAt) continue;
                if (q is null) { q = new StationQuota { Station = name }; all.Add(q); }
                q.MeasuredAt = measured;
                var source = Str(acc, "source");
                if (source.Length > 0) q.Source = source;
                if (!acc.TryGetProperty("windows", out var wins)
                    || wins.ValueKind != JsonValueKind.Array) continue;
                foreach (var w in wins.EnumerateArray())
                {
                    var pct = Percent(w);
                    if (pct < 0) continue;
                    switch (Str(w, "pool"))
                    {
                        case "tuan":
                            q.WeeklyPercent = pct;
                            q.WeeklyReset = Str(w, "resets_at");
                            break;
                        case "bo_sung":
                            q.ExtraPercent = pct;
                            q.ExtraRemaining = Str(w, "con_lai");
                            break;
                    }
                }
            }
        }
        catch { /* file hong: giu so cu, nhan chua kiem o tang hien thi */ }
        return all;
    }

    private static string Str(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? (v.GetString() ?? "").Trim() : "";

    /// <summary>used la phan tram khi khong co of; co of thi used/of.
    /// Ngoai 0-100 hoac thieu so -> -1 (chua do), khong kep so bia.</summary>
    internal static int Percent(JsonElement w)
    {
        if (!w.TryGetProperty("used", out var u)
            || u.ValueKind != JsonValueKind.Number
            || !u.TryGetDouble(out var used) || used < 0) return -1;
        double pct;
        if (w.TryGetProperty("of", out var o)
            && o.ValueKind == JsonValueKind.Number
            && o.TryGetDouble(out var of) && of > 0)
            pct = used * 100.0 / of;
        else pct = used;
        return pct is >= 0 and <= 100 ? (int)Math.Round(pct) : -1;
    }
}

// AI Local giám sát Sổ trong Hub: báo cáo việc cần làm trong ngày
// suy cơ học (0 lượt mô hình) từ dữ liệu Sổ kèm bản update — việc
// chưa xong/quá hạn, kế hoạch thay đổi đang sống, sửa đổi chờ duyệt,
// cảnh báo đối chiếu.
// Workflow Sổ đã chốt (23/12/2026): AI Local báo việc ngày (thông
// báo Windows + tin sảnh Hub cho Quan) -> Quản gia bắt báo cáo, đề
// xuất hướng xử lý -> Cậu duyệt -> Quản gia thực thi sửa dữ liệu gốc
// Sổ (sao lưu/mã băm/nhật ký, đối chiếu trước/sau) -> App Script liên
// kết Sổ gốc tự hiển thị thay đổi -> AI Local đồng bộ gói mới vào kho
// Hub qua POST /so-pkg (khóa Local, tự động, không nạp gói rời tay)
// để Sổ offline trong Hub không cũ hơn gốc. Hub không ghi thẳng gốc.
using System.Globalization;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record SoDailyReport(string Date, string MetaFp, string MetaUpdated,
    int OpenTasks, int OverdueTasks, int ActivePlan, int PendingSuadoi,
    int Warnings, List<string> Lines, string Text);

public static class SoSupervisor
{
    /// <summary>Khóa chống trùng báo cáo ngày: cùng ngày + cùng mốc
    /// dữ liệu (metaFp) chỉ đăng một lần; dữ liệu đổi mới báo lại.</summary>
    public static string ReportKey(SoDailyReport r) =>
        "so-bao-cao-" + r.Date.Replace("/", "") + "-" + r.MetaFp;

    /// <summary>Dòng thông báo Windows/Hub ngắn từ báo cáo ngày.</summary>
    public static string NotificationText(SoDailyReport r) =>
        $"Sổ {r.Date}: {r.OpenTasks} việc chưa xong ({r.OverdueTasks} quá hạn), "
        + $"{r.ActivePlan} kế hoạch đang sống, {r.PendingSuadoi} sửa đổi chờ duyệt, "
        + $"{r.Warnings} cảnh báo. Quản gia đề xuất hướng xử lý, chờ Cậu duyệt.";

    static DateOnly? ParseDate(string s)
    {
        s = (s ?? "").Trim();
        foreach (var f in new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" })
            if (DateOnly.TryParseExact(s, f, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var d)) return d;
        return null;
    }

    static string Cell(JsonElement row, int i) =>
        row.ValueKind == JsonValueKind.Array && row.GetArrayLength() > i
            ? row[i].ValueKind == JsonValueKind.String ? row[i].GetString() ?? ""
              : row[i].GetRawText().Trim('"') : "";

    static string Field(JsonElement o, string n) => SoLiveBridge.Str(o, n);

    /// <summary>Báo cáo việc ngày từ kho Sổ tại Hub. Không có dữ liệu
    /// thật thì báo rõ, không bịa số.</summary>
    public static SoDailyReport DailyReport(SoPkgStore store, DateOnly today)
    {
        var (root, st) = store.Load();
        var date = today.ToString("dd/MM/yyyy");
        if (root is null || st.IsSeed || st.Error.Length > 0)
        {
            var text = $"BÁO CÁO SỔ {date}: Hub chưa có dữ liệu Sổ thật kèm bản update"
                + (st.Error.Length > 0 ? $" (lỗi đọc: {st.Error})" : " (đang là hạt giống)")
                + " — chưa báo số việc, không bịa.";
            return new(date, st.MetaFp, st.MetaUpdated, 0, 0, 0, 0, 0,
                new() { text }, text);
        }
        var pkg = SoLiveBridge.PkgOf(root.Value);
        // Việc: tasks là mảng dòng [STT, Công việc, Nhóm, Bắt đầu,
        // Deadline, Quan trọng, Khẩn cấp, Trạng thái, Ghi chú]; states
        // ghi đè trạng thái theo STT (DaXong = xong).
        var done = new HashSet<string>();
        if (pkg.TryGetProperty("states", out var states)
            && states.ValueKind == JsonValueKind.Array)
            foreach (var r in states.EnumerateArray().Skip(1))
                if (Cell(r, 1) == "DaXong") done.Add(Cell(r, 0));
        var lines = new List<string>();
        int open = 0, overdue = 0;
        if (pkg.TryGetProperty("tasks", out var tasks)
            && tasks.ValueKind == JsonValueKind.Array)
            foreach (var r in tasks.EnumerateArray().Skip(1))
            {
                var id = Cell(r, 0); var title = Cell(r, 1);
                var status = Cell(r, 7);
                if (title.Length == 0 || done.Contains(id)
                    || status.Contains("Hoàn thành")) continue;
                open++;
                var dl = ParseDate(Cell(r, 4));
                var late = dl is { } d && d < today;
                if (late) overdue++;
                lines.Add($"- Việc {id} [{Cell(r, 2)}] {title}"
                    + (dl is { } dd ? $" — hạn {dd:dd/MM/yyyy}" + (late ? " (QUÁ HẠN)" : "") : "")
                    + $" · {status}");
            }
        int activePlan = 0;
        if (root.Value.TryGetProperty("plan", out var plan)
            && plan.TryGetProperty("data", out var pd)
            && pd.TryGetProperty("items", out var items)
            && items.ValueKind == JsonValueKind.Array)
            foreach (var it in items.EnumerateArray())
            {
                var status = Field(it, "status");
                if (status is not ("Đã đăng ký" or "Đã duyệt" or "Sẵn sàng áp")) continue;
                activePlan++;
                lines.Add($"- Kế hoạch {Field(it, "id")} {Field(it, "ten")}"
                    + $" — hiệu lực {Field(it, "eff")} · {status}"
                    + (Field(it, "viecCon").Length > 0 ? $" · còn: {Field(it, "viecCon")}" : ""));
            }
        int pending = 0;
        if (root.Value.TryGetProperty("suadoi", out var sd)
            && sd.TryGetProperty("data", out var sdd)
            && sdd.TryGetProperty("items", out var sitems)
            && sitems.ValueKind == JsonValueKind.Array)
            foreach (var it in sitems.EnumerateArray())
            {
                var status = Field(it, "status");
                if (!status.Contains("chờ", StringComparison.OrdinalIgnoreCase)
                    && !status.Contains("pending", StringComparison.OrdinalIgnoreCase)) continue;
                pending++;
                if (pending <= 10)
                    lines.Add($"- Sửa đổi chờ duyệt {Field(it, "id")} [{Field(it, "maDonVi")}]"
                        + $" {Field(it, "truong")}: {Field(it, "giaTriCu")} → {Field(it, "giaTriMoi")}");
            }
        var warnings = new List<string>();
        if (pkg.TryGetProperty("stringWarnings", out var sw)
            && sw.ValueKind == JsonValueKind.Array)
            foreach (var w in sw.EnumerateArray())
                if (w.ValueKind == JsonValueKind.String) warnings.Add(w.GetString() ?? "");
        var head = $"BÁO CÁO SỔ {date} (dữ liệu mốc {st.MetaUpdated}, metaFp {st.MetaFp}): "
            + $"{open} việc chưa xong ({overdue} quá hạn), {activePlan} kế hoạch đang sống, "
            + $"{pending} sửa đổi chờ duyệt, {warnings.Count} cảnh báo đối chiếu.";
        var all = new List<string> { head };
        all.AddRange(lines);
        all.AddRange(warnings.Select(w => "- Cảnh báo: " + w));
        return new(date, st.MetaFp, st.MetaUpdated, open, overdue, activePlan,
            pending, warnings.Count, all, string.Join("\n", all));
    }
}

using System.Text.Json;

namespace MuseHub.Core;

/// <summary>V26 chưng cất ý EverClaw/Duet (bài Phan Văn Khánh 18/12/2026) vào hệ nhà:
/// máy Windows Hermes/Local là lõi chạy việc tại máy, Hub giao việc thẳng không Telegram,
/// bộ nhớ file md thư viện, lịch tự dậy, tự học ban đêm backprop sổ lỗi.</summary>
public static class EverClaw
{
    public const string CoreNote =
        "Lõi Local tại máy Windows (Hermes): Hub giao việc thẳng 127.0.0.1:8642 không qua Telegram, " +
        "bộ nhớ file md thư viện nhà, lịch tự dậy theo trang-thai-tram.json, tự học ban đêm truy lỗi ngược sổ lỗi.";

    /// <summary>Lệnh giao việc cho Hermes đủ khung nhà: việc, biên quyền, xong khi, biên nhận,
    /// ngân sách lượt Bee mặc định 0 (script cơ học), chạm trần dừng.</summary>
    public static string TaskPrompt(string? title, string? detail)
    {
        var t = (title ?? "").Trim();
        var d = (detail ?? "").Trim();
        if (t.Length == 0 && d.Length == 0) return "";
        var body = d.Length == 0 ? t : t.Length == 0 ? d : t + "\n" + d;
        return "LENH LOCAL-HUB | Cậu giao việc thẳng qua Muse Hub, không qua Telegram.\n" +
               "Việc: " + body + "\n" +
               "Biên quyền: làm tại máy văn phòng, sao lưu trước khi sửa file, không xoá dữ liệu, không gửi khách/ký thay Cậu.\n" +
               "Ngân sách lượt Bee: 0 mặc định script cơ học; cần gọi mô hình thì báo xin ngân sách, thử lại tối đa 2 lần, chạm trần tự dừng.\n" +
               "Xong khi: có kết quả kiểm được kèm đường file/mã băm/giờ đo. Biên nhận ngắn: ĐẠT/CHƯA ĐẠT + bằng chứng + điểm treo.";
    }

    /// <summary>Lịch tự dậy toàn trạm: gộp trường lich mọi trạm, trạm chưa có lịch ghi rõ.</summary>
    public static IReadOnlyList<string> ScheduleLines(
        IEnumerable<string> stationNames, Func<string, StationStatusData> dataFor)
    {
        var lines = new List<string>();
        foreach (var name in stationNames)
        {
            var tasks = dataFor(name).Scheduled;
            if (tasks.Count == 0) { lines.Add($"{name}: chưa có lịch tự dậy trong file trạng thái"); continue; }
            foreach (var task in tasks)
                lines.Add(string.IsNullOrWhiteSpace(task.Detail)
                    ? $"{name}: {task.Name}" : $"{name}: {task.Name} — {task.Detail}");
        }
        return lines;
    }

    /// <summary>Thẻ tự học/sổ lỗi: đếm mục lỗi trong so-loi-tram.md (dòng ## / - [), lấy mục cuối.</summary>
    public static (int Count, string Last) ErrorLogSummary(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return (0, "chưa có sổ lỗi tại máy");
        var entries = markdown.Split('\n')
            .Select(x => x.Trim())
            .Where(x => x.StartsWith("## ") || x.StartsWith("- ["))
            .Select(x => x.TrimStart('#', '-', ' ', '[', ']'))
            .Where(x => x.Length > 0)
            .ToList();
        return entries.Count == 0
            ? (0, "sổ lỗi chưa có mục nào")
            : (entries.Count, entries[^1]);
    }

    public static string SelfLearnPrompt(int errorCount) =>
        "LENH TU-HOC-BAN-DEM | Tự học backprop sổ lỗi tại máy: đọc so-loi-tram.md (" + errorCount +
        " mục), chạy xuôi lệnh-CLAIM-làm-biên nhận, truy ngược khâu sai bằng chứng, sửa cổng chặn, " +
        "chạy lại ca lỗi kiểm cổng mới chặn được, ghi bài học vào sổ lỗi + thư viện md. " +
        "Ngân sách lượt Bee 0 script cơ học trước. Biên nhận: lỗi nào, cổng chặn mới gì, bằng chứng chạy lại.";

    /// <summary>Tailscale: đọc IP 100.x từ `tailscale ip -4` hoặc JSON status; điện thoại cùng tailnet giao việc Local.</summary>
    public static string? ParseTailscaleIp(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        foreach (var token in output.Split(new[] { ' ', '\n', '\r', '\t', '"', ',', '[', ']' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = token.Split('.');
            if (parts.Length == 4 && parts[0] == "100" &&
                parts.All(p => int.TryParse(p, out var n) && n is >= 0 and <= 255))
                return token;
        }
        return null;
    }

    public static string DescribeTailscale(string? ip, bool cliFound) =>
        !cliFound ? "Tailscale: chưa thấy tại máy — cài Tailscale, đăng nhập cùng tài khoản điện thoại để giao việc Local từ xa."
        : ip is null ? "Tailscale: đã cài nhưng chưa nối (chưa có IP 100.x) — mở Tailscale đăng nhập tại máy."
        : $"Tailscale: ĐÃ NỐI {ip} — điện thoại cùng tailnet giao việc thẳng Local tại máy.";
}

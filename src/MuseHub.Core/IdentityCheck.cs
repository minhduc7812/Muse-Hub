using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

/// <summary>V28: kiểm danh tính từng hồ sơ WebView2 — đọc email/tên muse.ai
/// HIỂN THỊ trên trang của từng hồ sơ, đối chiếu mail nhãn Hub, báo khớp/lệch/
/// trùng tài khoản/chưa thấy. Chỉ đọc DOM hiển thị; không đọc cookie/token/
/// localStorage, không gỡ mail, không đổi tài khoản.</summary>
public sealed record IdentityReading(string Station, string LabelMail, IReadOnlyList<string> Emails, string Title, bool Login, string Error = "");

public static class IdentityCheck
{
    /// <summary>Script DOM chỉ đọc: email hiện trong text hiển thị + title/aria-label,
    /// tiêu đề trang, dấu hiệu chưa đăng nhập. Không chạm cookie/localStorage/token.</summary>
    public static string BuildReadScript() => """
        (() => {
          const re = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;
          const found = new Set();
          const scan = s => { if (!s) return; const m = String(s).match(re); if (m) m.forEach(x => found.add(x.toLowerCase())); };
          scan(document.body ? document.body.innerText : '');
          document.querySelectorAll('[title],[aria-label]').forEach(e => { scan(e.getAttribute('title')); scan(e.getAttribute('aria-label')); });
          const body = (document.body?.innerText || '').toLowerCase();
          const login = location.pathname.includes('login') || location.pathname.includes('sign-in')
            || body.includes('sign in') || body.includes('log in') || body.includes('đăng nhập');
          return JSON.stringify({ emails: Array.from(found).slice(0, 20), title: document.title || '', login });
        })()
        """;

    /// <summary>Đọc kết quả ExecuteScriptAsync (JSON-encoded string chứa JSON).</summary>
    public static IdentityReading Parse(string station, string labelMail, string? raw)
    {
        var label = (labelMail ?? "").Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(raw))
            return new IdentityReading(station, label, Array.Empty<string>(), "", false, "không đọc được trang");
        try
        {
            var inner = JsonSerializer.Deserialize<string>(raw) ?? raw;
            using var doc = JsonDocument.Parse(inner);
            var emails = new List<string>();
            if (doc.RootElement.TryGetProperty("emails", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var e in arr.EnumerateArray())
                    if (e.ValueKind == JsonValueKind.String)
                    {
                        var v = (e.GetString() ?? "").Trim().ToLowerInvariant();
                        if (Regex.IsMatch(v, @"^[^@\s]+@[^@\s]+\.[^@\s]+$") && !emails.Contains(v)) emails.Add(v);
                    }
            var title = doc.RootElement.TryGetProperty("title", out var t) ? (t.GetString() ?? "").Trim() : "";
            var login = doc.RootElement.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.True;
            return new IdentityReading(station, label, emails, title, login);
        }
        catch { return new IdentityReading(station, label, Array.Empty<string>(), "", false, "kết quả đọc không đúng dạng"); }
    }

    /// <summary>Phân loại 1 hồ sơ: khớp nhãn / lệch nhãn / chưa thấy email / chưa đăng nhập / lỗi.</summary>
    public static string Classify(IdentityReading r)
    {
        if (!string.IsNullOrEmpty(r.Error)) return "LỖI ĐỌC";
        if (r.Login && r.Emails.Count == 0) return "CHƯA ĐĂNG NHẬP";
        if (r.Emails.Count == 0) return "CHƯA THẤY EMAIL";
        if (r.LabelMail.Length > 0 && r.Emails.Contains(r.LabelMail)) return "KHỚP NHÃN";
        return "LỆCH NHÃN";
    }

    /// <summary>Nhóm hồ sơ cùng hiện 1 email thật = dấu hiệu trùng tài khoản.
    /// Chỉ tính email là mail nhãn của chính hồ sơ đó hoặc email duy nhất hiện trên trang,
    /// tránh email nhắc trong nội dung chat gây báo trùng giả.</summary>
    public static IReadOnlyList<string> DuplicateLines(IReadOnlyList<IdentityReading> readings)
    {
        var byEmail = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in readings)
        {
            string? key = r.LabelMail.Length > 0 && r.Emails.Contains(r.LabelMail) ? r.LabelMail
                : r.Emails.Count == 1 ? r.Emails[0] : null;
            if (key is null) continue;
            if (!byEmail.TryGetValue(key, out var list)) byEmail[key] = list = new List<string>();
            if (!list.Contains(r.Station)) list.Add(r.Station);
        }
        return byEmail.Where(kv => kv.Value.Count > 1)
            .Select(kv => $"TRÙNG TÀI KHOẢN: {string.Join(" + ", kv.Value)} cùng hiện {kv.Key} — 2 hồ sơ đang vào chung 1 tài khoản Muse.")
            .ToList();
    }

    /// <summary>Báo cáo đầy đủ từng hồ sơ + trùng/lệch. Ghi rõ giới hạn: email chỉ đọc
    /// được khi muse.ai hiển thị trên trang; chưa thấy không kết luận liên kết mail.</summary>
    public static IReadOnlyList<string> ReportLines(IReadOnlyList<IdentityReading> readings)
    {
        var lines = new List<string>();
        foreach (var r in readings)
        {
            var seen = r.Emails.Count == 0 ? "chưa thấy email hiển thị" : string.Join(", ", r.Emails);
            var title = string.IsNullOrWhiteSpace(r.Title) ? "" : $" · trang: {r.Title}";
            var err = string.IsNullOrEmpty(r.Error) ? "" : $" · {r.Error}";
            lines.Add($"{r.Station}: {Classify(r)} — nhãn Hub {(r.LabelMail.Length == 0 ? "(chưa có)" : r.LabelMail)} · muse.ai hiện: {seen}{title}{err}");
        }
        lines.AddRange(DuplicateLines(readings));
        if (readings.Any(r => Classify(r) is "CHƯA THẤY EMAIL" or "CHƯA ĐĂNG NHẬP"))
            lines.Add("Hồ sơ CHƯA THẤY EMAIL: mở trạm đó, vào Cài đặt tài khoản muse.ai để email hiện trên trang rồi bấm kiểm lại. Chưa thấy email không phải bằng chứng 2 mail liên kết 1 tài khoản.");
        lines.Add("Kiểm này chỉ đọc, không gỡ mail, không đổi tài khoản, không xoá cookie.");
        return lines;
    }
}

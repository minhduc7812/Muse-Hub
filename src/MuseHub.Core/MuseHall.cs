using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MuseHub.Core;

/// <summary>V14: sảnh chung thẳng qua khung muse.ai từng trạm (WebView2 hồ sơ riêng),
/// không qua Telegram, không cần token. Hub tự điền + tự bấm gửi vào chat muse.ai
/// của trạm đã đăng nhập, đọc tin trả lời mới hiện về sảnh kèm tên trạm, chống trùng.</summary>
public static class MuseHall
{
    /// <summary>Đích gửi sảnh: @trạm/@tatca theo kế hoạch; không @ = @tatca mọi trạm.</summary>
    public static (IReadOnlyList<string> Targets, string Draft) TargetsFor(string text)
    {
        var plan = HallQueue.PlanSend(text);
        return plan.HasTarget
            ? (plan.Targets, plan.Draft)
            : (Stations.All.Select(s => s.Name).ToList(), (text ?? "").Trim());
    }

    /// <summary>Script DOM: tìm ô soạn muse.ai, điền tin, bấm nút gửi (fallback Enter).
    /// Trả 'sent' | 'filled-nosend' | 'login' (chưa đăng nhập) | 'notfound'.</summary>
    public static string BuildSendScript(string text)
    {
        var json = JsonSerializer.Serialize(text ?? "", new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
        (() => {
          const text = {{json}};
          const selectors = [
            'textarea[placeholder]',
            'textarea',
            'div[contenteditable="true"][role="textbox"]',
            '[contenteditable="true"]'
          ];
          let el = null;
          for (const sel of selectors) {
            const found = Array.from(document.querySelectorAll(sel)).filter(e => !e.disabled && !e.readOnly);
            if (found.length) { el = found[found.length - 1]; break; }
          }
          if (!el) {
            const body = (document.body?.innerText || '').toLowerCase();
            const login = location.pathname.includes('login') || location.pathname.includes('sign-in')
              || body.includes('sign in') || body.includes('log in') || body.includes('đăng nhập');
            return login ? 'login' : 'notfound';
          }
          el.focus();
          if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
            const proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype;
            const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
            if (setter) setter.call(el, text); else el.value = text;
          } else {
            el.textContent = text;
            const sel = window.getSelection();
            if (sel) { sel.selectAllChildren(el); sel.collapseToEnd(); }
          }
          el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
          el.dispatchEvent(new Event('change', { bubbles: true }));
          const buttons = Array.from(document.querySelectorAll('button')).filter(b => !b.disabled);
          const label = b => ((b.getAttribute('aria-label') || '') + ' ' + (b.title || '') + ' ' + (b.textContent || '')).toLowerCase();
          let send = buttons.find(b => b.type === 'submit')
            || buttons.find(b => label(b).includes('send') || label(b).includes('gửi'));
          if (send) { send.click(); return 'sent'; }
          for (const type of ['keydown', 'keypress', 'keyup']) {
            el.dispatchEvent(new KeyboardEvent(type, { key: 'Enter', code: 'Enter', keyCode: 13, which: 13, bubbles: true }));
          }
          return 'sent-enter';
        })()
        """;
    }

    /// <summary>Script DOM đọc tin trả lời của trạm: mảng JSON các đoạn text tin assistant mới nhất.
    /// Chưa đăng nhập trả JSON {"login":true}.</summary>
    public static string BuildReadScript() => """
        (() => {
          const selectors = [
            '[data-message-author-role="assistant"]',
            '[data-role="assistant"]',
            '[data-author="assistant"]',
            '[class*="assistant-message"]',
            '[class*="AssistantMessage"]',
            '[class*="message-assistant"]'
          ];
          let nodes = [];
          for (const sel of selectors) {
            nodes = Array.from(document.querySelectorAll(sel));
            if (nodes.length) break;
          }
          if (!nodes.length) {
            const body = (document.body?.innerText || '').toLowerCase();
            const login = location.pathname.includes('login') || location.pathname.includes('sign-in')
              || body.includes('sign in') || body.includes('log in') || body.includes('đăng nhập');
            return JSON.stringify(login ? { login: true, texts: [] } : { login: false, texts: [] });
          }
          const texts = nodes.map(n => (n.innerText || n.textContent || '').trim()).filter(t => t.length > 0);
          return JSON.stringify({ login: false, texts: texts.slice(-10) });
        })()
        """;

    /// <summary>Kết quả ExecuteScriptAsync là JSON-encoded string: "\"sent\"" -> sent.</summary>
    public static string ParseSendResult(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "notfound";
        try
        {
            var v = JsonSerializer.Deserialize<string>(raw);
            return string.IsNullOrWhiteSpace(v) ? "notfound" : v.Trim();
        }
        catch { return raw.Trim().Trim('"'); }
    }

    /// <summary>Đọc kết quả script đọc tin: (chưa đăng nhập?, danh sách text trả lời).</summary>
    public static (bool Login, IReadOnlyList<string> Texts) ParseReadResult(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return (false, Array.Empty<string>());
        try
        {
            var inner = JsonSerializer.Deserialize<string>(raw) ?? raw;
            using var doc = JsonDocument.Parse(inner);
            var login = doc.RootElement.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.True;
            var texts = new List<string>();
            if (doc.RootElement.TryGetProperty("texts", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var t in arr.EnumerateArray())
                    if (t.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(t.GetString()))
                        texts.Add(t.GetString()!.Trim());
            return (login, texts);
        }
        catch { return (false, Array.Empty<string>()); }
    }

    public static string ReplyId(string station, string text)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(station + "\n" + text)))[..16].ToLowerInvariant();
        return $"muse-{Stations.StripDiacritics(station).ToLowerInvariant()}-{hash}";
    }

    /// <summary>Chống trùng: chỉ lấy trả lời vượt quá số lần đã thấy ở mốc trước khi gửi
    /// (baseline) + đã có trong sảnh. Tin cũ trước lúc gửi không tràn vào sảnh.</summary>
    public static IReadOnlyList<ChatMessage> DedupeReplies(
        string station, IReadOnlyList<string> texts,
        IReadOnlyList<string>? baseline, IReadOnlyList<ChatMessage> existing, DateTime? now = null)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in baseline ?? Array.Empty<string>()) seen[t] = seen.GetValueOrDefault(t) + 1;
        foreach (var m in existing.Where(m => m.Sender == station)) seen[m.Text] = seen.GetValueOrDefault(m.Text) + 1;
        var fresh = new List<ChatMessage>();
        foreach (var raw in texts)
        {
            var text = (raw ?? "").Trim();
            if (text.Length == 0) continue;
            if (seen.GetValueOrDefault(text) > 0) { seen[text]--; continue; }
            var kind = text.Contains("CLAIM", StringComparison.OrdinalIgnoreCase)
                || text.Contains("biên nhận", StringComparison.OrdinalIgnoreCase) ? "claim" : "tram";
            fresh.Add(new ChatMessage(ReplyId(station, text) + "-" + fresh.Count, station, text, now ?? DateTime.Now, kind));
        }
        return fresh;
    }

    /// <summary>Tóm tắt kết quả gửi sảnh từng trạm, ghi rõ trạm chưa đăng nhập.</summary>
    public static string DescribeResults(IReadOnlyList<(string Station, string Status)> results)
    {
        string Label(string s) => s switch
        {
            "sent" or "sent-enter" => "đã gửi vào chat muse.ai",
            "login" => "CHƯA ĐĂNG NHẬP — bấm tên trạm đăng nhập 1 lần rồi gửi lại",
            "filled-nosend" => "đã điền, chưa bấm gửi được",
            "notfound" => "không thấy ô soạn muse.ai",
            "hermes" => "đã gửi thẳng Hermes tại máy",
            "hermes-nokey" => "chưa có khóa API Hermes",
            _ => "lỗi: " + s,
        };
        return string.Join(" · ", results.Select(r => $"{r.Station}: {Label(r.Status)}"));
    }
}

/// <summary>V14: trạng thái thật từng đường, chưa đạt ghi chưa đạt (không banner quảng cáo).</summary>
public static class RealStatus
{
    public const string DefaultUpdateUrl = "https://github.com/minhduc7812/Muse-Hub/releases/latest/download/latest.json";

    public static string HallLine(IReadOnlyDictionary<string, bool> sessions)
    {
        var muse = Stations.All.Select(s => s.Name).Where(n => n != AiLocal.Station).ToList();
        var missing = muse.Where(n => !(sessions.TryGetValue(n, out var has) && has)).ToList();
        return missing.Count == 0
            ? $"Sảnh muse.ai: ĐẠT — {muse.Count}/{muse.Count} trạm có phiên, gửi thẳng từng khung."
            : $"Sảnh muse.ai: CHƯA ĐẠT — {muse.Count - missing.Count}/{muse.Count} trạm có phiên; chưa đăng nhập: {string.Join(", ", missing)}.";
    }

    public static string HermesLine(bool? portOpen, bool hasKey)
        => portOpen == true && hasKey
            ? "Hermes 8642: ĐẠT — cổng mở, đã có khóa API tại máy."
            : $"Hermes 8642: CHƯA ĐẠT — cổng {(portOpen == true ? "mở" : "đóng/chưa kiểm")}, khóa API {(hasKey ? "đã có" : "chưa có")}.";

    public static string UpdateLine(string current, string? latest, string? error = null)
        => error is not null
            ? $"Cập nhật GitHub: CHƯA ĐẠT — đang dùng {current}, chưa kiểm được bản mới ({error})."
            : latest is null
                ? $"Cập nhật GitHub: đang dùng {current}, chưa kiểm bản mới."
                : Updater.IsNewer(latest, current)
                    ? $"Cập nhật GitHub: có bản mới {latest} (đang dùng {current})."
                    : $"Cập nhật GitHub: ĐẠT — đã là bản mới nhất {current}.";
}

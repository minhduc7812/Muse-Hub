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

    // JS dùng chung: tìm ô soạn muse.ai đang hiện (ưu tiên placeholder Message).
    private const string FindComposerJs = """
          const visible = e => { const r=e.getBoundingClientRect(); const st=getComputedStyle(e);
            return r.width>40 && r.height>10 && st.visibility!=='hidden' && st.display!=='none' && !e.disabled && !e.readOnly; };
          const composerSelectors = [
            'textarea[placeholder*="Message" i]','div[contenteditable="true"][role="textbox"]',
            'textarea[placeholder]','[contenteditable="true"]','textarea','input[type="text"]'];
          let el = null;
          for (const sel of composerSelectors) {
            const found = Array.from(document.querySelectorAll(sel)).filter(visible);
            if (found.length) { el = found[found.length-1]; break; }
          }
          const loginPage = () => { const body=(document.body?.innerText||'').toLowerCase();
            return location.pathname.includes('login') || location.pathname.includes('sign-in')
              || body.includes('sign in') || body.includes('log in') || body.includes('đăng nhập'); };
    """;

    /// <summary>V29 bước 1: tự điền tin vào ô soạn muse.ai (execCommand insertText để
    /// React/Lexical nhận state, nút mũi tên gửi bật lên). Trả 'filled'|'login'|'notfound'.</summary>
    public static string BuildFillScript(string text)
    {
        var json = JsonSerializer.Serialize(text ?? "", new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
        (() => {
          const text = {{json}};
        {{FindComposerJs}}
          if (!el) return loginPage() ? 'login' : 'notfound';
          el.focus(); el.click();
          if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
            const proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype;
            const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
            if (setter) setter.call(el, text); else el.value = text;
            el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
          } else {
            const sel = window.getSelection();
            if (sel) { sel.selectAllChildren(el); }
            let ok = false;
            try { ok = document.execCommand('insertText', false, text); } catch (e) { ok = false; }
            if (!ok || !(el.innerText || '').includes(text.slice(0, 20))) {
              el.textContent = text;
              if (sel) { sel.selectAllChildren(el); sel.collapseToEnd(); }
              el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
            }
          }
          el.dispatchEvent(new Event('change', { bubbles: true }));
          return 'filled';
        })()
        """;
    }

    /// <summary>V29 bước 2: tự bấm nút gửi muse.ai. Nút gửi là icon mũi tên không nhãn,
    /// nên tìm theo vị trí: nút bật, có svg, nằm phải/dưới sát ô soạn, loại trừ
    /// cộng/đính kèm/mic/giọng nói/quà/điện thoại/menu. Trả 'clicked'|'filled-nosend'|'notfound'.</summary>
    public static string BuildClickSendScript() => $$"""
        (() => {
        {{FindComposerJs}}
          if (!el) return loginPage() ? 'login' : 'notfound';
          const label = b => ((b.getAttribute('aria-label')||'')+' '+(b.title||'')+' '+(b.textContent||'')).toLowerCase();
          const bad = ['attach','đính kèm','upload','tải lên','mic','microphone','voice','giọng nói','gift','quà','phone','call','menu','more','thêm','plus','emoji','sticker','camera','image','ảnh'];
          const cr = el.getBoundingClientRect();
          let scope = el;
          for (let i=0;i<7 && scope.parentElement;i++) scope = scope.parentElement;
          const pool = Array.from((scope||document).querySelectorAll('button')).filter(b => {
            if (b.disabled || b.getAttribute('aria-disabled')==='true') return false;
            const r=b.getBoundingClientRect(); if (r.width<10||r.height<10) return false;
            const st=getComputedStyle(b); if (st.visibility==='hidden'||st.display==='none') return false;
            if (bad.some(k=>label(b).includes(k))) return false;
            return Math.abs((r.top+r.bottom)/2-(cr.top+cr.bottom)/2) < 90 || (r.top>=cr.top-30 && r.top<=cr.bottom+40);
          });
          let send = pool.find(b => b.type==='submit')
            || pool.find(b => label(b).includes('send') || label(b).includes('gửi'))
            || pool.filter(b => b.querySelector('svg'))
                   .sort((a,b)=>{ const ra=a.getBoundingClientRect(), rb=b.getBoundingClientRect();
                     return Math.abs(ra.right-cr.right)-Math.abs(rb.right-cr.right); })[0];
          if (!send) return 'filled-nosend';
          send.scrollIntoView({block:'center'});
          for (const t of ['pointerdown','mousedown','pointerup','mouseup']) {
            try { send.dispatchEvent(new PointerEvent(t,{bubbles:true,cancelable:true,pointerType:'mouse'})); } catch(e) {
              send.dispatchEvent(new MouseEvent(t,{bubbles:true,cancelable:true})); }
          }
          send.click();
          return 'clicked';
        })()
        """;

    /// <summary>V29 bước 3: kiểm đã gửi thật — ô soạn trống/không còn chứa tin vừa gửi.
    /// Trả 'sent'|'filled-nosend'|'notfound'. Không báo sent khi tin còn nằm trong ô soạn.</summary>
    public static string BuildVerifySentScript(string text)
    {
        var snippet = (text ?? "").Trim();
        if (snippet.Length > 40) snippet = snippet[..40];
        var json = JsonSerializer.Serialize(snippet, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
        (() => {
          const snippet = {{json}};
        {{FindComposerJs}}
          if (!el) return 'notfound';
          const cur = ((el.value ?? el.innerText ?? el.textContent) || '').trim();
          return (!cur || !cur.includes(snippet)) ? 'sent' : 'filled-nosend';
        })()
        """;
    }

    /// <summary>Script DOM gộp điền + bấm gửi (giữ tương thích test cũ).
    /// Đường chính V29 chạy tách 3 bước Fill -> ClickSend -> Verify ở MainWindow.</summary>
    public static string BuildSendScript(string text)
    {
        var json = JsonSerializer.Serialize(text ?? "", new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
        (() => {
          const text = {{json}};
        {{FindComposerJs}}
          if (!el) return loginPage() ? 'login' : 'notfound';
          el.focus();
          if (el.tagName === 'TEXTAREA' || el.tagName === 'INPUT') {
            const proto = el.tagName === 'TEXTAREA' ? window.HTMLTextAreaElement.prototype : window.HTMLInputElement.prototype;
            const setter = Object.getOwnPropertyDescriptor(proto, 'value')?.set;
            if (setter) setter.call(el, text); else el.value = text;
          } else {
            const sel = window.getSelection(); if (sel) sel.selectAllChildren(el);
            try { document.execCommand('insertText', false, text); } catch(e) { el.textContent = text; }
          }
          el.dispatchEvent(new InputEvent('input', { bubbles: true, inputType: 'insertText', data: text }));
          const buttons = Array.from(document.querySelectorAll('button')).filter(b => !b.disabled);
          const label = b => ((b.getAttribute('aria-label') || '') + ' ' + (b.title || '') + ' ' + (b.textContent || '')).toLowerCase();
          let send = buttons.find(b => b.type === 'submit')
            || buttons.find(b => label(b).includes('send') || label(b).includes('gửi'));
          if (send) { send.click(); return 'sent'; }
          return 'filled-nosend';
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
            '[class*="message-assistant"]',
            '[data-testid*="assistant" i]',
            '[class*="assistant" i]',
            'main [data-message-id]',
            'main article'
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
            "sent" or "sent-enter" or "clicked" => "đã tự điền + tự bấm gửi vào chat muse.ai, ô soạn đã trống",
            "login" => "CHƯA ĐĂNG NHẬP — bấm tên trạm đăng nhập 1 lần rồi gửi lại",
            "filled-nosend" => "đã điền nhưng CHƯA gửi được (tin còn trong ô soạn muse.ai)",
            "notfound" => "không thấy ô soạn muse.ai",
            "hermes" => "đã gửi thẳng Hermes tại máy",
            "hermes-nokey" => "chưa có khóa API Hermes",
            _ => "lỗi: " + s,
        };
        return string.Join(" · ", results.Select(r => $"{r.Station}: {Label(r.Status)}"));
    }
}


/// <summary>V31 sửa đồng bộ nền khung chat muse.ai với nền tối tím Hub.
/// Lỗi v29/v30: chỉ tối nền trang + ép chữ sáng (không !important), bong bóng
/// chat vẫn giữ nền xám nhạt của muse.ai nên chữ trắng trên xám nhạt không đọc
/// được. V31 ép !important toàn bộ: nền trang #12101D, khung chứa trong suốt
/// (xoá nền sáng của mọi div/section), bong bóng tối tím #241F3D, chữ sáng
/// #F2F0FA mọi thẻ chữ, ô nhập/nút/code tối, icon SVG sáng. MutationObserver
/// giữ style khi muse.ai render lại. Chỉ đổi màu, không đụng nội dung/cookie/token.</summary>
public static class MuseTheme
{
    public const string Background = "#12101D";
    public const string Panel = "#1B1830";
    public const string Bubble = "#241F3D";
    public const string Ink = "#F2F0FA";
    public static string BuildThemeScript() => """
        (() => {
          const css = `
            :root { color-scheme: dark !important; }
            html, body { background: #12101D !important; background-color: #12101D !important; color: #F2F0FA !important; }
            body, main, header, footer, aside, nav, section, article, form, ul, ol {
              background: transparent !important; background-color: transparent !important; color: #F2F0FA !important; }
            div { background-color: transparent !important; color: #F2F0FA !important; }
            [class*="bubble" i], [class*="message" i], [class*="msg" i], [class*="chat" i] {
              background: #241F3D !important; background-color: #241F3D !important; color: #F2F0FA !important; }
            div, span, p, li, h1, h2, h3, h4, h5, h6, label, td, th, strong, em, small, time, blockquote {
              color: #F2F0FA !important; }
            a { color: #B9A7FF !important; }
            textarea, input, select, [contenteditable="true"] {
              background: #1B1830 !important; background-color: #1B1830 !important; color: #F2F0FA !important;
              caret-color: #F2F0FA !important; border-color: #322B52 !important; }
            textarea::placeholder, input::placeholder { color: #A79FC4 !important; opacity: 1 !important; }
            button { background: #241F3D !important; background-color: #241F3D !important;
              color: #F2F0FA !important; border-color: #322B52 !important; }
            code, pre { background: #0D0B18 !important; background-color: #0D0B18 !important; color: #F2F0FA !important; }
            svg { color: #F2F0FA !important; }
            hr { border-color: #322B52 !important; }
            ::selection { background: #7C5CFF; color: #FFFFFF; }
            ::-webkit-scrollbar { width: 10px; height: 10px; }
            ::-webkit-scrollbar-track { background: #12101D; }
            ::-webkit-scrollbar-thumb { background: #322B52; border-radius: 6px; }
          `;
          const apply = () => {
            let st = document.getElementById('musehub-theme');
            if (!st) { st = document.createElement('style'); st.id = 'musehub-theme'; (document.head || document.documentElement).appendChild(st); }
            if (st.textContent !== css) st.textContent = css;
            document.documentElement.style.setProperty('background', '#12101D', 'important');
            if (document.body) document.body.style.setProperty('background', '#12101D', 'important');
          };
          apply();
          if (!window.__museHubThemeObserver) {
            window.__museHubThemeObserver = new MutationObserver(apply);
            window.__museHubThemeObserver.observe(document.documentElement, { childList: true, subtree: true });
          }
          return 'theme-dark-purple-v31';
        })()
        """;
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

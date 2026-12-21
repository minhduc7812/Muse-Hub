using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

/// <summary>V13: sảnh chung hai chiều qua Telegram Bot API.
/// Cậu gửi 1 tin trong Hub -> bot Quản gia đăng lên Bus nhà, mọi trạm trong nhóm nhận;
/// tin trạm/Cậu trên Bus nhà + Điều hành nhà -> getUpdates mỗi 10 giây hiện về sảnh Hub.
/// Token chỉ đọc từ settings.json tại máy, không hiện giao diện/chat/log.</summary>
public static class TelegramHall
{
    public const long BusChatId = -1005626126170;
    public const long DieuHanhChatId = -1005741412962;
    public const string ApiBase = "https://api.telegram.org";
    public const string StateFileName = "telegram-sanh.json";
    public static bool IsHallChat(long chatId) => chatId is BusChatId or DieuHanhChatId;
    public static string ChatName(long chatId) => chatId == BusChatId ? "Bus nhà" : chatId == DieuHanhChatId ? "Điều hành nhà" : chatId.ToString();

    private static readonly Regex TokenRx = new(@"^\d{5,}:[A-Za-z0-9_-]{30,}$", RegexOptions.Compiled);
    public static bool IsValidToken(string? token) => token is not null && TokenRx.IsMatch(token.Trim());

    /// <summary>Tin sảnh gửi lên Bus: không gọi ai thì đích danh @tatca để mọi trạm nhận;
    /// có @trạm/@tatca giữ nguyên đích danh. Kèm dấu sảnh chung Muse Hub.</summary>
    public static string BuildSendText(string text)
    {
        var t = (text ?? "").Trim();
        var plan = HallQueue.PlanSend(t);
        return plan.HasTarget ? $"[Sảnh chung Muse Hub] {t}" : $"[Sảnh chung Muse Hub] @tatca {t}";
    }

    private static readonly Dictionary<string, string> BotStations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["quan_gia_nha_bot"] = "Quan",
        ["beacon_nhan_lenh_bot"] = "Beacon",
        ["ember_nhan_lenh_bot"] = "Ember",
        ["milo_nhan_lenh_bot"] = "Milo",
        ["rocky_nhan_lenh_bot"] = "Rocky",
        ["pa2_nhan_lenh_bot"] = "PA2",
        ["tts_nhan_lenh_bot"] = "TTS",
        ["ai_local_nhan_lenh_bot"] = "Local",
    };

    /// <summary>Tên hiển thị người gửi: bot trạm -> tên trạm, Cậu -> Cậu, còn lại tên Telegram.</summary>
    public static string SenderName(string? username, string? firstName, long userId = 0)
    {
        if (userId == 6340617124) return "Cậu";
        if (!string.IsNullOrWhiteSpace(username) && BotStations.TryGetValue(username.Trim(), out var st)) return st;
        if (!string.IsNullOrWhiteSpace(firstName)) return firstName.Trim();
        return string.IsNullOrWhiteSpace(username) ? "Telegram" : username.Trim();
    }

    public sealed record Incoming(long UpdateId, long ChatId, long MessageId, string Sender, string Text, DateTime Time)
    {
        public string LocalId => $"tg-{ChatId}-{MessageId}";
        public string Kind => Text.Contains("CLAIM", StringComparison.OrdinalIgnoreCase)
            || Text.Contains("BIEN-NHAN", StringComparison.OrdinalIgnoreCase)
            || Text.Contains("biên nhận", StringComparison.OrdinalIgnoreCase) ? "claim"
            : Sender == "Cậu" ? "cau" : "tram";
        public ChatMessage ToChatMessage() => new(LocalId, $"{Sender} ({ChatName(ChatId)})", Text, Time, Kind);
    }

    /// <summary>Đọc getUpdates: chỉ Bus nhà + Điều hành nhà, bỏ tin không chữ, offset kế = update_id lớn nhất + 1.</summary>
    public static (IReadOnlyList<Incoming> Messages, long NextOffset) ParseUpdates(string json, long currentOffset)
    {
        var list = new List<Incoming>();
        var next = currentOffset;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("result", out var result) || result.ValueKind != JsonValueKind.Array)
                return (list, next);
            foreach (var u in result.EnumerateArray())
            {
                var updateId = u.TryGetProperty("update_id", out var uid) ? uid.GetInt64() : 0;
                if (updateId >= next) next = updateId + 1;
                var msg = u.TryGetProperty("message", out var m) ? m
                    : u.TryGetProperty("channel_post", out var cp) ? cp : default;
                if (msg.ValueKind != JsonValueKind.Object) continue;
                var chatId = msg.TryGetProperty("chat", out var chat) && chat.TryGetProperty("id", out var cid) ? cid.GetInt64() : 0;
                if (!IsHallChat(chatId)) continue;
                var text = msg.TryGetProperty("text", out var tx) ? tx.GetString()
                    : msg.TryGetProperty("caption", out var cap) ? cap.GetString() : null;
                if (string.IsNullOrWhiteSpace(text)) continue;
                string? username = null, firstName = null; long userId = 0;
                if (msg.TryGetProperty("from", out var from))
                {
                    if (from.TryGetProperty("username", out var un)) username = un.GetString();
                    if (from.TryGetProperty("first_name", out var fn)) firstName = fn.GetString();
                    if (from.TryGetProperty("id", out var fid)) userId = fid.GetInt64();
                }
                var messageId = msg.TryGetProperty("message_id", out var mid) ? mid.GetInt64() : updateId;
                var unix = msg.TryGetProperty("date", out var d) ? d.GetInt64() : 0;
                var time = unix > 0 ? DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime : DateTime.Now;
                list.Add(new Incoming(updateId, chatId, messageId, SenderName(username, firstName, userId), text.Trim(), time));
            }
        }
        catch { /* json hỏng: giữ offset cũ, lượt sau lấy lại */ }
        return (list, next);
    }

    /// <summary>Chống trùng: bỏ tin đã có trong sảnh (theo LocalId) và trùng trong cùng lượt.</summary>
    public static IReadOnlyList<Incoming> Dedupe(IEnumerable<Incoming> incoming, IEnumerable<ChatMessage> existing)
    {
        var seen = new HashSet<string>(existing.Select(m => m.Id), StringComparer.Ordinal);
        var fresh = new List<Incoming>();
        foreach (var m in incoming)
            if (seen.Add(m.LocalId)) fresh.Add(m);
        return fresh;
    }
}

/// <summary>Offset getUpdates lưu bền tại máy, mở lại app không nhận trùng tin cũ.</summary>
public sealed class TelegramHallState
{
    public long Offset { get; set; }
    public static TelegramHallState Load(string dataDir)
    {
        try
        {
            var f = Path.Combine(dataDir, TelegramHall.StateFileName);
            if (File.Exists(f)) return JsonSerializer.Deserialize<TelegramHallState>(File.ReadAllText(f)) ?? new();
        }
        catch { }
        return new();
    }
    public void Save(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var f = Path.Combine(dataDir, TelegramHall.StateFileName);
        var tmp = f + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, f, overwrite: true);
    }
}

/// <summary>Client Bot API, handler tiêm được để test HTTP giả lập không cần mạng/token thật.</summary>
public sealed class TelegramClient(HttpMessageHandler? handler, string token)
{
    private readonly HttpClient _http = handler is null
        ? new HttpClient { Timeout = TimeSpan.FromSeconds(30) }
        : new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    private string Url(string method) => $"{TelegramHall.ApiBase}/bot{token.Trim()}/{method}";

    public async Task<(bool Ok, string? Error)> SendAsync(long chatId, string text, CancellationToken ct = default)
    {
        try
        {
            var body = JsonSerializer.Serialize(new { chat_id = chatId, text });
            using var resp = await _http.PostAsync(Url("sendMessage"),
                new StringContent(body, Encoding.UTF8, "application/json"), ct);
            var json = await resp.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(json);
            var ok = doc.RootElement.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;
            return ok ? (true, null) : (false, DescribeError((int)resp.StatusCode));
        }
        catch (Exception) { return (false, "Không nối được Telegram Bot API — kiểm mạng máy văn phòng."); }
    }

    public async Task<(IReadOnlyList<TelegramHall.Incoming> Messages, long NextOffset, string? Error)>
        GetUpdatesAsync(long offset, CancellationToken ct = default)
    {
        try
        {
            var url = Url("getUpdates") + $"?offset={offset}&timeout=0&allowed_updates=%5B%22message%22%2C%22channel_post%22%5D";
            var json = await _http.GetStringAsync(url, ct);
            var (messages, next) = TelegramHall.ParseUpdates(json, offset);
            return (messages, next, null);
        }
        catch (HttpRequestException ex)
        {
            return (Array.Empty<TelegramHall.Incoming>(), offset, DescribeError((int?)ex.StatusCode));
        }
        catch (Exception) { return (Array.Empty<TelegramHall.Incoming>(), offset, "Không lấy được tin Telegram — kiểm mạng/token tại máy."); }
    }

    /// <summary>Lỗi an toàn, không chứa token.</summary>
    public static string DescribeError(int? status) => status switch
    {
        401 or 404 => "Token bot Quản gia không đúng/đã thu hồi — chạy gói bấm-đúp nhập token tại máy để nhập lại.",
        409 => "Bot đang bị nơi khác getUpdates tranh nhau (409) — tắt listener trùng rồi Hub tự lấy lại lượt sau.",
        null => "Không nối được Telegram Bot API — kiểm mạng máy văn phòng.",
        _ => $"Telegram Bot API trả lỗi {status}.",
    };
}

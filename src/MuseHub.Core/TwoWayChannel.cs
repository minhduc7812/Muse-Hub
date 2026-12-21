using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

/// <summary>V33 nối 2 chiều kênh riêng trạm vào kênh chung sảnh:
/// 1) tin/trả lời mới trong khung chat riêng từng trạm tự hiện sảnh trực tiếp
///    (đọc mọi trạm đã mở mỗi 10 giây, không chỉ trạm đang chờ trả lời sảnh);
/// 2) tin sảnh @tram/@tatca gửi vào trạm (đường v32 giữ nguyên);
/// 3) trạm nói nhau qua sảnh: trả lời trạm chứa @tramkhac/@tatca được Hub
///    chuyển tiếp vào chat trạm đích, tiền tố [TrạmA -> @TrạmB], chống vòng
///    lặp (không chuyển cho chính trạm gửi, không chuyển tin Hub/Cậu, khóa
///    chống trùng theo hash, trần chuyển tiếp mỗi tin).
/// Lần đầu thấy trạm: chỉ lấy mốc baseline, không tràn tin cũ vào sảnh.
/// Chỉ lưu text/hash tại máy (data/kenh-2-chieu.json), không cookie/token.</summary>
public sealed class TwoWayChannelState
{
    public Dictionary<string, List<string>> Baselines { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string>> Pending { get; set; } = new(StringComparer.Ordinal);
    public Dictionary<string, DateTime> RelayKeys { get; set; } = new(StringComparer.Ordinal);

    public static readonly TimeSpan RelayWindow = TimeSpan.FromMinutes(10);
    public const int MaxRelayTargets = 8;

    public bool HasBaseline(string station) => Baselines.ContainsKey(station);

    public void SetBaseline(string station, IReadOnlyList<string> texts)
        => Baselines[station] = texts.ToList();

    /// <summary>Tin riêng mới của trạm chưa có trong baseline/sảnh, đã ổn định
    /// nguyên văn 2 lượt đọc (tránh bản stream dở). Lần đầu: baseline rỗng
    /// do caller đặt trước, trả rỗng.</summary>
    public IReadOnlyList<string> FreshStable(string station, IReadOnlyList<string> texts,
        IReadOnlyList<ChatMessage> hall)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in Baselines.GetValueOrDefault(station) ?? new()) seen[t] = seen.GetValueOrDefault(t) + 1;
        foreach (var m in hall.Where(m => m.Sender == station)) seen[m.Text] = seen.GetValueOrDefault(m.Text) + 1;
        // V36: tin Cậu đã gửi (bỏ tiền tố @tram) không phải trả lời trạm.
        foreach (var m in hall.Where(m => m.Kind == "cau"))
        {
            var t = Regex.Replace(m.Text.Trim(), @"^@\S+\s*", "");
            if (t.Length > 0) seen[t] = seen.GetValueOrDefault(t) + 1;
        }
        var fresh = new List<string>();
        foreach (var raw in texts)
        {
            var text = (raw ?? "").Trim();
            if (text.Length == 0) continue;
            if (seen.GetValueOrDefault(text) > 0) { seen[text]--; continue; }
            if (!fresh.Contains(text)) fresh.Add(text);
        }
        var pending = Pending.GetValueOrDefault(station) ?? new();
        var stable = fresh.Where(pending.Contains).ToList();
        Pending[station] = fresh.Where(t => !stable.Contains(t)).ToList();
        // V36 baseline tự tiến: baseline = texts trừ tin pending chưa ổn định.
        // V35 caller ghi đè baseline=texts sau FreshStable làm pending thành
        // baseline, lượt đọc sau fresh rỗng, trả lời không bao giờ lên sảnh.
        var keep = texts.Select(t => (t ?? "").Trim()).Where(t => t.Length > 0).ToList();
        foreach (var t in Pending[station]) keep.Remove(t);
        Baselines[station] = keep;
        return stable;
    }

    public static string RelayHash(string from, string target, string text)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            from + "\n" + target + "\n" + (text ?? "").Trim())))[..24].ToLowerInvariant();

    public bool TryMarkRelay(string from, string target, string text, DateTime now)
    {
        foreach (var k in RelayKeys.Where(kv => now - kv.Value > TimeSpan.FromHours(6))
                     .Select(kv => kv.Key).ToList()) RelayKeys.Remove(k);
        var key = RelayHash(from, target, text);
        if (RelayKeys.TryGetValue(key, out var at) && now - at < RelayWindow) return false;
        RelayKeys[key] = now;
        return true;
    }

    public string Serialize() => JsonSerializer.Serialize(this,
        new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    public static TwoWayChannelState Deserialize(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json)) return new();
            return JsonSerializer.Deserialize<TwoWayChannelState>(json) ?? new();
        }
        catch { return new(); }
    }

    public static TwoWayChannelState Load(string file)
    {
        try { return File.Exists(file) ? Deserialize(File.ReadAllText(file)) : new(); }
        catch { return new(); }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, Serialize());
    }
}

public static class TwoWayChannel
{
    /// <summary>Đích chuyển tiếp trong trả lời trạm: @tram/@tatca bất kỳ đâu
    /// trong tin, bỏ chính trạm gửi, bỏ trùng, trần MaxRelayTargets.</summary>
    public static IReadOnlyList<string> RelayTargets(string fromStation, string text)
    {
        var targets = new List<string>();
        foreach (Match m in Regex.Matches(text ?? "", @"@([^\s@,;:]+)"))
        {
            var token = Stations.StripDiacritics(m.Groups[1].Value.Trim().TrimEnd('.', ')', ']', '!', '?'));
            if (token.Equals("tatca", StringComparison.OrdinalIgnoreCase)
                || token.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var s in Stations.All.Select(s => s.Name))
                    if (s != fromStation && !targets.Contains(s)) targets.Add(s);
                continue;
            }
            var canon = Stations.Canonical(token);
            if (canon is not null && canon != fromStation && !targets.Contains(canon))
                targets.Add(canon);
            if (targets.Count >= TwoWayChannelState.MaxRelayTargets) break;
        }
        return targets.Take(TwoWayChannelState.MaxRelayTargets).ToList();
    }

    /// <summary>Tin chuyển trạm->trạm qua sảnh, ghi rõ nguồn/đích để trạm đích
    /// biết ai gọi, trả lời lại @nguon trong chat riêng là Hub chuyển ngược.</summary>
    public static string RelayDraft(string fromStation, string target, string text)
        => $"[Kênh chung Hub] {fromStation} -> @{target}: {(text ?? "").Trim()}\n" +
           $"Trả lời trong chat này, ghi @{fromStation} ở đầu nếu muốn Hub chuyển ngược qua kênh chung.";

    /// <summary>Không chuyển tiếp tin Hub/Cậu/mẫu, chỉ tin trạm thật.</summary>
    public static bool IsRelayableSender(string sender)
        => Stations.IsValid(sender);

    public static ChatMessage HallMessage(string station, string text, DateTime? now = null)
    {
        var kind = text.Contains("CLAIM", StringComparison.OrdinalIgnoreCase)
            || text.Contains("biên nhận", StringComparison.OrdinalIgnoreCase) ? "claim" : "tram";
        return new ChatMessage(MuseHall.ReplyId(station, text), station, text, now ?? DateTime.Now, kind);
    }
}

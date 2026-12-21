namespace MuseHub.Core;

/// <summary>V26 ý Muse Control/EverClaw: Quan cầm lịch giao việc, mỗi trạm một khâu,
/// trạm tự họp phản biện trước khi giao, dạy skill tất cả Muse, bộ nhớ file md tại máy.</summary>
public static class Coordinator
{
    public const string MemoryNote =
        "Bộ nhớ tại máy: thư viện md Vault/ZeroMem/Bộ não 1/Bộ não 2 + data/so-loi-tram.md + trang-thai-tram.json. " +
        "Đổi tài khoản trạm vẫn nhớ vì bộ nhớ nằm ổ máy văn phòng, không gắn tài khoản Muse.";

    /// <summary>Khâu mặc định từng trạm nhà.</summary>
    public static string StageFor(string station) => station switch
    {
        "Quan" => "cầm lịch, giao việc, tổng hợp biên nhận",
        "Beacon" => "dịch GĐ1/GĐ2, tải dự phòng",
        "Ember" => "tải truyện cố định, dịch sản lượng",
        "Milo" => "ký QA độc lập, nghiệm thu",
        "Rocky" => "build TTVH/giao diện",
        "TTS" => "giọng đọc VieNeu",
        "Local" => "Hermes tại máy, script cơ học, giám sát/đôn đốc, chạm file",
        "QA/QS" => "kiểm chứng chất lượng, sổ lỗi",
        _ => "khâu theo lịch Quan giao",
    };

    /// <summary>Lịch giao việc Quan cầm: việc -> trạm/khâu/hạn/biên nhận.</summary>
    public static IReadOnlyList<string> ScheduleBoard(IEnumerable<string> stations, string? job)
    {
        var j = string.IsNullOrWhiteSpace(job) ? "(chưa có việc — nhập việc ở panel Lõi Local)" : job.Trim();
        return stations.Select(s => $"{s} · {StageFor(s)} · việc: {j} · biên nhận mã băm").ToList();
    }

    /// <summary>Họp phản biện trước giao: trạm tự cãi nhau tìm lỗi, chốt ĐẠT/ĐẠT CÓ ĐIỀU KIỆN/DỪNG.</summary>
    public static string MeetingPrompt(string? job, IEnumerable<string> stations)
    {
        var j = (job ?? "").Trim();
        if (j.Length == 0) return "";
        var seats = string.Join(", ", stations.Select(s => $"{s} ({StageFor(s)})"));
        return "@tatca HỌP PHẢN BIỆN TRƯỚC GIAO | Việc: " + j + "\n" +
               "Ghế họp: " + seats + ".\n" +
               "Mỗi trạm tự phản biện đúng khâu mình: nguồn chính đã kiểm chưa, cơ chế nền, rủi ro tiền/hướng/chất lượng cuối, điểm treo.\n" +
               "Quan cầm lịch chốt kết luận ĐẠT / ĐẠT CÓ ĐIỀU KIỆN / DỪNG kèm lý do bằng chứng, rồi mới giao việc từng khâu, chuông CLAIM 15/trượt 30/hủy 45, biên nhận mã băm. Không qua Telegram, họp thẳng sảnh Hub.";
    }

    /// <summary>Dạy skill tất cả Muse: gói chuẩn nhà gửi từng trạm, biên nhận ĐÃ NẠP.</summary>
    public static string TeachAllPrompt() =>
        "@tatca DẠY SKILL NHÀ | Nạp chuẩn: luật nhà Cậu giữ tiền/hướng/chất lượng cuối, lệnh đủ khung, " +
        "chuông CLAIM 15/trượt dự phòng 30/hủy 45, biên nhận mã băm nguồn giờ, sảnh Hub thẳng không Telegram, " +
        "thư viện md tại máy, backprop sổ lỗi, dịch truyện 3 giai đoạn Hán 0 ngoặc cân, Bee ngân sách 0 script cơ học. " +
        "Biên nhận ĐÃ NẠP kèm khối kỹ năng đã nạp.";
}

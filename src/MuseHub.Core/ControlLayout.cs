namespace MuseHub.Core;

// V23 bố cục Muse Control v2.0: thanh trên / trái Muse của bạn / giữa chat / phải task-skill / thanh dưới.
public static class ControlLayout
{
    public static readonly string[] TopTabs = { "Dự án", "Kịch bản", "Tham chiếu", "Keyframe", "Video", "QC", "Final video" };
    public static readonly string[] RightTabs = { "Xem task", "Skill", "Quản lí các Muse", "Chế độ" };
    public static string NormalizeTop(string? tab) => TopTabs.Contains(tab) ? tab! : "Dự án";
    public static string NormalizeRight(string? tab) => RightTabs.Contains(tab) ? tab! : "Skill";
    public static string TopTabNote(string? tab) => NormalizeTop(tab) switch
    {
        "Dự án" => "Dự án: sảnh chung + chat từng trạm.",
        "Kịch bản" => "Kịch bản: soạn trong sảnh, @trạm giao việc.",
        "Tham chiếu" => "Tham chiếu: thư viện Vault/ZeroMem/Bộ não khung phải.",
        "Keyframe" => "Keyframe: giao trạm Video/PA2 qua sảnh @tatca.",
        "Video" => "Video: dây chuyền video nhà, Cậu duyệt clip/nháp.",
        "QC" => "QC: Milo ghế ký, biên nhận kèm mã băm.",
        _ => "Final video: bản cuối chờ Cậu duyệt chất lượng.",
    };
    // Tiến độ thanh dưới: % trạm có phiên.
    public static int ProgressPercent(IReadOnlyDictionary<string, bool> sessions, IEnumerable<string> stations)
    {
        var list = stations.ToList();
        if (list.Count == 0) return 0;
        return (int)Math.Round(100.0 * list.Count(s => sessions.TryGetValue(s, out var h) && h) / list.Count);
    }
    public static string ProgressLine(IReadOnlyDictionary<string, bool> sessions, IEnumerable<string> stations)
    {
        var list = stations.ToList();
        var ready = list.Count(s => sessions.TryGetValue(s, out var h) && h);
        return $"Tiến độ trạm: {ProgressPercent(sessions, list)}% · {ready}/{list.Count} trạm có phiên · Muse Hub v23";
    }
    public static string StationStateLabel(bool hasSession, bool working) =>
        working ? "Đang làm — bấm để gọi dậy" : hasSession ? "Rảnh · ĐÃ ĐĂNG NHẬP" : "Ngủ (idle) — bấm để gọi dậy";
}

public static class SkillPack
{
    // Gói kỹ năng nhà dạy tất cả Muse: gửi vào chat từng trạm qua sảnh muse.ai.
    public static readonly string[] HouseSkills =
    {
        "luật nhà: chốt ý hiểu việc mới, 2 lựa chọn + 1 đề xuất, Cậu giữ tiền/hướng/chất lượng cuối",
        "lệnh đủ khung: làm gì · đụng/không đụng đâu · xong khi nào · giao lại gì · dừng khi nào",
        "chuông 15/30/45: CLAIM 15 phút, trượt dự phòng 30, tự hủy 45 báo Quản gia",
        "biên nhận kèm mã băm + nguồn + giờ đo, không bịa số, im lặng ghi rõ",
        "dịch truyện 100 chương/lô, GĐ1 cơ học 0 token, GĐ2 thuần Việt, GĐ3 biên tập, Hán sót 0, ngoặc «» cân",
        "thư viện nhà: Vault/ZeroMem/Bộ não 1/Bộ não 2, không poll Cloudflare/D1",
        "backprop truy lỗi ngược: chạy xuôi, tính sai số, truy ngược khâu sai, sửa cổng chặn, chạy lại",
        "không xoá dữ liệu, sao lưu + khôi phục trước khi sửa hệ",
    };
    public static string BuildMessage() =>
        "@tatca DẠY SKILL NHÀ: nạp gói kỹ năng nhà sau vào bộ nhớ trạm, biên nhận ĐÃ NẠP kèm mã băm: "
        + string.Join("; ", HouseSkills.Select((s, i) => $"{i + 1}. {s}")) + ".";
}

namespace MuseHub.Core;

// V48: cấu trúc Hub đơn giản kiểu Muvio + ý ShardBrowser (hồ sơ cookie riêng,
// proxy gắn từng hồ sơ, mặc định tắt) + Archify (sơ đồ liên kết) + Harness
// (cổng kiểm lỗi). Chỉ dữ kiện đã chốt trong ghi chú CAU-TRUC-HUB.md /
// KHUNG-HUB-MUVIO.md / AP-MUVIO.md; không bịa proxy, không số mẫu trình số thật.
public static class HubStructure
{
    // Điều hướng chính: giữ Tailscale/AI Local/thư viện/2 bộ não/Vault/ZeroMem
    // trong các mục Thư viện + AI Local; Kho khóa = nơi giữ khóa tại máy.
    public static readonly string[] NavSections =
    {
        "Tổng quan", "Sảnh chung", "Tài khoản Proxy", "Thư viện",
        "Dự án Video", "AI Local", "Kho khóa", "Cài đặt",
    };

    // Tài khoản Proxy: mỗi trạm 1 hồ sơ cookie riêng; proxy mặc định TẮT
    // (chưa gắn) nên luôn kèm cảnh báo rò IP của BrowserLauncher.ProxyWarning(null).
    // sessions = dữ liệu phiên thật do khung gọi truyền vào, không tự sinh số.
    public static IReadOnlyList<string> StationProfileLines(
        IEnumerable<string> stations, IReadOnlyDictionary<string, bool> sessions)
        => stations.Select(n =>
            $"{n} · hồ sơ cookie riêng · proxy chưa gắn · {BrowserLauncher.ProxyWarning(null)}"
            + $" · phiên: {(sessions.TryGetValue(n, out var h) && h ? "có phiên" : "chưa đăng nhập")}")
            .ToList();

    // Archify: các chuỗi liên kết của Hub, mỗi dòng một mạch nút -> nút.
    public static readonly string[] ArchifyLines =
    {
        "Trạm → hồ sơ cookie riêng → proxy (mặc định tắt, chưa gắn thì cảnh báo rò IP) → token",
        "Thư viện → Vault / ZeroMem / Bộ não 1 / Bộ não 2",
        "Tailscale → AI Local → Hermes / n8n",
        "Dự án Video → cảnh → prompt khóa nhân vật → Cậu duyệt → YouTube",
        "Sảnh chung → @trạm/@tatca → chat muse.ai từng trạm → biên nhận kèm mã băm",
    };

    // Harness: cổng kiểm lỗi giao diện/logic trước khi giao bản.
    public static readonly string[] HarnessChecks =
    {
        "nút có handler",
        "ID không trùng",
        "nhãn nút",
        "vùng chạm",
        "tràn ngang",
        "tương phản",
        "số mẫu ghi nhãn",
        "khôi phục nguyên trạng",
    };

    // fail > 0 -> DỪNG; warn > 0 -> ĐẠT CÓ ĐIỀU KIỆN; còn lại ĐẠT.
    public static string HarnessEvaluate(int pass, int warn, int fail)
        => fail > 0 ? "DỪNG" : warn > 0 ? "ĐẠT CÓ ĐIỀU KIỆN" : "ĐẠT";

    // Dòng hiển thị tab Harness: ghi rõ chưa chạy trên Windows thật,
    // số mẫu (nếu có) không phải số thật.
    public static IReadOnlyList<string> HarnessLines()
    {
        var lines = new List<string>
        {
            "Cổng Harness: kiểm lỗi trước khi giao bản (nút/ID/nhãn/vùng chạm/tràn ngang/tương phản/số mẫu/khôi phục).",
            "Ghi rõ: chưa chạy trên Windows thật; kết quả dưới đây là danh sách kiểm, chưa phải số đo thật; số mẫu không phải số thật.",
        };
        lines.AddRange(HarnessChecks.Select((c, i) => $"{i + 1}. {c}: chưa chạy trên Windows thật"));
        lines.Add("Kết luận cổng: ĐẠT / ĐẠT CÓ ĐIỀU KIỆN / DỪNG theo pass/warn/fail của lượt kiểm thật.");
        return lines;
    }
}

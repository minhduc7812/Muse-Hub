// Tích hợp sâu Sổ vào Hub 1.1.59 (Cậu chọn A 18:23 28/12/2026):
// một engine duy nhất cho trigger cảnh báo + chuỗi workflow Sổ, thay khung
// truy vấn cũ. Chuỗi liền mạch theo luật cứng 28/12/2026:
// Sổ gốc Hub (mốc neo vàng) → cảnh báo tự động → TTS sửa gương, đóng gói
// diff chỉ ô thay đổi → kiểm duyệt chéo (Quản chỉ định từng lượt, Milo ký
// QA khi chạm build/phát hành) → Quản + Trạm Chính đối chiếu → Cậu chốt →
// Quản ghi gốc Hub + up Drive gương → mốc neo mới, trạm tải gương mới.
// Engine chỉ ĐỌC dữ liệu đã lọc tại Hub và phát cảnh báo/việc; không tự
// sửa Sổ gốc, không gửi khách/ngân hàng. Trường thiếu (Expiry LPBank,
// NVBV/CCHT theo PGD) ghi rõ CHƯA ĐO, không suy diễn số.
namespace MuseHub.Core;

/// <summary>Một cảnh báo Sổ phát từ trigger tự động.</summary>
public sealed record SoAlert(string Band, string Kind, string RecordId,
    string Name, string Tab, string Expiry, int? Days, string Action)
{
    public string Line => Days is { } d
        ? $"[{Band}] {Name} ({Tab}) hạn {Expiry}, còn {d} ngày — {Action}"
        : $"[{Band}] {Name} ({Tab}) — {Action}";
}

/// <summary>Độ phủ đo của dữ liệu Sổ tại Hub: phần nào đo được, phần
/// nào thiếu trường nên chưa đo — ghi rõ, không lấy 0 làm kết quả.</summary>
public sealed record SoCoverage(int Total, int ExpiryMeasured,
    int ExpiryUnmeasured, int ClosedSkipped,
    IReadOnlyDictionary<string, int> ByTab,
    IReadOnlyDictionary<string, int> UnmeasuredByTab,
    bool HasNvBvField, bool HasCchtField)
{
    public string Summary =>
        $"Độ phủ: {Total} bản ghi; hạn đo được {ExpiryMeasured}, " +
        $"chưa đo hạn {ExpiryUnmeasured} (thiếu trường Expiry, chủ yếu LPBank); " +
        $"đã đóng/thanh lý bỏ qua {ClosedSkipped}; " +
        $"trường NVBV {(HasNvBvField ? "có" : "CHƯA CÓ — Điều 18/18b chưa đo được")}; " +
        $"trường CCHT {(HasCchtField ? "có" : "CHƯA CÓ — thu hồi CCHT chưa đo được")}.";
}

public static class SoWorkflowEngine
{
    /// <summary>Mốc neo vàng hiện hành: gói Sổ gốc Hub 601 bản ghi,
    /// chốt 08:09 28/12/2026. Đổi mốc phải qua Cậu chốt + biên nhận.</summary>
    public const string AnchorPkgSha256 =
        "8e3d4139a2bc3f2a1d1709f1259b41399b3bb12dee15905ce28162d2493d3980";
    public const int AnchorRecords = 601;

    /// <summary>Các chặng chuỗi workflow Sổ theo luật cứng 28/12/2026.</summary>
    public static readonly string[] Chain =
    {
        "1 Sổ gốc Hub (mốc neo vàng) → trigger cảnh báo tự động",
        "2 TTS sửa trên gương tại trạm, đóng gói diff chỉ ô thay đổi cũ→mới kèm nguồn",
        "3 Kiểm duyệt chéo: trạm do Quản chỉ định từng lượt; Milo ký QA độc lập khi chạm build/phát hành",
        "4 Quản gia + Trạm Chính đối chiếu, trình Cậu",
        "5 Cậu chốt (tiền/hướng/chất lượng cuối)",
        "6 Quản ghi gốc Hub + up Drive gương kèm sao lưu/SHA/đọc lại/nhật ký",
        "7 Mốc neo mới phát trạm, trạm tải gương mới; trạm không tự ghi gốc, không gửi thẳng khách/ngân hàng",
    };

    static bool IsClosed(SoFilteredRecord r) =>
        r.Status.Contains("thanh lý", StringComparison.OrdinalIgnoreCase)
        || r.Status.Contains("Đã bỏ khỏi Sổ", StringComparison.OrdinalIgnoreCase);

    /// <summary>Band cảnh báo hạn HĐ: quá hạn / ≤7 / ≤30 / ≤60 / ≤90 ngày.</summary>
    public static string? BandFor(int days) => days switch
    {
        < 0 => "QUA-HAN",
        <= 7 => "DO-7",
        <= 30 => "DO-30",
        <= 60 => "CAM-60",
        <= 90 => "VANG-90",
        _ => null,
    };

    static string ActionFor(string band) => band switch
    {
        "QUA-HAN" => "quá hạn: đưa việc sắp tới, xác nhận khách/gia hạn hay thanh lý, không tự soạn gửi khách.",
        "DO-7" => "đỏ ≤7 ngày: canh radar, khách xác nhận mới soạn dự thảo (phán B).",
        "DO-30" => "đỏ ≤30 ngày: chuẩn bị hồ sơ gia hạn, chờ khách xác nhận.",
        "CAM-60" => "cam ≤60 ngày: đưa báo cáo việc sắp tới, theo dõi xác nhận khách.",
        _ => "vàng ≤90 ngày: đưa radar báo cáo ngày.",
    };

    /// <summary>Trigger cảnh báo hạn trên dữ liệu thật tại Hub. Bản ghi
    /// đã thanh lý/bỏ khỏi Sổ không phát cảnh báo; bản ghi thiếu Expiry
    /// không phát cảnh báo giả mà tính vào độ phủ chưa đo.</summary>
    public static (List<SoAlert> Alerts, SoCoverage Coverage) Scan(
        IEnumerable<SoFilteredRecord> records, DateOnly today)
    {
        var alerts = new List<SoAlert>();
        var byTab = new Dictionary<string, int>();
        var unmeasuredByTab = new Dictionary<string, int>();
        int total = 0, measured = 0, unmeasured = 0, closed = 0;
        bool hasNv = false, hasCcht = false;
        foreach (var r in records)
        {
            total++;
            byTab[r.Tab] = byTab.GetValueOrDefault(r.Tab) + 1;
            foreach (var k in r.Fields.Keys)
            {
                var n = SoFilteredLogic.Norm(k);
                if (n.Contains("nvbv") || n.Contains("quan so") || n.Contains("vi tri bao ve")) hasNv = true;
                if (n.Contains("ccht") || n.Contains("cong cu")) hasCcht = true;
            }
            if (IsClosed(r)) { closed++; continue; }
            var days = r.DaysToExpiry(today);
            if (days is null)
            {
                unmeasured++;
                unmeasuredByTab[r.Tab] = unmeasuredByTab.GetValueOrDefault(r.Tab) + 1;
                continue;
            }
            measured++;
            if (BandFor(days.Value) is { } band)
                alerts.Add(new SoAlert(band, "hop-dong-het-han", r.Id, r.Name,
                    r.Tab, r.Expiry, days.Value, ActionFor(band)));
        }
        alerts.Sort((a, b) => (a.Days ?? int.MaxValue).CompareTo(b.Days ?? int.MaxValue));
        return (alerts, new SoCoverage(total, measured, unmeasured, closed,
            byTab, unmeasuredByTab, hasNv, hasCcht));
    }

    /// <summary>Điều 18/18b: mọi giảm quân số/áp tải phải kèm thu hồi
    /// CCHT tương ứng cùng hồ sơ về Kho HCM. PGD về 0 NVBV còn CCHT thu
    /// hồi hết; PGD 3 giảm dưới 3 giữ 2 cây, trả 1 cây. Trả danh sách
    /// việc thu hồi bắt buộc; rỗng khi không giảm hoặc đã đủ thu hồi.</summary>
    public static List<SoAlert> EvaluateReduction(string unit,
        int nvBefore, int nvAfter, int cchtAtUnit, int cchtToRecall)
    {
        var ra = new List<SoAlert>();
        if (nvAfter >= nvBefore) return ra;
        var reduced = nvBefore - nvAfter;
        if (nvAfter == 0 && cchtAtUnit >= 1 && cchtToRecall < cchtAtUnit)
            ra.Add(new SoAlert("DO", "pgd-0-nvbv-con-ccht", "", unit, "", "", null,
                $"PGD về 0 NVBV còn {cchtAtUnit} CCHT: thu hồi toàn bộ về kho (Điều 18/18b), hồ sơ thiếu mục thu hồi = chưa đủ, không trình duyệt."));
        else if (nvBefore == 3 && nvAfter < 3 && cchtAtUnit == 2 && cchtToRecall < 1)
            ra.Add(new SoAlert("CAM", "pgd-3-giam-duoi-3-giu-2-cay", "", unit, "", "", null,
                "PGD 3 giảm dưới 3 giữ 2 cây: trả 1 cây CCHT về kho cùng hồ sơ giảm (Điều 18/18b)."));
        else if (cchtToRecall < reduced)
            ra.Add(new SoAlert("DO", "giam-ap-tai-dieu-18", "", unit, "", "", null,
                $"Giảm {reduced} vị trí phải kèm thu hồi {reduced} CCHT đúng vị trí về Kho HCM cùng hồ sơ (Điều 18/18b); thiếu mục thu hồi = hồ sơ chưa đủ, không trình duyệt."));
        return ra;
    }

    /// <summary>Trạng thái đề xuất/diff nằm ở chặng nào của chuỗi.</summary>
    public static string StageOf(string proposalState) => proposalState switch
    {
        "pending" => Chain[2] + " → " + Chain[3],
        "approved" => Chain[5] + " → " + Chain[6],
        "rejected" => "Đã từ chối ở kiểm duyệt/Cậu chốt — quay lại TTS sửa gương, diff mới.",
        _ => "Chưa rõ trạng thái — ghi chưa kiểm.",
    };

    /// <summary>Bản tin cảnh báo liền chuỗi cho trang Sổ workflow + báo
    /// cáo việc sắp tới: mốc neo, cảnh báo thật theo band, độ phủ chưa
    /// đo, hàng diff/đề xuất theo chặng. Không số bịa.</summary>
    public static string Report(IEnumerable<SoFilteredRecord> records,
        IEnumerable<SoProposalItem> proposals, DateOnly today,
        string pkgSha256, int pkgRecords)
    {
        var (alerts, cov) = Scan(records, today);
        var props = proposals.ToList();
        var lines = new List<string>
        {
            "Chuỗi Sổ liền mạch (luật cứng 28/12/2026):",
        };
        lines.AddRange(Chain.Select(c => "  " + c));
        lines.Add(pkgSha256.Length > 0
            ? $"Mốc neo tại máy: gói Sổ Hub {pkgRecords} bản ghi, SHA-256 {pkgSha256}" +
              (pkgSha256 == AnchorPkgSha256 ? " — khớp mốc neo vàng 08:09 28/12/2026." : " — LỆCH mốc neo vàng đã chốt, cần đối chiếu trước khi sửa.")
            : "Mốc neo tại máy: chưa kiểm — chưa có gói Sổ Hub tại máy.");
        lines.Add(cov.Summary);
        lines.Add($"Trigger cảnh báo hạn HĐ 90/60/30/7/quá hạn: {alerts.Count} cảnh báo trên dữ liệu thật.");
        lines.AddRange(alerts.Select(a => "  " + a.Line));
        if (!cov.HasNvBvField || !cov.HasCchtField)
            lines.Add("Điều 18/18b giảm quân số → thu hồi CCHT: CHƯA ĐO được trên gương hiện tại (thiếu trường NVBV/CCHT theo PGD) — chờ cấp trường/module gỡ tắc qua Milo ký + Chính nghiệm thu, không kết luận 0 việc.");
        lines.Add($"Hàng diff/đề xuất: {props.Count(p => p.State == "pending")} chờ kiểm duyệt chéo/Quản+Chính trình Cậu; " +
                  $"{props.Count(p => p.State == "approved")} đã duyệt chờ ghi gốc Hub + up Drive + mốc neo mới; " +
                  $"{props.Count(p => p.State == "rejected")} đã từ chối.");
        return string.Join("\n", lines);
    }
}

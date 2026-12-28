// Module SoWorkflow — truy van lien chuoi Hub-So, bao cao ngay viec sap toi
// Tich hop sau 27/12/2026: mot chuoi duy nhat, khong gay truy van.
// TTS quan ly chinh So; Hub khong sua du lieu So goc, khong deploy.
using System.Windows;

namespace MuseHub;

public partial class MainWindow
{
    private void RunSoWorkflow_Click(object sender, RoutedEventArgs e)
    {
        var q = SoWorkflowQuery.Text.Trim();
        ReloadSo(force: true);
        var pkg = _soPkg.Status();
        var local = _soLocal.Status();
        var proposals = _soStore.VisibleFor("Quan");
        var matched = q.Length == 0 ? proposals : proposals.Where(p =>
            (p.Tab + p.Range + p.OldValue + p.NewValue + p.Source + p.Reason)
            .Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        var pending = proposals.Count(p => p.State == "pending");
        SoWorkflowResult.Text = string.Join("\n", new[]
        {
            "Chuỗi: Hub → Sổ → khách/CN/PGD → HĐ/PL → quân số/phí/CCHT → cảnh báo việc sắp tới → đề xuất → Trạm Chính tiền duyệt → Cậu chốt → cập nhật → đọc lại biên nhận.",
            $"1 Hub→Sổ: gói Sổ offline {(pkg.Exists ? $"v{pkg.Version}, mốc {pkg.MetaUpdated}, SHA-256 {pkg.Sha256}" : "chưa kiểm — chưa có kho dữ liệu Sổ offline tại máy")}.",
            $"2 khách/CN/PGD → HĐ/PL: truy vấn '{(q.Length == 0 ? "(toàn bộ)" : q)}' khớp {matched.Count}/{proposals.Count} đề xuất tại máy; chi tiết khách/HĐ/PL đọc trong Sổ Live, điểm nối dữ liệu thật chờ TTS/Quản cấp gói Sổ.",
            "3 quân số/phí/CCHT: số thật chưa đo ghi chưa kiểm — không suy diễn từ đề xuất.",
            $"4 cảnh báo việc sắp tới: {pending} đề xuất Sổ chờ kiểm duyệt, {_commandStore.PendingCount} lệnh AI chờ, {_dailyReportStore.PendingCount} báo cáo ngày chờ trình.",
            $"5 đề xuất → Trạm Chính tiền duyệt → Cậu chốt: duyệt/từ chối ở tab Kiểm duyệt Sổ; kho local {(local.Exists ? $"{local.Bytes} byte, SHA-256 {local.Sha256}" : "chưa kiểm")}.",
            "6 cập nhật → đọc lại biên nhận: sau Cậu chốt, Quản/TTS cập nhật Sổ gốc kèm sao lưu/SHA/nhật ký rồi biên nhận; Hub đọc lại bằng nút Đọc lại biên nhận.",
        });
        SoWorkflowStatus.Text = "Đã truy vấn liền chuỗi từ dữ liệu tại máy; bước thiếu dữ liệu thật ghi chưa kiểm, không nút giả.";
    }
    private void ReadSoReceipt_Click(object sender, RoutedEventArgs e)
    {
        ReloadSo(force: true);
        var decided = _soStore.VisibleFor("Quan").Where(p => p.State != "pending").ToList();
        SoWorkflowResult.Text = decided.Count == 0
            ? "Biên nhận: chưa kiểm — chưa có đề xuất Sổ đã quyết tại máy."
            : string.Join("\n", decided.Select(p =>
                $"[{p.Id}] {p.StateLabel}: tab {p.Tab} ô {p.Range}: {p.OldValue} → {p.NewValue}"));
        SoWorkflowStatus.Text = "Đã đọc lại biên nhận quyết định Sổ tại máy.";
    }
    private void RefreshUpcomingWork()
    {
        UpcomingWork.Text =
            $"Việc sắp tới: {_decisions.Count} việc chờ phán · {_commandStore.PendingCount} lệnh AI chờ · " +
            $"{_dailyReportStore.PendingCount} báo cáo ngày chờ trình · {_tasks.Count} việc phân việc · " +
            $"{_jobs.Count} việc hàng đợi. Mốc trình Cậu 07:30/12:00/20:00; số chưa đo ghi chưa kiểm.";
        VideoProductionStatus.Text = $"Sản xuất video: {_jobs.Count} việc trong Hàng đợi dùng chung.";
    }
    private void RefreshUpcomingWork_Click(object sender, RoutedEventArgs e)
    { RefreshUpcomingWork(); DailyReportStatus.Text = "Đã làm mới việc sắp tới từ dữ liệu tại máy."; }
}

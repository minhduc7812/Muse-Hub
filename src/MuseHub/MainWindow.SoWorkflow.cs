// Module SoWorkflow — tích hợp sâu Sổ 1.1.59: trigger cảnh báo tự động
// + chuỗi liền mạch mốc neo Hub → cảnh báo → TTS diff → kiểm duyệt chéo
// → Quản/Chính → Cậu chốt → ghi gốc Hub + up Drive → mốc neo mới.
// Engine duy nhất MuseHub.Core.SoWorkflowEngine; trang này chỉ hiển thị
// dữ liệu thật tại máy, thiếu trường ghi chưa đo, không nút giả.
using System.Windows;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow
{
    private void RunSoWorkflow_Click(object sender, RoutedEventArgs e)
    {
        ReloadSo(force: true);
        var (data, st) = _soFiltered.Load();
        var pkg = _soPkg.Status();
        var proposals = _soStore.VisibleFor("Quan");
        var q = SoWorkflowQuery.Text.Trim();
        var report = SoWorkflowEngine.Report(data.Records, proposals,
            DateOnly.FromDateTime(DateTime.Today),
            pkg.Exists ? pkg.Sha256 : "", st.Records);
        if (q.Length > 0)
        {
            var hits = SoFilteredLogic.Search(data.Records, q);
            report += $"\nTruy vấn '{q}': khớp {hits.Count}/{data.Records.Count} bản ghi" +
                (hits.Count == 0 ? "." : ":\n" + string.Join("\n", hits.Take(20).Select(r =>
                    $"  {r.Name} ({r.Tab}) {r.Status} hạn {(r.Expiry.Length > 0 ? r.Expiry : "chưa đo")}")));
        }
        SoWorkflowResult.Text = report;
        SoWorkflowStatus.Text = st.Exists
            ? $"Đã chạy trigger cảnh báo trên {st.Records} bản ghi thật tại máy (cập nhật {st.UpdatedAt}); phần thiếu trường ghi chưa đo."
            : "Chưa có dữ liệu Sổ tại máy — chưa kiểm, không suy diễn.";
    }
    private void ReadSoReceipt_Click(object sender, RoutedEventArgs e)
    {
        ReloadSo(force: true);
        var decided = _soStore.VisibleFor("Quan").Where(p => p.State != "pending").ToList();
        SoWorkflowResult.Text = decided.Count == 0
            ? "Biên nhận: chưa kiểm — chưa có đề xuất Sổ đã quyết tại máy."
            : string.Join("\n", decided.Select(p =>
                $"[{p.Id}] {p.StateLabel}: tab {p.Tab} ô {p.Range}: {p.OldValue} → {p.NewValue}\n  Chặng kế: {SoWorkflowEngine.StageOf(p.State)}"));
        SoWorkflowStatus.Text = "Đã đọc lại biên nhận quyết định Sổ tại máy.";
    }
    private void RefreshUpcomingWork()
    {
        var (data, _) = _soFiltered.Load();
        var (alerts, _) = SoWorkflowEngine.Scan(data.Records,
            DateOnly.FromDateTime(DateTime.Today));
        var doCount = alerts.Count(a => a.Band is "QUA-HAN" or "DO-7" or "DO-30");
        UpcomingWork.Text =
            $"Việc sắp tới: {doCount} cảnh báo Sổ đỏ/quá hạn · {_decisions.Count} việc chờ phán · {_commandStore.PendingCount} lệnh AI chờ · " +
            $"{_dailyReportStore.PendingCount} báo cáo ngày chờ trình · {_tasks.Count} việc phân việc · " +
            $"{_jobs.Count} việc hàng đợi. Mốc trình Cậu 08:00/12:00/20:00; số chưa đo ghi chưa kiểm.";
        VideoProductionStatus.Text = $"Sản xuất video: {_jobs.Count} việc trong Hàng đợi dùng chung.";
    }
    private void RefreshUpcomingWork_Click(object sender, RoutedEventArgs e)
    { RefreshUpcomingWork(); DailyReportStatus.Text = "Đã làm mới việc sắp tới từ dữ liệu tại máy."; }
}

// Module Sanh — sanh dieu phoi nhieu tram mot man hinh (Tong quan)
// Hoc cau truc y tuong sanh Multi-Muse 28/12/2026: chi hoc cau truc,
// khong copy giao dien/thuong hieu/code. Du lieu that tu store/Hub tai
// may; chua do ghi chua kiem, khong nut gia, phan cong noi Phan viec/
// Hang doi that. Giu thanh trai 8 muc, So workflow, Bao cao viec sap
// toi, San xuat video/YouTube, Tram quota proxy mot muc, dao quota,
// RAM lazy/thu khay.
using System.IO;
using System.Windows;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow
{
    /// <summary>Lam moi sanh mot man hinh tu du lieu that tai may:
    /// worker tung tram, hang viec, san pham, cho quyet, quota/token,
    /// chat tram, phan cong. So chua do ghi chua kiem.</summary>
    private void RefreshSanh()
    {
        var quotas = QuotaIsland.Merge(_quotaStore.Load(),
            Path.Combine(_paths.DataDir, "quota-hub.json"));
        var measured = quotas.Where(q => q.WeeklyPercent >= 0).ToList();
        var openTasks = _tasks.Count(t => !TaskBoard.IsDone(t.State));
        var receipts = _jobs.Count(j => j.Receipt.Length > 0);

        SanhWorkers.Text =
            $"Worker/trạm: {_rows.Count} trạm · {_pills.Count} worker con đang hiện · " +
            $"{_rows.Count(r => r.Channel == "đang chạm kênh")} trạm đang chạm kênh Tailnet · " +
            $"phiên ShardBrowser {(_shardOk ? "đang chạy" : "chưa kiểm")}. " +
            "Chi tiết từng trạm ở bảng dưới và mục Trạm · quota · proxy.";
        SanhQueue.Text =
            $"Hàng việc: {openTasks}/{_tasks.Count} việc phân việc chưa xong · " +
            $"hàng đợi {_jobs.Count} việc (đang chạy {_jobs.Count(j => j.State == "đang chạy")}, " +
            $"chờ {_jobs.Count(j => j.State == "chờ")}, lỗi {_jobs.Count(j => j.State == "lỗi")}, " +
            $"xong {_jobs.Count(j => j.State == "xong")}).";
        SanhProducts.Text =
            $"Sản phẩm: {receipts}/{_jobs.Count} việc hàng đợi đã có biên nhận · " +
            $"{_series.Count} bộ truyện/video trong Thư viện. " +
            "Sản phẩm chưa có biên nhận ghi chưa kiểm, không suy diễn đã xong.";
        SanhDecisions.Text =
            $"Chờ quyết: {_decisions.Count} việc chờ Cậu phán · " +
            $"{_commandStore.PendingCount} lệnh AI chờ · " +
            $"{_dailyReportStore.PendingCount} báo cáo ngày chờ trình. " +
            "Quyết ở mục Cần Cậu phán, kết quả ghi vào sảnh gọi đúng trạm.";
        SanhQuota.Text = measured.Count == 0
            ? "Quota/token: chưa kiểm — chưa trạm nào báo số đo tại máy; đảo quota mini ở chân thanh trái."
            : $"Quota/token: {measured.Count} trạm đã đo · " +
              string.Join(" · ", measured.Select(q =>
                  $"{q.Station} tuần còn {100 - q.WeeklyPercent}%")) +
              ". Giờ đo và bể bổ sung ở mục Trạm · quota · proxy.";
        SanhChat.Text =
            $"Chat trạm: kênh Tailnet {(_server?.Running == true ? $"mở tại {_server.BindIp}:8765" : "chưa mở")} · " +
            $"{_chatUnread.Values.Sum()} tin chưa đọc tại máy. " +
            "Mở Điều hành để chat từng trạm/điểm danh @tatca.";
        SanhAssign.Text =
            "Phân công việc: giao việc mới ở Phân việc (chọn trạm/vai), việc nặng vào Hàng đợi; " +
            "sảnh chỉ điều phối một màn hình, không tạo hàng việc riêng trùng lặp.";
        var roomCfg = LoadRoomConfig();
        SanhRoom.Text =
            $"Room nhiều trạm: lead {roomCfg.Lead} · round {roomCfg.RoundUsed}" +
            (roomCfg.RoundLimit > 0 ? $"/{roomCfg.RoundLimit}" : " (chưa đặt trần)") +
            " · rules/skills/shared memory-folder-todo/ngân sách token/editor ở Điều hành · Room.";
        RefreshHomeHero();
        SanhStatus.Text = "Đã làm mới sảnh từ dữ liệu thật tại máy; số chưa đo ghi chưa kiểm, không nút giả.";
    }
    private void RefreshSanh_Click(object sender, RoutedEventArgs e)
    { ReloadRadar(); RefreshSanh(); }
    private void SanhAssign_Click(object sender, RoutedEventArgs e)
    { ShowPage("dieu-phoi"); }
    private void SanhQueue_Click(object sender, RoutedEventArgs e)
    { ShowPage("xuong"); }
    private void SanhDecide_Click(object sender, RoutedEventArgs e)
    { ShowPage("duyet-quyen"); }
    private void SanhChat_Click(object sender, RoutedEventArgs e)
    { ShowPage("sanh-chat"); }
}

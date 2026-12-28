// Module YouTube — day chuyen San xuat video trong Thu vien, khong phong rieng
// Chung cat y tuong AutoGPT thanh kien truc sach Harness/cong cu nha 27/12/2026:
// khong cai AutoGPT goc, khong dang video that, dung chung Hang doi/Phan viec/bien nhan Video.
using System.Windows;

namespace MuseHub;

public partial class MainWindow
{
    private void RunYouTubePipeline_Click(object sender, RoutedEventArgs e)
    {
        var topic = YouTubeTopic.Text.Trim();
        var receipts = _jobs.Count(j => j.Receipt.Length > 0);
        YouTubeResult.Text = string.Join("\n", new[]
        {
            "Dây chuyền: nghiên cứu ngách → kịch bản tập → prompt/clip → thumbnail → đăng lịch → chăm sóc khán giả → số liệu tối ưu.",
            $"1 nghiên cứu ngách: chủ đề '{(topic.Length == 0 ? "(chưa nhập)" : topic)}'; việc nghiên cứu giao qua Phân việc/Hàng đợi dùng chung ({_jobs.Count} việc, {_tasks.Count} việc phân việc tại máy), không phòng YouTube rời.",
            "2 kịch bản tập → 3 prompt/clip → 4 thumbnail: sản xuất trong Sản xuất video/Truyện-Video, cổng lên Kệ và biên nhận Video dùng chung; công cụ sinh clip/thumbnail chờ cấp kèm khoá/quyền, chưa có ghi chưa kiểm.",
            "5 đăng lịch: chưa đăng video thật — chờ cấp khoá/quyền kênh YouTube và Cậu chốt lịch; Hub chỉ xếp lịch việc trong Hàng đợi.",
            "6 chăm sóc khán giả → 7 số liệu tối ưu: số liệu kênh chưa đo ghi chưa kiểm, không suy diễn; có khoá API mới đọc số thật kèm giờ đo rồi tối ưu vòng sau.",
            $"Biên nhận dùng chung: {receipts}/{_jobs.Count} việc hàng đợi đã có biên nhận tại máy.",
        });
        YouTubeStatus.Text = "Đã rà dây chuyền YouTube từ dữ liệu tại máy; chặng thiếu công cụ/khoá ghi chưa kiểm, không nút giả, không cài AutoGPT gốc.";
    }
    private void ReadYouTubeReceipt_Click(object sender, RoutedEventArgs e)
    {
        var done = _jobs.Where(j => j.Receipt.Length > 0).ToList();
        YouTubeResult.Text = done.Count == 0
            ? "Biên nhận Video: chưa kiểm — chưa có việc hàng đợi nào có biên nhận tại máy."
            : string.Join("\n", done.Select(j => $"[{j.Title}] {j.Receipt}"));
        YouTubeStatus.Text = "Đã đọc lại biên nhận Video dùng chung tại máy.";
    }
}

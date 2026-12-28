// Module LotXac — lột xác giao diện Hub 1.1.59 (Cậu lệnh "Build up
// luôn đi" 19:49 28/12/2026, mẫu mau-muse-hub-lot-xac đã duyệt):
// một hệ màu/chữ/khoảng cách duy nhất sáng + tối, trang chủ nổi bật
// Cần Cậu phán + cảnh báo Sổ đỏ từ dữ liệu thật tại máy. Chỉ đổi
// hiển thị + đọc số thật sẵn có; không chạm Sổ gốc/Drive/khóa/token,
// không nút giả, số chưa đo ghi rõ chưa đo, không SỐ MẪU như số thật.
using System.Windows;
using System.Windows.Media;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow
{
    // Bảng màu sáng/tối một thể: đổi màu brush tại chỗ nên mọi
    // StaticResource trong App.xaml/MainWindow.xaml cập nhật ngay,
    // không khởi động lại, không mất phiên/chat/WebView2 Sổ.
    private static readonly (string Key, string Dark, string Light)[] ThemePalette =
    {
        ("Bg", HubTheme.Bg, HubTheme.LightBg),
        ("Panel", HubTheme.Panel, HubTheme.LightPanel),
        ("Card", HubTheme.Card, HubTheme.LightCard),
        ("CardHover", HubTheme.CardHover, "#EAF2ED"),
        ("TextMain", HubTheme.TextMain, HubTheme.LightTextMain),
        ("TextMuted", HubTheme.TextMuted, "#5C6B62"),
        ("Accent", HubTheme.Accent, HubTheme.LightAccent),
        ("AccentSoft", HubTheme.AccentSoft, "#DDF2E5"),
        ("Line", HubTheme.Line, "#D8E2DB"),
        ("InputBg", HubTheme.InputBg, "#FFFFFF"),
        ("OnAccent", HubTheme.OnAccent, "#FFFFFF"),
        ("Danger", HubTheme.Danger, "#C0392B"),
        ("Warning", HubTheme.Warning, "#9A6B00"),
    };

    private void ApplyTheme()
    {
        foreach (var (key, dark, light) in ThemePalette)
            if (Application.Current.Resources[key] is SolidColorBrush brush)
                brush.Color = (System.Windows.Media.Color)
                    System.Windows.Media.ColorConverter.ConvertFromString(_lightTheme ? light : dark);
        NavTheme.Content = _lightTheme ? "☾  Giao diện tối" : "☀  Giao diện sáng";
    }

    private void NavTheme_Click(object sender, RoutedEventArgs e)
    {
        _lightTheme = !_lightTheme;
        var settings = Settings;
        settings.LightTheme = _lightTheme;
        settings.Save(_paths.SettingsFile);
        ApplyTheme();
        Log(_lightTheme
            ? "Giao diện sáng đã bật và nhớ bền tại máy."
            : "Giao diện tối đã bật và nhớ bền tại máy.");
    }

    /// <summary>Hero trang chủ: việc chờ Cậu phán (hộp quyết định thật)
    /// + cảnh báo Sổ đỏ/quá hạn (SoWorkflowEngine trên dữ liệu thật
    /// tại máy). Chưa có dữ liệu ghi chưa đo, không bịa số.</summary>
    private void RefreshHomeHero()
    {
        HomeDecisionCount.Text = _decisions.Count.ToString();
        HomeDecisionDetail.Text = _decisions.Count == 0
            ? $"Không có việc chờ phán trong hộp quyết định · {_commandStore.PendingCount} lệnh AI chờ · {_dailyReportStore.PendingCount} báo cáo ngày chờ trình."
            : $"{_decisions.Count} việc chờ Cậu phán, cũ nhất: {_decisions[0].Title} ({_decisions[0].Station}) · {_commandStore.PendingCount} lệnh AI chờ · {_dailyReportStore.PendingCount} báo cáo ngày chờ trình.";

        var (data, st) = _soFiltered.Load();
        if (!st.Exists || data.Records.Count == 0)
        {
            HomeSoAlertCount.Text = "—";
            HomeSoAlertDetail.Text = "Cảnh báo Sổ: chưa đo — chưa có dữ liệu Sổ tại máy, không suy diễn.";
            return;
        }
        var (alerts, cov) = SoWorkflowEngine.Scan(data.Records,
            DateOnly.FromDateTime(DateTime.Today));
        var red = alerts.Where(a => a.Band is "QUA-HAN" or "DO-7" or "DO-30").ToList();
        HomeSoAlertCount.Text = red.Count.ToString();
        HomeSoAlertDetail.Text = red.Count == 0
            ? $"Không cảnh báo đỏ/quá hạn trên {cov.Total} bản ghi thật · hạn chưa đo {cov.ExpiryUnmeasured} (thiếu Expiry, ghi rõ chưa đo)."
            : string.Join(" · ", red.Take(3).Select(a =>
                  $"{a.Name} hạn {a.Expiry} còn {a.Days} ngày")) +
              (red.Count > 3 ? $" · và {red.Count - 3} cảnh báo đỏ nữa" : "") +
              $" · hạn chưa đo {cov.ExpiryUnmeasured} bản ghi.";
    }
}

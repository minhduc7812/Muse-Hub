// Module Navigation — thanh trai 8 muc tich hop Hub-So, tab con, Ctrl+K, thu gon
// Tach tu MainWindow.xaml.cs 27/12/2026 (dung va chong va):
// giu nguyen hanh vi, chi doi vi tri code sang partial rieng.
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow
{
    // ---- Điều hướng ----
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string id) return;
        ShowPage(id);
    }
    private void NavVersion_Click(object sender, RoutedEventArgs e) => ShowPage("cai-dat");
    private void NavTray_Click(object sender, RoutedEventArgs e) => MinimizeToTray();
    private void ShowPage(string id)
    {
        var pages = new Dictionary<string, FrameworkElement>
        {
            ["tong-quan"] = Page_tong_quan, ["dieu-phoi"] = Page_dieu_phoi, ["radar-quyet-dinh"] = Page_radar_quyet_dinh, ["duyet-quyen"] = Page_duyet_quyen, ["so-da-loc"] = Page_so_da_loc, ["kiem-duyet-so"] = Page_kiem_duyet_so, ["sanh-chat"] = Page_sanh_chat, ["bao-cao-ngay"] = Page_bao_cao_ngay, ["mang-tram"] = Page_mang_tram, ["tram"] = Page_tram, ["tai-khoan"] = Page_tai_khoan, ["thu-vien"] = Page_thu_vien,
            ["bo-truyen"] = Page_bo_truyen, ["xuong"] = Page_xuong,
            ["ai-local"] = Page_ai_local, ["kho-khoa"] = Page_kho_khoa,
            ["cai-dat"] = Page_cai_dat, ["so-workflow"] = Page_so_workflow, ["san-xuat-video"] = Page_san_xuat_video, ["youtube"] = Page_youtube, ["room"] = Page_room,
        };
        foreach (var (k, v) in pages) v.Visibility = k == id ? Visibility.Visible : Visibility.Collapsed;
        // Mở trang trong nhóm đang thu (vd qua ô tìm) thì sổ nhóm đó
        // ra để Cậu thấy mình đang ở đâu; thu tay sau vẫn được.
        if (_collapsedNavGroups.Remove(HubNav.GroupIdOf(id)))
        { SaveCollapsedNavGroups(); ApplyNavState(); }
        MarkActiveNav(id);
        EnsurePageLoaded(id);
        // Ngu dong WebView2 nen khi roi trang So, danh thuc khi vao lai
        // (module SleepTabs, chung cat y Banana Browser 28/12/2026).
        OnPageShownForSleep(id);
        // Sổ nhúng thật trong Hub: chỉ khởi tạo WebView2 khi trang Sổ hiện
        // (khởi tạo lúc trang ẩn dễ trắng/lỗi rồi phải mở web ngoài).
        if (id == "so-da-loc" && !_soLiveReady) _ = InitSoLiveAsync();
        if (id == "tong-quan") RefreshSanh();
        if (id == "room") RefreshRoom();
        if (id == "tram") ReloadStationStatus();
        if (id == "bao-cao-ngay") ReloadDailyReports();
        if (id == "sanh-chat") { ScrollListToLatest(HallList); RenderChat(); }
    }

    /// <summary>Mục menu đang mở nổi nền xanh nhạt + chữ đậm để Cậu
    /// luôn biết mình đang ở đâu trong 5 nhóm.</summary>
    private static bool IsNavPageButton(Button b) =>
        b.Tag is string tag && !tag.StartsWith("nav-group:", StringComparison.Ordinal);
    private void MarkActiveNav(string id)
    {
        // Quy hoach thanh trai 27/12/2026: trang tab con sang muc cha
        var navId = id switch
        {
            "radar-quyet-dinh" => "tram",
            "xuong" or "dieu-phoi" or "room" => "sanh-chat",
            "kho-khoa" or "mang-tram" or "tai-khoan" => "tram",
            "bo-truyen" or "san-xuat-video" or "youtube" => "thu-vien",
            "kiem-duyet-so" or "so-workflow" => "so-da-loc",
            "ai-local" => "cai-dat",
            _ => id,
        };
        foreach (var b in NavPanel.Children.OfType<Button>().Where(IsNavPageButton))
        {
            bool active = (b.Tag as string) == navId;
            b.Background = active
                ? (System.Windows.Media.Brush)FindResource("AccentSoft")
                : System.Windows.Media.Brushes.Transparent;
            b.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }
    private static string Fold(string s)
    {
        var norm = s.Normalize(System.Text.NormalizationForm.FormD);
        var chars = norm.Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch)
            != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray();
        return new string(chars).Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant();
    }
    private void SaveCollapsedNavGroups()
    {
        var settings = Settings;
        settings.CollapsedNavGroups = _collapsedNavGroups.OrderBy(x => x).ToList();
        settings.Save(_paths.SettingsFile);
    }
    /// <summary>1.1.36 sổ/thu gọn nhóm menu: bấm tiêu đề nhóm ẩn/hiện
    /// các tab nhỏ trong nhóm, nhớ bền tại máy. Đang gõ tìm thì tạm
    /// sổ mọi nhóm để mục khớp không bị nhóm thu che mất; xoá tìm
    /// khôi phục đúng trạng thái thu gọn đã nhớ.</summary>
    private void NavGroup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag
            || !tag.StartsWith("nav-group:", StringComparison.Ordinal)) return;
        _collapsedNavGroups = HubNav.ToggleCollapsed(
            _collapsedNavGroups, tag["nav-group:".Length..]);
        SaveCollapsedNavGroups();
        ApplyNavState();
    }
    private void NavCollapseAll_Click(object sender, RoutedEventArgs e)
    {
        _collapsedNavGroups = _collapsedNavGroups.Count >= HubNav.Groups.Length
            ? new HashSet<string>()
            : HubNav.Groups.Select(g => g.Id).ToHashSet();
        SaveCollapsedNavGroups();
        ApplyNavState();
    }
    private void ApplyNavState()
    {
        var q = Fold(NavSearch.Text.Trim());
        var searching = q.Length > 0;
        var matchGroups = new HashSet<string>();
        foreach (var b in NavPanel.Children.OfType<Button>().Where(IsNavPageButton))
            if (!searching || Fold(b.Content?.ToString() ?? "").Contains(q))
                matchGroups.Add(HubNav.GroupIdOf((string)b.Tag!));
        string groupId = "";
        foreach (var child in NavPanel.Children)
        {
            if (child is Button h && h.Tag is string tag
                && tag.StartsWith("nav-group:", StringComparison.Ordinal))
            {
                groupId = tag["nav-group:".Length..];
                var group = HubNav.Groups.First(g => g.Id == groupId);
                var collapsed = !searching && _collapsedNavGroups.Contains(groupId);
                h.Content = (collapsed ? "▸  " : "▾  ") + groupId switch
                {
                    "khong-gian" => "ĐIỀU HÀNH", "so" => "SỔ",
                    "quan-ly" => "TRẠM", "cai-dat" => "CÀI ĐẶT",
                    _ => HubNav.HeaderLabel(group, collapsed),
                };
                h.ToolTip = collapsed
                    ? "Bấm để sổ các mục trong nhóm"
                    : "Bấm để thu gọn các mục trong nhóm";
                h.Visibility = !searching || matchGroups.Contains(groupId)
                    ? Visibility.Visible : Visibility.Collapsed;
            }
            else if (child is Button b && IsNavPageButton(b))
            {
                bool show = searching
                    ? Fold(b.Content?.ToString() ?? "").Contains(q)
                    : !_collapsedNavGroups.Contains(groupId);
                b.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
        }
        NavCollapseAll.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        NavCollapseAll.Content = _collapsedNavGroups.Count >= HubNav.Groups.Length
            ? "Sổ tất cả nhóm" : "Thu gọn tất cả nhóm";
    }
    // ---- 1.1.39 Glass Sidebar sổ ra/thu gọn (mẫu Cậu gửi 07:14) ----
    private void SetNavLabel(Button b, string label)
    {
        if (b.Tag is string tag) _navLabels[tag] = label;
        ApplySidebar();
    }
    private void NavToggle_Click(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        var settings = Settings;
        settings.SidebarCollapsed = _sidebarCollapsed;
        settings.Save(_paths.SettingsFile);
        ApplySidebar();
    }
    /// <summary>Thu gọn: cột 68 chỉ biểu tượng + tooltip tên mục, vẫn
    /// bấm được mọi mục; sổ ra: 248 đầy đủ như cũ. Chỉ đổi hiển thị.</summary>
    private void ApplySidebar()
    {
        NavColumn.Width = new GridLength(_sidebarCollapsed ? 68 : 248);
        NavToggle.Content = _sidebarCollapsed ? "›" : "‹";
        NavToggle.ToolTip = _sidebarCollapsed
            ? "Sổ thanh điều hướng ra" : "Thu gọn thanh điều hướng thành cột biểu tượng";
        var vis = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        NavTitle.Visibility = vis; NavSubtitle.Visibility = vis;
        NavSearch.Visibility = vis; NavSearchHint.Visibility = vis;
        NavCollapseAll.Visibility = _sidebarCollapsed ? Visibility.Collapsed
            : NavSearch.Text.Trim().Length > 0 ? Visibility.Collapsed : Visibility.Visible;
        NavStationSummary.Visibility = vis;
        NavQuotaMini.Visibility = vis; NavVersion.Visibility = vis;
        NavAvatar.HorizontalAlignment = _sidebarCollapsed
            ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        foreach (var child in NavPanel.Children)
        {
            if (child is Button h && h.Tag is string tag
                && tag.StartsWith("nav-group:", StringComparison.Ordinal))
            { if (_sidebarCollapsed) h.Visibility = Visibility.Collapsed; }
            else if (child is Button b && IsNavPageButton(b)
                     && _navLabels.TryGetValue((string)b.Tag!, out var label))
            {
                if (_sidebarCollapsed)
                {
                    b.Visibility = Visibility.Visible;
                    b.Content = label.Split(' ')[0];
                    b.ToolTip = label;
                    b.HorizontalContentAlignment = HorizontalAlignment.Center;
                }
                else
                {
                    b.Content = label;
                    b.HorizontalContentAlignment = HorizontalAlignment.Left;
                }
            }
        }
        if (!_sidebarCollapsed) ApplyNavState();
    }
    private void NavSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyNavState();
    private void NavSearch_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        { NavSearch.Clear(); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            var first = NavPanel.Children.OfType<Button>()
                .FirstOrDefault(b => b.Visibility == Visibility.Visible && IsNavPageButton(b));
            if (first?.Tag is string id) { ShowPage(id); NavSearch.Clear(); }
            e.Handled = true;
        }
    }
    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.K
            && (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Control) != 0)
        { if (_sidebarCollapsed) NavToggle_Click(this, e); NavSearch.Focus(); NavSearch.SelectAll(); e.Handled = true; }
    }

}

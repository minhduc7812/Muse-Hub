// Module SleepTabs — ngu dong trang WebView2 nen + trang thai song/ngu that
// Chung cat y Banana Browser 28/12/2026 (Cau phan A): chi hoc y tuong
// ngu dong tab nen dong that renderer + do cay tien trinh, khong cai
// Banana Browser, khong copy code/giao dien/thuong hieu.
// Hub hien co dung 1 trang WebView2 la So Live (SoLiveView); cac trang
// WPF native con lai khong co renderer rieng nen khong ngu dong duoc,
// ghi ro trong trang thai thay vi bia so.
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace MuseHub;

public partial class MainWindow
{
    private string _currentPageId = "";
    private bool _soSleeping;
    private string _soSleepNote = "Sổ Live chưa mở lần nào trong phiên này.";

    /// <summary>Trang thai song/ngu that cua trang WebView2 trong Hub:
    /// dem tu _soLiveReady/_soSleeping va CoreWebView2.IsSuspended,
    /// chua do RAM cay tien trinh thi ghi chua kiem.</summary>
    private void RefreshSleepTabsStatus()
    {
        bool suspended = _soLiveReady && SoLiveView.CoreWebView2 is not null
            && SoLiveView.CoreWebView2.IsSuspended;
        _soSleeping = suspended;
        int sleeping = suspended ? 1 : 0;
        int alive = _soLiveReady && !suspended ? 1 : 0;
        SleepTabsStatus.Text =
            $"Trang WebView2: {alive} đang sống / {sleeping} đang ngủ đông (tổng 1: Sổ Live). "
            + _soSleepNote
            + " Trang WPF native không có renderer riêng nên không ngủ đông. "
            + "RAM cây tiến trình: chưa kiểm — chạy do-cay-tien-trinh.ps1 trên Windows thật.";
    }

    /// <summary>Ngu dong renderer WebView2 nen that bang TrySuspendAsync:
    /// dong tien trinh renderer, giu phien/dang nhap trong thu muc
    /// webview2-so, mo lai Resume dung trang. TrySuspendAsync tra false
    /// hoac loi thi ghi ro chua ngu duoc, khong bao ngu gia.</summary>
    private async Task SleepBackgroundWebViewsAsync(string reason)
    {
        if (!_soLiveReady || SoLiveView.CoreWebView2 is null)
        {
            _soSleepNote = "Sổ Live chưa mở nên chưa có renderer để ngủ đông.";
            RefreshSleepTabsStatus();
            return;
        }
        if (SoLiveView.CoreWebView2.IsSuspended)
        {
            _soSleepNote = $"Sổ Live đang ngủ đông ({reason}).";
            RefreshSleepTabsStatus();
            return;
        }
        try
        {
            bool ok = await SoLiveView.CoreWebView2.TrySuspendAsync();
            _soSleepNote = ok
                ? $"Sổ Live đã ngủ đông thật ({reason}) lúc {DateTime.Now:HH:mm:ss}, phiên giữ nguyên, mở lại trang Sổ là đánh thức."
                : $"Sổ Live chưa ngủ đông được ({reason}): WebView2 từ chối suspend, renderer vẫn sống.";
            Log(_soSleepNote);
        }
        catch (Exception ex)
        {
            _soSleepNote = $"Sổ Live chưa ngủ đông được ({reason}): {ex.Message}";
            Log(_soSleepNote);
        }
        RefreshSleepTabsStatus();
    }

    /// <summary>Danh thuc So Live: Resume renderer da suspend, trang va
    /// phien giu nguyen; chua mo lan nao thi de InitSoLiveAsync lo.</summary>
    private void WakeSoLive()
    {
        if (_soLiveReady && SoLiveView.CoreWebView2 is not null
            && SoLiveView.CoreWebView2.IsSuspended)
        {
            SoLiveView.CoreWebView2.Resume();
            _soSleepNote = $"Sổ Live đã đánh thức lúc {DateTime.Now:HH:mm:ss}, renderer sống lại đúng trang/phiên cũ.";
            Log(_soSleepNote);
        }
        RefreshSleepTabsStatus();
    }

    /// <summary>Chuyen trang: roi trang So thi ngu dong renderer nen,
    /// vao trang So thi danh thuc truoc khi hien.</summary>
    private void OnPageShownForSleep(string id)
    {
        _currentPageId = id;
        if (id == "so-da-loc") WakeSoLive();
        else _ = SleepBackgroundWebViewsAsync("rời trang Sổ");
    }

    /// <summary>An/thu khay: ngu dong renderer nen; hien lai ma dang o
    /// trang So thi danh thuc, dang o trang khac giu nguyen ngu.</summary>
    private void OnPowerModeForSleep(bool hidden)
    {
        if (hidden) _ = SleepBackgroundWebViewsAsync("thu khay/ẩn cửa sổ");
        else if (_currentPageId == "so-da-loc") WakeSoLive();
        else RefreshSleepTabsStatus();
    }

    private async void SleepTabs_Click(object sender, RoutedEventArgs e) =>
        await SleepBackgroundWebViewsAsync("bấm nút Ngủ đông trang nền");

    private void WakeTabs_Click(object sender, RoutedEventArgs e)
    {
        if (!_soLiveReady) { _ = InitSoLiveAsync(); return; }
        WakeSoLive();
    }
}

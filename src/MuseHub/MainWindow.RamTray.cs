// Module RamTray — lazy trang, bam dup mo hien cua so, thu nho/dong thu khay, ngu dong WebView2 tab nen,
// an giam nhip, TrimMemory; khoi phuc khi mo lai trang So/cua so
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
    /// <summary>Lazy RAM: chi nap noi dung nang khi trang mo lan dau.
    /// WebView2 So da lazy san (InitSoLiveAsync khi trang So hien).</summary>
    private void EnsurePageLoaded(string id)
    {
        if (!_lazyLoaded.Add(id)) return;
        switch (id)
        {
            case "sanh-chat":
                BuildStationChatTabs();
                foreach (var m in new ChatStore(_paths.HallFile).Load())
                {
                    HallList.Items.Add(HallSources.Format(m.Sender, null, m.Text, m.Source, m.Kind));
                    SeedChatHistory(m.Sender, m.Text);
                }
                break;
            case "ai-local": ReloadStartupCards(); break;
            case "room": RefreshRoom(); break;
            case "kho-khoa": RefreshKeys(); break;
            case "so-da-loc": case "kiem-duyet-so": case "so-workflow": ReloadSo(force: true); break;
            case "duyet-quyen": case "radar-quyet-dinh": ReloadApprovals(force: true); break;
            case "bao-cao-ngay": ReloadDailyReports(); RefreshUpcomingWork(); break;
            case "thu-vien": case "bo-truyen": case "san-xuat-video": case "youtube":
                ArchifyList.ItemsSource = ArchifyMap.Links.Select(l => $"{l.From} → {l.To}").ToList();
                break;
        }
    }

    /// <summary>An/thu nho/thu khay: giam nhip quet quota/nhip tim,
    /// dung quet nen khong can, nha bo nho; hien lai khoi phuc nhip
    /// thuong + quet ngay mot luot.</summary>
    private void ApplyPowerMode()
    {
        bool hidden = !IsVisible || WindowState == WindowState.Minimized;
        if (hidden == _lowPower) return;
        _lowPower = hidden;
        _statusTimer.Interval = hidden ? StatusIntervalHidden : StatusIntervalVisible;
        _updateTimer.Interval = hidden ? UpdateIntervalHidden : UpdateIntervalVisible;
        if (hidden)
        {
            _ = SuspendSoLiveAsync();
            TrimMemory();
        }
        else
        {
            if (_currentPageId == "so-da-loc") ResumeSoLive();
            _ = RefreshStatusAsync();
        }
    }

    private bool _reallyExit;

    /// <summary>Bam dup mo Hub thi hien cua so ngay (sua 1.1.59 sau khi
    /// 1.1.56 thu khay ngay lam Cau tuong khong cai duoc). Icon khay van co
    /// san; chi thu khay khi thu nho/dong cua so hoac bam nut thu khay.
    /// Mo lai lan hai qua SingleInstance dua cua so len truoc.</summary>
    public void StartVisible()
    {
        EnsureTrayIcon();
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ApplyPowerMode();
        Activate();
        Focus();
        Log("Muse Hub 1.1.59 đã mở — thu nhỏ hoặc đóng cửa sổ sẽ thu khay để ăn RAM ít.");
    }

    /// <summary>Thu nho bang nut [-] thi thu khay thay vi nam taskbar.</summary>
    private void OnWindowStateChanged()
    {
        if (WindowState == WindowState.Minimized)
        {
            MinimizeToTray();
            return;
        }
        ApplyPowerMode();
    }

    /// <summary>Dong bang nut [X] thi thu khay, Hub van chay; chi thoat
    /// that qua menu khay Thoat (_reallyExit).</summary>
    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_reallyExit) return;
        e.Cancel = true;
        MinimizeToTray();
    }

    /// <summary>Ngu dong tab nen WebView2 So: an control truoc (dieu kien
    /// TrySuspendAsync), renderer dung + nha RAM; loi/thieu Core thi giu
    /// nguyen trang, khong Dispose (tranh mat trang thai/form dang dien).
    /// Chi Dispose khi thoat that (DisposeSoLive).</summary>
    private async Task SuspendSoLiveAsync()
    {
        if (!_soLiveReady || _soLiveSuspended || _soLiveSuspending) return;
        if (SoLiveView.CoreWebView2 is null) return;
        _soLiveSuspending = true;
        try
        {
            SoLiveView.Visibility = Visibility.Collapsed;
            _soLiveSuspended = await SoLiveView.CoreWebView2.TrySuspendAsync();
            if (_soLiveSuspended)
                SoLiveStatus.Text = "Sổ Live đang ngủ đông giảm RAM — mở lại mục Sổ để khôi phục đúng trang.";
        }
        catch
        {
            // Runtime cu/khong ho tro suspend: giu WebView song, chi an trang;
            // khong danh dau suspended de lan mo lai khong Resume nham.
            _soLiveSuspended = false;
        }
        finally { _soLiveSuspending = false; }
    }

    /// <summary>Mo lai muc So/cua so: Resume renderer truoc khi hien control.</summary>
    private void ResumeSoLive()
    {
        if (!_soLiveReady) return;
        try
        {
            if (_soLiveSuspended) SoLiveView.CoreWebView2?.Resume();
        }
        catch { /* Resume loi: trang van hien, nut Tai lai So khoi tao lai */ }
        _soLiveSuspended = false;
        SoLiveView.Visibility = Visibility.Visible;
    }

    /// <summary>Thoat that tu menu khay: giai phong WebView2 truoc Close.</summary>
    private void DisposeSoLive()
    {
        try { SoLiveView.Dispose(); } catch { }
        _soLiveReady = false;
        _soLiveSuspended = false;
    }

    [System.Runtime.InteropServices.DllImport("psapi.dll")]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);
    private static void TrimMemory()
    {
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
        GC.WaitForPendingFinalizers();
        try { EmptyWorkingSet(Process.GetCurrentProcess().Handle); } catch { /* may khong ho tro: bo qua */ }
    }

    /// <summary>Thu khay: an cua so, icon khay nhay dup/menu de mo lai;
    /// vao che do an giam nhip + nha bo nho qua ApplyPowerMode.</summary>
    private void MinimizeToTray()
    {
        EnsureTrayIcon();
        Hide();
        ApplyPowerMode();
    }
    private void EnsureTrayIcon()
    {
        if (_tray is not null) { _tray.Visible = true; return; }
        _tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadHubTrayIcon(),
            Visible = true,
            Text = "Muse Hub — nháy đúp để mở",
        };
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Mở Muse Hub", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Thoát", null, (_, _) => { _reallyExit = true; _tray.Visible = false; DisposeSoLive(); Close(); });
        _tray.ContextMenuStrip = menu;
    }

    /// <summary>Icon khay mau B Sanh 8 tram nen toi (duyet 28/12/2026):
    /// lay icon nhung exe (ApplicationIcon = Assets/hub.ico, du 7 co
    /// 16..256) de Windows chon co nho ro net cho tray/taskbar;
    /// loi/thieu thi fallback icon he thong, khong vo khoi dong.</summary>
    private static System.Drawing.Icon LoadHubTrayIcon()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
            {
                var icon = System.Drawing.Icon.ExtractAssociatedIcon(exe);
                if (icon is not null) return icon;
            }
        }
        catch { /* fallback duoi */ }
        return System.Drawing.SystemIcons.Application;
    }
    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ApplyPowerMode();
        BringHubToFront();
    }

}

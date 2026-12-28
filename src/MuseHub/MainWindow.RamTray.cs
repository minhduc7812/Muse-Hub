// Module RamTray — lazy trang/WebView, an giam nhip, thu khay TrimMemory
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
        // Thu khay/an: ngu dong renderer WebView2 nen that (SleepTabs);
        // hien lai o trang So thi danh thuc, trang khac giu ngu.
        OnPowerModeForSleep(hidden);
        if (hidden) TrimMemory();
        else _ = RefreshStatusAsync();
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
            Icon = System.Drawing.SystemIcons.Application,
            Visible = true,
            Text = "Muse Hub",
        };
        _tray.DoubleClick += (_, _) => RestoreFromTray();
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Mở Muse Hub", null, (_, _) => RestoreFromTray());
        menu.Items.Add("Thoát", null, (_, _) => { _tray.Visible = false; Close(); });
        _tray.ContextMenuStrip = menu;
    }
    private void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ApplyPowerMode();
        BringHubToFront();
    }

}

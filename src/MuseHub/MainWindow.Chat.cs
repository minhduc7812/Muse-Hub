// Module Chat — kenh Tailnet, sanh, chat tram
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
    // ---- Kênh Tailscale 8765 ----
    private static IEnumerable<string?> LocalIps() => NetworkInterface.GetAllNetworkInterfaces()
        .SelectMany(n => n.GetIPProperties().UnicastAddresses)
        .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
        .Select(a => (string?)a.Address.ToString());
    private void StartChannel()
    {
        try
        {
            var bind = TailscaleHall.ChooseBindIp(LocalIps());
            _server = new TailscaleHallServer(_hallStore, _channelToken, OnChannelMessage, _registry,
                new LibraryGate(() => LibraryRoot, _hallStore), _pairing,
                st => Dispatcher.Invoke(() => Log($"Trạm {st} xin ghép vào Hub qua Tailnet. Vào Kho khóa bấm Duyệt ghép trạm đang chờ.")),
                _taskStore,
                (t, kind) => Dispatcher.Invoke(() => { ReloadTasks(); Log($"{kind} [{t.Id}] {t.Station}: {t.Title} → {t.State}."); }),
                _approvalStore,
                (a, kind) => Dispatcher.Invoke(() => { ReloadApprovals(force: true);
                    Log(kind == "XIN-DUYET"
                        ? $"XIN-DUYET [{a.Id}] {a.Station}: {a.Title} — vào trang Duyệt quyền bấm quyết."
                        : $"DUYET-QUYEN [{a.Id}] {a.Station}: {a.StateLabel} — {a.Title}."); }),
                _soStore,
                (a, kind) => Dispatcher.Invoke(() => { ReloadSo(force: true);
                    Log(kind == "SO-DE-XUAT"
                        ? $"SO-DE-XUAT [{a.Id}] {a.Station}: tab {a.Tab} ô {a.Range} — AI Local vào trang Kiểm duyệt Sổ quyết."
                        : $"SO-KIEM-DUYET [{a.Id}] {a.Station}: {a.StateLabel} — tab {a.Tab} ô {a.Range}."); }),
                _soLocal, _soFiltered, _soPkg,
                _runStore,
                (r, kind) => Dispatcher.Invoke(() => { ReloadRadar();
                    Log($"{kind} [{r.RunId}] {r.Station}: {r.Title} → {r.StateLabel}."); }),
                _quotaStore, _errorStore, _commandStore,
                (c, kind) => Dispatcher.Invoke(() => { ReloadRadar();
                    if (kind == "XIN-DUYET-LENH")
                        NotifyWindows("Lệnh AI chờ Cậu duyệt",
                            $"{c.Station}: {c.Title} — vào Radar & Quyết định bấm Duyệt/Từ chối.");
                    else Log($"DUYET-LENH [{c.Id}] {c.Station}: {c.StateLabel} — {c.Title}."); }),
                _bridgeStore, _eventStore, _dailyReportStore,
                (r, kind) => Dispatcher.Invoke(() => { ReloadDailyReports();
                    Log(kind == "BAO-CAO-NGAY"
                        ? $"BAO-CAO-NGAY [{r.Id}] {r.SourceStation} {r.Date} {r.Slot}: {r.Title} — vào tab Báo cáo ngày trình Cậu."
                        : $"BAO-CAO-NGAY [{r.Id}] đã trình Cậu: {r.Title}.");
                    if (kind == "BAO-CAO-NGAY")
                        NotifyWindows("Báo cáo ngày chờ trình Cậu",
                            $"{r.Date} {r.Slot} · {r.Title} — mở tab Báo cáo ngày trong Hub.");
                }));
            _server.Start(bind);
            Log(TailscaleHall.Describe(bind.ToString(), true));
        }
        catch (Exception ex) { Log("Kênh 8765 chưa mở: " + ex.Message); }
    }
    private System.Windows.Forms.NotifyIcon? _tray;

    /// <summary>Thông báo Windows (bong bóng khay hệ thống) cho báo
    /// cáo Sổ ngày/đồng bộ Sổ; trong Hub tin vẫn hiện ở sảnh + Log.</summary>
    private void NotifyWindows(string title, string text)
    {
        Dispatcher.Invoke(() =>
        {
            EnsureTrayIcon();
            _tray.ShowBalloonTip(10000, title,
                text.Length > 240 ? text[..240] : text,
                System.Windows.Forms.ToolTipIcon.Info);
            Log(title + " — " + text);
        });
    }

    private void OnChannelMessage(TailMessage m)
    {
        // Lưu bền sảnh kèm nguồn (muse-network/tailscale) để mở lại còn thấy.
        new ChatStore(_paths.HallFile).Append(m.Sender, m.Text, m.Kind, m.Source);
        Dispatcher.Invoke(() => HallList.Items.Add(
            HallSources.Format(m.Sender, m.Target, m.Text, m.Source, m.Kind)));
        RouteToChatWindows(m.Sender, m.Target, m.Text);
        if (m.Kind == "so-giam-sat")
            NotifyWindows("Báo cáo Sổ ngày — AI Local", m.Text.Split('\n')[0]);
        else if (m.Kind == "so-pkg")
            NotifyWindows("Sổ trong Hub đã đồng bộ", m.Text);
    }
    private void OnBridgeReply(TailMessage m)
    {
        Dispatcher.Invoke(() =>
            HallList.Items.Add(HallSources.Format(m.Sender, m.Target, m.Text, m.Source, m.Kind)));
        new ChatStore(_paths.HallFile).Append(m.Sender, m.Text, "tram", m.Source);
        RouteToChatWindows(m.Sender, m.Target, m.Text);
    }
    /// <summary>Định tuyến một tin sảnh vào cửa sổ chat trạm tương ứng;
    /// sảnh chung vẫn hiện tin như cũ (nơi gọi tự thêm HallList).</summary>
    private void RouteToChatWindows(string sender, string? target, string text)
    {
        foreach (var st in ChatStationRoute.Stations)
            if (ChatStationRoute.IsForStation(st, sender, target))
            {
                var line = sender == st ? $"{st}: {text}" : $"{sender} → {st}: {text}";
                Dispatcher.Invoke(() => AppendChat(st, line, incoming: sender == st));
            }
    }
    /// <summary>Nạp lại lịch sử cửa sổ trạm từ file sảnh khi mở Hub:
    /// tin trạm gửi vào cửa sổ trạm đó; tin Cậu mở đầu "@Trạm" vào cửa sổ trạm đích.</summary>
    private void SeedChatHistory(string sender, string text)
    {
        if (ChatStationRoute.Stations.Contains(sender))
        { AppendChat(sender, $"{sender}: {text}"); return; }
        if (sender is "Cậu" or "Cau" or "Quan")
            foreach (var st in ChatStationRoute.Stations)
                if (text.StartsWith("@" + st + " ") || text.StartsWith("@" + st + ":"))
                    AppendChat(st, $"{sender} → {st}: {text[(st.Length + 1)..].TrimStart(' ', ':')}");
    }
    /// <summary>Cầu Muse Network: lệnh đích danh trạm đã nối vào hàng
    /// đợi bền kèm seq sảnh; Quản gia đọc /bridge/pending bằng khóa Quan,
    /// gửi connection chính chủ, ghi ngược /bridge/sent + /bridge/receipt
    /// vào đúng khung chat trạm. Trạm đang làm/reset/ngủ lệnh vẫn nằm hàng.</summary>
    private int EnqueueBridge(IEnumerable<string> targets, long seq, string idPrefix, string text)
    {
        var queued = 0;
        foreach (var target in targets)
            if (_bridgeStore.Enqueue(idPrefix + "-" + target, seq, target, text).Added)
                queued++;
        return queued;
    }
    private async Task DispatchBridgeAsync(string sender, List<string> targets, string draft)
    {
        var report = await _bridge.DispatchAsync(sender, targets, draft);
        Dispatcher.Invoke(() => HallStatus.Text =
            report.Summary + " Trả lời ổn định của trạm hiện sảnh + đồng bộ 8765.");
    }
    private void ConnectTailnet_Click(object sender, RoutedEventArgs e)
    {
        StartChannel();
        _ = RefreshStatusAsync();
        MessageBox.Show(_server?.Running == true
            ? $"Kênh chung mở tại http://{_server.BindIp}:8765/ (chỉ tailnet/loopback). " +
              "Trạm chạm kênh khi gửi/presence bằng khóa riêng; chưa chạm ghi chưa chạm, không bịa."
            : "Kênh 8765 chưa mở được. Kiểm Tailscale đã đăng nhập và cổng 8765 không bị chiếm.");
    }
    private void CopyChannel_Click(object sender, RoutedEventArgs e)
    {
        var ip = _server?.BindIp ?? "127.0.0.1";
        Clipboard.SetText(TailscaleHall.ClipboardText(ip, _channelToken));
        Log("Đã chép địa chỉ + khóa kênh vào clipboard (không hiện khóa trên giao diện).");
    }
    private void InstallTailscale_Click(object sender, RoutedEventArgs e)
    {
        var exe = TailscaleSetup.FindExe(File.Exists);
        if (exe is null)
        {
            Process.Start(new ProcessStartInfo(TailscaleSetup.OfficialInstallerUrl)
                { UseShellExecute = true });
            MessageBox.Show("Chưa thấy Tailscale. Đã mở trang bộ cài chính thức; cài xong bấm lại nút này.");
            return;
        }
        Process.Start(new ProcessStartInfo(exe, TailscaleSetup.UpArgs) { UseShellExecute = true });
        MessageBox.Show(TailscaleSetup.LoginInstruction);
    }

    // ---- Sảnh ----
    private void Chip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string chip)
        { HallInput.Text = chip + HallInput.Text; HallInput.Focus(); }
    }
    private async void SendHall_Click(object sender, RoutedEventArgs e) => await SendHall(HallInput.Text);
    private async void HallInput_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter &&
            (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
        { e.Handled = true; await SendHall(HallInput.Text); }
    }
    private async void RollCall_Click(object sender, RoutedEventArgs e) =>
        await SendHall("@tatca alo, trạm điểm danh qua kênh chung Hub.");
    private async Task SendHall(string text)
    {
        var plan = HallQueue.PlanSend(text);
        if (!plan.CanDispatch)
        {
            HallStatus.Text = "Thiếu đích @trạm/@tatca hoặc thiếu nội dung.";
            ShowPage("sanh-chat"); return;
        }
        var targets = plan.Targets.Where(t =>
            _rows.FirstOrDefault(r => r.Station == t)?.Enabled != false).ToList();
        var (msg, added) = _hallStore.Add("Cậu", string.Join(",", targets), plan.Draft,
            "cho-quan-chuyen", "local", Guid.NewGuid().ToString("N"));
        var queuedBridge = added ? EnqueueBridge(targets, msg.Seq, msg.Id, plan.Draft) : 0;
        var touched = targets.Count(t => _registry.IsOnline(t));
        HallList.Items.Add(HallSources.Format("Cậu", string.Join(",", targets), plan.Draft, "local", "cho-quan-chuyen"));
        if (added) RouteToChatWindows("Cậu", string.Join(",", targets), plan.Draft);
        new ChatStore(_paths.HallFile).Append("Cậu", text, "cho-quan-chuyen", "local");
        HallStatus.Text = added
            ? $"Đã ghi sảnh seq {msg.Seq} đích danh {string.Join(", ", targets)}; {queuedBridge} lệnh vào hàng cầu Muse Network chờ Quan chuyển (gọi bất kể trạng thái trạm), còn lại bộ canh/Tailnet nhận trong Hub, không mở web. Trạm đang chạm kênh {touched}/{targets.Count}."
            : "Tin trùng, bỏ qua.";
        HallInput.Clear(); ShowPage("sanh-chat");
    }
    // Lệnh Muse Network: ghi sảnh cờ chờ Quan chuyển; Quản gia đọc qua
    // 8765 (khóa Quan thấy tất cả) rồi phát qua Muse Network, biên nhận
    // trạm quay về sảnh bằng relay source=muse-network.
    private void SendViaQuan_Click(object sender, RoutedEventArgs e)
    {
        var plan = HallQueue.PlanSend(NetworkCommandInput.Text);
        if (!plan.CanDispatch)
        {
            NetworkCommandStatus.Text = "Thiếu đích @trạm/@tatca hoặc thiếu nội dung lệnh.";
            return;
        }
        foreach (var target in plan.Targets)
        {
            var (msg, added) = _hallStore.Add("Cậu", target, plan.Draft,
                "cho-quan-chuyen", "local", Guid.NewGuid().ToString("N"));
            if (!added) continue;
            EnqueueBridge(new[] { target }, msg.Seq, msg.Id, plan.Draft);
            new ChatStore(_paths.HallFile).Append("Cậu", $"@{target} {plan.Draft}",
                "cho-quan-chuyen", "local");
            HallList.Items.Add(HallSources.Format("Cậu", target, plan.Draft,
                "local", "cho-quan-chuyen"));
            RouteToChatWindows("Cậu", target, plan.Draft);
        }
        NetworkCommandStatus.Text =
            $"Đã ghi sảnh + hàng cầu Muse Network chờ Quan chuyển tới {string.Join(", ", plan.Targets)}; biên nhận ghi ngược khung chat trạm.";
        NetworkCommandInput.Clear();
        ShowPage("sanh-chat");
    }
    private void ClearHall_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show("Xoá lịch sử sảnh tại máy này? File sảnh local bị xoá thật.",
                "Xác nhận", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        var f = _paths.HallFile;
        if (File.Exists(f)) File.Delete(f);
        HallList.Items.Clear(); HallStatus.Text = "Đã xoá lịch sử sảnh tại máy.";
    }


    /// <summary>Đưa cửa sổ Hub lên trước sau khi hồ sơ ShardBrowser mở/thu nhỏ.</summary>
    private void BringHubToFront() => Dispatcher.Invoke(() =>
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        ApplyPowerMode();
        Topmost = true; Activate(); Focus(); Topmost = false;
    });

    // ---- Chat trạm qua ShardBrowser (1.1.5) ----
    // 1.1.45: dựng cửa sổ chat riêng từng trạm (tab + ListBox riêng),
    // lịch sử mỗi trạm tách hẳn, badge chưa đọc trên tiêu đề tab.
    private void BuildStationChatTabs()
    {
        foreach (var w in StationChatWindows.Build())
        {
            var list = new ListBox
            {
                Background = (System.Windows.Media.Brush)FindResource("Panel"),
                Foreground = (System.Windows.Media.Brush)FindResource("TextMain"),
            };
            System.Windows.Controls.ScrollViewer.SetHorizontalScrollBarVisibility(
                list, System.Windows.Controls.ScrollBarVisibility.Disabled);
            var tab = new TabItem { Header = w.Label, Tag = w.Station, Content = list };
            _chatLists[w.Station] = list; _chatTabs[w.Station] = tab;
            StationChatTabs.Items.Add(tab);
        }
        OpenChatWindow(_chatStation);
    }
    private void StationChatTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (StationChatTabs.SelectedItem is TabItem tab && tab.Tag is string st
            && st != _chatStation) OpenChatWindow(st);
    }
    /// <summary>Mở cửa sổ chat của trạm: chọn đúng tab riêng, xoá
    /// badge chưa đọc của trạm đó, không mở web ngoài.</summary>
    private void OpenChatWindow(string station)
    {
        var st = StationDesk.OpenTarget(station);
        if (st.Length == 0) return;
        _chatStation = st; _chatUnread[st] = 0;
        if (_chatTabs.TryGetValue(st, out var tab))
            StationChatTabs.SelectedItem = tab;
        RenderChat();
    }
    private void RefreshChatWindowHeaders()
    {
        foreach (var w in StationChatWindows.Build(_chatUnread, _chatLastEventSeq))
            if (_chatTabs.TryGetValue(w.Station, out var tab))
                tab.Header = w.Label;
    }
    /// <summary>Realtime: nghe hàng sự kiện đẩy bằng long-poll trong
    /// tiến trình (WaitSince tối đa 25 giây, có sự kiện thức ngay),
    /// badge đúng cửa sổ trạm chủ sự kiện + dòng trạng thái.</summary>
    private async Task WatchChatEventsAsync()
    {
        var cursor = _eventStore.LatestSeq;
        while (true)
        {
            // An/thu khay: gian long-poll, khong quet nen lien tuc
            if (_lowPower) await Task.Delay(TimeSpan.FromSeconds(30));
            List<HubEvent> items;
            try { items = await Task.Run(() => _eventStore.WaitSince(cursor, 25)); }
            catch { await Task.Delay(5000); continue; }
            foreach (var e in items)
            {
                cursor = Math.Max(cursor, e.Seq);
                Dispatcher.Invoke(() =>
                {
                    if (StationChatWindows.IsEventFor(e.Station, e))
                    {
                        _chatLastEventSeq[e.Station] = e.Seq;
                        _chatUnread[e.Station] = StationChatWindows.NextUnread(
                            _chatUnread.GetValueOrDefault(e.Station),
                            e.Station == _chatStation, isIncoming: true);
                    }
                    ChatRealtimeStatus.Text = StationChatWindows.RealtimeNote +
                        $" Sự kiện gần nhất {e.Label}";
                    RefreshChatWindowHeaders();
                });
            }
        }
    }
    // 1.1.44 Desk trạm (chưng cất Muse Desk): bảng hồ sơ từ hàng
    // trạm thật; bấm thẻ mở khung chat trạm đó ngay trong Hub,
    // đường gửi giữ cầu Muse Network qua Quan/sảnh Hub.
    private void RefreshDesk()
    {
        var cards = StationDesk.Build(_rows);
        DeskCards.ItemsSource = cards;
        DeskStatus.Text = StationDesk.CoreKeepsSessionNote +
            $" Bảng hồ sơ: {cards.Count} trạm, bấm thẻ mở khung chat trong Hub.";
    }
    private void DeskCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string tag) return;
        var st = StationDesk.OpenTarget(tag);
        if (st.Length == 0) return;
        OpenChatWindow(st); ShowPage("sanh-chat");
        SanhChatTabs.SelectedIndex = 1;
        ChatInput.Focus();
    }
    /// <summary>1.1.51: mở/chuyển tab chat luôn cuộn tới tin mới
    /// nhất. Chờ layout xong (tab vừa hiện ListBox chưa đo) rồi mới
    /// ScrollIntoView mục cuối + ScrollToEnd, tránh đứng ở lịch sử cũ.</summary>
    private void ScrollListToLatest(ListBox list)
    {
        if (list.Items.Count == 0) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (list.Items.Count == 0) return;
            list.UpdateLayout();
            list.ScrollIntoView(list.Items[^1]);
            list.UpdateLayout();
            var sv = FindScrollViewer(list);
            sv?.ScrollToEnd();
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }
    private static System.Windows.Controls.ScrollViewer? FindScrollViewer(
        System.Windows.DependencyObject root)
    {
        if (root is System.Windows.Controls.ScrollViewer sv) return sv;
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindScrollViewer(
                System.Windows.Media.VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        return null;
    }
    private void RenderChat()
    {
        ChatStationStatus.Text = MuseNetworkBridgeStore.IsBridgeStation(_chatStation)
            ? $"Cửa sổ chat: {_chatStation} · cầu Muse Network qua Quan (hàng đợi bền seq), CDP ShardBrowser chỉ dự phòng"
            : $"Cửa sổ chat: {_chatStation} · qua sảnh Hub/bộ canh, không mở web";
        RefreshChatWindowHeaders();
        if (_chatLists.TryGetValue(_chatStation, out var list)
            && _chatHistory.TryGetValue(_chatStation, out var lines)
            && list.Items.Count != lines.Count)
        {
            list.Items.Clear();
            foreach (var l in lines) list.Items.Add(l);
        }
        if (_chatLists.TryGetValue(_chatStation, out var current))
            ScrollListToLatest(current);
    }
    private int AppendChat(string station, string line, bool incoming = false)
    {
        if (!_chatHistory.TryGetValue(station, out var lines)) _chatHistory[station] = lines = new();
        lines.Add(line);
        // Tin hiện ngay trong cửa sổ riêng của trạm kể cả khi tab
        // chưa mở; trạm gửi tới cửa sổ chưa mở thì badge chưa đọc.
        if (_chatLists.TryGetValue(station, out var list))
        { list.Items.Add(line); ScrollListToLatest(list); }
        _chatUnread[station] = StationChatWindows.NextUnread(
            _chatUnread.GetValueOrDefault(station),
            station == _chatStation, incoming);
        RefreshChatWindowHeaders();
        return lines.Count - 1;
    }
    private void ChatInput_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Danh sách "/" đang mở: Enter chèn mục đã chọn, Esc đóng,
        // mũi tên lên/xuống chọn mục — không gửi nhầm lệnh dở.
        if (SlashList.Visibility == Visibility.Visible)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            { e.Handled = true; ApplySlashSelection(); return; }
            if (e.Key == System.Windows.Input.Key.Escape)
            { e.Handled = true; SlashList.Visibility = Visibility.Collapsed; return; }
            if (e.Key == System.Windows.Input.Key.Down && SlashList.SelectedIndex < SlashList.Items.Count - 1)
            { e.Handled = true; SlashList.SelectedIndex++; return; }
            if (e.Key == System.Windows.Input.Key.Up && SlashList.SelectedIndex > 0)
            { e.Handled = true; SlashList.SelectedIndex--; return; }
        }
        if (e.Key == System.Windows.Input.Key.Enter &&
            (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) == 0)
        { e.Handled = true; ChatSend_Click(sender, e); }
    }
    private void ChatSend_Click(object sender, RoutedEventArgs e)
    {
        var text = ChatInput.Text.Trim(); if (text.Length == 0) return;
        var station = _chatStation; ChatInput.Clear();
        var viaBridge = MuseNetworkBridgeStore.IsBridgeStation(station);
        var kind = viaBridge ? "cho-quan-chuyen" : "chat-tram";
        var (msg, added) = _hallStore.Add("Cậu", station, text, kind, "local", Guid.NewGuid().ToString("N"));
        var queued = added && viaBridge
            ? EnqueueBridge(new[] { station }, msg.Seq, msg.Id, text) : 0;
        if (added) RouteToChatWindows("Cậu", station, text);
        HallList.Items.Add(HallSources.Format("Cậu", station, text, "local", kind));
        new ChatStore(_paths.HallFile).Append("Cậu", $"@{station} {text}", kind, "local");
        ChatStatus.Text = !added ? "Tin trùng, bỏ qua."
            : queued > 0
                ? $"Đã xếp hàng cầu Muse Network seq {msg.Seq} cho {station}: chờ Quan chuyển qua connection chính chủ, gọi bất kể trạng thái trạm; biên nhận ghi ngược cửa sổ này, không mở web."
                : $"Đã gửi đích danh {station} qua sảnh Hub; bộ canh {station} tự nhận và trả tại cửa sổ này, không mở web.";
    }

    /// <summary>Dự phòng CDP ShardBrowser: chỉ chạy khi Cậu bấm nút này,
    /// đường chính là cầu Muse Network qua Quan ở ChatSend_Click.</summary>
    private async void ChatCdpFallback_Click(object sender, RoutedEventArgs e)
    {
        var text = ChatInput.Text.Trim(); if (text.Length == 0) return;
        var station = _chatStation;
        ChatStatus.Text = $"Đang thử dự phòng ShardBrowser/CDP tới {station} (đường chính vẫn là cầu Muse Network qua Quan)…";
        await DispatchBridgeAsync("Cậu", new List<string> { station }, text);
        ChatInput.Clear();
    }

    // ---- 1.1.38 ý 1DevTool gắn thêm, không đổi cấu trúc Hub ----
    // Thẻ việc con trên Radar: bấm mở chat trạm cha.
    private void Pill_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string st)
        { OpenChatWindow(st); ShowPage("sanh-chat"); }
    }
    // Gõ "/" trong ô chat: hiện lệnh/kỹ năng của trạm đang chọn.
    private void ChatInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SlashCatalog.QueryOf(ChatInput.Text);
        if (query is null) { SlashList.Visibility = Visibility.Collapsed; return; }
        var items = SlashCatalog.For(_chatStation, query);
        SlashList.ItemsSource = items;
        SlashList.DisplayMemberPath = nameof(SlashItem.Label);
        SlashList.SelectedIndex = items.Count > 0 ? 0 : -1;
        SlashList.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void SlashList_DoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => ApplySlashSelection();
    private void ApplySlashSelection()
    {
        if (SlashList.SelectedItem is not SlashItem item) return;
        ChatInput.Text = SlashCatalog.Apply(ChatInput.Text, item);
        ChatInput.CaretIndex = ChatInput.Text.Length;
        SlashList.Visibility = Visibility.Collapsed;
        ChatInput.Focus();
    }
    // Thẻ lệnh lưu sẵn trong settings tại máy.
    private void ReloadStartupCards()
    {
        _startupCards.Clear();
        foreach (var c in Settings.StartupCards) _startupCards.Add(c);
    }
    private void StartupCard_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string name) return;
        var card = _startupCards.FirstOrDefault(c => c.Name == name);
        if (card is null) return;
        OpenChatWindow(card.Station);
        ChatInput.Text = card.Text; CardName.Text = card.Name;
        ChatInput.CaretIndex = ChatInput.Text.Length; ChatInput.Focus();
        ChatStatus.Text = $"Đã chèn thẻ lệnh «{card.Name}» cho {card.Station}; sửa nếu cần rồi bấm Gửi trạm này.";
    }
    private void SaveCard_Click(object sender, RoutedEventArgs e)
    {
        var settings = Settings;
        var (cards, error) = StartupCards.Upsert(settings.StartupCards,
            CardName.Text, _chatStation, ChatInput.Text);
        if (cards is null) { ChatStatus.Text = error ?? "Không lưu được thẻ lệnh."; return; }
        settings.StartupCards = cards; settings.Save(_paths.SettingsFile);
        ReloadStartupCards();
        ChatStatus.Text = $"Đã lưu thẻ lệnh «{CardName.Text.Trim()}» cho {_chatStation} (bền trong settings tại máy).";
    }
    private void DeleteCard_Click(object sender, RoutedEventArgs e)
    {
        var settings = Settings;
        var (cards, removed) = StartupCards.Remove(settings.StartupCards, CardName.Text);
        if (!removed) { ChatStatus.Text = "Không thấy thẻ lệnh theo tên đang nhập để xoá."; return; }
        settings.StartupCards = cards; settings.Save(_paths.SettingsFile);
        ReloadStartupCards();
        ChatStatus.Text = $"Đã xoá thẻ lệnh «{CardName.Text.Trim()}».";
    }

}

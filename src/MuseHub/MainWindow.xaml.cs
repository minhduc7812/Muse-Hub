using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow : Window
{
    private readonly HubPaths _paths = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuseHub"));
    private readonly Dictionary<string, TextBlock> _sessionLabels = new();
    private readonly Dictionary<string, bool> _sessions = new();
    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private string? _currentStation; // null = sảnh chung
    private string _cardStation = "Quan"; // V15 thẻ hồ sơ khung trái
    private bool _webViewActive;
    private LibraryScan? _lastScan;
    private WebView2? _webView;
    private string? _webViewCurrent;
    // Đệm WebView2 từng trạm: tạo 1 lần, đổi trạm chỉ ẩn/hiện, không nạp lại muse.ai.
    private readonly ViewCache<WebView2> _webViewCache = new();
    private readonly HashSet<string> _webViewLoaded = new(StringComparer.Ordinal);
    private int _webViewSwitchSeq;
    private LatestRelease? _latestRelease;
    private bool _updateChecking;
    private bool _updateApplying; // V47 chống tải/cài trùng khi kiểm định kỳ + bấm tay
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(Updater.AutoCheckIntervalMinutes) };
    private bool? _localPortOpen;
    private bool? _hermesPortOpen;
    private bool _hermesSending;
    private bool _hallPolling;
    private bool _hallSending;
    // Trạm đã nhận tin sảnh trong phiên này: đọc trả lời mới của các trạm đó về sảnh.
    private readonly HashSet<string> _hallAwaiting = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _hallBaseline = new(StringComparer.Ordinal);
    // V32: trạng thái kênh bền tại máy — chờ trả lời/chống trùng sống qua tắt mở Hub.
    private HallChannelState _hallState = new();
    private string HallStateFile => Path.Combine(_paths.DataDir, "kenh-hub.json");
    private void SaveHallState() { try { _hallState.Save(HallStateFile); } catch { } }
    // V33: trạng thái kênh 2 chiều bền — baseline tin riêng từng trạm + khóa chuyển tiếp.
    private TwoWayChannelState _twoWay = new();
    private string TwoWayFile => Path.Combine(_paths.DataDir, "kenh-2-chieu.json");
    private void SaveTwoWay() { try { _twoWay.Save(TwoWayFile); } catch { } }
    private HubSettings _settings = new();
    // V37 kênh chung Tailscale: máy chủ tại Hub, điện thoại/Local cùng tailnet
    // gửi/đọc sảnh; trạm Muse đám mây qua muse.ai chuyển vào cùng sảnh.
    private readonly TailscaleHallStore _tailStore = new();
    private TailscaleHallServer? _tailServer;
    private StationTailnetRegistry? _stationTailnet; // V43 danh tính kênh riêng từng trạm
    private string _tailToken = "";
    private string? _tailIp;
    // V45 nối trạm vào Tailnet ngay: tự điểm danh 1 lần mỗi phiên Hub.
    private bool _tailnetRollCalling;
    private bool _tailnetRollCallDone;
    // V46: canh IP tailnet, kênh bind loopback/IP cũ thì tự mở lại đúng IP.
    private bool _tailnetBindChecking;
    private DateTime _tailnetBindCheckedAt = DateTime.MinValue;

    public MainWindow()
    {
        InitializeComponent();
        // V30: lăn chuột ở bất cứ đâu trong panel trái/phải đều cuộn toàn panel
        // (trừ ô text nhiều dòng tự cuộn riêng).
        LeftPanelScroll.PreviewMouseWheel += PanelScroll_PreviewMouseWheel;
        RightPanelScroll.PreviewMouseWheel += PanelScroll_PreviewMouseWheel;
        // V18 lần đầu: bỏ cookie/phiên minhduc7812 (Chính) + daominhduc7812 (PA2 cũ), giữ Quan.
        bool legacyCleared = false;
        try { CustomStationStore.RemoveLegacyPa2(_paths.CustomStationsFile); } catch { }
        try { legacyCleared = CookieCleaner.ClearLegacyOnce(_paths.Root); } catch { }
        Stations.SetCustom(CustomStationStore.Load(_paths.CustomStationsFile));
        _hallState = HallChannelState.Load(HallStateFile);
        _twoWay = TwoWayChannelState.Load(TwoWayFile);
        foreach (var (station, w) in _hallState.Waiting)
        { _hallAwaiting.Add(station); _hallBaseline[station] = w.Baseline; }
        BuildStationList();
        EnsureStatusSample();
        SeedHallIfEmpty();
        ShowHall();
        if (legacyCleared) StatusText.Text = "V24 Muse Control — đã gỡ Chính + PA2, xoá file cookie hồ sơ minhduc7812@gmail.com + daominhduc7812@gmail.com. Quan giữ nguyên.";
        _settings = HubSettings.Load(_paths.SettingsFile);
        _autoMode = _settings.AutoMode;
        AutoButton.Content = _autoMode ? "Tự động bật" : "Tự động tắt";
        ApplyRightTab("Skill");
        UpdateEverClawPanel();
        TailscaleStatus.Text = EverClaw.DescribeTailscale(null, false);
        LibraryRootBox.Text = _settings.LibraryRoot ?? _paths.DefaultLibrary;
        UpdateUrlBox.Text = string.IsNullOrWhiteSpace(_settings.UpdateLatestUrl) || Updater.IsPlaceholderUrl(_settings.UpdateLatestUrl)
            ? RealStatus.DefaultUpdateUrl : _settings.UpdateLatestUrl;
        ScanLibrary();
        RefreshSessionStatus();
        Loaded += (_, _) => TryCreateShortcuts(silent: true);
        Activated += (_, _) => RefreshSessionStatus();
        _refreshTimer.Tick += (_, _) => { RefreshSessionStatus(); SyncHallToTailscale(); _ = EnsureTailnetBindAsync(); if (_stationTailnet is not null) StationTailnetStatus.Text = _stationTailnet.DescribePresence(); _ = PollMuseHallAsync(); }; // V29 kênh chung luôn đọc trả lời trạm đã nhận tin, mỗi 10 giây
        _refreshTimer.Start();
        Closed += (_, _) => _tailServer?.Dispose();
        _ = StartTailscaleHallAsync(); // V37 tự mở kênh chung Tailscale khi Hub chạy
        if (_hallAwaiting.Count > 0) _ = PollMuseHallAsync(); // V32 đọc tiếp trả lời lượt chờ trước khi tắt Hub
        _updateTimer.Tick += (_, _) => _ = CheckForUpdateAsync(autoInstall: true); // V47 kiểm mỗi 15 phút, tự cài bản mới
        _updateTimer.Start();
        _ = CheckForUpdateAsync(autoInstall: true); // V47 mở app: kiểm + tự tải/cài/khởi động lại nếu có bản mới
    }

    private void PanelScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src)
        {
            for (var d = src; d is not null; d = VisualTreeHelper.GetParent(d))
                if (d is TextBox { AcceptsReturn: true }) return; // ô nhiều dòng tự cuộn
        }
        if (sender is ScrollViewer sv)
        {
            sv.ScrollToVerticalOffset(sv.VerticalOffset - e.Delta);
            e.Handled = true;
        }
    }

    // ---------- trạm / đăng nhập ----------
    private void BuildStationList()
    {
        StationList.Children.Clear(); _sessionLabels.Clear();
        StationCountText.Text = $"{Stations.All.Length} TRẠM — bấm đổi thẻ + mở chat riêng";
        foreach (var s in Stations.All)
        {
            var name = s.Name;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6), Cursor = Cursors.Hand };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var avatar = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(14),
                Background = new SolidColorBrush(Color.FromRgb(0xEF, 0xE9, 0xDC)),
                Child = new TextBlock
                {
                    Text = ProfileCard.AvatarInitial(name), FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                },
            };
            var listAvatarFile = ProfileCard.AvatarFile(name, _paths.DataDir, LibraryRootBox?.Text);
            if (listAvatarFile != null) { try { avatar.Child = new Image { Source = new BitmapImage(new Uri(listAvatarFile)), Stretch = Stretch.UniformToFill, Clip = new EllipseGeometry(new Point(14,14),14,14) }; } catch { } }
            Grid.SetColumn(avatar, 0); row.Children.Add(avatar);
            var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            texts.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 14 });
            var mail = Stations.MailFor(name);
            if (mail.Length > 0) texts.Children.Add(new TextBlock { Text = mail, Foreground = Brushes.Gray, FontSize = 11 });
            var session = new TextBlock { Text = "○ Chưa đăng nhập", Foreground = Brushes.Gray, FontSize = 11 };
            _sessionLabels[name] = session;
            texts.Children.Add(session);
            Grid.SetColumn(texts, 1); row.Children.Add(texts);
            row.ToolTip = s.Role;
            row.MouseLeftButtonUp += (_, _) => ShowStationChat(name);
            StationList.Children.Add(row);
        }
    }

    // V15 thẻ hồ sơ: avatar/tên/is working/scheduled tasks của trạm đang chọn.
    private void UpdateProfileCard()
    {
        var data = StationStatus.Load(_paths.DataDir).For(_cardStation);
        var has = _sessions.TryGetValue(_cardStation, out var h) && h;
        if (_cardStation == AiLocal.Station && _hermesPortOpen == true) has = true;
        ProfileAvatar.Text = ProfileCard.AvatarInitial(_cardStation);
        var avatarFile = ProfileCard.AvatarFile(_cardStation, _paths.DataDir, LibraryRootBox.Text);
        if (avatarFile != null) { try { ProfileAvatarImage.Source = new BitmapImage(new Uri(avatarFile)); ProfileAvatarImage.Visibility = Visibility.Visible; ProfileAvatar.Visibility = Visibility.Collapsed; } catch { ProfileAvatarImage.Visibility = Visibility.Collapsed; ProfileAvatar.Visibility = Visibility.Visible; } }
        else { ProfileAvatarImage.Visibility = Visibility.Collapsed; ProfileAvatar.Visibility = Visibility.Visible; }
        ProfileName.Text = _cardStation;
        ProfileMail.Text = Stations.MailFor(_cardStation);
        DeleteStationButton.Visibility = Stations.IsCustom(_cardStation) ? Visibility.Visible : Visibility.Collapsed;
        ClearCookieButton.Content = $"Xoá cookie trạm {_cardStation}";
        ClearCookieButton.Visibility = _cardStation == AiLocal.Station ? Visibility.Collapsed : Visibility.Visible;
        ProfileWorking.Text = ProfileCard.WorkingLabel(_cardStation, data, has);
        ScheduledHeader.Text = ProfileCard.ScheduledHeader(data);
        ScheduledList.Children.Clear();
        foreach (var line in ProfileCard.ScheduledLines(data))
        {
            var parts = line.Split('\n');
            var item = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            item.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var clock = new TextBlock { Text = "◷", FontSize = 20, Foreground = Brushes.Gray };
            Grid.SetColumn(clock, 0); item.Children.Add(clock);
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = parts[0], FontSize = 14, TextWrapping = TextWrapping.Wrap });
            if (parts.Length > 1)
                texts.Children.Add(new TextBlock { Text = parts[1], FontSize = 12, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(texts, 1); item.Children.Add(texts);
            ScheduledList.Children.Add(item);
        }
    }

    private void EditProfile_Click(object sender, RoutedEventArgs e) => OpenDataDir_Click(sender, e);
    private void ProfileLogin_Click(object sender, RoutedEventArgs e) => ShowStationChat(_cardStation);

    // V16 nút Thêm trạm: form tên + mail, lưu bền, hiện ngay, xoá được trạm tự thêm.
    private void AddStation_Click(object sender, RoutedEventArgs e)
    {
        AddStationForm.Visibility = Visibility.Visible; AddStationError.Text = "";
        NewStationName.Focus();
    }
    private void CancelStation_Click(object sender, RoutedEventArgs e) => AddStationForm.Visibility = Visibility.Collapsed;
    private void SaveStation_Click(object sender, RoutedEventArgs e)
    {
        var err = CustomStationStore.Add(_paths.CustomStationsFile, NewStationName.Text, NewStationMail.Text);
        if (err is not null) { AddStationError.Text = err; return; }
        var name = NewStationName.Text.Trim();
        AddStationForm.Visibility = Visibility.Collapsed;
        var mail = Stations.Custom.FirstOrDefault(c => c.Name == name)?.Mail ?? NewStationMail.Text.Trim();
        NewStationName.Text = ""; NewStationMail.Text = "";
        BuildStationList(); RefreshSessionStatus();
        StatusText.Text = $"Đã thêm trạm {name} — đăng nhập mail {mail}, sảnh gọi @{name}.";
        ShowStationChat(name);
    }
    private void DeleteStation_Click(object sender, RoutedEventArgs e)
    {
        if (!Stations.IsCustom(_cardStation)) { StatusText.Text = $"{_cardStation} là trạm gốc của nhà, không xoá bằng nút này. Chỉ xoá được trạm tự thêm."; return; }
        var name = _cardStation;
        if (MessageBox.Show($"Xoá trạm tự thêm {name} khỏi Hub? Hồ sơ đăng nhập/chat tại máy giữ nguyên.",
                "Muse Hub", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        CustomStationStore.Remove(_paths.CustomStationsFile, name);
        _cardStation = "Quan"; _currentStation = null;
        BuildStationList(); ShowHall(); RefreshSessionStatus();
        StatusText.Text = $"Đã xoá trạm {name} khỏi danh sách Hub.";
    }


    // V18 nút Xoá cookie trạm đang chọn: gỡ khung WebView2 + xoá 2 hồ sơ trạm đó.
    private void ClearCookie_Click(object sender, RoutedEventArgs e)
    {
        var name = _cardStation;
        if (name == AiLocal.Station) { StatusText.Text = "Local (Hermes tại máy) không có cookie muse.ai để xoá."; return; }
        if (MessageBox.Show($"Xoá cookie/phiên đăng nhập của trạm {name} ({Stations.MailFor(name)}) trong Hub? Trạm này sẽ đăng nhập lại từ đầu, trạm khác không đụng.",
                "Muse Hub", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        var view = _webViewCache.Remove(name);
        if (view is not null) { WebViewGrid.Children.Remove(view); BackgroundWebViewHost.Children.Remove(view); view.Dispose(); }
        _webViewLoaded.Remove(name); _hallAwaiting.Remove(name); _hallBaseline.Remove(name);
        if (_webViewCurrent == name) { _webView = null; _webViewCurrent = null; }
        var (deleted, errors) = CookieCleaner.Clear(_paths.Root, name);
        _sessions[name] = false;
        if (_currentStation == name) { _currentStation = null; ShowHall(); }
        RefreshSessionStatus();
        StatusText.Text = errors.Count == 0
            ? $"Đã xoá cookie trạm {name} ({deleted} hồ sơ). Bấm {name} đăng nhập lại đúng mail {Stations.MailFor(name)}."
            : $"Xoá cookie trạm {name} chưa sạch: {string.Join("; ", errors)}. Đóng Chrome hồ sơ trạm này rồi bấm lại.";
    }

    private void RefreshSessionStatus()
    {
        foreach (var s in Stations.All)
        {
            // V9: kiểm cả hồ sơ Chrome ngoài (profiles\<tram>) lẫn hồ sơ WebView2
            // nhúng (profiles-webview2\<tram>) — có phiên ở một trong hai là đã đăng nhập.
            var (has, modified, sourceDir) = SessionChecker.CheckStation(_paths.Root, s.Name);
            if (_sessionLabels.TryGetValue(s.Name, out var label))
            {
                label.Text = has ? "● Đã có phiên đăng nhập" : "○ Chưa đăng nhập";
                label.Foreground = has ? Brushes.SeaGreen : Brushes.Gray;
                var source = sourceDir is not null && sourceDir.Contains("profiles-webview2")
                    ? "hồ sơ WebView2 nhúng trong Hub"
                    : "hồ sơ Chrome/Edge ngoài";
                label.ToolTip = modified is null
                    ? "Chưa thấy dấu hiệu phiên trong cả hồ sơ Chrome ngoài lẫn hồ sơ WebView2 nhúng của trạm."
                    : $"Dấu hiệu phiên: file Cookies ({source}) sửa lần cuối {modified:dd/MM/yyyy HH:mm}. Hub không đọc nội dung cookie.";
            }
            _sessions[s.Name] = has;
        }
        BottomProgress.Value = ControlLayout.ProgressPercent(_sessions, Stations.All.Select(x => x.Name));
        BottomProgressText.Text = ControlLayout.ProgressLine(_sessions, Stations.All.Select(x => x.Name));
        _ = RefreshLocalPortAsync();
        UpdateStationStatusPanel();
        UpdateRealStatus();
        UpdateProfileCard();
    }

    // V14 trạng thái thật từng đường + nút sửa 1 chạm.
    private void UpdateRealStatus(string? updateError = null)
    {
        HallStatusText.Text = RealStatus.HallLine(_sessions);
        _settings = HubSettings.Load(_paths.SettingsFile);
        HermesStatusText.Text = RealStatus.HermesLine(_hermesPortOpen, !string.IsNullOrWhiteSpace(_settings.HermesApiKey));
        UpdateLineText.Text = RealStatus.UpdateLine(Updater.CurrentVersion, _latestRelease?.Version, updateError);
    }

    private void FixHall_Click(object sender, RoutedEventArgs e)
    {
        var missing = Stations.All.Select(x => x.Name)
            .FirstOrDefault(n => n != AiLocal.Station && !(_sessions.TryGetValue(n, out var has) && has));
        if (missing is null) { StatusText.Text = "Sảnh muse.ai đã đủ phiên mọi trạm."; return; }
        StatusText.Text = $"Mở khung {missing} để đăng nhập 1 lần — xong sảnh gửi thẳng được vào trạm này.";
        ShowStationChat(missing);
    }

    // V34: tích hợp AI Local — nút trong Hub tự bật Hermes/n8n, chờ cổng 60 giây,
    // đăng ký lịch giám sát 5 phút; không tải/giải nén gói rời nữa.
    private bool _aiLocalStarting;
    private async void FixHermes_Click(object sender, RoutedEventArgs e)
    {
        if (_aiLocalStarting) { StatusText.Text = "Đang bật Hermes/n8n, chờ kiểm cổng xong đã, Cậu ạ."; return; }
        _aiLocalStarting = true;
        try
        {
            var script = AiLocalLauncher.EnsureFiles(_paths.DataDir);
            StatusText.Text = "Đang ghi .env API Hermes + bật gateway (8642) + Docker/n8n (5678) ngay trong Hub…";
            _settings = HubSettings.Load(_paths.SettingsFile);
            var key = AiLocalLauncher.EnsureHermesEnv(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), _settings.HermesApiKey);
            _settings.HermesApiKey = key;
            _settings.HermesApiUrl = "http://127.0.0.1:8642/v1/chat/completions";
            _settings.Save(_paths.SettingsFile);
            RunHidden("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{AiLocalLauncher.HermesRestartCommand()}\"");
            RunHidden("powershell.exe", $"-NoProfile -ExecutionPolicy Bypass -Command \"{AiLocalLauncher.N8nStartCommand()}\"");
            RunHidden("schtasks.exe", AiLocalLauncher.SchtasksArgs(script));
            var deadline = DateTime.UtcNow.AddSeconds(AiLocalLauncher.WaitSeconds);
            while (true)
            {
                var hermes = await PortChecker.IsOpenAsync(AiLocal.Host, AiLocalLauncher.HermesPort);
                var n8n = await PortChecker.IsOpenAsync(AiLocal.Host, AiLocalLauncher.N8nPort);
                _hermesPortOpen = hermes; _localPortOpen = n8n;
                var line = AiLocalLauncher.StatusLine(hermes, n8n);
                LocalPortStatus.Text = line + " — lịch giám sát 5 phút (chuông 15/30/45) đã đăng ký trong Hub.";
                UpdateRealStatus();
                if (AiLocalLauncher.AllOpen(hermes, n8n))
                {
                    StatusText.Text = $"AI Local đã mở: {line}. Bấm Local nhắn thẳng Hermes, không cần gói rời.";
                    break;
                }
                if (DateTime.UtcNow >= deadline)
                {
                    StatusText.Text = $"Chờ 60 giây chưa đủ cổng: {line}. Hermes/Docker có thể còn khởi động — bấm lại nút Bật Hermes/n8n sau ít phút.";
                    break;
                }
                StatusText.Text = $"Đang chờ cổng mở (tối đa 60 giây): {line}…";
                await Task.Delay(AiLocalLauncher.PollSeconds * 1000);
            }
        }
        catch (Exception ex) { StatusText.Text = $"Không bật được AI Local trong Hub: {ex.Message}"; }
        finally { _aiLocalStarting = false; }
    }

    private static void RunHidden(string exe, string args)
    {
        try
        {
            Process.Start(new ProcessStartInfo(exe, args)
            { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { /* cổng kiểm sau sẽ báo rõ MỞ/ĐÓNG */ }
    }

    private void FixUpdate_Click(object sender, RoutedEventArgs e) => Update_Click(sender, e);

    // V26 EverClaw: lõi Local giao việc thẳng Hermes, lịch toàn trạm, tự học sổ lỗi, Tailscale.
    private void UpdateEverClawPanel()
    {
        EverClawStatus.Text = EverClaw.CoreNote + "\n" + AiLocal.DescribeHermesPort(_hermesPortOpen ?? false);
        var data = StationStatus.Load(_paths.DataDir);
        AllScheduleText.Text = string.Join("\n",
            EverClaw.ScheduleLines(Stations.All.Select(s => s.Name), data.For));
        string? log = null;
        try
        {
            var f = Path.Combine(_paths.DataDir, "so-loi-tram.md");
            if (File.Exists(f)) log = File.ReadAllText(f);
        }
        catch { }
        var (count, last) = EverClaw.ErrorLogSummary(log);
        ErrorLogText.Text = $"Sổ lỗi tại máy: {count} mục. Mục cuối: {last}";
        ScheduleBoardText.Text = string.Join("\n", Coordinator.ScheduleBoard(
            Stations.All.Select(s => s.Name), LocalTaskBox.Text));
        MemoryNoteText.Text = Coordinator.MemoryNote;
    }

    private async void Meeting_Click(object sender, RoutedEventArgs e)
    {
        var msg = Coordinator.MeetingPrompt(LocalTaskBox.Text, Stations.All.Select(s => s.Name));
        if (msg.Length == 0) { StatusText.Text = "Nhập việc ở ô giao Local trước, rồi họp phản biện, Cậu ạ."; return; }
        if (_hallSending) { StatusText.Text = "Đang gửi tin sảnh trước — chờ xong rồi họp, tránh trùng."; return; }
        new ChatStore(_paths.HallFile).Append("Cậu", msg, "cau");
        ShowHall();
        await SendHallDirectAsync(msg);
        StatusText.Text = "Đã mở họp phản biện thẳng sảnh Hub — chờ trạm chốt ĐẠT/ĐẠT CÓ ĐIỀU KIỆN/DỪNG.";
    }

    private async void LocalTask_Click(object sender, RoutedEventArgs e)
    {
        var prompt = EverClaw.TaskPrompt(LocalTaskBox.Text, null);
        if (prompt.Length == 0) { StatusText.Text = "Nhập việc giao cho Local/Hermes trước, Cậu ạ."; return; }
        LocalTaskBox.Clear();
        await SendToHermesAsync(prompt);
        UpdateEverClawPanel();
    }

    private async void SelfLearn_Click(object sender, RoutedEventArgs e)
    {
        string? log = null;
        try
        {
            var f = Path.Combine(_paths.DataDir, "so-loi-tram.md");
            if (File.Exists(f)) log = File.ReadAllText(f);
        }
        catch { }
        await SendToHermesAsync(EverClaw.SelfLearnPrompt(EverClaw.ErrorLogSummary(log).Count));
    }

    private async void Tailscale_Click(object sender, RoutedEventArgs e)
    {
        TailscaleStatus.Text = "Tailscale: đang kiểm tại máy…";
        var ip = await Task.Run(DetectTailscaleIp); // V46 dò CLI Program Files + card mạng
        var found = ip is not null;
        TailscaleStatus.Text = EverClaw.DescribeTailscale(ip, found);
        await StartTailscaleHallAsync(ip);
    }


    // V38: Hub tự cài/đăng nhập Tailscale máy văn phòng. Cậu chỉ bấm Yes
    // (UAC) + chọn Google minhduc7812@gmail.com; Hub chờ IP 100.x.
    private bool _tailscaleSetupRunning;
    private async void TailscaleSetup_Click(object sender, RoutedEventArgs e)
    {
        if (_tailscaleSetupRunning) { TailscaleStatus.Text = "Tailscale: đang cài/đăng nhập, chờ Hub báo IP 100.x…"; StatusText.Text = TailscaleStatus.Text; return; }
        _tailscaleSetupRunning = true;
        TailscaleSetupButton.IsEnabled = false;
        TailscaleStatus.Text = "Tailscale: Hub đang kiểm tại máy…";
        StatusText.Text = TailscaleStatus.Text;
        try
        {
            string? Ip() => RunTailscaleIp();
            var ip = await Task.Run(Ip);
            var installed = TailscaleSetup.IsInstalled(File.Exists,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            var state = TailscaleSetup.Decide(installed, ip);
            TailscaleStatus.Text = TailscaleSetup.Describe(state, ip);
            if (state == TailscaleSetup.State.Connected) { await StartTailscaleHallAsync(ip); return; }
            if (state == TailscaleSetup.State.NotInstalled)
            {
                TailscaleStatus.Text = "Tailscale: Hub đang tải bộ cài chính thức pkgs.tailscale.com…";
                Directory.CreateDirectory(_paths.DataDir);
                var installer = Path.Combine(_paths.DataDir, TailscaleSetup.InstallerFileName);
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) })
                {
                    var bytes = await http.GetByteArrayAsync(TailscaleSetup.OfficialInstallerUrl);
                    if (!TailscaleSetup.InstallerLooksValid(bytes.LongLength))
                        throw new InvalidOperationException($"Bộ cài tải về quá nhỏ ({bytes.LongLength} byte), không chạy.");
                    await File.WriteAllBytesAsync(installer, bytes);
                }
                TailscaleStatus.Text = "Tailscale: đang cài — Windows hỏi quyền, Cậu bấm Yes.";
                var psi = new ProcessStartInfo(installer, TailscaleSetup.InstallerArgs)
                { UseShellExecute = true, Verb = "runas" };
                using var proc = Process.Start(psi)
                    ?? throw new InvalidOperationException("Không mở được bộ cài Tailscale.");
                await proc.WaitForExitAsync();
                var exeAfter = TailscaleSetup.FindExe(File.Exists,
                    Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
                if (!TailscaleSetup.InstallSucceeded(proc.ExitCode, exeAfter is not null))
                {
                    // Cài lặng hỏng: mở bộ cài hiện hình để Cậu bấm Next, không im lặng.
                    TailscaleStatus.Text = $"Tailscale: cài lặng chưa xong (mã {proc.ExitCode}) — Hub mở bộ cài hiện hình, Cậu bấm Install/Next.";
                    StatusText.Text = TailscaleStatus.Text;
                    using var proc2 = Process.Start(new ProcessStartInfo(installer) { UseShellExecute = true, Verb = "runas" })
                        ?? throw new InvalidOperationException("Không mở được bộ cài Tailscale hiện hình.");
                    await proc2.WaitForExitAsync();
                    exeAfter = TailscaleSetup.FindExe(File.Exists,
                        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
                    if (exeAfter is null)
                        throw new InvalidOperationException("Cài xong vẫn chưa thấy tailscale.exe trong Program Files.");
                }
            }
            var exe = TailscaleSetup.FindExe(File.Exists,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ?? "tailscale";
            TailscaleStatus.Text = TailscaleSetup.LoginInstruction;
            StatusText.Text = TailscaleSetup.LoginInstruction;
            // V40 gốc lỗi nút không hoạt động: `tailscale up` chạy ẩn chỉ in
            // URL đăng nhập ra stdout, không tự mở trình duyệt. Bắt URL mở thật.
            var upPsi = new ProcessStartInfo(exe, TailscaleSetup.UpArgs)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            var upProc = Process.Start(upPsi);
            if (upProc is not null)
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var opened = false;
                        async Task ReadLines(System.IO.StreamReader reader)
                        {
                            string? line;
                            while ((line = await reader.ReadLineAsync()) is not null)
                            {
                                var url = TailscaleSetup.ParseAuthUrl(line);
                                if (url is not null && !opened)
                                {
                                    opened = true;
                                    await Dispatcher.InvokeAsync(() =>
                                    {
                                        try { Clipboard.SetText(url); } catch { }
                                        TailscaleStatus.Text = $"Tailscale: trình duyệt đăng nhập đã mở — chọn Google {TailscaleSetup.LoginEmail}. Link cũng đã chép clipboard: {url}";
                                        StatusText.Text = TailscaleStatus.Text;
                                        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
                                    });
                                }
                            }
                        }
                        await Task.WhenAll(ReadLines(upProc.StandardOutput), ReadLines(upProc.StandardError));
                    }
                    catch { }
                });
            }
            // Mở thêm app Tailscale (khay hệ thống) nếu có, đường đăng nhập thứ hai.
            try
            {
                var gui = Path.Combine(Path.GetDirectoryName(exe) ?? "", TailscaleSetup.GuiExeName);
                if (File.Exists(gui)) Process.Start(new ProcessStartInfo(gui) { UseShellExecute = true });
            }
            catch { }
            for (var i = 0; i < 60; i++)
            {
                await Task.Delay(5000);
                ip = await Task.Run(Ip);
                if (ip is not null)
                {
                    TailscaleStatus.Text = TailscaleSetup.Describe(TailscaleSetup.State.Connected, ip);
                    await StartTailscaleHallAsync(ip);
                    StatusText.Text = $"Tailscale ĐÃ NỐI {ip} — kênh chung Hub mở tại http://{ip}:{TailscaleHall.Port}/";
                    return;
                }
                TailscaleStatus.Text = $"Tailscale: chờ Cậu đăng nhập Google {TailscaleSetup.LoginEmail}… ({(i + 1) * 5}/300 giây)";
            }
            TailscaleStatus.Text = $"Tailscale: chưa thấy IP 100.x sau 5 phút — đăng nhập Google {TailscaleSetup.LoginEmail} xong bấm lại nút Cài/Đăng nhập Tailscale.";
        }
        catch (Exception ex)
        {
            TailscaleStatus.Text = $"Tailscale: CHƯA CÀI/ĐĂNG NHẬP ĐƯỢC — {ex.Message}. Bấm lại nút Cài/Đăng nhập Tailscale máy văn phòng.";
        }
        finally { _tailscaleSetupRunning = false; TailscaleSetupButton.IsEnabled = true; }
    }

    private static string? RunTailscaleIp()
    {
        try
        {
            var exe = TailscaleSetup.FindExe(File.Exists,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) ?? "tailscale";
            var psi = new ProcessStartInfo(exe, TailscaleSetup.IpArgs)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(5000)) { try { p.Kill(); } catch { } }
            return EverClaw.ParseTailscaleIp(output);
        }
        catch { return null; }
    }

    // V46: tìm IP tailnet của máy văn phòng. Đường 1: lệnh tailscale
    // (PATH, rồi thư mục cài Program Files — máy thật CLI thường không
    // nằm trong PATH nên bản cũ đọc hụt, kênh bind loopback, trạm gọi
    // 100.x:8765 không ai đáp). Đường 2: quét card mạng lấy IPv4 thuộc
    // dải tailnet 100.64.0.0/10. Không thấy thì null (kênh chỉ tại máy).
    private static string? DetectTailscaleIp()
    {
        var fromCli = RunTailscaleIp();
        if (fromCli is not null) return fromCli;
        var cliCandidates = new List<string> { "tailscale" };
        foreach (var folder in new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        })
            if (!string.IsNullOrWhiteSpace(folder))
                cliCandidates.Add(Path.Combine(folder, "Tailscale", "tailscale.exe"));
        foreach (var cli in cliCandidates)
        {
            try
            {
                var psi = new ProcessStartInfo(cli, "ip -4")
                { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                using var proc = Process.Start(psi);
                if (proc is null) continue;
                var output = proc.StandardOutput.ReadToEnd();
                if (!proc.WaitForExit(5000)) { try { proc.Kill(); } catch { } }
                var ip = EverClaw.ParseTailscaleIp(output);
                if (ip is not null) return ip;
            }
            catch { /* thử đường kế */ }
        }
        try
        {
            var ips = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.Address.ToString());
            return TailscaleHall.PickTailnetIp(ips);
        }
        catch { return null; }
    }

    // V46: mỗi ~30 giây kiểm IP tailnet; Hub mở trước Tailscale hoặc IP
    // đổi thì tự mở lại kênh 8765 trên IP tailnet + điểm danh lại trạm,
    // Cậu không phải bấm nút hay khởi động lại Hub.
    private async Task EnsureTailnetBindAsync()
    {
        if (_tailnetBindChecking) return;
        if (DateTime.Now - _tailnetBindCheckedAt < TimeSpan.FromSeconds(30)) return;
        _tailnetBindChecking = true;
        _tailnetBindCheckedAt = DateTime.Now;
        try
        {
            var detected = await Task.Run(DetectTailscaleIp);
            if (!TailscaleHall.NeedsRebind(_tailServer?.BindIp, detected)) return;
            _tailnetRollCallDone = false; // điểm danh lại trên địa chỉ thật
            await StartTailscaleHallAsync(detected);
            StatusText.Text = $"Kênh chung Tailnet đã tự mở lại tại http://{detected}:{TailscaleHall.Port}/ — trạm gọi địa chỉ này gửi/nhận tin 2 chiều.";
        }
        catch { /* lượt canh sau thử lại */ }
        finally { _tailnetBindChecking = false; }
    }

    // V37: mở máy chủ kênh chung chỉ bind IP Tailscale (chưa có: loopback).
    private async Task StartTailscaleHallAsync(string? knownIp = null)
    {
        try
        {
            var ip = knownIp ?? await Task.Run(DetectTailscaleIp);
            _tailIp = ip;
            _tailToken = TailscaleHall.LoadOrCreateToken(
                Path.Combine(_paths.DataDir, "tailscale-hall-token.txt"));
            var bind = TailscaleHall.ChooseBindIp(new[] { ip });
            _tailServer?.Dispose();
            _stationTailnet = StationTailnetRegistry.LoadOrCreate(_paths.DataDir);
            _tailServer = new TailscaleHallServer(_tailStore, _tailToken, OnTailscaleMessage, _stationTailnet);
            _tailServer.Start(bind, TailscaleHall.Port);
            SyncHallToTailscale();
            TailscaleHallStatus.Text = TailscaleHall.Describe(_tailServer.BindIp, true, _tailServer.BoundPort);
            StationTailnetStatus.Text = _stationTailnet.DescribePresence();
            TailscaleStatus.Text = EverClaw.DescribeTailscale(ip, ip is not null);
            // V45: kênh 8765 vừa mở -> nối trạm vào Tailnet ngay, tự điểm
            // danh từng trạm + gửi @tatca điểm danh (1 lần/phiên Hub).
            if (!_tailnetRollCallDone) _ = ConnectStationsTailnetAsync(force: false);
        }
        catch (Exception ex)
        {
            TailscaleHallStatus.Text = $"Kênh chung Tailscale: CHƯA MỞ — {ex.Message}. Cổng {TailscaleHall.Port} có thể đang bị app khác giữ; đóng app đó rồi bấm Bật kênh chung Tailscale.";
        }
    }

    private void TailscaleHall_Click(object sender, RoutedEventArgs e) => _ = StartTailscaleHallAsync();

    private void CopyTailscaleHall_Click(object sender, RoutedEventArgs e)
    {
        var ip = _tailServer?.BindIp ?? _tailIp ?? "127.0.0.1";
        if (_tailToken.Length == 0)
            _tailToken = TailscaleHall.LoadOrCreateToken(Path.Combine(_paths.DataDir, "tailscale-hall-token.txt"));
        try
        {
            Clipboard.SetText(TailscaleHall.ClipboardText(ip, _tailToken, _tailServer?.BoundPort ?? TailscaleHall.Port));
            StatusText.Text = "Đã chép địa chỉ + khóa kênh chung Tailscale — dán sang điện thoại/Local cùng tailnet. Không gửi khóa ra ngoài nhà.";
        }
        catch (Exception ex) { StatusText.Text = $"Không chép được địa chỉ kênh Tailscale: {ex.Message}"; }
    }

    // V43: chép thẻ danh tính kênh riêng của trạm đang chọn để cấp cho trạm đó.
    private void CopyStationTailnet_Click(object sender, RoutedEventArgs e)
    {
        var station = _currentStation ?? _cardStation;
        _stationTailnet ??= StationTailnetRegistry.LoadOrCreate(_paths.DataDir);
        var ip = _tailServer?.BindIp ?? _tailIp ?? "127.0.0.1";
        var card = _stationTailnet.ClipboardForStation(station, ip, _tailServer?.BoundPort ?? TailscaleHall.Port);
        if (card is null) { StatusText.Text = $"Chưa có danh tính kênh Tailnet cho trạm {station}."; return; }
        try
        {
            Clipboard.SetText(card);
            StatusText.Text = $"Đã chép danh tính kênh Tailnet riêng của {station} ({StationTailnetRegistry.Handle(station)}) — chỉ cấp cho trạm {station}, không gửi khóa ra ngoài nhà.";
        }
        catch (Exception ex) { StatusText.Text = $"Không chép được danh tính kênh {station}: {ex.Message}"; }
    }

    // V45: nút nối trạm vào Tailnet ngay (điểm danh lại bất cứ lúc nào).
    private void TailnetRollCall_Click(object sender, RoutedEventArgs e)
        => _ = ConnectStationsTailnetAsync(force: true);

    // V45 nối trạm vào Tailnet ngay: Hub điểm danh danh tính từng trạm vào
    // kênh 8765, ghi tin điểm danh vào kênh chung/sảnh, gửi @tatca điểm danh
    // thẳng muse.ai từng trạm (+ Local Hermes); trả lời trạm poll về hiện
    // kênh chung + ghi chạm kênh thật; báo trạm chạm kênh x/y.
    private async Task ConnectStationsTailnetAsync(bool force)
    {
        if (_tailnetRollCalling) { StatusText.Text = "Đang nối trạm vào Tailnet/điểm danh @tatca, chờ lượt này xong."; return; }
        if (!force && _tailnetRollCallDone) return;
        _tailnetRollCalling = true;
        try
        {
            if (_tailServer is null || !_tailServer.Running)
                await StartTailscaleHallAsync();
            _stationTailnet ??= StationTailnetRegistry.LoadOrCreate(_paths.DataDir);
            var touched = TailnetRollCall.TouchAll(_stationTailnet);
            var startText = TailnetRollCall.StartText(_tailServer?.BindIp, _tailServer?.BoundPort ?? TailscaleHall.Port);
            // Tin điểm danh vào kênh chung 8765 (điện thoại/Local đọc được)
            // + sảnh Hub; clientId theo giờ để mỗi lượt điểm danh là tin mới.
            var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
            _tailStore.Add("Hub", "@tatca", TailnetRollCall.Message, "hub", "hub", "rollcall-" + stamp);
            new ChatStore(_paths.HallFile).Append("Hub", startText, "hub");
            SyncHallToTailscale();
            StationTailnetStatus.Text = _stationTailnet.DescribePresence();
            StatusText.Text = $"Đang nối {touched.Count} trạm vào Tailnet: Hub đã điểm danh từng trạm vào kênh {TailscaleHall.Port}, đang gửi @tatca điểm danh…";
            if (_currentStation is null && !_webViewActive) RenderChat();
            // Gửi @tatca thẳng muse.ai từng trạm; kết quả Trạm nhận x/y ghi
            // sảnh, trạm nhận/trả lời được ghi chạm kênh (SendHallDirect/Poll).
            await SendHallDirectAsync(TailnetRollCall.Message, alreadySaved: false);
            _tailnetRollCallDone = true;
            var report = TailnetRollCall.DescribeTouched(_stationTailnet);
            new ChatStore(_paths.HallFile).Append("Hub", report + " Trả lời điểm danh của trạm hiện về kênh chung mỗi 10 giây.", "hub");
            SyncHallToTailscale();
            StationTailnetStatus.Text = _stationTailnet.DescribePresence();
            StatusText.Text = report;
            if (_currentStation is null && !_webViewActive) RenderChat();
            _ = PollMuseHallAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Nối trạm vào Tailnet chưa xong: {ex.Message}. Bấm lại nút Nối trạm vào Tailnet ngay.";
        }
        finally { _tailnetRollCalling = false; }
    }

    // Tin từ điện thoại/Local/trạm tailnet: vào sảnh Hub + chuyển muse.ai đích.
    private void OnTailscaleMessage(TailMessage msg)
    {
        Dispatcher.Invoke(() =>
        {
            var kind = msg.Sender is "Cậu" or "Điện thoại" ? "cau" : "tram";
            var added = new ChatStore(_paths.HallFile).AppendExisting(
                new ChatMessage("tail-" + msg.Id, msg.Sender, msg.Text, msg.Time, kind));
            if (!added) return;
            if (_currentStation is null && !_webViewActive) RenderChat();
            StatusText.Text = $"Kênh chung Tailscale nhận tin {msg.Sender} -> {msg.Target}.";
            // Chuyển vào muse.ai trạm đích, trừ chính trạm gửi (chống vòng).
            var targets = msg.Target == "@tatca"
                ? MuseHall.RollCallTargets().Where(n => n != msg.Sender).ToList()
                : new List<string> { msg.Target }.Where(n => n != msg.Sender).ToList();
            if (targets.Count == 0) return;
            var mentions = string.Join(" ", targets.Select(n => "@" + n));
            var draft = msg.Sender is "Cậu" or "Điện thoại"
                ? msg.Text
                : $"[Kênh chung Tailscale] {msg.Sender} -> {msg.Target}: {msg.Text}";
            _ = SendHallDirectAsync($"{mentions} {draft}", alreadySaved: false);
        });
    }

    // Tin sảnh Hub + trả lời muse.ai đồng bộ ra kênh Tailscale cho tailnet đọc.
    private void SyncHallToTailscale()
    {
        try
        {
            foreach (var m in new ChatStore(_paths.HallFile).Load().TakeLast(100))
                _tailStore.AddExisting(m);
        }
        catch { }
    }

    private void RefreshStatus_Click(object sender, RoutedEventArgs e)
    {
        RefreshSessionStatus();
        UpdateEverClawPanel();
        StatusText.Text = "Đã làm mới trạng thái thật trạm đang mở (phiên từ hồ sơ thật; việc/tín hiệu từ data\\trang-thai-tram.json khi có).";
    }

    // V8 panel phải: trạng thái hoạt động trạm đang mở; sảnh chung tổng 9 trạm.
    private void EnsureStatusSample()
    {
        try
        {
            Directory.CreateDirectory(_paths.DataDir);
            var sample = StationStatus.SamplePath(_paths.DataDir);
            if (!File.Exists(sample)) File.WriteAllText(sample, StationStatus.SampleJson());
        }
        catch { }
    }

    private void UpdateStationStatusPanel()
    {
        var data = StationStatus.Load(_paths.DataDir);
        StationStatusTitle.Text = StationStatus.TitleFor(_currentStation);
        StationStatusBody.Text = _currentStation is null
            ? string.Join("\n", StationStatus.LinesForHall(data, _sessions))
            : string.Join("\n", StationStatus.LinesForStation(_currentStation, data,
                _sessions.TryGetValue(_currentStation, out var has) && has));
        if (_currentStation == AiLocal.Station)
            StationStatusBody.Text += "\n" + AiLocal.DescribePorts(_hermesPortOpen ?? false, _localPortOpen ?? false)
                + "\n" + AiLocal.HermesNote;
        CurrentLoginButton.Content = _currentStation is null
            ? "Đăng nhập / Mở trạm: bấm tên trạm bên trái trước"
            : _currentStation == AiLocal.Station
                ? $"Chat thẳng Hermes · cổng 8642 {(_hermesPortOpen == true ? "đang mở" : "đang đóng")}"
                : (_sessions.TryGetValue(_currentStation, out var h) && h
                    ? $"Mở {_currentStation} · Đã có phiên đăng nhập"
                    : $"Đăng nhập / Mở {_currentStation} · Chưa đăng nhập");
        CurrentLoginButton.IsEnabled = true; // V24 luôn bấm được, chưa chọn trạm thì báo rõ thay vì nút chết xám
    }

    private void CurrentLogin_Click(object sender, RoutedEventArgs e)
    {
        if (_currentStation is null) { StatusText.Text = "Chưa chọn trạm: bấm tên trạm khung trái trước, rồi nút này mở/đăng nhập trạm đó."; return; }
        OpenStation(_currentStation);
    }

    // V12 AI Local: Hermes API 8642 chat thẳng + n8n 5678 phụ, kiểm cả 2 cổng tại máy.
    private async Task RefreshLocalPortAsync()
    {
        var hermes = await PortChecker.IsOpenAsync(AiLocal.Host, AiLocal.HermesPort);
        var n8n = await PortChecker.IsOpenAsync(AiLocal.Host, AiLocal.N8nPort);
        if (_hermesPortOpen == hermes && _localPortOpen == n8n
            && LocalPortStatus.Text.Contains("8642")) return;
        _hermesPortOpen = hermes;
        _localPortOpen = n8n;
        LocalPortStatus.Text = AiLocal.DescribePorts(hermes, n8n);
        if (_sessionLabels.TryGetValue(AiLocal.Station, out var label))
        {
            label.Text = hermes ? "● Hermes 8642 đang mở · chat thẳng" : "○ Hermes 8642 đang đóng";
            label.Foreground = hermes ? Brushes.SeaGreen : Brushes.Gray;
            label.ToolTip = AiLocal.DescribePorts(hermes, n8n) + " " + AiLocal.HermesNote;
        }
        UpdateStationStatusPanel();
        UpdateRealStatus();
    }

    private void OpenHermesChat_Click(object sender, RoutedEventArgs e) => ShowStationChat(AiLocal.Station);

    private async void OpenN8n_Click(object sender, RoutedEventArgs e)
    {
        // n8n là nút phụ: mở khung WebView2 n8n trong app.
        _currentStation = AiLocal.Station;
        _cardStation = AiLocal.Station; UpdateProfileCard();
        InputLabel.Text = "Đang xem n8n — ô này nhắn thẳng Hermes tại máy, Enter hoặc bấm Gửi";
        ChatTitle.Text = "Local — n8n AI Local tại máy (phụ)";
        ChatSubtitle.Text = "n8n tại máy văn phòng (127.0.0.1:5678) trong app. Chat Hermes thẳng: bấm Local bên trái.";
        UpdateStationStatusPanel();
        await ShowWebViewAsync(AiLocal.Station);
    }


    // V39: đặt lại mật khẩu n8n quên — sao lưu workflow+credential trước,
    // docker exec n8n user-management:reset, restart, mở trang tạo chủ mới.
    private bool _n8nResetRunning;
    private async void ResetN8nPassword_Click(object sender, RoutedEventArgs e)
    {
        if (_n8nResetRunning) { N8nResetStatus.Text = "Đang đặt lại mật khẩu n8n, chờ Hub báo xong…"; return; }
        _n8nResetRunning = true;
        try
        {
            N8nResetStatus.Text = "Đang tìm container n8n trong Docker…";
            var (psCode, psOut) = await RunDockerAsync(N8nPasswordReset.PsArgs, 30);
            var container = psCode == 0 ? N8nPasswordReset.FindContainer(psOut) : null;
            if (container is null)
            {
                N8nResetStatus.Text = "Không thấy container n8n trong Docker — bấm Bật Hermes/n8n trước (Docker Desktop chạy, container n8n có mặt), rồi bấm lại nút này.";
                return;
            }
            var stamp = N8nPasswordReset.Stamp(DateTime.Now);
            var backupDir = N8nPasswordReset.BackupDir(_paths.DataDir, stamp);
            if (MessageBox.Show(N8nPasswordReset.ConfirmText(container, backupDir),
                    "Muse Hub — đặt lại mật khẩu n8n", MessageBoxButton.YesNo) != MessageBoxResult.Yes)
            { N8nResetStatus.Text = "Đã huỷ đặt lại mật khẩu n8n, không đụng gì."; return; }

            // Container có thể đang dừng: start trước để exec sao lưu/reset được.
            await RunDockerAsync(N8nPasswordReset.StartArgs(container), 60);
            Directory.CreateDirectory(backupDir);
            N8nResetStatus.Text = $"Đang sao lưu workflow n8n vào {backupDir}…";
            var (wfCode, wfOut) = await RunDockerAsync(N8nPasswordReset.BackupWorkflowsArgs(container, stamp), 120);
            var (cpWfCode, _) = wfCode == 0
                ? await RunDockerAsync(N8nPasswordReset.CopyOutArgs(container, stamp, "workflows", backupDir), 60)
                : (-1, "");
            if (wfCode != 0 || cpWfCode != 0 ||
                !File.Exists(Path.Combine(backupDir, $"backup-workflows-{stamp}.json")))
            {
                N8nResetStatus.Text = N8nPasswordReset.BackupFailedText(
                    wfOut.Trim().Length > 0 ? wfOut.Trim() : "export workflow không ra file sao lưu.");
                return;
            }
            N8nResetStatus.Text = "Đã sao lưu workflow. Đang sao lưu credential…";
            var (crCode, _) = await RunDockerAsync(N8nPasswordReset.BackupCredentialsArgs(container, stamp), 120);
            if (crCode == 0)
                await RunDockerAsync(N8nPasswordReset.CopyOutArgs(container, stamp, "credentials", backupDir), 60);

            N8nResetStatus.Text = "Sao lưu xong. Đang reset tài khoản n8n trong container (workflow giữ nguyên)…";
            var (resetCode, resetOut) = await RunDockerAsync(N8nPasswordReset.ResetArgs(container), 120);
            if (!N8nPasswordReset.ResetSucceeded(resetCode, resetOut))
            {
                N8nResetStatus.Text = $"Reset n8n hỏng (exit {resetCode}): {resetOut.Trim()} — sao lưu vẫn ở {backupDir}, workflow chưa đụng.";
                return;
            }
            N8nResetStatus.Text = "Reset xong. Đang khởi động lại n8n, chờ cổng 5678…";
            await RunDockerAsync(N8nPasswordReset.RestartArgs(container), 120);
            var deadline = DateTime.UtcNow.AddSeconds(N8nPasswordReset.WaitSeconds);
            var open = false;
            while (DateTime.UtcNow < deadline)
            {
                open = await PortChecker.IsOpenAsync(AiLocal.Host, AiLocalLauncher.N8nPort);
                if (open) break;
                await Task.Delay(N8nPasswordReset.PollSeconds * 1000);
            }
            _localPortOpen = open;
            UpdateRealStatus();
            OpenN8n_Click(sender, e);
            try { _webView?.CoreWebView2?.Navigate(N8nPasswordReset.SetupUrl); } catch { }
            N8nResetStatus.Text = open
                ? N8nPasswordReset.DoneText(backupDir)
                : $"Đã reset + sao lưu tại {backupDir}, nhưng cổng 5678 chưa mở sau 60 giây — bấm Bật Hermes/n8n rồi Mở n8n, trang tạo tài khoản chủ mới sẽ hiện.";
            StatusText.Text = N8nResetStatus.Text;
        }
        catch (Exception ex) { N8nResetStatus.Text = $"Không đặt lại được mật khẩu n8n: {ex.Message}"; }
        finally { _n8nResetRunning = false; }
    }

    private static async Task<(int, string)> RunDockerAsync(string args, int timeoutSeconds)
    {
        try
        {
            var psi = new ProcessStartInfo("docker", args)
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            using var proc = Process.Start(psi);
            if (proc is null) return (-1, "không chạy được docker");
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return (-1, $"docker quá {timeoutSeconds} giây chưa xong");
            }
            var text = (await outTask) + (await errTask);
            return (proc.ExitCode, text);
        }
        catch (Exception ex) { return (-1, ex.Message); }
    }

    private void OpenHermes_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(AiLocal.HermesBotUrl) { UseShellExecute = true });
            StatusText.Text = "Đã mở bot Hermes dự phòng trên Telegram. Đường chính: chat thẳng khung Local qua API 8642.";
        }
        catch (Exception ex) { StatusText.Text = $"Không mở được bot Hermes: {ex.Message}"; }
    }

    private void OpenDataDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            EnsureStatusSample();
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_paths.DataDir}\"") { UseShellExecute = true });
            StatusText.Text = $"Đã mở thư mục data. Điền số thật vào {StationStatus.FileName} (mẫu: {StationStatus.SampleFileName}) rồi bấm Làm mới trạng thái trạm.";
        }
        catch (Exception ex) { StatusText.Text = $"Không mở được thư mục data: {ex.Message}"; }
    }

    private void OpenStation(string station)
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var browser = BrowserLauncher.Find(local);
            if (browser is null) { StatusText.Text = "Không tìm thấy Chrome/Edge trên máy này."; return; }
            var profile = _paths.ProfileDir(station);
            Directory.CreateDirectory(profile);
            var psi = new ProcessStartInfo { FileName = browser, UseShellExecute = false };
            var url = station == AiLocal.Station ? AiLocal.N8nUrl : WebViews.MuseUrl;
            foreach (var a in BrowserLauncher.BuildArgs(profile, url)) psi.ArgumentList.Add(a);
            Process.Start(psi);
            StatusText.Text = station == AiLocal.Station
                ? "Đã mở n8n AI Local tại máy (127.0.0.1:5678) bằng Chrome hồ sơ riêng (phụ)."
                : $"Đã mở trạm {station} trên muse.ai đúng hồ sơ riêng — đăng nhập 1 lần, lần sau bấm vào ngay.";
        }
        catch (Exception ex) { StatusText.Text = $"Không mở được trạm {station}: {ex.Message}"; }
    }

    private void OpenCurrentStation_Click(object sender, RoutedEventArgs e)
    {
        if (_currentStation is null) { StatusText.Text = "Chưa chọn trạm để mở Chrome dự phòng: bấm tên trạm khung trái trước."; return; }
        OpenStation(_currentStation);
    }

    // ---------- chat sảnh chung / riêng ----------
    private ChatStore CurrentStore() => _currentStation is null
        ? new ChatStore(_paths.HallFile)
        : new ChatStore(_paths.ChatFile(_currentStation));

    private void SeedHallIfEmpty()
    {
        var store = new ChatStore(_paths.HallFile);
        if (store.Load().Count > 0) return;
        (string Who, string Text, string Kind)[] seed =
        {
            ("Quan", "Tổng quan là khung chat chung của Cậu và các trạm (tin mẫu). @TênTrạm gọi đích danh.", "mau"),
            ("n8n", "Giám sát cơ học 0 lượt (tin mẫu).", "mau"),
            ("Beacon", "Mao Sơn Quỷ Vương ký đạt 4.100/4.264 (tin mẫu).", "mau"),
            ("Ember", "CLAIM hàng dịch · biên nhận kèm mã băm (tin mẫu).", "claim"),
            ("Milo", "Ghế ký chính khi PA2 ở lưu trữ (tin mẫu).", "mau"),
        };
        foreach (var s in seed) store.Append(s.Who, s.Text, s.Kind);
    }

    private void HallButton_Click(object sender, RoutedEventArgs e) => ShowHall();

    private void ShowHall()
    {
        _currentStation = null;
        UpdateProfileCard();
        ChatTitle.Text = "Kênh chung — mọi trạm hiện hữu";
        ChatSubtitle.Text = "Kênh chung qua Tailscale (điện thoại/Local cùng tailnet) + thẳng muse.ai từng trạm hiện hữu, không qua Telegram: @tatca = mọi trạm, @têntrạm = 1 trạm, không @ = @tatca. Hub tự điền + tự bấm gửi, kiểm ô soạn đã trống, trả lời mới hiện về đây mỗi 10 giây.";
        UpdateStationStatusPanel();
        ShowLocalChat();
        RenderChat();
    }

    private void ShowStationChat(string station) => _ = ShowStationChatAsync(station, null);

    private async Task ShowStationChatAsync(string station, string? draftToFill)
    {
        _currentStation = station;
        _cardStation = station;
        UpdateProfileCard();
        var isLocal = station == AiLocal.Station;
        ChatTitle.Text = isLocal ? "Local — Hermes nối thẳng tại máy" : $"{station} — khung chat riêng";
        ChatSubtitle.Text = isLocal
            ? "Chat thẳng Hermes API Server tại máy văn phòng (127.0.0.1:8642), không qua Telegram. Gõ tin ở ô dưới, bấm Gửi. n8n 5678 là nút phụ khung phải."
            : $"Chat {station} thật trên muse.ai ngay trong app, hồ sơ riêng của {station}, đăng nhập 1 lần.";
        UpdateStationStatusPanel();
        if (isLocal)
        {
            // Khung Local mặc định là chat Hermes thẳng (ô nhập Hub), không nhúng n8n.
            ShowLocalChat();
            InputLabel.Text = "Nhắn thẳng Hermes tại máy — Enter hoặc bấm Gửi";
            StatusText.Text = AiLocal.DescribePorts(_hermesPortOpen ?? false, _localPortOpen ?? false);
            if (!string.IsNullOrWhiteSpace(draftToFill)) InputBox.Text = draftToFill;
            InputBox.Focus();
            return;
        }
        await ShowWebViewAsync(station, draftToFill);
    }


    // ---------- WebView2 chat thật ----------
    // V42: chỉ khung Cậu đang xem nằm trong vùng hiện. Khung nền đẩy hẳn ra
    // ngoài màn hình (Margin -10000, giữ nguyên kích thước để poll/gửi nền
    // vẫn thấy ô soạn) — WebView2 là HWND airspace, Hidden/ZIndex không đủ
    // tin: khung Ember từng nổi che mọi trạm, trạm nào cũng hiện Ember.
    private void AttachFrame(WebView2 frame, string view, bool foreground)
    {
        frame.Tag = view;
        var target = foreground ? (Panel)WebViewGrid : BackgroundWebViewHost;
        if (frame.Parent is Panel old && !ReferenceEquals(old, target)) old.Children.Remove(frame);
        if (!target.Children.Contains(frame)) target.Children.Add(frame);
        if (foreground)
        {
            // V44 gốc lỗi mất kênh chat: khung nền từng bị đặt căn Left/Top +
            // Width/Height cố định; đưa về khung chính mà không trả Stretch
            // thì WebView2 co về kích thước nội dung (gần 0) — trạm nào cũng
            // trắng/mất. Khôi phục giãn đầy vùng hiện, giữ nguyên hồ sơ/phiên.
            frame.Margin = new Thickness(0);
            frame.Width = double.NaN; frame.Height = double.NaN;
            frame.MinWidth = 0; frame.MinHeight = 0;
            frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            frame.VerticalAlignment = VerticalAlignment.Stretch;
            frame.Visibility = Visibility.Visible; frame.IsHitTestVisible = true;
            Panel.SetZIndex(frame, 10);
        }
        else
        {
            frame.Width = WebViewGrid.ActualWidth > 200 ? WebViewGrid.ActualWidth : 1000;
            frame.Height = WebViewGrid.ActualHeight > 200 ? WebViewGrid.ActualHeight : 700;
            frame.HorizontalAlignment = HorizontalAlignment.Left;
            frame.VerticalAlignment = VerticalAlignment.Top;
            frame.Margin = new Thickness(-10000, 0, 0, 0);
            frame.Visibility = Visibility.Visible; frame.IsHitTestVisible = false;
            Panel.SetZIndex(frame, 0);
        }
    }

    private void MoveAllFramesToBackground()
    {
        foreach (var view in _webViewCache.Views.ToList())
        {
            var (frame, _) = _webViewCache.GetOrCreate(view, () => new WebView2());
            AttachFrame(frame, view, foreground: false);
        }
    }

    // V44 khôi phục kênh chat các trạm: gắn lại mọi khung đã mở (khung đang
    // xem giãn đầy, khung khác nền ngoài màn hình), bảo đảm thư mục hồ sơ
    // từng trạm còn nguyên — chỉ tạo thư mục thiếu, KHÔNG xoá cookie/phiên.
    private void RestoreChatChannels_Click(object sender, RoutedEventArgs e)
    {
        var restored = new List<string>();
        foreach (var st in Stations.All)
        {
            if (st.Name == AiLocal.Station) continue;
            try { Directory.CreateDirectory(WebViews.ProfileDir(_paths.Root, st.Name)); } catch { }
        }
        foreach (var view in _webViewCache.Views.ToList())
        {
            var (frame, _) = _webViewCache.GetOrCreate(view, () => new WebView2());
            AttachFrame(frame, view, foreground: _webViewActive && _webViewCurrent == view);
            restored.Add(view);
        }
        if (_webViewActive && _webViewCurrent is not null)
        {
            WebViewHost.Visibility = Visibility.Visible;
            ChatScroll.Visibility = Visibility.Collapsed;
            WebViewFallback.Visibility = Visibility.Collapsed;
            StatusText.Text = $"Đã khôi phục kênh chat: khung {_webViewCurrent} giãn đầy vùng hiện, {restored.Count} khung trạm gắn lại, hồ sơ/phiên từng trạm giữ nguyên (không xoá cookie). Bấm tên trạm khung trái để mở từng kênh.";
        }
        else
        {
            ShowHall();
            StatusText.Text = $"Đã khôi phục kênh chat các trạm: {restored.Count} khung gắn lại nền, hồ sơ/phiên từng trạm giữ nguyên (không xoá cookie). Bấm tên trạm khung trái mở kênh riêng, Kênh chung là sảnh.";
        }
    }

    // V42 cổng danh tính: khung trạm hiện email tài khoản khác mail nhãn trạm
    // thì báo rõ ngay (không tự xoá cookie/phiên của Cậu).
    private async Task WarnIfWrongAccountAsync(string view, WebView2 frame)
    {
        if (view == WebViews.HallView || view == AiLocal.Station || frame.CoreWebView2 is null) return;
        try
        {
            var raw = await frame.CoreWebView2.ExecuteScriptAsync(IdentityCheck.BuildReadScript());
            var reading = IdentityCheck.Parse(view, Stations.MailFor(view), raw);
            var label = Stations.MailFor(view).Trim().ToLowerInvariant();
            var foreign = reading.Emails.FirstOrDefault(e => label.Length > 0 && e != label);
            if (foreign is not null && !reading.Emails.Contains(label))
                StatusText.Text = $"CẢNH BÁO: khung {view} đang hiện tài khoản {foreign}, không phải {label}. Hồ sơ {view} riêng tại profiles-webview2\\{Stations.PathSegment(view)} — bấm Xoá cookie trạm đang chọn rồi đăng nhập đúng {label} trong khung {view}.";
        }
        catch { }
    }

    private void ShowLocalChat()
    {
        _webViewActive = false;
        // V40: khung trạm nền vẫn Visible (đủ kích thước, ô soạn không rộng 0)
        // nhưng nằm SAU khung chat Cậu đang xem — poll/gửi không nhảy khung.
        MoveAllFramesToBackground();
        WebViewHost.Visibility = Visibility.Hidden;
        Panel.SetZIndex(ChatScroll, 2);
        WebViewFallback.Visibility = Visibility.Collapsed;
        ChatScroll.Visibility = Visibility.Visible;
        InputBar.Visibility = Visibility.Visible;
        InputLabel.Text = _currentStation == AiLocal.Station
            ? "Nhắn thẳng Hermes tại máy — Enter hoặc bấm Gửi"
            : "Kênh chung: @tatca nội dung = mọi trạm · @têntrạm nội dung = 1 trạm · không @ = @tatca";
        RenderChat();
    }

    private async Task ShowWebViewAsync(string view, string? draftToFill = null)
    {
        _webViewActive = true;
        InputBar.Visibility = view == AiLocal.Station ? Visibility.Visible : Visibility.Collapsed;
        var seq = ++_webViewSwitchSeq;
        try
        {
            ChatScroll.Visibility = Visibility.Collapsed;
            WebViewFallback.Visibility = Visibility.Collapsed;
            WebViewHost.Visibility = Visibility.Visible;

            var (webView, created) = _webViewCache.GetOrCreate(view, () => new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x12, 0x10, 0x1D) });
            // V42: khung khác đẩy ra ngoài màn hình, chỉ khung Cậu chọn ở vùng hiện.
            MoveAllFramesToBackground();
            AttachFrame(webView, view, foreground: true);
            Panel.SetZIndex(WebViewHost, 1);
            _webView = webView;
            _webViewCurrent = view;

            if (_webViewLoaded.Contains(view) && webView.CoreWebView2 is not null)
            {
                StatusText.Text = view == WebViews.HallView
                    ? "Khung sảnh (đã mở sẵn, không nạp lại)."
                    : view == AiLocal.Station
                        ? "n8n AI Local tại máy trong app (đã mở sẵn, không nạp lại). " + AiLocal.DescribePort(_localPortOpen ?? false)
                        : $"Chat {view} thật trên muse.ai trong app (đã mở sẵn, không nạp lại).";
                try { await webView.CoreWebView2.ExecuteScriptAsync(MuseTheme.BuildThemeScript()); } catch { }
                await WarnIfWrongAccountAsync(view, webView);
                if (draftToFill is not null && view != WebViews.HallView)
                    await FillDraftAsync(view, draftToFill);
                return;
            }

            StatusText.Text = view == WebViews.HallView
                ? "Đang mở khung sảnh lần đầu…"
                : $"Đang mở khung {view} lần đầu…";
            var profile = WebViews.ProfileDir(_paths.Root, view);
            Directory.CreateDirectory(profile);
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            await webView.EnsureCoreWebView2Async(env);
            webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            try { await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(MuseTheme.BuildThemeScript()); } catch { }
            var navDone = new TaskCompletionSource<bool>();
            void OnNav(object? sender, CoreWebView2NavigationCompletedEventArgs e)
            {
                webView.CoreWebView2.NavigationCompleted -= OnNav;
                navDone.TrySetResult(e.IsSuccess);
            }
            webView.CoreWebView2.NavigationCompleted += OnNav;
            webView.Source = new Uri(WebViews.UrlFor(view));
            var navTask = await Task.WhenAny(navDone.Task, Task.Delay(TimeSpan.FromSeconds(20)));
            if (navTask != navDone.Task)
                webView.CoreWebView2.NavigationCompleted -= OnNav;
            _webViewLoaded.Add(view);
            if (seq != _webViewSwitchSeq) return; // Cậu đã đổi khung khác trong lúc nạp
            StatusText.Text = view == WebViews.HallView
                ? "Khung sảnh trong app (hồ sơ riêng sảnh chung)."
                : view == AiLocal.Station
                    ? "n8n AI Local tại máy (127.0.0.1:5678) trong app. " + AiLocal.DescribePort(_localPortOpen ?? false) + " " + AiLocal.HermesNote
                    : $"Chat {view} thật trên muse.ai trong app — đăng nhập 1 lần, phiên lưu hồ sơ riêng của {view}.";
            try { await webView.CoreWebView2.ExecuteScriptAsync(MuseTheme.BuildThemeScript()); } catch { }
            await WarnIfWrongAccountAsync(view, webView);
            if (draftToFill is not null && view != WebViews.HallView)
                await FillDraftAsync(view, draftToFill);
        }
        catch (Exception ex)
        {
            Panel.SetZIndex(WebViewFallback, 3);
            WebViewFallback.Visibility = Visibility.Visible;
            FallbackText.Text = $"Không mở được WebView2 ({ex.Message}). Cài WebView2 Evergreen chính thức của Microsoft rồi mở lại Muse Hub. Trong lúc chờ, dùng Chrome hồ sơ riêng dự phòng.";
            if (draftToFill is not null)
            {
                try { Clipboard.SetText(draftToFill); } catch { }
                StatusText.Text = "Không mở được khung muse.ai trong app — tin đã chép vào clipboard, mở Chrome dự phòng rồi dán Ctrl+V vào ô Message và bấm gửi.";
            }
            else StatusText.Text = "Thiếu/lỗi WebView2 Runtime — đã hiện hướng dẫn cài + nút Chrome dự phòng.";
        }
    }


    // V29: tự điền + tự bấm gửi vào muse.ai, kiểm ô soạn đã trống mới báo đã gửi.
    private async Task FillDraftAsync(string station, string draft)
    {
        if (_webView?.CoreWebView2 is null) return;
        if (!_hallState.TryMarkSent(station, draft, DateTime.Now))
        { StatusText.Text = $"Bỏ qua chống trùng: cùng tin đã gửi {station} trong 2 phút."; return; }
        SaveHallState();
        var (_, baseline) = await ReadStationRepliesAsync(station);
        _hallBaseline[station] = baseline.ToList();
        var status = await SendStationDirectAsync(_webView, draft);
        if (status is "sent" or "delivered")
        {
            _hallAwaiting.Add(station);
            _hallState.MarkAwaiting(station, baseline, draft, DateTime.Now); SaveHallState();
            StatusText.Text = status == "delivered"
                ? $"{station} ĐÃ NHẬN tin (đã hiện trong chat muse.ai). Trả lời mới hiện về Kênh chung mỗi 10 giây."
                : $"Đã tự điền + tự bấm gửi vào chat muse.ai của {station} (ô soạn đã trống). Trả lời mới hiện về Kênh chung mỗi 10 giây.";
            _ = PollMuseHallAsync();
            return;
        }
        if (status == "login")
        {
            StatusText.Text = $"{station} chưa đăng nhập muse.ai — đăng nhập 1 lần trong khung này rồi gửi lại từ Kênh chung.";
            return;
        }
        var copied = false;
        try { Clipboard.SetText(draft); copied = true; } catch { }
        StatusText.Text = copied
            ? $"Chưa tự gửi được vào muse.ai của {station} (tin còn trong ô soạn) — tin đã chép clipboard dự phòng, kiểm khung {station}."
            : $"Chưa tự gửi được vào muse.ai của {station} và clipboard lỗi — quay lại Kênh chung soạn lại tin.";
    }

    // V29 kênh chung: điền -> chờ nút mũi tên bật -> bấm nút gửi theo vị trí ->
    // kiểm ô soạn trống; chưa gửi thì Enter thật qua CDP -> kiểm lại; vẫn chưa thì bấm lại.
    // Chỉ báo 'sent' khi ô soạn không còn tin. Không qua Telegram.
    private async Task<string> SendStationDirectAsync(WebView2 webView, string draft)
    {
        if (webView.CoreWebView2 is null) return "notfound";
        var status = "notfound";
        for (var attempt = 0; attempt < 6; attempt++)
        {
            var raw = await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildFillScript(draft));
            status = MuseHall.ParseSendResult(raw);
            if (status == "filled") break;
            if (status == "login") return "login";
            await Task.Delay(700);
        }
        if (status != "filled") return status;
        await Task.Delay(450); // chờ React/Lexical bật nút mũi tên gửi
        for (var round = 0; round < 3; round++)
        {
            await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildClickSendScript());
            await Task.Delay(650);
            var verify = MuseHall.ParseSendResult(
                await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildVerifyDeliveredScript(draft)));
            if (verify is "sent" or "delivered") return verify;
            // Enter thật qua DevTools Protocol (synthetic KeyboardEvent bị muse.ai bỏ qua).
            try
            {
                await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildFocusComposerScript());
                await webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                    "{\"type\":\"rawKeyDown\",\"key\":\"Enter\",\"code\":\"Enter\",\"windowsVirtualKeyCode\":13,\"nativeVirtualKeyCode\":13}");
                await webView.CoreWebView2.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent",
                    "{\"type\":\"keyUp\",\"key\":\"Enter\",\"code\":\"Enter\",\"windowsVirtualKeyCode\":13,\"nativeVirtualKeyCode\":13}");
            }
            catch { /* CDP lỗi thì vòng sau bấm nút lại */ }
            await Task.Delay(650);
            verify = MuseHall.ParseSendResult(
                await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildVerifyDeliveredScript(draft)));
            if (verify is "sent" or "delivered") return verify;
        }
        return "filled-nosend";
    }

    private void InstallWebView2_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(WebViews.RuntimeDownloadUrl) { UseShellExecute = true }); StatusText.Text = "Đã mở trang cài WebView2 chính thức của Microsoft."; }
        catch (Exception ex) { StatusText.Text = $"Không mở được trang cài WebView2: {ex.Message}. Tự mở {WebViews.RuntimeDownloadUrl}"; }
    }


    private void Dispatch_Click(object sender, RoutedEventArgs e) => _ = DispatchAsync();

    private async Task DispatchAsync()
    {
        if (_hallSending) { StatusText.Text = "Sảnh đang gửi tin trước tới các trạm, chờ xong rồi gửi tiếp (chống trùng)."; return; }
        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            var last = new ChatStore(_paths.HallFile).Load().LastOrDefault(m => m.Kind == "cau");
            if (last is null)
            {
                StatusText.Text = "Thiếu nội dung: soạn @têntrạm + nội dung (ví dụ @ember alo) rồi bấm Gửi tới trạm.";
                InputBox.Focus();
                return;
            }
            // V24 chống gửi trùng: ô trống chỉ nạp lại tin cuối vào ô soạn, Cậu kiểm rồi bấm lần nữa mới gửi.
            InputBox.Text = last.Text; InputBox.Focus(); InputBox.CaretIndex = InputBox.Text.Length;
            StatusText.Text = "Đã nạp lại tin giao việc cuối vào ô soạn — kiểm nội dung rồi bấm Tự giao/Gửi tới trạm lần nữa mới gửi (không tự gửi trùng).";
            return;
        }
        var plan = HallQueue.PlanSend(text);
        if (_currentStation is null)
        {
            if (!plan.HasTarget)
            {
                CurrentStore().Append("Cậu", text, "cau");
                InputBox.Clear();
                RenderChat();
                await SendHallDirectAsync(text); // không @ = @tatca, gửi thẳng muse.ai từng trạm
                return;
            }
            if (!plan.HasContent)
            {
                StatusText.Text = $"Thiếu nội dung: tin mới chỉ gọi @{plan.Targets[0].ToLowerInvariant()}, chưa có nội dung gửi. Gõ thêm nội dung sau tên trạm rồi bấm Gửi tới trạm.";
                InputBox.Focus();
                InputBox.CaretIndex = InputBox.Text.Length;
                return;
            }
            CurrentStore().Append("Cậu", text, "cau");
            InputBox.Clear();
            RenderChat();
            await SendHallDirectAsync(text);
            return;
        }
        // Đang ở khung trạm: không @ thì gửi cho chính trạm này; có @ thì theo @.
        if (!plan.HasTarget)
        {
            await ShowStationChatAsync(_currentStation, text);
            return;
        }
        if (!plan.HasContent)
        {
            StatusText.Text = $"Thiếu nội dung: tin mới chỉ gọi @{plan.Targets[0].ToLowerInvariant()}, chưa có nội dung gửi. Gõ thêm nội dung sau tên trạm rồi bấm Gửi tới trạm.";
            InputBox.Focus();
            InputBox.CaretIndex = InputBox.Text.Length;
            return;
        }
        await DispatchToStationAsync(text);
    }

    // V14: gửi thẳng vào chat muse.ai của (các) trạm đích, tự điền + tự bấm gửi.
    private async Task DispatchToStationAsync(string text)
    {
        var plan = HallQueue.PlanSend(text);
        if (!plan.HasTarget)
        {
            StatusText.Text = "Tin chưa gọi @trạm/@tatca nên chưa biết gửi trạm nào — tin chỉ lưu sảnh tại máy.";
            return;
        }
        if (!plan.HasContent)
        {
            StatusText.Text = $"Thiếu nội dung: tin mới chỉ gọi @{plan.Targets[0].ToLowerInvariant()}, chưa có nội dung gửi. Gõ thêm nội dung sau tên trạm rồi bấm Gửi tới trạm.";
            InputBox.Focus();
            InputBox.CaretIndex = InputBox.Text.Length;
            return;
        }
        InputBox.Clear();
        await SendHallDirectAsync(text, alreadySaved: false);
    }

    private void RenderChat()
    {
        SyncHallToTailscale(); // V37 tin sảnh mới ra kênh Tailscale ngay
        ChatPanel.Children.Clear();
        var messages = CurrentStore().Load();
        if (messages.Count == 0)
            ChatPanel.Children.Add(new TextBlock { Text = "Chưa có tin nào. Gửi tin đầu tiên ở ô dưới.", Foreground = Brushes.Gray, Margin = new Thickness(0, 10, 0, 0) });
        foreach (var m in messages)
        {
            var mentions = m.Mentions.Count > 0 ? $"  → gọi {string.Join(", ", m.Mentions)}" : "";
            ChatPanel.Children.Add(new TextBlock
            {
                Text = $"{m.Sender} · {m.Time:dd/MM HH:mm}{mentions}",
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2),
            });
            ChatPanel.Children.Add(new TextBlock { Text = m.Text, TextWrapping = TextWrapping.Wrap });
        }
        ChatScroll.ScrollToEnd();
    }

    private void Send_Click(object sender, RoutedEventArgs e) => Send();
    private void InputBox_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) Send(); }

    private void Send()
    {
        if (_hallSending) { StatusText.Text = "Sảnh đang gửi tin trước tới các trạm, chờ xong rồi gửi tiếp (chống trùng)."; return; }
        var text = InputBox.Text.Trim();
        if (text.Length == 0) { StatusText.Text = "Ô soạn đang trống: gõ nội dung (@têntrạm + việc) rồi bấm Gửi."; InputBox.Focus(); return; }
        if (_currentStation is null)
        {
            var plan = HallQueue.PlanSend(text);
            if (plan.HasTarget && !plan.HasContent)
            {
                StatusText.Text = $"Thiếu nội dung: tin mới chỉ gọi @{plan.Targets[0].ToLowerInvariant()}, chưa có nội dung gửi. Gõ thêm nội dung sau tên trạm rồi bấm Gửi tới trạm.";
                InputBox.Focus();
                InputBox.CaretIndex = InputBox.Text.Length;
                return;
            }
            // V14 sảnh chung thẳng muse.ai: 1 tin Cậu gửi vào chat từng trạm.
            CurrentStore().Append("Cậu", text, "cau");
            InputBox.Clear();
            RenderChat();
            _ = SendHallDirectAsync(text);
            return;
        }
        if (_currentStation == AiLocal.Station) { _ = SendToHermesAsync(text); return; }
        CurrentStore().Append("Cậu", text, "cau");
        InputBox.Clear();
        RenderChat();
        StatusText.Text = "Đã lưu ghi chú tại máy cho khung này. Gửi thật cho trạm: nhắn trong khung muse.ai phía trên.";
    }

    // V14: sảnh chung thẳng qua khung muse.ai từng trạm, không qua Telegram/token.
    // Tự mở khung hồ sơ riêng từng trạm trong nền, điền + bấm gửi, đọc trả lời mới về sảnh.
    // V28: kiểm danh tính từng hồ sơ — đọc email muse.ai hiển thị, đối chiếu nhãn, không gỡ mail.
    private bool _identityChecking;
    private async void IdentityCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_identityChecking) { StatusText.Text = "Đang kiểm danh tính, chờ lượt này xong."; return; }
        _identityChecking = true;
        IdentityCheckButton.IsEnabled = false;
        try
        {
            var readings = new List<IdentityReading>();
            foreach (var station in Stations.All.Select(x => x.Name).Where(n => n != AiLocal.Station))
            {
                IdentityStatus.Text = $"Đang kiểm hồ sơ {station}…";
                StatusText.Text = $"Đang kiểm danh tính hồ sơ {station} (chỉ đọc trang muse.ai của hồ sơ này)…";
                try
                {
                    // V40: kiểm nền, không nhảy khung Cậu đang xem.
                    var webView = await EnsureStationWebViewAsync(station);
                    await Task.Delay(600);
                    if (webView?.CoreWebView2 is null)
                    {
                        readings.Add(new IdentityReading(station, Stations.MailFor(station), Array.Empty<string>(), "", false, "không mở được WebView2"));
                        continue;
                    }
                    var raw = await webView.CoreWebView2.ExecuteScriptAsync(IdentityCheck.BuildReadScript());
                    readings.Add(IdentityCheck.Parse(station, Stations.MailFor(station), raw));
                }
                catch (Exception ex)
                {
                    readings.Add(new IdentityReading(station, Stations.MailFor(station), Array.Empty<string>(), "", false, ex.Message));
                }
            }
            var lines = IdentityCheck.ReportLines(readings);
            IdentityStatus.Text = string.Join("\n", lines);
            try
            {
                Directory.CreateDirectory(_paths.DataDir);
                File.WriteAllText(Path.Combine(_paths.DataDir, "kiem-danh-tinh.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n" + string.Join("\n", lines));
            }
            catch { }
            var dup = IdentityCheck.DuplicateLines(readings).Count;
            StatusText.Text = dup > 0
                ? $"Kiểm danh tính xong: có {dup} nhóm hồ sơ trùng tài khoản (xem panel phải). Chưa gỡ mail, chưa đổi gì."
                : "Kiểm danh tính xong: xem từng hồ sơ ở panel phải. Chưa gỡ mail, chưa đổi gì.";
        }
        finally { _identityChecking = false; IdentityCheckButton.IsEnabled = true; }
    }

    private async Task<WebView2?> EnsureStationWebViewAsync(string station)
    {
        var (webView, created) = _webViewCache.GetOrCreate(station, () => new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x12, 0x10, 0x1D) });
        // V42: chuẩn bị khung nền ngoài màn hình, KHÔNG hiện WebViewHost,
        // KHÔNG đổi khung Cậu đang xem (gốc lỗi Ember che mọi trạm).
        AttachFrame(webView, station, foreground: _webViewActive && _webViewCurrent == station);
        if (_webViewLoaded.Contains(station) && webView.CoreWebView2 is not null) return webView;
        var profile = WebViews.ProfileDir(_paths.Root, station);
        Directory.CreateDirectory(profile);
        var env = await CoreWebView2Environment.CreateAsync(null, profile);
        await webView.EnsureCoreWebView2Async(env);
        webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        try { await webView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(MuseTheme.BuildThemeScript()); } catch { }
        var navDone = new TaskCompletionSource<bool>();
        void OnNav(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            webView.CoreWebView2.NavigationCompleted -= OnNav;
            navDone.TrySetResult(e.IsSuccess);
        }
        webView.CoreWebView2.NavigationCompleted += OnNav;
        webView.Source = new Uri(WebViews.UrlFor(station));
        var navTask = await Task.WhenAny(navDone.Task, Task.Delay(TimeSpan.FromSeconds(20)));
        if (navTask != navDone.Task) webView.CoreWebView2.NavigationCompleted -= OnNav;
        _webViewLoaded.Add(station);
        await Task.Delay(1200); // chờ muse.ai render ô soạn
        try { await webView.CoreWebView2.ExecuteScriptAsync(MuseTheme.BuildThemeScript()); } catch { }
        return webView;
    }

    private async Task<(bool Login, IReadOnlyList<string> Texts)> ReadStationRepliesAsync(string station)
    {
        if (!_webViewCache.Contains(station)) return (false, Array.Empty<string>());
        var (webView, _) = _webViewCache.GetOrCreate(station, () => new WebView2 { Visibility = Visibility.Collapsed, DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x12, 0x10, 0x1D) });
        if (webView.CoreWebView2 is null) return (false, Array.Empty<string>());
        try
        {
            var raw = await webView.CoreWebView2.ExecuteScriptAsync(MuseHall.BuildReadScript());
            return MuseHall.ParseReadResult(raw);
        }
        catch { return (false, Array.Empty<string>()); }
    }

    private async Task SendHallDirectAsync(string text, bool alreadySaved = true)
    {
        if (_hallSending) { StatusText.Text = "Sảnh đang gửi tin trước tới các trạm, chờ xong rồi gửi tiếp."; return; }
        var (targets, draft) = MuseHall.TargetsFor(text);
        if (string.IsNullOrWhiteSpace(draft)) { StatusText.Text = "Thiếu nội dung gửi sảnh."; return; }
        _hallSending = true;
        try
        {
            var results = new List<(string, string)>();
            foreach (var station in targets)
            {
                StatusText.Text = $"Đang gửi sảnh thẳng vào chat muse.ai của {station}…";
                if (!_hallState.TryMarkSent(station, draft, DateTime.Now))
                { results.Add((station, "duplicate")); continue; }
                SaveHallState();
                if (station == AiLocal.Station)
                {
                    _settings = HubSettings.Load(_paths.SettingsFile);
                    if (string.IsNullOrWhiteSpace(_settings.HermesApiKey)) { results.Add((station, "hermes-nokey")); continue; }
                    _ = SendToHermesAsync(draft, toHall: true);
                    results.Add((station, "hermes"));
                    continue;
                }
                try
                {
                    // V40: gửi nền khung trạm xếp sau, giữ nguyên khung Cậu
                    // đang xem (không đổi khung từng trạm nữa).
                    var webView = await EnsureStationWebViewAsync(station);
                    await Task.Delay(600);
                    if (webView?.CoreWebView2 is null) { _hallState.UnmarkSent(station, draft); SaveHallState(); results.Add((station, "notfound")); continue; }
                    // Mốc trả lời cũ trước khi gửi để chống trùng/tràn tin cũ vào sảnh.
                    var (_, baseline) = await ReadStationRepliesAsync(station);
                    _hallBaseline[station] = baseline.ToList();
                    _twoWay.SetBaseline(station, baseline); SaveTwoWay();
                    var status = await SendStationDirectAsync(webView, draft);
                    if (status is "sent" or "delivered")
                    {
                        _hallAwaiting.Add(station);
                        _hallState.MarkAwaiting(station, baseline, draft, DateTime.Now); SaveHallState();
                    }
                    else { _hallState.UnmarkSent(station, draft); SaveHallState(); }
                    results.Add((station, status));
                }
                catch (Exception ex) { _hallState.UnmarkSent(station, draft); SaveHallState(); results.Add((station, ex.Message)); }
            }
            // V45: trạm nhận tin sảnh (muse.ai/Hermes) = chạm kênh Tailnet.
            foreach (var (st, stt) in results)
                if (stt is "delivered" or "sent" or "hermes")
                    TailnetRollCall.TouchReply(_stationTailnet, st);
            if (_stationTailnet is not null) StationTailnetStatus.Text = _stationTailnet.DescribePresence();
            // V40: gửi xong giữ nguyên khung Cậu đang xem.
            var summary = MuseHall.SummarizeResults(results);
            new ChatStore(_paths.HallFile).Append("Hub", "Kết quả gửi sảnh: " + summary, "hub");
            if (_currentStation is null && !_webViewActive) RenderChat();
            StatusText.Text = "Kênh chung đã gửi thẳng muse.ai (không Telegram). " + summary + ". Trả lời mới hiện về Kênh chung mỗi 10 giây.";
            _ = PollMuseHallAsync();
        }
        finally { _hallSending = false; }
    }

    // V33 nối 2 chiều: đọc tin mới khung riêng MỌI trạm đã mở (không chỉ trạm
    // đang chờ trả lời sảnh) hiện trực tiếp kênh chung; trả lời chứa @tramkhac
    // được chuyển tiếp trạm->trạm qua sảnh. Lần đầu thấy trạm chỉ lấy baseline.
    private async Task PollMuseHallAsync()
    {
        if (_hallPolling) return;
        var stations = Stations.All.Select(s => s.Name)
            .Where(n => n != AiLocal.Station && (_webViewLoaded.Contains(n) || _hallAwaiting.Contains(n)))
            .ToList();
        if (stations.Count == 0) return;
        _hallPolling = true;
        try
        {
            var store = new ChatStore(_paths.HallFile);
            var added = 0;
            var relays = new List<(string From, string Target, string Text)>();
            foreach (var station in _hallState.TakeTimedOut(DateTime.Now))
            {
                _hallAwaiting.Remove(station);
                store.Append("Hub", $"{station}: QUÁ 30 PHÚT chưa thấy trả lời qua muse.ai — kiểm khung {station} (đăng nhập/phiên) rồi gửi lại.", "hub");
            }
            SaveHallState();
            foreach (var station in stations)
            {
                // V40: đọc trả lời nền, không hiện khung trạm (không nhảy).
                if (!_webViewCache.Contains(station))
                    await EnsureStationWebViewAsync(station);
                var (login, texts) = await ReadStationRepliesAsync(station);
                if (login || texts.Count == 0) continue;
                if (!_twoWay.HasBaseline(station) && !_hallAwaiting.Contains(station))
                { _twoWay.SetBaseline(station, texts); SaveTwoWay(); continue; }
                if (!_twoWay.HasBaseline(station))
                    _twoWay.SetBaseline(station, _hallBaseline.GetValueOrDefault(station) ?? new());
                var stable = _twoWay.FreshStable(station, texts, store.Load());
                SaveTwoWay(); // V36 FreshStable tự tiến baseline, không ghi đè
                foreach (var text in stable)
                {
                    var all = store.Load();
                    if (all.Any(m => m.Sender == station && m.Text == text)) continue;
                    all.Add(TwoWayChannel.HallMessage(station, text));
                    store.Save(all.OrderBy(m => m.Time).ToList());
                    added++;
                    if (TwoWayChannel.IsRelayableSender(station))
                        foreach (var target in TwoWayChannel.RelayTargets(station, text))
                            if (_twoWay.TryMarkRelay(station, target, text, DateTime.Now))
                                relays.Add((station, target, text));
                    SaveTwoWay();
                }
                if (stable.Count > 0)
                {
                    // V45: trạm trả lời = chạm kênh Tailnet thật.
                    TailnetRollCall.TouchReply(_stationTailnet, station);
                    _hallAwaiting.Remove(station);
                    _hallState.Waiting.Remove(station); SaveHallState();
                }
            }
            if (added > 0)
            {
                // V45: trả lời trạm hiện kênh chung + đồng bộ ngay ra kênh
                // Tailscale 8765 cho điện thoại/Local đọc, báo trạm chạm kênh.
                SyncHallToTailscale();
                if (_stationTailnet is not null) StationTailnetStatus.Text = _stationTailnet.DescribePresence();
                if (_currentStation is null && !_webViewActive) RenderChat();
                StatusText.Text = $"Kênh chung nhận trực tiếp {added} tin mới từ kênh riêng trạm. " +
                    (_stationTailnet is null ? "" : TailnetRollCall.DescribeTouched(_stationTailnet));
            }
            foreach (var (from, target, text) in relays)
            {
                var draft = TwoWayChannel.RelayDraft(from, target, text);
                store.Append("Hub", $"Chuyển tiếp kênh chung: {from} -> @{target}.", "hub");
                if (_currentStation is null && !_webViewActive) RenderChat();
                await SendHallDirectAsync($"@{target} {draft}", alreadySaved: false);
            }
        }
        catch { /* lượt sau đọc lại, chống trùng baseline + sảnh + khóa chuyển tiếp */ }
        finally { _hallPolling = false; }
    }

    // V12: gửi thẳng Hermes API tại máy, hiện trả lời trong khung Local.
    private async Task SendToHermesAsync(string text, bool toHall = false)
    {
        if (_hermesSending) { StatusText.Text = "Hermes đang trả lời tin trước, chờ xong rồi gửi tiếp."; return; }
        _settings = HubSettings.Load(_paths.SettingsFile); // khóa mới nhất từ gói bật API
        var store = new ChatStore(_paths.ChatFile(AiLocal.Station));
        var history = store.Load();
        store.Append("Cậu", text, "cau");
        if (!toHall)
        {
            InputBox.Clear();
            _currentStation = AiLocal.Station;
            ShowLocalChat();
        }
        if (string.IsNullOrWhiteSpace(_settings.HermesApiKey))
        {
            StatusText.Text = "Chưa có khóa API Hermes trong settings Hub — bấm Bật Hermes/n8n trong Hub trước; vẫn thiếu khóa thì kiểm .env Hermes tại máy, rồi gửi lại.";
            return;
        }
        _hermesSending = true;
        StatusText.Text = "Đang gửi thẳng Hermes tại máy (127.0.0.1:8642)…";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            using var req = new HttpRequestMessage(HttpMethod.Post, HermesApi.ResolveUrl(_settings.HermesApiUrl));
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _settings.HermesApiKey.Trim());
            req.Content = new StringContent(
                HermesApi.BuildRequestJson(HermesApi.HistoryTurns(history, text)),
                System.Text.Encoding.UTF8, "application/json");
            using var resp = await http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                StatusText.Text = HermesApi.DescribeError((int)resp.StatusCode);
                return;
            }
            var reply = HermesApi.ParseReply(body);
            if (reply is null)
            {
                StatusText.Text = "Hermes trả về không đúng định dạng chat completions — chưa ghi trả lời. Kiểm gateway/bản Hermes.";
                return;
            }
            store.Append("Hermes", reply, "hermes");
            if (toHall) new ChatStore(_paths.HallFile).Append("Local", reply, "tram");
            RenderChat();
            StatusText.Text = "Hermes đã trả lời thẳng tại máy, không qua Telegram.";
        }
        catch (Exception)
        {
            StatusText.Text = HermesApi.DescribeError(null);
        }
        finally { _hermesSending = false; _ = RefreshLocalPortAsync(); }
    }

    // ---------- thư viện ----------
    private string LibraryRoot() => LibraryRootBox.Text.Trim();

    private void ChooseLibrary_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Chọn thư mục gốc thư viện (Vault/ZeroMem/Bộ não)" };
        if (dlg.ShowDialog() == true)
        {
            LibraryRootBox.Text = dlg.FolderName;
            SaveLibraryRoot();
            ScanLibrary();
            StatusText.Text = $"Đã chọn thư mục gốc thư viện: {LibraryRoot()}";
        }
        else StatusText.Text = "Chưa đổi thư mục thư viện (đã huỷ chọn).";
    }

    private void SaveLibraryRoot()
    {
        _settings = HubSettings.Load(_paths.SettingsFile); // giữ khóa Hermes/token/AutoMode, chỉ đổi thư mục thư viện
        _settings.LibraryRoot = LibraryRoot();
        _settings.Save(_paths.SettingsFile);
    }

    private void ScanLibrary_Click(object sender, RoutedEventArgs e) { SaveLibraryRoot(); ScanLibrary(); }

    private void ScanLibrary()
    {
        if (string.IsNullOrWhiteSpace(LibraryRoot()))
        {
            LibraryStatus.Text = "✗ Chưa điền thư mục gốc thư viện. Bấm Chọn thư mục gốc… trỏ tới nơi chứa Vault/ZeroMem/Bộ não.";
            return;
        }
        _lastScan = LibraryScanner.Scan(LibraryRoot());
        if (!_lastScan.RootExists)
        {
            LibraryStatus.Text = $"✗ Chưa liên kết: thư mục gốc không tồn tại:\n{LibraryRoot()}\nBấm Chọn thư mục gốc trỏ tới nơi chứa Vault/ZeroMem/Bộ não.";
            return;
        }
        var lines = _lastScan.Groups.Select(g => g.Dir is null
            ? $"✗ {g.Name}: không có thư mục con"
            : $"✓ {g.Name}: {g.Count} file (.md/.txt/.json)");
        LibraryStatus.Text = $"✓ Đã liên kết thư mục gốc, tổng {_lastScan.Total} file:\n" + string.Join("\n", lines);
    }

    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LibraryRoot())) { StatusText.Text = "Chưa điền thư mục gốc thư viện: bấm Chọn thư mục gốc… trước."; return; }
        try
        {
            Directory.CreateDirectory(LibraryRoot());
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{LibraryRoot()}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { StatusText.Text = $"Không mở được thư mục thư viện: {ex.Message}"; }
    }

    private void LibrarySearch_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) SearchLibrary(); }
    private void LibrarySearch_Click(object sender, RoutedEventArgs e) => SearchLibrary();

    private void SearchLibrary()
    {
        if (string.IsNullOrWhiteSpace(LibrarySearchBox.Text))
        {
            LibraryResults.Text = "Gõ tên file cần tìm vào ô trên rồi bấm Tìm.";
            LibrarySearchBox.Focus();
            return;
        }
        if (_lastScan is null) ScanLibrary();
        if (_lastScan is null) { LibraryResults.Text = "Chưa quét được thư viện (xem trạng thái thư viện ở trên)."; return; }
        var hits = LibraryScanner.Search(_lastScan!, LibrarySearchBox.Text);
        LibraryResults.Text = hits.Count == 0
            ? "Không thấy file khớp tên."
            : string.Join("\n", hits.Select(h => "• " + Path.GetFileName(h)));
    }

    // ---------- shortcut ----------
    private void CreateShortcuts_Click(object sender, RoutedEventArgs e) => TryCreateShortcuts(silent: false);

    private void TryCreateShortcuts(bool silent)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            int created = 0, existed = 0;
            foreach (var dir in new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
            })
            {
                var lnk = Path.Combine(dir, "MuseHub.lnk");
                if (File.Exists(lnk)) { existed++; continue; }
                created++;
                var script = $"$s=(New-Object -ComObject WScript.Shell).CreateShortcut('{lnk}');$s.TargetPath='{exe}';$s.WorkingDirectory='{Path.GetDirectoryName(exe)}';$s.Save()";
                Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -WindowStyle Hidden -Command \"{script}\"")
                { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(10000);
            }
            if (!silent) StatusText.Text = created > 0 ? $"Đã tạo {created} shortcut MuseHub (Desktop/Startup, tự mở khi đăng nhập Windows), {existed} cái đã có sẵn." : "Shortcut MuseHub đã có sẵn trên Desktop + Startup, không tạo lại.";
        }
        catch (Exception ex) { if (!silent) StatusText.Text = $"Tạo shortcut lỗi: {ex.Message}"; }
    }

    // ---------- V10 tự cập nhật GitHub Releases ----------
    private HttpClient UpdateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MuseHub-Updater");
        if (!string.IsNullOrWhiteSpace(_settings.UpdateToken))
            http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _settings.UpdateToken.Trim());
        return http;
    }

    private async Task CheckForUpdateAsync(bool autoInstall = false)
    {
        if (_updateChecking || _updateApplying) return;
        _updateChecking = true;
        try { await CheckForUpdateCoreAsync(autoInstall); }
        finally { _updateChecking = false; }
    }

    private async Task CheckForUpdateCoreAsync(bool autoInstall = false)
    {
        var url = UpdateUrlBox.Text.Trim();
        if (Updater.IsPlaceholderUrl(url))
        {
            UpdateStatus.Text = $"Bản hiện tại {Updater.CurrentVersion}. Chưa điền URL GitHub Releases (đang là placeholder) — tạo repo, đẩy bản phát hành, điền URL latest.json 1 lần, sau đó cập nhật 1 bấm trong app.";
            UpdateButton.Content = "Cập nhật Muse Hub (kiểm bản mới)";
            return;
        }
        try
        {
            UpdateStatus.Text = $"Bản hiện tại {Updater.CurrentVersion}. Đang kiểm bản mới trên GitHub…";
            using var http = UpdateHttp();
            var json = await http.GetStringAsync(url);
            _latestRelease = Updater.ParseLatest(json);
            if (_latestRelease is null)
            {
                UpdateStatus.Text = "latest.json trên GitHub không đúng định dạng (thiếu version/exeUrl/sha256). Chưa cập nhật.";
                return;
            }
            if (Updater.IsNewer(_latestRelease.Version))
            {
                UpdateStatus.Text = $"Có bản mới {_latestRelease.Version} (đang dùng {Updater.CurrentVersion}). App tự tải, kiểm SHA-256, sao lưu bản cũ .old rồi khởi động lại — không chờ bấm.";
                UpdateButton.Content = $"Cập nhật Muse Hub lên {_latestRelease.Version}";
                UpdateRealStatus();
                if (autoInstall) await ApplyUpdateAsync(); // V47 tự cài ngay, không chờ Cậu bấm
            }
            else
            {
                UpdateStatus.Text = $"Đã là bản mới nhất ({Updater.CurrentVersion}).";
                UpdateRealStatus();
                UpdateButton.Content = "Cập nhật Muse Hub (kiểm bản mới)";
            }
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = $"Chưa kiểm được bản mới: {ex.Message}. Repo riêng tư cần token trong settings.json (UpdateToken) hoặc repo công khai.";
            UpdateRealStatus(ex.Message);
        }
    }

    private void SaveUpdateUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = UpdateUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            UpdateStatus.Text = "URL cập nhật chưa đúng dạng https://…/latest.json — chưa lưu. Dán URL latest.json GitHub Releases rồi bấm lại.";
            UpdateUrlBox.Focus();
            return;
        }
        _settings = HubSettings.Load(_paths.SettingsFile);
        _settings.UpdateLatestUrl = url;
        _settings.LibraryRoot = LibraryRootBox.Text.Trim();
        _settings.Save(_paths.SettingsFile);
        _ = CheckForUpdateAsync(autoInstall: true);
    }

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        // Nút tay giữ nguyên: chưa có thông tin bản mới thì kiểm + tự cài nếu mới hơn.
        if (_latestRelease is null || !Updater.IsNewer(_latestRelease.Version))
        { StatusText.Text = "Đang kiểm bản mới trên GitHub…"; await CheckForUpdateAsync(autoInstall: true); return; }
        await ApplyUpdateAsync();
    }

    /// <summary>V47: tải bản mới, kiểm SHA-256, sao lưu .old qua script thay exe, khởi động lại. Dùng chung tự động + nút tay.</summary>
    private async Task ApplyUpdateAsync()
    {
        if (_updateApplying || _latestRelease is null || !Updater.IsNewer(_latestRelease.Version)) return;
        _updateApplying = true;
        try
        {
            UpdateButton.IsEnabled = false;
            UpdateStatus.Text = $"Đang tải bản {_latestRelease.Version} từ GitHub…";
            using var http = UpdateHttp();
            var bytes = await http.GetByteArrayAsync(_latestRelease.ExeUrl);
            if (!Updater.VerifySha256(bytes, _latestRelease.Sha256))
            {
                UpdateStatus.Text = "SHA-256 bản tải về không khớp latest.json — dừng cập nhật, giữ nguyên bản cũ.";
                UpdateButton.IsEnabled = true;
                return;
            }
            var currentExe = Environment.ProcessPath
                ?? throw new InvalidOperationException("Không xác định được đường dẫn MuseHub.exe hiện tại.");
            var updateDir = Path.Combine(_paths.DataDir, "update");
            Directory.CreateDirectory(updateDir);
            var newExe = Path.Combine(updateDir, "MuseHub-new.exe");
            await File.WriteAllBytesAsync(newExe, bytes);
            var bat = Path.Combine(updateDir, "cap-nhat-muse-hub.bat");
            await File.WriteAllTextAsync(bat, Updater.BuildReplaceScript(currentExe, newExe));
            UpdateStatus.Text = "Đã kiểm SHA-256 đạt. App tự tắt, sao lưu bản cũ .old, thay bản mới và mở lại…";
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{bat}\"")
                { CreateNoWindow = true, UseShellExecute = false });
            Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            UpdateStatus.Text = $"Cập nhật chưa xong: {ex.Message}. Bản cũ giữ nguyên, lượt kiểm 15 phút sau tự thử lại.";
            UpdateButton.IsEnabled = true;
        }
        finally { _updateApplying = false; }
    }


    // V24 Muse Control: tab trên/phải/bảng/tự động làm việc thật, không nút để đẹp.
    private bool _autoMode = true;
    private bool _teachSending;
    private void TopTab_Click(object sender, RoutedEventArgs e)
    {
        var tab = ControlLayout.NormalizeTop((sender as Button)?.Tag as string);
        try
        {
            ShowHall();
            var dir = Path.Combine(_paths.DataDir, "ke-hoach");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, ControlLayout.TopTabSlug(tab) + ".md");
            if (!File.Exists(file)) File.WriteAllText(file, ControlLayout.TopTabChecklist(tab));
            if (tab == "Dự án") RefreshSessionStatus();
            if (tab == "Tham chiếu")
            {
                ScanLibrary();
                LibrarySearchBox.Focus();
                StatusText.Text = $"{ControlLayout.TopTabNote(tab)} Kế hoạch: {file}. Gõ tên file vào ô Tìm thư viện khung phải.";
                return;
            }
            var kept = InputBox.Text.Trim().Length > 0;
            if (!kept) InputBox.Text = ControlLayout.TopTabTemplate(tab);
            InputBox.Focus(); InputBox.CaretIndex = InputBox.Text.Length;
            StatusText.Text = $"{ControlLayout.TopTabNote(tab)} Kế hoạch: {file}."
                + (kept ? " Giữ nguyên nháp đang soạn trong ô tin." : " Mẫu tin giao việc đã điền sẵn, sửa rồi bấm Tự giao.");
        }
        catch (Exception ex) { StatusText.Text = $"Mở tab {tab} chưa xong: {ex.Message}"; }
    }
    private void RightTab_Click(object sender, RoutedEventArgs e)
        => ApplyRightTab(ControlLayout.NormalizeRight((sender as Button)?.Tag as string));
    private void ApplyRightTab(string tab)
    {
        tab = ControlLayout.NormalizeRight(tab);
        SkillPanel.Visibility = tab == "Skill" ? Visibility.Visible : Visibility.Collapsed;
        RightTabTitle.Text = tab;
        if (tab == "Xem task") RefreshSessionStatus();
        var names = Stations.All.Select(x => x.Name).ToList();
        var lines = ControlLayout.RightTabLines(tab, names, _sessions, _autoMode).ToList();
        if (tab == "Xem task")
        {
            var data = StationStatus.Load(_paths.DataDir);
            foreach (var n in names)
            {
                var sched = ProfileCard.ScheduledLines(data.For(n));
                lines.Add(sched.Count == 0 ? $"{n}: chưa có scheduled task trong data" : $"{n} task: {string.Join(" · ", sched.Select(x => x.Split('\n')[0]))}");
            }
        }
        RightTabBody.Text = string.Join("\n", lines);
        StatusText.Text = tab switch
        {
            "Xem task" => "Xem task: phiên + scheduled tasks từng trạm ở khung phải (số thật từ hồ sơ + data).",
            "Skill" => "Skill: danh sách kỹ năng nhà ở khung phải, bấm Dạy tất cả skill để gửi vào chat từng trạm.",
            "Quản lí các Muse" => "Quản lí các Muse: danh sách trạm + mail khung phải; form Thêm trạm đã mở khung trái, xoá cookie/cập nhật ở khung phải/dưới danh sách.",
            "Tài khoản Proxy" => "Tài khoản Proxy: mỗi trạm hồ sơ cookie riêng, proxy mặc định tắt/chưa gắn nên hiện cảnh báo rò IP ở khung phải.",
            "Sơ đồ Archify" => "Sơ đồ Archify: mạch liên kết trạm/thư viện/Tailscale-AI Local/dự án video ở khung phải.",
            "Harness" => "Harness: cổng kiểm lỗi trước khi giao bản ở khung phải; chưa chạy trên Windows thật, số mẫu không phải số thật.",
            _ => $"Chế độ: Tự động {(_autoMode ? "bật" : "tắt")} — bấm nút Tự động thanh trên để đổi, Tự giao gửi tin sảnh tới trạm.",
        };
        if (tab == "Quản lí các Muse") { AddStationForm.Visibility = Visibility.Visible; NewStationName.Focus(); }
    }
    private void Auto_Click(object sender, RoutedEventArgs e)
    {
        _autoMode = !_autoMode;
        AutoButton.Content = _autoMode ? "Tự động bật" : "Tự động tắt";
        try
        {
            _settings = HubSettings.Load(_paths.SettingsFile);
            _settings.AutoMode = _autoMode;
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) { StatusText.Text = $"Đổi Tự động xong nhưng chưa lưu được settings: {ex.Message}"; return; }
        StatusText.Text = _autoMode
            ? "Tự động bật: sảnh đọc trả lời trạm mỗi 10 giây (đã lưu, mở lại app vẫn bật)."
            : "Tự động tắt: ngừng đọc trả lời sảnh tự động (đã lưu). Vẫn gửi tay bằng Tự giao, trạng thái phiên vẫn làm mới.";
        if (_autoMode) _ = PollMuseHallAsync();
    }
    private void Board_Click(object sender, RoutedEventArgs e)
    {
        // Bảng khác Chat: bảng tổng trạm/phiên/task, Chat (sảnh) là khung tin.
        _currentStation = null;
        _webViewActive = false;
        WebViewHost.Visibility = Visibility.Collapsed;
        WebViewFallback.Visibility = Visibility.Collapsed;
        ChatScroll.Visibility = Visibility.Visible;
        InputBar.Visibility = Visibility.Visible;
        InputLabel.Text = "Kênh chung: @tatca nội dung = mọi trạm · @têntrạm nội dung = 1 trạm · không @ = @tatca";
        ChatTitle.Text = "Bảng — tổng trạm / phiên / task";
        ChatSubtitle.Text = "Bấm tên trạm khung trái mở chat riêng, bấm Kênh chung khung trái về kênh liên lạc chung.";
        RefreshSessionStatus();
        var data = StationStatus.Load(_paths.DataDir);
        ChatPanel.Children.Clear();
        foreach (var st in Stations.All)
        {
            var has = _sessions.TryGetValue(st.Name, out var h) && h;
            var sched = ProfileCard.ScheduledLines(data.For(st.Name));
            ChatPanel.Children.Add(new TextBlock
            {
                Text = $"{(has ? "●" : "○")} {st.Name} · {Stations.MailFor(st.Name)} · {(has ? "có phiên" : "chưa đăng nhập")}",
                FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2),
            });
            ChatPanel.Children.Add(new TextBlock
            {
                Text = sched.Count == 0 ? "Chưa có scheduled task trong data." : string.Join(" · ", sched.Select(x => x.Split('\n')[0])),
                TextWrapping = TextWrapping.Wrap,
            });
        }
        UpdateStationStatusPanel();
        StatusText.Text = ControlLayout.ProgressLine(_sessions, Stations.All.Select(x => x.Name)) + " · Bảng tổng, chưa gửi tin nào.";
    }
    private void ToggleScheduled_Click(object sender, RoutedEventArgs e)
    {
        var show = ScheduledList.Visibility != Visibility.Visible;
        ScheduledList.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        ScheduledToggle.Content = show ? "⌄" : "›";
        StatusText.Text = show ? $"Hiện scheduled tasks của {_cardStation}." : $"Ẩn scheduled tasks của {_cardStation} (bấm › hiện lại).";
    }
    private async void TeachSkills_Click(object sender, RoutedEventArgs e)
    {
        if (_teachSending || _hallSending) { SkillStatus.Text = "Đang gửi gói kỹ năng/tin sảnh trước — chờ xong rồi bấm lại, tránh gửi trùng."; return; }
        _teachSending = true; TeachSkillsButton.IsEnabled = false;
        try
        {
            var msg = SkillPack.BuildMessage();
            new ChatStore(_paths.HallFile).Append("Cậu", msg, "cau");
            SkillStatus.Text = "Đang gửi gói kỹ năng nhà vào chat muse.ai từng trạm…";
            ShowHall();
            await SendHallDirectAsync(msg);
            SkillStatus.Text = "Đã gửi gói kỹ năng nhà tới các trạm — chờ biên nhận ĐÃ NẠP trong sảnh.";
        }
        catch (Exception ex) { SkillStatus.Text = $"Dạy skill chưa xong: {ex.Message}"; }
        finally { _teachSending = false; TeachSkillsButton.IsEnabled = true; }
    }

    // V22 công cụ tải truyện của nhà (bộ tải V2 nhúng trong exe)
    private bool _taiRunning;
    private void TaiTruyen_Click(object sender, RoutedEventArgs e) =>
        TaiTruyenForm.Visibility = TaiTruyenForm.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private void TaiOpenDir_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dir = Path.Combine(_paths.DataDir, "tai-truyen");
            Directory.CreateDirectory(dir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            TaiStatus.Text = $"Thư mục tải về: {dir}";
        }
        catch (Exception ex) { TaiStatus.Text = $"Không mở được thư mục tải về: {ex.Message}"; }
    }

    private string ExtractBoTai()
    {
        var dir = Path.Combine(_paths.DataDir, "bo-tai-v2");
        Directory.CreateDirectory(dir);
        var asm = System.Reflection.Assembly.GetExecutingAssembly();
        foreach (var name in asm.GetManifestResourceNames().Where(n => n.StartsWith("bo-tai-v2/")))
        {
            var dest = Path.Combine(dir, name["bo-tai-v2/".Length..].Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            using var src = asm.GetManifestResourceStream(name)!;
            using var dst = File.Create(dest);
            src.CopyTo(dst);
        }
        return Path.Combine(dir, "cao-sach-nha.py");
    }

    private void TaiLog(string line)
    {
        TaiLogBox.AppendText(line + "\n");
        TaiLogBox.ScrollToEnd();
        var p = TaiTruyen.ParseProgress(line);
        if (p is { Total: > 0 }) { TaiProgress.Value = 100.0 * p.Value.Done / p.Value.Total; TaiStatus.Text = $"Đã tải {p.Value.Done}/{p.Value.Total} chương."; }
    }

    private async void TaiRun_Click(object sender, RoutedEventArgs e)
    {
        if (_taiRunning) { TaiStatus.Text = "Đang tải rồi — chờ lượt này xong, log ở dưới."; return; }
        var links = TaiTruyen.ParseLinks(TaiLinkBox.Text);
        var err = TaiTruyen.Validate(TaiTenBox.Text, links);
        if (err != null) { TaiStatus.Text = err; return; }
        _taiRunning = true; TaiRunButton.IsEnabled = false; TaiProgress.Value = 0;
        try
        {
            var script = ExtractBoTai();
            var outDir = TaiTruyen.OutDir(_paths.DataDir, TaiTenBox.Text);
            var (job, cand, urls) = TaiTruyen.WriteJobFiles(outDir, TaiTenBox.Text, links);
            TaiLog($"Bộ tải V2: {TaiTenBox.Text.Trim()} — {links.Count} link -> {outDir}");
            foreach (var cmd in TaiTruyen.Commands(script, outDir, job, cand, urls))
            {
                TaiLog("$ python " + string.Join(" ", cmd.Skip(1)));
                int code = await RunPythonAsync(cmd);
                TaiLog($"(exit {code}) đã có {TaiTruyen.CountDownloaded(outDir)}/{links.Count} chương tại {outDir}");
                if (code != 0) { TaiStatus.Text = $"Dừng ở bước {cmd[1]} (exit {code}). Xem log, sửa link rồi chạy lại — tải tiếp chỗ dở."; return; }
            }
            TaiProgress.Value = 100;
            TaiStatus.Text = $"Tải xong {TaiTruyen.CountDownloaded(outDir)}/{links.Count} chương: {outDir}";
        }
        catch (Exception ex) { TaiStatus.Text = $"Tải chưa xong: {ex.Message}"; TaiLog(ex.Message); }
        finally { _taiRunning = false; TaiRunButton.IsEnabled = true; }
    }

    private async Task<int> RunPythonAsync(string[] args)
    {
        foreach (var exe in new[] { "python", "py", "python3" })
        {
            try
            {
                var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in args) psi.ArgumentList.Add(a);
                using var proc = Process.Start(psi)!;
                proc.OutputDataReceived += (_, ev) => { if (ev.Data != null) Dispatcher.Invoke(() => TaiLog(ev.Data)); };
                proc.ErrorDataReceived += (_, ev) => { if (ev.Data != null) Dispatcher.Invoke(() => TaiLog(ev.Data)); };
                proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
                await proc.WaitForExitAsync();
                return proc.ExitCode;
            }
            catch (System.ComponentModel.Win32Exception) { /* thử tên python kế */ }
        }
        throw new InvalidOperationException("Máy chưa có Python. Cài Python 3 từ python.org (tick Add to PATH) rồi chạy lại.");
    }
}

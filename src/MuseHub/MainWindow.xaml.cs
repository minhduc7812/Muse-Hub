// Vỏ Muse Hub 1.0.0 viết mới hoàn toàn theo khung Muvio.
// Cookie trạm: ShardBrowser API cục bộ. Kênh trạm: Tailscale 8765.
// Mỗi nút đều nối lõi thật; chưa kiểm được ghi "chưa kiểm", không số mẫu.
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

public partial class MainWindow : Window
{
    private readonly HubPaths _paths = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuseHub"));
    private readonly ObservableCollection<StationRow> _rows = new();
    private readonly ObservableCollection<QueueJob> _jobs = new();
    private readonly ObservableCollection<TaskItem> _tasks = new();
    private readonly ObservableCollection<TaskItem> _visibleTasks = new();
    private readonly ObservableCollection<StationBoardCard> _stationCards = new();
    private string _taskFilter = "Tất cả";
    private readonly TaskStore _taskStore;
    private readonly ObservableCollection<ApprovalItem> _approvals = new();
    private readonly ApprovalStore _approvalStore;
    private readonly ObservableCollection<DailyReportItem> _dailyReports = new();
    private readonly DailyReportStore _dailyReportStore; // báo cáo ngày 1.1.53
    private readonly DurableRunStore _runStore;
    private readonly QuotaStore _quotaStore;
    private readonly ErrorStore _errorStore;
    private readonly CommandGateStore _commandStore; // duyệt lệnh AI 1.1.40
    private readonly MuseNetworkBridgeStore _bridgeStore; // cầu Muse Network qua Quan 1.1.40
    private readonly EventStore _eventStore; // sự kiện đẩy long-poll 1.1.41
    private readonly ObservableCollection<ErrorGroup> _errorGroups = new();
    private readonly ObservableCollection<RadarCard> _radarCards = new();
    // 1.1.47 mục riêng Trạm · Token · Nhịp tim
    private readonly ObservableCollection<StationStatusRow> _stationStatus = new();
    private string _stationFilter = "tat-ca";
    private readonly ObservableCollection<SubAgentPill> _pills = new();
    private readonly ObservableCollection<StartupCard> _startupCards = new();
    private readonly ObservableCollection<DecisionItem> _decisions = new();
    private string _approvalSignature = "";
    private readonly ObservableCollection<SoProposalItem> _soProposals = new();
    private readonly SoProposalStore _soStore;
    private readonly SoLocalStore _soLocal;
    private readonly SoFilteredStore _soFiltered;
    private readonly SoPkgStore _soPkg;
    private bool _soLiveReady;
    private bool _soLiveIniting;
    private string _soSignature = "";
    private readonly ObservableCollection<SeriesItem> _series = new();
    private readonly ShardBrowserClient _shard = new();
    private TailscaleHallStore _hallStore = new(); // gán file bền trong ctor (workflow bền)
    private StationTailnetRegistry _registry = null!;
    private TailscaleHallServer? _server;
    private HallBridgeCoordinator _bridge = null!;
    private CdpStationChatDriver _chatDriver = null!;
    private string _chatStation = "Quan";
    private readonly Dictionary<string, List<string>> _chatHistory = new();
    // 1.1.45 cửa sổ chat riêng từng trạm (ý muse2api): mỗi trạm một
    // tab/ListBox riêng trong Hub, badge chưa đọc, realtime long-poll.
    private readonly Dictionary<string, ListBox> _chatLists = new();
    private readonly Dictionary<string, TabItem> _chatTabs = new();
    private readonly Dictionary<string, int> _chatUnread = new();
    private readonly Dictionary<string, long> _chatLastEventSeq = new();
    private string _channelToken = "";
    private readonly PairingGate _pairing = new();
    private bool _shardOk, _hermesOpen, _n8nOpen;
    private string _portCheckNote = "";
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(15) };
    // 1.1.48: updater chạy nền streaming, chống chạy chồng + hủy được.
    private CancellationTokenSource? _updateCts;
    private bool _updateRunning;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    // 1.1.36: nhóm menu trái đang thu gọn, nhớ bền trong settings tại máy.
    private HashSet<string> _collapsedNavGroups = new();
    // 1.1.39 Glass Sidebar: thu gọn cột biểu tượng, nhớ bền settings.
    private bool _sidebarCollapsed;
    private readonly Dictionary<string,string> _navLabels = new();

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(_paths.DataDir);
        // 1.1.43: chuyển trạng thái thu gọn nhóm cũ sang nhóm mới.
        _collapsedNavGroups = HubNav.MigrateCollapsed(Settings.CollapsedNavGroups);
        _sidebarCollapsed = Settings.SidebarCollapsed;
        foreach (var b in NavPanel.Children.OfType<Button>().Where(IsNavPageButton))
            _navLabels[(string)b.Tag!] = b.Content?.ToString() ?? "";
        ApplyNavState(); ApplySidebar();
        var shardTokenFile = Path.Combine(_paths.DataDir, "shardbrowser-token.txt");
        if (File.Exists(shardTokenFile)) _shard.SetToken(File.ReadAllText(shardTokenFile));
        _taskStore = new TaskStore(Path.Combine(_paths.DataDir, "dieu-phoi.json"));
        foreach (var t in _taskStore.Load()) _tasks.Add(t);
        _approvalStore = new ApprovalStore(Path.Combine(_paths.DataDir, "duyet-quyen.json"));
        _dailyReportStore = new DailyReportStore(Path.Combine(_paths.DataDir, "bao-cao-ngay.json"));
        // Workflow bền (chưng cất Sim 23/12/2026): sảnh + seq lưu bền,
        // Hub khởi động lại không reset seq/mất lệnh; lượt chạy bền
        // run/checkpoint/chống trùng/human block/trace tại máy.
        _hallStore = new TailscaleHallStore(Path.Combine(_paths.DataDir, "sanh-tailnet.json"));
        _runStore = new DurableRunStore(Path.Combine(_paths.DataDir, "workflow-ben.json"));
        _quotaStore = new QuotaStore(Path.Combine(_paths.DataDir, "quota-tram.json"));
        _errorStore = new ErrorStore(Path.Combine(_paths.DataDir, "loi-hub.json"));
        _commandStore = new CommandGateStore(Path.Combine(_paths.DataDir, "duyet-lenh-ai.json"));
        _bridgeStore = new MuseNetworkBridgeStore(Path.Combine(_paths.DataDir, "cau-muse-network.json"));
        _eventStore = new EventStore(Path.Combine(_paths.DataDir, "su-kien-hub.json"));
        _soStore = new SoProposalStore(Path.Combine(_paths.DataDir, "so-de-xuat.json"));
        _soLocal = new SoLocalStore(Path.Combine(_paths.DataDir, "so"));
        _soFiltered = new SoFilteredStore(Path.Combine(_paths.DataDir, "so"));
        _soPkg = new SoPkgStore(Path.Combine(_paths.DataDir, "so"));
        // Du lieu So kem ban update: dong bo du lieu nhung trong exe
        // xuong kho tai may; khong nap goi roi.
        using (var seedStream = Assembly.GetExecutingAssembly()
                   .GetManifestResourceStream("MuseHub.SoLive.so-pkg-offline.json"))
        {
            if (seedStream is not null)
                _soPkg.SyncBundledData(new StreamReader(seedStream).ReadToEnd());
        }
        Stations.SetCustom(CustomStationStore.Load(_paths.CustomStationsFile));
        _registry = StationTailnetRegistry.LoadOrCreate(_paths.DataDir,
            Stations.All.Select(s => s.Name));
        _channelToken = TailscaleHall.LoadOrCreateToken(
            Path.Combine(_paths.DataDir, "tailscale-hall-token.txt"));
        _chatDriver = new CdpStationChatDriver(_shard,
            st => _rows.FirstOrDefault(r => r.Station == st)?.Proxy,
            BringHubToFront);
        _bridge = new HallBridgeCoordinator(_chatDriver, _hallStore, OnBridgeReply);
        ReloadRows();
        foreach (var j in new QueueStore(QueueFile).Load()) _jobs.Add(j);
        foreach (var s in new SeriesStore(SeriesFile).Load()) _series.Add(s);
        OverviewGrid.ItemsSource = _rows; AccountGrid.ItemsSource = _rows; NetworkGrid.ItemsSource = _rows;
        TaskGrid.ItemsSource = _visibleTasks; StationCards.ItemsSource = _stationCards;
        NewTaskStation.ItemsSource = TaskBoard.BoardStations; NewTaskStation.Text = "Beacon";
        NewTaskRole.ItemsSource = TaskBoard.BuildRoles; NewTaskRole.Text = "";
        RefreshBoard();
        RadarGrid.ItemsSource = _radarCards; StationStatusGrid.ItemsSource = _stationStatus; StationDetailRail.ItemsSource = _stationStatus; DecisionGrid.ItemsSource = _decisions; ErrorGrid.ItemsSource = _errorGroups;
        PillList.ItemsSource = _pills; StartupCardList.ItemsSource = _startupCards; ReloadStartupCards(); ReloadRadar();
        QueueGrid.ItemsSource = _jobs; SeriesGrid.ItemsSource = _series; ApprovalGrid.ItemsSource = _approvals; ReloadApprovals(force: true); DailyReportGrid.ItemsSource = _dailyReports; ReloadDailyReports(); SoGrid.ItemsSource = _soProposals; ReloadSo(force: true);
        ArchifyList.ItemsSource = ArchifyMap.Links.Select(l => $"{l.From} → {l.To}").ToList();
        RefreshKeys(); RefreshQueueStatus(); RefreshDesk(); BuildStationChatTabs();
        foreach (var m in new ChatStore(_paths.HallFile).Load())
        {
            HallList.Items.Add(HallSources.Format(m.Sender, null, m.Text, m.Source, m.Kind));
            SeedChatHistory(m.Sender, m.Text);
        }
        StartChannel(); _ = WatchChatEventsAsync();
        _updateTimer.Tick += async (_, _) => await CheckUpdateAsync(silent: true);
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        _updateTimer.Start(); _statusTimer.Start();
        _ = RefreshStatusAsync();
        _ = CheckUpdateAsync(silent: true);
    }

    private string QueueFile => Path.Combine(_paths.DataDir, "xuong-hang-doi.json");
    private string SeriesFile => Path.Combine(_paths.DataDir, "bo-truyen.json");
    private HubSettings Settings => HubSettings.Load(_paths.SettingsFile);
    private void Log(string text) => RailLog.Text = text;
    private void ReloadRows()
    {
        _rows.Clear();
        foreach (var s in Stations.All) _rows.Add(StationRow.From(s.Name));
        NavStationSummary.Text = $"Trạm: {_rows.Count}, phiên chưa kiểm";
    }
    private List<StationRow> SelectedRows() => _rows.Where(r => r.Selected).ToList();

    // ---- Điều hướng ----
    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string id) return;
        ShowPage(id);
    }
    private void ShowPage(string id)
    {
        var pages = new Dictionary<string, FrameworkElement>
        {
            ["tong-quan"] = Page_tong_quan, ["dieu-phoi"] = Page_dieu_phoi, ["radar-quyet-dinh"] = Page_radar_quyet_dinh, ["duyet-quyen"] = Page_duyet_quyen, ["so-da-loc"] = Page_so_da_loc, ["kiem-duyet-so"] = Page_kiem_duyet_so, ["sanh-chat"] = Page_sanh_chat, ["bao-cao-ngay"] = Page_bao_cao_ngay, ["mang-tram"] = Page_mang_tram, ["tram"] = Page_tram, ["tai-khoan"] = Page_tai_khoan, ["thu-vien"] = Page_thu_vien,
            ["bo-truyen"] = Page_bo_truyen, ["xuong"] = Page_xuong,
            ["ai-local"] = Page_ai_local, ["kho-khoa"] = Page_kho_khoa,
            ["cai-dat"] = Page_cai_dat,
        };
        foreach (var (k, v) in pages) v.Visibility = k == id ? Visibility.Visible : Visibility.Collapsed;
        // Mở trang trong nhóm đang thu (vd qua ô tìm) thì sổ nhóm đó
        // ra để Cậu thấy mình đang ở đâu; thu tay sau vẫn được.
        if (_collapsedNavGroups.Remove(HubNav.GroupIdOf(id)))
        { SaveCollapsedNavGroups(); ApplyNavState(); }
        MarkActiveNav(id);
        // Sổ nhúng thật trong Hub: chỉ khởi tạo WebView2 khi trang Sổ hiện
        // (khởi tạo lúc trang ẩn dễ trắng/lỗi rồi phải mở web ngoài).
        if (id == "so-da-loc" && !_soLiveReady) _ = InitSoLiveAsync();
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
        foreach (var b in NavPanel.Children.OfType<Button>().Where(IsNavPageButton))
        {
            bool active = (b.Tag as string) == id;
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
                h.Content = HubNav.HeaderLabel(group, collapsed);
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

    // ---- Trạng thái thật ----
    private async Task RefreshStatusAsync()
    {
        ReloadApprovals(); ReloadSo(); ReloadRadar(); ReloadDailyReports();
        _hermesOpen = await PortChecker.IsOpenAsync("127.0.0.1", AiLocalLauncher.HermesPort);
        _n8nOpen = await PortChecker.IsOpenAsync("127.0.0.1", AiLocalLauncher.N8nPort);
        var probe = await _shard.ProbeAsync();
        _shardOk = probe.Ok;
        if (probe.Ok && probe.Profiles is not null)
            foreach (var row in _rows)
            {
                var p = probe.Profiles.FirstOrDefault(x =>
                    ShardBrowserRules.MatchesStation(x.Name, row.Station));
                row.Session = p is null ? "chưa có hồ sơ" : p.Running ? "đang mở" : "có hồ sơ, chưa mở";
            }
        var presence = _registry.DescribePresence();
        foreach (var row in _rows)
            row.Channel = _registry.IsOnline(row.Station) ? "đang chạm kênh" : "chưa chạm kênh";
        OverviewGrid.Items.Refresh(); AccountGrid.Items.Refresh(); NetworkGrid.Items.Refresh(); RefreshBoard(); RefreshDesk();
        NetworkStatus.Text = MuseNetwork.Summary() + " · cầu chuyển: Quản gia qua kênh 8765";
        RailNetwork.Content = MuseNetwork.Summary();
        var withProfile = _rows.Count(r => r.Session != "chưa kiểm" && r.Session != "chưa có hồ sơ");
        NavStationSummary.Text = _shardOk
            ? $"Trạm có hồ sơ ShardBrowser: {withProfile}/{_rows.Count}"
            : "Trạm có phiên: chưa kiểm (ShardBrowser chưa chạy)";
        OverviewStatus.Text =
            $"Kênh Tailnet: {(_server?.Running == true ? $"mở tại {_server.BindIp}:8765" : "chưa mở")} · " +
            $"{AiLocalLauncher.StatusLine(_hermesOpen, _n8nOpen)} · ShardBrowser: {probe.Message}";
        AiLocalStatus.Text = AiLocalLauncher.StatusLine(_hermesOpen, _n8nOpen) +
            " · AI Local chạm kênh 8765 bằng khóa riêng trạm Local." +
            (_portCheckNote.Length > 0 ? "\n" + _portCheckNote : "");
        ShardStatus.Text = "ShardBrowser: " + probe.Message;
        RailStations.Content = $"Trạm: {_rows.Count} · {presence}";
        RailTailnet.Content = _server?.Running == true
            ? $"Tailnet 8765: mở {_server.BindIp}" : "Tailnet 8765: chưa mở";
        RailShard.Content = _shardOk ? "ShardBrowser: đang chạy" : "ShardBrowser: chưa kiểm/chưa cài";
        RailAiLocal.Content = AiLocalLauncher.StatusLine(_hermesOpen, _n8nOpen);
    }
    private async void RefreshStatus_Click(object sender, RoutedEventArgs e) => await RefreshStatusAsync();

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
            _tray ??= new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Visible = true,
                Text = "Muse Hub",
            };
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
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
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
    private void UpdateChat(string station, int index, string line)
    {
        if (!_chatHistory.TryGetValue(station, out var lines) || index < 0 || index >= lines.Count) return;
        lines[index] = line;
        if (_chatLists.TryGetValue(station, out var list)
            && index < list.Items.Count)
        { list.Items[index] = line; ScrollListToLatest(list); }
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

    // ---- Tài khoản & Proxy / ShardBrowser ----
    private void FilterAccounts_Click(object sender, RoutedEventArgs e) =>
        AccountGrid.ItemsSource = StationTable.Filter(_rows, AccountSearch.Text, null).ToList();
    private async void ShardProbe_Click(object sender, RoutedEventArgs e) => await RefreshStatusAsync();
    private async void SaveShardToken_Click(object sender, RoutedEventArgs e)
    {
        var t = ShardTokenBox.Password.Trim();
        if (t.Length == 0) { Log("Ô token ShardBrowser đang trống."); return; }
        var f = Path.Combine(_paths.DataDir, "shardbrowser-token.txt");
        File.WriteAllText(f, t);
        _shard.SetToken(t); ShardTokenBox.Clear();
        Log("Đã lưu token ShardBrowser tại máy, đang kiểm tra lại…");
        await RefreshStatusAsync();
    }
    private async void OpenProfile_Click(object sender, RoutedEventArgs e)
    {
        var sel = SelectedRows();
        if (sel.Count == 0) { MessageBox.Show("Chọn ít nhất một trạm (cột Chọn)."); return; }
        foreach (var row in sel)
        {
            var r = await _shard.StartAsync(row.Station, row.Proxy);
            row.LastResult = r.Message;
            row.Session = r.Ok ? "đang mở" : "chưa kiểm";
        }
        AccountGrid.Items.Refresh();
    }
    private async void StopProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedRows().Count == 0) { MessageBox.Show("Chọn ít nhất một trạm (cột Chọn)."); return; }
        foreach (var row in SelectedRows())
        {
            var r = await _shard.StopAsync(row.Station);
            row.LastResult = r.Message;
            if (r.Ok) row.Session = "có hồ sơ, chưa mở";
        }
        AccountGrid.Items.Refresh();
    }
    private void BulkOn_Click(object sender, RoutedEventArgs e)
    { Log($"Đã bật {StationTable.SetEnabled(_rows, true)} trạm đã chọn."); AccountGrid.Items.Refresh(); OverviewGrid.Items.Refresh(); }
    private void BulkOff_Click(object sender, RoutedEventArgs e)
    { Log($"Đã tắt {StationTable.SetEnabled(_rows, false)} trạm đã chọn (sảnh bỏ qua trạm tắt)."); AccountGrid.Items.Refresh(); OverviewGrid.Items.Refresh(); }
    private async void BulkCheck_Click(object sender, RoutedEventArgs e)
    {
        await RefreshStatusAsync();
        foreach (var row in SelectedRows())
            row.LastResult = $"{row.Session} · kênh {row.Channel} · token {row.Token}";
        AccountGrid.Items.Refresh();
    }
    private void IdentityCheck_Click(object sender, RoutedEventArgs e)
    {
        var lines = _rows.Select(r =>
            $"{r.Station}: nhãn {r.Mail} · hồ sơ {r.Profile} · phiên {r.Session} · " +
            "mail thật trong Settings: chưa kiểm (mở hồ sơ ShardBrowser, xem Settings từng trạm)");
        MessageBox.Show(string.Join("\n", lines), "Kiểm danh tính từng hồ sơ");
    }
    private void AddStation_Click(object sender, RoutedEventArgs e)
    {
        var err = CustomStationStore.Add(_paths.CustomStationsFile,
            NewStationName.Text.Trim(), NewStationMail.Text.Trim());
        if (err is not null) { MessageBox.Show(err); return; }
        Stations.SetCustom(CustomStationStore.Load(_paths.CustomStationsFile));
        _registry = StationTailnetRegistry.LoadOrCreate(_paths.DataDir, Stations.All.Select(s => s.Name));
        ReloadRows(); Log("Đã thêm trạm và cấp khóa kênh riêng tại máy.");
    }

    // ---- Thư viện ----
    private string LibraryRoot => Settings.LibraryRoot ?? _paths.DefaultLibrary;
    private void ScanLibrary_Click(object sender, RoutedEventArgs e)
    {
        var scan = LibraryScanner.Scan(LibraryRoot);
        LibraryGrid.ItemsSource = LibraryFiles.Scan(LibraryRoot).ToList();
        LibraryStatus.Text = scan.RootExists
            ? $"Thư viện {LibraryRoot}: {scan.Total} file thật quét tại máy " +
              $"({string.Join(", ", scan.Groups.Select(g => $"{g.Name} {g.Count}"))})."
            : $"Chưa thấy thư mục thư viện {LibraryRoot}.";
    }
    private void OpenLibrary_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(LibraryRoot);
        Process.Start(new ProcessStartInfo(LibraryRoot) { UseShellExecute = true });
    }
    private void HashFile_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryGrid.SelectedItem is LibraryFileRow row)
            MessageBox.Show($"{row.Name}\nSHA-256 rút gọn: {LibraryFiles.Sha256Short(row.Path)}");
        else MessageBox.Show("Chọn một file trong bảng thư viện trước.");
    }
    private void SendFile_Click(object sender, RoutedEventArgs e)
    {
        if (LibraryGrid.SelectedItem is not LibraryFileRow row || SelectedRows().Count == 0)
        { MessageBox.Show("Chọn file trong Thư viện và chọn trạm đích ở Tài khoản & Proxy."); return; }
        var destDir = Path.Combine(LibraryRoot, "file-tram-gui");
        Directory.CreateDirectory(destDir);
        foreach (var station in SelectedRows())
        {
            var dest = Path.Combine(destDir, $"{station.Station}-{row.Name}");
            File.Copy(row.Path, dest, overwrite: true);
            station.LastResult = $"Đã đặt file {row.Name} vào thư viện cho trạm, SHA {LibraryFiles.Sha256Short(dest)}; chờ trạm biên nhận";
            _hallStore.Add("Quan", station.Station, $"BIEN-NHAN thư viện: đã đặt file {row.Name} cho {station.Station}, SHA {LibraryFiles.Sha256Short(dest)}", clientId: Guid.NewGuid().ToString("N"));
        }
        Log("Đã đặt file vào thư viện Hub + ghi biên nhận sảnh/8765 kèm mã băm; trạm nhận phải biên nhận lại, Cậu không trung chuyển.");
    }

    // ---- Bộ truyện ----
    private void AddSeries_Click(object sender, RoutedEventArgs e)
    {
        if (SeriesName.Text.Trim().Length == 0) { MessageBox.Show("Chưa nhập tên bộ truyện/dự án."); return; }
        _series.Add(new SeriesItem
        {
            Name = SeriesName.Text.Trim(),
            Chapters = int.TryParse(SeriesChapters.Text, out var n) ? n : 0,
            Author = SeriesAuthor.Text.Trim(), Cover = SeriesCover.Text.Trim(),
            Updated = DateTime.Now.ToString("dd/MM/yyyy HH:mm"),
        });
        new SeriesStore(SeriesFile).Save(_series);
        SeriesGrid.Items.Refresh();
    }
    private void ShelfGate_Click(object sender, RoutedEventArgs e)
    {
        if (SeriesGrid.SelectedItem is SeriesItem s)
            SeriesStatus.Text = $"{s.Name}: {s.ShelfGate()}. Không tự vẽ bìa.";
        else MessageBox.Show("Chọn một dòng bộ truyện trước.");
    }
    private void SaveCharacters_Click(object sender, RoutedEventArgs e)
    {
        if (SeriesGrid.SelectedItem is not SeriesItem s)
        { MessageBox.Show("Chọn một dòng bộ truyện trước."); return; }
        s.Characters = SeriesName.Text.Trim().Length > 0 ? SeriesName.Text.Trim() : s.Characters;
        new SeriesStore(SeriesFile).Save(_series);
        SeriesGrid.Items.Refresh();
        SeriesStatus.Text = $"Đã ghi hồ sơ nhân vật cho {s.Name} tại máy.";
    }

    // ---- Xưởng ----
    private void RefreshQueueStatus() => QueueStatus.Text =
        $"Đang chạy {_jobs.Count(j => j.State == "đang chạy")} · chờ {_jobs.Count(j => j.State == "chờ")} · " +
        $"lỗi {_jobs.Count(j => j.State == "lỗi")} · xong {_jobs.Count(j => j.State == "xong")}. " +
        string.Join(" ", _jobs.Select(j => j.Bell(DateTime.Now)).Where(b => b.Length > 0).Distinct());
    private async void AddJob_Click(object sender, RoutedEventArgs e)
    {
        if (JobTitle.Text.Trim().Length == 0) { MessageBox.Show("Chưa nhập tên việc."); return; }
        _jobs.Add(new QueueJob
        {
            Title = JobTitle.Text.Trim(), Station = JobStation.Text.Trim(),
            Project = JobProject.Text.Trim(),
        });
        new QueueStore(QueueFile).Save(_jobs); RefreshQueueStatus();
        var st = JobStation.Text.Trim();
        if (st.Length > 0)
            await SendHall($"{(st.StartsWith("@") ? st : "@" + st)} Việc Xưởng: {JobTitle.Text.Trim()}" +
                (JobProject.Text.Trim().Length > 0 ? $" · dự án {JobProject.Text.Trim()}" : ""));
    }
    private void RetryJob_Click(object sender, RoutedEventArgs e)
    {
        if (QueueGrid.SelectedItem is QueueJob j && QueueStore.Retry(j))
        { new QueueStore(QueueFile).Save(_jobs); QueueGrid.Items.Refresh(); RefreshQueueStatus(); }
        else MessageBox.Show("Chỉ thử lại riêng việc đang lỗi.");
    }
    private void StopJob_Click(object sender, RoutedEventArgs e)
    {
        if (QueueGrid.SelectedItem is QueueJob j && QueueStore.Stop(j))
        { new QueueStore(QueueFile).Save(_jobs); QueueGrid.Items.Refresh(); RefreshQueueStatus(); }
    }
    private void JobReceipt_Click(object sender, RoutedEventArgs e)
    {
        if (QueueGrid.SelectedItem is QueueJob j)
            MessageBox.Show($"{j.Title}\nTrạm {j.Station} · {j.State} · lần thử {j.Attempts}\n" +
                $"Biên nhận: {(j.Receipt.Length > 0 ? j.Receipt : "chưa có biên nhận")}\n{j.Bell(DateTime.Now)}");
    }

    // ---- AI Local: ghế thật tại máy văn phòng ----
    private static void RunCmd(string command) => Process.Start(new ProcessStartInfo("cmd.exe",
        "/c " + command) { UseShellExecute = true });
    // Lệnh Hermes/n8n là PowerShell: chạy powershell.exe, thu kết quả hiện rõ.
    // 1.1.0 chạy qua cmd.exe nên hỏng im lặng, cổng 8642 không bao giờ mở.
    private static async Task<string> RunPowerShellAsync(string command)
    {
        var psi = new ProcessStartInfo("powershell.exe",
            "-NoProfile -ExecutionPolicy Bypass -Command \"" + command.Replace("\"", "\\\"") + "\"")
        { UseShellExecute = false, RedirectStandardOutput = true,
          RedirectStandardError = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var text = ((await outTask) + "\n" + (await errTask)).Trim();
        return text.Length > 0 ? text : $"(PowerShell thoát mã {p.ExitCode}, không có dòng kết quả)";
    }
    private void AiLocalNote(string text)
    {
        LocalList.Items.Add(text);
        LocalList.ScrollIntoView(LocalList.Items[^1]);
        Log(text);
    }
    private async Task<bool> CheckPortsAsync(string prefix)
    {
        _hermesOpen = await PortChecker.IsOpenAsync("127.0.0.1", AiLocalLauncher.HermesPort);
        _n8nOpen = await PortChecker.IsOpenAsync("127.0.0.1", AiLocalLauncher.N8nPort);
        _portCheckNote = AiLocalLauncher.DescribeCheck(_hermesOpen, _n8nOpen, DateTime.Now);
        AiLocalStatus.Text = AiLocalLauncher.StatusLine(_hermesOpen, _n8nOpen) +
            " · AI Local chạm kênh 8765 bằng khóa riêng trạm Local.\n" + _portCheckNote;
        RailAiLocal.Content = AiLocalLauncher.StatusLine(_hermesOpen, _n8nOpen);
        if (prefix.Length > 0) AiLocalNote(prefix + _portCheckNote);
        return _hermesOpen;
    }
    private async void StartAiLocal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AiLocalStatus.Text = "Đang bật Hermes/n8n: ghi .env Hermes (2 đường) + khởi động lại gateway…";
            AiLocalNote("[AI Local] Đang bật Hermes/n8n lúc " + DateTime.Now.ToString("HH:mm:ss") + "…");
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var settings = Settings;
            var key = AiLocalLauncher.EnsureHermesEnv(profile, settings.HermesApiKey);
            settings.HermesApiKey = key;
            settings.Save(_paths.SettingsFile);
            AiLocalLauncher.EnsureFiles(_paths.DataDir);
            AiLocalNote("[AI Local] Đã ghi API_SERVER_* vào %LOCALAPPDATA%\\hermes\\.env và " +
                "%USERPROFILE%\\.hermes\\.env (sao lưu .bak trước sửa), khóa đồng bộ settings Hub tại máy.");
            var hermesOut = AiLocalLauncher.MaskSecrets(
                await RunPowerShellAsync(AiLocalLauncher.HermesDiagnoseCommand()), key);
            foreach (var line in hermesOut.Split('\n'))
                if (line.Trim().Length > 0) AiLocalNote("[Hermes] " + line.Trim());
            AiLocalLauncher.AppendLog(_paths.DataDir, hermesOut);
            if (hermesOut.Contains("HERMES_NOT_FOUND"))
            {
                AiLocalNote("[AI Local] Không thấy lệnh hermes trong PATH — mở Hermes một lần tại máy rồi bấm Bật lại.");
                await CheckPortsAsync("[AI Local] ");
                return;
            }
            var n8nOut = await RunPowerShellAsync(AiLocalLauncher.N8nStartCommand());
            AiLocalNote("[AI Local] n8n: " + n8nOut.Replace("\r", " ").Replace("\n", " · "));
            for (var waited = 0; waited <= AiLocalLauncher.WaitSeconds; waited += AiLocalLauncher.PollSeconds)
            {
                var note = waited is 0 or 30 or 60 ? $"[AI Local] Sau {waited} giây: " : "";
                if (await CheckPortsAsync(note)) { AiLocalNote("[AI Local] Hermes 8642 MỞ."); break; }
                if (waited < AiLocalLauncher.WaitSeconds)
                {
                    AiLocalStatus.Text = $"Đang chờ Hermes mở cổng 8642… đã chờ {waited} giây (tối đa 60).";
                    await Task.Delay(TimeSpan.FromSeconds(AiLocalLauncher.PollSeconds));
                }
            }
            if (!_hermesOpen)
                AiLocalNote("[AI Local] Hermes vẫn ĐÓNG sau 60 giây. Log đầy đủ: " +
                    AiLocalLauncher.LogPath(_paths.DataDir) +
                    " — chụp trang AI Local này gửi Quản gia, đừng bấm Bật dồn dập.");
            _ = RefreshStatusAsync();
        }
        catch (Exception ex) { AiLocalNote("[AI Local] Bật Hermes/n8n lỗi: " + ex.Message); }
    }
    private async void CheckAiLocal_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            AiLocalStatus.Text = "Đang kiểm cổng Hermes 8642 / n8n 5678…";
            await CheckPortsAsync("[AI Local] ");
            _ = RefreshStatusAsync();
        }
        catch (Exception ex) { AiLocalNote("[AI Local] Kiểm cổng lỗi: " + ex.Message); }
    }
    private bool _monitorBusy;
    private async void EnableMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (_monitorBusy) { Log("Lịch chuông 15/30/45 đang đăng ký, chờ kết quả."); return; }
        _monitorBusy = true;
        try
        {
            var script = AiLocalLauncher.EnsureFiles(_paths.DataDir);
            var psi = new ProcessStartInfo("schtasks.exe")
            { UseShellExecute = false, RedirectStandardOutput = true,
              RedirectStandardError = true, CreateNoWindow = true };
            foreach (var arg in AiLocalLauncher.MonitorTaskArgs(script))
                psi.ArgumentList.Add(arg);
            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("không khởi động được schtasks.exe");
            var outTask = proc.StandardOutput.ReadToEndAsync();
            var errTask = proc.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await proc.WaitForExitAsync(timeout.Token);
            var text = ((await outTask) + "\n" + (await errTask)).Trim();
            var msg = AiLocalLauncher.DescribeMonitorResult(proc.ExitCode, text);
            AiLocalNote("[AI Local] " + msg);
        }
        catch (Exception ex)
        {
            AiLocalNote("[AI Local] Bật lịch chuông 15/30/45 lỗi: " + ex.Message
                + " — Hub vẫn chạy, không thoát.");
        }
        finally { _monitorBusy = false; }
    }
    private void ResetN8n_Click(object sender, RoutedEventArgs e)
    {
        var stamp = N8nPasswordReset.Stamp(DateTime.Now);
        var backup = N8nPasswordReset.BackupDir(_paths.DataDir, stamp);
        if (MessageBox.Show(N8nPasswordReset.ConfirmText(N8nPasswordReset.ContainerName, backup),
                "Đặt lại mật khẩu n8n", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Directory.CreateDirectory(backup);
        RunCmd($"docker {N8nPasswordReset.BackupWorkflowsArgs(N8nPasswordReset.ContainerName, stamp)} && " +
               $"docker {N8nPasswordReset.CopyOutArgs(N8nPasswordReset.ContainerName, stamp, "workflows", backup)} && " +
               $"docker {N8nPasswordReset.ResetArgs()} && docker {N8nPasswordReset.RestartArgs()}");
        Log(N8nPasswordReset.DoneText(backup));
    }
    private void BeeBudget_Click(object sender, RoutedEventArgs e)
    {
        var budget = int.TryParse(BeeBudgetBox.Text, out var n) ? n : 0;
        BeeStatus.Text = BeeBudget.Describe(budget, 0) +
            " Trích Sổ đã lọc gửi AI Local; không Sổ gốc vào mô hình miễn phí.";
    }
    private async void SendLocal_Click(object sender, RoutedEventArgs e)
    {
        var text = LocalInput.Text.Trim();
        if (text.Length == 0) return;
        var budget = int.TryParse(BeeBudgetBox.Text, out var n) ? n : 0;
        LocalList.Items.Add("[Cậu → @local] " + text);
        if (!BeeBudget.CanCallModel(budget, 0))
        {
            LocalList.Items.Add("[Local] " + BeeBudget.Describe(budget, 0));
            return;
        }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            var key = Settings.HermesApiKey;
            if (!string.IsNullOrWhiteSpace(key))
                http.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", key);
            var json = HermesApi.BuildRequestJson(HermesApi.HistoryTurns(Array.Empty<ChatMessage>(), text));
            var res = await http.PostAsync(HermesApi.ResolveUrl(Settings.HermesApiUrl),
                new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
            var body = await res.Content.ReadAsStringAsync();
            LocalList.Items.Add("[Local] " + (HermesApi.ParseReply(body)
                ?? HermesApi.DescribeError((int)res.StatusCode, body)));
        }
        catch (Exception ex) { LocalList.Items.Add("[Local] Hermes chưa trả lời: " + ex.Message); }
        LocalInput.Clear();
    }

    // ---- Kho khóa ----
    private void RefreshKeys() => KeyGrid.ItemsSource =
        KeyVault.List(_paths.DataDir, _registry).ToList();
    private void RefreshKeys_Click(object sender, RoutedEventArgs e) => RefreshKeys();
    private void ApprovePairing_Click(object sender, RoutedEventArgs e)
    {
        var st = _pairing.ApprovePending();
        Log(st is null ? "Chưa có trạm nào xin ghép." : $"Đã duyệt ghép trạm {st}; trạm tự nhận khóa riêng qua Tailnet, không qua chat.");
        if (st is not null) MessageBox.Show($"Đã duyệt ghép trạm {st}. Trạm sẽ tự nhận khóa và điểm danh.");
    }
    private void CopyChannelKey_Click(object sender, RoutedEventArgs e)
    {
        var (ok, text, message) = TailscaleHall.ChannelKeyCopy(_channelToken);
        if (ok && text is not null) Clipboard.SetText(text);
        KeyCopyStatus.Text = message;
        Log(message);
    }
    private void CopyStationIdentity_Click(object sender, RoutedEventArgs e)
    {
        var row = SelectedRows().FirstOrDefault();
        if (row is null) { MessageBox.Show("Chọn trạm ở Tài khoản & Proxy trước."); return; }
        var text = _registry.ClipboardForStation(row.Station, _server?.BindIp ?? "127.0.0.1");
        if (text is null) { MessageBox.Show("Trạm này chưa có danh tính kênh."); return; }
        Clipboard.SetText(text);
        Log($"Đã chép danh tính kênh của {row.Station} (không hiện khóa trên giao diện).");
    }

    // ---- Cài đặt / cập nhật / Archify / Harness ----
    // 1.1.48 sửa treo vòng lặp: tải streaming nền + tiến trình % + hủy,
    // SHA tăng dần, chép .old streaming, cầu chì lượt tự động theo phiên
    // bản, không chạy chồng, không việc nặng nào trên luồng giao diện.
    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (_updateRunning) { _updateCts?.Cancel(); return; }
        await CheckUpdateAsync(silent: false);
    }
    private async Task CheckUpdateAsync(bool silent)
    {
        if (_updateRunning) return;
        _updateRunning = true;
        _updateCts = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        var ct = _updateCts.Token;
        var attempts = new UpdateAttemptStore(
            UpdateAttemptStore.FilePath(_paths.DataDir));
        try
        {
            var url = Updater.ResolveLatestUrl(Settings.UpdateLatestUrl);
            using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            string? json = null;
            var fallbackUsed = false;
            for (var attempt = 1; attempt <= 3 && json is null; attempt++)
            {
                try
                {
                    using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    cts.CancelAfter(TimeSpan.FromSeconds(90));
                    json = await http.GetStringAsync(url, cts.Token);
                }
                catch (HttpRequestException ex) when (!fallbackUsed
                    && Updater.ShouldFallbackToDefault(url, (int?)ex.StatusCode ?? 0))
                {
                    fallbackUsed = true;
                    url = Updater.DefaultLatestUrl;
                    attempt--;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                { throw; }
                catch when (attempt < 3) { await Task.Delay(TimeSpan.FromSeconds(5 * attempt), ct); }
            }
            var latest = Updater.ParseLatest(json!);
            if (latest is null || !Updater.IsAcceptableUpdate(latest.Version))
            {
                attempts.Clear();
                RailUpdate.Content = $"Cập nhật: {Updater.CurrentVersion} mới nhất/chưa có bản mới";
                if (!silent) MessageBox.Show($"Hub {Updater.CurrentVersion}: chưa có bản mới hơn.");
                return;
            }
            if (silent && !attempts.ShouldAutoAttempt(latest.Version, DateTime.UtcNow))
            {
                RailUpdate.Content = $"Cập nhật: bản {latest.Version} đã dừng tự tải sau {UpdateAttemptStore.MaxAutoAttempts} lượt lỗi, bấm Kiểm bản mới ngay để thử lại";
                Log($"Cầu chì cập nhật: dừng tự tải bản {latest.Version} để không treo vòng lặp. Cậu bấm Kiểm bản mới ngay trong Cài đặt khi muốn thử lại.");
                return;
            }
            // Ghi lượt trước khi tải: treo/đóng cứng giữa chừng vẫn tính lượt.
            attempts.RecordAttempt(latest.Version, DateTime.UtcNow);
            CheckUpdateButton.Content = "Hủy tải bản mới";
            var lastShown = -1;
            var progress = new Progress<UpdateProgress>(pr =>
            {
                if (pr.Percent == lastShown && pr.Phase.StartsWith("Đang tải")) return;
                lastShown = pr.Percent;
                RailUpdate.Content = $"Cập nhật {latest.Version}: {pr.Describe()} — bấm Hủy tải bản mới trong Cài đặt để dừng";
            });
            var exe = Environment.ProcessPath!;
            var newExe = exe + ".new";
            await UpdateDownload.DownloadAsync(http, latest.ExeUrl, newExe,
                latest.Sha256, progress, ct);
            await UpdateDownload.CopyAsync(exe, exe + ".old", progress, ct);
            RailUpdate.Content = $"Cập nhật {latest.Version}: tải/kiểm SHA xong, đang thay exe và mở lại";
            Directory.CreateDirectory(_paths.DataDir);
            var batPath = Updater.ReplaceScriptPath(_paths.DataDir);
            await File.WriteAllTextAsync(batPath,
                Updater.BuildReplaceScript(exe, newExe, Updater.UpdateLogPath(_paths.DataDir)),
                new System.Text.UTF8Encoding(false), ct);
            var (cmdFile, cmdArgs) = Updater.ReplaceCommand(batPath);
            Process.Start(new ProcessStartInfo(cmdFile, cmdArgs)
            { UseShellExecute = false, CreateNoWindow = true,
              WindowStyle = ProcessWindowStyle.Hidden });
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            RailUpdate.Content = "Cập nhật: đã hủy tải bản mới";
            Log("Đã hủy tải bản mới, Hub giữ bản hiện tại, không mất dữ liệu/Sổ.");
        }
        catch (Exception ex)
        {
            RailUpdate.Content = "Cập nhật: chưa tải được bản mới, Hub vẫn chạy bản hiện tại";
            Log("Cập nhật chưa xong: " + ex.Message);
            if (!silent) MessageBox.Show("Chưa tải được bản mới: " + ex.Message);
        }
        finally
        {
            _updateRunning = false;
            CheckUpdateButton.Content = "Kiểm bản mới ngay";
            _updateCts?.Dispose();
            _updateCts = null;
        }
    }
    private void OpenData_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(_paths.DataDir) { UseShellExecute = true });
    private void BackupData_Click(object sender, RoutedEventArgs e)
    {
        var dest = Path.Combine(_paths.Root, "sao-luu-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Directory.CreateDirectory(dest);
        foreach (var f in Directory.GetFiles(_paths.DataDir))
            File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), overwrite: true);
        Log("Đã sao lưu dữ liệu Hub tại " + dest);
    }
    private void OpenArchifyPage_Click(object sender, RoutedEventArgs e)
    {
        var i = ArchifyList.SelectedIndex;
        if (i >= 0 && i < ArchifyMap.Links.Length) ShowPage(ArchifyMap.Links[i].Page);
        else MessageBox.Show("Chọn một dòng sơ đồ Archify trước.");
    }
    private async void RunHarness_Click(object sender, RoutedEventArgs e)
    {
        await RefreshStatusAsync();
        var items = HarnessGate.Run(_shardOk, _server?.Running == true,
            _hermesOpen, _n8nOpen, Updater.CurrentVersion);
        HarnessList.ItemsSource = items.Select(i => $"{i.State} · {i.Name} — {i.Detail}").ToList();
        HarnessVerdict.Text = "Harness: " + HarnessGate.Verdict(items) +
            " (kiểm tại máy này; chưa chạy Windows thật thì chưa khép)";
    }
    private void OpenNetwork_Click(object sender, RoutedEventArgs e)
    {
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        { FileName = "https://muse.ai", UseShellExecute = true });
        Log("Đã mở muse.ai: Thêm kết nối → Sao chép liên kết → mở bằng hồ sơ trạm đích.");
    }



    // ---- Radar & hộp quyết định & quota (1.1.34) ----
    private void ReloadRadar()
    {
        var decisions = RadarQuota.DecisionBox(_approvalStore.Load(),
            _runStore.Load(), _soStore.Load(), _commandStore.Load());
        var cards = RadarQuota.Radar(TaskBoard.BoardStations, _tasks,
            _runStore.Load(), decisions, _runStore.SilenceAlerts(),
            _quotaStore.Load());
        _radarCards.Clear(); foreach (var c in cards) _radarCards.Add(c);
        _pills.Clear();
        foreach (var pill in SubAgentPills.Build(_tasks, _runStore.Load())) _pills.Add(pill);
        PillEmpty.Visibility = _pills.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _decisions.Clear(); foreach (var d in decisions) _decisions.Add(d);
        RadarGrid.Items.Refresh(); DecisionGrid.Items.Refresh();
        // Chọn sẵn việc chờ đầu tiên để Cậu bấm Duyệt/Từ chối ngay,
        // không phải mò chọn dòng trước (lỗi 1.1.34: hộp quyết định
        // không có nút duyệt, Cậu không bấm duyệt được).
        if (DecisionGrid.SelectedItem is null && _decisions.Count > 0)
            DecisionGrid.SelectedIndex = 0;
        RadarSummary.Text = RadarQuota.Summary(cards, decisions) +
            " · quota chưa báo ghi chưa đo, không bịa số." +
            (_eventStore.Latest is { } latestEvent
                ? $" · Sự kiện gần nhất {latestEvent.Label}"
                : " · Sự kiện: chưa có.");
        _errorGroups.Clear();
        foreach (var g in _errorStore.Load().OrderByDescending(g => g.LastSeen)) _errorGroups.Add(g);
        ErrorGrid.Items.Refresh();
        ErrorSummary.Text = _errorStore.Summary() + " Sức khỏe bản: " +
            string.Join(" · ", _errorStore.ReleaseHealth().Select(h => $"{h.Version}: {h.Groups} nhóm/{h.Events} lượt/{h.Open} mở"));
        SetNavLabel(NavRadar, decisions.Count > 0
            ? $"⚡  Radar & Quyết định ({decisions.Count} chờ)" : "⚡  Radar & Quyết định");
        RailRadar.Content = $"Radar: {decisions.Count} chờ phán · " +
            $"{cards.Count(c => c.State == "co-the-ket")} có thể kẹt";
    }
    private void ResolveError_Click(object sender, RoutedEventArgs e)
    {
        if (ErrorGrid.SelectedItem is not ErrorGroup g)
        { RadarStatus.Text = "Chọn một nhóm lỗi trước."; return; }
        RadarStatus.Text = _errorStore.Resolve(g.Fingerprint)
            ? $"Đã đóng lỗi [{g.Fingerprint}] {g.Title}; gặp lại sẽ cắm cờ tái phát."
            : "Không thấy nhóm lỗi để đóng.";
        ReloadRadar();
    }
    private void RefreshRadar_Click(object sender, RoutedEventArgs e)
    { ReloadRadar(); RadarStatus.Text = "Đã đọc lại radar/hộp quyết định/quota tại máy."; }

    // ---- 1.1.47 mục riêng Trạm · Token · Nhịp tim ----
    private void ReloadStationStatus()
    {
        var decisions = RadarQuota.DecisionBox(_approvalStore.Load(),
            _runStore.Load(), _soStore.Load(), _commandStore.Load());
        // Dao quota 27/12/2026: gop data/quota-hub.json (tao-quota-json.py)
        // vao quota san co; file thieu/hong thi giu so cu, khong bia so.
        var quotas = QuotaIsland.Merge(_quotaStore.Load(),
            Path.Combine(_paths.DataDir, "quota-hub.json"));
        var cards = RadarQuota.Radar(TaskBoard.BoardStations, _tasks,
            _runStore.Load(), decisions, _runStore.SilenceAlerts(), quotas);
        var rows = StationStatusBoard.Build(TaskBoard.BoardStations, cards,
            quotas, _registry.Presence(),
            st => _rows.FirstOrDefault(r => r.Station == st)?.Enabled != false);
        var shown = StationStatusBoard.Filter(rows, _stationFilter, StationSearch.Text);
        _stationStatus.Clear(); foreach (var r in shown) _stationStatus.Add(r);
        StationStatusGrid.Items.Refresh();
        StationStatusSummary.Text = StationStatusBoard.Summary(rows) +
            $" · đang hiện {shown.Count} dòng.";
    }
    private void StationFilter_Click(object sender, RoutedEventArgs e)
    {
        _stationFilter = (sender as Button)?.Tag as string ?? "tat-ca";
        ReloadStationStatus();
    }
    private void StationSearch_Click(object sender, RoutedEventArgs e) =>
        ReloadStationStatus();
    private void RefreshStationStatus_Click(object sender, RoutedEventArgs e)
    {
        ReloadRadar(); ReloadStationStatus();
        StationStatusNote.Text = "Đã đọc lại hạn mức/nhịp tim tại máy; số chưa báo ghi chưa đo.";
    }
    private void ToggleStation_Click(object sender, RoutedEventArgs e)
    {
        var st = (sender as Button)?.Tag as string ?? "";
        var row = _rows.FirstOrDefault(r => r.Station == st);
        if (row is null) { StationStatusNote.Text = "Không thấy trạm " + st; return; }
        row.Enabled = !row.Enabled;
        AccountGrid.Items.Refresh(); OverviewGrid.Items.Refresh();
        StationStatusNote.Text = $"Đã {(row.Enabled ? "bật" : "tắt")} trạm {st} trong sảnh.";
        ReloadStationStatus();
    }
    private void OpenStationChat_Click(object sender, RoutedEventArgs e)
    {
        var st = (sender as Button)?.Tag as string ?? "";
        if (st.Length == 0) return;
        OpenChatWindow(st); ShowPage("sanh-chat");
    }
    private void OpenDecision_Click(object sender, RoutedEventArgs e)
    {
        if (DecisionGrid.SelectedItem is not DecisionItem d)
        { RadarStatus.Text = "Chọn một việc trong hộp quyết định trước."; return; }
        ShowPage(d.Page);
        Log($"Mở {d.SourceLabel} [{d.Id}] của {d.Station}: {d.Title}");
    }
    private void OpenDecisionChat_Click(object sender, RoutedEventArgs e)
    {
        if (DecisionGrid.SelectedItem is not DecisionItem d)
        { RadarStatus.Text = "Chọn một việc trong hộp quyết định trước."; return; }
        OpenChatWindow(d.Station); ShowPage("sanh-chat");
    }
    private void ApproveDecision_Click(object sender, RoutedEventArgs e) => DecideDecision(true);
    private void RejectDecision_Click(object sender, RoutedEventArgs e) => DecideDecision(false);
    // Quyết ngay trong hộp quyết định theo đúng nguồn việc: lượt bền
    // chờ duyệt (human block), duyệt quyền, đề xuất sửa Sổ. Kết quả
    // ghi sảnh gọi đúng trạm như các trang duyệt riêng.
    private void DecideDecision(bool approve)
    {
        if (DecisionGrid.SelectedItem is not DecisionItem d)
        { RadarStatus.Text = "Chưa có việc nào chờ phán trong hộp quyết định."; return; }
        var note = DecisionNote.Text.Trim();
        string text;
        if (d.Source == "workflow-ben")
        {
            var (run, error) = _runStore.DecideApproval(d.Id, approve, note, "Cậu");
            if (run is null) { RadarStatus.Text = error ?? "Không quyết được."; ReloadRadar(); return; }
            text = $"DUYET-LUOT-BEN [{run.RunId}] {(approve ? "ĐÃ DUYỆT, chạy tiếp từ checkpoint" : "ĐÃ TỪ CHỐI")}: {d.Title}" +
                (note.Length > 0 ? ". Ghi chú: " + note : "");
        }
        else if (d.Source == "duyet-quyen")
        {
            var (item, error) = _approvalStore.Decide(d.Id, approve, note, "Cậu");
            if (item is null) { RadarStatus.Text = error ?? "Không quyết được."; ReloadRadar(); return; }
            text = $"DUYET-QUYEN [{item.Id}] {item.StateLabel}: {item.Title}" +
                (note.Length > 0 ? ". Ghi chú: " + note : "") +
                ". Trạm thi hành theo quyết định này.";
            ReloadApprovals(force: true);
        }
        else if (d.Source == "duyet-lenh")
        {
            var (item, error) = _commandStore.Decide(d.Id, approve, note, "Cậu");
            if (item is null) { RadarStatus.Text = error ?? "Không quyết được."; ReloadRadar(); return; }
            text = $"DUYET-LENH [{item.Id}] {item.StateLabel}: {item.Title} — lệnh: {item.Command}" +
                (note.Length > 0 ? ". Lý do/ghi chú: " + note : "") +
                (approve ? ". Trạm nhận chạy qua POST /commands/execute rồi biên nhận."
                         : ". Cấm chạy lệnh này.");
        }
        else if (d.Source == "kiem-duyet-so")
        {
            var (item, error) = _soStore.Decide(d.Id, approve, note, "Cậu");
            if (item is null) { RadarStatus.Text = error ?? "Không quyết được."; ReloadRadar(); return; }
            text = $"SO-KIEM-DUYET [{item.Id}] {item.StateLabel}: tab {item.Tab} ô {item.Range}: {item.OldValue} → {item.NewValue}" +
                (note.Length > 0 ? ". Ghi chú: " + note : "") +
                (approve
                    ? ". Quản gia sửa Google Sổ gốc kèm sao lưu/mã băm/nhật ký, AI Local đồng bộ kho Hub rồi biên nhận."
                    : ". Không ghi Sổ.");
            ReloadSo(force: true);
        }
        else { RadarStatus.Text = $"Nguồn việc lạ «{d.Source}», chưa quyết tại đây được."; return; }
        _hallStore.Add("Cậu", d.Station, text, "radar-quyet-dinh", "local", Guid.NewGuid().ToString("N"));
        new ChatStore(_paths.HallFile).Append("Cậu", text, "radar-quyet-dinh", "local");
        HallList.Items.Add(HallSources.Format("Cậu", d.Station, text, "local", "radar-quyet-dinh"));
        DecisionNote.Clear();
        ReloadRadar();
        RadarStatus.Text = $"Đã {(approve ? "duyệt" : "từ chối")} [{d.Id}] của {d.Station}, kết quả đã ghi sảnh gọi đúng trạm đó.";
        Log(RadarStatus.Text);
    }
    private void TransferAtCap_Click(object sender, RoutedEventArgs e)
    {
        // Chuyển lượt đang sống đầu tiên của trạm chạm trần sang trạm
        // quota còn tốt nhất, kèm tóm tắt checkpoint; không trạm nào
        // báo quota còn lượt thì dừng rõ, không đoán.
        var atCap = _quotaStore.Load().Where(q => q.AtCap).Select(q => q.Station).ToList();
        if (atCap.Count == 0)
        { RadarStatus.Text = "Chưa trạm nào báo quota chạm trần (quota chưa đo không kết luận)."; return; }
        var run = _runStore.Load().FirstOrDefault(r => r.IsActive
            && r.State != "cho-duyet" && atCap.Contains(r.Station));
        if (run is null)
        { RadarStatus.Text = "Trạm chạm trần không có lượt bền đang sống để chuyển (lượt chờ duyệt đứng yên chờ Cậu phán)."; return; }
        var best = _quotaStore.BestStation(run.Station);
        if (best is null)
        { RadarStatus.Text = "Chưa trạm nào báo quota còn lượt để nhận việc chuyển."; return; }
        var (moved, error) = _runStore.Transfer(run.RunId, best,
            "quota chạm trần, checkpoint: " + (run.Checkpoint.Length > 0 ? run.Checkpoint : run.Title), "Cậu");
        if (moved is null) { RadarStatus.Text = error ?? "Không chuyển được."; return; }
        _hallStore.Add("Cậu", moved.Station,
            $"CHUYEN-VIEC [{moved.RunId}] → {moved.Station}: {moved.Title}. Tóm tắt: {moved.Checkpoint}",
            "jobs", "local", Guid.NewGuid().ToString("N"));
        ReloadRadar();
        RadarStatus.Text = $"Đã chuyển [{moved.RunId}] sang {moved.Station} kèm tóm tắt, chờ trạm CLAIM lại.";
        Log(RadarStatus.Text);
    }


    // ---- Báo cáo hàng ngày 1.1.53 (Trạm Chính -> Quan -> Cậu) ----
    private void ReloadDailyReports()
    {
        var q = DailyReportSearch?.Text ?? "";
        var state = DailyReportPendingOnly?.IsChecked == true ? "cho-trinh" : "";
        var items = _dailyReportStore.List(query: q, state: state);
        var selectedId = (DailyReportGrid.SelectedItem as DailyReportItem)?.Id;
        _dailyReports.Clear();
        foreach (var r in items) _dailyReports.Add(r);
        DailyReportGrid.Items.Refresh();
        var pending = _dailyReportStore.PendingCount;
        var total = _dailyReportStore.Load().Count;
        DailyReportSummary.Text =
            $"Báo cáo ngày: {pending} chờ trình Cậu · {total} bản lưu bền data/bao-cao-ngay.json tại máy" +
            (items.Count != total ? $" · đang lọc thấy {items.Count}" : "") + ".";
        SetNavLabel(NavDailyReports, pending > 0
            ? $"☰  Báo cáo ngày ({pending} chờ trình)" : "☰  Báo cáo ngày");
        var sel = _dailyReports.FirstOrDefault(r => r.Id == selectedId)
            ?? _dailyReports.FirstOrDefault();
        if (sel is not null) DailyReportGrid.SelectedItem = sel;
        else DailyReportDetail.Text = total == 0
            ? "Chưa có báo cáo ngày nào. Trạm Chính gửi qua POST /daily-reports bằng khóa Chính, bản báo cáo sẽ nằm tại tab này, không trôi theo chat."
            : "Không có báo cáo khớp bộ lọc hiện tại.";
    }
    private void RefreshDailyReports_Click(object sender, RoutedEventArgs e)
    { ReloadDailyReports(); DailyReportStatus.Text = "Đã đọc lại báo cáo ngày từ bao-cao-ngay.json tại máy."; }
    private void DailyReportFilter_Click(object sender, RoutedEventArgs e) => ReloadDailyReports();
    private void DailyReportGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DailyReportGrid.SelectedItem is not DailyReportItem r) return;
        DailyReportDetail.Text =
            $"{r.Title}\nNgày {r.Date} · mốc {r.Slot} · nguồn {r.SourceStation} · nhận {r.CreatedAt} · {r.StateLabel}" +
            (r.PresentedAt.Length > 0 ? $" · trình {r.PresentedAt} bởi {r.PresentedBy}" : "") +
            $"\nSHA-256 {r.Sha256}\n\n{r.Body}";
    }
    private void CopyDailyReport_Click(object sender, RoutedEventArgs e)
    {
        if (DailyReportGrid.SelectedItem is not DailyReportItem r)
        { DailyReportStatus.Text = "Chọn một báo cáo trong bảng trước."; return; }
        Clipboard.SetText(r.Body);
        DailyReportStatus.Text = $"Đã sao chép toàn văn [{r.Id}] {r.Date} {r.Slot} để trình Cậu.";
    }
    private void MarkDailyReportPresented_Click(object sender, RoutedEventArgs e)
    {
        if (DailyReportGrid.SelectedItem is not DailyReportItem sel)
        { DailyReportStatus.Text = "Chọn một báo cáo CHỜ TRÌNH trong bảng trước."; return; }
        var (item, error) = _dailyReportStore.MarkPresented(sel.Id, "Quan");
        if (item is null) { DailyReportStatus.Text = error ?? "Không đánh dấu được."; return; }
        ReloadDailyReports();
        DailyReportStatus.Text = $"Đã đánh dấu [{item.Id}] {item.Date} {item.Slot} ĐÃ TRÌNH CẬU lúc {item.PresentedAt}.";
        Log(DailyReportStatus.Text);
    }

    // ---- Duyệt quyền ----
    private void ReloadApprovals(bool force = false)
    {
        var items = _approvalStore.VisibleFor("Quan");
        var signature = string.Join("|", items.Select(a => a.Id + a.State + a.Note));
        if (!force && signature == _approvalSignature) return;
        _approvalSignature = signature;
        _approvals.Clear();
        foreach (var a in items) _approvals.Add(a);
        ApprovalGrid.Items.Refresh();
        var pending = items.Count(a => a.State == "pending");
        ApprovalSummary.Text =
            $"Hàng duyệt: {pending} chờ duyệt · {items.Count(a => a.State == "approved")} đã duyệt · " +
            $"{items.Count(a => a.State == "rejected")} đã từ chối (lưu data/duyet-quyen.json tại máy).";
        var pendingCommands = _commandStore.PendingCount;
        SetNavLabel(NavApprovals, pending + pendingCommands > 0
            ? $"⛨  Duyệt quyền ({pending} chờ · {pendingCommands} lệnh)" : "⛨  Duyệt quyền");
        RailApprovals.Content = $"Duyệt quyền: {pending} chờ · lệnh AI: {pendingCommands} chờ";
    }
    private void RefreshApprovals_Click(object sender, RoutedEventArgs e)
    { ReloadApprovals(force: true); ApprovalStatus.Text = "Đã đọc lại hàng duyệt từ duyet-quyen.json tại máy."; }
    private void ApproveApproval_Click(object sender, RoutedEventArgs e) => DecideApproval(true);
    private void RejectApproval_Click(object sender, RoutedEventArgs e) => DecideApproval(false);
    private void DecideApproval(bool approve)
    {
        if (ApprovalGrid.SelectedItem is not ApprovalItem sel)
        { ApprovalStatus.Text = "Chọn một yêu cầu CHỜ DUYỆT trong bảng trước."; return; }
        var (item, error) = _approvalStore.Decide(sel.Id, approve, ApprovalNote.Text, "Cậu");
        if (item is null) { ApprovalStatus.Text = error ?? "Không quyết được."; ReloadApprovals(force: true); return; }
        var text = $"DUYET-QUYEN [{item.Id}] {item.StateLabel}: {item.Title}" +
            (item.Note.Length > 0 ? ". Ghi chú: " + item.Note : "") +
            ". Trạm thi hành theo quyết định này.";
        _hallStore.Add("Cậu", item.Station, text, "duyet-quyen", "local", Guid.NewGuid().ToString("N"));
        new ChatStore(_paths.HallFile).Append("Cậu", text, "duyet-quyen", "local");
        HallList.Items.Add(HallSources.Format("Cậu", item.Station, text, "local", "duyet-quyen"));
        ApprovalNote.Clear();
        ReloadApprovals(force: true);
        ApprovalStatus.Text = $"Đã {item.StateLabel.ToLowerInvariant()} [{item.Id}] của {item.Station}, " +
            "kết quả đã ghi sảnh gọi đúng trạm đó.";
        Log(ApprovalStatus.Text);
    }

    // ---- Kiểm duyệt Sổ ----
    private void ReloadSo(bool force = false)
    {
        var items = _soStore.VisibleFor("Quan");
        var local = _soLocal.Status();
        var signature = string.Join("|", items.Select(a => a.Id + a.State + a.Note))
            + "#" + local.Sha256 + local.Bytes;
        if (!force && signature == _soSignature) return;
        _soSignature = signature;
        _soProposals.Clear();
        foreach (var a in items) _soProposals.Add(a);
        SoGrid.Items.Refresh();
        var pending = items.Count(a => a.State == "pending");
        SoSummary.Text =
            $"Đề xuất sửa Sổ: {pending} chờ kiểm duyệt · {items.Count(a => a.State == "approved")} đã duyệt · " +
            $"{items.Count(a => a.State == "rejected")} đã từ chối (lưu data/so-de-xuat.json tại máy).";
        SetNavLabel(NavSo, pending > 0 ? $"✓  Kiểm duyệt Sổ ({pending} chờ)" : "✓  Kiểm duyệt Sổ");
        SoLocalStatus.Text = local.Exists
            ? $"Kho Sổ local: data/so/so-goc.xlsx · {local.Bytes} byte · SHA-256 {local.Sha256} · sửa {local.ModifiedAt}. Trạm thường không tải file này."
            : "Kho Sổ local: chưa có data/so/so-goc.xlsx — AI Local nạp bản sao lưu đã kiểm qua POST /so-local/file bằng khóa Local.";
    }
    private void RefreshSo_Click(object sender, RoutedEventArgs e)
    { ReloadSo(force: true); SoStatus.Text = "Đã đọc lại đề xuất sửa Sổ và kho Sổ local tại máy."; }
    private void ApproveSo_Click(object sender, RoutedEventArgs e) => DecideSo(true);
    private void RejectSo_Click(object sender, RoutedEventArgs e) => DecideSo(false);
    private void DecideSo(bool approve)
    {
        if (SoGrid.SelectedItem is not SoProposalItem sel)
        { SoStatus.Text = "Chọn một đề xuất CHỜ KIỂM DUYỆT trong bảng trước."; return; }
        var (item, error) = _soStore.Decide(sel.Id, approve, SoNote.Text, "Cậu");
        if (item is null) { SoStatus.Text = error ?? "Không quyết được."; ReloadSo(force: true); return; }
        var text = $"SO-KIEM-DUYET [{item.Id}] {item.StateLabel}: tab {item.Tab} ô {item.Range}: {item.OldValue} → {item.NewValue}" +
            (item.Note.Length > 0 ? ". Ghi chú: " + item.Note : "") +
            (item.State == "approved"
                ? ". Quản gia sửa Google Sổ gốc kèm sao lưu/mã băm/nhật ký, AI Local đồng bộ kho Hub rồi biên nhận."
                : ". Không ghi Sổ.");
        _hallStore.Add("Cậu", item.Station, text, "so-de-xuat", "local", Guid.NewGuid().ToString("N"));
        new ChatStore(_paths.HallFile).Append("Cậu", text, "so-de-xuat", "local");
        HallList.Items.Add(HallSources.Format("Cậu", item.Station, text, "local", "so-de-xuat"));
        SoNote.Clear();
        ReloadSo(force: true);
        SoStatus.Text = $"Đã {item.StateLabel.ToLowerInvariant()} [{item.Id}] của {item.Station}, " +
            "kết quả đã ghi sảnh gọi đúng trạm đó.";
        Log(SoStatus.Text);
    }
    // ---- Sổ Live nguyên xi trong Hub (WebView2 + cầu nối dữ liệu Hub) ----
    private async Task InitSoLiveAsync()
    {
        if (_soLiveReady || _soLiveIniting) return;
        _soLiveIniting = true;
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null,
                Path.Combine(_paths.DataDir, "webview2-so"));
            await SoLiveView.EnsureCoreWebView2Async(env);
            SoLiveView.CoreWebView2.Settings.AreDevToolsEnabled = false;
            await SoLiveView.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                SoLiveBridge.ShimJs);
            SoLiveView.CoreWebView2.WebMessageReceived += OnSoLiveMessage;
            // Nhúng thật trong Hub: không cửa sổ mới, không điều hướng ra
            // web App Script/trình duyệt ngoài từ trang Sổ.
            SoLiveView.CoreWebView2.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                SoLiveStatus.Text = "Sổ chạy trong Hub — đã chặn mở cửa sổ/trình duyệt ngoài.";
            };
            SoLiveView.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (e.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                    || e.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    SoLiveStatus.Text = "Sổ chạy trong Hub — đã chặn điều hướng ra web ngoài.";
                }
            };
            NavigateSoLive();
            _soLiveReady = true;
        }
        catch (Exception ex)
        {
            SoLiveStatus.Text = "Chưa mở được Sổ nhúng trong Hub: " + ex.Message
                + " — bấm Tải lại Sổ; Hub không mở trình duyệt web ngoài.";
        }
        finally { _soLiveIniting = false; }
    }
    private void NavigateSoLive()
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("MuseHub.SoLive.index.html");
        if (stream is null) { SoLiveStatus.Text = "Thiếu index.html Sổ Live trong gói Hub."; return; }
        using var reader = new StreamReader(stream);
        SoLiveView.NavigateToString(reader.ReadToEnd());
        var st = _soPkg.Status();
        SoLiveStatus.Text = st.Exists && st.Error.Length == 0 && !st.IsSeed
            ? $"Giao diện/logic App Script Sổ v{st.Version} nguyên xi · dữ liệu cố định offline trong Hub, mốc {st.MetaUpdated} · SHA-256 {st.Sha256}. Hàm ghi chuyển qua cổng kiểm duyệt."
            : st.IsSeed
            ? "Giao diện/logic App Script Sổ nguyên xi · bản này chưa kèm dữ liệu Sổ thật (chỉ hạt giống) — dữ liệu thật đi kèm bản update riêng, không nạp gói rời."
            : "Giao diện/logic App Script Sổ nguyên xi · Hub chưa có kho dữ liệu Sổ offline tại máy.";
    }
    private void ReloadSoLive_Click(object sender, RoutedEventArgs e)
    {
        if (!_soLiveReady) { _ = InitSoLiveAsync(); return; }
        NavigateSoLive(); Log("Đã tải lại Sổ Live trong Hub từ gói dữ liệu tại máy.");
    }
    private async void OnSoLiveMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // Đọc cả tin object (shim mới) lẫn tin chuỗi JSON (shim cũ):
        // đọc sai dạng mà nuốt lỗi im lặng làm giao diện treo
        // "Đang mở cuốn sổ…" vì lời gọi không bao giờ được trả lời.
        string? asString = null;
        try { asString = e.TryGetWebMessageAsString(); } catch { }
        if (!SoLiveBridge.TryParseWebMessage(asString, e.WebMessageAsJson,
                out var id, out var fn, out var argsJson))
        {
            SoLiveStatus.Text = "Sổ Live gửi lời gọi không đọc được — bấm Tải lại Sổ.";
            Log("Sổ Live: phong bì WebView2 không đọc được, đã báo rõ thay vì treo.");
            return;
        }
        string result;
        try { result = SoLiveBridge.Dispatch(_soPkg, fn, argsJson); }
        catch (Exception ex)
        {
            result = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["__hubError"] = "Hub lỗi đọc dữ liệu Sổ khi gọi " + fn
                    + ": " + ex.Message + " — bấm Tải lại Sổ.",
            });
            Log("Sổ Live gọi " + fn + " lỗi: " + ex.Message);
        }
        // Hàm ghi -> đề xuất kiểm duyệt thật trong Hub, không ghi Sổ gốc.
        try
        {
            using var doc = JsonDocument.Parse(result);
            if (doc.RootElement.TryGetProperty("__hubProposal", out var prop))
            {
                string G(string n) => prop.TryGetProperty(n, out var v)
                    && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                var (item, _) = _soStore.Create("Quan", G("tab"), G("range"),
                    G("oldValue"), G("newValue"), G("source"), G("reason"));
                if (item is not null)
                {
                    var text = $"SO-DE-XUAT [{item.Id}] {item.Range}: {item.NewValue}. "
                        + "Quản gia đề xuất hướng, Cậu duyệt mới sửa Sổ gốc; Hub không ghi thẳng Google Sổ.";
                    _hallStore.Add("Quan", "Local", text, "so-de-xuat", "local",
                        Guid.NewGuid().ToString("N"));
                    new ChatStore(_paths.HallFile).Append("Quan", text, "so-de-xuat", "local");
                    HallList.Items.Add(HallSources.Format("Quan", "Local", text, "local", "so-de-xuat"));
                    ReloadSo(force: true);
                    Log($"Sổ Live gọi {fn}: đã chuyển đề xuất [{item.Id}] qua cổng kiểm duyệt.");
                }
            }
        }
        catch { }
        var payload = JsonSerializer.Serialize(result);
        try
        {
            await SoLiveView.CoreWebView2.ExecuteScriptAsync(
                $"window.__hubSoReply({id},{payload})");
        }
        catch (Exception ex)
        {
            Log("Sổ Live trả lời " + fn + " lỗi: " + ex.Message);
            SoLiveStatus.Text = "Chưa trả được dữ liệu cho trang Sổ: "
                + ex.Message + " — bấm Tải lại Sổ.";
        }
    }
    private void OpenSoFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(_soLocal.Dir);
        Process.Start(new ProcessStartInfo(_soLocal.Dir) { UseShellExecute = true });
        Log("Đã mở thư mục kho Sổ local: " + _soLocal.Dir);
    }
    // ---- Bảng phân việc trạm ----
    private void RefreshBoard()
    {
        var channel = _rows.ToDictionary(r => r.Station, r => r.Channel);
        _stationCards.Clear();
        foreach (var c in TaskBoard.Cards(_tasks, channel)) _stationCards.Add(c);
        var visible = TaskBoard.Filter(_tasks, _taskFilter, HideDoneCheck.IsChecked == true);
        _visibleTasks.Clear();
        foreach (var t in visible) _visibleTasks.Add(t);
        var open = _tasks.Count(t => !TaskBoard.IsDone(t.State));
        TaskSummary.Text = $"Bảng phân việc ({open} chưa xong) · lọc: {_taskFilter}" +
            (HideDoneCheck.IsChecked == true ? " · ẩn việc xong" : "") +
            $" · hiện {visible.Count}/{_tasks.Count} việc";
        TaskEmpty.Text = visible.Count == 0
            ? "Chưa có việc nào trên bảng theo bộ lọc này. Bấm Giao việc mới để giao việc đầu tiên cho trạm."
            : "";
    }
    private void TaskFilter_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button b || b.Tag is not string st) return;
        _taskFilter = st;
        if (st != "Tất cả") NewTaskStation.Text = st;
        RefreshBoard();
        Log($"Bảng phân việc: lọc {_taskFilter}, {_visibleTasks.Count} việc đang hiện.");
    }
    private void HideDone_Click(object sender, RoutedEventArgs e) => RefreshBoard();
    private void NewTaskFocus_Click(object sender, RoutedEventArgs e)
    {
        if (_taskFilter != "Tất cả") NewTaskStation.Text = _taskFilter;
        NewTaskTitle.Focus();
        Log("Nhập tên việc, chọn trạm nhận rồi bấm Giao việc mới ở dưới bảng.");
    }
    private void ReloadTasks()
    {
        _tasks.Clear();
        foreach (var t in _taskStore.Load()) _tasks.Add(t);
        RefreshBoard();
    }
    private void RefreshTasks_Click(object sender, RoutedEventArgs e)
    { ReloadTasks(); Log("Đã đọc lại bảng phân việc từ dieu-phoi.json tại máy."); }
    private void AddTask_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NewTaskTitle.Text)) { Log("Nhập tên việc trước."); NewTaskTitle.Focus(); return; }
        var station = string.IsNullOrWhiteSpace(NewTaskStation.Text) ? "chưa gán" : NewTaskStation.Text.Trim();
        _tasks.Add(new TaskItem { Project = "Việc nhà", Title = NewTaskTitle.Text.Trim(),
            Station = station, State = "chờ CLAIM", Deadline = DateTime.Now.ToString("dd/MM/yyyy"),
            BuildRole = (NewTaskRole.Text ?? "").Trim() });
        _taskStore.Save(_tasks);
        NewTaskTitle.Text = "";
        _taskFilter = TaskBoard.BoardStations.Contains(station) ? station : "Tất cả";
        RefreshBoard();
        Log($"Đã giao việc mới cho {station}, chờ trạm CLAIM.");
    }
    private void AdvanceTask_Click(object sender, RoutedEventArgs e)
    {
        if (TaskGrid.SelectedItem is not TaskItem t) { Log("Chọn một việc trong bảng trước."); return; }
        if (!TaskBoard.Advance(t))
        {
            RefreshBoard();
            Log($"Chưa nghiệm thu đạt «{t.Title}»: {t.GateLabel}. Bổ sung đủ rồi chuyển trạng thái lại.");
            return;
        }
        _taskStore.Save(_tasks);
        RefreshBoard();
        Log($"Việc «{t.Title}» → {t.State}.");
    }
}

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
    private bool _lightTheme; // 1.1.59 lột xác sáng/tối, nhớ bền settings
    private readonly Dictionary<string,string> _navLabels = new();
    // Toi uu RAM build ke tiep sau 1.1.54 (27/12/2026): trang chua mo
    // chua nap noi dung nang/WebView; an/thu khay giam nhip quet + nha bo nho.
    private readonly HashSet<string> _lazyLoaded = new();
    private bool _lowPower;
    private bool _soLiveSuspended;
    private bool _soLiveSuspending;
    private static readonly TimeSpan StatusIntervalVisible = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StatusIntervalHidden = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan UpdateIntervalVisible = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan UpdateIntervalHidden = TimeSpan.FromMinutes(60);

    public MainWindow()
    {
        InitializeComponent();
        Directory.CreateDirectory(_paths.DataDir);
        // 1.1.43: chuyển trạng thái thu gọn nhóm cũ sang nhóm mới.
        _collapsedNavGroups = HubNav.MigrateCollapsed(Settings.CollapsedNavGroups);
        _sidebarCollapsed = Settings.SidebarCollapsed;
        _lightTheme = Settings.LightTheme; ApplyTheme();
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
        PillList.ItemsSource = _pills; StartupCardList.ItemsSource = _startupCards;
        // Lazy RAM: ReloadRadar giu o ctor vi so Can Cau phan/dao quota mini
        // can so that; trang nang (AI Local/Kho khoa/Sanh chat/Thu vien/
        // Kiem duyet So/Bao cao ngay) chi nap lan mo dau qua EnsurePageLoaded.
        ReloadRadar();
        QueueGrid.ItemsSource = _jobs; SeriesGrid.ItemsSource = _series; ApprovalGrid.ItemsSource = _approvals;
        DailyReportGrid.ItemsSource = _dailyReports; SoGrid.ItemsSource = _soProposals;
        RefreshQueueStatus(); RefreshDesk(); RefreshSanh();
        StartChannel(); _ = WatchChatEventsAsync();
        _updateTimer.Tick += async (_, _) => await CheckUpdateAsync(silent: true);
        _statusTimer.Tick += async (_, _) => await RefreshStatusAsync();
        _updateTimer.Start(); _statusTimer.Start();
        StateChanged += (_, _) => OnWindowStateChanged();
        Closing += OnWindowClosing;
        IsVisibleChanged += (_, _) => ApplyPowerMode();
        // Mot ban chay duy nhat: ban hai kich hoat ban dau (diem noi App.xaml.cs)
        SingleInstance.StartListening(() => Dispatcher.Invoke(BringHubToFront));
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

    // ---- Trạng thái thật ----
    private async Task RefreshStatusAsync()
    {
        // RAM: chi quet lai trang da mo; Radar giu de so Can Cau phan/dao mini that
        if (_lazyLoaded.Contains("duyet-quyen")) ReloadApprovals();
        if (_lazyLoaded.Contains("kiem-duyet-so")) ReloadSo();
        ReloadRadar();
        if (_lazyLoaded.Contains("bao-cao-ngay")) ReloadDailyReports();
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
        OverviewGrid.Items.Refresh(); AccountGrid.Items.Refresh(); NetworkGrid.Items.Refresh(); RefreshBoard(); RefreshDesk(); RefreshSanh();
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

}

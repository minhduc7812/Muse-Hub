// Module Room — room nhieu tram trong Dieu hanh (tab con, khong muc
// thanh trai rieng). Hoc y tuong Quorum 28/12/2026: chi hoc y tuong
// room/lead/rules-skills/shared memory-folder-todo/nhac viec-hen gio/
// ngan sach token/gioi han round/editor file; khong copy giao dien/
// thuong hieu/code, khong cai goc. Noi store Phan viec/Hang doi/chat
// tram/quota that tai may; chua do ghi chua kiem, khong nut gia.
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MuseHub.Core;

namespace MuseHub;

public partial class MainWindow
{
    private sealed class RoomConfig
    {
        public string Lead { get; set; } = "Quan";
        public long TokenBudget { get; set; }
        public int RoundLimit { get; set; }
        public int RoundUsed { get; set; }
        public int ReminderMinutes { get; set; } = 15;
        public string SharedMemory { get; set; } = "";
        public string SharedFolder { get; set; } = "";
        public string Todo { get; set; } = "";
        public Dictionary<string, string> Rules { get; set; } = new();
        public Dictionary<string, string> Skills { get; set; } = new();
    }

    private DispatcherTimer? _roomReminderTimer;
    private string RoomFile => Path.Combine(_paths.DataDir, "room-dieu-phoi.json");
    private string RoomSharedRoot(RoomConfig cfg) =>
        cfg.SharedFolder.Trim().Length > 0
            ? Path.GetFullPath(cfg.SharedFolder.Trim())
            : Path.Combine(_paths.DataDir, "room-shared");

    private RoomConfig LoadRoomConfig()
    {
        try
        {
            if (File.Exists(RoomFile))
                return JsonSerializer.Deserialize<RoomConfig>(
                    File.ReadAllText(RoomFile)) ?? new RoomConfig();
        }
        catch { /* file hong: giu mac dinh, khong bia so */ }
        return new RoomConfig();
    }

    private void SaveRoomConfig(RoomConfig cfg)
    {
        Directory.CreateDirectory(_paths.DataDir);
        File.WriteAllText(RoomFile, JsonSerializer.Serialize(cfg,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void FillRoomCombo(ComboBox box, IEnumerable<string> items, string value)
    {
        if (box.Items.Count == 0)
            foreach (var item in items) box.Items.Add(item);
        if (value.Length > 0) box.Text = value;
    }

    /// <summary>Lam moi room tu du lieu that: thanh vien tram, viec mo,
    /// hang doi, quota da do, ngan sach/round da dat tai may.</summary>
    private void RefreshRoom()
    {
        var cfg = LoadRoomConfig();
        var stations = TaskBoard.BoardStations.ToList();
        FillRoomCombo(RoomLead, stations, cfg.Lead);
        FillRoomCombo(RoomAssignStation, stations, "");
        FillRoomCombo(RoomRulesStation, stations, cfg.Lead);
        var quotas = QuotaIsland.Merge(_quotaStore.Load(),
            Path.Combine(_paths.DataDir, "quota-hub.json"));
        var measured = quotas.Count(q => q.WeeklyPercent >= 0);
        var open = _tasks.Count(t => !TaskBoard.IsDone(t.State));
        RoomSummary.Text =
            $"Room nhiều trạm: lead {cfg.Lead} · {_rows.Count} trạm thành viên " +
            $"({_rows.Count(r => r.Channel == "đang chạm kênh")} đang chạm kênh) · " +
            $"{open}/{_tasks.Count} việc phân việc chưa xong · {_jobs.Count} việc hàng đợi · " +
            $"{_chatUnread.Values.Sum()} tin chat chưa đọc · quota {measured} trạm đã đo" +
            (measured == 0 ? " (chưa kiểm)" : "") + ".";
        RoomMembers.Text = "Thành viên: " + string.Join(" · ",
            _rows.Select(r => $"{r.Station} ({r.Channel})"));
        if (RoomSharedMemory.Text.Length == 0) RoomSharedMemory.Text = cfg.SharedMemory;
        if (RoomSharedFolder.Text.Length == 0) RoomSharedFolder.Text = RoomSharedRoot(cfg);
        if (RoomTodo.Text.Length == 0) RoomTodo.Text = cfg.Todo;
        if (RoomReminderMinutes.Text.Length == 0)
            RoomReminderMinutes.Text = cfg.ReminderMinutes.ToString();
        if (RoomTokenBudget.Text.Length == 0 && cfg.TokenBudget > 0)
            RoomTokenBudget.Text = cfg.TokenBudget.ToString();
        if (RoomRoundLimit.Text.Length == 0 && cfg.RoundLimit > 0)
            RoomRoundLimit.Text = cfg.RoundLimit.ToString();
        LoadRoomRulesForStation(cfg);
        RefreshRoomBudget(cfg);
        RefreshRoomFiles(cfg);
    }

    private void RefreshRoomBudget(RoomConfig cfg)
    {
        RoomBudgetStatus.Text =
            (cfg.TokenBudget > 0
                ? $"Ngân sách token room: trần {cfg.TokenBudget:N0} token; số token đã dùng chưa kiểm tại máy, đối quota thật ở Trạm · quota · proxy. "
                : "Ngân sách token room: chưa đặt trần; số token đã dùng chưa kiểm tại máy. ") +
            (cfg.RoundLimit > 0
                ? $"Giới hạn round: đã dùng {cfg.RoundUsed}/{cfg.RoundLimit} lượt chia việc trong room."
                : $"Giới hạn round: chưa đặt trần; đã chia {cfg.RoundUsed} lượt trong room.");
    }

    private void LoadRoomRulesForStation(RoomConfig cfg)
    {
        var station = RoomRulesStation.Text.Trim();
        RoomRules.Text = cfg.Rules.GetValueOrDefault(station, "");
        RoomSkills.Text = cfg.Skills.GetValueOrDefault(station, "");
    }

    private void RefreshRoom_Click(object sender, RoutedEventArgs e)
    { RefreshRoom(); RoomStatus.Text = "Đã làm mới room từ dữ liệu thật tại máy; số chưa đo ghi chưa kiểm."; }

    /// <summary>Lead chia viec: ghi thang vao store Phan viec that,
    /// tram CLAIM nhu viec thuong; cham gioi han round thi chan.</summary>
    private void RoomAssign_Click(object sender, RoutedEventArgs e)
    {
        var title = RoomAssignTitle.Text.Trim();
        var station = RoomAssignStation.Text.Trim();
        if (title.Length == 0 || station.Length == 0)
        { RoomStatus.Text = "Nhập tên việc và trạm nhận trước khi lead chia việc."; return; }
        var cfg = LoadRoomConfig();
        cfg.Lead = RoomLead.Text.Trim().Length > 0 ? RoomLead.Text.Trim() : cfg.Lead;
        if (cfg.RoundLimit > 0 && cfg.RoundUsed >= cfg.RoundLimit)
        {
            RoomStatus.Text =
                $"Đã chạm giới hạn round {cfg.RoundUsed}/{cfg.RoundLimit}: lead không chia thêm, Cậu/Quản nâng trần hoặc đặt lại lượt mới.";
            return;
        }
        _tasks.Add(new TaskItem
        {
            Project = $"Room · lead {cfg.Lead}", Title = title, Station = station,
            State = "chờ CLAIM", Deadline = DateTime.Now.ToString("dd/MM/yyyy"),
        });
        _taskStore.Save(_tasks);
        cfg.RoundUsed++;
        SaveRoomConfig(cfg);
        RoomAssignTitle.Text = "";
        RefreshBoard(); RefreshRoom();
        RoomStatus.Text =
            $"Lead {cfg.Lead} đã chia việc «{title}» cho {station} vào Phân việc thật, chờ CLAIM; round {cfg.RoundUsed}" +
            (cfg.RoundLimit > 0 ? $"/{cfg.RoundLimit}." : " (chưa đặt trần).");
        Log(RoomStatus.Text);
    }

    private void RoomRulesStation_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) LoadRoomRulesForStation(LoadRoomConfig());
    }

    private void RoomSaveRules_Click(object sender, RoutedEventArgs e)
    {
        var station = RoomRulesStation.Text.Trim();
        if (station.Length == 0) { RoomStatus.Text = "Chọn trạm trước khi lưu rules/skills."; return; }
        var cfg = LoadRoomConfig();
        cfg.Rules[station] = RoomRules.Text.Trim();
        cfg.Skills[station] = RoomSkills.Text.Trim();
        SaveRoomConfig(cfg);
        RoomStatus.Text = $"Đã lưu rules/skills riêng của {station} tại máy (room-dieu-phoi.json).";
    }

    private void RoomSaveShared_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        cfg.SharedMemory = RoomSharedMemory.Text.Trim();
        cfg.SharedFolder = RoomSharedFolder.Text.Trim();
        cfg.Todo = RoomTodo.Text.Trim();
        if (int.TryParse(RoomReminderMinutes.Text.Trim(), out var minutes) && minutes > 0)
            cfg.ReminderMinutes = minutes;
        SaveRoomConfig(cfg);
        Directory.CreateDirectory(RoomSharedRoot(cfg));
        RefreshRoomFiles(cfg);
        RoomStatus.Text =
            $"Đã lưu shared memory/todo tại máy; shared folder {RoomSharedRoot(cfg)}; nhắc việc mỗi {cfg.ReminderMinutes} phút khi bật hẹn giờ.";
    }

    /// <summary>Nhac viec/hen gio that tai may: DispatcherTimer lap lai,
    /// hien todo chua xong + viec mo; dung bang nut dung.</summary>
    private void RoomReminderStart_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        if (int.TryParse(RoomReminderMinutes.Text.Trim(), out var minutes) && minutes > 0)
        { cfg.ReminderMinutes = minutes; SaveRoomConfig(cfg); }
        _roomReminderTimer ??= new DispatcherTimer();
        _roomReminderTimer.Stop();
        _roomReminderTimer.Interval = TimeSpan.FromMinutes(cfg.ReminderMinutes);
        _roomReminderTimer.Tick -= RoomReminderTick;
        _roomReminderTimer.Tick += RoomReminderTick;
        _roomReminderTimer.Start();
        RoomTimerStatus.Text =
            $"Hẹn giờ nhắc việc đang chạy mỗi {cfg.ReminderMinutes} phút tại máy; thu khay vẫn nhắc khi Hub còn chạy.";
    }

    private void RoomReminderStop_Click(object sender, RoutedEventArgs e)
    {
        _roomReminderTimer?.Stop();
        RoomTimerStatus.Text = "Hẹn giờ nhắc việc đã dừng.";
    }

    private void RoomReminderTick(object? sender, EventArgs e)
    {
        var cfg = LoadRoomConfig();
        var open = _tasks.Count(t => !TaskBoard.IsDone(t.State));
        var todoOpen = cfg.Todo.Split('\n')
            .Count(line => line.Trim().StartsWith("- [ ]", StringComparison.Ordinal));
        RoomTimerStatus.Text =
            $"Nhắc việc {DateTime.Now:HH:mm}: {open} việc phân việc chưa xong · {todoOpen} mục todo room chưa xong · lead {cfg.Lead}.";
        Log(RoomTimerStatus.Text);
        RefreshRoom();
    }

    private void RoomSaveBudget_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        cfg.TokenBudget = long.TryParse(RoomTokenBudget.Text.Trim(), out var budget) && budget > 0
            ? budget : 0;
        cfg.RoundLimit = int.TryParse(RoomRoundLimit.Text.Trim(), out var rounds) && rounds > 0
            ? rounds : 0;
        SaveRoomConfig(cfg);
        RefreshRoomBudget(cfg);
        RoomStatus.Text = "Đã lưu ngân sách token/giới hạn round của room tại máy; 0 hoặc trống nghĩa chưa đặt trần.";
    }

    private void RoomResetRounds_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        cfg.RoundUsed = 0;
        SaveRoomConfig(cfg);
        RefreshRoomBudget(cfg);
        RoomStatus.Text = "Đã đặt lại lượt round room về 0 theo thao tác tại Hub.";
    }

    private void RefreshRoomFiles(RoomConfig cfg)
    {
        var root = RoomSharedRoot(cfg);
        RoomFiles.Items.Clear();
        if (!Directory.Exists(root)) return;
        foreach (var file in Directory.GetFiles(root).OrderBy(f => f))
            RoomFiles.Items.Add(Path.GetFileName(file));
    }

    private string? ResolveRoomEditorPath(RoomConfig cfg)
    {
        var name = RoomEditorPath.Text.Trim();
        if (name.Length == 0) return null;
        var root = RoomSharedRoot(cfg);
        var full = Path.GetFullPath(Path.IsPathRooted(name) ? name : Path.Combine(root, name));
        var dataRoot = Path.GetFullPath(_paths.DataDir);
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
            || full.StartsWith(dataRoot, StringComparison.OrdinalIgnoreCase)
            ? full : null;
    }

    private void RoomFiles_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RoomFiles.SelectedItem is string name) RoomEditorPath.Text = name;
    }

    /// <summary>Editor file trong shared folder/DataDir: mo doc that,
    /// luu co sao luu .bak truoc ghi, chan duong dan ra ngoai goc.</summary>
    private void RoomEditorOpen_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        var path = ResolveRoomEditorPath(cfg);
        if (path is null || !File.Exists(path))
        { RoomStatus.Text = "Editor: chọn file trong shared folder/DataDir trước; đường dẫn ngoài gốc bị chặn."; return; }
        RoomEditorText.Text = File.ReadAllText(path);
        RoomStatus.Text = $"Editor đã mở {path} tại máy.";
    }

    private void RoomEditorSave_Click(object sender, RoutedEventArgs e)
    {
        var cfg = LoadRoomConfig();
        var path = ResolveRoomEditorPath(cfg);
        if (path is null)
        { RoomStatus.Text = "Editor: nhập tên file trong shared folder/DataDir; đường dẫn ngoài gốc bị chặn."; return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
            File.Copy(path, path + ".bak-" + DateTime.Now.ToString("yyyyMMddHHmmss"), overwrite: false);
        File.WriteAllText(path, RoomEditorText.Text);
        RefreshRoomFiles(cfg);
        RoomStatus.Text = $"Editor đã lưu {path} kèm sao lưu .bak nếu file cũ tồn tại; không xoá dữ liệu.";
    }
}

// Module StationQuota — radar, tram, dao quota mini, hop quyet dinh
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
    // ---- Radar & hộp quyết định & quota (1.1.34) ----
    private void ReloadRadar()
    {
        var decisions = RadarQuota.DecisionBox(_approvalStore.Load(),
            _runStore.Load(), _soStore.Load(), _commandStore.Load());
        var quotas = QuotaIsland.Merge(_quotaStore.Load(),
            Path.Combine(_paths.DataDir, "quota-hub.json"));
        UpdateNavQuotaMini(quotas);
        var cards = RadarQuota.Radar(TaskBoard.BoardStations, _tasks,
            _runStore.Load(), decisions, _runStore.SilenceAlerts(), quotas);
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
        SetNavLabel(NavCanCauPhan, decisions.Count > 0
            ? $"⚑  Cần Cậu phán ({decisions.Count} chờ)" : "⚑  Cần Cậu phán");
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
        UpdateNavQuotaMini(quotas);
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


    private void UpdateNavQuotaMini(IEnumerable<StationQuota> quotas)
    {
        var measured = quotas.Where(q => q.WeeklyPercent >= 0 || q.ExtraPercent >= 0).ToList();
        var latest = measured.Select(q => q.MeasuredAt)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .OrderByDescending(s => s, StringComparer.Ordinal).FirstOrDefault();
        NavQuotaMini.Text = measured.Count == 0
            ? "Đảo quota mini: chưa kiểm"
            : $"Đảo quota mini: {measured.Count} trạm đã đo"
              + (latest is null ? " · giờ đo: chưa kiểm" : $" · đo {latest}");
    }

}

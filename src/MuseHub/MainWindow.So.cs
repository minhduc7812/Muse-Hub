// Module So — duyet quyen, kiem duyet So, So Live WebView2 lazy; khong sua du lieu So goc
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
        RailApprovals.Content = $"Duyệt quyền: {pending} chờ · lệnh AI: {pendingCommands} chờ";
    }
    private void RefreshApprovals_Click(object sender, RoutedEventArgs e)
    { ReloadApprovals(force: true); ReloadRadar(); ApprovalStatus.Text = "Đã đọc lại hàng duyệt từ duyet-quyen.json tại máy."; }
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
        ReloadApprovals(force: true); ReloadRadar();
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
        SetNavLabel(NavSo, pending > 0 ? $"▤  Sổ ({pending} chờ kiểm duyệt)" : "▤  Sổ");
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
            _soSleepNote = "Sổ Live đang sống (renderer WebView2 chạy).";
            RefreshSleepTabsStatus();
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
        WakeSoLive();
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
}

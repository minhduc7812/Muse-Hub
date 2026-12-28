// Module Pages — tai khoan/thu vien/xuong/AI Local/kho khoa/cai dat/bao cao/bang phan viec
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

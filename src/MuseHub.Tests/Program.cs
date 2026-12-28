// Test logic Hub 1.0.0: module mới + lõi tái dùng được vỏ gọi.
using System.Net;
using System.Text;
using MuseHub.Core;

int pass = 0, fail = 0;
void Check(string name, bool ok)
{
    if (ok) { pass++; Console.WriteLine($"PASS {name}"); }
    else { fail++; Console.WriteLine($"FAIL {name}"); }
}

// Trang + bảng trạm
Check("17 trang bao cao ngay + tram token nhip tim + radar + sanh chat + so", HubPages.All.Length == 17 && HubPages.IsValid("bao-cao-ngay") && HubPages.IsValid("tram") && HubPages.IsValid("radar-quyet-dinh") && HubPages.IsValid("sanh-chat") && !HubPages.IsValid("sanh") && !HubPages.IsValid("chat-tram") && HubPages.IsValid("ai-local") && HubPages.IsValid("so-da-loc"));
Check("chat tram qua sanh bo canh", ChatStationRoute.Stations.Contains("Beacon") && ChatStationRoute.TargetFor("Beacon") == "Beacon" && ChatStationRoute.IsReplyFor("Beacon", "Beacon", "Quan") && !ChatStationRoute.IsReplyFor("Beacon", "Ember", "Quan"));
Check("dinh tuyen Beacon target Quan vao cua so Beacon", ChatStationRoute.IsForStation("Beacon", "Beacon", "Quan") && !ChatStationRoute.IsForStation("Ember", "Beacon", "Quan"));
Check("dinh tuyen Cau target Beacon vao cua so Beacon", ChatStationRoute.IsForStation("Beacon", "Cậu", "Beacon") && ChatStationRoute.IsForStation("Beacon", "Cậu", "@Beacon") && ChatStationRoute.IsForStation("Beacon", "Quan", "Beacon,Ember") && !ChatStationRoute.IsForStation("Milo", "Cậu", "Beacon"));
Check("dinh tuyen tatca va tram khac", ChatStationRoute.IsForStation("Beacon", "Beacon", "@tatca") && !ChatStationRoute.IsForStation("Beacon", "Ember", "Milo") && !ChatStationRoute.IsForStation("Beacon", "Ember", "Beacon"));
var rows = Stations.All.Select(s => StationRow.From(s.Name)).ToList();
Check("trạm mặc định có Quan/Milo/Local", rows.Any(r => r.Station == "Quan")
    && rows.Any(r => r.Station == "Milo") && rows.Any(r => r.Station == "Local"));
Check("mail Quan đúng nhãn", StationRow.From("Quan").Mail == "tongquan7812@outlook.com.vn");
Check("token chưa kiểm không bịa", rows.All(r => r.Token == "chưa kiểm"));
Check("proxy mặc định tắt + cảnh báo rò IP", rows[0].ProxyLabel.Contains("rò IP"));
Check("lọc theo mail", StationTable.Filter(rows, "tongquan", null).Count == 1);
Check("lọc chưa kiểm", StationTable.Filter(rows, null, "chua-kiem").Count == rows.Count);
Check("lọc còn lượt rỗng khi chưa kiểm", StationTable.Filter(rows, null, "con-luot").Count == 0);
rows[0].Selected = true;
Check("bật/tắt hàng loạt", StationTable.SetEnabled(rows, false) == 1 && !rows[0].Enabled);

// ShardBrowser rules + client giả lập HTTP tại máy (không cài/không đăng nhập)
Check("tên hồ sơ Shard", ShardBrowserRules.ProfileName("Quan") == "MuseHub-Quan");
Check("base chỉ loopback", ShardBrowserRules.IsLoopbackBase("http://127.0.0.1:40325")
    && !ShardBrowserRules.IsLoopbackBase("https://example.com"));
Check("json tạo hồ sơ không proxy", !ShardBrowserRules.CreateProfileJson("Milo", "").Contains("proxy"));
Check("json tạo hồ sơ có proxy", ShardBrowserRules.CreateProfileJson("Milo", "socks5://127.0.0.1:1080").Contains("socks5"));
var parsed = ShardBrowserRules.ParseProfiles(
    "[{\"id\":\"1\",\"name\":\"MuseHub-Quan\",\"running\":true,\"cdpUrl\":\"ws://127.0.0.1:9\"}]");
Check("parse hồ sơ Shard", parsed.Count == 1 && parsed[0].Running && parsed[0].CdpUrl!.StartsWith("ws://"));
Check("parse start cdp_url không name", ShardBrowserRules.ParseStartCdp(
    "{\"id\":\"win-1\",\"cdp_url\":\"ws://127.0.0.1:53217/devtools/browser/x\",\"pid\":9}")
    == "ws://127.0.0.1:53217/devtools/browser/x");
Check("parse start cdp object", ShardBrowserRules.ParseStartCdp(
    "{\"pid\":9,\"cdp\":{\"web_socket_debugger_url\":\"ws://127.0.0.1:9/devtools/browser/y\",\"http_url\":\"http://127.0.0.1:9\"}}")
    == "ws://127.0.0.1:9/devtools/browser/y");
Check("parse running profile_id+cdp", ShardBrowserRules.ParseRunning(
    "[{\"pid\":9,\"profile_id\":\"7\",\"cdp\":\"ws://127.0.0.1:9/devtools/browser/z\"}]")
    .Any(x => x.Id == "7" && x.Running && x.CdpUrl!.EndsWith("/z")));
Check("start path chỉ tham số API thật", ShardBrowserRules.StartPath("p1", false)
    == "/profiles/p1/start?cdp=true&headless=false");
Check("CDP payload attach+session", CdpStationChatDriver.AttachPayload(2, "T1").Contains("Target.attachToTarget")
    && CdpStationChatDriver.EvalPayload(3, "1", "S1").Contains("\"sessionId\":\"S1\"")
    && ShardBrowserRules.GetWindowPayload(1, "T1").Contains("\"targetId\":\"T1\""));
Check("parse rác rỗng", ShardBrowserRules.ParseProfiles("khong-phai-json").Count == 0);

var shard = new ShardBrowserClient(new FakeHandler(req =>
    req.Method == HttpMethod.Get ? "[{\"id\":\"7\",\"name\":\"MuseHub-Milo\",\"running\":false}]" : "{}"));
var probe = await shard.ProbeAsync();
Check("client probe thấy hồ sơ", probe.Ok && probe.Profiles!.Count == 1);
var ensured = await shard.EnsureProfileAsync("Milo", "");
Check("client hồ sơ đã có không tạo trùng", ensured.Ok && ensured.Profile!.Id == "7");
var dead = new ShardBrowserClient(new FakeHandler(_ => throw new HttpRequestException("down")));
var deadProbe = await dead.ProbeAsync();
Check("chưa cài Shard báo rõ", !deadProbe.Ok && deadProbe.Message.Contains("Chưa thấy ShardBrowser"));

// Sảnh + kênh Tailscale tái dùng
var plan = HallQueue.PlanSend("@milo điểm danh");
Check("sảnh @trạm", plan.CanDispatch && plan.Targets.Contains("Milo"));
Check("sảnh @tatca", HallQueue.PlanSend("@tatca alo").Targets.Count >= 7);
Check("sảnh thiếu nội dung", !HallQueue.PlanSend("@milo").CanDispatch);
Check("IP tailnet", TailscaleHall.IsTailscaleIp("100.83.33.62") && !TailscaleHall.IsTailscaleIp("192.168.1.2"));
Check("bind loopback khi không tailnet",
    TailscaleHall.ChooseBindIp(new string?[] { "192.168.1.2" }).ToString() == "127.0.0.1");
var store = new TailscaleHallStore();
var (m1, a1) = store.Add("Quan", "Milo", "alo", clientId: "c1");
var (_, a2) = store.Add("Quan", "Milo", "alo", clientId: "c1");
Check("kênh chống trùng clientId", a1 && !a2 && store.Count == 1);
var tmp = Directory.CreateTempSubdirectory("hub-test").FullName;
var registry = StationTailnetRegistry.LoadOrCreate(tmp, new[] { "Quan", "Milo", "Local", "Ember" });
Check("khóa kênh riêng từng trạm", registry.AllTokensDistinct
    && registry.ForStation("Local") is not null);
Check("giả danh bị chặn theo khóa",
    registry.StationForToken(registry.ForStation("Milo")!.Token) == "Milo"
    && registry.StationForToken("khoa-sai") is null);

// Xưởng hàng đợi + chuông
var job = new QueueJob { Title = "Dịch lô", Station = "Ember", State = "lỗi" };
Check("thử lại riêng việc lỗi", QueueStore.Retry(job) && job.State == "chờ" && job.Attempts == 1);
Check("không thử lại việc chờ", !QueueStore.Retry(job));
job.Created = DateTime.Now.AddMinutes(-46);
Check("chuông 45", job.Bell(DateTime.Now).Contains("45"));
Check("dừng việc", QueueStore.Stop(job) && job.State == "dừng");
var qs = new QueueStore(Path.Combine(tmp, "q.json"));
qs.Save(new[] { job });
Check("hàng đợi lưu/đọc bền", qs.Load().Count == 1);

// Bộ truyện cổng Kệ
var series = new SeriesItem { Name = "Mao Sơn" };
Check("thiếu bìa/tác giả/ký chặn Kệ", series.ShelfGate().Contains("bìa gốc"));
series.Cover = "bia.jpg"; series.Author = "Tác giả"; series.Signed = true;
Check("đủ điều kiện Kệ", series.ShelfGate().Contains("đủ điều kiện"));

// Kho khóa + Archify + Harness + Bee
Check("mask khóa 4 cuối", KeyVault.Mask("abcdef1234") == "••••1234");
Check("archify đủ mạch", ArchifyMap.Links.Length == 9
    && ArchifyMap.Links.All(l => HubPages.IsValid(l.Page)));
Check("harness verdict dừng khi lỗi", HarnessGate.Verdict(new[]
    { new HarnessItem("x", "LỖI", "") }) == "DỪNG");
Check("harness chạy thật theo cổng", HarnessGate.Run(false, true, false, true, "1.1.0")
    .Any(i => i.Name.Contains("ShardBrowser") && i.State == "CẢNH BÁO"));
Check("bee 0 ngân sách không gọi mô hình", !BeeBudget.CanCallModel(0, 0));
Check("bee chạm trần dừng", BeeBudget.Describe(5, 5).Contains("tự dừng"));

// AI Local + cập nhật tái dùng
Check("cổng Hermes/n8n", AiLocalLauncher.HermesPort == 8642 && AiLocalLauncher.N8nPort == 5678);
Check("status line cổng", AiLocalLauncher.StatusLine(true, false).Contains("8642"));
Check("kiểm cổng hiện giờ + hướng dẫn khi đóng",
    AiLocalLauncher.DescribeCheck(false, true, new DateTime(2026, 12, 22, 11, 19, 36))
        .Contains("11:19:36") && AiLocalLauncher.DescribeCheck(false, true, DateTime.Now).Contains("Bật Hermes/n8n")
    && AiLocalLauncher.DescribeCheck(true, true, DateTime.Now).Contains("Chat @local dùng được"));
Check("restart hermes qua gateway stop + mốc kết quả",
    AiLocalLauncher.HermesRestartCommand().Contains("gateway stop")
    && AiLocalLauncher.HermesRestartCommand().Contains("HERMES_RESTART_SENT")
    && AiLocalLauncher.HermesRestartCommand().Contains("HERMES_NOT_FOUND")
    && AiLocalLauncher.N8nStartCommand().Contains("N8N_START_SENT"));
Check("chan doan hermes status-restart-status + che khoa",
    AiLocalLauncher.HermesDiagnoseCommand().Contains("gateway status")
    && AiLocalLauncher.HermesDiagnoseCommand().Contains("gateway restart")
    && AiLocalLauncher.HermesDiagnoseCommand().Contains("HERMES_HOME=")
    && AiLocalLauncher.HermesDiagnoseCommand().Contains("KEY_LEN=")
    && !AiLocalLauncher.HermesDiagnoseCommand().Contains("Write-Output $env:API_SERVER_KEY")
    && AiLocalLauncher.MaskSecrets("key=abc123 ok","abc123") == "key=*** ok"
    && AiLocalLauncher.LogPath("/tmp/x").EndsWith("ai-local.log"));
Check("n8n reset args", N8nPasswordReset.ResetArgs().Contains("user-management:reset"));
Check("tailscale setup hostname", TailscaleSetup.UpArgs.Contains("muse-hub-van-phong"));
Check("giao dien kinh toi Glass Sidebar", !HubTheme.IsLight(HubTheme.Bg) && !HubTheme.IsLight(HubTheme.Card) && HubTheme.IsLight(HubTheme.TextMain) && HubTheme.Accent == "#9BE7B4" && HubTheme.FontFamily.Contains("Segoe UI"));
Check("lot xac 1.1.59 he mau sang/toi mot the", HubTheme.IsLight(HubTheme.LightBg) && !HubTheme.IsLight(HubTheme.LightTextMain) && HubTheme.IsLight(HubTheme.LightPanel) && !HubTheme.IsLight(HubTheme.Bg));
Check("version 1.1.59", Updater.CurrentVersion == "1.1.59" && Updater.AutoCheckIntervalMinutes == 15);
Check("updater khong tu cap nhat vong lap ban hien tai",
    !Updater.IsNewer(Updater.CurrentVersion) && Updater.IsNewer("1.1.60"));
Check("chuong 15/30/45 schtasks truc tiep khong cmd",
    AiLocalLauncher.MonitorTaskArgs(@"C:\Hub Data\phat-lenh-tram.py").Contains("/Create")
    && AiLocalLauncher.MonitorTaskArgs(@"C:\Hub Data\phat-lenh-tram.py")
        .Any(a => a.Contains("phat-lenh-tram.py"))
    && AiLocalLauncher.DescribeMonitorResult(0, "SUCCESS").Contains("Đã đăng ký")
    && AiLocalLauncher.DescribeMonitorResult(1, "ERROR").Contains("Hub vẫn chạy"));
Check("bang dieu phoi", TaskBoard.Seed().Count == 3 && TaskBoard.Summary(TaskBoard.Seed()).Contains("đạt 1")
    && TaskBoard.Seed().Any(t => t.Station == "Ember" && t.State == "chờ CLAIM"));
// Bảng phân việc trạm 1.1.22: thẻ 7 trạm, lọc trạm, ẩn việc xong
var boardTasks = new List<TaskItem>
{
    new() { Title = "a", Station = "Beacon", State = "đang làm" },
    new() { Title = "b", Station = "Beacon", State = "đạt" },
    new() { Title = "c", Station = "Ember", State = "chờ CLAIM" },
    new() { Title = "d", Station = "Milo", State = "không đạt" },
    new() { Title = "e", Station = "Local", State = "xong" },
};
var cards = TaskBoard.Cards(boardTasks,
    new Dictionary<string, string> { ["Beacon"] = "đang chạm kênh" });
Check("the bang phan viec du 8 tram dung thu tu",
    cards.Count == 8 && cards[0].Station == "Quan" && cards[1].Station == "Beacon"
    && cards[6].Station == "Local" && cards[7].Station == "Chính");
Check("the tram dem viec chua xong va trang thai",
    cards[1].OpenCount == 1 && cards[1].DoneCount == 1 && cards[1].StatusLabel.Contains("Đang làm")
    && cards[1].OpenLabel.Contains("đang chạm kênh")
    && cards[2].StatusLabel.Contains("Chờ việc") && cards[3].StatusLabel.Contains("Đang vướng")
    && cards[0].StatusLabel.Contains("Sẵn sàng") && cards[0].Channel == "chưa kiểm kênh");
Check("loc tram bang phan viec",
    TaskBoard.Filter(boardTasks, "Beacon", false).Count == 2
    && TaskBoard.Filter(boardTasks, "Tất cả", false).Count == 5
    && TaskBoard.Filter(boardTasks, null, false).Count == 5
    && TaskBoard.Filter(boardTasks, "Rocky", false).Count == 0);
Check("an viec xong giu viec vuong",
    TaskBoard.Filter(boardTasks, "Tất cả", true).Select(t => t.Title).SequenceEqual(new[] { "a", "c", "d" })
    && TaskBoard.IsDone("đạt") && TaskBoard.IsDone("xong") && !TaskBoard.IsDone("không đạt"));
// Chuẩn build nhà: cổng chia vai/phản biện/nghiệm thu
var buildTask = new TaskItem { Title = "build x", Station = "Rocky", State = "nộp nghiệm thu", BuildRole = "developer" };
Check("cong build chan thieu spec phan bien test",
    TaskBoard.MissingForAccept(buildTask).Count == 4 && !TaskBoard.Advance(buildTask) && buildTask.State == "nộp nghiệm thu");
buildTask.SpecPlan = "Spec/Plan v1"; buildTask.Reviewer = "Rocky";
buildTask.ReviewVerdict = "ĐẠT"; buildTask.TestEvidence = "test 10/10";
Check("cong build chan tu phan bien",
    TaskBoard.MissingForAccept(buildTask).Any(m => m.Contains("khác ghế code")) && !TaskBoard.Advance(buildTask));
buildTask.Reviewer = "Milo";
Check("cong build du thi leader nghiem thu dat",
    TaskBoard.MissingForAccept(buildTask).Count == 0 && TaskBoard.Advance(buildTask)
    && buildTask.State == "đạt" && buildTask.GateLabel.Contains("đủ"));
var plainTask = new TaskItem { Title = "viec thuong", Station = "Beacon", State = "nộp nghiệm thu" };
Check("viec thuong khong qua cong build",
    TaskBoard.MissingForAccept(plainTask).Count == 0 && plainTask.GateLabel == "việc thường" && TaskBoard.Advance(plainTask));
// Chuẩn tái cấu trúc việc theo giá trị
Check("gia tri cao tap trung cao do",
    TaskBoard.ValueVerdict(new TaskItem { Title="v5", ValueScore=5 }) == "tập trung cao độ");
Check("gia tri thap lap tu dong hoa script",
    TaskBoard.ValueVerdict(new TaskItem { Title="v1", ValueScore=1, Repeat="Ngày" }).Contains("tự động hoá"));
Check("gia tri thap khong lap loai bo gom lo",
    TaskBoard.ValueVerdict(new TaskItem { Title="v2", ValueScore=2 }).Contains("loại bỏ"));
Check("gia tri thap dang vuong khong loai bo",
    TaskBoard.ValueVerdict(new TaskItem { Title="v2b", ValueScore=2, State="không đạt" }).Contains("không loại bỏ"));
Check("chua cham gia tri ghi ro va xep cuoi",
    TaskBoard.ValueVerdict(new TaskItem { Title="v0" }) == "chưa chấm giá trị"
    && TaskBoard.SortByValue(new[]{ new TaskItem{Title="v0"}, new TaskItem{Title="v5", ValueScore=5} })[0].Title == "v5");
// Chuẩn Freehand nhà: luật vừa sức + đồng hồ + tự quản ngữ cảnh
Check("luat gon tram manh giu cong",
    TaskBoard.RuleLevel(new TaskItem{ModelTier="mạnh"}).Contains("luật gọn")
    && TaskBoard.RuleLevel(new TaskItem{ModelTier="mạnh"}).Contains("cổng nghiệm thu"));
Check("luat chat tram yeu script co hoc",
    TaskBoard.RuleLevel(new TaskItem{ModelTier="yếu"}).Contains("luật chặt"));
Check("chua ghi suc mac dinh luat vua ghi ro",
    TaskBoard.RuleLevel(new TaskItem{}).Contains("chưa ghi sức mô hình"));
Check("dong ho chua do khong bia so 0",
    TaskBoard.MeterLabel(new TaskItem{}).Contains("token chưa đo")
    && TaskBoard.OverBudget(new TaskItem{}).Count == 0);
Check("dong ho trong tran hien so that",
    TaskBoard.MeterLabel(new TaskItem{TokenBudget=1000,TokensUsed=400,CostBudgetUsd=1,CostUsedUsd=0.4,TimeBudgetMin=60,ElapsedMin=20}).Contains("400/1000")
    && !TaskBoard.MeterLabel(new TaskItem{TokenBudget=1000,TokensUsed=400}).Contains("VƯỢT TRẦN"));
Check("vuot tran token chi phi thoi gian dung cho phan",
    TaskBoard.OverBudget(new TaskItem{TokenBudget=100,TokensUsed=150,CostBudgetUsd=1,CostUsedUsd=2,TimeBudgetMin=10,ElapsedMin=30}).Count == 3
    && TaskBoard.MeterLabel(new TaskItem{TokenBudget=100,TokensUsed=150}).Contains("dừng chờ phán"));
Check("ngu canh 85 chua checkpoint thi checkpoint ngay",
    TaskBoard.ContextVerdict(new TaskItem{ContextPct=90}).Contains("checkpoint ngay")
    && TaskBoard.ContextVerdict(new TaskItem{ContextPct=90,Checkpoint="đã tóm tắt"}).Contains("đã checkpoint")
    && TaskBoard.ContextVerdict(new TaskItem{}).Contains("chưa đo"));
var overTask = new TaskItem{Title="build vuot tran",Station="Rocky",State="nộp nghiệm thu",BuildRole="developer",
    SpecPlan="Spec/Plan",Reviewer="Milo",ReviewVerdict="ĐẠT",TestEvidence="test xanh",TokenBudget=100,TokensUsed=150};
Check("cong build chan vuot tran dong ho",
    TaskBoard.MissingForAccept(overTask).Any(m=>m.Contains("vượt trần token")) && !TaskBoard.Advance(overTask));
var ctxTask = new TaskItem{Title="build ngu canh day",Station="Rocky",State="nộp nghiệm thu",BuildRole="developer",
    SpecPlan="Spec/Plan",Reviewer="Milo",ReviewVerdict="ĐẠT",TestEvidence="test xanh",ContextPct=90};
Check("cong build chan thieu checkpoint ngu canh",
    TaskBoard.MissingForAccept(ctxTask).Any(m=>m.Contains("checkpoint")) && !TaskBoard.Advance(ctxTask));
Check("mang tram 6 tram da noi", MuseNetwork.Connected.Count == 6
    && MuseNetwork.Summary().Contains("6 trạm")
    && MuseNetwork.ReceiptOf("Chính").Contains("25/12/2026")
    && MuseNetwork.ReceiptOf("Beacon").Contains("09:20")
    && MuseNetwork.ReceiptOf("Ember").Contains("09:34")
    && MuseNetwork.RoleOf("Milo").Contains("ký kiểm chứng")
    && MuseNetwork.RoleOf("TTS").Contains("điều phối/checkpoint")
    && MuseNetwork.ReceiptOf("Rocky").Contains("10:11"));
Check("tram Chinh ghep Hub 1.1.52", Stations.IsValid("Chính")
    && Stations.MailFor("Chính") == "minhduc7812@gmail.com"
    && Stations.Canonical("chinh") == "Chính"
    && ChatStationRoute.Stations.Contains("Chính")
    && ChatStationRoute.IsForStation("Chính", "Cậu", "@Chính")
    && MuseNetworkBridgeStore.IsBridgeStation("Chính")
    && Stations.ValidateCustom("Chính", "minhduc7812@gmail.com") is not null
    && Stations.ValidateCustom("PA2", "daominhduc7812@gmail.com") is not null);
Check("so version", Updater.IsNewer("1.1.60") && !Updater.IsNewer("1.1.59") && !Updater.IsNewer("1.1.53") && !Updater.IsNewer("1.1.35") && !Updater.IsNewer("1.1.33"));
Check("chan kenh cu de 1.0.0", Updater.IsAcceptableUpdate("1.1.60") && !Updater.IsAcceptableUpdate("1.1.59") && !Updater.IsAcceptableUpdate("1.1.53") && !Updater.IsAcceptableUpdate("48.0.0") && !Updater.IsAcceptableUpdate("2.0.0"));
Check("url cap nhat cu/lạ ve mac dinh",
    Updater.ResolveLatestUrl(null) == Updater.DefaultLatestUrl
    && Updater.ResolveLatestUrl("") == Updater.DefaultLatestUrl
    && Updater.ResolveLatestUrl("https://example.com/latest.json") == Updater.DefaultLatestUrl
    && Updater.ResolveLatestUrl("https://github.com/nguoi-khac/Muse-Hub/releases/latest/download/latest.json") == Updater.DefaultLatestUrl
    && Updater.ResolveLatestUrl(Updater.DefaultLatestUrl) == Updater.DefaultLatestUrl
    && Updater.IsRepoLatestUrl("https://github.com/minhduc7812/Muse-Hub/releases/download/v48.0.0/latest.json"));
Check("sao chep khoa kenh chung khong hien gia tri",
    TailscaleHall.ChannelKeyCopy("khoa-mau-123").Ok
    && TailscaleHall.ChannelKeyCopy("khoa-mau-123").Text == "khoa-mau-123"
    && !TailscaleHall.ChannelKeyCopy("khoa-mau-123").Message.Contains("khoa-mau-123")
    && !TailscaleHall.ChannelKeyCopy("").Ok
    && TailscaleHall.ChannelKeyCopy("  ").Text is null
    && TailscaleHall.ChannelKeyCopy(null).Message.Contains("Chưa có khóa"));
Check("cap nhat ghi bat ra file chay tach roi mo lai",
    Updater.ReplaceScriptPath("/tmp/data").EndsWith("cap-nhat-thay-exe.bat")
    && Updater.UpdateLogPath("/tmp/data").EndsWith("cap-nhat.log")
    && Updater.ReplaceCommand(@"C:\Hub\data\cap-nhat-thay-exe.bat").FileName == "cmd.exe"
    && Updater.ReplaceCommand(@"C:\Hub\data\cap-nhat-thay-exe.bat").Arguments
        == "/c \"C:\\Hub\\data\\cap-nhat-thay-exe.bat\""
    && !Updater.ReplaceCommand(@"C:\Hub\data\cap-nhat-thay-exe.bat").Arguments.Contains("@echo")
    && Updater.BuildReplaceScript(@"C:\Hub\MuseHub.exe", @"C:\Hub\MuseHub.exe.new", @"C:\Hub\data\cap-nhat.log")
        .Contains("move /y \"C:\\Hub\\MuseHub.exe.new\" \"C:\\Hub\\MuseHub.exe\"")
    && Updater.BuildReplaceScript(@"C:\Hub\MuseHub.exe", @"C:\Hub\MuseHub.exe.new", @"C:\Hub\data\cap-nhat.log")
        .Contains("start \"\" \"C:\\Hub\\MuseHub.exe\"")
    && Updater.BuildReplaceScript(@"C:\Hub\MuseHub.exe", @"C:\Hub\MuseHub.exe.new", @"C:\Hub\data\cap-nhat.log")
        .Contains("cap-nhat.log")
    && Updater.BuildReplaceScript(@"C:\Hub\MuseHub.exe", @"C:\Hub\MuseHub.exe.new", @"C:\Hub\data\cap-nhat.log")
        .Contains("GEQ 60"));
Check("404 fallback mac dinh dung 1 lan",
    Updater.ShouldFallbackToDefault("https://github.com/minhduc7812/Muse-Hub/releases/download/v48.0.0/latest.json", 404)
    && !Updater.ShouldFallbackToDefault(Updater.DefaultLatestUrl, 404)
    && !Updater.ShouldFallbackToDefault("https://github.com/minhduc7812/Muse-Hub/releases/download/v48.0.0/latest.json", 500));
var sha = Updater.Sha256Hex(Encoding.UTF8.GetBytes("hub"));
Check("verify sha", Updater.VerifySha256(Encoding.UTF8.GetBytes("hub"), sha)
    && !Updater.VerifySha256(Encoding.UTF8.GetBytes("khac"), sha));
Check("latest parse", Updater.ParseLatest(
    "{\"version\":\"49.0.1\",\"exeUrl\":\"https://x/MuseHub.exe\",\"sha256\":\"" + sha + "\"}")?.Version == "49.0.1");
Check("hermes loopback", HermesApi.IsLoopbackUrl("http://127.0.0.1:8642/v1/chat/completions")
    && !HermesApi.IsLoopbackUrl("https://example.com/v1"));


// Cổng thư viện 2 chiều qua 8765: khóa trạm, chặn thoát thư mục, ghi+hash+biên nhận
var libRoot = Path.Combine(tmp, "library");
Directory.CreateDirectory(Path.Combine(libRoot, "Vault", "wiki"));
File.WriteAllText(Path.Combine(libRoot, "Vault", "wiki", "chuan.md"), "chuẩn nhà");
var libHall = new TailscaleHallStore();
var gate = new LibraryGate(() => libRoot, libHall);
var noQuery = new Dictionary<string, string>();
Check("thư viện khóa sai/chung 401",
    gate.Route("GET", "/library", noQuery, "", null).Status.StartsWith("401"));
var libList = gate.Route("GET", "/library", noQuery, "", "Milo");
Check("thư viện danh sách nhóm", libList.Status.StartsWith("200") && libList.Payload.Contains("Vault"));
var search = gate.Route("GET", "/library/search",
    new Dictionary<string, string> { ["q"] = "chuan" }, "", "Milo");
Check("thư viện tra cứu", search.Payload.Contains("wiki/chuan.md"));
Check("thoát thư mục bị chặn", gate.Route("GET", "/library/file",
    new Dictionary<string, string> { ["group"] = "Vault", ["path"] = "../bi-mat.md" }, "", "Milo")
    .Status.StartsWith("403"));
Check("loại file lạ bị chặn", gate.ResolvePath("Vault", "wiki/x.exe") is null);
Check("nhóm lạ bị chặn", LibraryGate.CanonicalGroup("Drive") is null
    && LibraryGate.CanonicalGroup("bo-nao-1") == "Bộ não 1");
var writeBody = "{\"group\":\"ZeroMem\",\"path\":\"tram/milo.md\",\"content\":\"biên nhận mẫu\",\"clientId\":\"w1\"}";
var written = gate.Route("POST", "/library/file", noQuery, writeBody, "Milo");
Check("ghi thư viện + hash", written.Status.StartsWith("200")
    && written.Payload.Contains(LibraryGate.Sha256("biên nhận mẫu"))
    && File.ReadAllText(Path.Combine(libRoot, "ZeroMem", "tram", "milo.md")) == "biên nhận mẫu");
Check("ghi kèm biên nhận sảnh", written.Receipt is not null
    && written.Receipt.Text.Contains("BIEN-NHAN") && libHall.Count == 1);
Check("đọc lại file đã ghi", gate.Route("GET", "/library/file",
    new Dictionary<string, string> { ["group"] = "zeromem", ["path"] = "tram/milo.md" }, "", "Ember")
    .Payload.Contains("biên nhận mẫu"));
Check("không xoá qua API", gate.Route("DELETE", "/library/file", noQuery, "", "Milo")
    .Status.StartsWith("405"));
Check("khóa ghi một trạm", gate.TryEnterWrite("Milo") && !gate.TryEnterWrite("Ember"));
gate.ExitWrite("Milo");
Check("nhả khóa ghi", gate.TryEnterWrite("Ember"));
gate.ExitWrite("Ember");
Check("file quá dài bị chặn", gate.Route("POST", "/library/file", noQuery,
    "{\"group\":\"Vault\",\"path\":\"x.md\",\"content\":\"" + new string('a', LibraryGate.MaxContentChars + 1) + "\"}",
    "Milo").Status.StartsWith("413"));
Check("nhóm truyện/video", LibraryGate.CanonicalGroup("bo-truyen") == "Bộ truyện"
    && LibraryGate.CanonicalGroup("du-an-video") == "Dự án Video");
var epubBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 1, 2, 3, 4 };
var epubSha = LibraryGate.Sha256Bytes(epubBytes);
var epubBody = "{\"group\":\"bo-truyen\",\"path\":\"mau.epub\",\"contentBase64\":\""
    + Convert.ToBase64String(epubBytes) + "\",\"sha256\":\"" + epubSha + "\",\"clientId\":\"epub1\"}";
var epubWritten = gate.Route("POST", "/library/file", noQuery, epubBody, "Milo");
Check("ghi EPUB + hash thật", epubWritten.Status.StartsWith("200")
    && epubWritten.Payload.Contains(epubSha)
    && File.ReadAllBytes(Path.Combine(libRoot, "Bộ truyện", "mau.epub")).SequenceEqual(epubBytes));
Check("EPUB không ghi đè", gate.Route("POST", "/library/file", noQuery, epubBody, "Milo")
    .Status.StartsWith("409"));
Check("đọc EPUB base64", gate.Route("GET", "/library/file",
    new Dictionary<string, string> { ["group"] = "bo-truyen", ["path"] = "mau.epub" }, "", "Ember")
    .Payload.Contains(Convert.ToBase64String(epubBytes)));
Check("EPUB traversal bị chặn", gate.Route("POST", "/library/file", noQuery,
    epubBody.Replace("mau.epub", "../mau.epub"), "Milo").Status.StartsWith("403"));
// Định tuyến 8765 thật: khóa riêng trạm vào được thư viện, khóa sai 401
var miloToken = registry.ForStation("Milo")!.Token;
var routed = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/library",
    new Dictionary<string, string> { ["X-Hub-Token"] = miloToken }, "", null, registry, gate);
Check("8765 khóa trạm đọc thư viện", routed.Status.StartsWith("200"));
var routedBad = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/library",
    new Dictionary<string, string> { ["X-Hub-Token"] = "khoa-sai" }, "", null, registry, gate);
Check("8765 khóa sai thư viện 401", routedBad.Status.StartsWith("401"));

// Cầu sảnh ShardBrowser: chống trùng, báo nhận x/y, trả lời ổn định vào sảnh+8765
var fakeDriver = new FakeChatDriver();
var bridgeHall = new TailscaleHallStore();
TailMessage? bridgeReply = null;
var bridge = new HallBridgeCoordinator(fakeDriver, bridgeHall, m => bridgeReply = m);
var report = await bridge.DispatchAsync("Quan", new[] { "Milo", "Ember" }, "điểm danh",
    replyTimeout: TimeSpan.FromSeconds(12));
Check("cầu báo trạm nhận x/y", report.Received.Count == 1 && report.Missed.Count == 1
    && report.Summary.Contains("Trạm nhận 1/2"));
Check("trả lời ổn định hiện sảnh", bridgeReply is not null && bridgeReply.Sender == "Milo"
    && bridgeHall.Since(0, "Quan").Any(m => m.Text.Contains("Milo điểm danh")));
var dup = await bridge.DispatchAsync("Quan", new[] { "Milo", "Ember" }, "điểm danh",
    replyTimeout: TimeSpan.Zero);
Check("cầu chống gửi trùng", dup.Duplicate && fakeDriver.Sent.Count == 2);
var stability = new ReplyStability("alo");
Check("trả lời cũ baseline bị bỏ", new ReplyStability("alo", "cũ").Observe("cũ") is null);
Check("ổn định cần 2 lượt giống nhau", stability.Observe("đáp") is null
    && stability.Observe("đáp") == "đáp" && new ReplyStability("alo").Observe("alo") is null);
var preview = new ReplyPreview("alo", "cũ");
Check("preview bỏ baseline và tin đã gửi", preview.Observe("cũ").Text is null
    && preview.Observe("alo").Text is null && preview.Observe("").Text is null);
var p1 = preview.Observe("đang viết");
Check("preview hiện ngay lần đầu khác baseline", p1.Text == "đang viết" && !p1.Stable);
var p2 = preview.Observe("đang viết tiếp");
Check("preview cập nhật phần viết dở", p2.Text == "đang viết tiếp" && !p2.Stable);
var p3 = preview.Observe("đang viết tiếp");
Check("preview ổn định khi 2 lượt giống nhau", p3.Text is null && p3.Stable);
Check("mở hồ sơ luôn có CDP, thu nhỏ bằng setWindowBounds",
    ShardBrowserRules.StartPath("p1", true).Contains("headless=true")
    && ShardBrowserRules.StartPath("p1", true).Contains("cdp=true")
    && ShardBrowserRules.StartPath("p1", false).Contains("headless=false")
    && ShardBrowserRules.MinimizeWindowPayload(2, 7).Contains("Browser.setWindowBounds")
    && ShardBrowserRules.MinimizeWindowPayload(2, 7).Contains("minimized")
    && ShardBrowserRules.GetWindowPayload(1, "T1").Contains("Browser.getWindowForTarget")
    && !ShardBrowserRules.StartPath("p1", false).Contains("minimized")
    && !ShardBrowserRules.StartPath("p1", false).Contains("background")
    && !ShardBrowserRules.StartPath("p1", false).Contains("headless=true"));
Check("script điền+gửi khung soạn", ComposerScript.FillAndSend("alo").Contains("contenteditable")
    && ComposerScript.ReadLastReply.Contains("innerText"));
Check("CDP devtools parse muse.ai", CdpStationChatDriver.ParseDevToolsList(
    "[{\"url\":\"https://muse.ai/chat\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/dev\"}]")
    == "ws://127.0.0.1:9/dev");
Check("CDP devtools bỏ service worker, lấy trang muse.ai",
    CdpStationChatDriver.ParseDevToolsList(
    "[{\"type\":\"service_worker\",\"url\":\"https://muse.ai/sw.js\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/sw\"}," +
    "{\"type\":\"page\",\"url\":\"about:blank\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/blank\"}]")
    == "ws://127.0.0.1:9/blank");
Check("probe khung soạn: điều hướng muse.ai + nhận diện đăng nhập",
    ComposerScript.Probe.Contains("muse.ai") && ComposerScript.Probe.Contains("login")
    && ComposerScript.Probe.Contains("ready") && ComposerScript.Probe.Contains("loading"));
Check("gửi chỉ chọn khung soạn đang hiện + xác minh đã gửi",
    ComposerScript.FillAndSend("alo").Contains("getBoundingClientRect")
    && ComposerScript.FillAndSend("alo").Contains("notsent"));
Check("CDP Input.insertText điền tin cậy khung React",
    CdpStationChatDriver.InputInsertTextPayload(3, "@quan").Contains("Input.insertText")
    && CdpStationChatDriver.InputInsertTextPayload(3, "@quan").Contains("@quan"));
Check("CDP Enter tin cậy gửi tin",
    CdpStationChatDriver.EnterKeyPayload(4, true).Contains("Input.dispatchKeyEvent")
    && CdpStationChatDriver.EnterKeyPayload(4, true).Contains("keyDown")
    && CdpStationChatDriver.EnterKeyPayload(5, false).Contains("keyUp")
    && CdpStationChatDriver.EnterKeyPayload(4, true).Contains("Enter"));
Check("focus+chọn hết khung soạn trước insertText",
    ComposerScript.FocusComposer.Contains("focus") && ComposerScript.FocusComposer.Contains("selectAll"));
Check("xác minh khung trống sau gửi, không chạm nút/chuột",
    !ComposerScript.SendState("@quan").Contains("button")
    && ComposerScript.SendState("@quan").Contains("empty"));
Check("focus emulation: focus khung soạn không kéo cửa sổ hồ sơ lên",
    CdpStationChatDriver.FocusEmulationPayload(6, "S1").Contains("Emulation.setFocusEmulationEnabled")
    && CdpStationChatDriver.FocusEmulationPayload(6, "S1").Contains("true")
    && !ComposerScript.FocusComposer.Contains("scrollIntoView"));
Check("gửi tự động tuyệt đối không chuột thật",
    typeof(CdpStationChatDriver).GetMethod("MouseClickPayload") is null
    && typeof(CdpStationChatDriver).GetMethod("SendPressKind") is null);
Check("tạo target nền không bật cửa sổ hồ sơ",
    CdpStationChatDriver.CreateTargetPayload(7).Contains("Target.createTarget")
    && CdpStationChatDriver.CreateTargetPayload(7).Contains("\"background\":true"));
Check("hồ sơ đang mở: gửi tự động không start lại kéo cửa sổ",
    !ShardBrowserRules.ShouldStart(running: true, automated: true)
    && ShardBrowserRules.ShouldStart(running: false, automated: true)
    && ShardBrowserRules.ShouldStart(running: true, automated: false));
var deadDriver = new CdpStationChatDriver(dead);
var deadSend = await deadDriver.SendAsync("Milo", "alo");
Check("Shard chưa cài cầu báo chưa nối", !deadSend.Received && deadSend.Detail.Contains("chưa nối"));

// Ghép trạm không qua chat: xin ghép -> duyệt -> nhận khóa 1 lần
var pairing = new PairingGate();
var nonce = "nonce-quan-12345678901234567890";
var pairReq = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/pair/request",
    new Dictionary<string, string>(), "{\"station\":\"Quan\",\"nonce\":\"" + nonce + "\"}", null, registry, gate, pairing);
Check("ghép trạm xin chờ duyệt", pairReq.Status.StartsWith("200") && pairing.PendingStation == "Quan");
var pairEarly = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/pair/claim",
    new Dictionary<string, string>(), "{\"nonce\":\"" + nonce + "\"}", null, registry, gate, pairing);
Check("chưa duyệt chưa cấp khóa", pairEarly.Payload.Contains("pending") && !pairEarly.Payload.Contains(registry.ForStation("Quan")!.Token));
Check("duyệt ghép Quan", pairing.ApprovePending() == "Quan");
var pairClaim = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/pair/claim",
    new Dictionary<string, string>(), "{\"nonce\":\"" + nonce + "\"}", null, registry, gate, pairing);
Check("nhận khóa riêng sau duyệt", pairClaim.Payload.Contains(registry.ForStation("Quan")!.Token));
var pairAgain = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/pair/claim",
    new Dictionary<string, string>(), "{\"nonce\":\"" + nonce + "\"}", null, registry, gate, pairing);
Check("khóa ghép chỉ nhận 1 lần", pairAgain.Status.StartsWith("404"));

// Bảng Điều phối thật: lưu bền, CLAIM/biên nhận đúng trạm, /tasks khóa riêng
var taskFile = Path.Combine(tmp, "dieu-phoi.json");
var taskStore = new TaskStore(taskFile);
var seeded = taskStore.Load();
Check("dieu phoi seed lan dau + luu ben", seeded.Count == 3 && File.Exists(taskFile)
    && new TaskStore(taskFile).Load().Count == 3);
var emberTask = seeded.First(t => t.Station == "Ember");
Check("claim sai tram bi chan", taskStore.Claim(emberTask.Id, "Milo").Task is null);
Check("claim dung tram", taskStore.Claim(emberTask.Id, "Ember").Task?.State == "đang làm"
    && new TaskStore(taskFile).Load().First(t => t.Id == emberTask.Id).State == "đang làm");
Check("claim lai sai trang thai bi chan", taskStore.Claim(emberTask.Id, "Ember").Task is null);
Check("bien nhan nop nghiem thu", taskStore.Receipt(emberTask.Id, "Ember", "việc dở: Điểu Nhân lô 4").Task?.State == "nộp nghiệm thu");
var emberToken = registry.ForStation("Ember")!.Token;
var tasksBad = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/tasks",
    new Dictionary<string, string> { ["X-Hub-Token"] = "khoa-sai" }, "", null, registry, gate, null, null, taskStore);
Check("8765 tasks khoa sai 401", tasksBad.Status.StartsWith("401"));
var tasksEmber = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/tasks",
    new Dictionary<string, string> { ["X-Hub-Token"] = emberToken }, "", null, registry, gate, null, null, taskStore);
Check("8765 tasks tram chi thay viec minh", tasksEmber.Status.StartsWith("200")
    && tasksEmber.Payload.Contains("Ember") && !tasksEmber.Payload.Contains("Beacon"));
var localTask = taskStore.Load().First(t => t.Station == "Local");
var claimWrong = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/tasks/claim",
    new Dictionary<string, string> { ["X-Hub-Token"] = emberToken },
    "{\"id\":\"" + localTask.Id + "\"}", null, registry, gate, null, null, taskStore);
Check("8765 claim viec tram khac 409", claimWrong.Status.StartsWith("409"));
var localToken = registry.ForStation("Local")!.Token;
TaskItem? taskEvent = null;
var claimLocal = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/tasks/claim",
    new Dictionary<string, string> { ["X-Hub-Token"] = localToken },
    "{\"id\":\"" + localTask.Id + "\"}", null, registry, gate, null, null, taskStore,
    (t, kind) => taskEvent = t);
Check("8765 claim dung tram + su kien giao dien", claimLocal.Status.StartsWith("200")
    && taskEvent?.State == "đang làm" && libHall.Since(0, "Quan").Any(m => m.Text.Contains("CLAIM")));
var receiptLocal = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/tasks/receipt",
    new Dictionary<string, string> { ["X-Hub-Token"] = localToken },
    "{\"id\":\"" + localTask.Id + "\",\"receipt\":\"Hermes 8642 mo, thu vien doc ghi dat\"}",
    null, registry, gate, null, null, taskStore);
Check("8765 bien nhan dung tram", receiptLocal.Status.StartsWith("200")
    && receiptLocal.Payload.Contains("nộp nghiệm thu"));

// Tích chọn trạm: Selected đổi phải báo PropertyChanged để checkbox DataGrid
// ghi ngược ngay, không chờ commit cả dòng (lỗi sập 1.0.6).
var tickRow = StationRow.From("Beacon");
var tickEvents = 0;
tickRow.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(StationRow.Selected)) tickEvents++; };
tickRow.Selected = true; tickRow.Selected = true; tickRow.Selected = false;
Check("tich chon tram bao PropertyChanged dung 2 lan", tickEvents == 2 && !tickRow.Selected);
tickRow.Selected = true;
Check("tich chon tram SetEnabled chi tram da tich",
    StationTable.SetEnabled(new[] { tickRow, StationRow.From("Ember") }, false) == 1 && !tickRow.Enabled);

// Muse Network trong Hub: nhãn nguồn, lệnh chờ Quan chuyển, relay 8765
Check("nhan nguon sanh", HallSources.Label("muse-network") == "Muse Network qua Quan"
    && HallSources.Label("tailscale") == "Tailscale 8765"
    && HallSources.Label("local") == "tại máy"
    && HallSources.Format("Cậu", "Ember", "lệnh", "local", "cho-quan-chuyen").Contains("chờ Quan chuyển"));
var quanToken = registry.ForStation("Quan")!.Token;
libHall.Add("Cậu", "Ember", "điểm danh qua Muse Network", "cho-quan-chuyen", "local", "cmd-quan-1");
var quanRead = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/messages?since=0",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken }, "", null, registry, gate);
Check("quan doc lenh cho chuyen @tram khac", quanRead.Status.StartsWith("200")
    && quanRead.Payload.Contains("cho-quan-chuyen") && quanRead.Payload.Contains("điểm danh qua Muse Network"));
var relayBad = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/messages",
    new Dictionary<string, string> { ["X-Hub-Token"] = emberToken },
    "{\"source\":\"muse-network\",\"station\":\"Ember\",\"target\":\"Quan\",\"text\":\"gia danh relay\"}",
    null, registry, gate);
Check("relay muse-network tram khac 403", relayBad.Status.StartsWith("403"));
TailMessage? relayMsg = null;
var relayOk = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/messages",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken },
    "{\"source\":\"muse-network\",\"station\":\"Ember\",\"target\":\"Quan\",\"text\":\"biên nhận nạp trạm phụ\",\"clientId\":\"relay-1\"}",
    m => relayMsg = m, registry, gate);
Check("relay muse-network quan chuyen bien nhan", relayOk.Status.StartsWith("200")
    && relayOk.Payload.Contains("\"source\":\"muse-network\"")
    && relayMsg is { Sender: "Ember", Source: "muse-network", Kind: "muse-network" });
var relayStationBad = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "POST", "/messages",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken },
    "{\"source\":\"muse-network\",\"station\":\"Local\",\"target\":\"Quan\",\"text\":\"tram chua noi\"}",
    null, registry, gate);
Check("relay station chua noi muse-network 400", relayStationBad.Status.StartsWith("400"));
var chatFile = Path.Combine(tmp, "sanh.json");
new ChatStore(chatFile).Append("Ember", "biên nhận", "muse-network", "muse-network");
Check("sanh luu ben kem nguon", new ChatStore(chatFile).Load() is [{ Source: "muse-network" }]);

// Bản điện thoại 1.1.0: /phone, manifest, /phone/status, khóa kênh đọc thư viện
var phonePage = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/phone",
    new Dictionary<string, string>(), "");
Check("phone page chip tram", phonePage.Status.StartsWith("200") &&
    phonePage.Payload.Contains("@Beacon") && phonePage.Payload.Contains("manifest.webmanifest"));
var manifest = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/manifest.webmanifest",
    new Dictionary<string, string>(), "");
Check("phone manifest", manifest.Payload.Contains("/phone"));
var phoneStatus = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/phone/status",
    new Dictionary<string, string> { ["X-Hub-Token"] = "khoa-chung" }, "");
Check("phone status 5 tram", phoneStatus.Status.StartsWith("200") &&
    phoneStatus.Payload.Contains("Beacon") && phoneStatus.Payload.Contains("Rocky"));
var libPhone = TailscaleHallServer.RouteRequest(libHall, "khoa-chung", "GET", "/library",
    new Dictionary<string, string> { ["X-Hub-Token"] = "khoa-chung" }, "", null, registry, gate);
Check("phone khoa kenh doc thu vien", libPhone.Status.StartsWith("200"));

// Hàng duyệt quyền 1.1.4: tạo/xem chéo bị chặn/duyệt/từ chối/lưu bền/tin sảnh
var approvalFile = Path.Combine(tmp, "duyet-quyen.json");
var approvalStore = new ApprovalStore(approvalFile);
var approvalHall = new TailscaleHallStore();
ApprovalItem? approvalEvent = null;
var xinDuyet = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals",
    new Dictionary<string, string> { ["X-Hub-Token"] = miloToken },
    "{\"title\":\"Gửi EPUB vào Bộ truyện\",\"detail\":\"Điểu Nhân 359/359\",\"kind\":\"thư viện\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore, (a, k) => approvalEvent = a);
Check("duyet quyen tram dang yeu cau", xinDuyet.Status.StartsWith("200")
    && xinDuyet.Payload.Contains("\"state\":\"pending\"") && approvalEvent?.Station == "Milo"
    && approvalHall.Since(0, "Quan").Any(m => m.Text.Contains("XIN-DUYET")));
var approvalId = approvalEvent!.Id;
var xinThieuTitle = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals",
    new Dictionary<string, string> { ["X-Hub-Token"] = miloToken }, "{\"detail\":\"x\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen thieu title 400", xinThieuTitle.Status.StartsWith("400"));
var xinKhoaChung = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals",
    new Dictionary<string, string> { ["X-Hub-Token"] = "khoa-chung" },
    "{\"title\":\"gia danh\"}", null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen khoa chung dang thay 403", xinKhoaChung.Status.StartsWith("403"));
var xemCheo = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "GET", "/approvals",
    new Dictionary<string, string> { ["X-Hub-Token"] = emberToken }, "",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen tram khac khong thay", xemCheo.Status.StartsWith("200")
    && !xemCheo.Payload.Contains(approvalId));
var xemQuan = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "GET", "/approvals",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken }, "",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen quan thay tat ca + pending", xemQuan.Payload.Contains(approvalId)
    && xemQuan.Payload.Contains("\"pending\":1"));
var tuDuyet = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals/decide",
    new Dictionary<string, string> { ["X-Hub-Token"] = miloToken },
    "{\"id\":\"" + approvalId + "\",\"decision\":\"approve\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen tram tu duyet 403", tuDuyet.Status.StartsWith("403")
    && approvalStore.PendingCount == 1);
var duyet = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals/decide",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken },
    "{\"id\":\"" + approvalId + "\",\"decision\":\"approve\",\"note\":\"gửi kèm mã băm\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen quan duyet + tin sanh dung tram", duyet.Status.StartsWith("200")
    && duyet.Payload.Contains("\"state\":\"approved\"")
    && approvalHall.Since(0, "Milo").Any(m => m.Sender == "Quan" && m.Target == "Milo"
        && m.Text.Contains("DUYET-QUYEN") && m.Text.Contains("ĐÃ DUYỆT")));
Check("duyet quyen luu ben doc lai", new ApprovalStore(approvalFile).Load()
    is [{ State: "approved", Note: "gửi kèm mã băm", DecidedBy: "Quan" }]);
var duyetLai = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals/decide",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken },
    "{\"id\":\"" + approvalId + "\",\"decision\":\"reject\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen da quyet khong doi lai 409", duyetLai.Status.StartsWith("409"));
var (item2, _) = approvalStore.Create("Ember", "Mở lô dịch mới", "RAM còn thấp", "hàng dịch");
Check("duyet quyen pending len dau", approvalStore.VisibleFor("Quan")[0].Id == item2!.Id
    && approvalStore.VisibleFor("Milo").All(a => a.Station == "Milo"));
var tuChoi = TailscaleHallServer.RouteRequest(approvalHall, "khoa-chung", "POST", "/approvals/decide",
    new Dictionary<string, string> { ["X-Hub-Token"] = quanToken },
    "{\"id\":\"" + item2.Id + "\",\"approved\":false,\"note\":\"chờ RAM hồi\"}",
    null, registry, gate, null, null, taskStore, null, approvalStore);
Check("duyet quyen tu choi + tin sanh", tuChoi.Status.StartsWith("200")
    && tuChoi.Payload.Contains("\"state\":\"rejected\"")
    && approvalHall.Since(0, "Ember").Any(m => m.Target == "Ember" && m.Text.Contains("ĐÃ TỪ CHỐI"))
    && approvalStore.PendingCount == 0);

// Cổng kiểm duyệt Sổ 1.1.8 + kho Sổ local
var soFile = Path.Combine(tmp, "so-de-xuat.json");
var soStore = new SoProposalStore(soFile);
var soLocal = new SoLocalStore(Path.Combine(tmp, "so"));
var soFiltered = new SoFilteredStore(Path.Combine(tmp, "so"));
var soPkg = new SoPkgStore(Path.Combine(tmp, "so"));
var soHall = new TailscaleHallStore();
SoProposalItem? soEvent = null;
(string Status, string ContentType, string Payload) SoRoute(string method, string path, string token, string body) =>
    TailscaleHallServer.RouteRequest(soHall, "khoa-chung", method, path,
        new Dictionary<string, string> { ["X-Hub-Token"] = token }, body,
        null, registry, gate, null, null, taskStore, null, approvalStore, null,
        soStore, (a, k) => soEvent = a, soLocal, soFiltered, soPkg);
var soXin = SoRoute("POST", "/so-de-xuat", miloToken,
    "{\"tab\":\"LPBank – Hợp đồng LPBank\",\"range\":\"O395\",\"oldValue\":\"01/01-07/2026\",\"newValue\":\"02/01-07/2026\",\"source\":\"PL gốc\",\"reason\":\"sửa số PL\"}");
Check("so tram gui de xuat + tin sanh Local", soXin.Status.StartsWith("200")
    && soXin.Payload.Contains("\"state\":\"pending\"") && soEvent?.Station == "Milo"
    && soHall.Since(0, "Local").Any(m => m.Target == "Local" && m.Text.Contains("SO-DE-XUAT")));
var soId = soEvent!.Id;
Check("so thieu tab 400", SoRoute("POST", "/so-de-xuat", miloToken,
    "{\"range\":\"O1\",\"newValue\":\"x\"}").Status.StartsWith("400"));
Check("so khoa chung gui thay 403", SoRoute("POST", "/so-de-xuat", "khoa-chung",
    "{\"tab\":\"t\",\"range\":\"O1\",\"newValue\":\"x\"}").Status.StartsWith("403"));
Check("so tram khac khong thay de xuat", !SoRoute("GET", "/so-de-xuat", emberToken, "").Payload.Contains(soId));
Check("so Local thay tat ca + pending", SoRoute("GET", "/so-de-xuat", localToken, "").Payload.Contains(soId)
    && SoRoute("GET", "/so-de-xuat", localToken, "").Payload.Contains("\"pending\":1"));
Check("so tram tu duyet 403", SoRoute("POST", "/so-de-xuat/decide", miloToken,
    "{\"id\":\"" + soId + "\",\"decision\":\"approve\"}").Status.StartsWith("403")
    && soStore.PendingCount == 1);
var soDuyet = SoRoute("POST", "/so-de-xuat/decide", localToken,
    "{\"id\":\"" + soId + "\",\"decision\":\"approve\",\"note\":\"khớp PL gốc\"}");
Check("so Local duyet + tin sanh dung tram", soDuyet.Status.StartsWith("200")
    && soDuyet.Payload.Contains("\"state\":\"approved\"")
    && soHall.Since(0, "Milo").Any(m => m.Sender == "Local" && m.Target == "Milo"
        && m.Text.Contains("SO-KIEM-DUYET") && m.Text.Contains("ĐÃ DUYỆT")));
Check("so luu ben doc lai", new SoProposalStore(soFile).Load()
    is [{ State: "approved", Note: "khớp PL gốc", DecidedBy: "Local" }]);
Check("so da quyet khong doi lai 409", SoRoute("POST", "/so-de-xuat/decide", quanToken,
    "{\"id\":\"" + soId + "\",\"decision\":\"reject\"}").Status.StartsWith("409"));
var (soItem2, _) = soStore.Create("Ember", "Khách lẻ – Hợp đồng", "I10", "PL05", "PL06", "Bus", "gia hạn");
Check("so Quan tu choi + tin sanh", SoRoute("POST", "/so-de-xuat/decide", quanToken,
    "{\"id\":\"" + soItem2!.Id + "\",\"approved\":false,\"note\":\"chờ PL gốc\"}").Status.StartsWith("200")
    && soHall.Since(0, "Ember").Any(m => m.Target == "Ember" && m.Text.Contains("ĐÃ TỪ CHỐI"))
    && soStore.PendingCount == 0);
var soHealth = SoRoute("GET", "/health", "khoa-chung", "");
Check("so health pendingSo", soHealth.Payload.Contains("\"pendingSo\":0"));
var xlsx1 = new byte[] { (byte)'P', (byte)'K', 3, 4, 1, 2, 3 };
var xlsx2 = new byte[] { (byte)'P', (byte)'K', 3, 4, 9, 9, 9, 9 };
Check("so local chua co file", SoRoute("GET", "/so-local/status", localToken, "").Payload.Contains("\"exists\":false"));
Check("so local tram thuong bi chan status", SoRoute("GET", "/so-local/status", miloToken, "").Status.StartsWith("403"));
Check("so local tram thuong bi chan nap", SoRoute("POST", "/so-local/file", miloToken,
    "{\"contentBase64\":\"" + Convert.ToBase64String(xlsx1) + "\"}").Status.StartsWith("403"));
Check("so local file khong PK 400", SoRoute("POST", "/so-local/file", localToken,
    "{\"contentBase64\":\"" + Convert.ToBase64String(new byte[] { 1, 2, 3 }) + "\"}").Status.StartsWith("400"));
var soNap1 = SoRoute("POST", "/so-local/file", localToken,
    "{\"contentBase64\":\"" + Convert.ToBase64String(xlsx1) + "\"}");
Check("so local Local nap + sha", soNap1.Status.StartsWith("200")
    && soNap1.Payload.Contains("\"exists\":true") && soLocal.Status().Bytes == xlsx1.Length
    && soLocal.Status().Sha256.Length == 64);
var soNap2 = SoRoute("POST", "/so-local/file", quanToken,
    "{\"contentBase64\":\"" + Convert.ToBase64String(xlsx2) + "\"}");
Check("so local ghi de co sao luu ban cu", soNap2.Status.StartsWith("200")
    && Directory.GetFiles(soLocal.BackupDir, "*.xlsx").Length == 1
    && File.ReadAllBytes(Directory.GetFiles(soLocal.BackupDir, "*.xlsx")[0]).SequenceEqual(xlsx1)
    && File.ReadAllBytes(soLocal.FilePath).SequenceEqual(xlsx2));
Check("so local sha lech 400", SoRoute("POST", "/so-local/file", localToken,
    "{\"contentBase64\":\"" + Convert.ToBase64String(xlsx1) + "\",\"sha256\":\"" + new string('0', 64) + "\"}")
    .Status.StartsWith("400"));

// Sổ đã lọc trong Hub 1.1.25 (dữ liệu lọc, cổng kiểm duyệt giữ nguyên)
var soDataJson = """
{"updatedAt":"2026-12-23","source":"so-da-loc","records":[
 {"id":"lp-505","tab":"LPBank","code":"505","name":"PGD Đô Thành","branch":"TP Hồ Chí Minh","status":"Có HĐ/PL","expiry":"","fields":{"PL mới nhất":"04/02-05/2026/HĐ-AH/PGDĐT"}},
 {"id":"hd-1","tab":"Hợp đồng","code":"","name":"Indovina gia hạn","status":"Hết hạn 31/12/2026","expiry":"2026-12-31","fields":{}},
 {"id":"vnvc-1","tab":"VNVC","code":"","name":"VNVC An Tây","status":"Tăng 1 vị trí","expiry":"","fields":{}}]}
""";
Check("so da loc chua co file", SoRoute("GET", "/so-da-loc/status", miloToken, "").Payload.Contains("\"records\":0"));
Check("so da loc khoa chung doc bi chan 403", SoRoute("GET", "/so-da-loc", "khoa-chung", "").Status.StartsWith("403"));
Check("so da loc tram thuong nap bi chan 403", SoRoute("POST", "/so-da-loc", miloToken, soDataJson).Status.StartsWith("403"));
var soNapLoc = SoRoute("POST", "/so-da-loc", localToken, soDataJson);
Check("so da loc Local nap + tin sanh", soNapLoc.Status.StartsWith("200")
    && soNapLoc.Payload.Contains("\"records\":3")
    && soHall.Since(0, "Quan").Any(m => m.Text.Contains("SO-DA-LOC")));
Check("so da loc tram doc + tim khong dau", SoRoute("GET", "/so-da-loc?q=do%20thanh", miloToken, "")
    .Payload.Contains("Đô Thành"));
Check("so da loc loc tab VNVC", SoRoute("GET", "/so-da-loc?tab=VNVC", emberToken, "")
    .Payload.Contains("An Tây") && !SoRoute("GET", "/so-da-loc?tab=VNVC", emberToken, "").Payload.Contains("Đô Thành"));
Check("so da loc stats + tabs", SoRoute("GET", "/so-da-loc", quanToken, "").Payload.Contains("\"total\":3"));
Check("so da loc truong cam bi chan, ban cu giu", SoRoute("POST", "/so-da-loc", localToken,
    """
{"records":[{"id":"x","name":"y","fields":{"token":"z"}}]}
""").Status.StartsWith("400")
    && soFiltered.Status().Records == 3);
Check("so da loc trung id bi chan", SoRoute("POST", "/so-da-loc", quanToken,
    """
{"records":[{"id":"a","name":"A"},{"id":"a","name":"B"}]}
""").Status.StartsWith("400"));
Check("so da loc han sai dinh dang bi chan", SoRoute("POST", "/so-da-loc", quanToken,
    """
{"records":[{"id":"a","name":"A","expiry":"31/12/2026"}]}
""").Status.StartsWith("400"));
var soNapLoc2 = SoRoute("POST", "/so-da-loc", quanToken,
    "{\"content\":" + System.Text.Json.JsonSerializer.Serialize(soDataJson) + "}");
Check("so da loc nap lai co sao luu ban cu", soNapLoc2.Status.StartsWith("200")
    && Directory.GetFiles(soFiltered.BackupDir, "*.json").Length == 1);
Check("so da loc logic tim ma xep dau + stats", SoFilteredLogic.Search(
        SoFilteredLogic.Parse(soDataJson).Records, "505")[0].Code == "505"
    && SoFilteredLogic.Stats(SoFilteredLogic.Parse(soDataJson).Records,
        new DateOnly(2026, 12, 23)).Expiring30 == 1);
Check("so health soFilteredRecords", SoRoute("GET", "/health", "khoa-chung", "")
    .Payload.Contains("\"soFilteredRecords\":3"));

// Sổ Live nguyên xi trong Hub: cầu nối google.script.run -> gói Hub
Check("so live chua co goi bao ro", SoLiveBridge.Dispatch(soPkg, "getBoot", "[]")
    .Contains("HUB-NO-DATA"));
var pkgJson = "{\"pkg\":{\"version\":107,\"metaFp\":\"fp1\",\"metaUpdated\":\"08:00 23/12/2026\",\"thangPhi\":\"T12/2026\",\"thangPhiVnvc\":\"T12/2026\",\"totals\":{},\"col\":{},\"lpbank\":[[\"505\",\"PGD Đô Thành\"]],\"hopdong\":[],\"ccht\":[],\"vnvc\":[],\"phieu\":[]},\"plan\":{\"block\":\"plan\",\"data\":{\"items\":[],\"journal\":[]}},\"suadoi\":{\"block\":\"suadoi\",\"data\":{\"items\":[]}}}";
Check("so pkg tram thuong nap bi chan 403", SoRoute("POST", "/so-pkg", miloToken, pkgJson).Status.StartsWith("403"));
Check("so pkg sai luoc do bi chan", SoRoute("POST", "/so-pkg", localToken, """
{"x":1}
""").Status.StartsWith("400"));
var pkgNap = SoRoute("POST", "/so-pkg", localToken, pkgJson);
Check("so pkg Local nap + tin sanh", pkgNap.Status.StartsWith("200")
    && pkgNap.Payload.Contains("\"version\":\"107\"")
    && soHall.Since(0, "Quan").Any(m => m.Text.Contains("SO-PKG")));
Check("so live getBoot head+meta+plan", SoLiveBridge.Dispatch(soPkg, "getBoot", "[]")
    is var boot && boot.Contains("\"block\":\"head\"") && boot.Contains("fp1")
    && boot.Contains("\"block\":\"plan\""));
Check("so live getBlocks lp chua lpbank", SoLiveBridge.Dispatch(soPkg, "getBlocks",
    """
[["lp","vnvc"],false]
""").Contains("Đô Thành"));
Check("so live getBlock suadoi", SoLiveBridge.Dispatch(soPkg, "getBlock",
    """
["suadoi",false]
""").Contains("\"block\":\"suadoi\""));
Check("so live getMeta", SoLiveBridge.Dispatch(soPkg, "getMeta", "[]").Contains("T12/2026"));
Check("so live ham ghi thanh de xuat kiem duyet", SoLiveBridge.Dispatch(soPkg,
    "markTaskDone", """
["12"]
""") is var wr && wr.Contains("__hubProposal")
    && wr.Contains("không ghi thẳng"));
Check("so live exportPdf bao chua noi", SoLiveBridge.Dispatch(soPkg, "exportPdf", "[]")
    .Contains("__hubError"));
Check("so live shim google.script.run", SoLiveBridge.ShimJs.Contains("google")
    && SoLiveBridge.ShimJs.Contains("withSuccessHandler"));
// Treo "Đang mở cuốn sổ…" 1.1.31: shim cũ gửi chuỗi JSON, vỏ chỉ đọc
// object nên nuốt lỗi, không trả lời. Phong bì phải đọc cả hai dạng.
Check("so live phong bi object doc duoc",
    SoLiveBridge.TryParseWebMessage(null,
        """{"id":7,"fn":"getBoot","args":[false]}""",
        out var envId1, out var envFn1, out var envArgs1)
    && envId1 == "7" && envFn1 == "getBoot" && envArgs1 == "[false]");
Check("so live phong bi chuoi kieu shim cu doc duoc",
    SoLiveBridge.TryParseWebMessage(
        """{"id":8,"fn":"getBlocks","args":[["lp","vnvc"],false]}""", null,
        out var envId2, out var envFn2, out var envArgs2)
    && envId2 == "8" && envFn2 == "getBlocks"
    && envArgs2.Contains("\"lp\""));
Check("so live WebMessageAsJson boc chuoi doc duoc",
    SoLiveBridge.TryParseWebMessage(null,
        System.Text.Json.JsonSerializer.Serialize(
            """{"id":9,"fn":"getMeta","args":[]}"""),
        out var envId3, out var envFn3, out _)
    && envId3 == "9" && envFn3 == "getMeta");
Check("so live phong bi rac bi tu choi ro",
    !SoLiveBridge.TryParseWebMessage("khong-phai-json", "\"rac\"",
        out _, out _, out _)
    && !SoLiveBridge.TryParseWebMessage(null, """{"id":1}""",
        out _, out _, out _));
Check("so live shim gui object + timeout chong treo",
    SoLiveBridge.ShimJs.Contains("postMessage(")
    && !SoLiveBridge.ShimJs.Contains("postMessage(JSON.stringify")
    && SoLiveBridge.ShimJs.Contains("30000")
    && SoLiveBridge.ShimJs.Contains("__hubSoReply"));
// O tim kiem 1.1.32 "chua hoat dong": tim chung can khoi phieu ma
// Trang 1 khong nap truoc, go moi xin khoi; khoi ve render lai toan
// trang dung lai o tim, mat focus + xoa dong ket qua. Shim phai nap
// truoc 4 khoi sau getBoot, phuc vu tu dem, giu focus o dang go.
Check("so live shim nap truoc khoi + giu focus o tim",
    SoLiveBridge.ShimJs.Contains("startPreload")
    && SoLiveBridge.ShimJs.Contains("['lp','ccht','vnvc','phieu']")
    && SoLiveBridge.ShimJs.Contains("blockCache")
    && SoLiveBridge.ShimJs.Contains("MutationObserver")
    && SoLiveBridge.ShimJs.Contains("focusCap")
    && SoLiveBridge.ShimJs.Contains("dispatchEvent(new Event('input'"));
var pkgNap2 = SoRoute("POST", "/so-pkg", quanToken,
    pkgJson.Replace("\"fp1\"", "\"fp1b\""));
Check("so pkg nap lai co sao luu", pkgNap2.Status.StartsWith("200")
    && Directory.GetFiles(soPkg.BackupDir, "*.json").Length == 1);
// Du lieu So co dinh offline: hat giong nhung Hub, khong ghi de, cache snapshot
var seedDir = Path.Combine(Path.GetTempPath(), "hub-so-seed-" + Guid.NewGuid().ToString("N"));
var seedStore = new SoPkgStore(seedDir);
var seedJson = "{\"pkg\":{\"version\":107,\"metaFp\":\"hub-offline-seed\",\"metaUpdated\":\"hat giong\",\"lpbank\":[],\"ccht\":[],\"vnvc\":[],\"phieu\":[]},\"plan\":{\"block\":\"plan\",\"data\":{\"items\":[],\"journal\":[]}},\"suadoi\":{\"block\":\"suadoi\",\"data\":{\"items\":[]}}}";
var seedSt = seedStore.SyncBundledData(seedJson);
Check("so offline gieo hat giong lan dau", seedSt.Exists && seedSt.IsSeed
    && File.Exists(seedStore.FilePath));
Check("so offline mo duoc khong HUB-NO-DATA", SoLiveBridge.Dispatch(seedStore, "getBoot", "[]")
    .Contains("hub-offline-seed"));
var seedSt2 = seedStore.SyncBundledData(pkgJson);
Check("so kem update du lieu that thay hat giong", seedSt2 is { IsSeed: false, MetaFp: "fp1" }
    && SoLiveBridge.Dispatch(seedStore, "getMeta", "[]").Contains("fp1"));
var seedSt3 = seedStore.SyncBundledData(seedJson);
Check("so kem update hat giong khong ghi de du lieu that", seedSt3.MetaFp == "fp1");
Check("so offline cache snapshot doc lai sau Save", seedStore.Status().MetaFp == "fp1");
Check("so offline hat giong sai luoc do khong gieo",
    new SoPkgStore(Path.Combine(seedDir, "x")).SyncBundledData("{\"x\":1}").Exists == false);


// AI Local giam sat So: bao cao viec ngay co hoc + duong Hub
var supJson = "{\"pkg\":{\"version\":107,\"metaFp\":\"fp-sup\",\"metaUpdated\":\"08:00 23/12/2026\",\"lpbank\":[],\"stringWarnings\":[\"canh bao mau\"],\"tasks\":[[\"STT\",\"Cong viec\",\"Nhom\",\"Bat dau\",\"Deadline\",\"Quan trong\",\"Khan cap\",\"Trang thai\",\"Ghi chu\"],[\"1\",\"Viec qua han\",\"LPBank\",\"\",\"01/12/2026\",\"\",\"\",\"Chua lam\",\"\"],[\"2\",\"Viec xong\",\"LPBank\",\"\",\"\",\"\",\"\",\"Hoan thanh\",\"\"]],\"states\":[[\"STT\",\"TrangThai\"]]},\"plan\":{\"block\":\"plan\",\"data\":{\"items\":[{\"id\":\"P1\",\"ten\":\"Ke hoach mau\",\"eff\":\"01/01/2027\",\"status\":\"Da duyet\",\"viecCon\":\"\"}]}},\"suadoi\":{\"block\":\"suadoi\",\"data\":{\"items\":[{\"id\":\"S-1\",\"maDonVi\":\"505\",\"truong\":\"PL\",\"giaTriCu\":\"a\",\"giaTriMoi\":\"b\",\"status\":\"Cho duyet\"}]}}}";
supJson = supJson.Replace("Da duyet", "Đã duyệt").Replace("Cho duyet", "Chờ duyệt")
    .Replace("Hoan thanh", "Hoàn thành").Replace("Chua lam", "Chưa làm");
var supStore = new SoPkgStore(Path.Combine(seedDir, "sup"));
supStore.SyncBundledData(supJson);
var supReport = SoSupervisor.DailyReport(supStore, new DateOnly(2026, 12, 23));
Check("so giam sat bao viec ngay", supReport.OpenTasks == 1 && supReport.OverdueTasks == 1
    && supReport.ActivePlan == 1 && supReport.PendingSuadoi == 1 && supReport.Warnings == 1
    && supReport.Text.Contains("QUÁ HẠN"));
Check("so giam sat hat giong khong bia so",
    SoSupervisor.DailyReport(new SoPkgStore(Path.Combine(seedDir, "trong")),
        new DateOnly(2026, 12, 23)).Text.Contains("chưa có dữ liệu Sổ thật"));
Check("so giam sat tram thuong 403", SoRoute("GET", "/so-giam-sat", miloToken, "").Status.StartsWith("403"));
Check("so giam sat Local doc bao cao", SoRoute("GET", "/so-giam-sat", localToken, "")
    .Payload.Contains("openTasks"));
Check("so giam sat Local dang bao cao sanh", SoRoute("POST", "/so-giam-sat/bao-cao", localToken, "")
    .Status.StartsWith("200") && soHall.Since(0, "Quan").Any(m => m.Text.Contains("BÁO CÁO SỔ")));
Check("so giam sat Quan khong dang thay Local", SoRoute("POST", "/so-giam-sat/bao-cao", quanToken, "")
    .Status.StartsWith("403"));

// Workflow So chot 23/12: chong ghi de nguoc + chong trung bao cao/dong bo
var wfStore = new SoPkgStore(Path.Combine(seedDir, "wf"));
var wfNew = pkgJson.Replace("\"fp1\"", "\"fp-moi\"").Replace("08:00 23/12/2026", "10:00 23/12/2026");
var wfOld = pkgJson.Replace("\"fp1\"", "\"fp-cu\"").Replace("08:00 23/12/2026", "08:49 23/12/2026");
wfStore.Save(wfNew);
Check("so kem update cu khong ghi de kho moi da dong bo",
    wfStore.SyncBundledData(wfOld).MetaFp == "fp-moi");
var wfNewer = pkgJson.Replace("\"fp1\"", "\"fp-moi-hon\"").Replace("08:00 23/12/2026", "11:00 23/12/2026");
Check("so kem update moi hon thay kho cu",
    wfStore.SyncBundledData(wfNewer).MetaFp == "fp-moi-hon");
Check("so kem update moc khong doc duoc giu kho that",
    wfStore.SyncBundledData(pkgJson.Replace("\"fp1\"", "\"fp-la\"")
        .Replace("08:00 23/12/2026", "khong-ro")).MetaFp == "fp-moi-hon");
Check("so bao cao khoa chong trung + thong bao ngan",
    SoSupervisor.ReportKey(supReport).Contains("23122026")
    && SoSupervisor.NotificationText(supReport).Contains("chờ Cậu duyệt"));
var baoLai = SoRoute("POST", "/so-giam-sat/bao-cao", localToken, "");
Check("so bao cao ngay trung khong dang lai",
    baoLai.Payload.Contains("\"posted\":false")
    && baoLai.Payload.Contains("notification"));
SoRoute("POST", "/so-pkg", localToken, pkgJson);
var pkgLai = SoRoute("POST", "/so-pkg", localToken, pkgJson);
Check("so dong bo goi khong doi bo qua", pkgLai.Payload.Contains("\"unchanged\":true"));

// DeepSeek Harness: module manifest/profile theo ghe/vong doi tu don
Check("module catalog sach", HubModules.Validate().Count == 0 && HubModules.Catalog.Length == 13);
Check("module profile quan du closure topo", HubModules.ResolveProfile("quan") is var quanMods
    && quanMods.Count == 13 && quanMods[0].Id == "core-shell"
    && quanMods.FindIndex(m => m.Id == "so-offline") < quanMods.FindIndex(m => m.Id == "so-gate"));
Check("module profile dich-truyen gon", HubModules.ResolveProfile("dich-truyen").Select(m => m.Id).ToArray()
    is var dt && dt.Contains("library") && !dt.Contains("so-offline") && !dt.Contains("key-vault"));
Check("module profile la rong", HubModules.ResolveProfile("khong-co").Count == 0 && !HubProfiles.IsValid("khong-co"));
Check("module validate trung + thieu dep + vong", HubModules.Validate(new[]
    {
        new HubModuleManifest("a", "hub:a", new[] { "b" }, new[] { "quan" }),
        new HubModuleManifest("a", "hub:a", new[] { "thieu" }, new[] { "la" }),
        new HubModuleManifest("b", "hub:b", new[] { "a" }, new[] { "quan" }),
    }) is var modErr && modErr.Any(e => e.Contains("trùng module"))
    && modErr.Any(e => e.Contains("thiếu phụ thuộc")) && modErr.Any(e => e.Contains("vòng"))
    && modErr.Any(e => e.Contains("profile lạ")));
var reg = new HubModuleRegistry();
var disposed = new List<string>();
foreach (var m in HubModules.Catalog)
    reg.Register(m, ctx => ctx.Track(new TrackProbe(m.Id, disposed)));
Check("module registry trung bi chan", reg.Register(HubModules.Catalog[0], _ => { }) is not null);
var startedSo = reg.StartProfile("so");
Check("module registry start profile so + service", startedSo.Contains("so-gate")
    && reg.ResolveService("hub:so") == "so-offline" && reg.ResolveService("hub:library") is null);
Check("module registry start lai khong trung", reg.StartProfile("so").Count == 0);
Check("module registry stop tu don track", reg.Stop("so-gate") && disposed.Contains("so-gate")
    && reg.ResolveService("hub:so-gate") is null && !reg.Stop("so-gate"));
Check("module registry stopall nguoc thu tu", reg.StopAll() >= 2
    && disposed[^1] == "core-shell" && reg.Running.Count == 0);
Check("module summary harness", HubModules.Summary("quan").Contains("13 module")
    && HarnessGate.Run(true, true, true, true, Updater.CurrentVersion)
        .Any(i => i.Name.Contains("Module/profile") && i.State == "ĐẠT"));


// Workflow ben (chung cat Sim 23/12/2026): run ID/checkpoint/chong trung/
// human block/trace/canh bao im lang + sanh luu ben qua khoi dong lai
var runFile = Path.Combine(tmp, "workflow-ben.json");
var runStore = new DurableRunStore(runFile);
var t0 = new DateTime(2026, 12, 23, 10, 0, 0);
var (run1, created1, _) = runStore.Create("CAI-SO-THAT-2312", "Cài Sổ thật", "Local", "Quan", t0);
var (runDup, createdDup, _) = runStore.Create("CAI-SO-THAT-2312", "Cài Sổ thật (gửi lại)", "Local", "Quan", t0.AddMinutes(2));
Check("run id on dinh + chong trung gui lai",
    created1 && !createdDup && run1!.RunId == runDup!.RunId
    && run1.RunId == DurableRunStore.RunIdFor("CAI-SO-THAT-2312")
    && runStore.Load().Count == 1 && run1.State == "cho-claim");
Check("run claim sai tram bi chan",
    runStore.Claim(run1.RunId, "Ember", t0).Error is not null);
var (claimed, claimErr) = runStore.Claim(run1.RunId, "Local", t0.AddMinutes(1));
var (claimedAgain, claimAgainErr) = runStore.Claim(run1.RunId, "Local", t0.AddMinutes(2));
Check("run claim + claim lai idempotent",
    claimErr is null && claimed!.State == "dang-chay"
    && claimAgainErr is null && claimedAgain!.State == "dang-chay");
var (cp1, cpAlready1, _) = runStore.Checkpoint(run1.RunId, "Local", "kiem-sha",
    "SHA khớp d709ac71", "đã kiểm SHA, chờ thay exe", t0.AddMinutes(3));
var (cp2, cpAlready2, _) = runStore.Checkpoint(run1.RunId, "Local", "kiem-sha",
    "kết quả khác", "", t0.AddMinutes(4));
Check("checkpoint ghi ket qua buoc + retry dung lai khong lam lai",
    !cpAlready1 && cpAlready2 && cp2!.Steps.Count == 1
    && cp2.Steps[0].Result == "SHA khớp d709ac71"
    && cp2.CheckpointStep == "kiem-sha" && cp2.Checkpoint.Contains("chờ thay exe"));
var (waiting, waitErr) = runStore.RequestApproval(run1.RunId, "Local",
    "Thay exe Hub?", "chạm hướng vận hành", t0.AddMinutes(5));
Check("human block dung cho duyet",
    waitErr is null && waiting!.State == "cho-duyet"
    && waiting.StateLabel.Contains("không tự chạy"));
Check("cho duyet khong canh bao im lang + khong tu chay sau 2 gio",
    runStore.SilenceAlerts(t0.AddHours(2)).Count == 0
    && new DurableRunStore(runFile).Load()[0].State == "cho-duyet");
Check("tram khong tu duyet luot cua minh",
    runStore.DecideApproval(run1.RunId, true, "", "Local", t0.AddHours(2)).Error is not null);
var (resumed, resumeErr) = runStore.DecideApproval(run1.RunId, true, "Cậu gật", "Quan", t0.AddHours(2));
Check("duyet xong chay tiep tu checkpoint",
    resumeErr is null && resumed!.State == "dang-chay"
    && resumed.CheckpointStep == "kiem-sha"
    && resumed.Trace.Any(x => x.Kind == "duyet" && x.Detail.Contains("kiem-sha")));
Check("quyet lai khi khong cho duyet bi chan",
    runStore.DecideApproval(run1.RunId, true, "", "Quan", t0.AddHours(2)).Error is not null);
var alerts15 = runStore.SilenceAlerts(t0.AddHours(2).AddMinutes(16));
var alerts45 = runStore.SilenceAlerts(t0.AddHours(2).AddMinutes(46));
Check("canh bao im lang 15/45 dung muc",
    alerts15.Count == 1 && alerts15[0].Level == 15
    && alerts45.Count == 1 && alerts45[0].Level == 45
    && alerts45[0].Station == "Local");
var (doneRun, doneErr) = runStore.Complete(run1.RunId, "Local", true,
    "metaFp fp-mau-2312", t0.AddHours(3));
var (doneAgain, doneAgainErr) = runStore.Complete(run1.RunId, "Local", true,
    "gửi lại biên nhận", t0.AddHours(3).AddMinutes(1));
Check("khep luot + bien nhan gui lai idempotent + trace du",
    doneErr is null && doneRun!.State == "xong" && doneAgainErr is null
    && doneAgain!.Receipt == "metaFp fp-mau-2312"
    && doneAgain.Trace.Select(x => x.Kind).ToArray()
        is var kinds && kinds.Contains("tao") && kinds.Contains("claim")
        && kinds.Contains("checkpoint") && kinds.Contains("xin-duyet")
        && kinds.Contains("xong"));
Check("luot ben doc lai tu file + summary",
    new DurableRunStore(runFile).Load()[0].State == "xong"
    && DurableRunStore.Summary(runStore.Load()).Contains("xong 1")
    && runStore.ActiveCount == 0);
var (runReject, _, _) = runStore.Create("PL07-2312", "Đối chiếu PL07", "Local", "Quan", t0);
runStore.Claim(runReject!.RunId, "Local", t0);
runStore.RequestApproval(runReject.RunId, "Local", "Sửa Sổ?", "", t0);
var (rejected, _) = runStore.DecideApproval(runReject.RunId, false, "chưa duyệt", "Quan", t0);
Check("tu choi cong duyet khep that bai kem ly do",
    rejected!.State == "that-bai" && rejected.Receipt.Contains("chưa duyệt"));

// Sanh luu ben: khoi dong lai Hub khong reset seq/mat lenh
var hallFile = Path.Combine(tmp, "sanh-tailnet.json");
var hallA = new TailscaleHallStore(hallFile);
hallA.Add("Quan", "Local", "lệnh CAI-SO-THAT", clientId: "lenh-1");
hallA.Add("Local", "Quan", "CLAIM", clientId: "claim-1");
var hallB = new TailscaleHallStore(hallFile);
var (afterRestart, addedAfter) = hallB.Add("Local", "Quan", "BIEN-NHAN", clientId: "bn-1");
var (_, dupAfterRestart) = hallB.Add("Quan", "Local", "lệnh CAI-SO-THAT", clientId: "lenh-1");
Check("sanh ben qua khoi dong lai seq khong reset",
    hallB.LatestSeq == 3 && afterRestart.Seq == 3 && addedAfter
    && !dupAfterRestart && hallB.Since(1, "Quan").Count == 2
    && hallB.Since(0, "Local").Count == 3);

// API /runs qua dinh tuyen that: Quan tao, Local claim/checkpoint/duyet
var apiRunStore = new DurableRunStore(Path.Combine(tmp, "workflow-api.json"));
var apiHall = new TailscaleHallStore();
(string Status, string ContentType, string Payload) RunApi(
    string method, string path, string token, string body) =>
    TailscaleHallServer.RouteRequest(apiHall, "khoa-chung", method, path,
        new Dictionary<string, string> { ["X-Hub-Token"] = token }, body,
        null, registry, runs: apiRunStore);
var apiCreate = RunApi("POST", "/runs", quanToken,
    "{\"idempotencyKey\":\"DOI-CHIEU-PL07-2312\",\"title\":\"Đối chiếu PL07\",\"station\":\"Local\"}");
var apiCreateDup = RunApi("POST", "/runs", quanToken,
    "{\"idempotencyKey\":\"DOI-CHIEU-PL07-2312\",\"title\":\"Đối chiếu PL07\",\"station\":\"Local\"}");
var apiRunId = apiRunStore.Load()[0].RunId;
Check("api runs tao + chong trung",
    apiCreate.Payload.Contains("\"created\":true")
    && apiCreateDup.Payload.Contains("\"created\":false")
    && apiRunStore.Load().Count == 1);
var apiClaimWrong = RunApi("POST", "/runs/claim", emberToken,
    "{\"runId\":\"" + apiRunId + "\"}");
var apiClaim = RunApi("POST", "/runs/claim", localToken,
    "{\"runId\":\"" + apiRunId + "\"}");
var apiCp = RunApi("POST", "/runs/checkpoint", localToken,
    "{\"runId\":\"" + apiRunId + "\",\"step\":\"doc-so\",\"result\":\"An Tây 1 ngày 1 đêm\",\"checkpoint\":\"đã đọc Sổ\"}");
var apiCpDup = RunApi("POST", "/runs/checkpoint", localToken,
    "{\"runId\":\"" + apiRunId + "\",\"step\":\"doc-so\",\"result\":\"khác\"}");
Check("api runs claim/checkpoint/retry",
    apiClaimWrong.Status.StartsWith("409") && apiClaim.Payload.Contains("dang-chay")
    && apiCp.Payload.Contains("\"alreadyDone\":false")
    && apiCpDup.Payload.Contains("\"alreadyDone\":true")
    && apiRunStore.Load()[0].Steps[0].Result == "An Tây 1 ngày 1 đêm");
var apiAsk = RunApi("POST", "/runs/approval", localToken,
    "{\"runId\":\"" + apiRunId + "\",\"title\":\"Chốt PL07?\"}");
var apiSelfDecide = RunApi("POST", "/runs/decide", localToken,
    "{\"runId\":\"" + apiRunId + "\",\"approved\":true}");
var apiDecide = RunApi("POST", "/runs/decide", quanToken,
    "{\"runId\":\"" + apiRunId + "\",\"approved\":true,\"note\":\"gật\"}");
var apiDone = RunApi("POST", "/runs/complete", localToken,
    "{\"runId\":\"" + apiRunId + "\",\"ok\":true,\"receipt\":\"khớp PL07\"}");
var apiList = RunApi("GET", "/runs", quanToken, "");
var apiHealth = TailscaleHallServer.RouteRequest(apiHall, "khoa-chung", "GET", "/health",
    new Dictionary<string, string>(), "", null, registry, runs: apiRunStore);
Check("api runs human block + quyet Quan + khep + health",
    apiAsk.Payload.Contains("cho-duyet") && apiSelfDecide.Status.StartsWith("403")
    && apiDecide.Payload.Contains("dang-chay") && apiDone.Payload.Contains("xong")
    && apiList.Payload.Contains("silenceAlerts") && apiList.Payload.Contains("trace")
    && apiHealth.Payload.Contains("\"activeRuns\":0")
    && apiHall.Since(0, "Quan").Any(m => m.Text.Contains("XIN-DUYET")));
Check("module workflow-ben trong catalog/profile",
    HubModules.Catalog.Any(m => m.Id == "workflow-ben" && m.ServiceKey == "hub:runs")
    && HubModules.ResolveProfile("ai-local").Any(m => m.Id == "workflow-ben")
    && HubModules.Validate().Count == 0);


// 1.1.34: radar + hop quyet dinh + API viec quyen muc + quota/chuyen viec
var quotaStore = new QuotaStore(Path.Combine(tmp, "quota-tram.json"));
Check("quota chua bao la chua do khong bia",
    quotaStore.For("Ember") is null && quotaStore.BestStation("Ember") is null);
var (qCap, _) = quotaStore.Report("Ember", 250, 250, "lượt/ngày", "00:00 24/12/2026", "Bee 429 biên nhận trạm", t0);
var (qOk, _) = quotaStore.Report("Beacon", 40, 250, "lượt/ngày", "00:00 24/12/2026", "trạm báo", t0);
Check("quota cham tran + tram con quota tot nhat",
    qCap!.AtCap && qCap.Percent == 100 && qCap.Label.Contains("CHẠM TRẦN")
    && !qOk!.AtCap && quotaStore.BestStation("Ember") == "Beacon"
    && quotaStore.Report("Milo", 1, 0, "", "", "").Error is not null
    && new QuotaStore(Path.Combine(tmp, "quota-tram.json")).Load().Count == 2);
Check("quyen API viec read/generate/staff",
    JobApiPolicy.LevelFor("Quan") == "staff"
    && JobApiPolicy.LevelFor("Ember") == "generate"
    && JobApiPolicy.Allows("Ember", JobApiPolicy.Read)
    && !JobApiPolicy.Allows("Ember", JobApiPolicy.Staff)
    && JobApiPolicy.SeatFor("Ember", "Beacon").Error is not null
    && JobApiPolicy.SeatFor("Ember", "").Seat == "Ember"
    && JobApiPolicy.SeatFor("Quan", "Beacon").Seat == "Beacon"
    && JobApiPolicy.SeatFor(null, "Beacon").Error is not null);
var radarApprovals = new ApprovalStore(Path.Combine(tmp, "duyet-radar.json"));
radarApprovals.Create("Ember", "Nạp Bee?", "chạm tiền", "tiền");
var radarRuns = new DurableRunStore(Path.Combine(tmp, "runs-radar.json"));
var (rr, _, _) = radarRuns.Create("RADAR-1", "Việc Ember", "Ember", "Quan", t0);
radarRuns.Claim(rr!.RunId, "Ember", t0);
var (rr2, _, _) = radarRuns.Create("RADAR-2", "Việc Beacon", "Beacon", "Quan", t0);
radarRuns.Claim(rr2!.RunId, "Beacon", t0);
radarRuns.RequestApproval(rr2.RunId, "Beacon", "Dịch bản nhà?", "chạm hướng", t0);
var decisions = RadarQuota.DecisionBox(radarApprovals.Load(), radarRuns.Load(),
    new List<SoProposalItem>());
var radarCards = RadarQuota.Radar(TaskBoard.BoardStations, new List<TaskItem>(),
    radarRuns.Load(), decisions, radarRuns.SilenceAlerts(t0.AddMinutes(20)),
    quotaStore.Load());
Check("hop quyet dinh gom duyet + human block cu truoc",
    decisions.Count == 2 && decisions.Any(d => d.Source == "duyet-quyen" && d.Page == "duyet-quyen")
    && decisions.Any(d => d.Source == "workflow-ben" && d.Station == "Beacon"));
Check("radar 4 trang thai dung so that",
    radarCards.First(c => c.Station == "Beacon").State == "cho-duyet"
    && radarCards.First(c => c.Station == "Ember").State == "cho-duyet"
    && radarCards.First(c => c.Station == "Milo").State == "xong"
    && RadarQuota.Summary(radarCards, decisions).Contains("hộp quyết định 2"));
var (movedRun, moveErr) = radarRuns.Transfer(rr.RunId, "Beacon",
    "Ember chạm trần, đã xong bước 1", "Quan", t0.AddMinutes(30));
Check("chuyen viec kem tom tat giu checkpoint",
    moveErr is null && movedRun!.Station == "Beacon" && movedRun.State == "cho-claim"
    && movedRun.Checkpoint.Contains("chạm trần")
    && movedRun.Trace.Any(x => x.Kind == "chuyen-viec"));
Check("khong chuyen luot cho duyet qua cong",
    radarRuns.Transfer(rr2.RunId, "Ember", "", "Quan", t0).Error is not null);
// API /jobs /radar /quota qua dinh tuyen that
var jobHall = new TailscaleHallStore();
(string Status, string ContentType, string Payload) JobApi(
    string method, string path, string token, string body) =>
    TailscaleHallServer.RouteRequest(jobHall, "khoa-chung", method, path,
        new Dictionary<string, string> { ["X-Hub-Token"] = token }, body,
        null, registry, tasks: new TaskStore(Path.Combine(tmp, "tasks-radar.json")),
        approvals: radarApprovals, runs: radarRuns, quota: quotaStore);
var jobGen = JobApi("POST", "/jobs", emberToken,
    "{\"requestId\":\"JOB-EMBER-1\",\"title\":\"Việc ghế Ember\"}");
var jobGenDup = JobApi("POST", "/jobs", emberToken,
    "{\"requestId\":\"JOB-EMBER-1\",\"title\":\"Việc ghế Ember\"}");
var jobCross = JobApi("POST", "/jobs", emberToken,
    "{\"requestId\":\"JOB-X\",\"title\":\"Giao chéo\",\"seat\":\"Beacon\"}");
var jobStaff = JobApi("POST", "/jobs", quanToken,
    "{\"requestId\":\"JOB-QUAN-1\",\"title\":\"Việc Quan giao Milo\",\"seat\":\"Milo\"}");
Check("api jobs generate chinh ghe + chong trung + staff giao moi ghe",
    jobGen.Payload.Contains("\"created\":true") && jobGen.Payload.Contains("\"level\":\"generate\"")
    && jobGenDup.Payload.Contains("\"created\":false")
    && jobCross.Status.StartsWith("403")
    && jobStaff.Payload.Contains("\"seat\":\"Milo\"")
    && jobStaff.Payload.Contains("\"level\":\"staff\""));
var radarApi = JobApi("GET", "/radar", quanToken, "");
var quotaApi = JobApi("GET", "/quota", quanToken, "");
var quotaReport = JobApi("POST", "/quota/report", localToken,
    "{\"used\":250,\"limit\":250,\"unit\":\"lượt/ngày\",\"resetAt\":\"00:00\",\"source\":\"Bee 429\"}");
Check("api radar + quota + bao cham tran vao sanh",
    radarApi.Payload.Contains("decisions") && radarApi.Payload.Contains("cho-duyet")
    && quotaApi.Payload.Contains("CHẠM TRẦN") || quotaApi.Payload.Contains("atCap")
    );
Check("api quota report tram tu bao + tin cham tran",
    quotaReport.Payload.Contains("\"atCap\":true")
    && jobHall.Since(0, "Quan").Any(m => m.Text.Contains("QUOTA-CHAM-TRAN Local")));
var transferApi = JobApi("POST", "/jobs/transfer", quanToken,
    "{\"runId\":\"" + radarRuns.Load().First(r => r.IdempotencyKey == "JOB-EMBER-1").RunId
    + "\",\"summary\":\"Ember chạm trần, bàn giao sạch\"}");
Check("api chuyen viec staff sang tram con quota",
    transferApi.Payload.Contains("\"seat\":\"Beacon\"")
    || transferApi.Payload.Contains("\"seat\":\"Local\"")
    || transferApi.Status.StartsWith("409"));
Check("module radar-quota trong catalog/profile quan",
    HubModules.Catalog.Any(m => m.Id == "radar-quota" && m.ServiceKey == "hub:radar")
    && HubModules.ResolveProfile("quan").Any(m => m.Id == "radar-quota")
    && HubModules.Validate().Count == 0);

// 1.1.46: giao diện muse2api 4 nhóm phủ đúng 15 trang, kiểm soát
// Tailnet/ShardBrowser/Hermes/n8n/duyệt quyền/Radar gom Cài đặt,
// menu chính Tổng quan/Chat trạm/Thư viện/Tài khoản trạm.
Check("menu muse2api 4 nhom phu dung 17 trang khong trung",
    HubNav.Groups.Length == 4 && HubNav.Validate().Count == 0
    && HubNav.Groups.SelectMany(g => g.PageIds).Count() == 17
    && HubNav.GroupIdOf("bao-cao-ngay") == "khong-gian"
    && HubNav.GroupIdOf("tram") == "quan-ly");
Check("menu muse2api tong quan chat thu vien tai khoan tram",
    HubNav.Groups[0].PageIds[0] == "tong-quan"
    && HubNav.GroupIdOf("sanh-chat") == "khong-gian"
    && HubNav.GroupIdOf("thu-vien") == "khong-gian"
    && HubNav.GroupIdOf("tai-khoan") == "quan-ly"
    && HubNav.GroupOf("so-da-loc") == "Sổ"
    && HubNav.Groups[^1].PageIds[^1] == "cai-dat");
Check("menu muse2api kiem soat gom cai dat",
    HubNav.Groups.Select(g => g.Title).SequenceEqual(
        new[] { "Không gian làm việc", "Sổ", "Quản lý", "Cài đặt" })
    && HubNav.GroupIdOf("duyet-quyen") == "cai-dat"
    && HubNav.GroupIdOf("radar-quyet-dinh") == "cai-dat"
    && HubNav.GroupIdOf("mang-tram") == "cai-dat"
    && HubNav.GroupIdOf("ai-local") == "cai-dat"
    && HubNav.GroupIdOf("kho-khoa") == "cai-dat");
Check("menu muse2api chuyen trang thai thu gon nhom cu",
    HubNav.MigrateCollapsed(new[] { "noi-dung", "he-thong", "tram", "dieu-hanh", "so-duyet", "nhom-la" })
        .SetEquals(new[] { "khong-gian", "cai-dat", "so" }));

// 1.1.47 mục riêng Trạm · Token · Nhịp tim (Cậu phán A 08:54
// 25/12/2026): bảng hạn mức tuần kiểu muse2api, số thật chưa đo
// ghi chưa đo, lọc Tất cả/Sắp hết/Đã hết/Chưa rõ, nhịp tim/RAM.
var tramQuota = new StationQuota { Station = "Milo", WeeklyPercent = 53,
    WeeklyReset = "2026-12-26T13:35+07:00", ExtraPercent = 0,
    ExtraRemaining = "1 tỷ", MeasuredAt = "2026-12-25 08:00", RamKb = 350 * 1024 };
var tramRows = StationStatusBoard.Build(TaskBoard.BoardStations,
    RadarQuota.Radar(TaskBoard.BoardStations, Array.Empty<TaskItem>(),
        Array.Empty<DurableRun>(), Array.Empty<DecisionItem>(),
        Array.Empty<SilenceAlert>(), new[] { tramQuota }),
    new[] { tramQuota },
    new[] { ("Milo", "@milo", true, (DateTime?)new DateTime(2026,12,25,8,50,0)) },
    st => st != "TTS", new DateTime(2026,12,25,8,51,0));
Check("bang tram du tram khong trung",
    tramRows.Count == TaskBoard.BoardStations.Length
    && StationStatusBoard.Validate(tramRows, TaskBoard.BoardStations).Count == 0);
Check("bang tram token tuan con lai reset bo sung ram",
    tramRows.First(r => r.Station == "Milo") is { WeeklyRemainingPercent: 47 } miloRow
    && miloRow.WeeklyLabel.Contains("47%")
    && miloRow.ResetLabel.Contains("26 tháng 12")
    && miloRow.ExtraLabel.Contains("1 tỷ")
    && miloRow.RamLabel.Contains("350 MB")
    && miloRow.HeartbeatLabel.Contains("chạm kênh"));
Check("bang tram chua bao ghi chua do khong bia so",
    tramRows.First(r => r.Station == "Beacon") is { WeeklyRemainingPercent: -1 } beaconRow
    && beaconRow.WeeklyLabel == "Miễn phí tuần: chưa đo"
    && beaconRow.RamLabel.Contains("chưa đo")
    && beaconRow.FilterKey == "chua-ro");
Check("bang tram loc sap het da het chua ro tat ca",
    StationStatusBoard.Filter(tramRows, "chua-ro", null).Count == tramRows.Count - 1
    && StationStatusBoard.Filter(tramRows, "tat-ca", "milo").Count == 1
    && StationStatusBoard.Summary(tramRows).Contains("Chưa rõ"));
Check("bang tram bat tat dung bang tai khoan",
    tramRows.First(r => r.Station == "TTS").Enabled == false
    && tramRows.First(r => r.Station == "Milo").EnabledLabel.Contains("Bật"));

// 1.1.44 Desk trạm (chưng cất Muse Desk/Hoạt Asahi, Cậu phán A
// 08:20 25/12/2026): bảng hồ sơ bấm mở khung chat trong Hub,
// điện thoại qua Hub không nhận mật khẩu/cookie, giữ cầu.
var deskCards = StationDesk.Build(Stations.All.Select(s => StationRow.From(s.Name)));
Check("desk bang ho so du tram khong trung",
    deskCards.Count == Stations.All.Length && StationDesk.Validate(deskCards).Count == 0
    && deskCards.All(c => c.Profile.StartsWith("MuseHub-")));
Check("desk bam tram mo khung chat trong Hub",
    StationDesk.OpenTarget("beacon") == "Beacon" && StationDesk.OpenTarget("tram-la") == ""
    && StationDesk.ChatRouteFor("Beacon") == "Cầu Muse Network qua Quan"
    && StationDesk.ChatRouteFor("Local") == "Sảnh Hub/bộ canh tại máy");
var deskPhone = StationDesk.PhoneCards();
var deskSummary = StationDesk.PhoneSummary(deskPhone);
Check("desk dien thoai khong mat khau cookie",
    deskPhone.All(c => c.Mail.Length == 0 && c.Session == "giữ tại lõi Windows")
    && deskSummary.Contains("không nhận mật khẩu/cookie")
    && !deskSummary.Contains("@outlook") && !deskSummary.Contains("@gmail"));

// 1.1.45 cửa sổ chat riêng từng trạm realtime (ý muse2api, Cậu
// phán A 08:48 25/12/2026): đủ cửa sổ, badge chưa đọc, sự kiện
// đúng trạm, điện thoại không mật khẩu/cookie, không pool cookie.
var chatWins = StationChatWindows.Build(
    new Dictionary<string, int> { ["Beacon"] = 2 },
    new Dictionary<string, long> { ["Beacon"] = 99 });
Check("chat cua so rieng du tram badge",
    chatWins.Count == ChatStationRoute.Stations.Length
    && StationChatWindows.Validate(chatWins).Count == 0
    && chatWins.First(w => w.Station == "Beacon").Label == "Beacon (2)"
    && chatWins.First(w => w.Station == "Milo").Label == "Milo");
Check("chat badge chi tin den cua so chua mo",
    StationChatWindows.NextUnread(0, isActive: false, isIncoming: true) == 1
    && StationChatWindows.NextUnread(3, isActive: true, isIncoming: true) == 3
    && StationChatWindows.NextUnread(3, isActive: false, isIncoming: false) == 3);
var chatEv = new HubEvent { Seq = 99, Type = "station.done",
    Station = "Beacon", Title = "xong" };
Check("chat realtime su kien dung tram khong pool cookie",
    StationChatWindows.IsEventFor("Beacon", chatEv)
    && !StationChatWindows.IsEventFor("Milo", chatEv)
    && StationChatWindows.RealtimeNote.Contains("long-poll")
    && StationChatWindows.RealtimeNote.Contains("không pool cookie")
    && StationChatWindows.PhoneWindows().All(w => w.Route.Length > 0));

// 1.1.36: nút sổ/thu gọn nhóm menu, nhớ bền, id lạ không chế nhóm
var collapsed1 = HubNav.ToggleCollapsed(null, "cai-dat");
Check("menu thu gon nhom cai dat",
    collapsed1.SetEquals(new[] { "cai-dat" })
    && HubNav.HeaderLabel(HubNav.Groups[3], true) == "▸  CÀI ĐẶT"
    && HubNav.HeaderLabel(HubNav.Groups[3], false) == "▾  CÀI ĐẶT");
Check("menu bam lai so nhom + id la giu nguyen",
    HubNav.ToggleCollapsed(collapsed1, "cai-dat").Count == 0
    && HubNav.ToggleCollapsed(collapsed1, "nhom-la").SetEquals(collapsed1)
    && HubNav.GroupIdOf("ai-local") == "cai-dat"
    && HubNav.GroupIdOf("trang-la") == "");
var navSettingsFile = Path.Combine(Path.GetTempPath(), "hub-nav-" + Guid.NewGuid().ToString("N"), "settings.json");
new HubSettings { CollapsedNavGroups = new() { "khong-gian", "cai-dat" } }.Save(navSettingsFile);
Check("menu thu gon nho ben settings",
    HubSettings.Load(navSettingsFile).CollapsedNavGroups
        .OrderBy(x => x).SequenceEqual(new[] { "cai-dat", "khong-gian" }));


// 1.1.37 gom loi y Rustrak: fingerprint gom trung khac so, loc bi mat,
// dong loi roi gap lai = tai phat, suc khoe theo version.
var errStore = new ErrorStore(Path.Combine(tmp, "loi-hub.json"));
var (eg1, eNew1, _) = errStore.Report("Hub", "Khong nap duoc So 123",
    "token=abcsecret123 tai C:\\Users\\pc\\so.json ma 1234567890", version: "1.1.36", station: "Quan");
var (eg2, eNew2, _) = errStore.Report("Hub", "Khong nap duoc So 456",
    "token=xyzsecret456 tai C:\\Users\\pc\\so.json ma 9876543210", version: "1.1.37", station: "Milo");
Check("gom loi fingerprint trung + loc bi mat", eNew1 && !eNew2
    && eg1.Fingerprint == eg2.Fingerprint && eg2.Count == 2
    && !eg2.Sample.Contains("xyzsecret") && !eg2.Sample.Contains("9876543210")
    && File.Exists(Path.Combine(tmp, "loi-tho.jsonl")));
Check("dong loi roi tai phat", errStore.Resolve(eg1.Fingerprint)
    && errStore.Report("Hub", "Khong nap duoc So 789", "lai loi",
        version: "1.1.37", station: "Quan").IsRegression
    && errStore.ReleaseHealth().Count == 2
    && errStore.Summary().Contains("tái phát"));

// 1.1.38 chung cat 1DevTool: the viec con, quota chi tiet, danh sach "/",
// the lenh luu san — chi gan them, khong doi cau truc Hub.
var pills138 = SubAgentPills.Build(
    new[]
    {
        new TaskItem { Station = "Beacon", Title = "Dich lo 1", State = "đang làm", Deadline = "07:00" },
        new TaskItem { Station = "Ember", Title = "Viec xong", State = "đạt" },
        new TaskItem { Station = "Milo", Title = "Ky QA", State = "không đạt" },
    },
    new[]
    {
        new DurableRun { Station = "Rocky", Title = "Build Hub", State = "cho-duyet", RunId = "run-1" },
        new DurableRun { Station = "TTS", Title = "Lượt xong", State = "xong", RunId = "run-2" },
    });
Check("the viec con gan tram cha + trang thai",
    pills138.Count == 3
    && pills138.Any(x => x.Parent == "Beacon" && x.StateLabel.Contains("đang chạy"))
    && pills138.Any(x => x.Parent == "Milo" && x.StateLabel.Contains("kẹt"))
    && pills138.Any(x => x.Parent == "Rocky" && x.StateLabel.Contains("chờ Cậu phán"))
    && pills138.All(x => x.PillLabel.Contains(x.Parent)));
var quota138 = new StationQuota { Station = "Beacon", Used = 200, Limit = 250,
    Unit = "lượt", ResetAt = "00:00", UpdatedAt = "2026-12-24 06:00:00", Source = "trạm báo" };
Check("quota chi tiet con lai + nguon + gio do",
    quota138.Remaining == 50 && quota138.DetailLabel.Contains("còn 50")
    && quota138.DetailLabel.Contains("nguồn trạm báo")
    && quota138.DetailLabel.Contains("đo 2026-12-24"));
Check("quota chua do ghi chua do khong bia",
    new StationQuota { Station = "Ember" }.DetailLabel.Contains("chưa đo"));
Check("danh sach slash theo tram + loc khong dau",
    SlashCatalog.For("Milo", "ky").Any(i => i.Name == "ky-qa")
    && SlashCatalog.For("Beacon", "").Any(i => i.Name == "dich-lo")
    && !SlashCatalog.For("Beacon", "").Any(i => i.Name == "ky-qa")
    && SlashCatalog.For("TramLa", "").Any(i => i.Name == "harness"));
Check("slash chi mo khi go dau / dau tu",
    SlashCatalog.QueryOf("/ky") == "ky"
    && SlashCatalog.QueryOf("chao /bien") == "bien"
    && SlashCatalog.QueryOf("duong/dan") is null
    && SlashCatalog.QueryOf("/ky qa") is null
    && SlashCatalog.Apply("/ky", SlashCatalog.For("Milo", "ky")[0]).Contains("ký QA"));
var (cards138, cardErr138) = StartupCards.Upsert(
    Array.Empty<StartupCard>(), "Diem danh sang", "Beacon", "điểm danh kèm RAM");
var (cards138b, _) = StartupCards.Upsert(cards138!, "diem danh sang", "Ember", "điểm danh Ember");
var (cards138c, removed138) = StartupCards.Remove(cards138b!, "Diem danh sang");
Check("the lenh them sua xoa + chan the gia",
    cardErr138 is null && cards138!.Count == 1 && cards138b!.Count == 1
    && cards138b[0].Station == "Ember" && removed138 && cards138c.Count == 0
    && StartupCards.Upsert(Array.Empty<StartupCard>(), "", "Beacon", "x").Error is not null
    && StartupCards.Upsert(Array.Empty<StartupCard>(), "Ten", "TramLa", "x").Error is not null);
var cardSettingsFile = Path.Combine(tmp, "settings-the-lenh.json");
new HubSettings { StartupCards = new() { new StartupCard { Name = "Diem danh sang", Station = "Beacon", Text = "điểm danh kèm RAM" } } }.Save(cardSettingsFile);
Check("the lenh luu ben settings",
    HubSettings.Load(cardSettingsFile).StartupCards.Count == 1
    && HubSettings.Load(cardSettingsFile).StartupCards[0].Label.Contains("Beacon"));

Check("scrub loc secret JSON co dau nhay",
    !ErrorStore.Scrub("{\"token\": \"abc123xyz\"}").Contains("abc123xyz")
    && !ErrorStore.Scrub("{'password': 'matkhau123'}").Contains("matkhau123")
    && !ErrorStore.Scrub("api_key=xyzsecret").Contains("xyzsecret"));
var errApiStore = new ErrorStore(Path.Combine(tmp, "loi-api.json"));
var errSpoof = TailscaleHallServer.RouteRequest(new TailscaleHallStore(), "khoa-chung",
    "POST", "/errors/report",
    new Dictionary<string, string> { ["X-Hub-Token"] = emberToken },
    "{\"source\":\"Milo\",\"title\":\"Loi gia mao\",\"detail\":\"{\\\"token\\\": \\\"abc123xyz\\\"}\"}",
    null, registry, errors: errApiStore);
Check("api errors ep source danh tinh + loc secret JSON",
    errSpoof.Status.StartsWith("200")
    && errApiStore.Load().Count == 1
    && errApiStore.Load()[0].Source == "Ember"
    && !errApiStore.Load()[0].Sample.Contains("abc123xyz")
    && !File.ReadAllText(Path.Combine(tmp, "loi-tho.jsonl")).Contains("abc123xyz"));

// 1.1.39 quota 2 be tu phieu script 12h + tuong thich nguoc so cu
var q139 = new QuotaStore(Path.Combine(tmp, "quota-139.json"));
var (qq, qerr) = q139.Report("Beacon", 40, 100, "%", "2026-12-28",
    "script-12h {\"tram\":\"Beacon\",\"do_luc\":\"2026-12-24T07:00:00+07:00\",\"tuan\":{\"da_dung_phan_tram\":40,\"reset\":\"2026-12-28T08:10:00+07:00\"},\"bo_sung\":{\"da_dung_phan_tram\":27,\"con_lai\":\"1,4B\"}}");
Check("quota 2 be parse phieu 12h", qerr is null && qq!.WeeklyPercent == 40
    && qq.ExtraPercent == 27 && qq.ExtraRemaining == "1,4B"
    && qq.DetailLabel.Contains("Tuần: đã dùng 40%")
    && qq.DetailLabel.Contains("Bổ sung: đã dùng 27%")
    && qq.DetailLabel.Contains("đo 2026-12-24T07:00"));
var (qold, _) = q139.Report("Ember", 200, 250, "lượt", "", "tram bao");
Check("quota so cu tuong thich nguoc", qold!.DetailLabel.Contains("còn 50 lượt")
    && !qold.HasTwoPools);
Check("quota chua do ghi chua do", new StationQuota { Station = "Milo" }
    .DetailLabel.Contains("chưa đo"));
Check("sidebar settings mac dinh so ra", !new HubSettings().SidebarCollapsed);

// 1.1.40 quota 2 be dang anh Cau gui: thanh tien trinh + nhan/reset/
// con lai/gio do; chua bao thanh 0 chu chua do, khong bia so.
var (qImg, _) = q139.Report("Rocky", 31, 100, "%", "2026-12-30",
    "script-12h {\"tram\":\"Rocky\",\"do_luc\":\"2026-12-24T13:15:00+07:00\",\"tuan\":{\"da_dung_phan_tram\":31,\"reset\":\"2026-12-30T00:00:00+07:00\"},\"bo_sung\":{\"da_dung_phan_tram\":10,\"con_lai\":\"4,4 tỷ token\"}}");
Check("quota dang anh thanh + nhan 2 be", qImg!.WeeklyBarPercent == 31
    && qImg.ExtraBarPercent == 10
    && qImg.WeeklyPoolLabel == "Gói miễn phí — Đã dùng 31%"
    && qImg.WeeklyPoolDetail == "Giới hạn hàng tuần sẽ đặt lại vào 30 tháng 12"
    && qImg.ExtraPoolLabel == "Token bổ sung — Đã dùng 10% (còn 4,4 tỷ token)"
    && qImg.ExtraPoolDetail == "Không bao giờ hết hạn"
    && qImg.MeasuredLabel.Contains("2026-12-24T13:15"));
var qNone = new StationQuota { Station = "TTS" };
Check("quota dang anh chua do thanh 0", qNone.WeeklyBarPercent == 0
    && qNone.ExtraBarPercent == 0
    && qNone.WeeklyPoolLabel.Contains("chưa đo")
    && qNone.ExtraPoolLabel.Contains("chưa đo")
    && qNone.MeasuredLabel.Contains("chưa ghi giờ đo"));
Check("quota so cu hien thanh tuan", qold!.WeeklyBarPercent == 80
    && qold.WeeklyPoolLabel.Contains("còn 50")
    && qold.ExtraPoolLabel.Contains("chưa đo"));
var radarImg = RadarQuota.Radar(new[] { "Rocky", "TTS" }, new List<TaskItem>(),
    new List<DurableRun>(), new List<DecisionItem>(), new List<SilenceAlert>(),
    q139.Load());
Check("the radar mang thanh quota 2 be", radarImg[0].WeeklyBarPercent == 31
    && radarImg[0].ExtraBarPercent == 10
    && radarImg[0].WeeklyPoolLabel.Contains("31%")
    && radarImg[1].WeeklyBarPercent == 0
    && radarImg[1].ExtraPoolLabel.Contains("chưa đo"));

// 1.1.40 duyet lenh AI: de xuat -> cho duyet -> chi lenh da duyet moi
// nhan chay duoc, tu choi bat buoc ly do, tram khac khong chay thay.
var cmdStore = new CommandGateStore(Path.Combine(tmp, "duyet-lenh-ai.json"));
var (cmd1, cmdErr1) = cmdStore.Propose("Local", "Khoi dong lai gateway", "restart gateway", "sau khi go Bee");
Check("lenh AI de xuat cho duyet", cmd1 is not null && cmdErr1 is null && cmd1.State == "pending" && cmdStore.PendingCount == 1);
Check("lenh chua duyet cam chay", cmdStore.ClaimExecute(cmd1!.Id, "Local").Item is null);
Check("tu choi lenh thieu ly do bi chan", cmdStore.Decide(cmd1.Id, false, "", "Cậu").Item is null && cmdStore.PendingCount == 1);
var (cmdApproved, _) = cmdStore.Decide(cmd1.Id, true, "", "Cậu");
Check("duyet lenh AI", cmdApproved is not null && cmdApproved.State == "approved");
Check("tram khac khong chay thay lenh", cmdStore.ClaimExecute(cmd1.Id, "Beacon").Item is null);
Check("tram chu nhan chay lenh da duyet", cmdStore.ClaimExecute(cmd1.Id, "Local").Item?.State == "executing");
Check("nhan chay lenh hai lan bi chan", cmdStore.ClaimExecute(cmd1.Id, "Local").Item is null);
Check("bien nhan lenh chay xong", cmdStore.Receipt(cmd1.Id, "Local", true, "gateway len 8642").Item?.State == "executed");
var (cmd2, _) = cmdStore.Propose("Beacon", "Xoa cache", "rm cache", "");
var (cmdRejected, _) = cmdStore.Decide(cmd2!.Id, false, "chua can thiet", "Cậu");
Check("tu choi lenh ghi ly do", cmdRejected is not null && cmdRejected.State == "rejected" && cmdRejected.Note == "chua can thiet");
Check("lenh bi tu choi cam chay", cmdStore.ClaimExecute(cmd2.Id, "Beacon").Item is null);
var (cmd3, _) = cmdStore.Propose("Ember", "Tai nguon", "download src", "");
var cmdBox = RadarQuota.DecisionBox(new List<ApprovalItem>(), new List<DurableRun>(),
    new List<SoProposalItem>(), cmdStore.Load());
Check("hop quyet dinh co the lenh cho duyet", cmdBox.Count == 1 && cmdBox[0].Source == "duyet-lenh" && cmdBox[0].Id == cmd3!.Id);
Check("lenh thieu command bi chan", cmdStore.Propose("Local", "x", "", "").Item is null);
// 1.1.40 cầu Muse Network qua Quan: hàng đợi bền seq, chỉ Quan chạm,
// biên nhận đúng trạm ghi ngược sảnh, chống trùng, CDP chỉ dự phòng.
var bridgeFile = Path.Combine(tmp, "cau-muse-network.json");
var bridgeStore = new MuseNetworkBridgeStore(bridgeFile);
var (bc1, bcAdded, bcErr) = bridgeStore.Enqueue("cmd-beacon-1", 42, "Beacon", "điểm danh");
Check("cau xep lenh tram da noi", bc1 is not null && bcAdded && bcErr is null
    && bc1.State == "pending" && bc1.Seq == 42 && bridgeStore.PendingCount == 1);
Check("cau chong trung id", !bridgeStore.Enqueue("cmd-beacon-1", 42, "Beacon", "điểm danh").Added
    && bridgeStore.PendingCount == 1);
Check("cau chan Quan Local chua noi", bridgeStore.Enqueue("x1", 1, "Quan", "a").Item is null
    && bridgeStore.Enqueue("x2", 1, "Local", "a").Item is null
    && MuseNetworkBridgeStore.IsBridgeStation("TTS")
    && MuseNetworkBridgeStore.IsBridgeStation("Rocky"));
Check("cau ben sau mo lai store", new MuseNetworkBridgeStore(bridgeFile).PendingCount == 1);
var cauHall = new TailscaleHallStore();
var bridgeRegistry = StationTailnetRegistry.LoadOrCreate(
    Path.Combine(tmp, "bridge-reg"), new[] { "Quan", "Beacon", "Ember" });
var bQuan = bridgeRegistry.ForStation("Quan")!.Token;
var bBeacon = bridgeRegistry.ForStation("Beacon")!.Token;
Dictionary<string,string> BH(string t) => new() { ["X-Hub-Token"] = t };
var bridgePendingBad = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/bridge/pending", BH(bBeacon), "", stations: bridgeRegistry, bridge: bridgeStore);
Check("cau tram khac doc hang cho 403", bridgePendingBad.Status.StartsWith("403"));
var bridgePending = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/bridge/pending", BH(bQuan), "", stations: bridgeRegistry, bridge: bridgeStore);
Check("cau quan doc hang cho kem seq", bridgePending.Status.StartsWith("200")
    && bridgePending.Payload.Contains("cmd-beacon-1") && bridgePending.Payload.Contains("\"seq\":42"));
TailMessage? bridgeSentMsg = null;
var bridgeSent = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/bridge/sent", BH(bQuan), "{\"id\":\"cmd-beacon-1\"}",
    m => bridgeSentMsg = m, stations: bridgeRegistry, bridge: bridgeStore);
Check("cau quan ghi da gui muse-network", bridgeSent.Status.StartsWith("200")
    && bridgeStore.PendingCount == 0
    && bridgeSentMsg is { Sender: "Quan", Target: "Beacon", Source: "muse-network" }
    && ChatStationRoute.IsForStation("Beacon", bridgeSentMsg.Sender, bridgeSentMsg.Target));
Check("cau bien nhan tram khac bi chan",
    bridgeStore.MarkReceipt("cmd-beacon-1", "Ember", "gia danh").Item is null);
TailMessage? bridgeReceiptMsg = null;
var bridgeReceipt = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/bridge/receipt", BH(bQuan),
    "{\"id\":\"cmd-beacon-1\",\"station\":\"Beacon\",\"text\":\"Beacon bien nhan, RAM 300MB\"}",
    m => bridgeReceiptMsg = m, stations: bridgeRegistry, bridge: bridgeStore);
Check("cau bien nhan ghi nguoc khung tram", bridgeReceipt.Status.StartsWith("200")
    && bridgeReceipt.Payload.Contains("\"added\":true")
    && bridgeReceiptMsg is { Sender: "Beacon", Target: "Quan", Source: "muse-network" }
    && ChatStationRoute.IsForStation("Beacon", bridgeReceiptMsg.Sender, bridgeReceiptMsg.Target)
    && bridgeStore.Load()[0].State == "receipt");
var bridgeReceiptAgain = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/bridge/receipt", BH(bQuan),
    "{\"id\":\"cmd-beacon-1\",\"station\":\"Beacon\",\"text\":\"ghi de\"}",
    stations: bridgeRegistry, bridge: bridgeStore);
Check("cau bien nhan lai khong ghi de", bridgeReceiptAgain.Payload.Contains("\"added\":false")
    && bridgeStore.Load()[0].Receipt.Contains("RAM 300MB"));
var bridgeHealth = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/health", BH(bQuan), "", stations: bridgeRegistry, bridge: bridgeStore);
Check("cau health pendingBridge", bridgeHealth.Payload.Contains("\"pendingBridge\":0"));

// 1.1.41 su kien day: hang ben seq/cursor, chong trung clientId,
// long-poll thuc ngay, API khoa rieng dung nguon, health/Radar.
var eventFile = Path.Combine(tmp, "su-kien-hub.json");
var eventStore = new EventStore(eventFile);
var (ev1, evAdded, _) = eventStore.Emit("ev-beacon-done-1", "station.done",
    "Beacon", "Beacon", "Xong lo 1", "RAM 300MB", "lo-1");
Check("su kien phat seq 1", ev1 is not null && evAdded && ev1.Seq == 1
    && eventStore.LatestSeq == 1 && eventStore.PendingCount == 1);
Check("su kien chong trung clientId",
    !eventStore.Emit("ev-beacon-done-1", "station.done", "Beacon", "Beacon", "trung", "", "").Added
    && eventStore.PendingCount == 1);
Check("su kien loai la bi chan",
    eventStore.Emit("ev-x", "station.hack", "Beacon", "Beacon", "x", "", "").Item is null);
Check("su kien ben sau mo lai store",
    new EventStore(eventFile).Since(0).Count == 1
    && new EventStore(eventFile).Latest?.Label.Contains("station.done") == true);
var waitTask = Task.Run(() => eventStore.WaitSince(1, 5));
Thread.Sleep(150);
eventStore.Emit("ev-local-alert-1", "local.alert", "Local", "Local",
    "Bee da cat", "gateway tat", "");
Check("su kien long-poll thuc ngay", waitTask.Wait(TimeSpan.FromSeconds(3))
    && waitTask.Result.Count == 1 && waitTask.Result[0].Type == "local.alert");
Check("su kien cursor loc tram",
    eventStore.Since(0, "Beacon").Count == 1
    && eventStore.Since(0, "Local").Count == 1
    && eventStore.Since(2).Count == 0);
var eventRegistry = StationTailnetRegistry.LoadOrCreate(
    Path.Combine(tmp, "event-reg"), new[] { "Quan", "Beacon", "Ember", "Local" });
var eQuan = eventRegistry.ForStation("Quan")!.Token;
var eBeacon = eventRegistry.ForStation("Beacon")!.Token;
var eLocal = eventRegistry.ForStation("Local")!.Token;
var evPost = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/events", BH(eBeacon),
    "{\"clientId\":\"ev-beacon-wait-1\",\"type\":\"station.waiting\",\"station\":\"Beacon\",\"title\":\"Cho muc ke\"}",
    stations: eventRegistry, events: eventStore);
Check("su kien API tram phat cua minh", evPost.Status.StartsWith("200")
    && evPost.Payload.Contains("\"added\":true"));
var evForge = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/events", BH(eBeacon),
    "{\"clientId\":\"ev-forge\",\"type\":\"station.done\",\"station\":\"Ember\",\"title\":\"gia danh\"}",
    stations: eventRegistry, events: eventStore);
Check("su kien API mao danh 403", evForge.Status.StartsWith("403"));
var evCmdForge = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/events", BH(eBeacon),
    "{\"clientId\":\"ev-cmd-forge\",\"type\":\"command.decided\",\"station\":\"Beacon\",\"title\":\"tu duyet\"}",
    stations: eventRegistry, events: eventStore);
Check("su kien command tram tu khai 403", evCmdForge.Status.StartsWith("403"));
var evLocal = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "POST", "/events", BH(eLocal),
    "{\"clientId\":\"ev-local-2\",\"type\":\"local.alert\",\"station\":\"Local\",\"title\":\"Ollama san sang\"}",
    stations: eventRegistry, events: eventStore);
Check("su kien local.alert khoa Local", evLocal.Status.StartsWith("200"));
var evGetBeacon = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/events?since=0&wait=0", BH(eBeacon), "",
    stations: eventRegistry, events: eventStore);
Check("su kien GET tram chi thay cua minh", evGetBeacon.Status.StartsWith("200")
    && evGetBeacon.Payload.Contains("station.waiting")
    && !evGetBeacon.Payload.Contains("local.alert"));
var evGetQuan = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/events?since=0&wait=0", BH(eQuan), "",
    stations: eventRegistry, events: eventStore);
Check("su kien GET Quan thay tat ca kem cursor", evGetQuan.Status.StartsWith("200")
    && evGetQuan.Payload.Contains("local.alert")
    && evGetQuan.Payload.Contains("\"latestEventSeq\":"));
var evHealth = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/health", BH(eQuan), "", stations: eventRegistry, events: eventStore);
Check("su kien health pendingEvents latestEventSeq",
    evHealth.Payload.Contains("\"pendingEvents\":")
    && evHealth.Payload.Contains("\"latestEventSeq\":"));
var evRadar = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/radar", BH(eQuan), "", stations: eventRegistry, events: eventStore);
Check("su kien radar gan nhat", evRadar.Payload.Contains("\"latestEvent\"")
    && evRadar.Payload.Contains("\"recentEvents\""));
var evNoKey = TailscaleHallServer.RouteRequest(cauHall, "khoa-chung",
    "GET", "/events?since=0&wait=0", BH("sai-khoa"), "",
    stations: eventRegistry, events: eventStore);
Check("su kien sai khoa bi chan", !evNoKey.Status.StartsWith("200"));



// 1.1.48 updater streaming + cầu chì chống vòng lặp
{
    var payload = new byte[300_000];
    new Random(48).NextBytes(payload);
    var payloadSha = Updater.Sha256Hex(payload);
    var dir = Path.Combine(tmp, "updater-1148"); Directory.CreateDirectory(dir);
    var newExe = Path.Combine(dir, "MuseHub.exe.new");
    var seen = new List<UpdateProgress>();
    using var httpOk = new HttpClient(new BytesHandler(payload));
    var got = await UpdateDownload.DownloadAsync(httpOk, "https://x/MuseHub.exe",
        newExe, payloadSha, new Progress<UpdateProgress>(seen.Add));
    Check("updater tai streaming khop sha tien trinh",
        got == payload.Length && File.Exists(newExe) && !File.Exists(newExe + ".part")
        && Updater.VerifyFileSha256(newExe, payloadSha)
        && seen.Count > 1 && seen[^1].Percent == 100);
    var badExe = Path.Combine(dir, "bad.exe.new");
    var badThrew = false;
    try {
        using var httpBad = new HttpClient(new BytesHandler(payload));
        await UpdateDownload.DownloadAsync(httpBad, "https://x/MuseHub.exe",
            badExe, new string('0', 64));
    } catch (InvalidDataException) { badThrew = true; }
    Check("updater sha lech dung xoa part",
        badThrew && !File.Exists(badExe) && !File.Exists(badExe + ".part"));
    var cancelExe = Path.Combine(dir, "cancel.exe.new");
    var cancelled = false;
    try {
        using var httpSlow = new HttpClient(new SlowHandler(payload));
        using var cts = new CancellationTokenSource(50);
        await UpdateDownload.DownloadAsync(httpSlow, "https://x/MuseHub.exe",
            cancelExe, payloadSha, null, cts.Token);
    } catch (OperationCanceledException) { cancelled = true; }
    Check("updater huy duoc xoa part",
        cancelled && !File.Exists(cancelExe) && !File.Exists(cancelExe + ".part"));
    var oldCopy = Path.Combine(dir, "MuseHub.exe.old");
    await UpdateDownload.CopyAsync(newExe, oldCopy);
    Check("updater chep old streaming",
        Updater.VerifyFileSha256(oldCopy, payloadSha));
    var attemptStore = new UpdateAttemptStore(UpdateAttemptStore.FilePath(dir));
    var now = new DateTime(2026, 12, 25, 3, 0, 0, DateTimeKind.Utc);
    var gate1 = attemptStore.ShouldAutoAttempt("1.1.49", now);
    attemptStore.RecordAttempt("1.1.49", now);
    var gate2 = attemptStore.ShouldAutoAttempt("1.1.49", now.AddMinutes(15));
    attemptStore.RecordAttempt("1.1.49", now.AddMinutes(15));
    Check("cau chi dung tu tai sau 2 luot cung phien ban",
        gate1 && gate2 && !attemptStore.ShouldAutoAttempt("1.1.49", now.AddMinutes(30))
        && attemptStore.ShouldAutoAttempt("1.1.51", now.AddMinutes(30))
        && attemptStore.ShouldAutoAttempt("1.1.49", now.AddHours(7)));
    attemptStore.Clear();
    Check("cau chi xoa khi da moi nhat", attemptStore.Load() is null
        && attemptStore.ShouldAutoAttempt("1.1.49", now));
}


// 1.1.53 tab Bao cao hang ngay tai Quan: Tram Chinh gui, Quan trinh Cau,
// kho ben khong troi, chong trung, loc/tim, danh dau da trinh.
{
    var dir = Path.Combine(tmp, "bao-cao-ngay-1153"); Directory.CreateDirectory(dir);
    var drStore = new DailyReportStore(Path.Combine(dir, "bao-cao-ngay.json"));
    var (r1, dup1, err1) = drStore.Create("Chính", "2026-12-25", "20:00",
        "Báo cáo 20:00 ngày 25/12/2026", "Nội dung thật mốc 20:00.", "bc-2512-2000");
    Check("bao cao ngay Chinh gui luu ben hash",
        r1 is not null && !dup1 && err1 is null && r1.Sha256.Length == 64
        && r1.State == "cho-trinh" && drStore.PendingCount == 1
        && new DailyReportStore(Path.Combine(dir, "bao-cao-ngay.json")).Load().Count == 1);
    var (rDup, dup2, _) = drStore.Create("Chính", "2026-12-25", "20:00",
        "Báo cáo trùng", "Nội dung thật mốc 20:00.", "bc-2512-2000");
    Check("bao cao ngay trung requestId khong nhan ban",
        dup2 && rDup!.Id == r1!.Id && drStore.Load().Count == 1);
    var (rBad, _, errBad) = drStore.Create("Beacon", "2026-12-25", "12:00", "", "x", "");
    var (rBadDate, _, errDate) = drStore.Create("Chính", "25/12/2026", "12:00", "", "x", "");
    Check("bao cao ngay chan tram phu + ngay sai",
        rBad is null && errBad is not null && rBadDate is null && errDate is not null);
    drStore.Create("Chính", "2026-12-25", "07:30", "Báo cáo sáng", "Học nền sự kiện đẩy.", "bc-2512-0730");
    Check("bao cao ngay loc tim cho trinh len truoc",
        drStore.List(query: "sự kiện đẩy").Count == 1
        && drStore.List(date: "2026-12-25", state: "cho-trinh").Count == 2
        && drStore.List()[0].Slot == "20:00");
    var (presented, _) = drStore.MarkPresented(r1.Id, "Quan");
    var (presentedAgain, _) = drStore.MarkPresented(r1.Id, "Quan");
    Check("bao cao ngay Quan danh dau da trinh giu moc dau",
        presented!.State == "da-trinh" && presented.PresentedBy == "Quan"
        && presentedAgain!.PresentedAt == presented.PresentedAt
        && drStore.PendingCount == 1 && drStore.List()[0].State == "cho-trinh");

    // API that: chi khoa Chinh/Quan gui/doc, tram phu bi chan.
    var hall = new TailscaleHallStore();
    var drRegistry = StationTailnetRegistry.LoadOrCreate(dir,
        new[] { "Quan", "Chính", "Beacon" });
    Dictionary<string,string> H(string st) => new()
        { ["X-Hub-Token"] = drRegistry.ForStation(st)!.Token };
    var apiStore = new DailyReportStore(Path.Combine(dir, "api-bao-cao.json"));
    var payload = "{\"date\":\"2026-12-25\",\"slot\":\"12:00\",\"title\":\"Báo cáo trưa\",\"body\":\"Nội dung trưa thật.\",\"requestId\":\"api-2512-1200\"}";
    var postChinh = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "POST", "/daily-reports", H("Chính"), payload,
        stations: drRegistry, dailyReports: apiStore);
    var postBeacon = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "POST", "/daily-reports", H("Beacon"), payload,
        stations: drRegistry, dailyReports: apiStore);
    var getQuan = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "GET", "/daily-reports?date=2026-12-25", H("Quan"), "",
        stations: drRegistry, dailyReports: apiStore);
    var getBeacon = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "GET", "/daily-reports", H("Beacon"), "",
        stations: drRegistry, dailyReports: apiStore);
    Check("api bao cao ngay Chinh gui Quan doc tram phu chan",
        postChinh.Status.StartsWith("200") && postChinh.Payload.Contains("\"pendingDailyReports\":1")
        && postBeacon.Status.StartsWith("403")
        && getQuan.Status.StartsWith("200") && getQuan.Payload.Contains("Nội dung trưa thật")
        && getBeacon.Status.StartsWith("403"));
    var reportId = apiStore.Load()[0].Id;
    var markChinh = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "POST", "/daily-reports/presented", H("Chính"),
        "{\"id\":\"" + reportId + "\"}", stations: drRegistry, dailyReports: apiStore);
    var markQuan = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "POST", "/daily-reports/presented", H("Quan"),
        "{\"id\":\"" + reportId + "\"}", stations: drRegistry, dailyReports: apiStore);
    var health = TailscaleHallServer.RouteRequest(hall, "khoa-chung",
        "GET", "/health", H("Quan"), "", stations: drRegistry, dailyReports: apiStore);
    Check("api bao cao ngay chi Quan danh dau da trinh + health dem cho",
        markChinh.Status.StartsWith("403") && markQuan.Status.StartsWith("200")
        && apiStore.PendingCount == 0
        && health.Payload.Contains("\"pendingDailyReports\":0"));
}


// Dao quota 1.1.54 (chung cat Smooth): Merge so measured_at
{
    var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "hub-quota-test-" + Guid.NewGuid().ToString("N")));
    string Write(string name, string measured, int weekly, int extra)
    {
        var f = Path.Combine(dir.FullName, name);
        File.WriteAllText(f, "{\"schema\":\"quota-hub/1\",\"accounts\":[{\"name\":\"Beacon\",\"source\":\"test\",\"measured_at\":\"" + measured + "\",\"windows\":[{\"pool\":\"tuan\",\"used\":" + weekly + ",\"resets_at\":\"2026-12-30T14:40:00+07:00\"},{\"pool\":\"bo_sung\",\"used\":" + extra + ",\"con_lai\":\"1,5B\"}]}]}");
        return f;
    }
    var cur = new List<StationQuota> { new() { Station = "Beacon", WeeklyPercent = 100, ExtraPercent = 22, MeasuredAt = "2026-12-27T11:23:39+07:00" } };
    var older = QuotaIsland.Merge(cur, Write("cu.json", "2026-12-27T10:00:00+07:00", 50, 5));
    Check("dao quota so cu hon khong ghi de", older[0].WeeklyPercent == 100 && older[0].ExtraPercent == 22);
    var equal = QuotaIsland.Merge(cur, Write("bang.json", "2026-12-27T11:23:39+07:00", 50, 5));
    Check("dao quota measured_at bang nhau khong ghi de", equal[0].WeeklyPercent == 100);
    var newer = QuotaIsland.Merge(cur, Write("moi.json", "2026-12-27T12:00:00+07:00", 50, 5));
    Check("dao quota so moi hon ghi de", newer[0].WeeklyPercent == 50 && newer[0].ExtraPercent == 5 && newer[0].MeasuredAt.Contains("12:00"));
    var bad = QuotaIsland.Merge(cur, Write("sai.json", "khong-phai-gio", 1, 1));
    Check("dao quota measured_at sai dang khong ghi de", bad[0].WeeklyPercent == 50);
    var missing = QuotaIsland.Merge(cur, Path.Combine(dir.FullName, "khong-co.json"));
    Check("dao quota thieu file giu so cu", missing[0].WeeklyPercent == 50);
}

// Tich hop sau So 1.1.59: trigger canh bao + Dieu 18/18b + chuoi workflow
{
    var today = new DateOnly(2026, 12, 28);
    SoFilteredRecord R(string id, string tab, string status, string expiry) =>
        new() { Id = id, Tab = tab, Name = "Don vi " + id, Status = status, Expiry = expiry };
    var recs = new List<SoFilteredRecord>
    {
        R("a", "Khách lẻ – Hợp đồng", "Còn hạn", "2026-12-31"),
        R("b", "Khách lẻ – Hợp đồng", "Còn hạn", "2027-03-20"),
        R("c", "Khách lẻ – Hợp đồng", "Đã thanh lý", "2026-10-14"),
        R("d", "LPBank – Hợp đồng LPBank", "Có HĐ/PL", ""),
        R("e", "Khách lẻ – Hợp đồng", "Còn hạn", "2026-12-01"),
        R("f", "VNVC – Hợp đồng VNVC", "Còn hạn", "2027-12-31"),
    };
    var (alerts, cov) = SoWorkflowEngine.Scan(recs, today);
    Check("so trigger band 90/60/30/7/qua han", SoWorkflowEngine.BandFor(-1) == "QUA-HAN"
        && SoWorkflowEngine.BandFor(7) == "DO-7" && SoWorkflowEngine.BandFor(30) == "DO-30"
        && SoWorkflowEngine.BandFor(60) == "CAM-60" && SoWorkflowEngine.BandFor(90) == "VANG-90"
        && SoWorkflowEngine.BandFor(91) is null);
    Check("so trigger du lieu that: do-7 + vang-90 + qua han, thanh ly bo qua",
        alerts.Count == 3 && alerts[0].Band == "QUA-HAN"
        && alerts.Any(a => a.RecordId == "a" && a.Band == "DO-7" && a.Days == 3)
        && alerts.Any(a => a.RecordId == "b" && a.Band == "VANG-90")
        && !alerts.Any(a => a.RecordId == "c"));
    Check("so do phu chua do ghi ro khong bia 0", cov.Total == 6
        && cov.ExpiryUnmeasured == 1 && cov.ClosedSkipped == 1
        && !cov.HasNvBvField && !cov.HasCchtField
        && cov.Summary.Contains("CHƯA CÓ"));
    Check("dieu 18 giam kem thu hoi CCHT", SoWorkflowEngine.EvaluateReduction("PGD X", 4, 3, 2, 0).Count == 1
        && SoWorkflowEngine.EvaluateReduction("PGD X", 4, 3, 2, 1).Count == 0
        && SoWorkflowEngine.EvaluateReduction("PGD X", 3, 3, 2, 0).Count == 0);
    Check("dieu 18b pgd 0 nvbv + pgd 3 giam duoi 3",
        SoWorkflowEngine.EvaluateReduction("PGD Y", 2, 0, 2, 0)[0].Kind == "pgd-0-nvbv-con-ccht"
        && SoWorkflowEngine.EvaluateReduction("PGD Z", 3, 2, 2, 0)[0].Kind == "pgd-3-giam-duoi-3-giu-2-cay");
    Check("chuoi workflow moc neo vang + chang de xuat",
        SoWorkflowEngine.AnchorRecords == 601
        && SoWorkflowEngine.AnchorPkgSha256.StartsWith("8e3d4139")
        && SoWorkflowEngine.Chain.Length == 7
        && SoWorkflowEngine.StageOf("pending").Contains("Kiểm duyệt chéo")
        && SoWorkflowEngine.StageOf("approved").Contains("Mốc neo mới"));
    var rep = SoWorkflowEngine.Report(recs, new List<SoProposalItem>
        { new() { State = "pending" } }, today, SoWorkflowEngine.AnchorPkgSha256, 601);
    Check("bao cao lien chuoi ghi chua do + hang diff", rep.Contains("khớp mốc neo vàng")
        && rep.Contains("CHƯA ĐO") && rep.Contains("1 chờ kiểm duyệt"));
}

Console.WriteLine($"TONG: {pass} PASS / {fail} FAIL");
return fail == 0 ? 0 : 1;

sealed class FakeHandler(Func<HttpRequestMessage, string> reply) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(reply(req), Encoding.UTF8, "application/json") });
}

sealed class FakeChatDriver : IStationChatDriver
{
    public List<string> Sent { get; } = new();
    public Task<BridgeSendResult> SendAsync(string station, string text, CancellationToken ct = default)
    {
        Sent.Add(station);
        return Task.FromResult(station == "Milo"
            ? new BridgeSendResult(true, "đã gửi")
            : new BridgeSendResult(false, "chưa nối ShardBrowser"));
    }
    public Task<string?> ReadReplyAsync(string station, CancellationToken ct = default) =>
        Task.FromResult<string?>(station == "Milo" && Sent.Contains("Milo")
            ? "Milo điểm danh qua cầu sảnh." : "trả lời cũ trước khi gửi");
}


sealed class TrackProbe(string name, List<string> log) : IDisposable
{ public void Dispose() => log.Add(name); }

sealed class BytesHandler(byte[] data) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(data) });
}
sealed class SlowHandler(byte[] data) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StreamContent(new SlowStream(data)) });
}
sealed class SlowStream(byte[] data) : MemoryStream(data)
{
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        await Task.Delay(500, ct);
        return await base.ReadAsync(buffer, ct);
    }
}

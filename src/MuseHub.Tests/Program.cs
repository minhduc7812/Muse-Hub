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
Check("11 trang", HubPages.All.Length == 11 && HubPages.IsValid("dieu-phoi") && HubPages.IsValid("ai-local") && !HubPages.IsValid("x"));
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
var registry = StationTailnetRegistry.LoadOrCreate(tmp, new[] { "Quan", "Milo", "Local" });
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
Check("archify đủ mạch", ArchifyMap.Links.Length == 8
    && ArchifyMap.Links.All(l => HubPages.IsValid(l.Page)));
Check("harness verdict dừng khi lỗi", HarnessGate.Verdict(new[]
    { new HarnessItem("x", "LỖI", "") }) == "DỪNG");
Check("harness chạy thật theo cổng", HarnessGate.Run(false, true, false, true, "1.0.5")
    .Any(i => i.Name.Contains("ShardBrowser") && i.State == "CẢNH BÁO"));
Check("bee 0 ngân sách không gọi mô hình", !BeeBudget.CanCallModel(0, 0));
Check("bee chạm trần dừng", BeeBudget.Describe(5, 5).Contains("tự dừng"));

// AI Local + cập nhật tái dùng
Check("cổng Hermes/n8n", AiLocalLauncher.HermesPort == 8642 && AiLocalLauncher.N8nPort == 5678);
Check("status line cổng", AiLocalLauncher.StatusLine(true, false).Contains("8642"));
Check("n8n reset args", N8nPasswordReset.ResetArgs().Contains("user-management:reset"));
Check("tailscale setup hostname", TailscaleSetup.UpArgs.Contains("muse-hub-van-phong"));
Check("version 1.0.5", Updater.CurrentVersion == "1.0.5" && Updater.AutoCheckIntervalMinutes == 15);
Check("bang dieu phoi", TaskBoard.Seed().Count == 2 && TaskBoard.Summary(TaskBoard.Seed()).Contains("đạt 1"));
Check("so version", Updater.IsNewer("1.0.6") && !Updater.IsNewer("0.9.0") && !Updater.IsNewer("1.0.5"));
Check("chan kenh cu de 1.0.0", Updater.IsAcceptableUpdate("1.0.6") && !Updater.IsAcceptableUpdate("48.0.0") && !Updater.IsAcceptableUpdate("2.0.0"));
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
Check("script điền+gửi khung soạn", ComposerScript.FillAndSend("alo").Contains("contenteditable")
    && ComposerScript.ReadLastReply.Contains("innerText"));
Check("CDP devtools parse muse.ai", CdpStationChatDriver.ParseDevToolsList(
    "[{\"url\":\"https://muse.ai/chat\",\"webSocketDebuggerUrl\":\"ws://127.0.0.1:9/dev\"}]")
    == "ws://127.0.0.1:9/dev");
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


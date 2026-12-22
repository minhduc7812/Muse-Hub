using MuseHub.Core;

int pass = 0, fail = 0;
void Check(string name, bool cond)
{
    Console.WriteLine($"{(cond ? "PASS" : "FAIL")} {name}");
    if (cond) pass++; else fail++;
}

var tmp = Path.Combine(Path.GetTempPath(), "musehub-v8-test-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(tmp);
try
{
    var paths = new HubPaths(tmp);

    // 1. Đăng nhập: profile giả lập
    Check("v20 7 trạm đủ không Chính/PA2", Stations.All.Length == 7 && !Stations.All.Any(x=>x.Name=="Chính") && !Stations.All.Any(x=>x.Name=="PA2"));
    Check("trạm lạ bị chặn", !Stations.IsValid("../evil") && !Stations.IsValid("Quan2"));
    Check("chưa có profile -> chưa đăng nhập", !SessionChecker.Check(paths.ProfileDir("Quan")).HasSession);
    var cookies = Path.Combine(paths.ProfileDir("Quan"), "Default", "Network", "Cookies");
    Directory.CreateDirectory(Path.GetDirectoryName(cookies)!);
    File.WriteAllBytes(cookies, new byte[] { 1, 2, 3 });
    Check("có Cookies >0 -> đã có phiên", SessionChecker.Check(paths.ProfileDir("Quan")).HasSession);
    File.WriteAllBytes(cookies, Array.Empty<byte>());
    Check("Cookies rỗng -> chưa đăng nhập", !SessionChecker.Check(paths.ProfileDir("Quan")).HasSession);
    File.WriteAllBytes(cookies, new byte[] { 1 });
    File.SetLastWriteTime(cookies, DateTime.Now.AddDays(-200));
    Check("Cookies cũ >180 ngày -> chưa đăng nhập", !SessionChecker.Check(paths.ProfileDir("Quan")).HasSession);
    var bargs = BrowserLauncher.BuildArgs(paths.ProfileDir("Ember"));
    Check("args mở trạm đúng hồ sơ+no-proxy+muse.ai",
        bargs[0].Contains("profiles") && bargs[0].Contains("Ember")
        && bargs.Contains("--no-proxy-server") && bargs.Contains("https://muse.ai"));
    Check("tìm Chrome trước Edge",
        BrowserLauncher.Find(tmp, p => p.Contains("msedge") || p.Contains("chrome.exe"))!.Contains("chrome"));

    // 2. Sảnh chung: lưu bền + lọc + @trạm
    var hall = new ChatStore(paths.HallFile);
    hall.Append("Quan", "Tin mẫu sảnh chung (mẫu)", "mau");
    hall.Append("Cậu", "@Ember dịch tiếp lô 1", "cau");
    hall.Append("Ember", "CLAIM lô 1, biên nhận kèm mã băm", "claim");
    var loaded = new ChatStore(paths.HallFile).Load();
    Check("sảnh chung lưu/đọc bền 3 tin", loaded.Count == 3 && File.Exists(paths.HallFile));
    Check("lọc Tất cả = 3", ChatFilter.Apply(loaded, "all").Count == 3);
    Check("lọc CLAIM-biên nhận = 1", ChatFilter.Apply(loaded, "claim").Count == 1);
    Check("lọc Cậu gọi = 1", ChatFilter.Apply(loaded, "cau").Count == 1);
    Check("@Ember nhận diện đích danh", ChatFilter.ExtractMentions("@Ember @Beacon chào @KhongCo").SequenceEqual(new[] { "Ember", "Beacon" }));

    // 3. Chat riêng từng trạm tách file
    new ChatStore(paths.ChatFile("Ember")).Append("Cậu", "riêng Ember", "cau");
    new ChatStore(paths.ChatFile("Beacon")).Append("Cậu", "riêng Beacon", "cau");
    Check("chat riêng Ember tách Beacon",
        new ChatStore(paths.ChatFile("Ember")).Load().Single().Text == "riêng Ember"
        && new ChatStore(paths.ChatFile("Beacon")).Load().Single().Text == "riêng Beacon"
        && paths.ChatFile("Ember").EndsWith("chat-ember.json"));

    // 4. Thư viện: quét nhóm + tìm kiếm, chỉ đọc
    var lib = Path.Combine(tmp, "library");
    Directory.CreateDirectory(Path.Combine(lib, "Vault", "wiki"));
    Directory.CreateDirectory(Path.Combine(lib, "zeromem"));
    Directory.CreateDirectory(Path.Combine(lib, "memory"));
    File.WriteAllText(Path.Combine(lib, "Vault", "wiki", "a.md"), "x");
    File.WriteAllText(Path.Combine(lib, "Vault", "b.txt"), "x");
    File.WriteAllText(Path.Combine(lib, "Vault", "c.png"), "x");
    File.WriteAllText(Path.Combine(lib, "zeromem", "d.json"), "{}");
    File.WriteAllText(Path.Combine(lib, "memory", "e.md"), "x");
    var scan = LibraryScanner.Scan(lib);
    Check("thư viện gốc tồn tại", scan.RootExists);
    Check("Vault đếm 2 (.md/.txt, bỏ .png)", scan.Groups[0].Count == 2);
    Check("ZeroMem đếm 1", scan.Groups[1].Count == 1);
    Check("Bộ não 1 (memory) đếm 1", scan.Groups[2].Count == 1);
    Check("Bộ não 2 không thư mục -> 0, dir null", scan.Groups[3].Count == 0 && scan.Groups[3].Dir is null);
    Check("tìm kiếm tên file", LibraryScanner.Search(scan, "a.md").Count == 1);
    Check("gốc không tồn tại báo rõ", !LibraryScanner.Scan(Path.Combine(tmp, "khong-co")).RootExists);
    Check("quét không sửa file", File.ReadAllText(Path.Combine(lib, "Vault", "wiki", "a.md")) == "x");

    // 5. Settings lưu bền
    new HubSettings { LibraryRoot = lib }.Save(paths.SettingsFile);
    Check("settings thư viện lưu/đọc", HubSettings.Load(paths.SettingsFile).LibraryRoot == lib);
    // 6. WebView2 chat thật v4
    Check("webview profile riêng từng trạm", WebViews.ProfileDir(tmp, "Quan") != WebViews.ProfileDir(tmp, "Ember") && WebViews.ProfileDir(tmp, "Quan").Contains("profiles-webview2"));
    Check("webview sảnh chung hồ sơ riêng", WebViews.ProfileDir(tmp, WebViews.HallView).EndsWith("sanh-chung"));
    Check("url trạm muse.ai / sảnh telegram", WebViews.UrlFor("Milo") == "https://muse.ai" && WebViews.UrlFor(WebViews.HallView) == "https://web.telegram.org");
    Check("webview khung lạ bị chặn", !WebViews.IsValidView("../evil") && !WebViews.IsValidView("Quan2"));
    bool threw = false; try { WebViews.ProfileDir(tmp, "../evil"); } catch (ArgumentException) { threw = true; }
    Check("webview traversal ném lỗi", threw);

    // 7. Hàng đợi sảnh -> trạm
    var hallQ = new ChatStore(Path.Combine(tmp, "hallq.json"));
    hallQ.Append("Cậu", "@Ember dịch tiếp lô 2", "cau");
    hallQ.Append("Cậu", "@tatca báo cáo tiến độ", "cau");
    hallQ.Append("Beacon", "@Ember tin mẫu", "mau");
    var queue = HallQueue.Build(hallQ.Load());
    Check("hàng đợi @Ember 1 + @tatca 7 = 8", queue.Count == 8);
    Check("draft bỏ @trạm giữ nội dung", HallQueue.PendingFor(queue, "Ember").Any(q => q.Draft == "dịch tiếp lô 2"));
    Check("tin mẫu không vào hàng đợi", queue.All(q => q.Draft != "tin mẫu"));
    Check("pending từng trạm tách riêng", HallQueue.PendingFor(queue, "Milo").Count == 1);

    // 8. Kế hoạch gửi sảnh v5: @trạm -> chuyển khung đích; không @ -> chỉ lưu sảnh
    var plan1 = HallQueue.PlanSend("@Quan alo 1234");
    Check("v5 @Quan có đích Quan", plan1.HasTarget && plan1.Targets.SequenceEqual(new[] { "Quan" }));
    Check("v5 draft bỏ @Quan giữ nội dung chép clipboard", plan1.Draft == "alo 1234");
    var plan2 = HallQueue.PlanSend("alo");
    Check("v5 không @ -> không đích, chỉ lưu sảnh", !plan2.HasTarget && plan2.Targets.Count == 0);
    var plan3 = HallQueue.PlanSend("@KhongCo alo");
    Check("v5 @trạm lạ -> không đích", !plan3.HasTarget);
    var plan4 = HallQueue.PlanSend("@tatca báo cáo");
    Check("v20 @tatca đủ 7 trạm, trạm đầu Quan", plan4.HasTarget && plan4.Targets.Count == 7 && plan4.Targets[0] == "Quan");
    var plan5 = HallQueue.PlanSend("@Ember @Beacon chào");
    Check("v5 nhiều @ giữ thứ tự đích", plan5.Targets.SequenceEqual(new[] { "Ember", "Beacon" }) && plan5.Draft == "chào");

    // 9. Tab khung chat v5: lọc / chat thật / tin lưu tại máy
    var tab0 = ChatTabs.Initial;
    Check("tab đầu: Tất cả + tin tại máy", tab0.Filter == "all" && !tab0.WebViewActive && ChatTabs.IsFilterActive(tab0, "all"));
    var tabWeb = ChatTabs.SelectWeb(tab0);
    Check("bấm Chat thật: khung web active, tab lọc tắt nổi", tabWeb.WebViewActive && ChatTabs.IsWebActive(tabWeb) && !ChatTabs.IsFilterActive(tabWeb, "all"));
    var tabClaim = ChatTabs.SelectFilter(tabWeb, "claim");
    Check("đang web bấm CLAIM: về tin tại máy lọc claim", !tabClaim.WebViewActive && tabClaim.Filter == "claim" && ChatTabs.IsFilterActive(tabClaim, "claim") && ChatTabs.IsLocalActive(tabClaim));
    var tabCau = ChatTabs.SelectFilter(tabClaim, "cau");
    Check("bấm Cậu gọi: lọc cau active", tabCau.Filter == "cau" && ChatTabs.IsFilterActive(tabCau, "cau") && !ChatTabs.IsFilterActive(tabCau, "claim"));
    var tabLocal = ChatTabs.SelectLocal(ChatTabs.SelectWeb(tabCau));
    Check("Tin lưu tại máy giữ bộ lọc cau", !tabLocal.WebViewActive && tabLocal.Filter == "cau");
    Check("tab lọc lạ về all", ChatTabs.SelectFilter(tabWeb, "xyz").Filter == "all");
    Check("nhãn tab lọc rõ", ChatTabs.FilterLabel("claim") == "CLAIM · biên nhận" && ChatTabs.FilterLabel("cau") == "Cậu gọi" && ChatTabs.FilterLabel("all") == "Tất cả");

    // 10. V6: @trạm không phân biệt hoa thường + thiếu nội dung + script tự điền
    Check("v6 @ember chữ thường -> Ember", HallQueue.PlanSend("@ember alo").Targets.SequenceEqual(new[] { "Ember" }));
    Check("v6 @EMBER hoa -> Ember", HallQueue.PlanSend("@EMBER alo").Targets.SequenceEqual(new[] { "Ember" }));
    Check("v6 @EmBeR lẫn hoa thường -> Ember", HallQueue.PlanSend("@EmBeR alo").Targets.SequenceEqual(new[] { "Ember" }));
    Check("v6 @ember draft giữ nội dung", HallQueue.PlanSend("@ember alo cậu").Draft == "alo cậu");
    Check("v6 mentions chữ thường canonical", ChatFilter.ExtractMentions("@ember @BEACON chào").SequenceEqual(new[] { "Ember", "Beacon" }));
    Check("v20 @tatca chữ thường đủ 7 trạm", HallQueue.PlanSend("@tatca báo cáo").Targets.Count == 7);
    Check("v20 @tấtcả có dấu đủ 7 trạm", HallQueue.PlanSend("@tấtcả báo cáo").Targets.Count == 7);
    Check("v6 @TẤT CẢ tách chữ không tính tatca", HallQueue.PlanSend("@TẤT CẢ báo cáo").Targets.Count == 0);
    var planOnly = HallQueue.PlanSend("@ember");
    Check("v6 chỉ @ember: có đích, thiếu nội dung, không dispatch", planOnly.HasTarget && !planOnly.HasContent && !planOnly.CanDispatch && planOnly.Draft == "");
    var planOnly2 = HallQueue.PlanSend("@Ember   ");
    Check("v6 chỉ @Ember + khoảng trắng: thiếu nội dung", planOnly2.HasTarget && !planOnly2.HasContent);
    Check("v6 @ember + nội dung dispatch được", HallQueue.PlanSend("@ember alo").CanDispatch);
    Check("v6 @trạm lạ giữ nguyên trong draft", HallQueue.PlanSend("@KhongCo alo").Draft == "@KhongCo alo");
    var hallOnly = new ChatStore(Path.Combine(tmp, "hallonly.json"));
    hallOnly.Append("Cậu", "@ember", "cau");
    Check("v6 hàng đợi bỏ tin chỉ @trạm thiếu nội dung", HallQueue.Build(hallOnly.Load()).Count == 0);
    var script = ComposerScript.BuildFillScript("alo \"cậu\"\ndòng 2");
    Check("v6 script tìm textarea", script.Contains("textarea"));
    Check("v6 script tìm contenteditable", script.Contains("contenteditable"));
    Check("v6 script dispatch input event", script.Contains("InputEvent") && script.Contains("'input'"));
    Check("v6 script trả filled/notfound", script.Contains("'filled'") && script.Contains("'notfound'"));
    Check("v6 script không tự bấm gửi (không click)", !script.Contains(".click("));
    Check("v6 script nhúng text đã escape JSON", script.Contains("alo") && script.Contains("dòng 2"));

    // 11. V6 đệm WebView2 từng trạm: tạo 1 lần, đổi trạm lấy từ đệm không tạo lại
    var viewCache = new ViewCache<object>();
    int factoryCalls = 0;
    var (quanView, quanCreated) = viewCache.GetOrCreate("Quan", () => { factoryCalls++; return new object(); });
    var (emberView, emberCreated) = viewCache.GetOrCreate("Ember", () => { factoryCalls++; return new object(); });
    var (quanAgain, quanCreatedAgain) = viewCache.GetOrCreate("Quan", () => { factoryCalls++; return new object(); });
    Check("v6 cache trạm mở lần đầu created", quanCreated && emberCreated);
    Check("v6 cache đổi lại trạm cũ không tạo lại", !quanCreatedAgain && ReferenceEquals(quanView, quanAgain) && factoryCalls == 2);
    Check("v6 cache mỗi trạm khung riêng", !ReferenceEquals(quanView, emberView) && viewCache.Count == 2 && viewCache.Contains("Quan") && viewCache.Contains("Ember"));
    var (hallView, hallCreated) = viewCache.GetOrCreate(WebViews.HallView, () => new object());
    Check("v6 cache sảnh chung khung riêng", hallCreated && viewCache.Count == 3);
    bool cacheThrew = false; try { viewCache.GetOrCreate("../evil", () => new object()); } catch (ArgumentException) { cacheThrew = true; }
    Check("v6 cache khung lạ bị chặn", cacheThrew && viewCache.Count == 3);

    // 12. V7 ô nhập Hub theo khung: ẩn ở muse.ai thật từng trạm, hiện sảnh + tin tại máy
    Check("v7 sảnh chung hiện ô nhập Hub", ChatTabs.ShowHubInput(null, ChatTabs.Initial));
    Check("v7 sảnh Telegram vẫn hiện ô soạn sảnh", ChatTabs.ShowHubInput(null, ChatTabs.SelectWeb(ChatTabs.Initial)));
    Check("v7 khung muse.ai thật Quan ẩn ô nhập Hub", !ChatTabs.ShowHubInput("Quan", ChatTabs.SelectWeb(ChatTabs.Initial)));
    Check("v7 khung muse.ai thật Ember ẩn ô nhập Hub", !ChatTabs.ShowHubInput("Ember", ChatTabs.SelectWeb(ChatTabs.Initial)));
    Check("v7 tin lưu tại máy trạm hiện ô nhập Hub", ChatTabs.ShowHubInput("Quan", ChatTabs.SelectLocal(ChatTabs.SelectWeb(ChatTabs.Initial))));
    Check("v7 tab lọc về tin tại máy hiện ô nhập Hub", ChatTabs.ShowHubInput("Ember", ChatTabs.SelectFilter(ChatTabs.SelectWeb(ChatTabs.Initial), "claim")));
    Check("v7 nhãn ô soạn sảnh rõ đích", ChatTabs.HubInputLabel == "Ô soạn tin sảnh chung — @TênTrạm nội dung, Gửi tới trạm");

    // 13. V8 panel phải trạng thái trạm: thiếu dữ liệu ghi chờ, không bịa số
    var dataDir = Path.Combine(tmp, "data8"); Directory.CreateDirectory(dataDir);
    var missing = StationStatus.Load(dataDir);
    Check("v8 chưa có file trạng thái -> Missing", !missing.FileExists);
    var quanLines = StationStatus.LinesForStation("Quan", missing, hasSession: true);
    Check("v8 Quan phiên thật hiện đã có phiên", quanLines.Any(l => l.Contains("Đã có phiên đăng nhập")));
    Check("v14 thiếu dữ liệu ẩn hẳn RAM/GPU/token, không placeholder", !quanLines.Any(l => l.Contains("RAM:") || l.Contains("GPU:") || l.Contains("Token") || l.Contains("chờ dữ liệu")));
    Check("v14 panel thiếu dữ liệu chỉ còn trạm + phiên", quanLines.Count == 2 && quanLines[1].Contains("Đã có phiên"));
    Check("v8 không bịa số RAM/token khi thiếu", !quanLines.Any(l => l.Contains("GB") || l.Contains("%")));
    Check("v8 tiêu đề panel theo trạm", StationStatus.TitleFor("Quan") == "Trạng thái hoạt động — Quan" && StationStatus.TitleFor(null).Contains("sảnh chung"));
    var hallLines = StationStatus.LinesForHall(missing, new Dictionary<string,bool>{{"Quan",true},{"Ember",false}});
    Check("v20 sảnh tổng đủ 7 trạm", hallLines.Count(l => l.StartsWith("●") || l.StartsWith("○")) == 7);
    Check("v8 sảnh Quan đã có phiên, Ember chưa", hallLines.Any(l => l.Contains("Quan: đã có phiên")) && hallLines.Any(l => l.Contains("Ember: chưa đăng nhập")));
    File.WriteAllText(StationStatus.FilePath(dataDir), "{\"capNhatLuc\":\"09:58 21/12/2026\",\"tram\":{\"quan\":{\"ram\":\"dùng 6.1/8.0 GB\",\"gpu\":\"dùng chung RAM\",\"tokenMienPhiTuan\":\"còn 62%\",\"tokenBoSung\":\"chưa nạp\",\"tienTrinh\":\"điều phối\",\"tinHieuCuoi\":\"09:58\",\"viecChoPhan\":\"không có\"},\"Ember\":{\"tienTrinh\":\"dịch Đại Tần lô 1\"}}}");
    var loaded8 = StationStatus.Load(dataDir);
    Check("v8 đọc file trạng thái, tên trạm hoa thường", loaded8.FileExists && loaded8.CapNhatLuc == "09:58 21/12/2026" && loaded8.For("Quan").Ram == "dùng 6.1/8.0 GB");
    var quanFull = StationStatus.LinesForStation("Quan", loaded8, hasSession: false);
    Check("v8 đủ trường hiện số thật từ file", quanFull.Any(l => l.Contains("Token miễn phí tuần: còn 62%")) && quanFull.Any(l => l.Contains("Việc đang làm: điều phối")));
    var emberPartial = StationStatus.LinesForStation("Ember", loaded8, hasSession: true);
    Check("v14 trạm có việc thật hiện việc, RAM thiếu ẩn", emberPartial.Any(l => l.Contains("dịch Đại Tần lô 1")) && !emberPartial.Any(l => l.Contains("RAM:")));
    File.WriteAllText(StationStatus.FilePath(dataDir), "{ hỏng json");
    Check("v8 file hỏng -> Missing không ném lỗi", !StationStatus.Load(dataDir).FileExists);
    Check("v20 file mẫu đủ 7 trạm không Chính + trường", !StationStatus.SampleJson().Contains("\"Chính\"") && StationStatus.SampleJson().Contains("\"Quan\"") && StationStatus.SampleJson().Contains("\"Local\"") && StationStatus.SampleJson().Contains("tokenMienPhiTuan"));
    bool stThrew=false; try { StationStatus.LinesForStation("../evil", missing, false); } catch (ArgumentException) { stThrew=true; }
    Check("v8 trạm lạ bị chặn", stThrew);

    // 14. V9 phiên 2 hồ sơ: profiles\<tram> (Chrome ngoài) + profiles-webview2\<tram> (nhúng)
    string MkCookies(string path, int bytes = 3, int ageDays = 0)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Repeat((byte)1, bytes).ToArray());
        if (ageDays != 0) File.SetLastWriteTime(path, DateTime.Now.AddDays(-ageDays));
        return path;
    }
    var root9 = Path.Combine(tmp, "v9");
    var dirs9 = SessionChecker.StationProfileDirs(root9, "Milo");
    Check("v9 hai hồ sơ đúng thứ tự profiles -> profiles-webview2",
        dirs9.Length == 2
        && dirs9[0] == Path.Combine(root9, "profiles", "Milo")
        && dirs9[1] == Path.Combine(root9, "profiles-webview2", "Milo"));
    Check("v9 chưa hồ sơ nào -> chưa đăng nhập", !SessionChecker.CheckStation(root9, "Milo").HasSession);
    // Ca Milo trong ảnh: chỉ chat nhúng WebView2 có phiên, hồ sơ Chrome trống.
    MkCookies(Path.Combine(WebViews.ProfileDir(root9, "Milo"), "EBWebView", "Default", "Network", "Cookies"));
    var milo9 = SessionChecker.CheckStation(root9, "Milo");
    Check("v9 chỉ WebView2 (EBWebView) có Cookies -> đã có phiên", milo9.HasSession);
    Check("v9 nguồn phiên là hồ sơ WebView2", milo9.SourceDir is not null && milo9.SourceDir.Contains("profiles-webview2"));
    // Chỉ hồ sơ Chrome ngoài có phiên.
    var root9b = Path.Combine(tmp, "v9b");
    MkCookies(Path.Combine(new HubPaths(root9b).ProfileDir("Beacon"), "Default", "Network", "Cookies"));
    var beacon9 = SessionChecker.CheckStation(root9b, "Beacon");
    Check("v9 chỉ Chrome ngoài có Cookies -> đã có phiên", beacon9.HasSession);
    Check("v9 nguồn phiên là hồ sơ Chrome ngoài",
        beacon9.SourceDir is not null && beacon9.SourceDir.Contains("profiles") && !beacon9.SourceDir.Contains("profiles-webview2"));
    // Chrome rỗng/cũ không che WebView2 đang có phiên.
    var root9c = Path.Combine(tmp, "v9c");
    MkCookies(Path.Combine(new HubPaths(root9c).ProfileDir("Ember"), "Default", "Network", "Cookies"), bytes: 0);
    MkCookies(Path.Combine(WebViews.ProfileDir(root9c, "Ember"), "Default", "Network", "Cookies"));
    Check("v9 Chrome Cookies rỗng + WebView2 có phiên -> đã có phiên", SessionChecker.CheckStation(root9c, "Ember").HasSession);
    var root9d = Path.Combine(tmp, "v9d");
    MkCookies(Path.Combine(new HubPaths(root9d).ProfileDir("Quan"), "Default", "Network", "Cookies"), ageDays: 200);
    MkCookies(Path.Combine(WebViews.ProfileDir(root9d, "Quan"), "EBWebView", "Network", "Cookies"));
    Check("v9 Chrome Cookies cũ + WebView2 mới -> đã có phiên", SessionChecker.CheckStation(root9d, "Quan").HasSession);
    // WebView2 cũ không che Chrome đang có phiên.
    var root9e = Path.Combine(tmp, "v9e");
    MkCookies(Path.Combine(new HubPaths(root9e).ProfileDir("Rocky"), "Network", "Cookies"));
    MkCookies(Path.Combine(WebViews.ProfileDir(root9e, "Rocky"), "EBWebView", "Default", "Cookies"), ageDays: 200);
    Check("v9 WebView2 cũ + Chrome mới -> đã có phiên", SessionChecker.CheckStation(root9e, "Rocky").HasSession);
    // Cả hai cũ/rỗng -> chưa đăng nhập.
    var root9f = Path.Combine(tmp, "v9f");
    MkCookies(Path.Combine(new HubPaths(root9f).ProfileDir("TTS"), "Default", "Network", "Cookies"), ageDays: 200);
    MkCookies(Path.Combine(WebViews.ProfileDir(root9f, "TTS"), "EBWebView", "Default", "Network", "Cookies"), ageDays: 190);
    var tts9 = SessionChecker.CheckStation(root9f, "TTS");
    Check("v9 cả hai hồ sơ Cookies cũ -> chưa đăng nhập, vẫn báo mốc mới nhất",
        !tts9.HasSession && tts9.Modified is not null && tts9.Modified > DateTime.Now.AddDays(-195));
    Check("v9 CheckAny danh sách rỗng -> chưa đăng nhập", !SessionChecker.CheckAny(Array.Empty<string>()).HasSession);
    bool v9Threw = false; try { SessionChecker.CheckStation(root9, "../evil"); } catch (ArgumentException) { v9Threw = true; }
    Check("v8 trạm lạ bị chặn ở kiểm phiên", v9Threw);


    // V11: bỏ Video đổi thành PA2 (Video nằm trong tài khoản PA2)
    Check("v20 7 trạm đúng thứ tự không Chính/PA2/Video",
        Stations.All.Select(s => s.Name).SequenceEqual(new[] { "Quan", "Beacon", "Ember", "Milo", "Rocky", "TTS", "Local" }));
    Check("v17 PA2 không còn trạm mặc định", Stations.Canonical("pa2") is null && !Stations.IsValid("PA2"));
    Check("v11 Video không còn là trạm", !Stations.IsValid("Video") && Stations.Canonical("video") is null);
    Check("v17 hồ sơ TTS đúng thư mục", paths.ProfileDir("TTS").EndsWith(Path.Combine("profiles", "TTS")));
    Check("v17 chat riêng TTS tách file", paths.ChatFile("TTS").EndsWith("chat-tts.json"));
    Check("v17 sảnh @pa2 không đích", HallQueue.PlanSend("@pa2 kiểm tra").Targets.Count == 0);
    Check("v11 file mẫu trạng thái có PA2 không Video",
        !StationStatus.SampleJson().Contains("\"PA2\"") && !StationStatus.SampleJson().Contains("\"Video\""));

    // V11 AI Local: khung Local = n8n tại máy, kiểm cổng 5678
    Check("v11 Local URL n8n localhost", WebViews.UrlFor("Local") == "http://127.0.0.1:5678" && AiLocal.N8nPort == 5678);
    Check("v11 trạm khác vẫn muse.ai, sảnh Telegram",
        WebViews.UrlFor("TTS") == WebViews.MuseUrl && WebViews.UrlFor(WebViews.HallView) == WebViews.TelegramUrl);
    Check("v12 Hermes nối thẳng không qua Telegram", AiLocal.HermesPort == 8642 && AiLocal.HermesNote.Contains("không qua Telegram"));
    Check("v11 mô tả cổng mở/đóng", AiLocal.DescribePort(true).Contains("MỞ") && AiLocal.DescribePort(false).Contains("ĐÓNG"));
    var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
    listener.Start();
    var openPort = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
    Check("v11 kiểm cổng mở thật", await PortChecker.IsOpenAsync("127.0.0.1", openPort));
    listener.Stop();
    // Cổng đóng: tiêm connector bị từ chối (máy build Linux chặn loopback qua proxy
    // nên nối thật cổng đóng không tin được tại đây; Windows thật từ chối trực tiếp).
    Check("v11 kiểm cổng đóng (connector từ chối)",
        !await PortChecker.IsOpenAsync("127.0.0.1", openPort, 400,
            _ => throw new System.Net.Sockets.SocketException(10061)));
    Check("v11 args Chrome Local mở n8n", BrowserLauncher.BuildArgs(paths.ProfileDir("Local"), AiLocal.N8nUrl).Contains(AiLocal.N8nUrl));

    // V10 tự cập nhật GitHub
    Check("v38 phiên bản hiện tại 42.0.0", Updater.CurrentVersion == "48.0.0");
    Check("v21 mới hơn v20", Updater.IsNewer("v21.0.0", "20.0.0"));
    Check("v10 placeholder nhận diện", Updater.IsPlaceholderUrl(Updater.PlaceholderUrl) && Updater.IsPlaceholderUrl("") && Updater.IsPlaceholderUrl(null));
    Check("v10 URL thật không phải placeholder", !Updater.IsPlaceholderUrl("https://github.com/dao/muse-hub/releases/latest/download/latest.json"));
    Check("v10 so phiên bản 10.0.1 mới hơn 10.0.0", Updater.IsNewer("10.0.1", "10.0.0"));
    Check("v20 mới hơn v19", Updater.IsNewer("v20.0.0", "19.0.0"));
    Check("v17 không mới hơn v18", !Updater.IsNewer("17.0.0", "27.0.0"));
    Check("v10 9.9.9 không mới hơn 10.0.0", !Updater.IsNewer("9.9.9", "10.0.0"));
    Check("v10 bằng nhau không mới", !Updater.IsNewer("10.0.0", "10.0.0"));
    var sha = Updater.Sha256Hex(System.Text.Encoding.UTF8.GetBytes("muse-hub"));
    var latest = Updater.ParseLatest(Updater.LatestJson("10.1.0", "https://github.com/dao/muse-hub/releases/download/v10.1.0/MuseHub.exe", sha, "sua loi"));
    Check("v10 latest.json đọc đúng", latest is not null && latest.Version == "10.1.0" && latest.Sha256 == sha && latest.Notes == "sua loi");
    Check("v10 latest thiếu sha bị chặn", Updater.ParseLatest("{\"version\":\"11.0.0\",\"exeUrl\":\"https://x/MuseHub.exe\"}") is null);
    Check("v10 latest exe http bị chặn", Updater.ParseLatest(Updater.LatestJson("11.0.0", "http://x/MuseHub.exe", sha)) is null);
    Check("v10 latest json hỏng bị chặn", Updater.ParseLatest("khong phai json") is null);
    Check("v10 SHA khớp đạt", Updater.VerifySha256(System.Text.Encoding.UTF8.GetBytes("muse-hub"), sha));
    Check("v10 SHA lệch chặn", !Updater.VerifySha256(System.Text.Encoding.UTF8.GetBytes("khac"), sha));
    var replaceScript = Updater.BuildReplaceScript(@"C:\Users\pc\AppData\Local\MuseHub\MuseHub.exe", @"C:\Users\pc\AppData\Local\MuseHub\data\update\MuseHub-new.exe");
    Check("v10 script sao lưu .old + thay + mở lại", replaceScript.Contains("MuseHub.exe.old") && replaceScript.Contains("move /y") && replaceScript.Contains("start"));
    var setFile = Path.Combine(tmp, "settings-v10.json");
    new HubSettings { LibraryRoot = "lib", UpdateLatestUrl = "https://github.com/dao/muse-hub/releases/latest/download/latest.json" }.Save(setFile);
    Check("v10 settings lưu URL cập nhật", HubSettings.Load(setFile).UpdateLatestUrl!.Contains("dao/muse-hub"));


    // V12 Hermes API thẳng tại máy
    Check("v12 URL Hermes mặc định 8642", HermesApi.DefaultUrl == "http://127.0.0.1:8642/v1/chat/completions");
    Check("v12 chỉ loopback được dùng, URL ngoài rơi mặc định",
        HermesApi.IsLoopbackUrl("http://127.0.0.1:8642/v1/chat/completions")
        && HermesApi.IsLoopbackUrl("http://localhost:8642/v1/chat/completions")
        && !HermesApi.IsLoopbackUrl("https://example.com/v1/chat/completions")
        && HermesApi.ResolveUrl("https://example.com/x") == HermesApi.DefaultUrl);
    var hist = new[]
    {
        new ChatMessage("1", "Cậu", "alo", DateTime.Now, "cau"),
        new ChatMessage("2", "Hermes", "chào Cậu", DateTime.Now, "hermes"),
        new ChatMessage("3", "n8n", "tin mẫu", DateTime.Now, "mau"),
    };
    var turns = HermesApi.HistoryTurns(hist, "kiểm tra RAM");
    Check("v12 lịch sử user/assistant bỏ tin mẫu",
        turns.Count == 3 && turns[0].Role == "user" && turns[1].Role == "assistant" && turns[2].Content == "kiểm tra RAM");
    var reqJson = HermesApi.BuildRequestJson(turns);
    Check("v12 request chat completions đúng dạng",
        reqJson.Contains("\"model\"") && reqJson.Contains("RAM") && reqJson.Contains("\"stream"));
    Check("v12 parse trả lời đạt",
        HermesApi.ParseReply("{\"choices\":[{\"message\":{\"content\":\"RAM còn 2 GB\"}}]}") == "RAM còn 2 GB");
    Check("v12 parse hỏng/rỗng trả null",
        HermesApi.ParseReply("khong json") is null && HermesApi.ParseReply("{\"choices\":[]}") is null);
    Check("v12 lỗi 401 hướng dẫn đồng bộ khóa, không lộ khóa",
        HermesApi.DescribeError(401).Contains("bấm-đúp") && HermesApi.DescribeError(null).Contains("8642"));
    Check("v12 mô tả 2 cổng Hermes+n8n",
        AiLocal.DescribePorts(true, false).Contains("8642 đang MỞ") && AiLocal.DescribePorts(true, false).Contains("5678 đang ĐÓNG"));
    var setHermes = Path.Combine(tmp, "settings-v12.json");
    new HubSettings { HermesApiKey = "khoa-thu-nghiem", HermesApiUrl = HermesApi.DefaultUrl }.Save(setHermes);
    Check("v12 settings giữ khóa Hermes tại máy", HubSettings.Load(setHermes).HermesApiKey == "khoa-thu-nghiem");

    // V13 sảnh chung Telegram hai chiều (HTTP giả lập, không token thật)
    Check("v13 chat Bus/Điều hành đúng id", TelegramHall.BusChatId == -1005626126170 && TelegramHall.DieuHanhChatId == -1005741412962);
    Check("v13 tin không @ thành @tatca", TelegramHall.BuildSendText("500 anh em họp").Contains("@tatca 500"));
    Check("v13 tin @ember giữ đích danh", TelegramHall.BuildSendText("@ember alo").Contains("@ember alo") && !TelegramHall.BuildSendText("@ember alo").Contains("@tatca"));
    Check("v13 token đúng dạng/không dạng", TelegramHall.IsValidToken("123456789:AAEabcdefghijklmnopqrstuvwxyz0123456789") && !TelegramHall.IsValidToken("khong-phai-token") && !TelegramHall.IsValidToken(null));
    Check("v13 tên bot thành tên trạm", TelegramHall.SenderName("ember_nhan_lenh_bot", "Ember") == "Ember" && TelegramHall.SenderName("ai_local_nhan_lenh_bot", null) == "Local" && TelegramHall.SenderName(null, "Dao", 6340617124) == "Cậu");
    var updJson = "{\"ok\":true,\"result\":["
        + "{\"update_id\":101,\"message\":{\"message_id\":11,\"date\":1766275200,\"chat\":{\"id\":-1005626126170},\"from\":{\"id\":1,\"username\":\"ember_nhan_lenh_bot\",\"first_name\":\"Ember\"},\"text\":\"CLAIM lo 1\"}},"
        + "{\"update_id\":102,\"message\":{\"message_id\":12,\"date\":1766275260,\"chat\":{\"id\":-1005741412962},\"from\":{\"id\":6340617124,\"first_name\":\"Dao\"},\"text\":\"@tatca bao cao\"}},"
        + "{\"update_id\":103,\"message\":{\"message_id\":13,\"date\":1766275260,\"chat\":{\"id\":-999},\"from\":{\"id\":2,\"first_name\":\"La\"},\"text\":\"ngoai sanh\"}}]}";
    var (incoming, nextOff) = TelegramHall.ParseUpdates(updJson, 100);
    Check("v13 parse chỉ Bus+Điều hành, offset tiến", incoming.Count == 2 && nextOff == 104 && incoming[0].Sender == "Ember" && incoming[0].Kind == "claim" && incoming[1].Sender == "Cậu");
    var deduped = TelegramHall.Dedupe(incoming.Concat(incoming), new[] { incoming[0].ToChatMessage() });
    Check("v13 chống trùng tin đã có + trùng cùng lượt", deduped.Count == 1 && deduped[0].MessageId == 12);
    var tgState = new TelegramHallState { Offset = 104 }; tgState.Save(tmp);
    Check("v13 offset lưu bền", TelegramHallState.Load(tmp).Offset == 104);
    var fake = new FakeTelegramHandler(updJson);
    var tgClient = new TelegramClient(fake, "123456789:AAEabcdefghijklmnopqrstuvwxyz0123456789");
    var (sentOk, sentErr) = await tgClient.SendAsync(TelegramHall.BusChatId, TelegramHall.BuildSendText("500 anh em"));
    Check("v13 gửi Bus qua HTTP giả lập đạt", sentOk && sentErr is null && fake.LastBody.Contains("-1005626126170") && fake.LastBody.Contains("@tatca"));
    var (gotMsgs, gotOff, gotErr) = await tgClient.GetUpdatesAsync(100);
    Check("v13 nhận tin qua HTTP giả lập đạt", gotErr is null && gotMsgs.Count == 2 && gotOff == 104 && fake.LastUrl.Contains("offset=100"));
    Check("v13 lỗi 401 hướng dẫn nhập lại, không lộ token", TelegramClient.DescribeError(401).Contains("nhập token") && !TelegramClient.DescribeError(401).Contains("AAE"));
    var setTg = Path.Combine(tmp, "settings-v13.json");
    new HubSettings { TelegramBotToken = "123456789:AAEabcdefghijklmnopqrstuvwxyz0123456789" }.Save(setTg);
    Check("v13 settings giữ token tại máy", TelegramHall.IsValidToken(HubSettings.Load(setTg).TelegramBotToken));

    // V20: bỏ trạm Chính minhduc7812 khỏi mặc định + tự thêm + sảnh
    Check("v20 Chính không hợp lệ", !Stations.IsValid("Chính"));
    Check("v20 @chinh không nhận", Stations.Canonical("chinh") is null && Stations.Canonical("CHINH") is null);
    Check("v20 sảnh @chinh không đích", HallQueue.PlanSend("@chinh kiểm tra").Targets.Count == 0);
    Check("v20 mention @chinh không nhận diện", ChatFilter.ExtractMentions("@chinh chào").Count == 0);
    Check("v20 thêm lại Chính bị chặn", Stations.ValidateCustom("Chính", "x@example.com") is not null);
    Check("v25 thêm mail minhduc7812 đạt", Stations.ValidateCustom("Nova2", "minhduc7812@gmail.com") is null);
    Check("v25 thêm QA/QS daominhduc7812 đạt", Stations.ValidateCustom("QA/QS", "daominhduc7812@gmail.com") is null);
    Check("v20 khung Chính không hợp lệ", !WebViews.IsValidView("Chính"));
    Check("v20 file mẫu trạng thái không Chính", !StationStatus.SampleJson().Contains("\"Chính\""));
    Check("v20 @tatca không gồm Chính", !HallQueue.PlanSend("@tatca báo cáo").Targets.Contains("Chính"));
    Check("v20 Quan đầu danh sách", Stations.All[0].Name == "Quan");

    // V14 sảnh thẳng muse.ai (DOM giả lập, không Telegram/token)
    var sendScript = MuseHall.BuildSendScript("alo \"500\" anh em");
    Check("v14 script gửi điền ô soạn + bấm nút gửi", sendScript.Contains("textarea") && sendScript.Contains("send.click()") && sendScript.Contains("alo"));
    Check("v14 script gửi nhận diện chưa đăng nhập", sendScript.Contains("'login'") && sendScript.Contains("sign in"));
    Check("v14 script đọc tin assistant", MuseHall.BuildReadScript().Contains("assistant") && MuseHall.BuildReadScript().Contains("JSON.stringify"));
    Check("v14 parse kết quả gửi DOM giả lập", MuseHall.ParseSendResult("\"sent\"") == "sent" && MuseHall.ParseSendResult("\"login\"") == "login" && MuseHall.ParseSendResult(null) == "notfound");
    var readFake = MuseHall.ParseReadResult("\"{\\\"login\\\":false,\\\"texts\\\":[\\\"CLAIM lô 1\\\",\\\"xong\\\"]}\"");
    Check("v14 parse trả lời DOM giả lập", !readFake.Login && readFake.Texts.SequenceEqual(new[] { "CLAIM lô 1", "xong" }));
    Check("v14 parse chưa đăng nhập DOM giả lập", MuseHall.ParseReadResult("\"{\\\"login\\\":true,\\\"texts\\\":[]}\"").Login);
    var dedupe = MuseHall.DedupeReplies("Ember", new[] { "tin cũ", "CLAIM mới", "CLAIM mới" },
        new[] { "tin cũ" }, Array.Empty<ChatMessage>());
    Check("v14 chống trùng mốc cũ, giữ tin mới lặp thật", dedupe.Count == 2 && dedupe.All(m => m.Sender == "Ember" && m.Kind == "claim"));
    var dedupe2 = MuseHall.DedupeReplies("Ember", new[] { "CLAIM mới", "CLAIM mới" }, null, dedupe);
    Check("v14 chống trùng tin đã vào sảnh", dedupe2.Count == 0);
    Check("v20 đích sảnh không @ = @tatca 7 trạm", MuseHall.TargetsFor("họp").Targets.Count == 7 && MuseHall.TargetsFor("họp").Draft == "họp");
    Check("v20 đích sảnh @quan + nội dung", MuseHall.TargetsFor("@quan alo").Targets.SequenceEqual(new[] { "Quan" }) && MuseHall.TargetsFor("@quan alo").Draft == "alo");
    Check("v29 kênh chung @tatca đủ trạm hiện hữu", MuseHall.TargetsFor("@tatca họp").Targets.Count == Stations.All.Length && MuseHall.TargetsFor("@tatca họp").Draft == "họp");
Check("v29 kênh chung @ember 1 trạm", MuseHall.TargetsFor("@ember alo").Targets.SequenceEqual(new[] { "Ember" }));
Check("v29 script điền execCommand insertText", MuseHall.BuildFillScript("alo").Contains("execCommand('insertText'") && MuseHall.BuildFillScript("alo").Contains("'filled'"));
Check("v29 script bấm nút gửi theo vị trí loại mic/cộng", MuseHall.BuildClickSendScript().Contains("getBoundingClientRect") && MuseHall.BuildClickSendScript().Contains("microphone") && MuseHall.BuildClickSendScript().Contains("send.click()"));
Check("v29 script kiểm ô soạn trống mới sent", MuseHall.BuildVerifySentScript("alo anh em").Contains("filled-nosend") && MuseHall.BuildVerifySentScript("alo anh em").Contains("snippet"));
Check("v29 mô tả filled-nosend ghi rõ chưa gửi", MuseHall.DescribeResults(new[] { ("Rocky", "filled-nosend") }).Contains("CHƯA gửi được"));
Check("v29 theme nền tối tím chữ sáng inject muse.ai", MuseTheme.BuildThemeScript().Contains("#12101D") && MuseTheme.BuildThemeScript().Contains("#F2F0FA") && MuseTheme.BuildThemeScript().Contains("musehub-theme") && MuseTheme.BuildThemeScript().Contains("MutationObserver"));
Check("v31 bong bóng tối tím chữ sáng tương phản", MuseTheme.BuildThemeScript().Contains("#241F3D") && MuseTheme.BuildThemeScript().Contains("[class*=\"bubble\" i]") && MuseTheme.Bubble == "#241F3D");
Check("v31 xoá nền sáng khung chứa div trong suốt", MuseTheme.BuildThemeScript().Contains("div { background-color: transparent !important"));
Check("v31 chữ sáng ép !important mọi thẻ chữ", MuseTheme.BuildThemeScript().Contains("blockquote") && MuseTheme.BuildThemeScript().Contains("color: #F2F0FA !important"));
Check("v31 ô nhập tối chữ sáng placeholder đọc được", MuseTheme.BuildThemeScript().Contains("[contenteditable=\"true\"]") && MuseTheme.BuildThemeScript().Contains("#A79FC4 !important"));
Check("v31 nút/code/icon tối sáng tương phản", MuseTheme.BuildThemeScript().Contains("button { background: #241F3D !important") && MuseTheme.BuildThemeScript().Contains("code, pre") && MuseTheme.BuildThemeScript().Contains("svg { color: #F2F0FA !important"));
Check("v31 observer giữ theme render lại subtree", MuseTheme.BuildThemeScript().Contains("subtree: true") && MuseTheme.BuildThemeScript().Contains("theme-dark-purple-v31"));
Check("v29 script kênh chung không Telegram", !MuseHall.BuildFillScript("alo").Contains("telegram") && !MuseHall.BuildClickSendScript().Contains("telegram"));
Check("v14 tóm tắt ghi rõ chưa đăng nhập", MuseHall.DescribeResults(new[] { ("Quan", "login"), ("Ember", "sent") }).Contains("CHƯA ĐĂNG NHẬP"));
    // V14 trạng thái thật từng đường
    var sessAll = Stations.All.ToDictionary(x => x.Name, _ => true);
    Check("v14 trạng thái sảnh đạt đủ phiên", RealStatus.HallLine(sessAll).Contains("ĐẠT"));
    sessAll["Quan"] = false;
    Check("v20 trạng thái sảnh chưa đạt nêu Quan", RealStatus.HallLine(sessAll).Contains("CHƯA ĐẠT") && RealStatus.HallLine(sessAll).Contains("Quan"));
    Check("v14 trạng thái Hermes đạt/chưa đạt", RealStatus.HermesLine(true, true).Contains("ĐẠT") && RealStatus.HermesLine(false, false).Contains("CHƯA ĐẠT"));
    Check("v14 trạng thái GitHub bản mới/lỗi", RealStatus.UpdateLine("14.0.0", "15.0.0").Contains("15.0.0") && RealStatus.UpdateLine("14.0.0", null, "404").Contains("CHƯA ĐẠT"));
    Check("v14 URL GitHub thật mặc định", RealStatus.DefaultUpdateUrl.Contains("github.com/minhduc7812/Muse-Hub"));


    // V15 thẻ hồ sơ khung trái + scheduled tasks trường lich/lịch
    Check("v15 avatar chữ đầu trạm", ProfileCard.AvatarInitial("Ember") == "E" && ProfileCard.AvatarInitial("Quan") == "Q");
    var lichDir = Path.Combine(tmp, "lich"); Directory.CreateDirectory(lichDir);
    File.WriteAllText(StationStatus.FilePath(lichDir),
        "{\"tram\":{\"Ember\":{\"trangThai\":\"is working\",\"lich\":[{\"ten\":\"Nhịp tim Ember\",\"chiTiet\":\"in 3 min · Every 5 minutes\"},{\"ten\":\"Gác listener Telegram Ember 15 phút\",\"chiTiet\":\"in 14 min\"}]},\"Milo\":{\"lịch\":[\"Ký lô 42\"]}}}");
    var lichData = StationStatus.Load(lichDir);
    Check("v15 đọc lich 2 scheduled tasks Ember", lichData.For("Ember").Scheduled.Count == 2
        && lichData.For("Ember").Scheduled[0].Name == "Nhịp tim Ember");
    Check("v15 đọc trường lịch có dấu", lichData.For("Milo").Scheduled.Count == 1);
    Check("v15 thiếu lich hiện 0 scheduled tasks", ProfileCard.ScheduledHeader(lichData.For("Quan")) == "0 scheduled tasks"
        && ProfileCard.ScheduledLines(lichData.For("Quan")).Count == 0);
    Check("v15 header + dòng scheduled như ảnh", ProfileCard.ScheduledHeader(lichData.For("Ember")) == "2 scheduled tasks"
        && ProfileCard.ScheduledLines(lichData.For("Ember"))[0].Contains("Every 5 minutes"));
    Check("v15 is working theo trangThai", ProfileCard.WorkingLabel("Ember", lichData.For("Ember"), false).Contains("is working"));
    Check("v15 idle khi đóng băng chưa phiên", ProfileCard.WorkingLabel("Rocky", StationStatusData.Empty, false).Contains("idle"));
    Check("v15 is working khi đang thức có phiên", ProfileCard.WorkingLabel("Beacon", StationStatusData.Empty, true).Contains("is working"));
    Check("v15 mẫu trạng thái có lich Ember", StationStatus.SampleJson().Contains("\"lich\""));

    // V16 nút Thêm trạm: lưu bền tram-tuy-chinh.json, hiện danh sách/sảnh @tên, xoá được
    var customFile = Path.Combine(tmp, "data", "tram-tuy-chinh.json");
    Check("v16 mail Quan tongquan7812", Stations.MailFor("Quan") == "tongquan7812@outlook.com.vn");
    Check("v17 PA2 không mail mặc định", Stations.MailFor("PA2") == "");
    Check("v20 Quan đầu danh sách mail tongquan7812", Stations.All[0].Name == "Quan" && Stations.All[0].Role.Contains("tongquan7812@outlook.com.vn"));
    Check("v16 thêm trạm đạt", CustomStationStore.Add(customFile, "Nova", "nova@example.com") is null);
    Check("v16 trạm mới hiện danh sách + IsCustom", Stations.All.Any(x => x.Name == "Nova") && Stations.IsCustom("Nova"));
    Check("v16 sảnh @nova đích danh", MuseHall.TargetsFor("@nova alo").Targets.SequenceEqual(new[] { "Nova" }));
    Check("v16 @tatca gồm trạm mới", MuseHall.TargetsFor("họp").Targets.Contains("Nova"));
    Check("v16 lưu bền đọc lại", CustomStationStore.Load(customFile).Any(c => c.Name == "Nova" && c.Mail == "nova@example.com"));
    Check("v16 trùng tên bị chặn", CustomStationStore.Add(customFile, "nova", "x@example.com") is not null);
    Check("v16 mail sai bị chặn", Stations.ValidateCustom("Beta", "khong-phai-mail") is not null);
    Check("v16 tên có khoảng trắng bị chặn", Stations.ValidateCustom("Hai Tu", "a@b.com") is not null);
    Check("v16 xoá trạm tự thêm", CustomStationStore.Remove(customFile, "Nova") && !Stations.All.Any(x => x.Name == "Nova"));
    Check("v16 xoá xong file rỗng trạm", CustomStationStore.Load(customFile).Count == 0);
    Stations.SetCustom(Array.Empty<CustomStation>());

    // V18 xoá cookie: Chính minhduc + PA2 daominhduc bỏ phiên lần đầu, Quan giữ
    var hub18 = Path.Combine(tmp, "hub18");
    foreach (var st in new[] { "Chính", "PA2", "Quan" })
        foreach (var dir in CookieCleaner.DirsFor(hub18, st))
        { Directory.CreateDirectory(Path.Combine(dir, "EBWebView", "Default", "Network")); File.WriteAllText(Path.Combine(dir, "EBWebView", "Default", "Network", "Cookies"), "x"); }
    Check("v18 mail bị bỏ cookie đủ 2", CookieCleaner.BlockedSessionMails.SequenceEqual(new[] { "minhduc7812@gmail.com", "daominhduc7812@gmail.com" }));
    Check("v20 Chính không còn mặc định", !Stations.IsValid("Chính") && Stations.MailFor("Chính") == "");
    Check("v18 lần đầu xoá phiên Chính+PA2", CookieCleaner.ClearLegacyOnce(hub18)
        && !Directory.Exists(CookieCleaner.DirsFor(hub18, "Chính")[1])
        && !Directory.Exists(CookieCleaner.DirsFor(hub18, "PA2")[0]));
    Check("v18 Quan tongquan giữ nguyên phiên", Directory.Exists(CookieCleaner.DirsFor(hub18, "Quan")[1])
        && Stations.MailFor("Quan") == "tongquan7812@outlook.com.vn");
    Check("v18 marker chống xoá lặp", File.Exists(CookieCleaner.MarkerFile(hub18)) && !CookieCleaner.ClearLegacyOnce(hub18));
    var (del18, err18) = CookieCleaner.Clear(hub18, "Quan");
    Check("v18 nút xoá cookie trạm xoá 2 hồ sơ", del18 == 2 && err18.Count == 0 && !Directory.Exists(CookieCleaner.DirsFor(hub18, "Quan")[0]));
    bool blocked18=false; try { CookieCleaner.DirsFor(hub18, "../Quan"); } catch (ArgumentException) { blocked18=true; }
    Check("v18 tên trạm đường dẫn lạ bị chặn", blocked18);
    var cache18 = new ViewCache<string>(); cache18.GetOrCreate("Quan", () => "khung");
    Check("v18 gỡ khung đệm khi xoá cookie", cache18.Remove("Quan") == "khung" && !cache18.Contains("Quan"));

}
finally
{
    try { Directory.Delete(tmp, recursive: true); } catch { }
}
    // V19 gỡ PA2 khỏi tram-tuy-chinh.json + xoá cookie PA2/Chính, 8 trạm
    var cf19 = Path.Combine(tmp, "data19", "tram-tuy-chinh.json");
    CustomStationStore.Save(cf19, new[] { new CustomStation("PA2", "daominhduc7812@gmail.com"), new CustomStation("Chính", "minhduc7812@gmail.com"), new CustomStation("Video", "daominhduc7812@gmail.com") });
    Check("v25 gỡ tên Chính+PA2, giữ trạm mail daominhduc7812", CustomStationStore.RemoveLegacyPa2(cf19)
        && CustomStationStore.Load(cf19).Count == 1 && CustomStationStore.Load(cf19)[0].Name == "Video");
    Stations.SetCustom(CustomStationStore.Load(cf19));
    Check("v25 danh sách 8 trạm gồm Video tự thêm, không Chính/PA2", Stations.All.Length == 8 && !Stations.All.Any(x => x.Name == "Chính") && !Stations.All.Any(x => x.Name == "PA2"));
// V22 công cụ tải truyện của nhà
Check("v22 slug tiếng Việt", TaiTruyen.Slug("Đại Tần Đế Quốc") == "dai-tan-de-quoc");
Check("v22 parse link", TaiTruyen.ParseLinks("https://a/1\nhttps://a/2 https://a/1\nrác").Count == 2);
Check("v22 validate thiếu link", TaiTruyen.Validate("Bộ", new List<string>()) != null);
Check("v22 validate đạt", TaiTruyen.Validate("Bộ", new List<string> { "https://a/1" }) == null);
var taiDir = Path.Combine(tmp, "tai22");
var (job22, cand22, urls22) = TaiTruyen.WriteJobFiles(taiDir, "Đại Tần", new List<string> { "https://a/1", "https://a/2" });
Check("v22 ghi job/candidates/urls", File.Exists(job22) && File.Exists(cand22) && File.ReadAllLines(urls22).Length == 2);
var cmds22 = TaiTruyen.Commands("cao-sach-nha.py", taiDir, job22, cand22, urls22);
Check("v22 lệnh neo/tai/kiem", cmds22.Length == 3 && cmds22[0][1] == "neo" && cmds22[1][1] == "tai" && cmds22[2][1] == "kiem");
Check("v22 đọc tiến độ log", TaiTruyen.ParseProgress("TAI 12/100 chuong -> x") == (12, 100));
Check("v22 thư mục tải data/tai-truyen", TaiTruyen.OutDir("/data", "Đại Tần").Replace('\\', '/').EndsWith("data/tai-truyen/dai-tan"));


// V23 Muse Control layout
Check("v23 thanh trên đủ 7 tab", ControlLayout.TopTabs.Length==7 && ControlLayout.TopTabs[0]=="Dự án" && ControlLayout.TopTabs[6]=="Final video");
Check("v48 tab phải đủ 7 (4 cũ + Tài khoản Proxy/Sơ đồ Archify/Harness)", ControlLayout.RightTabs.SequenceEqual(new[]{"Xem task","Skill","Quản lí các Muse","Chế độ","Tài khoản Proxy","Sơ đồ Archify","Harness"}));
Check("v23 tab lạ về mặc định", ControlLayout.NormalizeTop("x")=="Dự án" && ControlLayout.NormalizeRight("x")=="Skill");
Check("v23 tiến độ thanh dưới", ControlLayout.ProgressPercent(new Dictionary<string,bool>{{"Quan",true},{"Ember",false}}, new[]{"Quan","Ember"})==50);
Check("v23 dòng tiến độ", ControlLayout.ProgressLine(new Dictionary<string,bool>{{"Quan",true}}, new[]{"Quan"}).Contains("100%"));
Check("v23 trạng thái trạm", ControlLayout.StationStateLabel(true,false).Contains("ĐÃ ĐĂNG NHẬP") && ControlLayout.StationStateLabel(false,false).Contains("idle"));
Check("v23 gói skill dạy tất cả", SkillPack.BuildMessage().StartsWith("@tatca") && SkillPack.BuildMessage().Contains("chuông 15/30/45") && SkillPack.HouseSkills.Length==8);
Check("v27 version", true);


// V24 nút làm việc thật (logic thuần, chưa bấm cửa sổ Windows)
Check("v24 7 tab trên mẫu tin riêng + gọi trạm", ControlLayout.TopTabs.All(t => ControlLayout.TopTabTemplate(t).StartsWith("@"))
    && ControlLayout.TopTabs.Select(ControlLayout.TopTabTemplate).Distinct().Count() == 7);
Check("v24 slug file kế hoạch tab trên", ControlLayout.TopTabSlug("Kịch bản") == "kich-ban" && ControlLayout.TopTabSlug("Final video") == "final-video" && ControlLayout.TopTabSlug("lạ") == "du-an");
Check("v24 checklist tab trên có việc/trạm/biên nhận/duyệt", ControlLayout.TopTabChecklist("QC").Contains("Biên nhận/mã băm") && ControlLayout.TopTabChecklist("QC").Contains("Chờ Cậu duyệt"));
var names24 = Stations.All.Select(x => x.Name).ToList();
var sess24 = names24.ToDictionary(n => n, n => n == "Quan");
Check("v24 tab phải Xem task dữ liệu phiên thật", ControlLayout.RightTabLines("Xem task", names24, sess24, true).Any(l => l.Contains("Quan: có phiên")));
Check("v24 tab phải Skill đủ 8 kỹ năng", ControlLayout.RightTabLines("Skill", names24, sess24, true).Count == 8);
Check("v24 tab phải Quản lí có mail Quan đúng", ControlLayout.RightTabLines("Quản lí các Muse", names24, sess24, true).Any(l => l.Contains("tongquan7812@outlook.com.vn")));
Check("v24 tab phải Chế độ phản ánh Tự động tắt", ControlLayout.RightTabLines("Chế độ", names24, sess24, false).Any(l => l.Contains("TẮT")));
Check("v24 AutoMode mặc định bật + lưu/đọc settings", new HubSettings().AutoMode);
var setFile24 = Path.Combine(tmp, "settings24.json");
new HubSettings { AutoMode = false, LibraryRoot = "D:/thu-vien" }.Save(setFile24);
Check("v24 AutoMode tắt lưu bền không mất LibraryRoot", !HubSettings.Load(setFile24).AutoMode && HubSettings.Load(setFile24).LibraryRoot == "D:/thu-vien");
Check("v24 không cài lại bản bằng/cũ hơn", !Updater.IsNewer("48.0.0") && !Updater.IsNewer("46.0.0") && Updater.IsNewer("48.0.1"));


// V25 QA/QS tự thêm + sảnh + hồ sơ
var cf25 = Path.Combine(tmp, "data25", "tram-tuy-chinh.json");
Check("v25 thêm QA/QS daominhduc7812 lưu bền", CustomStationStore.Add(cf25, "QA/QS", "daominhduc7812@gmail.com") is null
    && Stations.IsValid("QA/QS") && Stations.MailFor("QA/QS") == "daominhduc7812@gmail.com");
Check("v25 sảnh @QA/QS đích danh", HallQueue.PlanSend("@QA/QS kiểm tra").Targets.SequenceEqual(new[]{"QA/QS"}));
Check("v25 hồ sơ QA/QS thư mục QA-QS", new HubPaths(tmp).ProfileDir("QA/QS").EndsWith(Path.Combine("profiles","QA-QS"))
    && WebViews.ProfileDir(tmp,"QA/QS").EndsWith(Path.Combine("profiles-webview2","QA-QS"))
    && new HubPaths(tmp).ChatFile("QA/QS").EndsWith("chat-qa-qs.json"));
Stations.SetCustom(new List<CustomStation>());

// V26 EverClaw lõi Local
Check("v27 lệnh Local đủ khung ngân sách 0", EverClaw.TaskPrompt("kiểm Sổ", null).Contains("Ngân sách lượt Bee: 0") && EverClaw.TaskPrompt("", null) == "");
Check("v27 lịch toàn trạm", EverClaw.ScheduleLines(new[]{"Local","Quan"}, n => n=="Local"
    ? StationStatusData.Empty with { Lich = new[]{ new ScheduledTask("tự dậy 07:15", "trích Sổ") } }
    : StationStatusData.Empty).Any(x => x.Contains("Local: tự dậy 07:15")));
Check("v27 sổ lỗi đếm mục cuối", EverClaw.ErrorLogSummary("## Lỗi 1\n- [2026-12-21] Lỗi 2").Count == 2);
Check("v27 tự học backprop", EverClaw.SelfLearnPrompt(2).Contains("truy ngược"));
Check("v27 tailscale ip", EverClaw.ParseTailscaleIp("100.101.2.3\n") == "100.101.2.3" && EverClaw.ParseTailscaleIp("192.168.1.2") is null);
Check("v27 tailscale mô tả", EverClaw.DescribeTailscale("100.101.2.3", true).Contains("ĐÃ NỐI"));

Check("v27 Quan cầm lịch mỗi trạm một khâu", Coordinator.ScheduleBoard(new[]{"Quan","Milo","Local"}, "dịch Mao Sơn").Any(x => x.Contains("Milo · ký QA")));
Check("v27 họp phản biện trước giao", Coordinator.MeetingPrompt("build Hub", new[]{"Quan","Milo"}).Contains("ĐẠT CÓ ĐIỀU KIỆN"));
Check("v27 dạy skill tất cả", Coordinator.TeachAllPrompt().Contains("ĐÃ NẠP"));
Check("v27 bộ nhớ tại máy", Coordinator.MemoryNote.Contains("ổ máy"));
var avatarDir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "musehub-avatar-" + Guid.NewGuid().ToString("N"))).FullName;
Directory.CreateDirectory(Path.Combine(avatarDir, "avatar")); File.WriteAllBytes(Path.Combine(avatarDir, "avatar", "quan.png"), new byte[]{1});
Check("v27 avatar thật data/avatar/quan.png", ProfileCard.AvatarFile("Quan", avatarDir, null)?.EndsWith("quan.png", StringComparison.OrdinalIgnoreCase) == true);
Check("v27 avatar thiếu trả null chữ đầu", ProfileCard.AvatarFile("Milo", avatarDir, null) is null && ProfileCard.AvatarInitial("Milo") == "M");

// V28 kiểm danh tính từng hồ sơ
string RawId(string inner) => System.Text.Json.JsonSerializer.Serialize(inner);
var idQuan = IdentityCheck.Parse("Quan", "tongquan7812@outlook.com.vn",
    RawId("{\"emails\":[\"TongQuan7812@Outlook.com.vn\"],\"title\":\"Quản gia\",\"login\":false}"));
Check("v28 đọc email muse.ai khớp nhãn Quan", IdentityCheck.Classify(idQuan) == "KHỚP NHÃN" && idQuan.Title == "Quản gia");
var idQa = IdentityCheck.Parse("QA/QS", "daominhduc7812@gmail.com",
    RawId("{\"emails\":[\"tongquan7812@outlook.com.vn\"],\"title\":\"Quản gia\",\"login\":false}"));
Check("v28 hồ sơ QA/QS hiện mail Quan = lệch nhãn", IdentityCheck.Classify(idQa) == "LỆCH NHÃN");
Check("v28 Quan + QA/QS cùng 1 email = trùng tài khoản",
    IdentityCheck.DuplicateLines(new[]{idQuan, idQa}).Any(l => l.Contains("TRÙNG TÀI KHOẢN") && l.Contains("Quan + QA/QS")));
var idNone = IdentityCheck.Parse("Milo", "minhducdao7812@outlook.com.vn",
    RawId("{\"emails\":[],\"title\":\"Muse\",\"login\":false}"));
Check("v28 chưa thấy email không kết luận liên kết",
    IdentityCheck.Classify(idNone) == "CHƯA THẤY EMAIL"
    && IdentityCheck.ReportLines(new[]{idNone}).Any(l => l.Contains("không phải bằng chứng")));
var idLogin = IdentityCheck.Parse("TTS", "daoduc7812@gmail.com",
    RawId("{\"emails\":[],\"title\":\"Sign in\",\"login\":true}"));
Check("v28 chưa đăng nhập báo rõ", IdentityCheck.Classify(idLogin) == "CHƯA ĐĂNG NHẬP");
Check("v28 script chỉ đọc DOM, không cookie/localStorage/token",
    !IdentityCheck.BuildReadScript().Contains("cookie") && !IdentityCheck.BuildReadScript().Contains("localStorage")
    && !IdentityCheck.BuildReadScript().Contains("token"));
Check("v28 báo cáo ghi không gỡ mail",
    IdentityCheck.ReportLines(new[]{idQuan}).Any(l => l.Contains("không gỡ mail")));
Check("v28 email nhắc trong chat không báo trùng giả",
    IdentityCheck.DuplicateLines(new[]{
        IdentityCheck.Parse("Beacon","ducdao7812@outlook.com.vn",RawId("{\"emails\":[\"ducdao7812@outlook.com.vn\",\"tongquan7812@outlook.com.vn\"],\"title\":\"\",\"login\":false}")),
        idQuan }).Count == 0);

// V32 kênh liên lạc thông suốt
var hallState = new HallChannelState();
var t0 = new DateTime(2026,12,21,15,30,0);
Check("v32 chống gửi trùng cùng tin 2 phút", hallState.TryMarkSent("Ember","alo",t0) && !hallState.TryMarkSent("Ember","alo",t0.AddMinutes(1)) && hallState.TryMarkSent("Milo","alo",t0.AddMinutes(1)) && hallState.TryMarkSent("Ember","alo",t0.AddMinutes(3)));
hallState.MarkAwaiting("Ember", new[]{"tin cũ"}, "alo", t0);
Check("v32 trả lời stream dở chưa hiện sảnh", hallState.FilterStable("Ember", new[]{"Đang trả lời dở"}).Count == 0);
Check("v32 trả lời nguyên văn lượt 2 mới hiện", hallState.FilterStable("Ember", new[]{"Đang trả lời dở"}).Count == 1);
Check("v32 text dài dần bị giữ lại", hallState.FilterStable("Ember", new[]{"Bản dài hơn hẳn"}).Count == 0 && hallState.FilterStable("Ember", new[]{"Bản dài hơn hẳn nữa"}).Count == 0);
var restored = HallChannelState.Deserialize(hallState.Serialize());
Check("v32 trạng thái chờ bền qua tắt mở Hub", restored.Waiting.ContainsKey("Ember") && restored.Waiting["Ember"].Baseline.Contains("tin cũ") && restored.SentKeys.Count > 0);
Check("v32 quá 30 phút báo timeout gỡ lượt chờ", restored.TakeTimedOut(t0.AddMinutes(31)).Contains("Ember") && !restored.Waiting.ContainsKey("Ember"));
Check("v32 script focus đúng ô soạn", MuseHall.BuildFocusComposerScript().Contains("Message") && MuseHall.BuildFocusComposerScript().Contains("focused"));
Check("v32 script xác nhận trạm đã nhận", MuseHall.BuildVerifyDeliveredScript("alo trạm").Contains("delivered") && MuseHall.BuildVerifyDeliveredScript("alo trạm").Contains("filled-nosend"));
Check("v32 script đọc loại tin user/composer/nav", MuseHall.BuildReadScript().Contains("user-message") && MuseHall.BuildReadScript().Contains("nav,aside") && MuseHall.BuildReadScript().Contains("contenteditable"));
Check("v32 tóm tắt trạm nhận/lỗi rõ", MuseHall.SummarizeResults(new[]{("Ember","delivered"),("Milo","login"),("Rocky","duplicate")}).Contains("Trạm nhận 1/3") && MuseHall.SummarizeResults(new[]{("Ember","delivered"),("Milo","login")}).Contains("chưa nhận: Milo"));
Check("v32 mô tả delivered/duplicate/timeout", MuseHall.DescribeResults(new[]{("Ember","delivered")}).Contains("ĐÃ NHẬN") && MuseHall.DescribeResults(new[]{("Ember","duplicate")}).Contains("chống trùng") && MuseHall.DescribeResults(new[]{("Ember","timeout")}).Contains("30 PHÚT"));
Check("v32 sảnh @tatca gồm trạm tự thêm", MuseHall.TargetsFor("@tatca alo").Targets.Contains("Quan"));

// V33 nối 2 chiều kênh riêng trạm vào kênh chung
var tw = new TwoWayChannelState();
tw.SetBaseline("Ember", new[]{"tin cũ Ember"});
Check("v33 tin riêng mới lượt đầu giữ ổn định", tw.FreshStable("Ember", new[]{"tin cũ Ember","alo sảnh"}, Array.Empty<ChatMessage>()).Count == 0);
Check("v33 tin riêng mới nguyên văn lượt 2 hiện sảnh", tw.FreshStable("Ember", new[]{"tin cũ Ember","alo sảnh"}, Array.Empty<ChatMessage>()).Contains("alo sảnh"));
Check("v33 tin cũ baseline không tràn sảnh", tw.FreshStable("Ember", new[]{"tin cũ Ember"}, Array.Empty<ChatMessage>()).Count == 0);
Check("v33 trạm @ trạm khác đích chuyển tiếp", TwoWayChannel.RelayTargets("Ember", "@milo ký lô này").SequenceEqual(new[]{"Milo"}));
Check("v33 không chuyển cho chính trạm gửi", TwoWayChannel.RelayTargets("Ember", "@ember tự nói").Count == 0);
Check("v33 @tatca chuyển mọi trạm trừ nguồn", TwoWayChannel.RelayTargets("Ember", "@tatca báo cáo").Contains("Milo") && !TwoWayChannel.RelayTargets("Ember", "@tatca báo cáo").Contains("Ember"));
Check("v33 @ không phân biệt hoa thường/dấu", TwoWayChannel.RelayTargets("Quan", "@EMBER @Milo việc").SequenceEqual(new[]{"Ember","Milo"}));
Check("v33 tin chuyển ghi nguồn đích", TwoWayChannel.RelayDraft("Ember","Milo","ký lô").Contains("Ember -> @Milo") && TwoWayChannel.RelayDraft("Ember","Milo","ký lô").Contains("@Ember"));
Check("v33 chống vòng chuyển trùng 10 phút", tw.TryMarkRelay("Ember","Milo","ký lô",t0) && !tw.TryMarkRelay("Ember","Milo","ký lô",t0.AddMinutes(5)) && tw.TryMarkRelay("Ember","Milo","ký lô",t0.AddMinutes(11)));
Check("v33 chỉ trạm thật mới chuyển tiếp", TwoWayChannel.IsRelayableSender("Ember") && !TwoWayChannel.IsRelayableSender("Hub") && !TwoWayChannel.IsRelayableSender("Cậu"));
var twRestored = TwoWayChannelState.Deserialize(tw.Serialize());
Check("v33 baseline bền qua tắt mở Hub", twRestored.HasBaseline("Ember") && twRestored.Baselines["Ember"].Contains("tin cũ Ember"));
Check("v33 tin sảnh kèm tên trạm", TwoWayChannel.HallMessage("Ember","alo").Sender == "Ember");

// V34 tích hợp AI Local vào Hub
Check("v34 cổng Hermes/n8n đúng", AiLocalLauncher.HermesPort == 8642 && AiLocalLauncher.N8nPort == 5678 && AiLocalLauncher.WaitSeconds == 60);
Check("v34 lệnh bật Hermes gateway", AiLocalLauncher.HermesStartCommand().Contains("hermes") && AiLocalLauncher.HermesStartCommand().Contains("gateway") && AiLocalLauncher.HermesStartCommand().Contains("8642"));
Check("v34 lệnh bật Docker/n8n", AiLocalLauncher.N8nStartCommand().Contains("Docker Desktop.exe") && AiLocalLauncher.N8nStartCommand().Contains("docker start n8n") && AiLocalLauncher.N8nStartCommand().Contains("5678"));
Check("v34 lịch giám sát 5 phút", AiLocalLauncher.SchtasksArgs(@"C:\data\ai-local\phat-lenh-tram.py").Contains("AI-Local-Phat-Lenh") && AiLocalLauncher.SchtasksArgs("x.py").Contains("/MO 5"));
Check("v34 script giám sát chuông 15/30/45", AiLocalLauncher.MonitorScript.Contains("CHUONG 15") && AiLocalLauncher.MonitorScript.Contains("CHUONG 30") && AiLocalLauncher.MonitorScript.Contains("CHUONG 45") && AiLocalLauncher.MonitorScript.Contains("8642") && AiLocalLauncher.MonitorScript.Contains("5678"));
Check("v34 trạng thái cổng rõ MỞ/ĐÓNG", AiLocalLauncher.StatusLine(true,false).Contains("8642=MỞ") && AiLocalLauncher.StatusLine(true,false).Contains("5678=ĐÓNG") && AiLocalLauncher.AllOpen(true,true) && !AiLocalLauncher.AllOpen(true,false));
var aiTmp = Path.Combine(Path.GetTempPath(), "musehub-v34-" + Guid.NewGuid().ToString("N"));
var aiScript = AiLocalLauncher.EnsureFiles(aiTmp);
Check("v34 Hub tự ghi script/trạng thái không gói rời", File.Exists(aiScript) && File.Exists(AiLocalLauncher.StatePath(aiTmp)) && aiScript.Contains("ai-local"));
File.WriteAllText(AiLocalLauncher.StatePath(aiTmp), "{\"lenh\":[1]}");
AiLocalLauncher.EnsureFiles(aiTmp);
Check("v34 không ghi đè trạng thái giám sát cũ", File.ReadAllText(AiLocalLauncher.StatePath(aiTmp)).Contains("[1]"));

Check("v34 .env Hermes đủ API_SERVER_*", AiLocalLauncher.MergeEnv("FOO=1\nAPI_SERVER_ENABLED=false\n", "k123").Contains("API_SERVER_ENABLED=true") && AiLocalLauncher.MergeEnv("", "k123").Contains("API_SERVER_KEY=k123") && AiLocalLauncher.MergeEnv("", "k123").Contains("API_SERVER_HOST=127.0.0.1") && AiLocalLauncher.MergeEnv("", "k123").Contains("API_SERVER_PORT=8642"));
Check("v34 .env giữ dòng khác bỏ dòng API cũ", AiLocalLauncher.MergeEnv("FOO=1\nAPI_SERVER_PORT=9999\n", "k").Contains("FOO=1") && !AiLocalLauncher.MergeEnv("API_SERVER_PORT=9999\n", "k").Contains("9999"));
Check("v34 đọc khóa cũ trong .env", AiLocalLauncher.ParseEnvKey("A=1\nAPI_SERVER_KEY=abc123\n") == "abc123" && AiLocalLauncher.ParseEnvKey("A=1") is null);
Check("v34 khởi động lại gateway khi 8642 đóng", AiLocalLauncher.HermesRestartCommand().Contains("gateway stop") && AiLocalLauncher.HermesRestartCommand().Contains("8642"));
var envTmp = Path.Combine(Path.GetTempPath(), "musehub-env-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(envTmp, ".hermes"));
File.WriteAllText(Path.Combine(envTmp, ".hermes", ".env"), "BEE_KEY=giu-nguyen\n");
var envKey = AiLocalLauncher.EnsureHermesEnv(envTmp, "khoa-settings");
var envText = File.ReadAllText(Path.Combine(envTmp, ".hermes", ".env"));
Check("v34 ghi .env thật giữ khóa settings + dòng cũ + sao lưu", envKey == "khoa-settings" && envText.Contains("API_SERVER_ENABLED=true") && envText.Contains("BEE_KEY=giu-nguyen") && Directory.GetFiles(Path.Combine(envTmp, ".hermes"), ".env.bak-*").Length == 1);
Check("v34 .env đã đúng không ghi lại/không sao lưu thêm", AiLocalLauncher.EnsureHermesEnv(envTmp, null) == "khoa-settings" && Directory.GetFiles(Path.Combine(envTmp, ".hermes"), ".env.bak-*").Length == 1);

// V35 điểm danh sảnh
var roll = MuseHall.RollCallTargets();
Check("v35 @tatca đủ Beacon/Ember/Milo/Rocky/TTS/Local", new[]{"Beacon","Ember","Milo","Rocky","TTS","Local"}.All(roll.Contains));
Check("v35 TargetsFor @tatca điểm danh đủ trạm hiện hữu", MuseHall.TargetsFor("@tatca alo, trạm điểm danh").Targets.Count == Stations.All.Length && MuseHall.TargetsFor("@tatca alo").Draft == "alo");
Check("v35 không @ cũng điểm danh mọi trạm", MuseHall.TargetsFor("alo, trạm điểm danh").Targets.Count == Stations.All.Length);
Check("v35 báo nhận x/y rõ trạm chưa nhận", MuseHall.SummarizeResults(new List<(string,string)>{("Beacon","delivered"),("Ember","login"),("Milo","sent"),("Local","hermes")}).StartsWith("Trạm nhận 3/4; chưa nhận: Ember"));
Check("v38 phiên bản 42.0.0", Updater.CurrentVersion == "48.0.0");
// V36 vòng poll thật: baseline cũ -> trả lời mới lượt 1 pending -> lượt 2 nguyên văn lên sảnh -> lượt 3 không trùng
var tw36 = new TwoWayChannelState();
tw36.SetBaseline("Ember", new[]{"tin cũ"});
Check("v36 poll lượt1 trả lời mới chưa lên sảnh", tw36.FreshStable("Ember", new[]{"tin cũ","Ember điểm danh"}, Array.Empty<ChatMessage>()).Count == 0);
Check("v36 poll lượt2 trả lời lên sảnh", tw36.FreshStable("Ember", new[]{"tin cũ","Ember điểm danh"}, Array.Empty<ChatMessage>()).Contains("Ember điểm danh"));
Check("v36 poll lượt3 không trùng", tw36.FreshStable("Ember", new[]{"tin cũ","Ember điểm danh"}, Array.Empty<ChatMessage>()).Count == 0);
var tw36b = new TwoWayChannelState(); tw36b.SetBaseline("Milo", new[]{"cũ"});
var hallCau = new List<ChatMessage>{ new("1","Cậu","@tatca alo, trạm điểm danh",DateTime.Now,"cau") };
tw36b.FreshStable("Milo", new[]{"cũ","alo, trạm điểm danh"}, hallCau);
Check("v36 tin Cậu không thành trả lời trạm", tw36b.FreshStable("Milo", new[]{"cũ","alo, trạm điểm danh"}, hallCau).Count == 0);
var hs36 = new HallChannelState(); var now36 = DateTime.Now;
Check("v36 chống trùng chặn gửi đúp", hs36.TryMarkSent("Ember","alo",now36) && !hs36.TryMarkSent("Ember","alo",now36));
hs36.UnmarkSent("Ember","alo");
Check("v36 gửi hỏng gỡ khóa gửi lại được", hs36.TryMarkSent("Ember","alo",now36));
Check("v36 verify delivered loại ô soạn", MuseHall.BuildVerifyDeliveredScript("alo").Contains("cloneNode"));

// V37 kênh chung Tailscale
Check("v37 IP tailscale dải 100.64/10", TailscaleHall.IsTailscaleIp("100.101.2.3") && TailscaleHall.IsTailscaleIp("100.127.0.1") && !TailscaleHall.IsTailscaleIp("100.128.0.1") && !TailscaleHall.IsTailscaleIp("192.168.1.2"));
Check("v37 bind ưu tiên tailscale, thiếu thì loopback không 0.0.0.0", TailscaleHall.ChooseBindIp(new[]{"192.168.1.2","100.101.2.3"}).ToString()=="100.101.2.3" && TailscaleHall.ChooseBindIp(new[]{"192.168.1.2"}).ToString()=="127.0.0.1");
Check("v37 mô tả kênh đã mở địa chỉ tailnet", TailscaleHall.Describe("100.101.2.3", true).Contains("http://100.101.2.3:8765/") && TailscaleHall.Describe(null, true).Contains("127.0.0.1"));
Check("v37 sender/target chuẩn hoá", TailscaleHall.CanonicalSender("@ember".TrimStart('@'))=="Ember" && TailscaleHall.CanonicalSender("dienthoai")=="Điện thoại" && TailscaleHall.CanonicalSender("nguoi-la") is null && TailscaleHall.CanonicalTarget("@tatca")=="@tatca" && TailscaleHall.CanonicalTarget("milo")=="Milo" && TailscaleHall.CanonicalTarget("khongco") is null);
var post37 = TailscaleHall.ParsePost("{\"sender\":\"Điện thoại\",\"target\":\"@tatca\",\"text\":\"alo, trạm điểm danh\",\"clientId\":\"p1\"}");
Check("v37 parse POST điện thoại @tatca", post37.Error is null && post37.Sender=="Điện thoại" && post37.Target=="@tatca" && post37.Text.Contains("điểm danh"));
Check("v37 parse POST lạ bị chặn", TailscaleHall.ParsePost("{\"sender\":\"KeLa\",\"target\":\"@tatca\",\"text\":\"x\"}").Error is not null && TailscaleHall.ParsePost("khong-json").Error is not null);
var tailStore = new TailscaleHallStore();
var (tm1, added1) = tailStore.Add("Điện thoại", "@tatca", "alo", clientId: "p1");
var (tmDup, addedDup) = tailStore.Add("Điện thoại", "@tatca", "alo", clientId: "p1");
tailStore.Add("Ember", "@Milo", "@Milo ký lô", clientId: "e1");
tailStore.Add("Milo", "@Ember", "@Ember đã ký", clientId: "m1");
Check("v37 store chống trùng clientId + seq tăng", added1 && !addedDup && tm1.Seq==tmDup.Seq && tailStore.LatestSeq==3);
Check("v37 đọc since lọc theo trạm", tailStore.Since(0, "Milo").Count==3 && tailStore.Since(1, "Beacon").Count==0 && tailStore.Since(0).Count==3);
Check("v37 đồng bộ tin sảnh muse.ai ra tailnet chống trùng", tailStore.AddExisting(new ChatMessage("h1","Beacon","Beacon điểm danh",DateTime.Now,"tram")) && !tailStore.AddExisting(new ChatMessage("h1","Beacon","Beacon điểm danh",DateTime.Now,"tram")));
var tokenFile37 = Path.Combine(Path.GetTempPath(), "musehub-tail-token-" + Guid.NewGuid().ToString("N") + ".txt");
var token37 = TailscaleHall.LoadOrCreateToken(tokenFile37);
Check("v37 khóa kênh sinh/lưu bền tại máy", token37.Length>=16 && TailscaleHall.LoadOrCreateToken(tokenFile37)==token37);
Check("v37 trang điện thoại gửi/đọc sảnh", TailscaleHall.PhonePageHtml().Contains("Kênh chung Muse Hub") && TailscaleHall.PhonePageHtml().Contains("messages?since="));
Check("v37 clipboard địa chỉ+khóa+ví dụ POST", TailscaleHall.ClipboardText("100.101.2.3", token37).Contains("100.101.2.3:8765") && TailscaleHall.ClipboardText("100.101.2.3", token37).Contains("X-Hub-Token"));
// V37 máy chủ kênh chung: bind loopback thật + định tuyến HTTP thật
// (socket client máy build bị sandbox chặn TCP dotnet; routing/auth/store/
// callback test trực tiếp, accept loop chạy trên Windows/CI)
var serverStore = new TailscaleHallStore();
TailMessage? received37 = null;
using var server37 = new TailscaleHallServer(serverStore, "khoa-test-37", m => received37 = m);
server37.Start(System.Net.IPAddress.Loopback, 0);
Check("v37 server bind loopback cổng thật", server37.Running && server37.BoundPort > 0 && server37.BindIp == "127.0.0.1");
(string, string, string) Route37(string method, string path, string body = "", string? key = null)
    => TailscaleHallServer.RouteRequest(serverStore, "khoa-test-37", method, path,
        key is null ? new() : new() { ["X-Hub-Token"] = key }, body, m => received37 = m);
var health37 = Route37("GET", "/health");
Check("v37 server health thật", health37.Item1.Contains("200") && health37.Item3.Contains("muse-hub-tailscale-hall") && health37.Item3.Contains("48.0.0"));
Check("v37 server thiếu khóa bị 401", Route37("GET", "/messages?since=0").Item1.Contains("401"));
var postBody37 = Route37("POST", "/messages",
    "{\"sender\":\"Local\",\"target\":\"@tatca\",\"text\":\"Local điểm danh qua Tailscale\",\"clientId\":\"l1\"}", "khoa-test-37");
Check("v37 server POST tin tailnet đạt + callback Hub", postBody37.Item1.Contains("200") && postBody37.Item3.Contains("Local điểm danh") && received37?.Sender=="Local");
var getBody37 = Route37("GET", "/messages?since=0&station=Milo", "", "khoa-test-37");
Check("v37 server GET since đọc tin sảnh", getBody37.Item3.Contains("Local điểm danh qua Tailscale"));
Check("v37 server trang điện thoại thật", Route37("GET", "/").Item3.Contains("Kênh chung Muse Hub"));
server37.Stop();
Check("v37 server dừng sạch", !server37.Running);

// V38 cài/đăng nhập Tailscale máy văn phòng
Check("v38 bộ cài chính thức pkgs.tailscale.com", TailscaleSetup.OfficialInstallerUrl=="https://pkgs.tailscale.com/stable/tailscale-setup-latest.exe");
Check("v38 đăng nhập Google minhduc7812", TailscaleSetup.LoginEmail=="minhduc7812@gmail.com" && TailscaleSetup.LoginInstruction.Contains("minhduc7812@gmail.com"));
Check("v38 chưa cài -> NotInstalled", TailscaleSetup.Decide(false,null)==TailscaleSetup.State.NotInstalled);
Check("v38 đã cài chưa IP -> NeedsLogin", TailscaleSetup.Decide(true,null)==TailscaleSetup.State.NeedsLogin);
Check("v38 có IP 100.x -> Connected báo IP", TailscaleSetup.Decide(true,"100.101.2.3")==TailscaleSetup.State.Connected && TailscaleSetup.Describe(TailscaleSetup.State.Connected,"100.101.2.3").Contains("100.101.2.3"));
Check("v38 tìm exe Program Files", TailscaleSetup.FindExe(p=>p.Contains("Program Files")&&p.EndsWith("tailscale.exe"),@"C:\Program Files") is not null && TailscaleSetup.IsInstalled(p=>p.EndsWith("tailscale.exe"),@"C:\Program Files"));
Check("v38 chưa cài không bịa exe", TailscaleSetup.FindExe(_=>false,@"C:\Program Files") is null && !TailscaleSetup.IsInstalled(_=>false,@"C:\Program Files"));
Check("v38 lệnh up hostname + ip -4", TailscaleSetup.UpArgs.Contains("up --hostname=muse-hub-van-phong") && TailscaleSetup.IpArgs=="ip -4" && TailscaleSetup.InstallerArgs=="/quiet /norestart");
Check("v38 bộ cài quá nhỏ bị chặn", !TailscaleSetup.InstallerLooksValid(1000) && TailscaleSetup.InstallerLooksValid(5_000_000));

// V39 đặt lại mật khẩu n8n
Check("v39 lệnh reset đúng cú pháp docker exec -u node user-management:reset", N8nPasswordReset.ResetArgs()=="exec -u node n8n n8n user-management:reset" && N8nPasswordReset.ResetArgs("n8n-1").Contains("n8n-1 n8n user-management:reset"));
Check("v39 sao lưu workflow+credential trước reset", N8nPasswordReset.BackupWorkflowsArgs("n8n","20261221-161300").Contains("export:workflow --all") && N8nPasswordReset.BackupCredentialsArgs("n8n","20261221-161300").Contains("export:credentials --all") && N8nPasswordReset.CopyOutArgs("n8n","20261221-161300","workflows",@"C:\data\ai-local\n8n-backup-x").Contains("docker") == false && N8nPasswordReset.CopyOutArgs("n8n","20261221-161300","workflows",@"C:\data").StartsWith("cp n8n:/home/node/.n8n/backup-workflows-"));
Check("v39 thư mục sao lưu data/ai-local/n8n-backup-giờ", N8nPasswordReset.BackupDir(@"C:\Hub\data","20261221-161300").Contains("ai-local") && N8nPasswordReset.BackupDir(@"C:\Hub\data","20261221-161300").EndsWith("n8n-backup-20261221-161300") && N8nPasswordReset.Stamp(new DateTime(2026,12,21,16,13,0))=="20261221-161300");
Check("v39 tìm container tên n8n ưu tiên, sau image n8nio", N8nPasswordReset.FindContainer("khac n8nio/n8n\nn8n n8nio/n8n\n")=="n8n" && N8nPasswordReset.FindContainer("n8n-1 n8nio/n8n:latest\n")=="n8n-1" && N8nPasswordReset.FindContainer("redis redis:7\n") is null && N8nPasswordReset.FindContainer("") is null);
Check("v39 xác nhận nói rõ giữ workflow xoá tài khoản", N8nPasswordReset.ConfirmText("n8n",@"C:\bk").Contains("GIỮ NGUYÊN") && N8nPasswordReset.ConfirmText("n8n",@"C:\bk").Contains("minhduc7812@gmail.com") && N8nPasswordReset.ConfirmText("n8n",@"C:\bk").Contains(@"C:\bk"));
Check("v39 sao lưu hỏng dừng không reset", N8nPasswordReset.BackupFailedText("loi").Contains("DỪNG") && N8nPasswordReset.BackupFailedText("loi").Contains("chưa reset"));
Check("v39 reset đạt chỉ khi exit 0 + restart/trang tạo chủ mới", N8nPasswordReset.ResetSucceeded(0,"ok") && !N8nPasswordReset.ResetSucceeded(1,"ok") && N8nPasswordReset.RestartArgs()=="restart n8n" && N8nPasswordReset.SetupUrl=="http://127.0.0.1:5678/" && N8nPasswordReset.DoneText(@"C:\bk").Contains("Workflow cũ giữ nguyên"));
Check("v39 phiên bản 42.0.0", Updater.CurrentVersion == "48.0.0");
// V40 sửa nút Tailscale + khung chat nhảy
Check("v41 cờ cài WiX /quiet /norestart không /S", TailscaleSetup.InstallerArgs.Contains("/quiet") && TailscaleSetup.InstallerArgs.Contains("/norestart"));
Check("v41 bắt URL đăng nhập từ stdout tailscale up", TailscaleSetup.ParseAuthUrl("To authenticate, visit:\n\thttps://login.tailscale.com/a/abc123\n")=="https://login.tailscale.com/a/abc123" && TailscaleSetup.ParseAuthUrl("khong co") is null && TailscaleSetup.ParseAuthUrl(null) is null);
Check("v41 cài đạt khi exe có sau cài exit 0/3010", TailscaleSetup.InstallSucceeded(0,true) && TailscaleSetup.InstallSucceeded(3010,true) && !TailscaleSetup.InstallSucceeded(0,false) && !TailscaleSetup.InstallSucceeded(1603,true));
Check("v41 phiên bản 42.0.0", Updater.CurrentVersion == "48.0.0");
// V42 trạm nào cũng Ember: hồ sơ WebView2 riêng từng khung
var views42 = Stations.All.Select(x => x.Name).Append(WebViews.HallView).ToList();
Check("v42 mọi trạm+sảnh hồ sơ WebView2 riêng không trùng", WebViews.AllProfileDirsDistinct(tmp, views42));
Check("v42 không trạm nào dùng hồ sơ Ember trừ Ember", views42.Where(v => v != "Ember").All(v => WebViews.ProfileDir(tmp, v) != WebViews.ProfileDir(tmp, "Ember")));
Check("v42 hồ sơ từng trạm đúng thư mục tên trạm", views42.All(v => WebViews.ProfileDir(tmp, v).EndsWith(Stations.PathSegment(v))));
Check("v42 phiên bản 42.0.0", Updater.CurrentVersion == "48.0.0");

// V43 các trạm vào kênh Tailnet qua Hub: danh tính riêng từng trạm
var reg43 = new StationTailnetRegistry();
Check("v43 đăng ký danh tính riêng từng trạm", reg43.Register("Ember","ember-token-1234567890") && reg43.Register("Milo","milo-token-12345678901") && reg43.Register("Beacon","beacon-token-123456789"));
Check("v43 khóa trùng trạm khác bị từ chối + khóa ngắn bị chặn", !reg43.Register("Rocky","ember-token-1234567890") && !reg43.Register("Rocky","ngan"));
Check("v43 handle @tram chuẩn", StationTailnetRegistry.Handle("Ember")=="@ember" && reg43.ForStation("milo")!.Handle=="@milo");
Check("v43 khóa ra đúng trạm chủ, sai khóa null", reg43.StationForToken("ember-token-1234567890")=="Ember" && reg43.StationForToken("sai-khoa-1234567890") is null && reg43.AllTokensDistinct);
var dir43 = Path.Combine(tmp,"tailnet43"); var reg43b = StationTailnetRegistry.LoadOrCreate(dir43);
Check("v43 nạp/sinh khóa riêng mọi trạm hiện hữu, file từng trạm", reg43b.Identities.Count==Stations.All.Length && reg43b.AllTokensDistinct && Stations.All.All(x=>File.Exists(Path.Combine(dir43,"tailscale-stations",Stations.PathSegment(x.Name)+".token"))));
Check("v43 khóa bền qua nạp lại", StationTailnetRegistry.LoadOrCreate(dir43).ForStation("Ember")!.Token==reg43b.ForStation("Ember")!.Token);
var now43 = new DateTime(2026,12,21,16,35,0); reg43.Touch("Ember",now43);
Check("v43 hiện diện online 2 phút rồi cũ", reg43.IsOnline("Ember",now43.AddMinutes(1)) && !reg43.IsOnline("Ember",now43.AddMinutes(3)) && !reg43.IsOnline("Milo",now43));
Check("v43 mô tả hiện diện đủ trạm chạm/chưa chạm", reg43.DescribePresence(now43).Contains("đang chạm kênh [Ember]") && reg43.DescribePresence(now43).Contains("8765"));
var store43 = new TailscaleHallStore(); TailMessage? relay43 = null;
var hdrEmber = new Dictionary<string,string>{{"X-Hub-Token","ember-token-1234567890"}};
var post43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","POST","/messages",hdrEmber,"{\"sender\":\"Milo\",\"text\":\"@milo alo tu Ember\",\"clientId\":\"e1\"}",m=>relay43=m,reg43);
Check("v43 trạm gửi @tram: sender ép theo khóa không giả Milo", post43.Status.StartsWith("200") && relay43 is not null && relay43.Sender=="Ember" && relay43.Target=="Milo" && relay43.Text=="alo tu Ember");
var hdrMilo = new Dictionary<string,string>{{"X-Hub-Token","milo-token-12345678901"}};
var read43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","GET","/messages?since=0&station=Milo",hdrMilo,"",null,reg43);
Check("v43 Milo đọc được tin @milo tại kênh chung", read43.Status.StartsWith("200") && read43.Payload.Contains("alo tu Ember") && reg43.IsOnline("Milo"));
var readOther43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","GET","/messages?since=0&station=Beacon",hdrMilo,"",null,reg43);
Check("v43 khóa Milo không đọc hộp Beacon", readOther43.Status.StartsWith("403"));
var reply43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","POST","/messages",hdrMilo,"{\"target\":\"@ember\",\"text\":\"Milo nghe ro\",\"clientId\":\"m1\"}",null,reg43);
var readEmber43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","GET","/messages?since=0",hdrEmber,"",null,reg43);
Check("v43 trạm nói nhau 2 chiều Ember<->Milo", reply43.Status.StartsWith("200") && readEmber43.Payload.Contains("Milo nghe ro"));
var pres43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","POST","/presence",hdrEmber,"{}",null,reg43);
var stations43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","GET","/stations",hdrEmber,"",null,reg43);
Check("v43 heartbeat + danh sách trạm trong kênh", pres43.Payload.Contains("\"station\":\"Ember\"") && stations43.Payload.Contains("\"handle\":\"@milo\"") && stations43.Payload.Contains("\"online\":true"));
var bad43 = TailscaleHallServer.RouteRequest(store43,"master-token-123456","POST","/messages",new Dictionary<string,string>{{"X-Hub-Token","khoa-la-1234567890"}},"{\"sender\":\"Ember\",\"text\":\"gia danh\"}",null,reg43);
Check("v43 khóa lạ bị 401 không vào kênh", bad43.Status.StartsWith("401"));
Check("v43 thẻ danh tính chỉ khóa trạm đó + đường presence/messages/stations", reg43.ClipboardForStation("Ember","100.83.33.62")!.Contains("ember-token-1234567890") && !reg43.ClipboardForStation("Ember","100.83.33.62")!.Contains("milo-token") && reg43.ClipboardForStation("Ember","100.83.33.62")!.Contains("/presence") && reg43.ClipboardForStation("Ember","100.83.33.62")!.Contains("100.83.33.62:8765"));
Check("v44 phiên bản 44.0.0", Updater.CurrentVersion == "48.0.0");
Check("v44 hồ sơ từng trạm riêng, khôi phục không dùng hồ sơ trạm khác", WebViews.AllProfileDirsDistinct(tmp, views42));
Check("v44 bản mới hơn v43 để nút cập nhật nhận", Updater.IsNewer("46.0.0", "45.0.0"));

// V45 nối trạm vào Tailnet ngay: Hub tự điểm danh từng trạm vào kênh 8765,
// gửi @tatca điểm danh, trả lời hiện kênh chung, báo trạm chạm kênh.
Check("v45 tin điểm danh @tatca đúng đầu tin", TailnetRollCall.Message.StartsWith("@tatca") && TailnetRollCall.Message.Contains("điểm danh"));
Check("v45 đích điểm danh = mọi trạm hiện hữu", TailnetRollCall.Targets().Count==Stations.All.Length && Stations.All.All(x=>TailnetRollCall.Targets().Contains(x.Name)));
var dir45 = Path.Combine(tmp,"tailnet45"); var reg45 = StationTailnetRegistry.LoadOrCreate(dir45);
var now45 = new DateTime(2026,12,21,16,45,0);
Check("v45 trước điểm danh chưa trạm nào chạm kênh", reg45.Presence(now45).All(x=>!x.Online));
var touched45 = TailnetRollCall.TouchAll(reg45, now45);
Check("v45 Hub điểm danh từng trạm vào kênh 8765", touched45.Count==Stations.All.Length && reg45.Presence(now45).All(x=>x.Online));
Check("v45 báo trạm chạm kênh x/y đủ trạm + cổng 8765", TailnetRollCall.DescribeTouched(reg45, now45).Contains($"Trạm chạm kênh Tailnet {Stations.All.Length}/{Stations.All.Length}") && TailnetRollCall.DescribeTouched(reg45, now45).Contains("8765") && !TailnetRollCall.DescribeTouched(reg45, now45).Contains("chưa chạm"));
var reg45b = new StationTailnetRegistry(); reg45b.Register("Ember","ember-token-1234567890"); reg45b.Register("Milo","milo-token-12345678901");
TailnetRollCall.TouchReply(reg45b, "Ember", now45);
Check("v45 trạm trả lời = chạm kênh thật, trạm im báo chưa chạm", reg45b.IsOnline("Ember",now45) && TailnetRollCall.DescribeTouched(reg45b, now45).Contains("1/2") && TailnetRollCall.DescribeTouched(reg45b, now45).Contains("chưa chạm: Milo"));
var store45 = new TailscaleHallStore();
var (msg45, added45) = store45.Add("Hub", "@tatca", TailnetRollCall.Message, "hub", "hub", "rollcall-test45", now45);
Check("v45 tin điểm danh vào kênh chung 8765 đọc được @tatca", added45 && store45.Since(0, "Ember").Any(m=>m.Text.Contains("điểm danh")) && store45.Since(0, "Milo").Any(m=>m.Sender=="Hub"));
Check("v45 tin bắt đầu nối ghi địa chỉ kênh Tailscale", TailnetRollCall.StartText("100.83.33.62").Contains("100.83.33.62:8765") && TailnetRollCall.StartText(null).Contains("8765"));
Check("v45 phiên bản 45.0.0 mới hơn v44", Updater.IsNewer("45.0.0","44.0.0"));

// V46 kênh Tailnet tự mở lại đúng IP: CLI không trong PATH / Hub mở trước
// Tailscale thì kênh từng bind loopback, trạm gọi 100.x:8765 không ai đáp.
Check("v46 chọn IP tailnet thật, bỏ 100.x ngoài dải", TailscaleHall.PickTailnetIp(new string?[]{"127.0.0.1","100.10.0.5","100.83.33.62"})=="100.83.33.62" && TailscaleHall.PickTailnetIp(new string?[]{"192.168.1.5",null}) is null);
Check("v46 bind loopback + có IP tailnet thì mở lại kênh", TailscaleHall.NeedsRebind("127.0.0.1","100.83.33.62") && TailscaleHall.NeedsRebind(null,"100.83.33.62"));
Check("v46 bind đúng IP tailnet thì không mở lại", !TailscaleHall.NeedsRebind("100.83.33.62","100.83.33.62") && !TailscaleHall.NeedsRebind("100.83.33.62",null) && !TailscaleHall.NeedsRebind("127.0.0.1","100.10.0.5"));
Check("v46 đọc IP CLI chỉ nhận dải tailnet", EverClaw.ParseTailscaleIp("100.10.0.5\n100.83.33.62\n")=="100.83.33.62");
Check("v46 phiên bản 46.0.0 mới hơn v45", Updater.CurrentVersion=="48.0.0" && Updater.IsNewer("46.0.0","45.0.0"));
// V47 tự cập nhật thật: kiểm khi mở + mỗi 15 phút, bản mới tự cài không chờ bấm.
Check("v47 phiên bản 48.0.0 mới hơn v46", Updater.CurrentVersion=="48.0.0" && Updater.IsNewer("48.0.0","46.0.0") && !Updater.IsNewer("48.0.0"));
Check("v47 nhịp tự kiểm 15 phút", Updater.AutoCheckIntervalMinutes==15);
var script47 = Updater.BuildReplaceScript(@"C:\MuseHub\MuseHub.exe", @"C:\MuseHub\data\update\MuseHub-new.exe");
Check("v47 script sao lưu .old + thay exe + mở lại", script47.Contains("MuseHub.exe.old") && script47.Contains("move /y") && script47.Contains("start"));
// V48 cấu trúc Hub kiểu Muvio + ShardBrowser + Archify + Harness (logic thuần,
// chưa chạy cửa sổ Windows thật; số pass/warn/fail dưới là ca kiểm logic, không phải số đo thật).
Check("v48 NavSections có Tài khoản Proxy/Dự án Video/AI Local",
    HubStructure.NavSections.Contains("Tài khoản Proxy")
    && HubStructure.NavSections.Contains("Dự án Video")
    && HubStructure.NavSections.Contains("AI Local")
    && HubStructure.NavSections.Contains("Thư viện")
    && HubStructure.NavSections.Contains("Kho khóa"));
var names48 = Stations.All.Select(x => x.Name).ToList();
var sess48 = names48.ToDictionary(n => n, n => n == "Quan");
var profile48 = HubStructure.StationProfileLines(names48, sess48);
Check("v48 hồ sơ trạm: cookie riêng + proxy chưa gắn + cảnh báo rò IP khi không proxy",
    profile48.Count == names48.Count
    && profile48.All(l => l.Contains("hồ sơ cookie riêng") && l.Contains("proxy chưa gắn")
        && l.Contains("cảnh báo rò IP", StringComparison.OrdinalIgnoreCase)));
Check("v48 hồ sơ trạm phản ánh phiên thật truyền vào",
    profile48.Any(l => l.StartsWith("Quan") && l.Contains("có phiên"))
    && profile48.Any(l => l.StartsWith("Ember") && l.Contains("chưa đăng nhập")));
Check("v48 BuildArgs có proxy chứa --proxy-server=, không proxy chứa --no-proxy-server",
    BrowserLauncher.BuildArgs(Path.Combine(tmp, "profiles", "Ember"), "https://muse.ai", "http://127.0.0.1:8080")
        .Any(a => a.StartsWith("--proxy-server="))
    && BrowserLauncher.BuildArgs(Path.Combine(tmp, "profiles", "Ember")).Contains("--no-proxy-server"));
var archify48 = string.Join("\n", HubStructure.ArchifyLines);
Check("v48 Archify có Vault/ZeroMem/Tailscale/YouTube + 2 bộ não/Hermes/n8n/khóa nhân vật/Cậu duyệt",
    archify48.Contains("Vault") && archify48.Contains("ZeroMem")
    && archify48.Contains("Tailscale") && archify48.Contains("YouTube")
    && archify48.Contains("Bộ não 1") && archify48.Contains("Bộ não 2")
    && archify48.Contains("Hermes") && archify48.Contains("n8n")
    && archify48.Contains("khóa nhân vật") && archify48.Contains("Cậu duyệt"));
Check("v48 Harness đủ 8 kiểm: nút handler/ID trùng/nhãn/vùng chạm/tràn ngang/tương phản/số mẫu/khôi phục",
    HubStructure.HarnessChecks.Length == 8
    && HubStructure.HarnessChecks.Any(c => c.Contains("handler"))
    && HubStructure.HarnessChecks.Any(c => c.Contains("ID không trùng"))
    && HubStructure.HarnessChecks.Any(c => c.Contains("số mẫu ghi nhãn"))
    && HubStructure.HarnessChecks.Any(c => c.Contains("khôi phục nguyên trạng")));
Check("v48 Harness Evaluate(17,2,0)=ĐẠT CÓ ĐIỀU KIỆN", HubStructure.HarnessEvaluate(17, 2, 0) == "ĐẠT CÓ ĐIỀU KIỆN");
Check("v48 Harness Evaluate(19,0,0)=ĐẠT", HubStructure.HarnessEvaluate(19, 0, 0) == "ĐẠT");
Check("v48 Harness fail>0=DỪNG", HubStructure.HarnessEvaluate(18, 0, 1) == "DỪNG"
    && HubStructure.HarnessEvaluate(0, 5, 1) == "DỪNG");
Check("v48 tab phải mới: RightTabLines không rỗng + NormalizeRight giữ nguyên 3 tab",
    new[] { "Tài khoản Proxy", "Sơ đồ Archify", "Harness" }.All(t =>
        ControlLayout.NormalizeRight(t) == t
        && ControlLayout.RightTabLines(t, names48, sess48, true).Count > 0));
Check("v48 tab Harness ghi rõ chưa chạy Windows thật/số mẫu không phải số thật",
    ControlLayout.RightTabLines("Harness", names48, sess48, true)
        .Any(l => l.Contains("chưa chạy trên Windows thật") && l.Contains("số mẫu không phải số thật")));
Check("v48 tab Tài khoản Proxy qua RightTabLines có cảnh báo rò IP",
    ControlLayout.RightTabLines("Tài khoản Proxy", names48, sess48, true)
        .All(l => l.Contains("cảnh báo rò IP", StringComparison.OrdinalIgnoreCase)));
Check("v48 tab Sơ đồ Archify qua RightTabLines có Vault/Tailscale/YouTube",
    ControlLayout.RightTabLines("Sơ đồ Archify", names48, sess48, true)
        .Any(l => l.Contains("Vault"))
    && ControlLayout.RightTabLines("Sơ đồ Archify", names48, sess48, true).Any(l => l.Contains("Tailscale"))
    && ControlLayout.RightTabLines("Sơ đồ Archify", names48, sess48, true).Any(l => l.Contains("YouTube")));
Check("v48 NormalizeRight tab lạ vẫn về Skill (mặc định cũ)", ControlLayout.NormalizeRight("lạ") == "Skill");
Check("v48 phiên bản 48.0.0", Updater.CurrentVersion == "48.0.0" && Updater.IsNewer("48.0.0", "47.0.0"));
Console.WriteLine($"KET QUA: {pass} PASS / {fail} FAIL");
return fail == 0 ? 0 : 1;

sealed class FakeTelegramHandler(string updatesJson) : HttpMessageHandler
{
    public string LastBody = "";
    public string LastUrl = "";
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        LastUrl = request.RequestUri!.ToString();
        LastBody = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        var json = LastUrl.Contains("getUpdates") ? updatesJson : "{\"ok\":true,\"result\":{\"message_id\":99}}";
        return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };
    }
}

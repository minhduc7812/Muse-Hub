// Cầu nối Sổ Live trong Hub 1.1.24: giao diện/logic App Script Sổ
// (index.html v107) bê NGUYÊN XI vào Hub qua WebView2; chỉ thay đường
// dữ liệu: google.script.run -> cầu nối này -> gói dữ liệu Sổ tại Hub
// (data/so/so-pkg.json, AI Local/Quan nạp qua POST /so-pkg).
// Đọc: getBoot/getBlocks/getBlock/getMeta/getData cắt khối đúng
// BLOCK_FIELDS_ của Code.gs. Ghi: KHÔNG ghi thẳng Sổ gốc — mọi hàm
// ghi của Live (editPlanItem/markTaskDone/confirmRecall/chốt tháng)
// chuyển thành đề xuất qua cổng kiểm duyệt /so-de-xuat, AI Local
// quyết mới ghi kèm sao lưu/mã băm/nhật ký.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record SoPkgStatus(bool Exists, long Bytes, string Sha256,
    string ModifiedAt, string Version, string MetaFp, string MetaUpdated, string Error)
{
    /// <summary>true khi kho dang la hat giong offline nhung trong Hub
    /// (cau truc day du, chua co du lieu So that).</summary>
    public bool IsSeed => MetaFp == SoLiveBridge.OfflineSeedMetaFp;
}

/// <summary>Kho gói dữ liệu Sổ tại Hub: data/so/so-pkg.json chứa
/// {pkg, plan, suadoi} (pkg = gói getData của App Script) hoặc pkg
/// trực tiếp. Dữ liệu gốc đầy đủ nên API chỉ khóa Local/Quan.</summary>
public sealed class SoPkgStore(string soDir)
{
    public const int MaxJsonChars = 64 * 1024 * 1024;
    public string Dir => soDir;
    public string FilePath => Path.Combine(soDir, "so-pkg.json");
    public string BackupDir => Path.Combine(soDir, "sao-luu-pkg");
    private readonly object _lock = new();
    // Anh chup co dinh offline trong bo nho: Dispatch doc tu day,
    // chi doc lai dia khi file doi (mtime+kich thuoc) hoac Save.
    private (JsonElement? Root, SoPkgStatus Status)? _cache;
    private (long Ticks, long Length) _cacheStamp;

    public (JsonElement? Root, SoPkgStatus Status) Load()
    {
        lock (_lock) return LoadLocked();
    }

    private (JsonElement? Root, SoPkgStatus Status) LoadLocked()
    {
        if (!File.Exists(FilePath))
        {
            _cache = null;
            return (null, new SoPkgStatus(false, 0, "", "", "", "", "", ""));
        }
        var info = new FileInfo(FilePath);
        var stamp = (info.LastWriteTimeUtc.Ticks, info.Length);
        if (_cache is { } hit && _cacheStamp == stamp) return hit;
        var bytes = File.ReadAllBytes(FilePath);
        var sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var modified = File.GetLastWriteTime(FilePath).ToString("yyyy-MM-dd HH:mm:ss");
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var root = doc.RootElement.Clone();
            var pkg = SoLiveBridge.PkgOf(root);
            var ok = (root, new SoPkgStatus(true, bytes.LongLength, sha, modified,
                SoLiveBridge.Str(pkg, "version"), SoLiveBridge.Str(pkg, "metaFp"),
                SoLiveBridge.Str(pkg, "metaUpdated"), ""));
            _cache = ok; _cacheStamp = stamp;
            return ok;
        }
        catch (Exception ex)
        {
            return (null, new SoPkgStatus(true, bytes.LongLength, sha, modified,
                "", "", "", ex.Message));
        }
    }

    public SoPkgStatus Status() => Load().Status;

    static DateTime? ParseMetaUpdated(string s)
    {
        s = (s ?? "").Trim();
        foreach (var f in new[] { "HH:mm dd/MM/yyyy", "H:mm dd/MM/yyyy",
                     "dd/MM/yyyy HH:mm", "yyyy-MM-dd HH:mm:ss",
                     "yyyy-MM-dd HH:mm", "dd/MM/yyyy" })
            if (DateTime.TryParseExact(s, f,
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var d))
                return d;
        return null;
    }

    /// <summary>Dữ liệu Sổ kèm bản update: dữ liệu nhúng trong exe
    /// đồng bộ xuống kho tại máy khi mở Hub — không nạp gói rời.
    /// Chống ghi đè ngược (điểm gãy đồng bộ): kho tại máy có thể mới
    /// hơn exe sau khi Quản gia sửa Sổ gốc và AI Local đồng bộ gói mới
    /// qua POST /so-pkg; bản kèm chỉ thay khi kho trống/lỗi/hạt giống
    /// hoặc mốc metaUpdated của bản kèm mới hơn kho. Mốc không đọc
    /// được thì giữ kho thật hiện có, không đoán.</summary>
    public SoPkgStatus SyncBundledData(string bundledJson)
    {
        string bundledFp, bundledUpdated;
        try
        {
            using var doc = JsonDocument.Parse(bundledJson);
            var pkg = SoLiveBridge.PkgOf(doc.RootElement);
            if (pkg.ValueKind != JsonValueKind.Object
                || !pkg.TryGetProperty("metaFp", out _)
                || !pkg.TryGetProperty("lpbank", out _))
                return Status();
            bundledFp = SoLiveBridge.Str(pkg, "metaFp");
            bundledUpdated = SoLiveBridge.Str(pkg, "metaUpdated");
        }
        catch { return Status(); }
        var cur = Status();
        if (cur.Exists && cur.Error.Length == 0 && cur.MetaFp == bundledFp)
            return cur;
        if (cur.Exists && cur.Error.Length == 0 && !cur.IsSeed)
        {
            if (bundledFp == SoLiveBridge.OfflineSeedMetaFp) return cur;
            var bundledAt = ParseMetaUpdated(bundledUpdated);
            var curAt = ParseMetaUpdated(cur.MetaUpdated);
            if (bundledAt is null || curAt is null || bundledAt <= curAt)
                return cur;
        }
        var (st, _, _) = Save(bundledJson);
        return st ?? Status();
    }

    public (SoPkgStatus? Status, string? BackupName, string? Error) Save(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (null, null, "JSON rỗng");
        if (json.Length > MaxJsonChars) return (null, null, "JSON quá 64 MB");
        try
        {
            using var doc = JsonDocument.Parse(json);
            var pkg = SoLiveBridge.PkgOf(doc.RootElement);
            if (pkg.ValueKind != JsonValueKind.Object
                || !pkg.TryGetProperty("metaFp", out _)
                || !pkg.TryGetProperty("lpbank", out _))
                return (null, null,
                    "Không phải gói Sổ App Script (thiếu pkg.metaFp/lpbank)");
        }
        catch (Exception ex) { return (null, null, ex.Message); }
        lock (_lock)
        {
            Directory.CreateDirectory(soDir);
            string? backupName = null;
            if (File.Exists(FilePath))
            {
                Directory.CreateDirectory(BackupDir);
                backupName = "so-pkg-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json";
                var dest = Path.Combine(BackupDir, backupName);
                for (var n = 2; File.Exists(dest); n++)
                {
                    backupName = "so-pkg-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")
                        + "-" + n + ".json";
                    dest = Path.Combine(BackupDir, backupName);
                }
                File.Copy(FilePath, dest);
            }
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json, new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
            _cache = null;
            return (LoadLocked().Status, backupName, null);
        }
    }
}

public static class SoLiveBridge
{
    public const string OfflineSeedMetaFp = "hub-offline-seed";

    // Đúng BLOCK_FIELDS_ trong Code.gs v107.
    public static readonly Dictionary<string, string[]> BlockFields = new()
    {
        ["head"] = new[] { "version", "metaFp", "metaUpdated", "thangPhi",
            "thangPhiVnvc", "chuanbi", "stringWarnings", "totals", "ovSummary",
            "ovCounts", "col", "invLabels", "vnvcKpi", "tasks", "states",
            "recallTrees", "khle" },
        ["lp"] = new[] { "lpbank", "hopdong", "gocLp", "lsLp", "baoCao",
            "plCounts", "link" },
        ["ccht"] = new[] { "ccht", "lsCcht", "trasoat", "unitTrees",
            "stockTrees", "treeUnit" },
        ["vnvc"] = new[] { "vnvc", "vnvcCenters", "vnvcBc", "vnvcLs", "vnvcChiphi" },
        ["phieu"] = new[] { "phieu" },
    };

    static readonly HashSet<string> WriteFns = new()
    {
        "editPlanItem", "markTaskDone", "confirmRecall",
        "prepareMonthRollover", "applyMonthRollover",
    };

    public static JsonElement PkgOf(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object
        && root.TryGetProperty("pkg", out var pkg) ? pkg : root;

    public static string Str(JsonElement el, string name) =>
        el.ValueKind == JsonValueKind.Object && el.TryGetProperty(name, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? ""
              : v.ValueKind == JsonValueKind.Number ? v.GetRawText() : ""
            : "";

    static string Json(object o) => JsonSerializer.Serialize(o,
        new JsonSerializerOptions
        { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

    static object? Raw(JsonElement el) =>
        JsonSerializer.Deserialize<object>(el.GetRawText());

    static Dictionary<string, object?> BlockSlice(JsonElement pkg, string name)
    {
        var data = new Dictionary<string, object?>();
        foreach (var f in BlockFields[name])
            data[f] = pkg.TryGetProperty(f, out var v) ? Raw(v) : null;
        var env = new Dictionary<string, object?>
        {
            ["block"] = name, ["metaFp"] = Str(pkg, "metaFp"),
            ["version"] = pkg.TryGetProperty("version", out var ver) ? Raw(ver) : null,
            ["snapAt"] = Str(pkg, "metaUpdated"), ["data"] = data,
        };
        if (pkg.TryGetProperty("stale", out var stale)
            && stale.ValueKind == JsonValueKind.True)
        {
            env["stale"] = true;
            env["staleReason"] = Str(pkg, "staleReason");
            env["staleSince"] = Str(pkg, "staleSince");
        }
        return env;
    }

    static object Meta(JsonElement pkg) => new Dictionary<string, object?>
    {
        ["version"] = pkg.TryGetProperty("version", out var ver) ? Raw(ver) : null,
        ["metaUpdated"] = Str(pkg, "metaUpdated"),
        ["metaFp"] = Str(pkg, "metaFp"),
        ["thangPhi"] = Str(pkg, "thangPhi"),
        ["thangPhiVnvc"] = Str(pkg, "thangPhiVnvc"),
    };

    static object PlanEnv(JsonElement? root, JsonElement pkg)
    {
        if (root is { } r && r.TryGetProperty("plan", out var plan)) return Raw(plan)!;
        return new Dictionary<string, object?>
        {
            ["block"] = "plan", ["metaFp"] = "",
            ["version"] = pkg.TryGetProperty("version", out var ver) ? Raw(ver) : null,
            ["data"] = new { items = Array.Empty<object>(),
                journal = Array.Empty<object>() },
        };
    }

    static object SuadoiEnv(JsonElement? root, JsonElement pkg)
    {
        if (root is { } r && r.TryGetProperty("suadoi", out var sd)) return Raw(sd)!;
        return new Dictionary<string, object?>
        {
            ["block"] = "suadoi", ["metaFp"] = "",
            ["version"] = pkg.TryGetProperty("version", out var ver) ? Raw(ver) : null,
            ["data"] = new { items = Array.Empty<object>() },
        };
    }

    /// <summary>Xử lý một lời gọi google.script.run từ giao diện Live.
    /// Trả JSON kết quả; lỗi trả {"__hubError": "..."} để shim gọi
    /// failure handler; hàm ghi trả {"__hubProposal": {...}} để vỏ Hub
    /// tạo đề xuất kiểm duyệt rồi báo lỗi rõ cho giao diện.</summary>
    public static string Dispatch(SoPkgStore store, string fn, string argsJson)
    {
        JsonElement args;
        try
        {
            using var doc = JsonDocument.Parse(
                string.IsNullOrWhiteSpace(argsJson) ? "[]" : argsJson);
            args = doc.RootElement.Clone();
        }
        catch { args = default; }
        string ArgStr(int i) => args.ValueKind == JsonValueKind.Array
            && args.GetArrayLength() > i && args[i].ValueKind == JsonValueKind.String
            ? args[i].GetString() ?? "" : "";

        if (WriteFns.Contains(fn))
        {
            var detail = args.ValueKind == JsonValueKind.Array
                ? string.Join(" ", args.EnumerateArray().Select(a => a.GetRawText()))
                : "";
            if (detail.Length > 1500) detail = detail[..1500];
            return Json(new Dictionary<string, object?>
            {
                ["__hubProposal"] = new
                {
                    tab = "App Sổ Live trong Hub", range = fn,
                    oldValue = "", newValue = detail,
                    source = "giao diện Sổ Live trong Hub",
                    reason = "Hàm ghi " + fn + " chuyển qua cổng kiểm duyệt; "
                        + "Cậu duyệt, Quản gia mới sửa Sổ gốc kèm sao lưu/mã băm/nhật ký; AI Local giám sát/đồng bộ Hub",
                },
                ["__hubError"] = "Hub không ghi thẳng Sổ gốc: đã chuyển thành "
                    + "đề xuất kiểm duyệt; Quản gia đề xuất hướng, Cậu duyệt mới sửa Sổ gốc.",
            });
        }
        if (fn is "exportPdf" or "previewMonthRollover")
            return Json(new { __hubError =
                "Chức năng này chưa nối trong Hub; Sổ chạy trong Hub, không mở web ngoài." });
        if (fn == "warmNudge_") return Json(new { ran = false });

        var (root, status) = store.Load();
        if (root is null)
        {
            var msg = status.Exists
                ? "Dữ liệu Sổ kèm Hub lỗi đọc: " + status.Error
                : "Hub chưa có dữ liệu Sổ cố định offline — dữ liệu đi "
                  + "kèm bản update Hub.";
            object err = new { error = "HUB-NO-DATA", message = msg, detail = msg };
            return fn switch
            {
                "getBoot" => Json(new { head = err, timing = new { } }),
                "getBlocks" => Json(new { blocks = new Dictionary<string, object>(),
                    timing = new { }, metaFp = "" }),
                _ => Json(err),
            };
        }
        var pkg = PkgOf(root.Value);
        switch (fn)
        {
            case "getData": return pkg.GetRawText();
            case "getMeta": return Json(Meta(pkg));
            case "getBoot":
                return Json(new Dictionary<string, object?>
                {
                    ["head"] = BlockSlice(pkg, "head"),
                    ["meta"] = Meta(pkg),
                    ["plan"] = PlanEnv(root, pkg),
                    ["timing"] = new { totalMs = 0 },
                });
            case "getBlock":
            {
                var name = ArgStr(0);
                if (name == "plan") return Json(PlanEnv(root, pkg));
                if (name == "suadoi") return Json(SuadoiEnv(root, pkg));
                if (!BlockFields.ContainsKey(name))
                    return Json(new { error = "BLOCK",
                        message = "Khối dữ liệu không tồn tại: " + name });
                return Json(BlockSlice(pkg, name));
            }
            case "getBlocks":
            {
                var blocks = new Dictionary<string, object?>();
                if (args.ValueKind == JsonValueKind.Array
                    && args.GetArrayLength() > 0
                    && args[0].ValueKind == JsonValueKind.Array)
                    foreach (var n in args[0].EnumerateArray())
                    {
                        var name = n.ValueKind == JsonValueKind.String
                            ? n.GetString() ?? "" : "";
                        blocks[name] = name == "plan" ? PlanEnv(root, pkg)
                            : name == "suadoi" ? SuadoiEnv(root, pkg)
                            : BlockFields.ContainsKey(name) ? BlockSlice(pkg, name)
                            : new { error = "BLOCK",
                                message = "Khối dữ liệu không tồn tại: " + name };
                    }
                return Json(new Dictionary<string, object?>
                {
                    ["blocks"] = blocks, ["timing"] = new { },
                    ["metaFp"] = Str(pkg, "metaFp"),
                });
            }
            default:
                return Json(new { __hubError =
                    "Hàm máy chủ chưa nối trong Hub: " + fn });
        }
    }

    /// <summary>Đọc phong bì lời gọi từ WebView2. Shim gửi OBJECT nên
    /// WebMessageAsJson là object; bản shim cũ gửi CHUỖI JSON nên
    /// WebMessageAsJson là chuỗi JSON bọc trong chuỗi và
    /// TryGetWebMessageAsString trả chuỗi gốc. Đọc cả hai dạng:
    /// 1.1.31 chỉ đọc object, tin dạng chuỗi ném lỗi bị nuốt im lặng,
    /// không trả lời -> giao diện treo "Đang mở cuốn sổ…" vô hạn.</summary>
    public static bool TryParseWebMessage(string? asString, string? asJson,
        out string id, out string fn, out string argsJson)
    {
        id = "0"; fn = ""; argsJson = "[]";
        foreach (var raw in new[] { asString, asJson })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    // Tin chuỗi: WebMessageAsJson bọc thêm một lớp chuỗi.
                    var inner = root.GetString();
                    if (string.IsNullOrWhiteSpace(inner)) continue;
                    using var innerDoc = JsonDocument.Parse(inner);
                    return ReadEnvelope(innerDoc.RootElement,
                        out id, out fn, out argsJson);
                }
                return ReadEnvelope(root, out id, out fn, out argsJson);
            }
            catch { /* thử dạng còn lại */ }
        }
        return false;
    }

    static bool ReadEnvelope(JsonElement root,
        out string id, out string fn, out string argsJson)
    {
        id = "0"; fn = ""; argsJson = "[]";
        if (root.ValueKind != JsonValueKind.Object) return false;
        if (root.TryGetProperty("id", out var idEl)
            && idEl.ValueKind == JsonValueKind.Number)
            id = idEl.GetRawText();
        if (root.TryGetProperty("fn", out var fnEl)
            && fnEl.ValueKind == JsonValueKind.String)
            fn = fnEl.GetString() ?? "";
        if (root.TryGetProperty("args", out var argsEl)
            && argsEl.ValueKind == JsonValueKind.Array)
            argsJson = argsEl.GetRawText();
        return fn.Length > 0;
    }

    /// <summary>Shim google.script.run tiêm trước script Live: giữ nguyên
    /// giao diện/logic index.html, chỉ chuyển lời gọi máy chủ về Hub.
    /// Gửi object (không JSON.stringify) để WebMessageAsJson là object;
    /// hẹn giờ 30 giây: Hub không trả lời thì gọi failure handler để
    /// giao diện hiện lỗi + nút thử lại, không treo vô hạn.
    /// 1.1.33 sửa ô tìm kiếm "chưa hoạt động": tìm chung cần cả khối
    /// phieu mà Trang 1 không nạp trước, nên gõ chữ mới xin khối;
    /// khối về thì index render lại toàn trang, ô tìm bị dựng lại,
    /// mất focus giữa chừng và dòng "Tìm được N kết quả" bị xoá,
    /// không ai tính lại. Shim nay (1) nạp trước cả 4 khối nặng
    /// lp/ccht/vnvc/phieu ngay sau getBoot và phục vụ getBlock/
    /// getBlocks từ đệm đó (tải lại ép force thì xoá đệm, nạp lại),
    /// (2) giữ focus + con trỏ của ô nhập đang gõ qua lần render
    /// dựng lại ô, rồi phát lại sự kiện input để dòng kết quả/lọc
    /// tính lại. Giao diện index.html không đụng một dòng.</summary>
    public const string ShimJs = """
        (function(){
          var seq=0, pending={};
          var blockCache={}, preloadState=0, preloadWaiters=[];
          function deliver(ok,fail,res){
            if(res && res.__hubError){ if(fail) fail(new Error(res.__hubError)); }
            else if(ok) ok(res);
          }
          window.__hubSoReply=function(id,payload){
            var p=pending[id]; if(!p) return; delete pending[id];
            if(p.timer) clearTimeout(p.timer);
            var res; try{ res=JSON.parse(payload); }catch(e){ res=null; }
            deliver(p.ok,p.fail,res);
          };
          function sendRaw(fn,args,ok,fail){
            var id=++seq;
            var timer=setTimeout(function(){
              if(!pending[id]) return; delete pending[id];
              if(fail) fail(new Error('Hub không trả lời dữ liệu Sổ sau 30 giây — bấm Tải lại Sổ.'));
            }, 30000);
            pending[id]={ok:ok,fail:fail,timer:timer};
            try {
              window.chrome.webview.postMessage({id:id, fn:fn, args:args});
            } catch(e) {
              delete pending[id]; clearTimeout(timer);
              if(fail) fail(e);
            }
          }
          function cacheBlocks(res){
            if(!res || !res.blocks) return;
            for(var k in res.blocks)
              if(res.blocks[k] && !res.blocks[k].error) blockCache[k]=res.blocks[k];
          }
          function flushPreloadWaiters(){
            var w=preloadWaiters; preloadWaiters=[];
            w.forEach(function(x){ try{ x(); }catch(e){} });
          }
          function startPreload(){
            if(preloadState) return; preloadState=1;
            sendRaw('getBlocks',[['lp','ccht','vnvc','phieu'],false],
              function(res){ cacheBlocks(res); preloadState=2; flushPreloadWaiters(); },
              function(){ preloadState=2; flushPreloadWaiters(); });
          }
          function call(fn,args,ok,fail){
            if(fn==='getBoot'){
              if(args[0]){ blockCache={}; preloadState=0; }
              sendRaw(fn,args,function(res){ startPreload(); deliver(ok,fail,res); },fail);
              return;
            }
            if(fn==='getBlocks' && !args[1] && Array.isArray(args[0])){
              var names=args[0];
              var serve=function(){
                if(!names.every(function(n){ return !!blockCache[n]; })) return false;
                var blocks={};
                names.forEach(function(n){ blocks[n]=blockCache[n]; });
                var fp=names.length && blockCache[names[0]] ? (blockCache[names[0]].metaFp||'') : '';
                setTimeout(function(){
                  deliver(ok,fail,{blocks:blocks,timing:{},metaFp:fp});
                },0);
                return true;
              };
              if(serve()) return;
              if(preloadState===1){
                preloadWaiters.push(function(){
                  if(!serve()) sendRaw(fn,args,function(res){
                    cacheBlocks(res); deliver(ok,fail,res);
                  },fail);
                });
                return;
              }
            }
            if(fn==='getBlock' && !args[1] && blockCache[args[0]]){
              var env=blockCache[args[0]];
              setTimeout(function(){ deliver(ok,fail,env); },0);
              return;
            }
            sendRaw(fn,args,function(res){
              if(fn==='getBlocks') cacheBlocks(res);
              if(fn==='getBlock' && res && !res.error) blockCache[args[0]]=res;
              deliver(ok,fail,res);
            },fail);
          }
          function runner(ok,fail){
            return new Proxy({}, { get:function(_,prop){
              if(prop==='withSuccessHandler') return function(f){ return runner(f,fail); };
              if(prop==='withFailureHandler') return function(f){ return runner(ok,f); };
              if(prop==='withUserObject') return function(){ return runner(ok,fail); };
              return function(){
                call(String(prop),Array.prototype.slice.call(arguments),ok,fail);
              };
            }});
          }
          window.google={script:{run:runner(null,null)}};
          /* Giu focus o nhap dang go qua lan render dung lai o (khoi du
             lieu ve -> index ve lai toan trang): o moi cung id thi tra
             focus + con tro, phat lai input de dong ket qua tim/loc
             tinh lai. Bam cho khac hoac Enter/Escape thi bo giu. */
          var focusCap=null;
          function capInput(t){
            if(t && t.tagName==='INPUT' && t.id)
              focusCap={id:t.id,el:t,value:t.value,
                sel:(typeof t.selectionStart==='number'?t.selectionStart:null),
                at:Date.now()};
          }
          if(typeof document!=='undefined' && document.addEventListener){
            document.addEventListener('focusin',function(e){ capInput(e.target); },true);
            document.addEventListener('input',function(e){ capInput(e.target); },true);
            document.addEventListener('pointerdown',function(e){
              if(focusCap && e.target!==focusCap.el
                 && !(e.target.closest && e.target.closest('input')))
                focusCap=null;
            },true);
            document.addEventListener('keydown',function(e){
              if(e.key==='Enter' || e.key==='Escape') focusCap=null;
            },true);
            if(typeof MutationObserver!=='undefined' && document.documentElement){
              new MutationObserver(function(){
                if(!focusCap) return;
                if(Date.now()-focusCap.at>10000){ focusCap=null; return; }
                if(document.contains(focusCap.el)) return;
                var el=document.getElementById(focusCap.id);
                if(!el || el===focusCap.el) return;
                if(!el.value && focusCap.value) el.value=focusCap.value;
                var sel=focusCap.sel;
                focusCap.el=el; focusCap.at=Date.now();
                el.focus();
                if(sel!==null && el.setSelectionRange){
                  try{ el.setSelectionRange(sel,sel); }catch(e){}
                }
                el.dispatchEvent(new Event('input',{bubbles:true}));
              }).observe(document.documentElement,{childList:true,subtree:true});
            }
          }
        })();
        """;
}

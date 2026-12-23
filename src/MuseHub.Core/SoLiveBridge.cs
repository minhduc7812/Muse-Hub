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

    /// <summary>Shim google.script.run tiêm trước script Live: giữ nguyên
    /// giao diện/logic index.html, chỉ chuyển lời gọi máy chủ về Hub.</summary>
    public const string ShimJs = """
        (function(){
          var seq=0, pending={};
          window.__hubSoReply=function(id,payload){
            var p=pending[id]; if(!p) return; delete pending[id];
            var res; try{ res=JSON.parse(payload); }catch(e){ res=null; }
            if(res && res.__hubError){ if(p.fail) p.fail(new Error(res.__hubError)); }
            else if(p.ok) p.ok(res);
          };
          function runner(ok,fail){
            return new Proxy({}, { get:function(_,prop){
              if(prop==='withSuccessHandler') return function(f){ return runner(f,fail); };
              if(prop==='withFailureHandler') return function(f){ return runner(ok,f); };
              if(prop==='withUserObject') return function(){ return runner(ok,fail); };
              return function(){
                var id=++seq; pending[id]={ok:ok,fail:fail};
                window.chrome.webview.postMessage(JSON.stringify(
                  {id:id, fn:String(prop), args:Array.prototype.slice.call(arguments)}));
              };
            }});
          }
          window.google={script:{run:runner(null,null)}};
        })();
        """;
}

// Chưng cất ý workflow bền của Sim (simstudioai/sim, kiểm tại nguồn
// 23/12/2026) vào Hub — KHÔNG cài Sim: trùng vai Hub/Hermes/n8n, nặng
// máy văn phòng, tập trung credential, quản trị nằm gói Enterprise.
// Chỉ lấy cơ chế: run ID bền, checkpoint sau từng bước, chống trùng
// (idempotency), human block chờ duyệt không hết hạn tự chạy, lịch sử
// công cụ bền (retry không gọi lại bước đã xong), trace + cảnh báo
// im lặng 15/30/45. Chuẩn: proactivity/workflow-ben-sim-2312/.
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MuseHub.Core;

/// <summary>Một bước trong lượt chạy bền: khóa bước ổn định, kết quả ghi
/// bền để retry/đổi tuyến dùng lại, không thi hành lại bước đã xong.</summary>
public sealed class RunStep
{
    public string Key { get; set; } = "";
    public string State { get; set; } = "xong"; // xong / loi
    public string Result { get; set; } = "";
    public string At { get; set; } = "";
}

/// <summary>Một mốc trace của lượt chạy: ai, lúc nào, việc gì.</summary>
public sealed class RunTrace
{
    public string At { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Station { get; set; } = "";
    public string Detail { get; set; } = "";
}

/// <summary>Lượt chạy bền (durable run): một việc = một RunId ổn định,
/// trạng thái + checkpoint + trace lưu tại máy, Hub khởi động lại không
/// mất lệnh/trạng thái. Trạng thái: cho-claim / dang-chay / cho-duyet /
/// xong / that-bai. Cho-duyet là human block: dừng chờ Cậu/Quan duyệt,
/// KHÔNG hết hạn tự chạy; duyệt xong chạy tiếp từ checkpoint.</summary>
public sealed class DurableRun
{
    public string RunId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Station { get; set; } = "";
    public string State { get; set; } = "cho-claim";
    public string CreatedBy { get; set; } = "";
    public string IdempotencyKey { get; set; } = ""; // request-id người gửi, chống trùng
    public string CreatedAt { get; set; } = "";
    public string UpdatedAt { get; set; } = "";
    public string LastSignalAt { get; set; } = ""; // mốc tín hiệu cuối, đo im lặng
    public string CheckpointStep { get; set; } = ""; // bước xong gần nhất
    public string Checkpoint { get; set; } = ""; // tóm tắt bàn giao sạch
    public string ApprovalTitle { get; set; } = "";
    public string ApprovalDetail { get; set; } = "";
    public string ApprovalDecidedBy { get; set; } = "";
    public string Receipt { get; set; } = "";
    public List<RunStep> Steps { get; set; } = new();
    public List<RunTrace> Trace { get; set; } = new();

    public bool IsActive => State is "cho-claim" or "dang-chay" or "cho-duyet";
    public string StateLabel => State switch
    {
        "cho-claim" => "chờ CLAIM",
        "dang-chay" => "đang chạy",
        "cho-duyet" => "chờ Cậu duyệt (không tự chạy khi hết giờ)",
        "xong" => "xong",
        "that-bai" => "thất bại",
        _ => State,
    };
}

/// <summary>Cảnh báo im lặng theo chuông nhà 15/30/45 phút.</summary>
public sealed record SilenceAlert(string RunId, string Station, string Title,
    int SilentMinutes, int Level, string State);

/// <summary>Kho lượt chạy bền data/workflow-ben.json, ghi nguyên tử .tmp
/// rồi thay như TaskStore/ApprovalStore. Mọi chuyển trạng thái đều qua
/// đây nên giao diện, API 8765 và bộ canh không lệch nhau.</summary>
public sealed class DurableRunStore(string file)
{
    private readonly object _lock = new();
    private const int MaxRuns = 500;
    private const int MaxTrace = 200;

    private static string Stamp(DateTime now) => now.ToString("yyyy-MM-dd HH:mm:ss");
    private static string Clip(string? s, int max)
    {
        var t = (s ?? "").Trim();
        return t.Length > max ? t[..max] : t;
    }

    /// <summary>RunId ổn định từ khóa chống trùng người gửi cấp (mã lệnh
    /// nhà, vd CAI-SO-THAT-2312): gửi lại cùng khóa = cùng RunId, không
    /// đẻ lượt thứ hai. Không cấp khóa thì sinh run- + 12 ký tự.</summary>
    public static string RunIdFor(string? idempotencyKey)
    {
        var k = Clip(idempotencyKey, 120);
        if (k.Length == 0)
            return "run-" + Guid.NewGuid().ToString("N")[..12];
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(k));
        return "run-" + Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    public List<DurableRun> Load()
    {
        lock (_lock) return LoadLocked();
    }

    private List<DurableRun> LoadLocked()
    {
        try
        {
            if (File.Exists(file))
                return JsonSerializer.Deserialize<List<DurableRun>>(File.ReadAllText(file)) ?? new();
        }
        catch { }
        return new();
    }

    private void SaveLocked(List<DurableRun> runs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(runs,
            new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, file, overwrite: true);
    }

    private static void AddTrace(DurableRun run, DateTime now, string kind,
        string station, string detail)
    {
        run.Trace.Add(new RunTrace
        { At = Stamp(now), Kind = kind, Station = station, Detail = Clip(detail, 1000) });
        if (run.Trace.Count > MaxTrace)
            run.Trace.RemoveRange(0, run.Trace.Count - MaxTrace);
        run.UpdatedAt = Stamp(now);
        run.LastSignalAt = Stamp(now);
    }

    /// <summary>Tạo lượt chạy; khóa chống trùng đã có thì trả lượt cũ
    /// (Created=false) — sảnh reset/gửi lại lệnh không thi hành hai lần.</summary>
    public (DurableRun? Run, bool Created, string? Error) Create(
        string? idempotencyKey, string? title, string station,
        string createdBy, DateTime? now = null)
    {
        var t = Clip(title, 300);
        if (t.Length == 0) return (null, false, "thiếu title lượt chạy");
        if (string.IsNullOrWhiteSpace(station))
            return (null, false, "thiếu trạm thi hành");
        var at = now ?? DateTime.Now;
        lock (_lock)
        {
            var all = LoadLocked();
            var runId = RunIdFor(idempotencyKey);
            var old = all.FirstOrDefault(r => r.RunId == runId);
            if (old is not null) return (old, false, null);
            var run = new DurableRun
            {
                RunId = runId, Title = t, Station = station.Trim(),
                CreatedBy = createdBy, IdempotencyKey = Clip(idempotencyKey, 120),
                CreatedAt = Stamp(at),
            };
            AddTrace(run, at, "tao", createdBy, t);
            all.Add(run);
            if (all.Count > MaxRuns)
            {
                // Chỉ dọn lượt đã khép cũ nhất; lượt đang sống không bao giờ bị dọn.
                var closed = all.Where(r => !r.IsActive)
                    .OrderBy(r => r.UpdatedAt).ToList();
                foreach (var c in closed)
                {
                    if (all.Count <= MaxRuns) break;
                    all.Remove(c);
                }
            }
            SaveLocked(all);
            return (run, true, null);
        }
    }

    /// <summary>Quan thấy tất cả; trạm khác chỉ lượt của chính trạm.</summary>
    public List<DurableRun> VisibleFor(string? station)
    {
        var all = Load();
        var list = string.IsNullOrWhiteSpace(station) || station == "Quan"
            ? all : all.Where(r => r.Station == station).ToList();
        return list.OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.UpdatedAt).ToList();
    }

    public int ActiveCount => Load().Count(r => r.IsActive);

    private (DurableRun? Run, string? Error) Mutate(
        string? runId, Func<DurableRun, string?> apply)
    {
        lock (_lock)
        {
            var all = LoadLocked();
            var run = all.FirstOrDefault(r => r.RunId == (runId ?? "").Trim());
            if (run is null) return (null, "không thấy lượt chạy " + runId);
            var error = apply(run);
            if (error is not null) return (null, error);
            SaveLocked(all);
            return (run, null);
        }
    }

    private static string? RequireStation(DurableRun run, string station) =>
        run.Station == station ? null
            : $"lượt gán cho {run.Station}, {station} không thi hành thay được";

    /// <summary>CLAIM: cho-claim → dang-chay. Trạm được gán CLAIM lại khi
    /// đang chạy là idempotent (trả lượt hiện tại, không lỗi, không trùng).</summary>
    public (DurableRun? Run, string? Error) Claim(
        string? runId, string station, DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        return Mutate(runId, run =>
        {
            if (RequireStation(run, station) is { } e) return e;
            if (run.State == "dang-chay") { AddTrace(run, at, "claim-lai", station, "CLAIM lại, giữ nguyên lượt"); return null; }
            if (run.State != "cho-claim")
                return $"lượt đang ở trạng thái «{run.StateLabel}», không CLAIM được";
            run.State = "dang-chay";
            AddTrace(run, at, "claim", station, "CLAIM thi hành");
            return null;
        });
    }

    /// <summary>Checkpoint sau một bước: ghi kết quả bước bền + tóm tắt
    /// bàn giao. Bước đã ghi rồi thì trả kết quả cũ (AlreadyDone=true),
    /// retry không thi hành lại bước đó.</summary>
    public (DurableRun? Run, bool AlreadyDone, string? Error) Checkpoint(
        string? runId, string station, string? stepKey, string? result,
        string? summary, DateTime? now = null)
    {
        var key = Clip(stepKey, 120);
        if (key.Length == 0) return (null, false, "thiếu khóa bước (step)");
        var at = now ?? DateTime.Now;
        var already = false;
        var (run, error) = Mutate(runId, r =>
        {
            if (RequireStation(r, station) is { } e) return e;
            if (r.State != "dang-chay")
                return $"lượt đang ở trạng thái «{r.StateLabel}», checkpoint cần đang chạy";
            var old = r.Steps.FirstOrDefault(s => s.Key == key);
            if (old is not null)
            {
                already = true;
                AddTrace(r, at, "checkpoint-trung", station,
                    $"bước {key} đã xong trước đó, dùng lại kết quả cũ");
                return null;
            }
            r.Steps.Add(new RunStep
            { Key = key, Result = Clip(result, 4000), At = Stamp(at) });
            r.CheckpointStep = key;
            if (!string.IsNullOrWhiteSpace(summary))
                r.Checkpoint = Clip(summary, 4000);
            AddTrace(r, at, "checkpoint", station, $"xong bước {key}");
            return null;
        });
        return (run, already, error);
    }

    /// <summary>Human block: trạm dừng lượt chờ Cậu/Quan duyệt (tiền/hướng/
    /// chất lượng cuối). Không đặt hạn tự chạy — chờ bao lâu cũng đứng yên
    /// ở checkpoint cho tới khi có quyết định.</summary>
    public (DurableRun? Run, string? Error) RequestApproval(
        string? runId, string station, string? title, string? detail,
        DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        return Mutate(runId, run =>
        {
            if (RequireStation(run, station) is { } e) return e;
            if (run.State != "dang-chay")
                return $"lượt đang ở trạng thái «{run.StateLabel}», xin duyệt cần đang chạy";
            run.State = "cho-duyet";
            run.ApprovalTitle = Clip(title, 300);
            run.ApprovalDetail = Clip(detail, 4000);
            AddTrace(run, at, "xin-duyet", station,
                run.ApprovalTitle.Length > 0 ? run.ApprovalTitle : "xin duyệt");
            return null;
        });
    }

    /// <summary>Quyết human block: duyệt → chạy tiếp từ checkpoint;
    /// từ chối → thất bại kèm ghi chú. Chỉ Quan/Cậu quyết, trạm không tự
    /// duyệt lượt của mình; quyết rồi không đổi lại.</summary>
    public (DurableRun? Run, string? Error) DecideApproval(
        string? runId, bool approve, string? note, string decidedBy,
        DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        return Mutate(runId, run =>
        {
            if (decidedBy == run.Station)
                return "trạm không tự duyệt lượt của mình";
            if (run.State != "cho-duyet")
                return $"lượt đang ở trạng thái «{run.StateLabel}», không có cổng duyệt đang chờ";
            run.ApprovalDecidedBy = decidedBy;
            if (approve)
            {
                run.State = "dang-chay";
                AddTrace(run, at, "duyet", decidedBy,
                    "duyệt, chạy tiếp từ checkpoint " +
                    (run.CheckpointStep.Length > 0 ? run.CheckpointStep : "(chưa có bước)") +
                    (string.IsNullOrWhiteSpace(note) ? "" : " — " + Clip(note, 500)));
            }
            else
            {
                run.State = "that-bai";
                run.Receipt = "Cậu/Quan từ chối tại cổng duyệt" +
                    (string.IsNullOrWhiteSpace(note) ? "" : ": " + Clip(note, 1000));
                AddTrace(run, at, "tu-choi", decidedBy, run.Receipt);
            }
            return null;
        });
    }

    /// <summary>Khép lượt: xong kèm biên nhận, hoặc thất bại kèm lý do.
    /// Khép lại lượt đã khép cùng kết quả là idempotent.</summary>
    public (DurableRun? Run, string? Error) Complete(
        string? runId, string station, bool ok, string? receipt,
        DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        var target = ok ? "xong" : "that-bai";
        return Mutate(runId, run =>
        {
            if (RequireStation(run, station) is { } e) return e;
            if (run.State == target) return null; // gửi lại biên nhận cũ
            if (!run.IsActive || run.State == "cho-duyet")
                return $"lượt đang ở trạng thái «{run.StateLabel}», không khép được";
            run.State = target;
            run.Receipt = Clip(receipt, 4000);
            AddTrace(run, at, ok ? "xong" : "that-bai", station, run.Receipt);
            return null;
        });
    }

    /// <summary>Chuyển việc sang trạm khác kèm tóm tắt ngữ cảnh (ý
    /// muse-switcher: trạm chạm trần/đóng băng thì chuyển, không mất
    /// checkpoint/bước đã xong). Chỉ lượt chờ CLAIM/đang chạy; lượt chờ
    /// duyệt đứng yên chờ Cậu phán, không chuyển lén qua cổng duyệt.
    /// Trạm nhận CLAIM lại từ đầu lượt, bước đã xong giữ nguyên.</summary>
    public (DurableRun? Run, string? Error) Transfer(
        string? runId, string? toStation, string? summary, string by,
        DateTime? now = null)
    {
        var to = Stations.Canonical(toStation ?? "");
        if (to is null) return (null, "trạm nhận việc chuyển không hợp lệ");
        var at = now ?? DateTime.Now;
        return Mutate(runId, run =>
        {
            if (run.State == "cho-duyet")
                return "lượt đang chờ Cậu duyệt, không chuyển qua cổng duyệt";
            if (!run.IsActive)
                return $"lượt đã khép ({run.StateLabel}), không chuyển được";
            if (run.Station == to)
                return $"lượt đã ở trạm {to}";
            var from = run.Station;
            run.Station = to;
            run.State = "cho-claim";
            var note = Clip(summary, 4000);
            if (note.Length > 0)
                run.Checkpoint = (run.Checkpoint.Length > 0
                    ? run.Checkpoint + " | " : "") + "Chuyển từ " + from + ": " + note;
            AddTrace(run, at, "chuyen-viec", by,
                $"chuyển {from} → {to}" + (note.Length > 0 ? ": " + note : ""));
            return null;
        });
    }

    /// <summary>Cảnh báo im lặng 15/30/45: lượt chờ CLAIM/đang chạy quá
    /// mốc không tín hiệu. Lượt chờ duyệt KHÔNG cảnh báo im lặng — đang
    /// chờ người, không phải trạm im; và không bao giờ tự chạy tiếp.</summary>
    public List<SilenceAlert> SilenceAlerts(DateTime? now = null)
    {
        var at = now ?? DateTime.Now;
        var alerts = new List<SilenceAlert>();
        foreach (var run in Load())
        {
            if (run.State is not ("cho-claim" or "dang-chay")) continue;
            if (!DateTime.TryParse(run.LastSignalAt, out var last)) continue;
            var silent = (int)(at - last).TotalMinutes;
            var level = silent >= 45 ? 45 : silent >= 30 ? 30 : silent >= 15 ? 15 : 0;
            if (level > 0)
                alerts.Add(new SilenceAlert(run.RunId, run.Station, run.Title,
                    silent, level, run.State));
        }
        return alerts.OrderByDescending(a => a.Level)
            .ThenByDescending(a => a.SilentMinutes).ToList();
    }

    public static string Summary(IEnumerable<DurableRun> runs)
    {
        var list = runs.ToList();
        return $"Lượt bền: {list.Count} · chờ CLAIM {list.Count(r => r.State == "cho-claim")}" +
            $" · đang chạy {list.Count(r => r.State == "dang-chay")}" +
            $" · chờ duyệt {list.Count(r => r.State == "cho-duyet")}" +
            $" · xong {list.Count(r => r.State == "xong")}" +
            $" · thất bại {list.Count(r => r.State == "that-bai")}";
    }
}

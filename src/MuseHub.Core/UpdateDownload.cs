// 1.1.48 sửa updater treo vòng lặp (Cậu báo 10:08 25/12/2026):
// bản cũ tải exe ~157MB bằng GetByteArrayAsync (nạp hết vào RAM, không
// tiến trình/hủy) rồi VerifySha256 + WriteAllBytes + Copy đồng bộ trên
// luồng giao diện -> giao diện treo cứng, mở lại lại tải lại thành vòng lặp.
// Module này: tải streaming từng khúc ghi thẳng file .part, băm SHA-256
// tăng dần ngay khi tải, báo tiến trình %, hủy được, lỗi/hủy xoá .part,
// khớp SHA mới đổi tên thành .new. Cầu chì UpdateAttemptStore đếm lượt
// tự động theo từng phiên bản: quá trần thì dừng tự động (Cậu bấm tay vẫn
// chạy), hết vòng lặp đứng máy. Không đụng dữ liệu/Sổ/hồ sơ.
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace MuseHub.Core;

public sealed record UpdateProgress(string Phase, long Downloaded, long Total)
{
    public int Percent => Total > 0
        ? (int)Math.Clamp(Downloaded * 100 / Total, 0, 100) : 0;
    public string Describe() => Total > 0
        ? $"{Phase} {Percent}% ({Downloaded / 1048576.0:0.0}/{Total / 1048576.0:0.0} MB)"
        : $"{Phase} {Downloaded / 1048576.0:0.0} MB";
}

public static class UpdateDownload
{
    public const int ChunkBytes = 128 * 1024;

    /// <summary>Tải streaming exe mới về <paramref name="newExe"/> qua file
    /// .part, kiểm SHA-256 tăng dần; khớp mới đổi tên .part -> .new.
    /// Hủy/lỗi/SHA lệch: xoá .part, không để file dở. Trả số byte đã tải.</summary>
    public static async Task<long> DownloadAsync(HttpClient http, string url,
        string newExe, string expectedSha256,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var part = newExe + ".part";
        try
        {
            using var resp = await http.GetAsync(url,
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? 0;
            await using var src = await resp.Content.ReadAsStreamAsync(ct)
                .ConfigureAwait(false);
            await using var dst = new FileStream(part, FileMode.Create,
                FileAccess.Write, FileShare.None, ChunkBytes, useAsync: true);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[ChunkBytes];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf.AsMemory(), ct)
                       .ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                sha.AppendData(buf, 0, n);
                done += n;
                progress?.Report(new UpdateProgress("Đang tải bản mới", done, total));
            }
            await dst.FlushAsync(ct).ConfigureAwait(false);
            dst.Close();
            progress?.Report(new UpdateProgress("Kiểm SHA-256", done, total));
            var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!string.Equals(hex, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 bản mới không khớp, dừng cập nhật.");
            File.Move(part, newExe, overwrite: true);
            return done;
        }
        catch
        {
            try { if (File.Exists(part)) File.Delete(part); } catch { }
            throw;
        }
    }

    /// <summary>Chép file streaming ngoài luồng giao diện (sao lưu .old),
    /// báo tiến trình, hủy được. Không nạp cả file vào RAM.</summary>
    public static async Task CopyAsync(string from, string to,
        IProgress<UpdateProgress>? progress = null,
        CancellationToken ct = default)
    {
        var total = new FileInfo(from).Length;
        await using var src = new FileStream(from, FileMode.Open,
            FileAccess.Read, FileShare.ReadWrite, ChunkBytes, useAsync: true);
        await using var dst = new FileStream(to, FileMode.Create,
            FileAccess.Write, FileShare.None, ChunkBytes, useAsync: true);
        var buf = new byte[ChunkBytes];
        long done = 0;
        int n;
        while ((n = await src.ReadAsync(buf.AsMemory(), ct)
                   .ConfigureAwait(false)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
            done += n;
            progress?.Report(new UpdateProgress("Sao lưu bản cũ", done, total));
        }
        await dst.FlushAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Kiểm SHA-256 file theo streaming, không ReadAllBytes.</summary>
    public static bool VerifyFileSha256Streaming(string file, string? expected)
    {
        try
        {
            if (expected is not { Length: 64 } || !File.Exists(file)) return false;
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite, ChunkBytes);
            using var sha = SHA256.Create();
            var hex = Convert.ToHexString(sha.ComputeHash(fs)).ToLowerInvariant();
            return string.Equals(hex, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

/// <summary>Cầu chì chống vòng lặp cập nhật: ghi data/cap-nhat-luot.json
/// {version, attempts, lastUtc}. Tự động tối đa MaxAutoAttempts lượt cho
/// cùng một phiên bản trong cửa sổ WindowHours; quá trần thì không tự tải
/// nữa (ghi rõ trên giao diện), Cậu bấm tay vẫn thử lại được. Ghi lượt
/// TRƯỚC khi tải nên treo/đóng cứng giữa chừng vẫn tính lượt.</summary>
public sealed class UpdateAttemptStore(string file)
{
    public const int MaxAutoAttempts = 2;
    public const int WindowHours = 6;

    public sealed record State(string Version, int Attempts, DateTime LastUtc);

    public State? Load()
    {
        try
        {
            if (!File.Exists(file)) return null;
            return JsonSerializer.Deserialize<State>(File.ReadAllText(file));
        }
        catch { return null; }
    }

    public bool ShouldAutoAttempt(string version, DateTime nowUtc)
    {
        var s = Load();
        if (s is null || s.Version != version) return true;
        if (nowUtc - s.LastUtc > TimeSpan.FromHours(WindowHours)) return true;
        return s.Attempts < MaxAutoAttempts;
    }

    public State RecordAttempt(string version, DateTime nowUtc)
    {
        var s = Load();
        var next = s is not null && s.Version == version
            && nowUtc - s.LastUtc <= TimeSpan.FromHours(WindowHours)
            ? new State(version, s.Attempts + 1, nowUtc)
            : new State(version, 1, nowUtc);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, JsonSerializer.Serialize(next));
        return next;
    }

    public void Clear()
    {
        try { if (File.Exists(file)) File.Delete(file); } catch { }
    }

    public static string FilePath(string dataDir) =>
        Path.Combine(dataDir, "cap-nhat-luot.json");
}

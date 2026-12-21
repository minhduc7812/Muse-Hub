using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MuseHub.Core;

/// <summary>Công cụ tải truyện của nhà (bộ tải V2 cao-sach-nha.py) gán vào Hub v22.</summary>
public static class TaiTruyen
{
    public static string Slug(string? ten)
    {
        var s = (ten ?? "").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in s)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c == 'đ') { sb.Append('d'); continue; }
            sb.Append(char.IsLetterOrDigit(c) ? c : '-');
        }
        var slug = Regex.Replace(sb.ToString(), "-+", "-").Trim('-');
        return slug.Length == 0 ? "truyen" : slug;
    }

    public static List<string> ParseLinks(string? text) =>
        (text ?? "").Split(new[] { '\n', '\r', ' ', '\t', ';', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.StartsWith("http://") || x.StartsWith("https://") || x.StartsWith("file://"))
            .Distinct().ToList();

    public static string? Validate(string? ten, IReadOnlyList<string> links)
    {
        if (string.IsNullOrWhiteSpace(ten)) return "Nhập tên bộ truyện.";
        if (links.Count == 0) return "Dán ít nhất 1 link chương (http/https), mỗi dòng 1 link.";
        return null;
    }

    public static string OutDir(string dataDir, string ten) =>
        Path.Combine(dataDir, "tai-truyen", Slug(ten));

    /// <summary>Ghi job/candidates/urls cho cao-sach-nha.py. Neo: 2 nguồn cùng book_id=slug
    /// (Cậu chọn đích danh bộ+link trong Hub = giao đích danh theo cổng nhà).</summary>
    public static (string Job, string Candidates, string Urls) WriteJobFiles(string outDir, string ten, IReadOnlyList<string> links)
    {
        Directory.CreateDirectory(outDir);
        var job = Path.Combine(outDir, "job.json");
        var cand = Path.Combine(outDir, "candidates.json");
        var urls = Path.Combine(outDir, "urls.txt");
        File.WriteAllText(job, JsonSerializer.Serialize(new { ten_viet = ten.Trim(), book_id = Slug(ten) }));
        File.WriteAllText(cand, JsonSerializer.Serialize(new[]
        {
            new { nguon = "hub-cau-chon", book_id = Slug(ten), url = links[0] },
            new { nguon = "hub-link-truc-tiep", book_id = Slug(ten), url = links[0] },
        }));
        File.WriteAllText(urls, string.Join("\n", links));
        return (job, cand, urls);
    }

    public static string[][] Commands(string script, string outDir, string job, string cand, string urls) => new[]
    {
        new[] { script, "neo", "--job", job, "--candidates", cand, "--out", Path.Combine(outDir, "neo.json") },
        new[] { script, "tai", "--neo", Path.Combine(outDir, "neo.json"), "--urls", urls, "--out", outDir, "--delay", "0.2" },
        new[] { script, "kiem", "--dir", outDir },
    };

    /// <summary>Đọc tiến độ từ log bộ tải: "TAI 12/100 chuong" hoặc lỗi/dừng RAM.</summary>
    public static (int Done, int Total)? ParseProgress(string? line)
    {
        var m = Regex.Match(line ?? "", @"TAI\s+(\d+)/(\d+)");
        return m.Success ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)) : null;
    }

    public static int CountDownloaded(string outDir) =>
        Directory.Exists(outDir) ? Directory.GetFiles(outDir, "chuong-*.txt").Count(f => new FileInfo(f).Length > 0) : 0;
}

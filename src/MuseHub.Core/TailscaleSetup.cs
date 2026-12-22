// Module lõi tái dùng từ bản cũ (TailscaleSetup.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
namespace MuseHub.Core;

/// <summary>V38: Hub tự cài/đăng nhập Tailscale máy văn phòng.
/// Tải bộ cài CHÍNH THỨC pkgs.tailscale.com, chạy cài (Windows hỏi UAC —
/// Cậu bấm Yes), rồi `tailscale up` mở trình duyệt đăng nhập; Cậu chỉ chọn
/// Google minhduc7812@gmail.com. Hub chờ IP 100.x rồi mở kênh chung.
/// Không lưu mật khẩu/khóa đăng nhập.</summary>
public static class TailscaleSetup
{
    public const string OfficialInstallerUrl =
        "https://pkgs.tailscale.com/stable/tailscale-setup-latest.exe";
    public const string LoginEmail = "minhduc7812@gmail.com";
    public const string Hostname = "muse-hub-van-phong";
    public const string InstallerFileName = "tailscale-setup-latest.exe";
    public const long MinInstallerBytes = 1_000_000;

    /// <summary>Đường dẫn tailscale.exe thường gặp trên Windows.</summary>
    public static IReadOnlyList<string> ExeCandidates(string? programFiles = null) => new[]
    {
        Path.Combine(programFiles ?? @"C:\Program Files", "Tailscale", "tailscale.exe"),
        @"C:\Program Files (x86)\Tailscale\tailscale.exe",
        "tailscale",
    };

    public static string? FindExe(Func<string, bool> exists, string? programFiles = null)
    {
        foreach (var c in ExeCandidates(programFiles))
            if (c != "tailscale" && exists(c)) return c;
        return null;
    }

    /// <summary>Đã có file cài đặt thật tại máy (không tính PATH).</summary>
    public static bool IsInstalled(Func<string, bool> exists, string? programFiles = null) =>
        ExeCandidates(programFiles).Take(2).Any(exists);

    public static string InstallerArgs => "/quiet /norestart"; // WiX Burn bundle: /S không phải cờ silent, nút bấm không thấy gì
    public static string GuiExeName => "tailscale-ipn.exe";
    /// <summary>V40: `tailscale up` in URL đăng nhập ra stdout, KHÔNG tự mở trình duyệt khi chạy ẩn — phải bắt URL này mở trình duyệt.</summary>
    public static string? ParseAuthUrl(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(output, @"https://login\.tailscale\.com/[^\s\x22<>]+");
        return m.Success ? m.Value.TrimEnd('.', ',', ')') : null;
    }
    public static bool InstallSucceeded(int exitCode, bool exeExistsAfter) => exeExistsAfter && (exitCode == 0 || exitCode == 3010);
    public static string UpArgs => $"up --hostname={Hostname}";
    public static string IpArgs => "ip -4";

    public enum State { NotInstalled, NeedsLogin, Connected }

    public static State Decide(bool installed, string? ip) =>
        ip is not null ? State.Connected
        : installed ? State.NeedsLogin
        : State.NotInstalled;

    public static string Describe(State state, string? ip) => state switch
    {
        State.Connected => $"Tailscale: ĐÃ NỐI {ip} — máy văn phòng trong tailnet {LoginEmail}, kênh chung Hub mở tại IP này.",
        State.NeedsLogin => $"Tailscale: đã cài, chưa đăng nhập — Hub mở đăng nhập, Cậu chọn Google {LoginEmail}.",
        _ => $"Tailscale: chưa cài — Hub tự tải bộ cài chính thức, Cậu chỉ bấm Yes (UAC) rồi chọn Google {LoginEmail}.",
    };

    public static string LoginInstruction =>
        $"Trình duyệt đăng nhập Tailscale sắp mở: chọn Google {LoginEmail} (cùng tài khoản điện thoại). Hub tự chờ IP 100.x, không cần thao tác thêm.";

    public static bool InstallerLooksValid(long bytes) => bytes >= MinInstallerBytes;
}

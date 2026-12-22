// Module lõi tái dùng từ bản cũ (N8nPasswordReset.cs), chép sang cây app mới 22/12/2026.
// Vỏ/giao diện 1.0.0 viết mới hoàn toàn; file bản cũ không bị sửa.
namespace MuseHub.Core;

// V39: nút Đặt lại mật khẩu n8n trong Hub (Cậu quên mật khẩu n8n tại máy).
// Đường chính thức n8n: `n8n user-management:reset` chạy trong container
// Docker — xoá tài khoản người dùng/lời mời, chủ sở hữu tạo lại ở trang
// thiết lập đầu tiên; workflow + credential GIỮ NGUYÊN. Hub sao lưu
// workflow + credential ra data\ai-local\n8n-backup-<giờ>\ TRƯỚC khi reset,
// sao lưu hỏng thì DỪNG, không reset. Không mất workflow.
public static class N8nPasswordReset
{
    public const string ContainerName = "n8n";
    public const string ImageHint = "n8nio/n8n";
    public const string SetupUrl = "http://127.0.0.1:5678/";
    public const string OwnerEmail = "minhduc7812@gmail.com";
    public const int WaitSeconds = 60;
    public const int PollSeconds = 5;

    // Lệnh reset đúng cú pháp n8n (dấu hai chấm), chạy user node trong container.
    public static string ResetArgs(string container = ContainerName) =>
        $"exec -u node {container} n8n user-management:reset";

    public static string RestartArgs(string container = ContainerName) =>
        $"restart {container}";

    public static string StartArgs(string container = ContainerName) =>
        $"start {container}";

    // Sao lưu trong container trước, rồi docker cp về máy (data\ai-local\...).
    public static string BackupWorkflowsArgs(string container, string stamp) =>
        $"exec -u node {container} n8n export:workflow --all --output=/home/node/.n8n/backup-workflows-{stamp}.json";

    public static string BackupCredentialsArgs(string container, string stamp) =>
        $"exec -u node {container} n8n export:credentials --all --output=/home/node/.n8n/backup-credentials-{stamp}.json";

    public static string CopyOutArgs(string container, string stamp, string kind, string hostDir) =>
        $"cp {container}:/home/node/.n8n/backup-{kind}-{stamp}.json \"{Path.Combine(hostDir, $"backup-{kind}-{stamp}.json")}\"";

    public static string BackupDir(string dataDir, string stamp) =>
        Path.Combine(dataDir, "ai-local", $"n8n-backup-{stamp}");

    public static string Stamp(DateTime now) => now.ToString("yyyyMMdd-HHmmss");

    // Tìm container n8n từ `docker ps -a --format "{{.Names}} {{.Image}}"`:
    // ưu tiên tên đúng "n8n", sau đó container chạy image n8nio/n8n.
    public static string? FindContainer(string? dockerPsOutput)
    {
        if (string.IsNullOrWhiteSpace(dockerPsOutput)) return null;
        string? byImage = null;
        foreach (var line in dockerPsOutput.Split('\n'))
        {
            var parts = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            var name = parts[0].TrimStart('/');
            if (name.Equals(ContainerName, StringComparison.OrdinalIgnoreCase)) return name;
            if (byImage is null && parts.Length > 1 &&
                parts[1].Contains(ImageHint, StringComparison.OrdinalIgnoreCase))
                byImage = name;
        }
        return byImage;
    }

    public const string PsArgs = "ps -a --format \"{{.Names}} {{.Image}}\"";

    // Hộp xác nhận trước khi reset: nói rõ xoá gì, giữ gì, sao lưu ở đâu.
    public static string ConfirmText(string container, string backupDir) =>
        $"Đặt lại mật khẩu n8n (container \"{container}\")?\n\n" +
        "Hub sẽ: (1) sao lưu workflow + credential vào\n" + backupDir + "\n" +
        "(2) chạy n8n user-management:reset trong container,\n" +
        "(3) khởi động lại n8n và mở trang tạo tài khoản chủ mới.\n\n" +
        "Workflow + credential GIỮ NGUYÊN, không mất. Chỉ tài khoản người dùng/" +
        "lời mời bị xoá — Cậu tạo lại tài khoản chủ " + OwnerEmail +
        " + mật khẩu mới ở trang thiết lập. Sao lưu hỏng Hub dừng, không reset.";

    public static string DoneText(string backupDir) =>
        "Đã đặt lại mật khẩu n8n: sao lưu tại " + backupDir +
        ". Trang tạo tài khoản chủ mới đã mở — nhập " + OwnerEmail +
        " + mật khẩu mới. Workflow cũ giữ nguyên.";

    public static string BackupFailedText(string detail) =>
        "Sao lưu n8n hỏng nên Hub DỪNG, chưa reset mật khẩu (không đụng workflow): " + detail;

    // Reset chỉ coi đạt khi lệnh exit 0; output n8n thường có dòng xác nhận.
    public static bool ResetSucceeded(int exitCode, string? output) => exitCode == 0;
}

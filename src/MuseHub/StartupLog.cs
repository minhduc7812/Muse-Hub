// Log khoi dong 1.1.59: moi buoc mo Hub ghi vao
// %LocalAppData%\MuseHub\khoi-dong.log de crash khong con im lang.
using System.IO;

namespace MuseHub;

public static class StartupLog
{
    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MuseHub", "khoi-dong.log");

    public static void Write(string step)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
            File.AppendAllText(LogPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [pid {Environment.ProcessId}] {step}\n");
        }
        catch { /* ghi log loi thi bo qua, khong vo khoi dong */ }
    }

    public static void WriteError(string step, Exception ex) =>
        Write($"LOI {step}: {ex}");
}

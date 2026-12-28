using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace MuseHub;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (!SingleInstance.TryAcquire())
        {
            Shutdown();
            return;
        }
        base.OnStartup(e);
        new MainWindow().StartInTray();
        // Lưới an toàn: lỗi giao diện không được làm thoát app mất việc đang dở.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MuseHub");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "loi-giao-dien.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {e.Exception}\n\n");
        }
        catch { /* ghi log lỗi thì bỏ qua, vẫn giữ app sống */ }
        System.Windows.MessageBox.Show(
            "Hub gặp lỗi ở thao tác vừa rồi nhưng vẫn giữ nguyên, không thoát.\n" +
            "Chi tiết ghi tại %LocalAppData%\\MuseHub\\loi-giao-dien.log\n\n" + e.Exception.Message,
            "Muse Hub", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
        e.Handled = true;
    }
}

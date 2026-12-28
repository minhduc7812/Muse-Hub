using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace MuseHub;

public partial class App : System.Windows.Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // 1.1.59: dang ky luoi loi TRUOC khi dung MainWindow.
        // Ban cu dang ky sau ctor+StartVisible nen loi trong ctor
        // (InitializeComponent/WebView2/store) chet im lang, khong log.
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                StartupLog.WriteError("AppDomain.UnhandledException", ex);
        };
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            StartupLog.WriteError("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };
        StartupLog.Write("=== Muse Hub 1.1.59 bat dau khoi dong ===");
        StartupLog.Write($"exe={Environment.ProcessPath}");
        base.OnStartup(e);
        try
        {
            if (!SingleInstance.TryAcquire())
            {
                StartupLog.Write("Da co ban Hub dang chay: da kich hoat ban dau, ban nay thoat.");
                Shutdown();
                return;
            }
            StartupLog.Write("SingleInstance: ban dau, mo cua so cho.");
            // Cua so cho hien ngay de Cau biet app dang mo; ctor MainWindow
            // nang (store/kenh/WebView2) chay sau khi cua so cho da ve.
            var splash = new Window
            {
                Title = "Muse Hub 1.1.59",
                Width = 420, Height = 160,
                WindowStartupLocation = WindowStartupLocation.CenterScreen,
                ResizeMode = ResizeMode.NoResize,
                Content = new TextBlock
                {
                    Text = "Muse Hub đang mở…",
                    FontSize = 20,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            splash.Show();
            // Cho WPF ve cua so cho truoc khi ctor nang chan UI thread.
            Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
            StartupLog.Write("Dang dung MainWindow (InitializeComponent/store/kenh)...");
            var main = new MainWindow();
            StartupLog.Write("MainWindow dung xong, hien cua so chinh.");
            main.StartVisible();
            splash.Close();
            StartupLog.Write("Cua so chinh da hien. Khoi dong xong.");
        }
        catch (Exception ex)
        {
            StartupLog.WriteError("Khoi dong that bai", ex);
            System.Windows.MessageBox.Show(
                "Muse Hub không mở được.\n\n" +
                ex.GetType().Name + ": " + ex.Message + "\n\n" +
                "Chi tiết ghi tại:\n" + StartupLog.LogPath + "\n\n" +
                "Chụp hộp này gửi Quản gia để sửa đúng lỗi.",
                "Muse Hub 1.1.59 — lỗi khởi động",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        StartupLog.WriteError("DispatcherUnhandledException", e.Exception);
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

using System.IO;
using System.Text;

namespace PixelWatchPodcastManager.App;

public partial class App : System.Windows.Application
{
    private static readonly string LogDirectory =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PixelWatchPodcastManager");
    private static readonly string LogPath = Path.Combine(LogDirectory, "startup.log");

    protected override void OnStartup(System.Windows.StartupEventArgs e)
    {
        RegisterExceptionLogging();
        WriteLog("========== Application startup ==========");
        WriteLog($"Version: {System.Reflection.Assembly.GetExecutingAssembly().GetName().Version}");
        WriteLog($"Base directory: {AppContext.BaseDirectory}");
        WriteLog($"OS: {Environment.OSVersion}");

        base.OnStartup(e);

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            WriteLog("Main window created and shown successfully.");
        }
        catch (Exception ex)
        {
            WriteLog("FATAL: Main window startup failed.", ex);
            System.Windows.MessageBox.Show(
                $"Pixel Watch Podcast Manager could not start.\n\nA diagnostic log was saved here:\n{LogPath}\n\n{ex.Message}",
                "Startup failed", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    private void RegisterExceptionLogging()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            WriteLog("Unhandled WPF dispatcher exception.", args.Exception);
            System.Windows.MessageBox.Show(
                $"An unexpected application error occurred.\n\nDiagnostic log:\n{LogPath}\n\n{args.Exception.Message}",
                "Application error", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            WriteLog($"Unhandled AppDomain exception. IsTerminating={args.IsTerminating}",
                args.ExceptionObject as Exception);

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteLog("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };
    }

    internal static void WriteLog(string message, Exception? exception = null)
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            var entry = $"[{DateTimeOffset.Now:O}] {message}";
            if (exception is not null)
                entry += Environment.NewLine + exception;
            File.AppendAllText(LogPath, entry + Environment.NewLine + Environment.NewLine, Encoding.UTF8);
        }
        catch
        {
            // Logging must never prevent the application from starting.
        }
    }
}

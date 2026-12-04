using System.IO;
using System.Windows;

namespace DesktopCalendarGlass;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(true, @"Global\DesktopCalendarGlassNativeMutex", out bool created);
        if (!created)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            LogError("UI Unhandled", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) LogError("Domain Unhandled", ex);
        };

        var win = new MainWindow();
        MainWindow = win;
        win.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public static void LogError(string tag, Exception ex)
    {
        try
        {
            var logDir = Path.Combine(ResolveDataRoot(), "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "native_widget.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{tag}] {ex}\r\n");
        }
        catch { }
    }

    public static string ResolveDataRoot()
    {
        var baseDir = AppContext.BaseDirectory;
        var current = new DirectoryInfo(baseDir);
        for (int i = 0; i < 6 && current != null; i++)
        {
            if (Directory.Exists(Path.Combine(current.FullName, "data")))
                return current.FullName;
            current = current.Parent;
        }
        return baseDir;
    }
}

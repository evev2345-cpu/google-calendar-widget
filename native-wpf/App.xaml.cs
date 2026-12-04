using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using DesktopCalendarGlass.Interop;
using DesktopCalendarGlass.Models;
using DesktopCalendarGlass.Services;
using Forms = System.Windows.Forms;

namespace DesktopCalendarGlass;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private Forms.NotifyIcon? _tray;
    private Win32Desktop.DesktopClickWatcher? _clickWatcher;

    public string DataDir { get; private set; } = "";
    public string AppearancePath { get; private set; } = "";
    public string GeometryPath { get; private set; } = "";
    public I18nService I18n { get; private set; } = null!;
    public GoogleAuthService Auth { get; private set; } = null!;
    public GoogleCalendarService Calendar { get; private set; } = null!;
    public AppearanceSettings Settings { get; set; } = new();
    public WindowGeometry Geom { get; set; } = new();
    public int ViewYear { get; set; }
    public int ViewMonth { get; set; }

    public MainWindow? DesktopWindow { get; private set; }
    public MainWindow? InteractiveWindow { get; private set; }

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

        var root = ResolveDataRoot();
        DataDir = Path.Combine(root, "data");
        Directory.CreateDirectory(DataDir);
        AppearancePath = Path.Combine(DataDir, "appearance.json");
        GeometryPath = Path.Combine(DataDir, "widget_window.json");

        I18n = new I18nService(AppContext.BaseDirectory);
        Auth = new GoogleAuthService(DataDir);
        Calendar = new GoogleCalendarService(Auth, DataDir);

        var now = DateTime.Now;
        ViewYear = now.Year;
        ViewMonth = now.Month;

        LoadSettings();
        LoadGeometry();
        InitTray();

        _clickWatcher = new Win32Desktop.DesktopClickWatcher((x, y) =>
        {
            if (InteractiveWindow == null)
                DesktopWindow?.OnDesktopLeftClick(x, y);
        });
        _clickWatcher.Start();

        // Permanent desktop-layer calendar window (stays in WorkerW forever, never detached)
        DesktopWindow = new MainWindow(this, isInteractiveOverlay: false);
        MainWindow = DesktopWindow;
        DesktopWindow.Show();
    }

    public void LoadSettings()
    {
        try
        {
            if (File.Exists(AppearancePath))
            {
                var loaded = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(AppearancePath));
                if (loaded != null) Settings = loaded;
            }
        }
        catch { }
        I18n.SetLanguage(Settings.Language);
    }

    public void SaveSettings()
    {
        try
        {
            var tmp = AppearancePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, AppearancePath, overwrite: true);
        }
        catch { }
    }

    public void LoadGeometry()
    {
        try
        {
            if (File.Exists(GeometryPath))
            {
                var loaded = JsonSerializer.Deserialize<WindowGeometry>(File.ReadAllText(GeometryPath));
                if (loaded != null)
                {
                    Geom = new WindowGeometry
                    {
                        X = loaded.X,
                        Y = loaded.Y,
                        Width = Math.Max(720, loaded.Width),
                        Height = Math.Max(480, loaded.Height),
                    };
                    return;
                }
            }
        }
        catch { }

        var wa = SystemParameters.WorkArea;
        Geom = new WindowGeometry
        {
            Width = (int)(wa.Width * 0.8),
            Height = (int)(wa.Height * 0.84),
            X = (int)(wa.Left + wa.Width * 0.1),
            Y = (int)(wa.Top + wa.Height * 0.08),
        };
    }

    public void SaveGeometry(WindowGeometry geom)
    {
        Geom = geom;
        try
        {
            var tmp = GeometryPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Geom, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, GeometryPath, overwrite: true);
        }
        catch { }
        DesktopWindow?.SyncGeometryInDesktopMode();
    }

    public void OpenInteractive(bool openSettings = false, bool startUnlocked = false, DateTime? openDate = null)
    {
        if (InteractiveWindow != null)
        {
            InteractiveWindow.Activate();
            if (openSettings) InteractiveWindow.OpenDrawerPublic();
            if (startUnlocked) InteractiveWindow.SetUnlocked(true);
            if (openDate is { } d) InteractiveWindow.OpenDayPopoverPublic(d);
            return;
        }

        var overlay = new MainWindow(this, isInteractiveOverlay: true, openSettingsOnLoad: openSettings, startUnlocked: startUnlocked, openDateOnLoad: openDate);
        InteractiveWindow = overlay;
        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(InteractiveWindow, overlay))
                InteractiveWindow = null;
            DesktopWindow?.RefreshFromSharedState();
        };
        overlay.Show();
        overlay.Activate();
    }

    public void SetDesktopVisible(bool visible)
    {
        if (DesktopWindow == null) return;
        if (visible)
        {
            DesktopWindow.SyncGeometryInDesktopMode();
            DesktopWindow.Show();
            DesktopWindow.RefreshFromSharedState();
        }
        else
        {
            DesktopWindow.Hide();
        }
    }

    public void CloseInteractive()
    {
        var overlay = InteractiveWindow;
        InteractiveWindow = null;
        if (overlay != null)
        {
            try { overlay.Close(); }
            catch { }
        }
        SetDesktopVisible(true);
    }

    public void NotifyDesktopStateChanged()
    {
        DesktopWindow?.RefreshFromSharedState();
    }

    public void RequestShutdown()
    {
        try { InteractiveWindow?.Close(); } catch { }
        try { DesktopWindow?.Close(); } catch { }
        Shutdown();
    }

    private void InitTray()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
        var icon = File.Exists(iconPath) ? new Icon(iconPath) : SystemIcons.Application;

        var menu = new Forms.ContextMenuStrip();
        var itemUnlock = new Forms.ToolStripMenuItem("위치 · 크기 조절");
        itemUnlock.Click += (_, _) => Dispatcher.BeginInvoke(() => OpenInteractive(openSettings: false, startUnlocked: true));

        var itemAddAcc = new Forms.ToolStripMenuItem("Google 계정 추가");
        itemAddAcc.Click += (_, _) => Dispatcher.BeginInvoke(async () =>
        {
            OpenInteractive(openSettings: true);
            if (InteractiveWindow != null) await InteractiveWindow.AddGoogleAccountAsync();
        });

        var itemSync = new Forms.ToolStripMenuItem("지금 동기화");
        itemSync.Click += (_, _) => Dispatcher.BeginInvoke(async () =>
        {
            if (DesktopWindow != null) await DesktopWindow.SyncNowAsync();
            InteractiveWindow?.RefreshFromSharedState();
        });

        var itemQuit = new Forms.ToolStripMenuItem("프로그램 종료");
        itemQuit.Click += (_, _) => Dispatcher.BeginInvoke(RequestShutdown);

        menu.Items.Add(itemUnlock);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(itemAddAcc);
        menu.Items.Add(itemSync);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(itemQuit);

        _tray = new Forms.NotifyIcon
        {
            Icon = icon,
            Text = "Desktop Calendar Glass",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.MouseClick += (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
                Dispatcher.BeginInvoke(() => OpenInteractive(openSettings: false));
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _clickWatcher?.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
        _mutex?.ReleaseMutex();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    public static void LogInfo(string msg)
    {
        try
        {
            var logDir = Path.Combine(ResolveDataRoot(), "logs");
            Directory.CreateDirectory(logDir);
            File.AppendAllText(
                Path.Combine(logDir, "native_widget.log"),
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [INFO] {msg}\r\n");
        }
        catch { }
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

using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using Microsoft.Win32;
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

        if (e.Args.Length >= 3 && e.Args[0] == "--render-preview")
        {
            string mode = e.Args.Length >= 4 ? e.Args[3] : "full";
            RenderPreviewScreenshot(e.Args[1], e.Args[2], mode);
            Shutdown();
            return;
        }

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

        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            var safe = Win32Desktop.EnsureRectOnScreen((Geom.X, Geom.Y, Geom.Width, Geom.Height));
            if (safe != (Geom.X, Geom.Y, Geom.Width, Geom.Height))
            {
                SaveGeometry(new WindowGeometry { X = safe.X, Y = safe.Y, Width = safe.W, Height = safe.H });
                InteractiveWindow?.MoveToGeometry(Geom);
            }
            DesktopWindow?.SyncGeometryInDesktopMode();
        });
    }

    public void RecenterOnPrimaryMonitor()
    {
        var wa = Forms.Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
        int w = Math.Min(Math.Max(320, Geom.Width), Math.Max(320, wa.Width - 40));
        int h = Math.Min(Math.Max(300, Geom.Height), Math.Max(300, wa.Height - 40));
        int x = wa.Left + (wa.Width - w) / 2;
        int y = wa.Top + (wa.Height - h) / 2;
        SaveGeometry(new WindowGeometry { X = x, Y = y, Width = w, Height = h });
        InteractiveWindow?.MoveToGeometry(Geom);
        DesktopWindow?.SyncGeometryInDesktopMode();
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
                    var safe = Win32Desktop.EnsureRectOnScreen((
                        loaded.X,
                        loaded.Y,
                        Math.Max(320, loaded.Width),
                        Math.Max(300, loaded.Height)
                    ));
                    Geom = new WindowGeometry
                    {
                        X = safe.X,
                        Y = safe.Y,
                        Width = safe.W,
                        Height = safe.H,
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
        overlay.ContentRendered += (_, _) =>
        {
            if (ReferenceEquals(InteractiveWindow, overlay))
                DesktopWindow?.Hide();
        };
        overlay.Closed += (_, _) =>
        {
            if (ReferenceEquals(InteractiveWindow, overlay))
                InteractiveWindow = null;
            SetDesktopVisible(true);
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
        // Show DesktopWindow FIRST so there is zero blink when closing InteractiveWindow
        SetDesktopVisible(true);
        if (overlay != null)
        {
            try { overlay.Close(); }
            catch { }
        }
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

    private void RenderPreviewScreenshot(string bgPath, string outPath, string mode = "full")
    {
        try
        {
            var root = ResolveDataRoot();
            DataDir = Path.Combine(root, "data");
            I18n = new I18nService(AppContext.BaseDirectory);
            Auth = new GoogleAuthService(DataDir);
            Calendar = new GoogleCalendarService(Auth, DataDir);

            bool isCompact = string.Equals(mode, "compact", StringComparison.OrdinalIgnoreCase);
            bool isSettings = string.Equals(mode, "settings", StringComparison.OrdinalIgnoreCase);

            ViewYear = 2026;
            ViewMonth = 12;
            Settings = new AppearanceSettings
            {
                GlassOpacity = isCompact ? 20 : 16,
                GlassSheen = 90,
                GlassTone = "dark",
                GlassStyle = "liquid",
                UiTextScale = 105,
                EventTextScale = 105,
                AutoTextScale = false,
                Language = "ko",
            };
            I18n.SetLanguage("ko");

            int w = isCompact ? 560 : 1560;
            int h = isCompact ? 400 : 912;
            Geom = new WindowGeometry { X = 180, Y = 84, Width = w, Height = h };

            Calendar.Cache.Calendars = new List<CalendarInfo>
            {
                new() { Id = "work", Summary = "Work", Color = "#60a5fa", IsPrimary = true, Selected = true },
                new() { Id = "design", Summary = "Design & Release", Color = "#a78bfa", Selected = true },
                new() { Id = "holidays", Summary = "Holidays", Color = "#34d399", Selected = true },
            };
            Calendar.Cache.Events = new List<CalendarEvent>
            {
                new() { Id = "1", CalendarId = "work", CalendarName = "Work", InstanceDate = "2026-12-07", Title = "프로젝트 킥오프 미팅", StartTime = "10:00", EndTime = "11:00", Color = "#60a5fa" },
                new() { Id = "2", CalendarId = "design", CalendarName = "Design & Release", InstanceDate = "2026-12-10", Title = "Liquid Glass UI 리뷰", StartTime = "14:00", EndTime = "15:30", Color = "#a78bfa" },
                new() { Id = "3", CalendarId = "design", CalendarName = "Design & Release", InstanceDate = "2026-12-15", Title = "v2.0 네이티브 릴리즈", IsAllDay = true, Color = "#a78bfa" },
                new() { Id = "4", CalendarId = "work", CalendarName = "Work", InstanceDate = "2026-12-15", Title = "릴리즈 노트 검수", StartTime = "13:00", EndTime = "14:00", Color = "#60a5fa" },
                new() { Id = "5", CalendarId = "work", CalendarName = "Work", InstanceDate = "2026-12-15", Title = "팀 회고 미팅", StartTime = "17:00", EndTime = "18:00", Color = "#60a5fa" },
                new() { Id = "6", CalendarId = "work", CalendarName = "Work", InstanceDate = "2026-12-18", Title = "성능 최적화 점검", StartTime = "16:30", EndTime = "17:30", Color = "#60a5fa" },
                new() { Id = "7", CalendarId = "holidays", CalendarName = "Holidays", InstanceDate = "2026-12-24", Title = "크리스마스 이브 🎄", IsAllDay = true, Color = "#34d399" },
                new() { Id = "8", CalendarId = "holidays", CalendarName = "Holidays", InstanceDate = "2026-12-25", Title = "크리스마스", IsAllDay = true, Color = "#34d399" },
                new() { Id = "9", CalendarId = "work", CalendarName = "Work", InstanceDate = "2026-12-31", Title = "연말 회고 & 정리", StartTime = "15:00", EndTime = "16:00", Color = "#60a5fa" },
            };
            Calendar.Cache.LastSuccessAt = DateTimeOffset.Now;

            var win = new MainWindow(this, isInteractiveOverlay: true);
            win.Width = w;
            win.Height = h;
            win.PreparePreviewVisual(w, h, openSettings: isSettings);

            var content = (UIElement)win.Content;
            win.Content = null;

            var canvas = new System.Windows.Controls.Grid { Width = 1920, Height = 1080 };
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(bgPath, UriKind.Absolute);
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.EndInit();

            canvas.Children.Add(new System.Windows.Controls.Image
            {
                Source = bmp,
                Stretch = System.Windows.Media.Stretch.UniformToFill,
                Width = 1920,
                Height = 1080,
            });

            var host = new System.Windows.Controls.Border
            {
                Width = w,
                Height = h,
                HorizontalAlignment = isCompact ? System.Windows.HorizontalAlignment.Right : System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = isCompact ? System.Windows.VerticalAlignment.Top : System.Windows.VerticalAlignment.Center,
                Margin = isCompact ? new Thickness(0, 72, 84, 0) : new Thickness(0),
                Resources = win.Resources,
                Child = content,
            };
            canvas.Children.Add(host);

            canvas.Measure(new System.Windows.Size(1920, 1080));
            canvas.Arrange(new System.Windows.Rect(0, 0, 1920, 1080));
            canvas.UpdateLayout();

            var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(1920, 1080, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            rtb.Render(canvas);

            Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
            using var fs = File.Create(outPath);
            enc.Save(fs);
        }
        catch (Exception ex)
        {
            LogError("RenderPreview", ex);
        }
    }

    private void InitTray()
    {
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icon.ico");
        var icon = File.Exists(iconPath) ? new Icon(iconPath) : SystemIcons.Application;

        var menu = new Forms.ContextMenuStrip();
        var itemUnlock = new Forms.ToolStripMenuItem("위치 · 크기 조절");
        itemUnlock.Click += (_, _) => Dispatcher.BeginInvoke(() => OpenInteractive(openSettings: false, startUnlocked: true));

        var itemRecenter = new Forms.ToolStripMenuItem("주 모니터로 복원");
        itemRecenter.Click += (_, _) => Dispatcher.BeginInvoke(RecenterOnPrimaryMonitor);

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
        menu.Items.Add(itemRecenter);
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
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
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

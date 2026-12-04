using System.Drawing;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DesktopCalendarGlass.Interop;
using DesktopCalendarGlass.Models;
using DesktopCalendarGlass.Services;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Forms = System.Windows.Forms;

namespace DesktopCalendarGlass;

public partial class MainWindow : Window
{
    private readonly string _dataDir;
    private readonly string _appearancePath;
    private readonly string _geometryPath;
    private readonly I18nService _i18n;
    private readonly GoogleAuthService _auth;
    private readonly GoogleCalendarService _calendar;
    private readonly Win32Desktop.DesktopClickWatcher _clickWatcher;

    private AppearanceSettings _settings = new();
    private WindowGeometry _geom = new();
    private int _viewYear;
    private int _viewMonth;
    private bool _isDesktopMode = true;
    private bool _unlocked;
    private bool _closing;
    private bool _updatingControls = true;
    private IntPtr _hwnd;
    private IntPtr _desktopParent;
    private (int X, int Y, int W, int H) _lastScreenRect;
    private (int X, int Y, int W, int H) _lastVirtualRect;
    private DateTime _lastModeSwitchUtc = DateTime.MinValue;
    private DateTime? _openPopoverDate;

    private Forms.NotifyIcon? _tray;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _syncTimer;
    private readonly DispatcherTimer _watchdogTimer;

    public MainWindow()
    {
        InitializeComponent();

        var root = App.ResolveDataRoot();
        _dataDir = System.IO.Path.Combine(root, "data");
        Directory.CreateDirectory(_dataDir);
        _appearancePath = System.IO.Path.Combine(_dataDir, "appearance.json");
        _geometryPath = System.IO.Path.Combine(_dataDir, "widget_window.json");

        _i18n = new I18nService(AppContext.BaseDirectory);
        _auth = new GoogleAuthService(_dataDir);
        _calendar = new GoogleCalendarService(_auth, _dataDir);
        _clickWatcher = new Win32Desktop.DesktopClickWatcher(OnDesktopLeftClick);

        var now = DateTime.Now;
        _viewYear = now.Year;
        _viewMonth = now.Month;

        LoadSettings();
        LoadGeometry();
        ApplyWindowGeometry();
        ApplyAppearance();

        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();

        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _syncTimer.Tick += async (_, _) => await SyncNowAsync();

        _watchdogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _watchdogTimer.Tick += (_, _) => CheckDesktopRecovery();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Deactivated += OnWindowDeactivated;
        SizeChanged += (_, _) =>
        {
            if (_settings.AutoTextScale) ApplyTypographyTokens();
            RenderCalendar();
        };
        Closing += OnWindowClosing;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var src = HwndSource.FromHwnd(_hwnd);
        if (src?.CompositionTarget != null)
            src.CompositionTarget.BackgroundColor = Colors.Transparent;

        Win32Desktop.ApplyToolWindowStyle(_hwnd);
        Win32Desktop.EnableDwmGlassTransparency(_hwnd);
        _lastVirtualRect = Win32Desktop.GetVirtualScreenRect();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitTray();
        UpdateClock();
        ApplyLocalizedStaticLabels();
        RenderCalendar();
        RenderLegend();
        _clockTimer.Start();
        _syncTimer.Start();
        _watchdogTimer.Start();

        // Always boot cleanly pinned behind desktop icons
        EnterDesktopMode();
        _updatingControls = false;

        await SyncNowAsync();
    }

    private void LoadSettings()
    {
        try
        {
            if (File.Exists(_appearancePath))
            {
                var loaded = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(_appearancePath));
                if (loaded != null) _settings = loaded;
            }
        }
        catch { }
        _i18n.SetLanguage(_settings.Language);
    }

    private void SaveSettings()
    {
        try
        {
            var tmp = _appearancePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _appearancePath, overwrite: true);
        }
        catch { }
    }

    private void LoadGeometry()
    {
        try
        {
            if (File.Exists(_geometryPath))
            {
                var loaded = JsonSerializer.Deserialize<WindowGeometry>(File.ReadAllText(_geometryPath));
                if (loaded != null)
                {
                    _geom = new WindowGeometry
                    {
                        X = loaded.X,
                        Y = loaded.Y,
                        Width = Math.Max(720, loaded.Width),
                        Height = Math.Max(480, loaded.Height),
                    };
                    _lastScreenRect = (_geom.X, _geom.Y, _geom.Width, _geom.Height);
                    return;
                }
            }
        }
        catch { }

        var wa = SystemParameters.WorkArea;
        _geom = new WindowGeometry
        {
            Width = (int)(wa.Width * 0.8),
            Height = (int)(wa.Height * 0.84),
            X = (int)(wa.Left + wa.Width * 0.1),
            Y = (int)(wa.Top + wa.Height * 0.08),
        };
        _lastScreenRect = (_geom.X, _geom.Y, _geom.Width, _geom.Height);
    }

    private void SaveGeometry()
    {
        try
        {
            var r = Win32Desktop.GetWindowScreenRect(_hwnd);
            if (r is { W: >= 400, H: >= 300 })
            {
                _lastScreenRect = r.Value;
                _geom = new WindowGeometry { X = r.Value.X, Y = r.Value.Y, Width = r.Value.W, Height = r.Value.H };
            }
            var tmp = _geometryPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(_geom, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, _geometryPath, overwrite: true);
        }
        catch { }
    }

    private void ApplyWindowGeometry()
    {
        Left = _geom.X;
        Top = _geom.Y;
        Width = _geom.Width;
        Height = _geom.Height;
    }

    private void EnterDesktopMode()
    {
        if (_hwnd == IntPtr.Zero || _closing) return;
        _unlocked = false;
        UnlockOutline.Visibility = Visibility.Collapsed;
        ResizeGrip.Visibility = Visibility.Collapsed;
        PopoverBackdrop.Visibility = Visibility.Collapsed;
        DrawerBackdrop.Visibility = Visibility.Collapsed;

        var cur = Win32Desktop.GetWindowScreenRect(_hwnd);
        if (cur is { W: >= 400, H: >= 300 }) _lastScreenRect = cur.Value;

        _isDesktopMode = true;
        var (_, parent, _) = Win32Desktop.AttachToDesktopMode(_hwnd, _lastScreenRect);
        Win32Desktop.EnableDwmGlassTransparency(_hwnd);
        _desktopParent = parent;
        _lastVirtualRect = Win32Desktop.GetVirtualScreenRect();
        _clickWatcher.Start();

        // Re-assert Z-order inside WorkerW after Progman finishes processing desktop click
        _ = Task.Run(async () =>
        {
            await Task.Delay(260);
            Dispatcher.BeginInvoke(() =>
            {
                if (_isDesktopMode && !_closing && _hwnd != IntPtr.Zero)
                    Win32Desktop.RaiseWithinParent(_hwnd);
            });
        });
    }

    private void EnterInteractiveMode(bool openSettings = false)
    {
        if (_hwnd == IntPtr.Zero || _closing) return;
        _isDesktopMode = false;
        _lastModeSwitchUtc = DateTime.UtcNow;
        var prev = _desktopParent;
        _desktopParent = IntPtr.Zero;
        Win32Desktop.DetachFromDesktopMode(_hwnd, _lastScreenRect, prev);
        Win32Desktop.EnableDwmGlassTransparency(_hwnd);
        Activate();
        if (openSettings) OpenDrawer();
    }

    private void OnDesktopLeftClick(int screenX, int screenY)
    {
        if (_closing || !_isDesktopMode) return;
        var r = _lastScreenRect;
        if (screenX < r.X || screenX > r.X + r.W || screenY < r.Y || screenY > r.Y + r.H)
            return;

        Task.Run(() =>
        {
            if (_closing || !_isDesktopMode) return;
            if (!Win32Desktop.IsEmptyDesktopAt(screenX, screenY)) return;
            bool isSettings = screenX >= r.X + r.W - 64 && screenY >= r.Y + r.H - 60;
            Dispatcher.BeginInvoke(() => EnterInteractiveMode(openSettings: isSettings));
        });
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_isDesktopMode || _unlocked || _closing) return;
        if ((DateTime.UtcNow - _lastModeSwitchUtc).TotalSeconds < 1.0) return;

        Task.Run(async () =>
        {
            await Task.Delay(150);
            Dispatcher.BeginInvoke(() =>
            {
                if (!_isDesktopMode && !_unlocked && !_closing && !IsActive)
                    EnterDesktopMode();
            });
        });
    }

    private void CheckDesktopRecovery()
    {
        if (!_isDesktopMode || _closing || _hwnd == IntPtr.Zero) return;
        bool needReattach =
            (_desktopParent != IntPtr.Zero && !Win32Desktop.IsWindow(_desktopParent)) ||
            (_desktopParent != IntPtr.Zero && Win32Desktop.GetParentHwnd(_hwnd) != _desktopParent) ||
            Win32Desktop.GetVirtualScreenRect() != _lastVirtualRect;

        if (needReattach) EnterDesktopMode();
    }

    private void ApplyAppearance()
    {
        bool light = _settings.GlassTone == "light";
        byte alpha = (byte)Math.Clamp((int)Math.Round(_settings.GlassOpacity / 100.0 * 255), 0, 230);
        ShellBorder.Background = new SolidColorBrush(light
            ? Color.FromArgb(alpha, 255, 255, 255)
            : Color.FromArgb(alpha, 18, 22, 30));
        SheenOverlay.Opacity = Math.Clamp(_settings.GlassSheen / 100.0, 0, 1);

        Resources["TextPrimaryBrush"] = new SolidColorBrush(light ? Color.FromArgb(242, 16, 22, 34) : Color.FromArgb(245, 255, 255, 255));
        Resources["TextSecondaryBrush"] = new SolidColorBrush(light ? Color.FromArgb(196, 24, 33, 50) : Color.FromArgb(200, 255, 255, 255));
        Resources["TextMutedBrush"] = new SolidColorBrush(light ? Color.FromArgb(150, 38, 49, 68) : Color.FromArgb(140, 255, 255, 255));
        Resources["HairlineBrush"] = new SolidColorBrush(light ? Color.FromArgb(72, 15, 23, 42) : Color.FromArgb(52, 255, 255, 255));
        Resources["HairlineStrongBrush"] = new SolidColorBrush(light ? Color.FromArgb(108, 15, 23, 42) : Color.FromArgb(84, 255, 255, 255));
        Resources["EventBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(175, 255, 255, 255) : Color.FromArgb(148, 12, 16, 24));
        Resources["TodayTintBrush"] = new SolidColorBrush(light ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(32, 255, 255, 255));
        Resources["TodayBadgeBgBrush"] = new SolidColorBrush(light ? Color.FromRgb(24, 33, 47) : Color.FromArgb(236, 255, 255, 255));
        Resources["TodayBadgeFgBrush"] = new SolidColorBrush(light ? Colors.White : Color.FromRgb(17, 22, 31));
        Resources["SunBrush"] = new SolidColorBrush(light ? Color.FromRgb(185, 28, 28) : Color.FromRgb(255, 168, 174));
        Resources["SatBrush"] = new SolidColorBrush(light ? Color.FromRgb(29, 78, 216) : Color.FromRgb(166, 208, 255));
        Resources["OverlayBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(238, 244, 248, 253) : Color.FromArgb(236, 18, 22, 30));

        ApplyTypographyTokens();
    }

    private void ApplyTypographyTokens()
    {
        double autoFactor = _settings.AutoTextScale && ActualWidth > 200
            ? Math.Clamp(ActualWidth / 1440.0, 0.72, 1.45)
            : 1.0;
        double ui = Math.Clamp(_settings.UiTextScale, 75, 150) / 100.0 * autoFactor;
        double ev = Math.Clamp(_settings.EventTextScale, 75, 150) / 100.0 * autoFactor;

        Resources["FsTitle"] = 28.0 * ui;
        Resources["FsClock"] = 30.0 * ui;
        Resources["FsDate"] = 13.0 * ui;
        Resources["FsWeekday"] = 13.0 * ui;
        Resources["FsDayNum"] = 14.0 * ui;
        Resources["FsMeta"] = 13.0 * ui;
        Resources["FsEvent"] = 12.5 * ev;
    }

    private void ApplyLocalizedStaticLabels()
    {
        BtnToday.Content = _i18n.T("today");
        BtnSync.Content = "↻ " + _i18n.T("sync");
        DrawerTitleText.Text = _i18n.T("drawer_title");
        LblLanguage.Text = _i18n.T("section_language");
        LblTextSizeSection.Text = _i18n.T("section_text_size");
        LblUiTextSize.Text = _i18n.T("ui_text_size");
        LblEventTextSize.Text = _i18n.T("event_text_size");
        ChkAutoTextScale.Content = _i18n.T("auto_text_scale");
        LblWindowSection.Text = _i18n.T("section_window");
        BtnToggleUnlock.Content = _unlocked ? _i18n.T("btn_unlock_off") : _i18n.T("btn_unlock_on");
        BtnAddGoogleAccount.Content = _i18n.T("setup_add_account");
        LblGlassOpacity.Text = _i18n.T("glass_opacity");
        LblGlassSheen.Text = _i18n.T("glass_sheen");
        LblGlassTone.Text = _i18n.T("glass_tone");
        BtnResetAppearance.Content = _i18n.T("btn_reset");
        BtnSaveAppearance.Content = _i18n.T("btn_save");
        BtnToggleAddEvent.Content = _i18n.T("event_add_btn");
        ChkEventAllDay.Content = _i18n.T("event_all_day_label");
        BtnCancelAdd.Content = _i18n.T("event_cancel_btn");
        BtnSaveEvent.Content = _i18n.T("event_save_btn");
        LastSyncText.Text = _i18n.FormatLastSync(_calendar.Cache.LastSuccessAt);
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        LiveClockText.Text = now.ToString("HH:mm:ss");
        LiveDateText.Text = _i18n.FormatLiveDate(now);
    }

    private async Task SyncNowAsync()
    {
        if (!_auth.IsAuthenticated)
        {
            SetSyncBadge("#FBBF24", _i18n.T("sync_not_authenticated"));
            return;
        }
        SetSyncBadge("#FFFFFF", _i18n.T("sync_syncing"));
        try
        {
            var (ok, status) = await _calendar.SyncMonthRangeAsync(_viewYear, _viewMonth);
            if (ok)
                SetSyncBadge("#34D399", _i18n.T("sync_connected"));
            else if (status == "reauth_required")
                SetSyncBadge("#F87171", _i18n.T("sync_reauth_required"));
            else
                SetSyncBadge("#FBBF24", _i18n.T("sync_offline"));
        }
        catch
        {
            SetSyncBadge("#F87171", _i18n.T("sync_error"));
        }
        LastSyncText.Text = _i18n.FormatLastSync(_calendar.Cache.LastSuccessAt);
        RenderCalendar();
        RenderLegend();
    }

    private void SetSyncBadge(string hex, string text)
    {
        SyncDot.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        SyncStatusText.Text = text;
    }

    private void RenderLegend()
    {
        LegendPanel.Children.Clear();
        var selected = _calendar.Cache.Calendars.Where(c => c.Selected).ToList();
        if (selected.Count == 0)
        {
            LegendPanel.Children.Add(new TextBlock
            {
                Text = _i18n.T("no_calendars"),
                Foreground = (System.Windows.Media.Brush)Resources["TextMutedBrush"],
                FontSize = (double)Resources["FsMeta"],
            });
            return;
        }

        foreach (var cal in selected)
        {
            var sp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0) };
            sp.Children.Add(new Ellipse
            {
                Width = 9, Height = 9,
                Fill = ParseBrush(cal.Color, "#60a5fa"),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            sp.Children.Add(new TextBlock
            {
                Text = cal.Summary,
                Foreground = (System.Windows.Media.Brush)Resources["TextSecondaryBrush"],
                FontSize = (double)Resources["FsMeta"],
                VerticalAlignment = VerticalAlignment.Center,
            });
            LegendPanel.Children.Add(sp);
        }
    }

    private void RenderCalendar()
    {
        MonthTitleText.Text = _i18n.FormatMonthTitle(_viewYear, _viewMonth);

        WeekdayRow.Children.Clear();
        for (int i = 0; i < 7; i++)
        {
            var dow = (DayOfWeek)i;
            var fg = i == 0 ? Resources["SunBrush"] : i == 6 ? Resources["SatBrush"] : Resources["TextSecondaryBrush"];
            WeekdayRow.Children.Add(new Border
            {
                BorderBrush = (System.Windows.Media.Brush)Resources["HairlineBrush"],
                BorderThickness = new Thickness(i > 0 ? 1 : 0, 0, 0, 1),
                Padding = new Thickness(0, 7, 0, 7),
                Child = new TextBlock
                {
                    Text = _i18n.FormatWeekdayShort(dow),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                    FontSize = (double)Resources["FsWeekday"],
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (System.Windows.Media.Brush)fg,
                }
            });
        }

        var first = new DateTime(_viewYear, _viewMonth, 1);
        int leading = (int)first.DayOfWeek;
        int daysInMonth = DateTime.DaysInMonth(_viewYear, _viewMonth);
        int totalCells = leading + daysInMonth > 35 ? 42 : 35;
        int rows = totalCells / 7;
        CalendarGrid.Rows = rows;
        CalendarGrid.Children.Clear();

        var gridStart = first.AddDays(-leading);
        var today = DateTime.Today;
        var byDate = _calendar.Cache.Events
            .GroupBy(e => e.InstanceDate)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => !e.IsAllDay).ThenBy(e => e.StartTime).ToList());

        double evFs = (double)Resources["FsEvent"];
        double approxCellH = Math.Max(70, (ActualHeight - 170) / rows);
        int maxSlots = Math.Max(1, (int)((approxCellH - 34) / (evFs * 1.9 + 5)));

        for (int idx = 0; idx < totalCells; idx++)
        {
            var cellDate = gridStart.AddDays(idx);
            var iso = cellDate.ToString("yyyy-MM-dd");
            bool inMonth = cellDate.Year == _viewYear && cellDate.Month == _viewMonth;
            bool isToday = cellDate == today;
            bool isLastRow = idx >= totalCells - 7;
            bool isLastCol = idx % 7 == 6;

            var cellPanel = new DockPanel();
            FrameworkElement dayBadge;
            if (isToday)
            {
                double badgeSize = Math.Max(22, (double)Resources["FsDayNum"] * 1.65);
                dayBadge = new Border
                {
                    MinWidth = badgeSize, Height = badgeSize,
                    CornerRadius = new CornerRadius(badgeSize / 2),
                    Background = (System.Windows.Media.Brush)Resources["TodayBadgeBgBrush"],
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                    Margin = new Thickness(0, 0, 0, 4),
                    Child = new TextBlock
                    {
                        Text = cellDate.Day.ToString(),
                        FontSize = (double)Resources["FsDayNum"],
                        FontWeight = FontWeights.Bold,
                        Foreground = (System.Windows.Media.Brush)Resources["TodayBadgeFgBrush"],
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Padding = new Thickness(5, 0, 5, 0),
                    }
                };
            }
            else
            {
                var fg = cellDate.DayOfWeek == DayOfWeek.Sunday ? Resources["SunBrush"]
                    : cellDate.DayOfWeek == DayOfWeek.Saturday ? Resources["SatBrush"]
                    : Resources["TextPrimaryBrush"];
                dayBadge = new TextBlock
                {
                    Text = cellDate.Day.ToString(),
                    FontSize = (double)Resources["FsDayNum"],
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (System.Windows.Media.Brush)fg,
                    Margin = new Thickness(0, 0, 0, 4),
                };
            }
            DockPanel.SetDock(dayBadge, Dock.Top);
            cellPanel.Children.Add(dayBadge);

            var eventsStack = new StackPanel();
            if (byDate.TryGetValue(iso, out var dayEvents) && dayEvents.Count > 0)
            {
                bool overflow = dayEvents.Count > maxSlots;
                int visibleCount = overflow ? Math.Max(0, maxSlots - 1) : dayEvents.Count;
                for (int k = 0; k < visibleCount; k++)
                    eventsStack.Children.Add(BuildEventPill(dayEvents[k], evFs, wrap: !overflow && dayEvents.Count <= 2));

                if (overflow)
                {
                    int rem = dayEvents.Count - visibleCount;
                    eventsStack.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                        CornerRadius = new CornerRadius(5),
                        Padding = new Thickness(7, 2, 7, 2),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                        Child = new TextBlock
                        {
                            Text = $"+{rem}",
                            FontSize = evFs * 0.92,
                            FontWeight = FontWeights.SemiBold,
                            Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
                        }
                    });
                }
            }
            cellPanel.Children.Add(eventsStack);

            var capturedDate = cellDate;
            var cellBorder = new Border
            {
                BorderBrush = (System.Windows.Media.Brush)Resources["HairlineBrush"],
                BorderThickness = new Thickness(0, 0, isLastCol ? 0 : 1, isLastRow ? 0 : 1),
                Padding = new Thickness(8, 6, 8, 6),
                Background = isToday ? (System.Windows.Media.Brush)Resources["TodayTintBrush"] : System.Windows.Media.Brushes.Transparent,
                Opacity = inMonth ? 1.0 : 0.38,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = cellPanel,
            };
            cellBorder.MouseLeftButtonUp += (_, _) =>
            {
                if (!_isDesktopMode) OpenDayPopover(capturedDate);
            };
            CalendarGrid.Children.Add(cellBorder);
        }
    }

    private UIElement BuildEventPill(CalendarEvent evt, double fontSize, bool wrap)
    {
        var accent = ParseBrush(evt.Color, "#60a5fa");
        var bg = evt.IsAllDay
            ? new SolidColorBrush(Color.FromArgb(80, ((SolidColorBrush)accent).Color.R, ((SolidColorBrush)accent).Color.G, ((SolidColorBrush)accent).Color.B))
            : (System.Windows.Media.Brush)Resources["EventBgBrush"];

        var prefix = evt.IsAllDay
            ? (evt.IsMultiDay ? $"{evt.DayIndex}/{evt.TotalDays} " : _i18n.T("all_day") + " ")
            : (string.IsNullOrEmpty(evt.StartTime) ? "" : evt.StartTime + " ");

        var tb = new TextBlock
        {
            Text = prefix + (string.IsNullOrEmpty(evt.Title) ? _i18n.T("untitled_event") : evt.Title),
            FontSize = fontSize,
            Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = wrap ? fontSize * 3.8 : fontSize * 1.45,
        };

        return new Border
        {
            Background = bg,
            BorderBrush = accent,
            BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(6, 3, 6, 3),
            Margin = new Thickness(0, 0, 0, 4),
            Child = tb,
        };
    }

    private void OpenDayPopover(DateTime date)
    {
        _openPopoverDate = date;
        PopoverTitleText.Text = _i18n.FormatPopoverDate(date);
        PopoverStatusText.Text = "";
        AddEventForm.Visibility = Visibility.Collapsed;
        TxtEventTitle.Text = "";

        var writableCals = _calendar.Cache.Calendars
            .Where(c => c.Selected && !c.Id.Contains("holiday@group.v.calendar.google.com"))
            .ToList();
        if (writableCals.Count == 0) writableCals = _calendar.Cache.Calendars.Where(c => c.Selected).ToList();
        CmbEventCalendar.ItemsSource = writableCals;
        CmbEventCalendar.SelectedItem = writableCals.FirstOrDefault(c => c.IsPrimary) ?? writableCals.FirstOrDefault();

        var iso = date.ToString("yyyy-MM-dd");
        var events = _calendar.Cache.Events
            .Where(e => e.InstanceDate == iso)
            .OrderBy(e => !e.IsAllDay)
            .ThenBy(e => e.StartTime)
            .ToList();

        PopoverEventsPanel.Children.Clear();
        if (events.Count == 0)
        {
            PopoverEventsPanel.Children.Add(new TextBlock
            {
                Text = _i18n.T("no_events"),
                Foreground = (System.Windows.Media.Brush)Resources["TextMutedBrush"],
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                Margin = new Thickness(0, 18, 0, 18),
            });
        }
        else
        {
            foreach (var evt in events)
            {
                var cardGrid = new DockPanel();
                var timeStr = evt.IsAllDay
                    ? (evt.IsMultiDay ? _i18n.T("all_day_multi", new() { ["day"] = evt.DayIndex.ToString(), ["total"] = evt.TotalDays.ToString() }) : _i18n.T("all_day"))
                    : (string.IsNullOrEmpty(evt.EndTime) ? evt.StartTime : $"{evt.StartTime} - {evt.EndTime}");

                var rightSp = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                rightSp.Children.Add(new TextBlock
                {
                    Text = timeStr,
                    FontFamily = new System.Windows.Media.FontFamily("Cascadia Mono, Consolas"),
                    FontSize = 12,
                    Foreground = (System.Windows.Media.Brush)Resources["TextSecondaryBrush"],
                    Margin = new Thickness(8, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });

                if (!string.IsNullOrEmpty(evt.Id) && !evt.CalendarId.Contains("holiday@group.v.calendar.google.com"))
                {
                    var captured = evt;
                    var delBtn = new System.Windows.Controls.Button
                    {
                        Content = "×",
                        Background = System.Windows.Media.Brushes.Transparent,
                        Foreground = (System.Windows.Media.Brush)Resources["TextMutedBrush"],
                        BorderThickness = new Thickness(0),
                        Cursor = System.Windows.Input.Cursors.Hand,
                        FontSize = 15,
                        Padding = new Thickness(4, 0, 4, 0),
                    };
                    delBtn.Click += async (_, _) => await DeleteEventFromPopoverAsync(captured);
                    rightSp.Children.Add(delBtn);
                }
                DockPanel.SetDock(rightSp, Dock.Right);
                cardGrid.Children.Add(rightSp);

                var leftSp = new StackPanel();
                leftSp.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(evt.Title) ? _i18n.T("untitled_event") : evt.Title,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 14,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
                });
                if (!string.IsNullOrEmpty(evt.CalendarName))
                {
                    leftSp.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrEmpty(evt.Location) ? evt.CalendarName : $"{evt.CalendarName} · {evt.Location}",
                        FontSize = 11.5,
                        Foreground = (System.Windows.Media.Brush)Resources["TextMutedBrush"],
                        Margin = new Thickness(0, 2, 0, 0),
                    });
                }
                cardGrid.Children.Add(leftSp);

                PopoverEventsPanel.Children.Add(new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                    BorderBrush = ParseBrush(evt.Color, "#60a5fa"),
                    BorderThickness = new Thickness(4, 0, 0, 0),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 9, 10, 9),
                    Margin = new Thickness(0, 0, 0, 8),
                    Child = cardGrid,
                });
            }
        }
        PopoverBackdrop.Visibility = Visibility.Visible;
    }

    private async Task DeleteEventFromPopoverAsync(CalendarEvent evt)
    {
        try
        {
            await _calendar.DeleteEventAsync(evt.CalendarId, evt.Id);
            await SyncNowAsync();
            if (_openPopoverDate is { } d) OpenDayPopover(d);
        }
        catch (Exception ex)
        {
            PopoverStatusText.Text = ex.Message == "scope_upgrade_required"
                ? _i18n.T("event_scope_upgrade")
                : _i18n.T("event_error", new() { ["err"] = ex.Message });
        }
    }

    private void OpenDrawer()
    {
        _updatingControls = true;
        SelectComboTag(CmbLanguage, _settings.Language);
        SelectComboTag(CmbGlassTone, _settings.GlassTone);
        SldUiTextScale.Value = _settings.UiTextScale;
        SldEventTextScale.Value = _settings.EventTextScale;
        ChkAutoTextScale.IsChecked = _settings.AutoTextScale;
        SldGlassOpacity.Value = _settings.GlassOpacity;
        SldGlassSheen.Value = _settings.GlassSheen;
        UpdateSliderLabels();
        RenderAccountsAndCalendarsInDrawer();
        DrawerStatusText.Text = "";
        _updatingControls = false;
        DrawerBackdrop.Visibility = Visibility.Visible;
    }

    private void RenderAccountsAndCalendarsInDrawer()
    {
        AccountsListPanel.Children.Clear();
        CalendarPickerPanel.Children.Clear();

        var accounts = _auth.ListAccountIds();
        if (accounts.Count == 0)
        {
            AccountsListPanel.Children.Add(new TextBlock
            {
                Text = _i18n.T("setup_no_accounts"),
                FontSize = 12,
                Foreground = (System.Windows.Media.Brush)Resources["TextMutedBrush"],
                Margin = new Thickness(0, 2, 0, 4),
            });
        }
        else
        {
            foreach (var acc in accounts)
            {
                var row = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
                var captured = acc;
                var del = new System.Windows.Controls.Button { Content = _i18n.T("setup_disconnect"), Style = (Style)Resources["GlassBtn"], Padding = new Thickness(8, 3, 8, 3), FontSize = 11.5 };
                del.Click += async (_, _) =>
                {
                    _auth.DisconnectAccount(captured);
                    await SyncNowAsync();
                    RenderAccountsAndCalendarsInDrawer();
                };
                DockPanel.SetDock(del, Dock.Right);
                row.Children.Add(del);
                row.Children.Add(new TextBlock
                {
                    Text = acc,
                    Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                AccountsListPanel.Children.Add(row);
            }
        }

        foreach (var cal in _calendar.Cache.Calendars)
        {
            var captured = cal;
            var cb = new System.Windows.Controls.CheckBox
            {
                Content = cal.Summary + (cal.IsPrimary ? _i18n.T("setup_primary_tag") : ""),
                IsChecked = cal.Selected,
                Foreground = (System.Windows.Media.Brush)Resources["TextSecondaryBrush"],
                Margin = new Thickness(0, 2, 0, 3),
                FontSize = 12.5,
            };
            cb.Checked += (_, _) => OnCalendarSelectionChanged(captured, true);
            cb.Unchecked += (_, _) => OnCalendarSelectionChanged(captured, false);
            CalendarPickerPanel.Children.Add(cb);
        }
    }

    private async void OnCalendarSelectionChanged(CalendarInfo cal, bool selected)
    {
        cal.Selected = selected;
        _calendar.SetCalendarSelection(_calendar.Cache.Calendars.Where(c => c.Selected).Select(c => c.Id).ToHashSet());
        await SyncNowAsync();
    }

    private void InitTray()
    {
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "icon.ico");
        var icon = File.Exists(iconPath) ? new Icon(iconPath) : SystemIcons.Application;

        var menu = new Forms.ContextMenuStrip();
        var itemUnlock = new Forms.ToolStripMenuItem("위치 · 크기 조절");
        itemUnlock.Click += (_, _) => Dispatcher.BeginInvoke(() => ToggleUnlock());

        var itemAddAcc = new Forms.ToolStripMenuItem("Google 계정 추가");
        itemAddAcc.Click += (_, _) => Dispatcher.BeginInvoke(async () => await AddGoogleAccountAsync());

        var itemSync = new Forms.ToolStripMenuItem("지금 동기화");
        itemSync.Click += (_, _) => Dispatcher.BeginInvoke(async () => await SyncNowAsync());

        var itemQuit = new Forms.ToolStripMenuItem("프로그램 종료");
        itemQuit.Click += (_, _) => Dispatcher.BeginInvoke(Close);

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
                Dispatcher.BeginInvoke(() => EnterInteractiveMode(openSettings: false));
        };
    }

    private void ToggleUnlock()
    {
        if (_isDesktopMode) EnterInteractiveMode(openSettings: false);
        _unlocked = !_unlocked;
        UnlockOutline.Visibility = _unlocked ? Visibility.Visible : Visibility.Collapsed;
        ResizeGrip.Visibility = _unlocked ? Visibility.Visible : Visibility.Collapsed;
        BtnToggleUnlock.Content = _unlocked ? _i18n.T("btn_unlock_off") : _i18n.T("btn_unlock_on");
        if (!_unlocked) SaveGeometry();
    }

    private async Task AddGoogleAccountAsync()
    {
        if (_isDesktopMode) EnterInteractiveMode(openSettings: true);
        DrawerStatusText.Text = "브라우저에서 Google 로그인을 완료해 주세요...";
        try
        {
            var email = await _auth.LoginInteractiveAsync();
            DrawerStatusText.Text = _i18n.T("setup_flash_connected", new() { ["account"] = email });
            await SyncNowAsync();
            RenderAccountsAndCalendarsInDrawer();
        }
        catch (Exception ex)
        {
            DrawerStatusText.Text = _i18n.T("setup_flash_error", new() { ["error"] = ex.Message });
        }
    }

    private static System.Windows.Media.Brush ParseBrush(string hex, string fallback)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallback)); }
    }

    private static void SelectComboTag(System.Windows.Controls.ComboBox cmb, string tag)
    {
        foreach (ComboBoxItem item in cmb.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                cmb.SelectedItem = item;
                return;
            }
        }
    }

    private void UpdateSliderLabels()
    {
        ValUiTextSize.Text = $"{(int)SldUiTextScale.Value}%";
        ValEventTextSize.Text = $"{(int)SldEventTextScale.Value}%";
        ValGlassOpacity.Text = $"{(int)SldGlassOpacity.Value}%";
        ValGlassSheen.Text = $"{(int)SldGlassSheen.Value}%";
    }

    private void ApplyDraftFromControls()
    {
        if (_updatingControls || !IsLoaded) return;
        _settings.Language = (CmbLanguage.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "auto";
        _settings.GlassTone = (CmbGlassTone.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "dark";
        _settings.UiTextScale = (int)SldUiTextScale.Value;
        _settings.EventTextScale = (int)SldEventTextScale.Value;
        _settings.AutoTextScale = ChkAutoTextScale.IsChecked == true;
        _settings.GlassOpacity = (int)SldGlassOpacity.Value;
        _settings.GlassSheen = (int)SldGlassSheen.Value;

        UpdateSliderLabels();
        _i18n.SetLanguage(_settings.Language);
        ApplyAppearance();
        ApplyLocalizedStaticLabels();
        UpdateClock();
        RenderCalendar();
        RenderLegend();
    }

    // Event handlers
    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_unlocked && e.ChangedButton == MouseButton.Left) Win32Desktop.BeginDrag(_hwnd);
    }

    private void ResizeGrip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_unlocked && e.ChangedButton == MouseButton.Left) Win32Desktop.BeginResize(_hwnd);
    }

    private async void BtnPrevMonth_Click(object sender, RoutedEventArgs e)
    {
        var d = new DateTime(_viewYear, _viewMonth, 1).AddMonths(-1);
        _viewYear = d.Year; _viewMonth = d.Month;
        RenderCalendar();
        await SyncNowAsync();
    }

    private async void BtnNextMonth_Click(object sender, RoutedEventArgs e)
    {
        var d = new DateTime(_viewYear, _viewMonth, 1).AddMonths(1);
        _viewYear = d.Year; _viewMonth = d.Month;
        RenderCalendar();
        await SyncNowAsync();
    }

    private async void BtnToday_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        _viewYear = now.Year; _viewMonth = now.Month;
        RenderCalendar();
        await SyncNowAsync();
    }

    private async void BtnSync_Click(object sender, RoutedEventArgs e) => await SyncNowAsync();
    private void BtnSettings_Click(object sender, RoutedEventArgs e) => OpenDrawer();
    private void BtnClosePopover_Click(object sender, RoutedEventArgs e) => PopoverBackdrop.Visibility = Visibility.Collapsed;
    private void PopoverBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => PopoverBackdrop.Visibility = Visibility.Collapsed;
    private void BtnCloseDrawer_Click(object sender, RoutedEventArgs e) => DrawerBackdrop.Visibility = Visibility.Collapsed;
    private void DrawerBackdrop_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DrawerBackdrop.Visibility = Visibility.Collapsed;
    private void SwallowClick(object sender, MouseButtonEventArgs e) => e.Handled = true;
    private void SettingsControl_Changed(object sender, RoutedEventArgs e) => ApplyDraftFromControls();
    private void SettingsSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplyDraftFromControls();
    private void BtnToggleUnlock_Click(object sender, RoutedEventArgs e) => ToggleUnlock();
    private async void BtnAddGoogleAccount_Click(object sender, RoutedEventArgs e) => await AddGoogleAccountAsync();

    private void BtnSaveAppearance_Click(object sender, RoutedEventArgs e)
    {
        ApplyDraftFromControls();
        SaveSettings();
        DrawerStatusText.Text = _i18n.T("status_saved");
        DrawerBackdrop.Visibility = Visibility.Collapsed;
    }

    private void BtnResetAppearance_Click(object sender, RoutedEventArgs e)
    {
        _settings = new AppearanceSettings();
        SaveSettings();
        OpenDrawer();
        ApplyAppearance();
        ApplyLocalizedStaticLabels();
        RenderCalendar();
        DrawerStatusText.Text = _i18n.T("status_reset");
    }

    private void BtnToggleAddEvent_Click(object sender, RoutedEventArgs e)
    {
        AddEventForm.Visibility = AddEventForm.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (AddEventForm.Visibility == Visibility.Visible) TxtEventTitle.Focus();
    }

    private void BtnCancelAdd_Click(object sender, RoutedEventArgs e) => AddEventForm.Visibility = Visibility.Collapsed;

    private void ChkEventAllDay_Changed(object sender, RoutedEventArgs e)
    {
        TimeInputsPanel.Visibility = ChkEventAllDay.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void BtnSaveEvent_Click(object sender, RoutedEventArgs e)
    {
        if (_openPopoverDate is not { } d) return;
        var title = TxtEventTitle.Text.Trim();
        var calId = CmbEventCalendar.SelectedValue?.ToString();
        if (string.IsNullOrEmpty(title) || string.IsNullOrEmpty(calId)) return;

        PopoverStatusText.Text = _i18n.T("event_saving");
        try
        {
            bool allDay = ChkEventAllDay.IsChecked == true;
            await _calendar.CreateEventAsync(calId, title, d.ToString("yyyy-MM-dd"), allDay, TxtStartTime.Text.Trim(), TxtEndTime.Text.Trim());
            AddEventForm.Visibility = Visibility.Collapsed;
            TxtEventTitle.Text = "";
            await SyncNowAsync();
            OpenDayPopover(d);
        }
        catch (Exception ex)
        {
            PopoverStatusText.Text = ex.Message == "scope_upgrade_required"
                ? _i18n.T("event_scope_upgrade")
                : _i18n.T("event_error", new() { ["err"] = ex.Message });
        }
    }

    private void OnWindowClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        _clockTimer.Stop();
        _syncTimer.Stop();
        _watchdogTimer.Stop();
        _clickWatcher.Dispose();
        SaveGeometry();
        Win32Desktop.CleanupDesktopWindow(_hwnd, _desktopParent);
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }
    }
}

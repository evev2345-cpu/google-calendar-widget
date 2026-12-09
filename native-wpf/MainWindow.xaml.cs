using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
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
    private readonly App _app;
    private readonly bool _isInteractiveOverlay;
    private readonly bool _openSettingsOnLoad;
    private readonly bool _startUnlocked;
    private readonly DateTime? _openDateOnLoad;
    private readonly List<(Border Cell, DateTime Date)> _renderedCells = new();

    private I18nService _i18n => _app.I18n;
    private GoogleAuthService _auth => _app.Auth;
    private GoogleCalendarService _calendar => _app.Calendar;
    private AppearanceSettings _settings { get => _app.Settings; set => _app.Settings = value; }
    private WindowGeometry _geom { get => _app.Geom; set => _app.Geom = value; }
    private int _viewYear { get => _app.ViewYear; set => _app.ViewYear = value; }
    private int _viewMonth { get => _app.ViewMonth; set => _app.ViewMonth = value; }

    private bool _unlocked;
    private bool _closing;
    private bool _updatingControls = true;
    private bool _resizing;
    private string _resizeDir = "BR";
    private System.Windows.Point _resizeStartScreen;
    private double _resizeStartL;
    private double _resizeStartT;
    private double _resizeStartW;
    private double _resizeStartH;
    private IntPtr _hwnd;
    private IntPtr _desktopParent;
    private (int X, int Y, int W, int H) _lastScreenRect;
    private (int X, int Y, int W, int H) _lastVirtualRect;
    private readonly DateTime _createdUtc = DateTime.UtcNow;
    private DateTime? _openPopoverDate;

    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _syncTimer;
    private readonly DispatcherTimer _watchdogTimer;
    private CancellationTokenSource? _monthSyncCts;

    public MainWindow(App app, bool isInteractiveOverlay = false, bool openSettingsOnLoad = false, bool startUnlocked = false, DateTime? openDateOnLoad = null)
    {
        _app = app;
        _isInteractiveOverlay = isInteractiveOverlay;
        _openSettingsOnLoad = openSettingsOnLoad;
        _startUnlocked = startUnlocked;
        _openDateOnLoad = openDateOnLoad;

        ShowActivated = isInteractiveOverlay;
        InitializeComponent();

        _lastScreenRect = (_geom.X, _geom.Y, _geom.Width, _geom.Height);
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
            ApplyTypographyTokens();
            UpdateResponsiveChrome();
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

        if (!_isInteractiveOverlay && src != null)
            src.AddHook(DesktopWndProc);
    }

    private IntPtr DesktopWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Win32Desktop.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(Win32Desktop.MA_NOACTIVATE);
        }
        if (msg == Win32Desktop.WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            var wp = Marshal.PtrToStructure<Win32Desktop.WINDOWPOS>(lParam);
            if ((wp.flags & Win32Desktop.SWP_NOZORDER) == 0)
            {
                wp.hwndInsertAfter = Win32Desktop.HWND_BOTTOM;
                Marshal.StructureToPtr(wp, lParam, false);
            }
        }
        return IntPtr.Zero;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateClock();
        ApplyLocalizedStaticLabels();
        UpdateResponsiveChrome();
        RenderCalendar();
        RenderLegend();
        if (_auth.IsAuthenticated)
            SetSyncBadge("#34D399", _i18n.T("sync_connected"));
        else
            SetSyncBadge("#FBBF24", _i18n.T("sync_not_authenticated"));

        _clockTimer.Start();

        if (_isInteractiveOverlay)
        {
            _updatingControls = false;
            if (_openSettingsOnLoad) OpenDrawer();
            if (_startUnlocked) SetUnlocked(true);
            if (_openDateOnLoad is { } d) OpenDayPopover(d);
            Activate();
        }
        else
        {
            _syncTimer.Start();
            _watchdogTimer.Start();
            EnterDesktopMode();
            _updatingControls = false;
            await SyncNowAsync();
        }
    }

    public void OpenDrawerPublic() => OpenDrawer();
    public void OpenDayPopoverPublic(DateTime date) => OpenDayPopover(date);

    private double _previewWidthOverride;
    private double _previewHeightOverride;
    private double EffectiveWidth => _previewWidthOverride > 0 ? _previewWidthOverride : ActualWidth;
    private double EffectiveHeight => _previewHeightOverride > 0 ? _previewHeightOverride : ActualHeight;

    public void PreparePreviewVisual(double w, double h, bool openSettings = false)
    {
        _previewWidthOverride = w;
        _previewHeightOverride = h;
        ApplyAppearance();
        ApplyLocalizedStaticLabels();
        UpdateResponsiveChrome();
        LiveClockText.Text = "22:30:00";
        LiveDateText.Text = "2026. 12. 04 (금)";
        SetSyncBadge("#34D399", _i18n.T("sync_connected"));
        LastSyncText.Text = "마지막 동기화: 12. 04. 22:30";
        RenderCalendar();
        RenderLegend();
        if (openSettings) OpenDrawer();
    }

    public void SetUnlocked(bool unlocked)
    {
        _unlocked = unlocked;
        UnlockOutline.Visibility = _unlocked ? Visibility.Visible : Visibility.Collapsed;
        ResizeHandlesLayer.Visibility = _unlocked ? Visibility.Visible : Visibility.Collapsed;
        UnlockBar.Visibility = _unlocked ? Visibility.Visible : Visibility.Collapsed;
        BtnToggleUnlock.Content = _unlocked ? _i18n.T("btn_unlock_off") : _i18n.T("btn_unlock_on");

        if (_unlocked)
        {
            DrawerBackdrop.Visibility = Visibility.Collapsed;
            PopoverBackdrop.Visibility = Visibility.Collapsed;
            _app.SetDesktopVisible(false);
        }
        else
        {
            SaveCurrentGeometry();
            _app.CloseInteractive();
        }
    }

    public void RefreshFromSharedState()
    {
        if (_closing) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closing) return;
            ApplyAppearance();
            ApplyLocalizedStaticLabels();
            UpdateClock();
            RenderCalendar();
            RenderLegend();
            if (!_isInteractiveOverlay && _hwnd != IntPtr.Zero && _app.InteractiveWindow == null)
                Win32Desktop.PinToBottom(_hwnd);
        });
    }

    public void SyncGeometryInDesktopMode()
    {
        if (_isInteractiveOverlay || _closing || _hwnd == IntPtr.Zero) return;
        var safe = Win32Desktop.EnsureRectOnScreen((_geom.X, _geom.Y, _geom.Width, _geom.Height));
        _lastScreenRect = safe;
        if (_app.InteractiveWindow == null)
            Win32Desktop.RepositionAtBottom(_hwnd, _lastScreenRect);
    }

    public void MoveToGeometry(WindowGeometry geom)
    {
        Left = geom.X;
        Top = geom.Y;
        Width = geom.Width;
        Height = geom.Height;
    }

    private void SaveSettings()
    {
        _app.SaveSettings();
        _app.NotifyDesktopStateChanged();
    }

    public void SaveCurrentGeometry()
    {
        if (_hwnd != IntPtr.Zero)
        {
            var r = Win32Desktop.GetWindowScreenRect(_hwnd);
            if (r is { W: >= 300, H: >= 280 })
            {
                _lastScreenRect = r.Value;
                _app.SaveGeometry(new WindowGeometry { X = r.Value.X, Y = r.Value.Y, Width = r.Value.W, Height = r.Value.H });
                return;
            }
        }
        _app.SaveGeometry(_geom);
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
        if (_hwnd == IntPtr.Zero || _closing || _isInteractiveOverlay) return;
        _unlocked = false;
        UnlockOutline.Visibility = Visibility.Collapsed;
        ResizeHandlesLayer.Visibility = Visibility.Collapsed;
        PopoverBackdrop.Visibility = Visibility.Collapsed;
        DrawerBackdrop.Visibility = Visibility.Collapsed;

        var cur = Win32Desktop.GetWindowScreenRect(_hwnd);
        if (cur is { W: >= 300, H: >= 280 }) _lastScreenRect = cur.Value;
        _lastScreenRect = Win32Desktop.EnsureRectOnScreen(_lastScreenRect);

        var (embedded, parent, layout) = Win32Desktop.AttachToDesktopMode(_hwnd, _lastScreenRect);
        Win32Desktop.EnableDwmGlassTransparency(_hwnd);
        _desktopParent = parent;
        _lastVirtualRect = Win32Desktop.GetVirtualScreenRect();
        var afterRect = Win32Desktop.GetWindowScreenRect(_hwnd);
        App.LogInfo($"EnterDesktopMode embedded={embedded} layout={layout} parent={parent} vis={Win32Desktop.IsWindowVisible(_hwnd)} want={_lastScreenRect} got={afterRect}");
    }

    public void OnDesktopLeftClick(int screenX, int screenY)
    {
        if (_closing || _isInteractiveOverlay) return;
        var r = _lastScreenRect;
        if (screenX < r.X || screenX > r.X + r.W || screenY < r.Y || screenY > r.Y + r.H)
            return;

        var ownHwnd = _hwnd;
        _ = Task.Run(() =>
        {
            if (_closing) return;
            if (!Win32Desktop.IsEmptyDesktopAt(screenX, screenY, ownHwnd)) return;
            Dispatcher.BeginInvoke(() =>
            {
                if (_closing) return;
                bool isSettings = screenX >= r.X + r.W - 64 && screenY >= r.Y + r.H - 60;
                DateTime? hitDate = isSettings ? null : HitTestDateCell(screenX, screenY);
                _app.OpenInteractive(openSettings: isSettings, openDate: hitDate);
            });
        });
    }

    private DateTime? HitTestDateCell(int screenX, int screenY)
    {
        try
        {
            var pt = PointFromScreen(new System.Windows.Point(screenX, screenY));
            foreach (var (cell, date) in _renderedCells)
            {
                if (!cell.IsVisible) continue;
                var topLeft = cell.TranslatePoint(new System.Windows.Point(0, 0), this);
                if (pt.X >= topLeft.X && pt.X <= topLeft.X + cell.ActualWidth &&
                    pt.Y >= topLeft.Y && pt.Y <= topLeft.Y + cell.ActualHeight)
                {
                    return date;
                }
            }
        }
        catch { }
        return null;
    }

    private bool IsAnyDropDownOpen() =>
        CmbEventCalendar.IsDropDownOpen ||
        CmbLanguage.IsDropDownOpen ||
        CmbGlassTone.IsDropDownOpen ||
        CmbGlassStyle.IsDropDownOpen;

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (!_isInteractiveOverlay || _unlocked || _closing || IsAnyDropDownOpen()) return;
        if ((DateTime.UtcNow - _createdUtc).TotalMilliseconds < 400) return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(150);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_isInteractiveOverlay && !_unlocked && !_closing && !IsActive && !IsAnyDropDownOpen())
                    _app.CloseInteractive();
            });
        });
    }

    private void CheckDesktopRecovery()
    {
        // Never re-show or touch DesktopWindow while InteractiveWindow is active
        if (_isInteractiveOverlay || _closing || _hwnd == IntPtr.Zero || _app.InteractiveWindow != null) return;
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
            Win32Desktop.PinToBottom(_hwnd);
            return;
        }
        if (!Win32Desktop.IsWindowVisible(_hwnd) || Win32Desktop.GetVirtualScreenRect() != _lastVirtualRect)
        {
            var safe = Win32Desktop.EnsureRectOnScreen(_lastScreenRect);
            if (safe != _lastScreenRect)
            {
                _lastScreenRect = safe;
                _app.SaveGeometry(new WindowGeometry { X = safe.X, Y = safe.Y, Width = safe.W, Height = safe.H });
            }
            EnterDesktopMode();
        }
        else
            Win32Desktop.PinToBottom(_hwnd);
    }

    private void ApplyAppearance()
    {
        bool light = _settings.GlassTone == "light";
        bool liquid = !string.Equals(_settings.GlassStyle, "classic", StringComparison.OrdinalIgnoreCase);
        byte alpha = (byte)Math.Clamp((int)Math.Round(_settings.GlassOpacity / 100.0 * 255), 0, 230);
        ShellBorder.Background = new SolidColorBrush(light
            ? Color.FromArgb(alpha, 255, 255, 255)
            : Color.FromArgb(alpha, 18, 22, 30));
        double sheen = Math.Clamp(_settings.GlassSheen / 100.0, 0, 1);
        SheenOverlay.Opacity = sheen;

        // Liquid Glass 3D beveled crystal rim + diagonal specular reflection + corner glints
        ShellBorder.CornerRadius = new CornerRadius(liquid ? 22 : 16);
        SheenOverlay.CornerRadius = new CornerRadius(liquid ? 21 : 15);
        ReadabilityVeil.CornerRadius = new CornerRadius(liquid ? 21 : 15);
        LiquidGlassLayer.Visibility = liquid ? Visibility.Visible : Visibility.Collapsed;
        LiquidGlassLayer.Opacity = Math.Clamp(0.45 + sheen * 0.55, 0.30, 1.0);
        SheenOverlay.Opacity = liquid ? sheen * 0.35 : sheen;

        ShellBorder.BorderThickness = new Thickness(liquid ? 1.8 : 1.5);
        ShellBorder.BorderBrush = liquid
            ? new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb(245, 255, 255, 255), 0.0),
                    new(Color.FromArgb(145, 232, 240, 252), 0.22),
                    new(Color.FromArgb(72, 255, 255, 255), 0.50),
                    new(Color.FromArgb(145, 232, 240, 252), 0.78),
                    new(Color.FromArgb(235, 255, 255, 255), 1.0),
                }
            }
            : new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(1, 1),
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb(200, 255, 255, 255), 0.0),
                    new(Color.FromArgb(88, 220, 238, 255), 0.30),
                    new(Color.FromArgb(26, 255, 255, 255), 0.58),
                    new(Color.FromArgb(64, 255, 255, 255), 0.82),
                    new(Color.FromArgb(150, 255, 255, 255), 1.0),
                }
            };

        NavCapsule.CornerRadius = new CornerRadius(liquid ? 15 : 12);
        NavCapsule.BorderThickness = new Thickness(liquid ? 1.4 : 1);
        NavCapsule.BorderBrush = liquid
            ? new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb(215, 255, 255, 255), 0.0),
                    new(Color.FromArgb(65, 255, 255, 255), 0.48),
                    new(Color.FromArgb(145, 255, 255, 255), 1.0),
                }
            }
            : new LinearGradientBrush
            {
                StartPoint = new System.Windows.Point(0, 0),
                EndPoint = new System.Windows.Point(0, 1),
                GradientStops = new GradientStopCollection
                {
                    new(Color.FromArgb(114, 255, 255, 255), 0.0),
                    new(Color.FromArgb(34, 255, 255, 255), 1.0),
                }
            };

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
        Resources["OverlayBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(242, 245, 248, 252) : Color.FromArgb(236, 18, 22, 30));
        Resources["ControlBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(20, 15, 23, 42) : Color.FromArgb(30, 255, 255, 255));
        Resources["ControlHoverBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(36, 15, 23, 42) : Color.FromArgb(48, 255, 255, 255));
        Resources["ControlBorderBrush"] = new SolidColorBrush(light ? Color.FromArgb(52, 15, 23, 42) : Color.FromArgb(56, 255, 255, 255));
        Resources["ControlHoverBorderBrush"] = new SolidColorBrush(light ? Color.FromArgb(92, 15, 23, 42) : Color.FromArgb(92, 255, 255, 255));
        Resources["InputBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(18, 15, 23, 42) : Color.FromArgb(38, 0, 0, 0));
        Resources["PopupBgBrush"] = new SolidColorBrush(light ? Color.FromArgb(248, 248, 250, 252) : Color.FromArgb(244, 20, 24, 34));
        Resources["SliderTrackBrush"] = new SolidColorBrush(light ? Color.FromArgb(42, 15, 23, 42) : Color.FromArgb(43, 255, 255, 255));
        Resources["ChevronBrush"] = new SolidColorBrush(light ? Color.FromArgb(165, 15, 23, 42) : Color.FromArgb(184, 255, 255, 255));
        Resources["PlaceholderBrush"] = new SolidColorBrush(light ? Color.FromArgb(120, 15, 23, 42) : Color.FromArgb(102, 255, 255, 255));

        // Subtle top/bottom edge readability veil (keeps center transparent, improves text contrast over bright wallpapers)
        ReadabilityVeil.Background = new LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(0, 1),
            GradientStops = new GradientStopCollection
            {
                new(light ? Color.FromArgb(52, 255, 255, 255) : Color.FromArgb(56, 8, 12, 20), 0.0),
                new(light ? Color.FromArgb(12, 255, 255, 255) : Color.FromArgb(12, 8, 12, 20), 0.22),
                new(light ? Color.FromArgb(8, 255, 255, 255) : Color.FromArgb(10, 8, 12, 20), 0.78),
                new(light ? Color.FromArgb(48, 255, 255, 255) : Color.FromArgb(52, 8, 12, 20), 1.0),
            }
        };

        var textShadow = new DropShadowEffect
        {
            Color = light ? Colors.White : Colors.Black,
            BlurRadius = 7,
            ShadowDepth = 0,
            Opacity = light ? 0.88 : 0.78,
        };
        textShadow.Freeze();
        Resources["TextHaloEffect"] = textShadow;
        MonthTitleText.Effect = textShadow;
        LiveClockText.Effect = textShadow;
        LiveDateText.Effect = textShadow;
        SyncStatusText.Effect = textShadow;
        LastSyncText.Effect = textShadow;

        ApplyTypographyTokens();
    }

    private bool IsCompactMode => EffectiveWidth < 680 || EffectiveHeight < 440;

    private void UpdateResponsiveChrome()
    {
        bool ultraCompact = EffectiveWidth < 520;
        bool compact = IsCompactMode;

        SyncStatusText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        LastSyncText.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        LiveDateText.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
        LiveClockText.Visibility = EffectiveWidth < 400 ? Visibility.Collapsed : Visibility.Visible;
        BtnSync.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
        LegendPanel.Visibility = ultraCompact ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ApplyTypographyTokens()
    {
        double autoFactor;
        if (EffectiveWidth > 100 && IsCompactMode)
        {
            autoFactor = Math.Clamp(EffectiveWidth / 960.0, 0.56, 0.85);
        }
        else if (_settings.AutoTextScale && EffectiveWidth > 200)
        {
            autoFactor = Math.Clamp(EffectiveWidth / 1440.0, 0.72, 1.45);
        }
        else
        {
            autoFactor = 1.0;
        }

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

    public async Task SyncNowAsync()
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
        if (_isInteractiveOverlay) _app.NotifyDesktopStateChanged();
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
                FontWeight = FontWeights.Medium,
                Effect = Resources["TextHaloEffect"] as Effect,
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
                    FontWeight = FontWeights.Bold,
                    Foreground = (System.Windows.Media.Brush)fg,
                    Effect = Resources["TextHaloEffect"] as Effect,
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
        _renderedCells.Clear();

        var gridStart = first.AddDays(-leading);
        var today = DateTime.Today;
        var byDate = _calendar.Cache.Events
            .GroupBy(e => e.InstanceDate)
            .ToDictionary(g => g.Key, g => g.OrderBy(e => !e.IsAllDay).ThenBy(e => e.StartTime).ToList());

        double evFs = (double)Resources["FsEvent"];
        bool compactMode = IsCompactMode;
        bool light = _settings.GlassTone == "light";
        double approxCellH = Math.Max(42, (EffectiveHeight - (compactMode ? 120 : 170)) / rows);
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
                    FontWeight = FontWeights.Bold,
                    Foreground = (System.Windows.Media.Brush)fg,
                    Effect = Resources["TextHaloEffect"] as Effect,
                    Margin = new Thickness(0, 0, 0, 4),
                };
            }
            DockPanel.SetDock(dayBadge, Dock.Top);
            cellPanel.Children.Add(dayBadge);

            var eventsStack = new StackPanel();
            if (byDate.TryGetValue(iso, out var dayEvents) && dayEvents.Count > 0)
            {
                if (compactMode)
                {
                    // Compact / mini mode: show sleek color pills/dots instead of text
                    var dotWrap = new WrapPanel
                    {
                        Orientation = System.Windows.Controls.Orientation.Horizontal,
                        Margin = new Thickness(0, 2, 0, 0),
                    };
                    int maxDots = ActualWidth < 460 ? 3 : 5;
                    int showDots = Math.Min(dayEvents.Count, maxDots);
                    for (int k = 0; k < showDots; k++)
                    {
                        var accent = ParseBrush(dayEvents[k].Color, "#60a5fa");
                        dotWrap.Children.Add(new Border
                        {
                            Width = ActualWidth < 460 ? 12 : 16,
                            Height = ActualWidth < 460 ? 5 : 6,
                            CornerRadius = new CornerRadius(3),
                            Background = accent,
                            BorderBrush = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
                            BorderThickness = new Thickness(0.6),
                            Margin = new Thickness(0, 0, 3, 3),
                            ToolTip = dayEvents[k].Title,
                        });
                    }
                    if (dayEvents.Count > maxDots)
                    {
                        dotWrap.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(light ? Color.FromArgb(228, 244, 248, 252) : Color.FromArgb(214, 12, 16, 26)),
                            BorderBrush = new SolidColorBrush(light ? Color.FromArgb(95, 15, 23, 42) : Color.FromArgb(110, 255, 255, 255)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(4, 0, 4, 0),
                            Margin = new Thickness(0, -1, 0, 2),
                            Child = new TextBlock
                            {
                                Text = $"+{dayEvents.Count - maxDots}",
                                FontSize = Math.Max(9.5, evFs * 0.85),
                                FontWeight = FontWeights.Bold,
                                Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
                            }
                        });
                    }
                    eventsStack.Children.Add(dotWrap);
                }
                else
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
                            Background = new SolidColorBrush(light ? Color.FromArgb(228, 244, 248, 252) : Color.FromArgb(214, 12, 16, 26)),
                            BorderBrush = new SolidColorBrush(light ? Color.FromArgb(95, 15, 23, 42) : Color.FromArgb(115, 255, 255, 255)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(6),
                            Padding = new Thickness(7, 2, 7, 2),
                            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                            Child = new TextBlock
                            {
                                Text = $"+{rem}",
                                FontSize = evFs * 0.9,
                                FontWeight = FontWeights.Bold,
                                Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
                            }
                        });
                    }
                }
            }
            cellPanel.Children.Add(eventsStack);

            var capturedDate = cellDate;
            var cellBorder = new Border
            {
                BorderBrush = (System.Windows.Media.Brush)Resources["HairlineBrush"],
                BorderThickness = new Thickness(0, 0, isLastCol ? 0 : 1, isLastRow ? 0 : 1),
                Padding = compactMode ? new Thickness(4, 3, 4, 3) : new Thickness(6, 5, 6, 5),
                Background = isToday ? (System.Windows.Media.Brush)Resources["TodayTintBrush"] : System.Windows.Media.Brushes.Transparent,
                Opacity = inMonth ? 1.0 : 0.38,
                Cursor = System.Windows.Input.Cursors.Hand,
                Child = cellPanel,
            };
            cellBorder.MouseLeftButtonUp += (_, _) =>
            {
                if (_isInteractiveOverlay) OpenDayPopover(capturedDate);
            };
            CalendarGrid.Children.Add(cellBorder);
            _renderedCells.Add((cellBorder, capturedDate));
        }
    }

    private UIElement BuildEventPill(CalendarEvent evt, double fontSize, bool wrap)
    {
        bool liquid = !string.Equals(_settings.GlassStyle, "classic", StringComparison.OrdinalIgnoreCase);
        bool light = _settings.GlassTone == "light";
        var accent = ParseBrush(evt.Color, "#60a5fa");
        var accentColor = ((SolidColorBrush)accent).Color;

        System.Windows.Media.Brush bg;
        if (evt.IsAllDay)
        {
            bg = liquid
                ? new LinearGradientBrush(
                    Color.FromArgb(112, accentColor.R, accentColor.G, accentColor.B),
                    Color.FromArgb(64, accentColor.R, accentColor.G, accentColor.B),
                    90)
                : new SolidColorBrush(Color.FromArgb(80, accentColor.R, accentColor.G, accentColor.B));
        }
        else if (liquid)
        {
            bg = new LinearGradientBrush(
                light ? Color.FromArgb(204, 255, 255, 255) : Color.FromArgb(164, 26, 32, 46),
                light ? Color.FromArgb(156, 241, 245, 249) : Color.FromArgb(132, 12, 16, 26),
                90);
        }
        else
        {
            bg = (System.Windows.Media.Brush)Resources["EventBgBrush"];
        }

        var prefix = evt.IsAllDay
            ? (evt.IsMultiDay ? $"{evt.DayIndex}/{evt.TotalDays} " : _i18n.T("all_day") + " ")
            : (string.IsNullOrEmpty(evt.StartTime) ? "" : evt.StartTime + " ");

        var title = string.IsNullOrEmpty(evt.Title) ? _i18n.T("untitled_event") : evt.Title;
        double titleFs = fontSize * 0.94;
        double lineH = titleFs * 1.32;

        var tb = new TextBlock
        {
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            LineHeight = lineH,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxHeight = wrap ? lineH * 2.05 : lineH * 1.05,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (!string.IsNullOrEmpty(prefix))
        {
            tb.Inlines.Add(new Run(prefix)
            {
                FontSize = titleFs * 0.86,
                Foreground = (System.Windows.Media.Brush)Resources["TextSecondaryBrush"],
                FontWeight = FontWeights.Normal,
            });
        }
        tb.Inlines.Add(new Run(title)
        {
            FontSize = titleFs,
            Foreground = (System.Windows.Media.Brush)Resources["TextPrimaryBrush"],
            FontWeight = FontWeights.Normal,
        });

        // Clean 2-column layout: sleek inset rounded accent bar + crisp text (no bulging curved left border)
        var cardGrid = new Grid();
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cardGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var accentBar = new Border
        {
            Width = 3,
            CornerRadius = new CornerRadius(1.5),
            Background = accent,
            Margin = new Thickness(0, 1.5, 6.5, 1.5),
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        Grid.SetColumn(accentBar, 0);
        Grid.SetColumn(tb, 1);
        cardGrid.Children.Add(accentBar);
        cardGrid.Children.Add(tb);

        var borderBrush = liquid
            ? new LinearGradientBrush(
                light ? Color.FromArgb(185, 255, 255, 255) : Color.FromArgb(68, 255, 255, 255),
                light ? Color.FromArgb(55, 15, 23, 42) : Color.FromArgb(24, 255, 255, 255),
                90)
            : (System.Windows.Media.Brush)Resources["ControlBorderBrush"];

        return new Border
        {
            Background = bg,
            BorderBrush = borderBrush,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(liquid ? 8 : 6),
            Padding = new Thickness(6.5, 4, 7.5, 4),
            Margin = new Thickness(0, 0, 0, 4),
            Child = cardGrid,
        };
    }

    private void OpenDayPopover(DateTime date)
    {
        DrawerBackdrop.Visibility = Visibility.Collapsed;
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
                    FontWeight = FontWeights.Normal,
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

                var popRow = new Grid();
                popRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                popRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var popBar = new Border
                {
                    Width = 3.5,
                    CornerRadius = new CornerRadius(1.75),
                    Background = ParseBrush(evt.Color, "#60a5fa"),
                    Margin = new Thickness(0, 1, 10, 1),
                    VerticalAlignment = VerticalAlignment.Stretch,
                };
                Grid.SetColumn(popBar, 0);
                Grid.SetColumn(cardGrid, 1);
                popRow.Children.Add(popBar);
                popRow.Children.Add(cardGrid);

                PopoverEventsPanel.Children.Add(new Border
                {
                    Background = (System.Windows.Media.Brush)Resources["ControlBgBrush"],
                    BorderBrush = (System.Windows.Media.Brush)Resources["ControlBorderBrush"],
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10, 9, 10, 9),
                    Margin = new Thickness(0, 0, 0, 8),
                    Child = popRow,
                });
            }
        }
        PopoverBackdrop.Visibility = Visibility.Visible;
        AnimatePopoverOpen();
    }

    private static readonly IEasingFunction EaseOut = new CubicEase { EasingMode = EasingMode.EaseOut };

    private void AnimatePopoverOpen()
    {
        var durFast = TimeSpan.FromMilliseconds(160);
        var durCard = TimeSpan.FromMilliseconds(220);

        PopoverBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, durFast) { EasingFunction = EaseOut });
        DayPopoverCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, durCard) { EasingFunction = EaseOut });
        PopoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.93, 1.0, durCard) { EasingFunction = EaseOut });
        PopoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.93, 1.0, durCard) { EasingFunction = EaseOut });
        PopoverTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, durCard) { EasingFunction = EaseOut });
    }

    private void AnimateDrawerOpen()
    {
        var durBg = TimeSpan.FromMilliseconds(160);
        var durSlide = TimeSpan.FromMilliseconds(240);

        DrawerBackdrop.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, durBg) { EasingFunction = EaseOut });
        DrawerCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, durSlide) { EasingFunction = EaseOut });
        DrawerTranslate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(42, 0, durSlide) { EasingFunction = EaseOut });
    }

    private void AnimateMonthSlide(int direction)
    {
        var dur = TimeSpan.FromMilliseconds(160);
        // Cache CalendarGrid as a single GPU texture during the 160ms slide so 42 cells don't re-shade every frame
        CalendarGrid.CacheMode = new BitmapCache();
        var fade = new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = EaseOut };
        var slide = new DoubleAnimation(direction * 18, 0, dur) { EasingFunction = EaseOut };
        slide.Completed += (_, _) => CalendarGrid.CacheMode = null;
        CalendarGrid.BeginAnimation(OpacityProperty, fade);
        CalendarGridTranslate.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    private void ScheduleDebouncedMonthSync()
    {
        _monthSyncCts?.Cancel();
        var cts = new CancellationTokenSource();
        _monthSyncCts = cts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(450, cts.Token);
                await Dispatcher.InvokeAsync(async () =>
                {
                    if (!cts.IsCancellationRequested && !_closing)
                        await SyncNowAsync();
                });
            }
            catch (TaskCanceledException) { }
        });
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
        PopoverBackdrop.Visibility = Visibility.Collapsed;
        _updatingControls = true;
        SelectComboTag(CmbLanguage, _settings.Language);
        SelectComboTag(CmbGlassTone, _settings.GlassTone);
        SelectComboTag(CmbGlassStyle, _settings.GlassStyle);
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
        AnimateDrawerOpen();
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

    public void ToggleUnlock()
    {
        SetUnlocked(!_unlocked);
    }

    public async Task AddGoogleAccountAsync()
    {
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
        _settings.GlassStyle = (CmbGlassStyle.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "liquid";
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
        RenderAccountsAndCalendarsInDrawer();
        if (_isInteractiveOverlay) _app.NotifyDesktopStateChanged();
    }

    // Event handlers
    private void HeaderBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_unlocked && e.ChangedButton == MouseButton.Left)
        {
            try { DragMove(); } catch { }
            SaveCurrentGeometry();
        }
    }

    private void ResizeHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_unlocked || e.ChangedButton != MouseButton.Left || sender is not FrameworkElement fe) return;
        _resizing = true;
        _resizeDir = fe.Tag?.ToString() ?? "BR";
        _resizeStartScreen = PointToScreen(e.GetPosition(this));
        _resizeStartL = Left;
        _resizeStartT = Top;
        _resizeStartW = ActualWidth;
        _resizeStartH = ActualHeight;
        fe.CaptureMouse();
        e.Handled = true;
    }

    private void ResizeHandle_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_resizing) return;
        var cur = PointToScreen(e.GetPosition(this));
        var dpi = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        double dx = (cur.X - _resizeStartScreen.X) * dpi.M11;
        double dy = (cur.Y - _resizeStartScreen.Y) * dpi.M22;

        if (_resizeDir.Contains('R'))
        {
            Width = Math.Max(320, _resizeStartW + dx);
        }
        else if (_resizeDir.Contains('L'))
        {
            double newW = Math.Max(320, _resizeStartW - dx);
            Left = _resizeStartL + (_resizeStartW - newW);
            Width = newW;
        }

        if (_resizeDir.Contains('B'))
        {
            Height = Math.Max(300, _resizeStartH + dy);
        }
        else if (_resizeDir.Contains('T'))
        {
            double newH = Math.Max(300, _resizeStartH - dy);
            Top = _resizeStartT + (_resizeStartH - newH);
            Height = newH;
        }
    }

    private void ResizeHandle_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_resizing) return;
        _resizing = false;
        if (sender is FrameworkElement fe) fe.ReleaseMouseCapture();
        SaveCurrentGeometry();
        e.Handled = true;
    }

    private void BtnLockDone_Click(object sender, RoutedEventArgs e) => SetUnlocked(false);

    private void BtnPrevMonth_Click(object sender, RoutedEventArgs e)
    {
        var d = new DateTime(_viewYear, _viewMonth, 1).AddMonths(-1);
        _viewYear = d.Year; _viewMonth = d.Month;
        RenderCalendar();
        AnimateMonthSlide(-1);
        ScheduleDebouncedMonthSync();
    }

    private void BtnNextMonth_Click(object sender, RoutedEventArgs e)
    {
        var d = new DateTime(_viewYear, _viewMonth, 1).AddMonths(1);
        _viewYear = d.Year; _viewMonth = d.Month;
        RenderCalendar();
        AnimateMonthSlide(1);
        ScheduleDebouncedMonthSync();
    }

    private void BtnToday_Click(object sender, RoutedEventArgs e)
    {
        var now = DateTime.Now;
        _viewYear = now.Year; _viewMonth = now.Month;
        RenderCalendar();
        AnimateMonthSlide(0);
        ScheduleDebouncedMonthSync();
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
        bool show = AddEventForm.Visibility != Visibility.Visible;
        AddEventForm.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
        {
            var dur = TimeSpan.FromMilliseconds(180);
            AddEventForm.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = EaseOut });
            AddFormTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-8, 0, dur) { EasingFunction = EaseOut });
            TxtEventTitle.Focus();
        }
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
        if (_isInteractiveOverlay)
        {
            if (_unlocked) SaveCurrentGeometry();
            _app.SetDesktopVisible(true);
        }
        else
        {
            SaveCurrentGeometry();
            Win32Desktop.CleanupDesktopWindow(_hwnd, _desktopParent);
        }
    }
}

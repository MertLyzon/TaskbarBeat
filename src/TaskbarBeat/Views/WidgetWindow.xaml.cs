using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class WidgetWindow : Window
{
    private static readonly SolidColorBrush SeamlessHitTestBrush = CreateFrozenBrush(Color.FromArgb(0x01, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush SeamlessHoverDarkBrush = CreateFrozenBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush SeamlessHoverLightBrush = CreateFrozenBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
    private static readonly LinearGradientBrush SeamlessHoverBorderDark = CreateVerticalBorderBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF), Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF));
    private static readonly LinearGradientBrush SeamlessHoverBorderLight = CreateVerticalBorderBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00), Color.FromArgb(0x10, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush GlassIdleDarkBrush = CreateFrozenBrush(Color.FromArgb(0xA4, 0x1C, 0x1C, 0x20));
    private static readonly SolidColorBrush GlassHoverDarkBrush = CreateFrozenBrush(Color.FromArgb(0xCE, 0x25, 0x25, 0x2B));
    private static readonly SolidColorBrush GlassIdleLightBrush = CreateFrozenBrush(Color.FromArgb(0xC4, 0xF6, 0xF6, 0xFA));
    private static readonly SolidColorBrush GlassHoverLightBrush = CreateFrozenBrush(Color.FromArgb(0xE6, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ArtBorderDarkBrush = CreateFrozenBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush ArtBorderLightBrush = CreateFrozenBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
    private static readonly SolidColorBrush GlassControlsDarkBg = CreateFrozenBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush GlassControlsDarkBorder = CreateFrozenBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush GlassControlsLightBg = CreateFrozenBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush GlassControlsLightBorder = CreateFrozenBrush(Color.FromArgb(0x1C, 0x00, 0x00, 0x00));
    private static readonly LinearGradientBrush SharedVisualizerHoverMask = CreateVisualizerHoverMask();

    private readonly MediaService _mediaService;
    private readonly SettingsService _settingsService;
    private readonly ThemeService _themeService;
    private readonly TaskbarTracker _taskbarTracker;
    private readonly AudioVisualizerService _visualizerService;
    private readonly FlyoutWindow _flyoutWindow;
    private readonly SleepTimerService _sleepTimerService;
    private readonly Action _openSettings;
    private readonly Action _toggleFloatingMode;
    private readonly Action _exitApp;
    private readonly string? _boundMonitorDevice;

    private readonly DispatcherTimer _progressTimer;
    private readonly Rectangle[] _visualizerBars;
    private readonly double[] _lastBarHeights = new double[SpectrumAnalyzer.DefaultBandCount];
    private double _lastVisCanvasWidth = -1;
    private double _lastVisCanvasHeight = -1;
    private double _lastProgressWidth = -1;
    private VisualizerStyle _lastVisMode = VisualizerStyle.Bars;

    private IntPtr _hwnd;
    private TaskbarPlacement _lastOwnPlacement;
    private MediaSessionInfo _currentMedia = MediaSessionInfo.Empty;
    private WidgetPalette _currentPalette;
    private LinearGradientBrush? _cachedVisualizerBrush;
    private Color _cachedVisualizerAccent;
    private LinearGradientBrush? _cachedTextHoverMask;
    private double _cachedTextMaskTextW = -1;
    private double _cachedTextMaskControlsW = -1;
    private LinearGradientBrush? _cachedSolidCardHoverBrush;
    private Color _cachedSolidCardHoverColor;
    private RadialGradientBrush? _cachedAmbientWashBrush;
    private string _cachedAmbientWashKey = string.Empty;
    private string? _cachedAccentTrackKey;
    private Color? _cachedAccentColor;
    private IReadOnlyList<LyricLine> _syncedLyrics = Array.Empty<LyricLine>();
    private string _lastLyricLine = string.Empty;
    private DateTime _lastPlayingUtc = DateTime.MinValue;
    private DateTime _lastInteractionUtc = DateTime.MinValue;
    private string _lastSourceAppId = string.Empty;
    private bool _isHovered;
    private bool _hoverForcedByCursorWake;
    private bool _isManuallyHidden;
    private bool _settingsPreviewActive;
    private bool _shouldBeVisible;
    private int _consecutiveBehindTaskbarCount;
    private bool _isSuppressedBehindTaskbar;
    private int _animationToken;
    private double _targetRootOpacity;
    private bool _isOpacityAnimating;
    private string _lastMarqueeKey = string.Empty;
    private string _lastPaletteKey = string.Empty;
    private string _lastThumbnailKey = string.Empty;
    private WidgetLayoutStyle? _effectiveLayoutOverride;
    private WidgetLayoutStyle? _layoutOverrideSource;
    private double _effectiveDisplayScale = 1.0;
    private double _lastAppliedScaleKey = -1;
    private double _lastAppliedWidthDip = -1;
    private Storyboard? _eqStoryboard;
    private Storyboard? _titleMarquee;
    private Storyboard? _artistMarquee;
    private IntPtr _menuMouseHook;
    private NativeMethods.LowLevelMouseProc? _menuMouseHookProc;
    private IntPtr _menuKeyboardHook;
    private NativeMethods.LowLevelKeyboardProc? _menuKeyboardHookProc;
    private IntPtr _foregroundHwndAtMenuOpen;
    private DateTime _contextMenuOpenedUtc = DateTime.MinValue;
    private bool _isClosed;

    public WidgetWindow(
        MediaService mediaService,
        SettingsService settingsService,
        ThemeService themeService,
        TaskbarTracker taskbarTracker,
        AudioVisualizerService visualizerService,
        FlyoutWindow flyoutWindow,
        SleepTimerService sleepTimerService,
        Action openSettings,
        Action toggleFloatingMode,
        Action exitApp,
        string? boundMonitorDevice = null)
    {
        InitializeComponent();

        _mediaService = mediaService;
        _settingsService = settingsService;
        _themeService = themeService;
        _taskbarTracker = taskbarTracker;
        _visualizerService = visualizerService;
        _flyoutWindow = flyoutWindow;
        _sleepTimerService = sleepTimerService;
        _openSettings = openSettings;
        _toggleFloatingMode = toggleFloatingMode;
        _exitApp = exitApp;
        _boundMonitorDevice = boundMonitorDevice;

        _currentPalette = WidgetPalette.Create(
            _themeService.ResolveIsDark(_settingsService.Current.Theme),
            ColorExtractor.DefaultDarkAccent);

        _visualizerBars = new Rectangle[SpectrumAnalyzer.DefaultBandCount];
        for (int i = 0; i < _visualizerBars.Length; i++)
        {
            var rect = new Rectangle { RadiusX = 1.2, RadiusY = 1.2 };
            _visualizerBars[i] = rect;
            VisualizerCanvas.Children.Add(rect);
        }

        _progressTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _progressTimer.Tick += (_, _) => UpdateProgressBar();

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += OnClosed;
        DpiChanged += OnDpiChanged;

        _mediaService.MediaChanged += OnMediaChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        _themeService.ThemeChanged += OnThemeChanged;
        _taskbarTracker.PlacementUpdated += OnPlacementUpdated;
    }

    public TaskbarPlacement LastOwnPlacement => _lastOwnPlacement;
    internal Border RootBorderElement => RootBorder;
    internal Border HoverOverlayElement => HoverControlsOverlay;
    internal Grid TextColumnElement => TextColumnGrid;
    internal Grid MainContentElement => MainContentGrid;
    internal Grid ArtContainerElement => ArtContainer;
    internal StackPanel AlwaysControlsElement => AlwaysControlsPanel;
    internal Grid ProgressHostElement => ProgressHost;
    internal Canvas VisualizerCanvasElement => VisualizerCanvas;
    internal Border EqBadgeElement => EqBadge;
    internal Rectangle[] VisualizerBarsForTest => _visualizerBars;
    internal double EffectiveDisplayScaleForTest => _effectiveDisplayScale;
    internal double TitleFontSizeForTest => TitleText.FontSize;
    internal TextBlock ArtistTextElement => ArtistText;
    internal MenuItem CtxTaskbarLyricsElement => CtxTaskbarLyrics;
    internal MenuItem CtxStartWithWindowsElement => CtxStartWithWindows;
    internal ContextMenu WidgetContextMenuElement => WidgetContextMenu;
    internal bool IsMenuMouseHookActiveForTest => _menuMouseHook != IntPtr.Zero;
    internal bool IsMenuWatchersActiveForTest => _menuMouseHook != IntPtr.Zero || _menuKeyboardHook != IntPtr.Zero;
    internal string? BoundMonitorDevice => _boundMonitorDevice;
    internal double TargetRootOpacityForTest => _targetRootOpacity;
    internal bool IsSuppressedBehindTaskbarForTest => _isSuppressedBehindTaskbar;
    internal bool ShouldBeVisibleForTest => _shouldBeVisible;
    internal MediaSessionInfo CurrentMediaForTest => _currentMedia;
    internal void SimulateOpacityShowRecoveryForTest()
    {
        _shouldBeVisible = true;
        Visibility = Visibility.Visible;
        AnimateRootOpacity(1.0, 20, collapseWhenDone: false);
    }

    internal void UpdateProgressBarForTest() => UpdateProgressBar();
    internal void ToggleTaskbarLyricsFromContextMenuForTest() => CtxTaskbarLyrics_Click(CtxTaskbarLyrics, new RoutedEventArgs());
    internal void ToggleStartWithWindowsFromContextMenuForTest() => CtxStartWithWindows_Click(CtxStartWithWindows, new RoutedEventArgs());
    internal void SimulateGlobalMouseDownForTest(int screenX, int screenY) => HandleGlobalMouseDownWhileMenuOpen(screenX, screenY, bypassDebounce: true);
    internal void SimulateEscapeKeyForTest() => HandleGlobalEscapeWhileMenuOpen();
    internal IReadOnlyList<PixelRect> GetOpenContextMenuRectsForTest() => GetOpenContextMenuRects();

    internal static bool IsPointInsideAnyRect(int screenX, int screenY, IReadOnlyList<PixelRect> rects)
    {
        for (int i = 0; i < rects.Count; i++)
        {
            var r = rects[i];
            if (screenX >= r.Left && screenX < r.Right && screenY >= r.Top && screenY < r.Bottom)
            {
                return true;
            }
        }
        return false;
    }

    internal static bool ShouldDismissContextMenuOnForegroundChange(
        IntPtr foregroundHwnd,
        IntPtr foregroundHwndAtOpen,
        uint foregroundPid,
        uint ownPid,
        double elapsedSinceOpenMs,
        bool isShellOverlayForeground)
    {
        if (isShellOverlayForeground) return true;
        if (elapsedSinceOpenMs < 250.0) return false;
        if (foregroundHwnd == IntPtr.Zero || foregroundPid == ownPid) return false;
        return foregroundHwnd != foregroundHwndAtOpen;
    }

    private AppSettings GetEffectiveSettings()
    {
        string? device = !string.IsNullOrWhiteSpace(_boundMonitorDevice)
            ? _boundMonitorDevice
            : (!string.IsNullOrWhiteSpace(_lastOwnPlacement.DeviceName)
                ? _lastOwnPlacement.DeviceName
                : _settingsService.Current.TargetMonitorDevice);
        return _settingsService.Current.ResolveForMonitor(device);
    }

    private WidgetLayoutStyle GetActiveLayout(AppSettings effective)
        => (_effectiveLayoutOverride.HasValue && _layoutOverrideSource == effective.WidgetLayout)
            ? _effectiveLayoutOverride.Value
            : effective.WidgetLayout;

    internal void ApplyMediaForTest(MediaSessionInfo info)
    {
        _currentMedia = info;
        UpdateMediaUi(info);
    }

    internal void HideWidgetForTest() => HideWidget();

    internal void ApplyPlacementMetricsForTest(double widthDip, double heightDip, double effectiveScale)
    {
        Width = widthDip;
        Height = heightDip;
        _effectiveDisplayScale = effectiveScale;
        _lastOwnPlacement = _lastOwnPlacement with
        {
            WidthPx = (int)Math.Round(widthDip),
            HeightPx = (int)Math.Round(heightDip),
            DpiScale = 1.0,
            EffectiveScale = effectiveScale
        };
        ApplyLayoutChrome(GetActiveLayout(GetEffectiveSettings()));
        SyncVisualizerTimer();
        UpdateProgressBar();
        UpdateLayout();
    }

    internal void SetHoverStateForTest(bool hovered, bool hasActiveMedia)
    {
        if (hasActiveMedia && !_currentMedia.HasSession)
        {
            _currentMedia = MediaSessionInfo.Empty with { HasSession = true, Title = "Test Track", Artist = "Test Artist", IsPlaying = true };
        }
        _isHovered = hovered;
        ApplyPaletteAndControls();
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateVerticalBorderBrush(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop(top, 0.0));
        brush.GradientStops.Add(new GradientStop(bottom, 1.0));
        brush.Freeze();
        return brush;
    }

    private static LinearGradientBrush CreateVisualizerHoverMask()
    {
        var visMask = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        // Fade the dedicated right-side visualizer cleanly out on hover so controls never collide with bars.
        visMask.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 0.0));
        visMask.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 1.0));
        visMask.Freeze();
        return visMask;
    }

    private void SetHoverControlsVisible(bool visible, bool animate)
    {
        HoverControlsOverlay.IsHitTestVisible = visible;
        UpdateTextHoverMask(visible);
        double target = visible ? 1.0 : 0.0;

        if (!animate)
        {
            HoverControlsOverlay.BeginAnimation(OpacityProperty, null);
            HoverControlsOverlay.Opacity = target;
            return;
        }

        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(visible ? 140 : 160));
        HoverControlsOverlay.BeginAnimation(OpacityProperty, anim);
    }

    private void UpdateTextHoverMask(bool visible)
    {
        if (!visible)
        {
            TextColumnGrid.OpacityMask = null;
            VisualizerCanvas.OpacityMask = null;
            return;
        }

        double textW = TextColumnGrid.ActualWidth > 20 ? TextColumnGrid.ActualWidth : 170.0;
        double controlsW = HoverControlsOverlay.ActualWidth > 20 ? HoverControlsOverlay.ActualWidth : 82.0;
        double visOcc = VisualizerCanvas.Visibility == Visibility.Visible
            ? (VisualizerCanvas.ActualWidth > 0 ? VisualizerCanvas.ActualWidth + 8.0 : VisualizerCanvas.Width + 8.0)
            : 0.0;
        double textOverlap = Math.Max(0.0, controlsW - visOcc);

        if (textOverlap <= 2.0)
        {
            TextColumnGrid.OpacityMask = null;
        }
        else
        {
            if (_cachedTextHoverMask is null
                || Math.Abs(textW - _cachedTextMaskTextW) > 0.5
                || Math.Abs(textOverlap - _cachedTextMaskControlsW) > 0.5)
            {
                double fadeEnd = Math.Clamp((textW - textOverlap) / textW, 0.12, 0.96);
                double fadeStart = Math.Max(0.0, fadeEnd - 0.16);

                var textMask = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0.5),
                    EndPoint = new Point(1, 0.5)
                };
                textMask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x00, 0x00, 0x00), 0.0));
                textMask.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, 0x00, 0x00, 0x00), fadeStart));
                textMask.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), fadeEnd));
                textMask.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 1.0));
                textMask.Freeze();
                _cachedTextHoverMask = textMask;
                _cachedTextMaskTextW = textW;
                _cachedTextMaskControlsW = textOverlap;
            }

            TextColumnGrid.OpacityMask = _cachedTextHoverMask;
        }

        VisualizerCanvas.OpacityMask = SharedVisualizerHoverMask;
    }

    private void TextColumnGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (HoverControlsOverlay.IsHitTestVisible)
        {
            UpdateTextHoverMask(visible: true);
        }
    }

    private void ApplyHoverOverlayStyle(TaskbarWidgetStyle style, WidgetPalette palette)
    {
        switch (style)
        {
            case TaskbarWidgetStyle.Seamless:
                HoverControlsOverlay.Background = Brushes.Transparent;
                HoverControlsOverlay.BorderBrush = Brushes.Transparent;
                HoverControlsOverlay.BorderThickness = new Thickness(0);
                HoverControlsOverlay.CornerRadius = new CornerRadius(0);
                HoverControlsOverlay.Margin = new Thickness(0);
                HoverControlsOverlay.Padding = new Thickness(6, 0, 4, 0);
                break;

            case TaskbarWidgetStyle.GlassPill:
                HoverControlsOverlay.Background = palette.IsDark ? GlassControlsDarkBg : GlassControlsLightBg;
                HoverControlsOverlay.BorderBrush = palette.IsDark ? GlassControlsDarkBorder : GlassControlsLightBorder;
                HoverControlsOverlay.BorderThickness = new Thickness(1);
                HoverControlsOverlay.CornerRadius = new CornerRadius(6);
                HoverControlsOverlay.Margin = new Thickness(0, 3, 4, 3);
                HoverControlsOverlay.Padding = new Thickness(3, 0, 3, 0);
                break;

            default:
                Color c = palette.HoverSurfaceBrush.Color;
                if (_cachedSolidCardHoverBrush is null || _cachedSolidCardHoverColor != c)
                {
                    var grad = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0.5),
                        EndPoint = new Point(1, 0.5)
                    };
                    grad.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.0));
                    grad.GradientStops.Add(new GradientStop(c, 0.22));
                    grad.GradientStops.Add(new GradientStop(c, 1.0));
                    grad.Freeze();
                    _cachedSolidCardHoverBrush = grad;
                    _cachedSolidCardHoverColor = c;
                }
                HoverControlsOverlay.Background = _cachedSolidCardHoverBrush;
                HoverControlsOverlay.BorderBrush = Brushes.Transparent;
                HoverControlsOverlay.BorderThickness = new Thickness(0);
                HoverControlsOverlay.CornerRadius = new CornerRadius(0, 7, 7, 0);
                HoverControlsOverlay.Margin = new Thickness(0);
                HoverControlsOverlay.Padding = new Thickness(12, 0, 5, 0);
                break;
        }
    }

    private void UpdateAmbientWash(AppSettings settings, bool isDark, Color accent, bool hovered)
    {
        bool isArtOnly = GetActiveLayout(settings) == WidgetLayoutStyle.ArtOnly;
        byte washAlpha = settings.WidgetStyle == TaskbarWidgetStyle.Seamless && !hovered
            ? (byte)0x00
            : (isDark ? (byte)0x26 : (byte)0x1A);
        string washKey = $"{washAlpha}|{accent}|{(isArtOnly ? 'A' : 'W')}";
        if (!string.Equals(washKey, _cachedAmbientWashKey, StringComparison.Ordinal) || _cachedAmbientWashBrush is null)
        {
            var center = isArtOnly ? new Point(0.5, 0.5) : new Point(0.08, 0.5);
            var wash = new RadialGradientBrush
            {
                GradientOrigin = center,
                Center = center,
                RadiusX = isArtOnly ? 0.72 : 0.55,
                RadiusY = isArtOnly ? 0.72 : 1.2
            };
            wash.GradientStops.Add(new GradientStop(Color.FromArgb(washAlpha, accent.R, accent.G, accent.B), 0));
            wash.GradientStops.Add(new GradientStop(Color.FromArgb(0, accent.R, accent.G, accent.B), 1));
            wash.Freeze();
            _cachedAmbientWashBrush = wash;
            _cachedAmbientWashKey = washKey;
        }
        AmbientWash.Background = _cachedAmbientWashBrush;
    }

    public void SetManuallyHidden(bool hidden)
    {
        _isManuallyHidden = hidden;
        UpdateVisibilityAndPlacement(forceTopmostPulse: !hidden);
    }

    public void SetSettingsPreviewActive(bool active)
    {
        _settingsPreviewActive = active;
        UpdateMediaUi(_currentMedia);
        UpdateVisibilityAndPlacement(forceTopmostPulse: active);
    }

    public void SetLyrics(IReadOnlyList<LyricLine> lines)
    {
        _syncedLyrics = lines ?? Array.Empty<LyricLine>();
        _lastLyricLine = string.Empty;
        UpdateMediaUi(_currentMedia);
    }

    public void RefreshNow()
    {
        ApplyPaletteAndControls();
        UpdateMediaUi(_currentMedia);
        UpdateVisibilityAndPlacement(forceTopmostPulse: true);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyle(
            _hwnd,
            NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        BuildEqualizerAnimation();
        // Hydrate immediately so rebuilt widgets (e.g. secondary display topology/settings updates)
        // never briefly render empty media or wiped album art.
        _currentMedia = _mediaService.CurrentMedia;
        if (_currentMedia.HasSession)
        {
            _lastSourceAppId = _currentMedia.SourceAppId;
            if (_currentMedia.IsPlaying)
            {
                _lastPlayingUtc = DateTime.UtcNow;
            }
        }
        ApplyPaletteAndControls();
        UpdateMediaUi(_currentMedia);
        UpdateVisibilityAndPlacement(forceTopmostPulse: true);
        SyncProgressTimer();
    }

    private void OnDpiChanged(object sender, DpiChangedEventArgs e)
    {
        _taskbarTracker.InvalidateCache();
        RefreshNow();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _isClosed = true;
        DismissContextMenu();
        DpiChanged -= OnDpiChanged;
        _progressTimer.Stop();
        _visualizerService.UnregisterConsumer(RenderVisualizerFrame);
        _eqStoryboard?.Stop();
        StopMarquee();
        _taskbarTracker.ForgetWindow(_hwnd);
        _mediaService.MediaChanged -= OnMediaChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        _themeService.ThemeChanged -= OnThemeChanged;
        _taskbarTracker.PlacementUpdated -= OnPlacementUpdated;
    }

    private void OnMediaChanged(object? sender, MediaSessionInfo info)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _currentMedia = info;
            if (info.HasSession)
            {
                if (!string.Equals(info.SourceAppId, _lastSourceAppId, StringComparison.OrdinalIgnoreCase))
                {
                    _lastSourceAppId = info.SourceAppId;
                    _lastInteractionUtc = DateTime.UtcNow;
                }
                if (info.IsPlaying)
                {
                    _lastPlayingUtc = DateTime.UtcNow;
                }
            }
            else
            {
                _lastSourceAppId = string.Empty;
            }

            UpdateMediaUi(info);
            UpdateVisibilityAndPlacement();
        });
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        Dispatcher.BeginInvoke(() =>
        {
            _effectiveLayoutOverride = null;
            _layoutOverrideSource = null;
            _lastMarqueeKey = string.Empty;
            ApplyPaletteAndControls();
            UpdateMediaUi(_currentMedia);
            UpdateVisibilityAndPlacement(forceTopmostPulse: true);
        });
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(ApplyPaletteAndControls);
    }

    private void OnPlacementUpdated(object? sender, TaskbarPlacement _)
    {
        Dispatcher.BeginInvoke(() => UpdateVisibilityAndPlacement());
    }

    private void UpdateMediaUi(MediaSessionInfo info)
    {
        var settings = GetEffectiveSettings();
        bool tr = settings.Language == AppLanguage.Turkish;

        ApplyPaletteAndControls();

        WidgetLayoutStyle activeLayout = GetActiveLayout(settings);
        ApplyLayoutChrome(activeLayout);

        if (!info.HasSession || !info.HasTitle)
        {
            if (_settingsPreviewActive)
            {
                TitleText.Text = "TaskbarBeat";
                ArtistText.Text = tr ? "Canlı önizleme" : "Live preview";
            }
            else
            {
                TitleText.Text = tr ? "Medya yok" : "No media";
                ArtistText.Text = tr ? "Oynatıcı bekleniyor" : "Waiting for player";
            }

            if (activeLayout == WidgetLayoutStyle.CompactSingleLine)
            {
                ArtistClip.Visibility = Visibility.Collapsed;
            }
            else
            {
                ArtistClip.Visibility = Visibility.Visible;
            }

            ArtImage.Source = null;
            ArtFallbackIcon.Visibility = Visibility.Visible;
            EqBadge.Visibility = Visibility.Collapsed;
            _eqStoryboard?.Stop();
            _lastLyricLine = string.Empty;
            SyncVisualizerTimer();
            UpdateProgressBar();
            return;
        }

        if (activeLayout == WidgetLayoutStyle.CompactSingleLine)
        {
            string combined = string.IsNullOrWhiteSpace(info.Artist)
                ? (info.HasTitle ? info.Title : info.SourceDisplayName)
                : $"{info.Title} • {info.Artist}";
            TitleText.Text = combined;
            ArtistClip.Visibility = Visibility.Collapsed;
            _lastLyricLine = string.Empty;
        }
        else
        {
            TitleText.Text = info.HasTitle ? info.Title : info.SourceDisplayName;
            ArtistClip.Visibility = Visibility.Visible;
            string subtitle = ResolveTaskbarSubtitle(settings, activeLayout, info, precomputedElapsed: null, out bool showingLyric);
            ArtistText.Text = subtitle;
            _lastLyricLine = showingLyric ? subtitle : string.Empty;
        }

        bool isArtOnly = activeLayout == WidgetLayoutStyle.ArtOnly;
        TextColumnGrid.Visibility = isArtOnly ? Visibility.Collapsed : Visibility.Visible;
        RootBorder.ToolTip = string.IsNullOrWhiteSpace(info.Artist)
            ? $"{info.Title} ({info.SourceDisplayName})"
            : $"{info.Title} — {info.Artist} ({info.SourceDisplayName})";

        string thumbKey = $"{info.SourceAppId}|{info.Title}|{info.Artist}";
        bool thumbChanged = !string.Equals(thumbKey, _lastThumbnailKey, StringComparison.Ordinal);
        ArtImage.Source = info.Thumbnail;
        ArtFallbackIcon.Visibility = info.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
        if (thumbChanged && info.Thumbnail is not null)
        {
            _lastThumbnailKey = thumbKey;
            ArtImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(160)));
            if (settings.EnableTrackChangeAnimation && activeLayout != WidgetLayoutStyle.ArtOnly && _shouldBeVisible)
            {
                TextColumnGrid.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(160))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
        }

        string playGlyph = info.IsPlaying ? "\uE769" : "\uE768";
        HoverPlayPauseGlyph.Text = playGlyph;
        AlwaysPlayPauseGlyph.Text = playGlyph;

        HoverPrevBtn.IsEnabled = info.CanSkipPrevious;
        AlwaysPrevBtn.IsEnabled = info.CanSkipPrevious;
        HoverNextBtn.IsEnabled = info.CanSkipNext;
        AlwaysNextBtn.IsEnabled = info.CanSkipNext;
        HoverPlayPauseBtn.IsEnabled = info.CanPlayPause;
        AlwaysPlayPauseBtn.IsEnabled = info.CanPlayPause;

        bool showEqBadge = info.IsPlaying && activeLayout == WidgetLayoutStyle.ArtOnly;
        if (showEqBadge)
        {
            EqBadge.Visibility = Visibility.Visible;
            _eqStoryboard?.Begin(this, isControllable: true);
        }
        else
        {
            EqBadge.Visibility = Visibility.Collapsed;
            _eqStoryboard?.Stop(this);
        }

        SyncProgressTimer();
        SyncVisualizerTimer();
        UpdateProgressBar();

        string key = $"{activeLayout}|{TitleText.Text}|{ArtistText.Text}|{settings.WidgetWidth}|{settings.ControlMode}|{settings.ScrollLongText}";
        if (!string.Equals(key, _lastMarqueeKey, StringComparison.Ordinal))
        {
            _lastMarqueeKey = key;
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScheduleMarqueeIfNeeded);
        }
    }

    private void SyncVisualizerTimer()
    {
        var settings = GetEffectiveSettings();
        bool isArtOnly = GetActiveLayout(settings) == WidgetLayoutStyle.ArtOnly;
        double widgetWidthDip = _lastOwnPlacement.WidthPx > 0
            ? _lastOwnPlacement.WidthPx / Math.Max(0.5, _lastOwnPlacement.DpiScale)
            : (ActualWidth > 0 ? ActualWidth : Width);
        bool hasRoomForVisualizer = widgetWidthDip >= (settings.ControlMode == ControlDisplayMode.AlwaysVisible ? 240.0 : 188.0);
        bool shouldRun = settings.EnableVisualizer
                         && !isArtOnly
                         && hasRoomForVisualizer
                         && _currentMedia.HasSession
                         && _currentMedia.IsPlaying
                         && _shouldBeVisible;

        VisualizerCanvas.Visibility = shouldRun ? Visibility.Visible : Visibility.Collapsed;
        VisualizerCanvas.Opacity = settings.VisualizerMode == VisualizerStyle.SubtleGlow ? 0.45 : 0.86;

        if (shouldRun)
        {
            _visualizerService.RegisterConsumer(RenderVisualizerFrame);
        }
        else
        {
            _visualizerService.UnregisterConsumer(RenderVisualizerFrame);
        }
    }

    private void RenderVisualizerFrame(float[] levels)
    {
        double w = VisualizerCanvas.ActualWidth;
        double h = VisualizerCanvas.ActualHeight;
        if (w <= 16 || h <= 4) return;

        int count = _visualizerBars.Length;
        if (levels.Length < count) return;
        var mode = _settingsService.Current.VisualizerMode;

        // Render spectrum cleanly inside its dedicated right-side slot (zero overlap with art or text).
        double gap = w < 42.0 ? 1.2 : 1.5;
        double barW = Math.Max(1.4, (w - gap * (count - 1)) / count);

        bool layoutChanged = Math.Abs(w - _lastVisCanvasWidth) > 0.5
                             || Math.Abs(h - _lastVisCanvasHeight) > 0.5
                             || mode != _lastVisMode;
        if (layoutChanged)
        {
            _lastVisCanvasWidth = w;
            _lastVisCanvasHeight = h;
            _lastVisMode = mode;
        }

        var visBrush = GetVisualizerBrush(_currentPalette.AccentColor);
        for (int i = 0; i < count; i++)
        {
            double barH = SpectrumAnalyzer.ComputeBarHeight(levels[i], h, minBarHeight: 2.0, verticalPadding: 2.0);
            var bar = _visualizerBars[i];

            if (layoutChanged)
            {
                bar.Width = barW;
                Canvas.SetLeft(bar, i * (barW + gap));
            }

            if (!ReferenceEquals(bar.Fill, visBrush))
            {
                bar.Fill = visBrush;
            }

            if (layoutChanged || Math.Abs(barH - _lastBarHeights[i]) >= 0.3)
            {
                _lastBarHeights[i] = barH;
                bar.Height = barH;
                Canvas.SetTop(bar, mode == VisualizerStyle.Mirror ? (h - barH) / 2.0 : h - barH - 1.0);
            }
        }
    }

    private LinearGradientBrush GetVisualizerBrush(Color accent)
    {
        if (_cachedVisualizerBrush is not null && _cachedVisualizerAccent == accent)
        {
            return _cachedVisualizerBrush;
        }

        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xF5, accent.R, accent.G, accent.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x55, accent.R, accent.G, accent.B), 1.0));
        brush.Freeze();
        _cachedVisualizerAccent = accent;
        _cachedVisualizerBrush = brush;
        return brush;
    }

    private void ApplyDisplayScale(WidgetLayoutStyle activeLayout, double scale, double widgetHeightDip)
    {
        double s = Math.Clamp(scale, 0.80, 1.30);
        // Reserve >= 6 DIP top & bottom margin so ArtOnly keeps >= 2 DIP clearance above the 2 DIP progress bar even on compact 32 DIP taskbars.
        double artSize = Math.Clamp(Math.Round(26.0 * s), 18.0, Math.Max(18.0, widgetHeightDip - 12.0));
        ArtContainer.Width = artSize;
        ArtContainer.Height = artSize;
        ArtBorder.CornerRadius = new CornerRadius(Math.Round(Math.Clamp(6.0 * s, 4.0, 8.0)));
        ArtFallbackIcon.FontSize = Math.Round(13.0 * s, 1);
        EqBadge.Width = Math.Round(13.0 * s);
        EqBadge.Height = Math.Round(11.0 * s);
        VisualizerCanvas.Width = Math.Round(Math.Clamp(46.0 * s, 38.0, 56.0));
        VisualizerCanvas.Height = Math.Clamp(Math.Round(20.0 * s), 16.0, Math.Max(16.0, widgetHeightDip - 12.0));
        TitleText.FontSize = Math.Round((activeLayout == WidgetLayoutStyle.CompactSingleLine ? 12.0 : 11.5) * s, 1);
        TitleClip.Height = Math.Ceiling((activeLayout == WidgetLayoutStyle.CompactSingleLine ? 17.0 : 16.0) * s);
        ArtistText.FontSize = Math.Round(10.0 * s, 1);
        ArtistClip.Height = Math.Ceiling(13.0 * s);
    }

    private void ApplyLayoutChrome(WidgetLayoutStyle activeLayout)
    {
        double widgetHeightDip = _lastOwnPlacement.HeightPx > 0
            ? _lastOwnPlacement.HeightPx / Math.Max(0.5, _lastOwnPlacement.DpiScale)
            : 38.0;

        if (activeLayout == WidgetLayoutStyle.ArtOnly)
        {
            Grid.SetColumnSpan(ArtContainer, 4);
            MainContentGrid.Margin = new Thickness(0);
            ArtContainer.Margin = new Thickness(0);
            ArtContainer.HorizontalAlignment = HorizontalAlignment.Center;
            ArtContainer.VerticalAlignment = VerticalAlignment.Center;
            ApplyDisplayScale(activeLayout, _effectiveDisplayScale, widgetHeightDip);
            TextColumnGrid.Visibility = Visibility.Collapsed;
            VisualizerCanvas.Visibility = Visibility.Collapsed;
            AlwaysControlsPanel.Visibility = Visibility.Collapsed;
            Grid.SetColumn(ProgressHost, 0);
            Grid.SetColumnSpan(ProgressHost, 4);
            ProgressHost.Margin = new Thickness(7, 0, 7, 1);
            return;
        }

        Grid.SetColumnSpan(ArtContainer, 1);
        MainContentGrid.Margin = new Thickness(5, 0, 6, 0);
        ArtContainer.Margin = new Thickness(0, 0, 8, 0);
        ArtContainer.HorizontalAlignment = HorizontalAlignment.Left;
        ArtContainer.VerticalAlignment = VerticalAlignment.Center;
        TextColumnGrid.Visibility = Visibility.Visible;
        TextColumnGrid.Margin = new Thickness(0, 0, 0, 2);
        Grid.SetColumn(ProgressHost, 1);
        Grid.SetColumnSpan(ProgressHost, 2);
        ProgressHost.Margin = new Thickness(0, 0, 2, 1);
        Canvas.SetTop(TitleText, activeLayout == WidgetLayoutStyle.CompactSingleLine ? 0.5 : 0.0);
        ApplyDisplayScale(activeLayout, _effectiveDisplayScale, widgetHeightDip);
    }

    private void AnimateArtHoverScale(double target)
    {
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ArtHoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        ArtHoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void ApplyPaletteAndControls()
    {
        var settings = GetEffectiveSettings();
        bool isDark = _themeService.ResolveIsDark(settings.Theme);
        Color accent = ThemeService.ResolveMediaAccentColor(
            settings,
            _currentMedia,
            isDark,
            ref _cachedAccentTrackKey,
            ref _cachedAccentColor);

        WidgetLayoutStyle activeLayout = GetActiveLayout(settings);
        string paletteKey = $"{(isDark ? 'D' : 'L')}|{accent}|{settings.WidgetStyle}|{_isHovered}|{(activeLayout == WidgetLayoutStyle.ArtOnly ? 'A' : 'W')}";
        if (!string.Equals(paletteKey, _lastPaletteKey, StringComparison.Ordinal))
        {
            _lastPaletteKey = paletteKey;
            _currentPalette = WidgetPalette.Create(isDark, accent);
            RootBorder.CornerRadius = settings.WidgetStyle == TaskbarWidgetStyle.Seamless
                ? new CornerRadius(6)
                : new CornerRadius(8);

            ApplySurfaceStyle(settings, isDark, hovered: _isHovered);

            TitleText.Foreground = _currentPalette.PrimaryTextBrush;
            ArtistText.Foreground = _currentPalette.SecondaryTextBrush;
            ArtBorder.Background = _currentPalette.ArtFallbackBrush;
            ArtBorder.BorderBrush = isDark ? ArtBorderDarkBrush : ArtBorderLightBrush;
            ArtFallbackIcon.Foreground = _currentPalette.SecondaryTextBrush;

            EqBar1.Fill = _currentPalette.AccentBrush;
            EqBar2.Fill = _currentPalette.AccentBrush;
            EqBar3.Fill = _currentPalette.AccentBrush;

            ProgressTrack.Background = _currentPalette.ProgressTrackBrush;
            ProgressFill.Background = _currentPalette.AccentBrush;

            ApplyHoverOverlayStyle(settings.WidgetStyle, _currentPalette);

            ApplyButtonTheme(HoverPrevBtn);
            ApplyButtonTheme(HoverPlayPauseBtn);
            ApplyButtonTheme(HoverNextBtn);
            ApplyButtonTheme(AlwaysPrevBtn);
            ApplyButtonTheme(AlwaysPlayPauseBtn);
            ApplyButtonTheme(AlwaysNextBtn);
        }

        WidgetLayoutStyle activeLayoutForControls = activeLayout;
        bool showAlways = settings.ControlMode == ControlDisplayMode.AlwaysVisible
                          && activeLayoutForControls != WidgetLayoutStyle.ArtOnly
                          && _currentMedia.HasSession;
        AlwaysControlsPanel.Visibility = showAlways ? Visibility.Visible : Visibility.Collapsed;

        bool canShowHover = settings.ControlMode == ControlDisplayMode.OnHover
                            && activeLayoutForControls != WidgetLayoutStyle.ArtOnly
                            && (_currentMedia.HasSession || _settingsPreviewActive);

        if (!canShowHover)
        {
            SetHoverControlsVisible(visible: false, animate: false);
        }
        else if (_isHovered)
        {
            SetHoverControlsVisible(visible: true, animate: false);
        }
        else
        {
            SetHoverControlsVisible(visible: false, animate: false);
        }
    }

    private void ApplySurfaceStyle(AppSettings settings, bool isDark, bool hovered)
    {
        switch (settings.WidgetStyle)
        {
            case TaskbarWidgetStyle.Seamless:
                if (hovered)
                {
                    RootBorder.Background = isDark ? SeamlessHoverDarkBrush : SeamlessHoverLightBrush;
                    RootBorder.BorderBrush = isDark ? SeamlessHoverBorderDark : SeamlessHoverBorderLight;
                }
                else
                {
                    // Alpha=1 keeps the entire widget clickable & hoverable on layered WS_EX_LAYERED windows
                    RootBorder.Background = SeamlessHitTestBrush;
                    RootBorder.BorderBrush = Brushes.Transparent;
                }
                break;

            case TaskbarWidgetStyle.GlassPill:
                RootBorder.Background = hovered
                    ? (isDark ? GlassHoverDarkBrush : GlassHoverLightBrush)
                    : (isDark ? GlassIdleDarkBrush : GlassIdleLightBrush);
                RootBorder.BorderBrush = TryFindResource("FluentElevationBorder") as Brush ?? _currentPalette.BorderBrush;
                break;

            default:
                RootBorder.Background = hovered ? _currentPalette.HoverSurfaceBrush : _currentPalette.SurfaceBrush;
                RootBorder.BorderBrush = hovered ? _currentPalette.HoverBorderBrush : _currentPalette.BorderBrush;
                break;
        }

        UpdateAmbientWash(settings, isDark, _currentPalette.AccentColor, hovered);
    }

    private string ResolveTaskbarSubtitle(
        AppSettings effective,
        WidgetLayoutStyle activeLayout,
        MediaSessionInfo info,
        TimeSpan? precomputedElapsed,
        out bool isShowingLyric)
    {
        string fallbackArtist = !string.IsNullOrWhiteSpace(info.Artist)
            ? info.Artist
            : info.SourceDisplayName;
        isShowingLyric = false;

        if (!effective.EnableSyncedLyrics
            || !effective.ShowLyricsOnTaskbar
            || activeLayout != WidgetLayoutStyle.Standard
            || !info.HasSession
            || !info.IsPlaying
            || _syncedLyrics.Count == 0)
        {
            return fallbackArtist;
        }

        TimeSpan elapsed = precomputedElapsed ?? TimelineCalculator.Compute(
            info.Position,
            info.StartTime,
            info.EndTime,
            info.LastUpdatedTime,
            info.IsPlaying,
            info.PlaybackRate,
            DateTimeOffset.UtcNow).Elapsed;

        var lw = LrcParser.GetWindowAt(_syncedLyrics, elapsed);
        if (!string.IsNullOrWhiteSpace(lw.CurrentLine))
        {
            isShowingLyric = true;
            return $"♪ {lw.CurrentLine}";
        }

        return fallbackArtist;
    }

    private void SyncProgressTimer()
    {
        var effective = GetEffectiveSettings();
        bool needProgress = effective.ShowProgressBar;
        bool needLyrics = effective.EnableSyncedLyrics
                          && effective.ShowLyricsOnTaskbar
                          && GetActiveLayout(effective) == WidgetLayoutStyle.Standard
                          && _syncedLyrics.Count > 0;
        bool shouldTick = _shouldBeVisible && _currentMedia.HasSession && _currentMedia.IsPlaying && (needProgress || needLyrics);
        if (shouldTick)
        {
            if (!_progressTimer.IsEnabled) _progressTimer.Start();
        }
        else if (_progressTimer.IsEnabled)
        {
            _progressTimer.Stop();
        }
    }

    private void ApplyButtonTheme(Button btn)
    {
        btn.Foreground = _currentPalette.PrimaryTextBrush;
        btn.Tag = _currentPalette.ControlHoverBrush;
    }

    private void UpdateProgressBar()
    {
        if (!_currentMedia.HasSession)
        {
            ProgressHost.Visibility = Visibility.Collapsed;
            return;
        }

        var effective = GetEffectiveSettings();
        WidgetLayoutStyle activeLayout = GetActiveLayout(effective);

        var snapshot = TimelineCalculator.Compute(
            _currentMedia.Position,
            _currentMedia.StartTime,
            _currentMedia.EndTime,
            _currentMedia.LastUpdatedTime,
            _currentMedia.IsPlaying,
            _currentMedia.PlaybackRate,
            DateTimeOffset.UtcNow);

        if (effective.ShowProgressBar && snapshot.HasValidTimeline)
        {
            ProgressHost.Visibility = Visibility.Visible;
            double trackWidth = ProgressHost.ActualWidth;
            if (trackWidth > 0)
            {
                double newWidth = Math.Clamp(trackWidth * snapshot.Progress, 0, trackWidth);
                if (Math.Abs(newWidth - _lastProgressWidth) >= 0.4)
                {
                    _lastProgressWidth = newWidth;
                    ProgressFill.Width = newWidth;
                }
            }
        }
        else
        {
            ProgressHost.Visibility = Visibility.Collapsed;
        }

        if (activeLayout == WidgetLayoutStyle.Standard && _currentMedia.HasTitle)
        {
            TimeSpan? elapsed = snapshot.HasValidTimeline ? snapshot.Elapsed : _currentMedia.Position;
            string nextSubtitle = ResolveTaskbarSubtitle(effective, activeLayout, _currentMedia, elapsed, out bool showingLyric);
            if (!string.Equals(ArtistText.Text, nextSubtitle, StringComparison.Ordinal))
            {
                ArtistText.Text = nextSubtitle;
                _lastLyricLine = showingLyric ? nextSubtitle : string.Empty;
                _lastMarqueeKey = string.Empty;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScheduleMarqueeIfNeeded);
            }
        }
    }

    private void UpdateVisibilityAndPlacement(bool forceTopmostPulse = false)
    {
        // Guard against pre-Show() calls (SetManuallyHidden / SetSettingsPreviewActive) so _shouldBeVisible
        // and RootBorder.Opacity never latch out of sync before _hwnd exists on secondary displays.
        if (_hwnd == IntPtr.Zero || !IsLoaded) return;

        var globalSettings = _settingsService.Current;
        string? monitorDevice = _boundMonitorDevice ?? globalSettings.TargetMonitorDevice;
        // Bound multi-monitor widgets must never hijack the primary taskbar if their display disappears temporarily.
        var placement = _taskbarTracker.ComputePlacementForMonitor(
            globalSettings,
            monitorDevice,
            allowPrimaryFallback: string.IsNullOrWhiteSpace(_boundMonitorDevice));
        _lastOwnPlacement = placement;

        var settings = globalSettings.ResolveForMonitor(_boundMonitorDevice ?? placement.DeviceName);
        bool monitorEnabled = globalSettings.IsMonitorEnabled(_boundMonitorDevice ?? placement.DeviceName);

        double dpi = Math.Max(0.5, placement.DpiScale);
        double newScale = placement.EffectiveScale > 0 ? placement.EffectiveScale : 1.0;
        double widgetWidthDip = placement.WidthPx > 0 ? placement.WidthPx / dpi : Width;
        double widgetHeightDip = placement.HeightPx > 0 ? placement.HeightPx / dpi : 38.0;

        // Keep WPF layout bounds in sync with physical Win32 bounds so ArtOnly centers inside 42 DIP, never stale 248 DIP.
        if (placement.WidthPx > 0 && Math.Abs(Width - widgetWidthDip) > 0.5)
        {
            Width = widgetWidthDip;
        }
        if (placement.HeightPx > 0 && Math.Abs(Height - widgetHeightDip) > 0.5)
        {
            Height = widgetHeightDip;
        }

        double scaleKey = Math.Round(newScale * 100.0) * 1000.0 + Math.Round(widgetHeightDip);
        if (Math.Abs(newScale - _effectiveDisplayScale) > 0.005
            || Math.Abs(scaleKey - _lastAppliedScaleKey) > 0.5
            || Math.Abs(widgetWidthDip - _lastAppliedWidthDip) > 0.5)
        {
            _effectiveDisplayScale = newScale;
            _lastAppliedScaleKey = scaleKey;
            _lastAppliedWidthDip = widgetWidthDip;
            ApplyLayoutChrome(GetActiveLayout(settings));
            SyncVisualizerTimer();
            UpdateProgressBar();
            _lastMarqueeKey = string.Empty;
        }

        if (_effectiveLayoutOverride != placement.EffectiveLayout || _layoutOverrideSource != settings.WidgetLayout)
        {
            _effectiveLayoutOverride = placement.EffectiveLayout;
            _layoutOverrideSource = settings.WidgetLayout;
            UpdateMediaUi(_currentMedia);
        }

        if (globalSettings.IsFloatingMode || !monitorEnabled)
        {
            HideWidget();
            return;
        }

        double graceSeconds = Math.Max(settings.AutoHideDelaySeconds, 5);
        bool withinGraceWindow = _currentMedia.HasSession
                                 && _currentMedia.HasTitle
                                 && ((_lastPlayingUtc != DateTime.MinValue && (DateTime.UtcNow - _lastPlayingUtc).TotalSeconds < settings.AutoHideDelaySeconds)
                                     || (_lastInteractionUtc != DateTime.MinValue && (DateTime.UtcNow - _lastInteractionUtc).TotalSeconds < graceSeconds));

        bool cursorOverSlot = _currentMedia.HasSession
                              && _currentMedia.HasTitle
                              && TaskbarTracker.IsCursorOverPlacement(placement);

        bool contextMenuOpen = WidgetContextMenu is { IsOpen: true };
        bool mediaAllowsShow = _settingsPreviewActive || _isHovered || cursorOverSlot || contextMenuOpen || _flyoutWindow.IsVisible || settings.IdleMode switch
        {
            IdleBehavior.AutoHide => (_currentMedia.HasSession && _currentMedia.IsPlaying) || withinGraceWindow,
            IdleBehavior.ShowPaused => _currentMedia.HasSession && _currentMedia.HasTitle,
            IdleBehavior.ShowPlaceholder => true,
            _ => _currentMedia.HasSession && _currentMedia.IsPlaying
        };

        bool visible = !_isManuallyHidden
                       && mediaAllowsShow
                       && (_settingsPreviewActive || (placement.FitsCleanly && !placement.IsTaskbarHidden && !placement.IsFullscreenOccluded));

        if (visible)
        {
            if (Visibility != Visibility.Visible)
            {
                Visibility = Visibility.Visible;
                forceTopmostPulse = true;
            }

            if (contextMenuOpen)
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                uint fgPid = 0;
                if (fg != IntPtr.Zero) NativeMethods.GetWindowThreadProcessId(fg, out fgPid);
                bool shellFg = _taskbarTracker.IsShellOverlayForegroundForTaskbar(placement.TargetTaskbarHwnd);
                double elapsedMs = (DateTime.UtcNow - _contextMenuOpenedUtc).TotalMilliseconds;

                // If HideFlyout() restored an external foreground window during the initial settle window,
                // capture that baseline so we only dismiss on a subsequent real window switch.
                if (!shellFg && elapsedMs < 250.0 && fg != IntPtr.Zero && fgPid != (uint)Environment.ProcessId)
                {
                    _foregroundHwndAtMenuOpen = fg;
                }

                if (ShouldDismissContextMenuOnForegroundChange(
                        fg, _foregroundHwndAtMenuOpen, fgPid, (uint)Environment.ProcessId, elapsedMs, shellFg))
                {
                    DismissContextMenu();
                    contextMenuOpen = false;
                }
                else
                {
                    // Never fight Z-order via SetWindowPos(HWND_TOPMOST/NOTOPMOST) while our own ContextMenu is open.
                    _taskbarTracker.UpdateWindowPollingState(_hwnd, true);
                    return;
                }
            }

            bool isAboveTaskbar = _taskbarTracker.ApplyPlacement(_hwnd, placement, forceTopmostPulse);
            if (isAboveTaskbar)
            {
                _consecutiveBehindTaskbarCount = 0;
            }
            else
            {
                _consecutiveBehindTaskbarCount++;
            }

            bool shellOverlayActive = !isAboveTaskbar
                                      && _taskbarTracker.IsShellOverlayForegroundForTaskbar(placement.TargetTaskbarHwnd);
            bool suppressBehindTaskbar = TaskbarTracker.ShouldSuppressBehindTaskbar(
                isAboveTaskbar,
                shellOverlayActive,
                _consecutiveBehindTaskbarCount);

            if (suppressBehindTaskbar)
            {
                if (!_isSuppressedBehindTaskbar)
                {
                    _isSuppressedBehindTaskbar = true;
                    _isHovered = false;
                    _hoverForcedByCursorWake = false;
                    SetHoverControlsVisible(visible: false, animate: false);
                    IsHitTestVisible = false;
                    AnimateRootOpacity(0.0, 110, collapseWhenDone: false);
                }
            }
            else
            {
                if (_isSuppressedBehindTaskbar)
                {
                    _isSuppressedBehindTaskbar = false;
                    IsHitTestVisible = true;
                    AnimateRootOpacity(1.0, 140, collapseWhenDone: false);
                }

                if (!_shouldBeVisible)
                {
                    _shouldBeVisible = true;
                    AnimateRootOpacity(1.0, 170, collapseWhenDone: false);
                    SyncProgressTimer();
                    SyncVisualizerTimer();
                    if (_currentMedia.HasSession && _currentMedia.IsPlaying && GetActiveLayout(settings) == WidgetLayoutStyle.ArtOnly)
                    {
                        _eqStoryboard?.Begin(this, isControllable: true);
                    }
                    if (settings.ScrollLongText && _currentMedia.HasSession)
                    {
                        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, ScheduleMarqueeIfNeeded);
                    }
                }
                else if (_targetRootOpacity < 0.99 || (!_isOpacityAnimating && RootBorder.Opacity < 0.99))
                {
                    AnimateRootOpacity(1.0, 140, collapseWhenDone: false);
                }

                WidgetLayoutStyle activeLayout = GetActiveLayout(settings);
                if (cursorOverSlot && !_isHovered)
                {
                    _isHovered = true;
                    _hoverForcedByCursorWake = true;
                    _lastInteractionUtc = DateTime.UtcNow;
                    ApplySurfaceStyle(settings, _currentPalette.IsDark, hovered: true);
                    if (settings.ControlMode == ControlDisplayMode.OnHover
                        && activeLayout != WidgetLayoutStyle.ArtOnly
                        && (_currentMedia.HasSession || _settingsPreviewActive))
                    {
                        SetHoverControlsVisible(visible: true, animate: true);
                    }
                }
                else if (_hoverForcedByCursorWake && !cursorOverSlot && !IsMouseOver)
                {
                    _hoverForcedByCursorWake = false;
                    _isHovered = false;
                    ApplySurfaceStyle(settings, _currentPalette.IsDark, hovered: false);
                    if (settings.ControlMode == ControlDisplayMode.OnHover)
                    {
                        SetHoverControlsVisible(visible: false, animate: true);
                    }
                }
            }
        }
        else
        {
            HideWidget();
        }

        _taskbarTracker.UpdateWindowPollingState(_hwnd, _shouldBeVisible || (_currentMedia.HasSession && _currentMedia.HasTitle));
    }

    private void HideWidget()
    {
        if (!_shouldBeVisible && Visibility != Visibility.Visible) return;
        _shouldBeVisible = false;
        _hoverForcedByCursorWake = false;
        _isSuppressedBehindTaskbar = false;
        _consecutiveBehindTaskbarCount = 0;
        IsHitTestVisible = true;
        _taskbarTracker.UpdateWindowPollingState(_hwnd, _currentMedia.HasSession && _currentMedia.HasTitle);
        SyncProgressTimer();
        SyncVisualizerTimer();
        _eqStoryboard?.Stop(this);
        StopMarquee();
        // Do NOT close the shared _flyoutWindow here: in multi-monitor mode, a hidden secondary widget
        // must never dismiss an open flyout anchored on the other display.
        AnimateRootOpacity(0.0, 150, collapseWhenDone: true);
    }

    private void AnimateRootOpacity(double target, int durationMs, bool collapseWhenDone)
    {
        int token = ++_animationToken;
        _targetRootOpacity = target;
        _isOpacityAnimating = true;

        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(durationMs))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };

        anim.Completed += (_, _) =>
        {
            if (token != _animationToken) return;
            _isOpacityAnimating = false;
            // Clear WPF's HoldEnd animation clock so Opacity never locks at 0 across rapid hide/show transitions.
            RootBorder.BeginAnimation(OpacityProperty, null);
            RootBorder.Opacity = target;
            if (collapseWhenDone && !_shouldBeVisible)
            {
                Visibility = Visibility.Collapsed;
            }
        };

        RootBorder.BeginAnimation(OpacityProperty, anim);
    }

    private void BuildEqualizerAnimation()
    {
        _eqStoryboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        AddEqBarAnimation(EqBar1, 3, 9, 420, 0);
        AddEqBarAnimation(EqBar2, 8, 3, 520, 120);
        AddEqBarAnimation(EqBar3, 4, 9, 460, 220);
    }

    private void AddEqBarAnimation(FrameworkElement bar, double from, double to, int ms, int beginMs)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            AutoReverse = true,
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(anim, bar);
        Storyboard.SetTargetProperty(anim, new PropertyPath(HeightProperty));
        _eqStoryboard!.Children.Add(anim);
    }

    private void ScheduleMarqueeIfNeeded()
    {
        StopMarquee();

        var effective = GetEffectiveSettings();
        bool isArtOnly = GetActiveLayout(effective) == WidgetLayoutStyle.ArtOnly;
        if (!_shouldBeVisible || !effective.ScrollLongText || isArtOnly) return;

        TitleText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ArtistText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        double titleContainer = TitleClip.ActualWidth;
        if (titleContainer > 10 && TitleText.DesiredSize.Width > titleContainer + 2)
        {
            double overflow = TitleText.DesiredSize.Width - titleContainer + 8;
            _titleMarquee = CreateMarqueeStoryboard(TitleTranslate, overflow);
            _titleMarquee.Begin(this, isControllable: true);
        }

        double artistContainer = ArtistClip.ActualWidth;
        if (artistContainer > 10 && ArtistText.DesiredSize.Width > artistContainer + 2)
        {
            double overflow = ArtistText.DesiredSize.Width - artistContainer + 8;
            _artistMarquee = CreateMarqueeStoryboard(ArtistTranslate, overflow);
            _artistMarquee.Begin(this, isControllable: true);
        }
    }

    private static Storyboard CreateMarqueeStoryboard(TranslateTransform target, double overflowPx)
    {
        double travelSeconds = Math.Clamp(overflowPx / 26.0, 2.5, 8.0);
        double pauseStart = 2.0;
        double pauseEnd = 1.6;
        double returnSeconds = 1.2;

        var anim = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pauseStart))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflowPx, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pauseStart + travelSeconds))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflowPx, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pauseStart + travelSeconds + pauseEnd))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pauseStart + travelSeconds + pauseEnd + returnSeconds))));

        var sb = new Storyboard();
        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, new PropertyPath(TranslateTransform.XProperty));
        sb.Children.Add(anim);
        return sb;
    }

    private void StopMarquee()
    {
        _titleMarquee?.Stop(this);
        _artistMarquee?.Stop(this);
        TitleTranslate.X = 0;
        ArtistTranslate.X = 0;
    }

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        if (WidgetContextMenu is { IsOpen: true }) return;
        var effective = GetEffectiveSettings();
        WidgetLayoutStyle activeLayout = GetActiveLayout(effective);
        _isHovered = true;
        _hoverForcedByCursorWake = false;
        _lastInteractionUtc = DateTime.UtcNow;
        ApplySurfaceStyle(effective, _currentPalette.IsDark, hovered: true);

        if (activeLayout == WidgetLayoutStyle.ArtOnly)
        {
            AnimateArtHoverScale(1.06);
        }

        if (effective.ControlMode == ControlDisplayMode.OnHover
            && activeLayout != WidgetLayoutStyle.ArtOnly
            && (_currentMedia.HasSession || _settingsPreviewActive))
        {
            SetHoverControlsVisible(visible: true, animate: true);
        }
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        var effective = GetEffectiveSettings();
        _isHovered = false;
        _hoverForcedByCursorWake = false;
        ApplySurfaceStyle(effective, _currentPalette.IsDark, hovered: false);
        AnimateArtHoverScale(1.0);

        if (effective.ControlMode == ControlDisplayMode.OnHover)
        {
            SetHoverControlsVisible(visible: false, animate: true);
        }
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (WidgetContextMenu is { IsOpen: true })
        {
            DismissContextMenu();
        }

        _lastInteractionUtc = DateTime.UtcNow;
        var anchor = TaskbarTracker.ToAnchorDipRect(_lastOwnPlacement);
        var workArea = TaskbarTracker.ToWorkAreaDipRect(_lastOwnPlacement);
        _flyoutWindow.ToggleAt(anchor, workArea, _currentPalette);
    }

    private async void Root_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            await _mediaService.TogglePlayPauseAsync();
        }
    }

    private async void Root_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_currentMedia.SessionCount > 1)
        {
            e.Handled = true;
            await _mediaService.SwitchSessionAsync(e.Delta > 0 ? -1 : 1);
        }
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button) return true;
            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private async void PrevBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.PreviousAsync();
    }

    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void NextBtn_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.NextAsync();
    }

    private void WidgetContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        _contextMenuOpenedUtc = DateTime.UtcNow;
        _flyoutWindow.HideFlyout();
        _foregroundHwndAtMenuOpen = NativeMethods.GetForegroundWindow();

        var effectiveForHover = GetEffectiveSettings();
        if (_isHovered || _hoverForcedByCursorWake || HoverControlsOverlay.IsHitTestVisible)
        {
            _isHovered = false;
            _hoverForcedByCursorWake = false;
            ApplySurfaceStyle(effectiveForHover, _currentPalette.IsDark, hovered: false);
            AnimateArtHoverScale(1.0);
            if (effectiveForHover.ControlMode == ControlDisplayMode.OnHover)
            {
                SetHoverControlsVisible(visible: false, animate: false);
            }
        }

        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        CtxPlayPause.Header = _currentMedia.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        CtxPlayPause.IsEnabled = _currentMedia.HasSession;
        CtxPrev.Header = tr ? "Önceki" : "Previous";
        CtxPrev.IsEnabled = _currentMedia.HasSession && _currentMedia.CanSkipPrevious;
        CtxNext.Header = tr ? "Sonraki" : "Next";
        CtxNext.IsEnabled = _currentMedia.HasSession && _currentMedia.CanSkipNext;
        CtxSwitchSource.Header = tr
            ? $"Kaynak Değiştir ({_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount})"
            : $"Switch Source ({_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount})";
        CtxSwitchSource.Visibility = _currentMedia.SessionCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        CtxCopyTrack.Header = tr ? "Şarkı Bilgisini Kopyala" : "Copy Track Info";
        CtxCopyTrack.IsEnabled = _currentMedia.HasTitle;
        string min = tr ? "dk" : "min";
        CtxSleepTimer.Header = _sleepTimerService.IsActive
            ? (tr ? $"Uyku Zamanlayıcı ({_sleepTimerService.FormattedRemaining})" : $"Sleep Timer ({_sleepTimerService.FormattedRemaining})")
            : (tr ? "Uyku Zamanlayıcı" : "Sleep Timer");
        CtxSleep15.Header = $"15 {min}";
        CtxSleep30.Header = $"30 {min}";
        CtxSleep45.Header = $"45 {min}";
        CtxSleep60.Header = $"60 {min}";
        CtxSleepCancel.Header = tr ? "İptal" : "Cancel";
        CtxSleepCancel.IsEnabled = _sleepTimerService.IsActive;
        CtxOpenApp.Header = _currentMedia.HasSession
            ? (tr ? $"{_currentMedia.SourceDisplayName} Uygulamasını Aç" : $"Open {_currentMedia.SourceDisplayName}")
            : (tr ? "Uygulamayı Aç" : "Open App");
        CtxOpenApp.IsEnabled = _currentMedia.HasSession;
        CtxDetach.Header = tr ? "Yüzer Pencereye Ayır" : "Detach to Floating Window";

        var effective = GetEffectiveSettings();
        string? dev = _boundMonitorDevice ?? _lastOwnPlacement.DeviceName;
        bool hasCustomProfile = _settingsService.Current.TryGetMonitorProfile(dev, out _);
        CtxDisplayAppearance.Header = _settingsService.Current.TargetMonitorDevice == AppSettings.AllMonitorsToken
            ? (tr ? "Görünüm (Bu Ekran)" : "Appearance (This Display)")
            : (tr ? "Görünüm" : "Appearance");
        CtxStyleSeamless.Header = tr ? "Şeffaf (Windows 11)" : "Seamless (Windows 11)";
        CtxStyleGlass.Header = tr ? "Cam Kapsül" : "Glass Pill";
        CtxStyleSolid.Header = tr ? "Belirgin Kart" : "Solid Card";
        CtxStyleSeamless.IsChecked = effective.WidgetStyle == TaskbarWidgetStyle.Seamless;
        CtxStyleGlass.IsChecked = effective.WidgetStyle == TaskbarWidgetStyle.GlassPill;
        CtxStyleSolid.IsChecked = effective.WidgetStyle == TaskbarWidgetStyle.SolidCard;

        CtxLayoutStandard.Header = tr ? "Standart (2 satır)" : "Standard (2 lines)";
        CtxLayoutCompact.Header = tr ? "Tek Satır" : "Compact Single-Line";
        CtxLayoutArtOnly.Header = tr ? "Sadece Simge" : "Icon Only";
        CtxLayoutStandard.IsChecked = effective.WidgetLayout == WidgetLayoutStyle.Standard;
        CtxLayoutCompact.IsChecked = effective.WidgetLayout == WidgetLayoutStyle.CompactSingleLine;
        CtxLayoutArtOnly.IsChecked = effective.WidgetLayout == WidgetLayoutStyle.ArtOnly;

        CtxResetMonitorProfile.Header = tr ? "Ortak Varsayılana Dön" : "Reset to Shared Default";
        var resetVis = hasCustomProfile ? Visibility.Visible : Visibility.Collapsed;
        CtxResetProfileSep.Visibility = resetVis;
        CtxResetMonitorProfile.Visibility = resetVis;

        CtxTaskbarLyrics.Header = tr ? "Görev Çubuğunda Şarkı Sözü" : "Taskbar Lyrics";
        CtxTaskbarLyrics.IsChecked = _settingsService.Current.EnableSyncedLyrics && _settingsService.Current.ShowLyricsOnTaskbar;

        CtxStartWithWindows.Header = tr ? "Windows ile başlat" : "Start with Windows";
        CtxStartWithWindows.IsChecked = _settingsService.Current.StartWithWindows;

        CtxSettings.Header = tr ? "Ayarlar..." : "Settings...";
        CtxExit.Header = tr ? "Çıkış" : "Exit";

        StartOutsideClickWatcher();
    }

    private void WidgetContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        StopOutsideClickWatcher();
        _foregroundHwndAtMenuOpen = IntPtr.Zero;
        CtxSleepTimer.IsSubmenuOpen = false;
        CtxDisplayAppearance.IsSubmenuOpen = false;

        if (!IsMouseOver && (_isHovered || _hoverForcedByCursorWake || HoverControlsOverlay.IsHitTestVisible))
        {
            var effective = GetEffectiveSettings();
            _isHovered = false;
            _hoverForcedByCursorWake = false;
            ApplySurfaceStyle(effective, _currentPalette.IsDark, hovered: false);
            AnimateArtHoverScale(1.0);
            if (effective.ControlMode == ControlDisplayMode.OnHover)
            {
                SetHoverControlsVisible(visible: false, animate: false);
            }
        }
    }

    internal void DismissContextMenu()
    {
        StopOutsideClickWatcher();
        CtxSleepTimer.IsSubmenuOpen = false;
        CtxDisplayAppearance.IsSubmenuOpen = false;
        if (WidgetContextMenu.IsOpen)
        {
            WidgetContextMenu.IsOpen = false;
        }
    }

    private void StartOutsideClickWatcher()
    {
        using var currentProc = Process.GetCurrentProcess();
        using var module = currentProc.MainModule;
        IntPtr hMod = NativeMethods.GetModuleHandle(module?.ModuleName);

        if (_menuMouseHook == IntPtr.Zero)
        {
            try
            {
                _menuMouseHookProc = MenuMouseHookCallback;
                _menuMouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _menuMouseHookProc, hMod, 0);
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"Context menu outside-click hook failed: {ex.Message}");
            }
        }

        if (_menuKeyboardHook == IntPtr.Zero)
        {
            try
            {
                _menuKeyboardHookProc = MenuKeyboardHookCallback;
                _menuKeyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _menuKeyboardHookProc, hMod, 0);
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"Context menu Escape hook failed: {ex.Message}");
            }
        }
    }

    private void StopOutsideClickWatcher()
    {
        if (_menuMouseHook != IntPtr.Zero)
        {
            try
            {
                NativeMethods.UnhookWindowsHookEx(_menuMouseHook);
            }
            catch { }
            _menuMouseHook = IntPtr.Zero;
            _menuMouseHookProc = null;
        }

        if (_menuKeyboardHook != IntPtr.Zero)
        {
            try
            {
                NativeMethods.UnhookWindowsHookEx(_menuKeyboardHook);
            }
            catch { }
            _menuKeyboardHook = IntPtr.Zero;
            _menuKeyboardHookProc = null;
        }
    }

    private IntPtr MenuMouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            int msg = wParam.ToInt32();
            if (msg is NativeMethods.WM_LBUTTONDOWN
                or NativeMethods.WM_RBUTTONDOWN
                or NativeMethods.WM_MBUTTONDOWN
                or NativeMethods.WM_XBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                int x = info.pt.X;
                int y = info.pt.Y;
                Dispatcher.BeginInvoke(DispatcherPriority.Send, () => HandleGlobalMouseDownWhileMenuOpen(x, y));
            }
        }

        return NativeMethods.CallNextHookEx(_menuMouseHook, nCode, wParam, lParam);
    }

    private IntPtr MenuKeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)NativeMethods.WM_KEYDOWN || wParam == (IntPtr)NativeMethods.WM_SYSKEYDOWN))
        {
            var info = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
            if (info.vkCode == NativeMethods.VK_ESCAPE)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Send, HandleGlobalEscapeWhileMenuOpen);
            }
        }

        return NativeMethods.CallNextHookEx(_menuKeyboardHook, nCode, wParam, lParam);
    }

    private void HandleGlobalEscapeWhileMenuOpen()
    {
        if (WidgetContextMenu.IsOpen)
        {
            DismissContextMenu();
        }
        else
        {
            StopOutsideClickWatcher();
        }
    }

    private List<PixelRect> GetOpenContextMenuRects()
    {
        var rects = new List<PixelRect>(3);
        if (PresentationSource.FromVisual(WidgetContextMenu) is HwndSource mainSrc
            && mainSrc.Handle != IntPtr.Zero
            && NativeMethods.GetWindowRect(mainSrc.Handle, out var mainRect))
        {
            rects.Add(PixelRect.FromNative(mainRect));
        }

        foreach (var obj in WidgetContextMenu.Items)
        {
            if (obj is MenuItem { IsSubmenuOpen: true } mi
                && mi.Template?.FindName("PART_Popup", mi) is Popup { IsOpen: true, Child: Visual child }
                && PresentationSource.FromVisual(child) is HwndSource subSrc
                && subSrc.Handle != IntPtr.Zero
                && NativeMethods.GetWindowRect(subSrc.Handle, out var subRect))
            {
                rects.Add(PixelRect.FromNative(subRect));
            }
        }

        return rects;
    }

    private void HandleGlobalMouseDownWhileMenuOpen(int screenX, int screenY, bool bypassDebounce = false)
    {
        if (!WidgetContextMenu.IsOpen)
        {
            StopOutsideClickWatcher();
            return;
        }

        if (!bypassDebounce && (DateTime.UtcNow - _contextMenuOpenedUtc).TotalMilliseconds < 50.0)
        {
            return;
        }

        var rects = GetOpenContextMenuRects();
        if (rects.Count > 0 && !IsPointInsideAnyRect(screenX, screenY, rects))
        {
            DismissContextMenu();
        }
    }

    private void CtxTaskbarLyrics_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s =>
        {
            bool enable = !(s.EnableSyncedLyrics && s.ShowLyricsOnTaskbar);
            s.ShowLyricsOnTaskbar = enable;
            if (enable) s.EnableSyncedLyrics = true;
        });
    }

    private void CtxStartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.StartWithWindows = !s.StartWithWindows);
    }

    private void CtxDisplayStyle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<TaskbarWidgetStyle>(tag, out var style)) return;
        UpdateThisDisplaySetting(s => s.WidgetStyle = style, p => p.WidgetStyle = style);
    }

    private void CtxDisplayLayout_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !Enum.TryParse<WidgetLayoutStyle>(tag, out var layout)) return;
        UpdateThisDisplaySetting(s => s.WidgetLayout = layout, p => p.WidgetLayout = layout);
    }

    private void CtxResetMonitorProfile_Click(object sender, RoutedEventArgs e)
    {
        string? dev = _boundMonitorDevice ?? _lastOwnPlacement.DeviceName;
        if (string.IsNullOrWhiteSpace(dev)) return;
        _settingsService.Update(s => s.RemoveMonitorProfile(dev));
    }

    private void UpdateThisDisplaySetting(Action<AppSettings> globalMutator, Action<MonitorWidgetProfile> profileMutator)
    {
        string? dev = _boundMonitorDevice ?? _lastOwnPlacement.DeviceName;
        if (_settingsService.Current.TargetMonitorDevice == AppSettings.AllMonitorsToken && !string.IsNullOrWhiteSpace(dev))
        {
            _settingsService.Update(s =>
            {
                var profile = s.TryGetMonitorProfile(dev, out var existing) && existing is not null
                    ? existing.Clone()
                    : MonitorWidgetProfile.FromGlobal(s);
                profileMutator(profile);
                s.SetMonitorProfile(dev, profile);
            });
            return;
        }

        _settingsService.Update(globalMutator);
    }

    private async void CtxPlayPause_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void CtxPrev_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void CtxNext_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();
    private async void CtxSwitchSource_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(1);

    internal Task<bool> CopyCurrentTrackForTestAsync(Func<string, bool>? writer = null)
    {
        string text = ClipboardService.FormatTrackText(_currentMedia);
        if (string.IsNullOrEmpty(text)) return Task.FromResult(false);
        DismissContextMenu();
        return CopyTrackTextAsync(text, writer);
    }

    private async Task<bool> CopyTrackTextAsync(string text, Func<string, bool>? writer = null)
    {
        try
        {
            return await Task.Run(() => writer is not null ? writer(text) : ClipboardService.TrySetText(text));
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Clipboard copy failed: {ex.Message}");
            return false;
        }
    }

    private void CtxCopyTrack_Click(object sender, RoutedEventArgs e)
    {
        if (_isClosed) return;
        string text = ClipboardService.FormatTrackText(_currentMedia);
        if (string.IsNullOrEmpty(text)) return;

        // Release low-level menu hooks immediately before touching the system clipboard.
        DismissContextMenu();
        _ = CopyTrackTextAsync(text);
    }

    private void CtxSleepPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            _sleepTimerService.Start(TimeSpan.FromMinutes(minutes));
        }
    }

    private void CtxSleepCancel_Click(object sender, RoutedEventArgs e) => _sleepTimerService.Cancel();

    private void CtxOpenApp_Click(object sender, RoutedEventArgs e) => _mediaService.FocusActiveApp();
    private void CtxDetach_Click(object sender, RoutedEventArgs e) => _toggleFloatingMode();
    private void CtxSettings_Click(object sender, RoutedEventArgs e) => _openSettings();
    private void CtxExit_Click(object sender, RoutedEventArgs e) => _exitApp();
}

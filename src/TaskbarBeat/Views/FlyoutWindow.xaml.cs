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

public partial class FlyoutWindow : Window
{
    private static readonly SolidColorBrush AcrylicDarkTintBrush = CreateFrozenBrush(Color.FromArgb(0xB8, 0x18, 0x18, 0x1C));
    private static readonly SolidColorBrush AcrylicLightTintBrush = CreateFrozenBrush(Color.FromArgb(0xCC, 0xF8, 0xF8, 0xFB));

    private readonly ControlTemplate _pillButtonTemplate = CreatePillButtonTemplate();
    private readonly MediaService _mediaService;
    private readonly SettingsService _settingsService;
    private readonly AudioVisualizerService _visualizerService;
    private readonly AudioVolumeService _volumeService;
    private readonly SleepTimerService _sleepTimerService;
    private readonly PlaybackHistoryService? _historyService;
    private readonly Action _openSettings;
    private readonly Action _toggleFloatingMode;
    private readonly Action? _exitApp;

    private readonly DispatcherTimer _timelineTimer;
    private readonly DispatcherTimer _autoDismissTimer;
    private readonly DispatcherTimer _copyFeedbackTimer;
    private readonly Rectangle[] _visualizerBars;
    private readonly double[] _lastBarHeights = new double[SpectrumAnalyzer.DefaultBandCount];

    private MediaSessionInfo _currentMedia = MediaSessionInfo.Empty;
    private IReadOnlyList<LyricLine> _syncedLyrics = Array.Empty<LyricLine>();
    private WidgetPalette? _palette;
    private LinearGradientBrush? _cachedVisualizerBrush;
    private Color _cachedVisualizerAccent;
    private string _lastAppliedPaletteKey = string.Empty;
    private string _lastBackdropKey = string.Empty;
    private string _lastSourcePillsKey = string.Empty;
    private string _lastCoverKey = string.Empty;
    private string _lastElapsedText = string.Empty;
    private string _lastDurationText = string.Empty;
    private string _lastLyricCurr = string.Empty;
    private bool _backdropDirty = true;
    private double _lastVisCanvasWidth = -1;
    private VisualizerStyle _lastVisMode = VisualizerStyle.Bars;
    private Rect _lastAnchorDipRect;
    private Rect _lastWorkAreaDipRect;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _isFloatingMode;
    private bool _isCompactFloating;
    private bool _isHovered;
    private bool _showLyricsPanel;
    private bool _showHistoryPanel;
    private bool _controlAppVolume;
    private bool _isDraggingSlider;
    private double _pendingSeekRatio;
    private bool _updatingVolumeProgrammatically;
    private bool _isClosed;
    private Storyboard? _flyoutEqStoryboard;
    internal int PaletteApplyCountForTest { get; private set; }

    private static SolidColorBrush CreateFrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public FlyoutWindow(
        MediaService mediaService,
        SettingsService settingsService,
        AudioVisualizerService visualizerService,
        AudioVolumeService volumeService,
        SleepTimerService sleepTimerService,
        Action openSettings,
        Action toggleFloatingMode,
        PlaybackHistoryService? historyService = null,
        Action? exitApp = null)
    {
        InitializeComponent();

        _mediaService = mediaService;
        _settingsService = settingsService;
        _visualizerService = visualizerService;
        _volumeService = volumeService;
        _sleepTimerService = sleepTimerService;
        _historyService = historyService;
        _openSettings = openSettings;
        _toggleFloatingMode = toggleFloatingMode;
        _exitApp = exitApp;
        _showLyricsPanel = _settingsService.Current.ShowLyricsPanel;
        _isCompactFloating = _settingsService.Current.IsCompactFloating;
        BuildFlyoutEqAnimation();

        _visualizerBars = new Rectangle[SpectrumAnalyzer.DefaultBandCount];
        for (int i = 0; i < _visualizerBars.Length; i++)
        {
            var r = new Rectangle { RadiusX = 1.5, RadiusY = 1.5 };
            _visualizerBars[i] = r;
            FlyoutVisualizerCanvas.Children.Add(r);
        }

        int volumeTickCounter = 0;
        _timelineTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _timelineTimer.Tick += (_, _) =>
        {
            UpdateTimeline();
            // Throttle COM/Process audio session polling to every ~1.25s
            if (++volumeTickCounter >= 5)
            {
                volumeTickCounter = 0;
                RefreshVolumeFromSystem();
            }
        };

        _autoDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _autoDismissTimer.Tick += (_, _) =>
        {
            if (!_isHovered && !_isFloatingMode)
            {
                _autoDismissTimer.Stop();
                HideFlyout();
            }
        };

        _copyFeedbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
        _copyFeedbackTimer.Tick += (_, _) =>
        {
            _copyFeedbackTimer.Stop();
            CopyTrackGlyph.Text = "\uE8C8";
            if (_palette is not null) CopyTrackBtn.Foreground = _palette.PrimaryTextBrush;
        };

        _sleepTimerService.RemainingChanged += OnSleepTimerChanged;
        if (_historyService is not null)
        {
            _historyService.HistoryChanged += OnHistoryChanged;
        }

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.AddExtendedStyle(hwnd, NativeMethods.WS_EX_TOOLWINDOW);
            if (_palette is not null)
            {
                ApplyBackdrop(_palette);
            }
        };

        Deactivated += (_, _) =>
        {
            CloseChildMenus();
            if (_isFloatingMode) return;
            _lastDeactivatedUtc = DateTime.UtcNow;
            HideFlyout();
        };

        SizeChanged += (_, _) =>
        {
            if (IsVisible && !_isFloatingMode && _lastWorkAreaDipRect.Width > 0)
            {
                PositionDockedAboveWidget(_lastAnchorDipRect, _lastWorkAreaDipRect);
            }
        };

        _mediaService.MediaChanged += (_, info) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                _currentMedia = info;
                UpdateMediaUi();
            });
        };

        _settingsService.SettingsChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                UpdateMediaUi();
                UpdateFloatingChrome();
            });
        };

        Closed += (_, _) =>
        {
            _isClosed = true;
            CloseChildMenus();
            _sleepTimerService.RemainingChanged -= OnSleepTimerChanged;
            if (_historyService is not null)
            {
                _historyService.HistoryChanged -= OnHistoryChanged;
            }
            _flyoutEqStoryboard?.Stop();
            _timelineTimer.Stop();
            _visualizerService.UnregisterConsumer(RenderVisualizerFrame);
            _autoDismissTimer.Stop();
            _copyFeedbackTimer.Stop();
        };
    }

    public void SetLyrics(IReadOnlyList<LyricLine> lines)
    {
        _syncedLyrics = lines ?? Array.Empty<LyricLine>();
        _lastLyricCurr = string.Empty;
        UpdateLyricsView();
    }

    internal Border SourceBadgeElement => SourceBadge;
    internal Border SourceSegmentElement => SourceSegmentBorder;
    internal Border CardBorderElement => CardBorder;
    internal Button LyricsToggleButtonElement => LyricsToggleBtn;
    internal Border LyricsPanelElement => LyricsPanel;
    internal Border HistoryPanelElement => HistoryPanel;
    internal ContextMenu? SleepTimerMenuElement => SleepTimerBtn.ContextMenu;
    internal ContextMenu FlyoutContextMenuElement => FlyoutContextMenu;
    internal MenuItem FlyCtxStartWithWindowsElement => FlyCtxStartWithWindows;
    internal Border FlyoutEqBadgeElement => FlyoutEqBadge;
    internal Canvas FlyoutVisualizerCanvasElement => FlyoutVisualizerCanvas;
    internal Rectangle[] FlyoutVisualizerBarsForTest => _visualizerBars;
    internal bool IsCompactFloatingForTest => _isCompactFloating;
    internal string CopyTrackGlyphTextForTest => CopyTrackGlyph.Text;

    internal Task<bool> CopyCurrentTrackForTestAsync(Func<string, bool>? writer = null)
    {
        string text = ClipboardService.FormatTrackText(_currentMedia);
        return string.IsNullOrEmpty(text) ? Task.FromResult(false) : CopyTrackTextWithFeedbackAsync(text, writer);
    }

    internal void OpenFlyoutContextMenuForTest() => FlyoutContextMenu_Opened(FlyoutContextMenu, new RoutedEventArgs());

    internal void ToggleLyricsForTest() => LyricsToggle_Click(LyricsToggleBtn, new RoutedEventArgs());
    internal void ToggleHistoryForTest() => HistoryToggle_Click(HistoryBtn, new RoutedEventArgs());
    internal void ToggleCompactFloatingForTest() => CompactToggle_Click(CompactToggleBtn, new RoutedEventArgs());
    internal void ToggleStartWithWindowsFromContextMenuForTest() => FlyCtxStartWithWindows_Click(FlyCtxStartWithWindows, new RoutedEventArgs());

    internal static string ComputeSeekPreviewText(MediaSessionInfo info, double ratio)
    {
        if (!info.HasValidTimeline) return string.Empty;
        TimeSpan target = TimelineCalculator.ComputeSeekTarget(info.StartTime, info.EndTime, Math.Clamp(ratio, 0.0, 1.0));
        return TimelineCalculator.FormatDuration(target - info.StartTime);
    }

    private void OnHistoryChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (_showHistoryPanel) RebuildHistoryPanel();
        });
    }

    private void BuildFlyoutEqAnimation()
    {
        _flyoutEqStoryboard = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        AddEqAnim(FlyoutEqBar1, 3, 9, 430, 0);
        AddEqAnim(FlyoutEqBar2, 9, 3, 510, 110);
        AddEqAnim(FlyoutEqBar3, 4, 8, 460, 210);
    }

    private void AddEqAnim(FrameworkElement bar, double from, double to, int ms, int beginMs)
    {
        var anim = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
        {
            AutoReverse = true,
            BeginTime = TimeSpan.FromMilliseconds(beginMs),
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
        };
        Storyboard.SetTarget(anim, bar);
        Storyboard.SetTargetProperty(anim, new PropertyPath(HeightProperty));
        _flyoutEqStoryboard!.Children.Add(anim);
    }

    internal void ApplyMediaForTest(MediaSessionInfo info)
    {
        _currentMedia = info;
        UpdateMediaUi();
    }

    internal static string ShortenSourceLabel(string name, int sourceCount)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed)) return "Media";

        string mapped = trimmed switch
        {
            var s when s.Equals("Microsoft Edge", StringComparison.OrdinalIgnoreCase) => "Edge",
            var s when s.Equals("Apple Music", StringComparison.OrdinalIgnoreCase) => "Apple",
            var s when s.Equals("Windows Media Player", StringComparison.OrdinalIgnoreCase) => "Media",
            var s when s.Equals("Media Player", StringComparison.OrdinalIgnoreCase) => "Media",
            var s when s.Equals("Google Chrome", StringComparison.OrdinalIgnoreCase) => "Chrome",
            _ => trimmed
        };

        int maxLen = sourceCount >= 3 ? 8 : 11;
        return mapped.Length > maxLen ? mapped[..(maxLen - 1)] + "…" : mapped;
    }

    public void SyncFloatingState(
        AppSettings settings,
        Rect widgetAnchorDipRect,
        Rect monitorWorkAreaDipRect,
        WidgetPalette palette)
    {
        bool wasFloating = _isFloatingMode;
        _isFloatingMode = settings.IsFloatingMode;

        ApplyPalette(palette);
        UpdateFloatingChrome();

        if (_isFloatingMode)
        {
            _autoDismissTimer.Stop();
            _currentMedia = _mediaService.CurrentMedia;
            UpdateMediaUi();
            RefreshVolumeFromSystem();
            Opacity = settings.FloatingOpacity;

            if (!IsVisible || !wasFloating)
            {
                if (!_isCompactFloating)
                {
                    Width = (monitorWorkAreaDipRect.Width > 0 && (monitorWorkAreaDipRect.Width <= 1366 || monitorWorkAreaDipRect.Height <= 768))
                        ? 324
                        : 348;
                }
                var pos = ResolveFloatingPosition(settings, widgetAnchorDipRect, monitorWorkAreaDipRect);
                Left = pos.X;
                Top = pos.Y;
                Show();
                ApplyBackdrop(palette);
                _timelineTimer.Start();
                SyncVisualizerTimer();
            }
        }
        else if (wasFloating)
        {
            Opacity = 1.0;
            HideFlyout();
        }
    }

    public void ShowTemporarilyForMediaKey(Rect widgetAnchorDipRect, Rect monitorWorkAreaDipRect, WidgetPalette palette, int dismissSeconds)
    {
        if (_isFloatingMode)
        {
            _currentMedia = _mediaService.CurrentMedia;
            UpdateMediaUi();
            return;
        }

        _currentMedia = _mediaService.CurrentMedia;
        _lastAnchorDipRect = widgetAnchorDipRect;
        _lastWorkAreaDipRect = monitorWorkAreaDipRect;
        ApplyPalette(palette);
        UpdateFloatingChrome();
        UpdateMediaUi();
        RefreshVolumeFromSystem();
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        if (!IsVisible)
        {
            ShowActivated = false;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1.0;
            PrepareCardEntrance();
            Show();
            ShowActivated = true;
            ApplyBackdrop(palette);
            PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);
            AnimateEntrance();
        }

        _timelineTimer.Start();
        SyncVisualizerTimer();

        _autoDismissTimer.Stop();
        _autoDismissTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(dismissSeconds, 2, 15));
        _autoDismissTimer.Start();
    }

    public void ToggleAt(Rect widgetAnchorDipRect, Rect monitorWorkAreaDipRect, WidgetPalette palette)
    {
        if (_isFloatingMode)
        {
            if (IsVisible) Activate();
            return;
        }

        if (IsVisible)
        {
            bool differentMonitorOrSlot = Math.Abs(_lastAnchorDipRect.Left - widgetAnchorDipRect.Left) > 80
                                          || Math.Abs(_lastAnchorDipRect.Top - widgetAnchorDipRect.Top) > 80;
            if (differentMonitorOrSlot)
            {
                _lastAnchorDipRect = widgetAnchorDipRect;
                _lastWorkAreaDipRect = monitorWorkAreaDipRect;
                ApplyPalette(palette);
                PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);
                Activate();
                return;
            }

            HideFlyout();
            return;
        }

        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250)
        {
            return;
        }

        _autoDismissTimer.Stop();
        _currentMedia = _mediaService.CurrentMedia;
        _lastAnchorDipRect = widgetAnchorDipRect;
        _lastWorkAreaDipRect = monitorWorkAreaDipRect;
        ApplyPalette(palette);
        UpdateFloatingChrome();
        UpdateMediaUi();
        RefreshVolumeFromSystem();
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        // Keep Window.Opacity = 1.0 on non-layered DWM Acrylic windows; animate inner CardBorder instead
        BeginAnimation(OpacityProperty, null);
        Opacity = 1.0;
        PrepareCardEntrance();
        Show();
        ApplyBackdrop(palette);
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);
            NativeMethods.SetForegroundWindow(hwnd);
        }

        Activate();
        _timelineTimer.Start();
        SyncVisualizerTimer();

        AnimateEntrance();
    }

    private void PrepareCardEntrance()
    {
        CardBorder.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        CardBorder.Opacity = 0.0;
        CardSlideTransform.Y = 6.0;
    }

    private void AnimateEntrance()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CardBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
    }

    private void CloseChildMenus()
    {
        FlyCtxSleepTimer.IsSubmenuOpen = false;
        if (FlyoutContextMenu.IsOpen) FlyoutContextMenu.IsOpen = false;
        if (SleepTimerBtn.ContextMenu is { IsOpen: true } sleepMenu) sleepMenu.IsOpen = false;
        if (AudioOutputBtn.ContextMenu is { IsOpen: true } audioMenu) audioMenu.IsOpen = false;
    }

    public void HideFlyout()
    {
        CloseChildMenus();
        if (_isFloatingMode) return;
        _timelineTimer.Stop();
        _visualizerService.UnregisterConsumer(RenderVisualizerFrame);
        _autoDismissTimer.Stop();
        SeekPreviewBadge.Visibility = Visibility.Collapsed;
        CardBorder.BeginAnimation(OpacityProperty, null);
        CardSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        CardBorder.Opacity = 1.0;
        CardSlideTransform.Y = 0.0;
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ApplyPalette(WidgetPalette palette)
    {
        _palette = palette;
        string paletteKey = $"{(palette.IsDark ? 'D' : 'L')}|{palette.AccentColor}|{(_controlAppVolume ? 'A' : 'S')}";

        if (!string.Equals(paletteKey, _lastAppliedPaletteKey, StringComparison.Ordinal))
        {
            _lastAppliedPaletteKey = paletteKey;
            PaletteApplyCountForTest++;

            DragHandle.Background = palette.SecondaryTextBrush;

            var radial = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.15, 0.1),
                Center = new Point(0.15, 0.1),
                RadiusX = 0.85,
                RadiusY = 0.85
            };
            Color ac = palette.AccentColor;
            radial.GradientStops.Add(new GradientStop(Color.FromArgb(palette.IsDark ? (byte)0x38 : (byte)0x24, ac.R, ac.G, ac.B), 0));
            radial.GradientStops.Add(new GradientStop(Color.FromArgb(0, ac.R, ac.G, ac.B), 1));
            radial.Freeze();
            AmbientTint.Background = radial;

            SourceBadge.Background = palette.BadgeBackgroundBrush;
            SourceSegmentBorder.Background = palette.BadgeBackgroundBrush;
            SourceSegmentBorder.BorderBrush = palette.BorderBrush;
            SourceDot.Fill = palette.AccentBrush;
            SourceText.Foreground = palette.PrimaryTextBrush;
            SwitchCountText.Foreground = palette.SecondaryTextBrush;

            FlyoutTitleText.Foreground = palette.PrimaryTextBrush;
            FlyoutArtistText.Foreground = palette.SecondaryTextBrush;
            FlyoutAlbumText.Foreground = palette.SecondaryTextBrush;

            CoverBorder.Background = palette.ArtFallbackBrush;
            CoverFallbackIcon.Foreground = palette.SecondaryTextBrush;

            SeekSlider.Background = palette.ProgressTrackBrush;
            SeekSlider.Tag = palette.AccentBrush;
            VolumeSlider.Background = palette.ProgressTrackBrush;
            VolumeSlider.Tag = palette.AccentBrush;
            ElapsedText.Foreground = palette.SecondaryTextBrush;
            DurationText.Foreground = palette.SecondaryTextBrush;
            VolumePercentText.Foreground = palette.SecondaryTextBrush;

            PlayPauseBtn.Background = palette.AccentBrush;

            ApplyIconBtnTheme(SwitchPrevBtn, palette);
            ApplyIconBtnTheme(SwitchNextBtn, palette);
            ApplyIconBtnTheme(SleepTimerBtn, palette);
            ApplyIconBtnTheme(CopyTrackBtn, palette);
            ApplyIconBtnTheme(HistoryBtn, palette);
            if (_showHistoryPanel) HistoryBtn.Foreground = palette.AccentBrush;
            ApplyIconBtnTheme(LyricsToggleBtn, palette);
            if (_showLyricsPanel) LyricsToggleBtn.Foreground = palette.AccentBrush;
            ApplyIconBtnTheme(CompactToggleBtn, palette);
            ApplyIconBtnTheme(FloatToggleBtn, palette);
            ApplyIconBtnTheme(SettingsBtn, palette);
            ApplyIconBtnTheme(SkipBackBtn, palette);
            ApplyIconBtnTheme(SkipFwdBtn, palette);
            ApplyIconBtnTheme(PrevBtn, palette);
            ApplyIconBtnTheme(NextBtn, palette);
            ApplyIconBtnTheme(MuteBtn, palette);
            ApplyIconBtnTheme(AudioOutputBtn, palette);
            ApplyIconBtnTheme(HistoryClearBtn, palette);
            ApplyIconBtnTheme(CompactPrevBtn, palette);
            ApplyIconBtnTheme(CompactNextBtn, palette);
            ApplyIconBtnTheme(CompactExpandBtn, palette);
            ApplyIconBtnTheme(CompactUnpinBtn, palette);
            CompactPlayPauseBtn.Background = palette.AccentBrush;
            CompactCoverBorder.Background = palette.ArtFallbackBrush;
            CompactCoverFallback.Foreground = palette.SecondaryTextBrush;
            CompactTitleText.Foreground = palette.PrimaryTextBrush;
            CompactArtistText.Foreground = palette.SecondaryTextBrush;
            FlyoutEqBar1.Fill = palette.AccentBrush;
            FlyoutEqBar2.Fill = palette.AccentBrush;
            FlyoutEqBar3.Fill = palette.AccentBrush;
            SeekPreviewBadge.Background = palette.FlyoutBackgroundBrush;
            SeekPreviewText.Foreground = palette.PrimaryTextBrush;
            HistoryPanel.Background = palette.BadgeBackgroundBrush;
            HistoryHeaderText.Foreground = palette.PrimaryTextBrush;
            HistoryEmptyText.Foreground = palette.SecondaryTextBrush;
            if (_showHistoryPanel) RebuildHistoryPanel();
            UpdateSleepTimerUi();
            RebuildSourcePills();
            LyricsPanel.Background = palette.BadgeBackgroundBrush;
            LyricPrevText.Foreground = palette.SecondaryTextBrush;
            LyricCurrText.Foreground = palette.AccentBrush;
            LyricNextText.Foreground = palette.SecondaryTextBrush;
            VolumeModeBadge.Background = palette.BadgeBackgroundBrush;
            VolumeModeText.Foreground = _controlAppVolume ? palette.AccentBrush : palette.SecondaryTextBrush;
            UpdateShuffleRepeatTheme();
        }

        if (IsVisible)
        {
            ApplyBackdrop(palette);
        }
        else
        {
            _backdropDirty = true;
        }
    }

    private void ApplyBackdrop(WidgetPalette palette)
    {
        string backdropKey = palette.IsDark ? "D" : "L";
        if (!_backdropDirty && string.Equals(backdropKey, _lastBackdropKey, StringComparison.Ordinal))
        {
            return;
        }

        bool hasNative = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Acrylic, palette.IsDark);
        _lastBackdropKey = backdropKey;
        _backdropDirty = false;
        // Stronger tint keeps Acrylic frosted glass crisp & prevents background videos from shifting card color
        CardBorder.Background = hasNative
            ? (palette.IsDark ? AcrylicDarkTintBrush : AcrylicLightTintBrush)
            : palette.FlyoutBackgroundBrush;
    }

    private void PositionDockedAboveWidget(Rect widgetAnchorDipRect, Rect monitorWorkAreaDipRect)
    {
        if (!_isCompactFloating)
        {
            Width = (monitorWorkAreaDipRect.Width > 0 && (monitorWorkAreaDipRect.Width <= 1366 || monitorWorkAreaDipRect.Height <= 768))
                ? 324
                : 348;
        }
        UpdateLayout();
        double desiredHeight = ActualHeight > 0 ? ActualHeight : 280;
        double desiredWidth = ActualWidth > 0 ? ActualWidth : Width;

        double left = widgetAnchorDipRect.Left;
        if (left + desiredWidth > monitorWorkAreaDipRect.Right - 8)
        {
            left = monitorWorkAreaDipRect.Right - desiredWidth - 8;
        }
        if (left < monitorWorkAreaDipRect.Left + 8)
        {
            left = monitorWorkAreaDipRect.Left + 8;
        }

        double top = widgetAnchorDipRect.Top - desiredHeight - 10;
        if (top < monitorWorkAreaDipRect.Top + 8)
        {
            top = monitorWorkAreaDipRect.Top + 8;
        }

        Left = Math.Round(left);
        Top = Math.Round(top);
    }

    private void UpdateFloatingChrome()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        _isCompactFloating = _settingsService.Current.IsCompactFloating;
        bool showCompact = _isFloatingMode && _isCompactFloating;

        FullContentPanel.Visibility = showCompact ? Visibility.Collapsed : Visibility.Visible;
        CompactFloatPanel.Visibility = showCompact ? Visibility.Visible : Visibility.Collapsed;
        Width = showCompact ? 304 : 348;

        CompactToggleBtn.Visibility = _isFloatingMode ? Visibility.Visible : Visibility.Collapsed;
        CompactToggleBtn.ToolTip = tr ? "Mini yüzer görünüme küçült" : "Collapse to compact mini-player";
        CompactExpandBtn.ToolTip = tr ? "Tam görünüme genişlet" : "Expand to full player";
        CompactUnpinBtn.ToolTip = tr ? "Görev çubuğuna geri sabitle" : "Dock back to taskbar";
        DragHandle.Visibility = _isFloatingMode && !showCompact ? Visibility.Visible : Visibility.Collapsed;
        FloatToggleGlyph.Text = _isFloatingMode ? "\uE77A" : "\uE718";
        FloatToggleBtn.ToolTip = _isFloatingMode
            ? (tr ? "Görev çubuğuna geri sabitle" : "Dock back to taskbar")
            : (tr ? "Yüzer pencereye ayır (sürüklenebilir)" : "Detach as floating window");

        if (_isFloatingMode)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = _settingsService.Current.FloatingOpacity;
        }
    }

    private void CompactToggle_Click(object sender, RoutedEventArgs e)
    {
        _isCompactFloating = !_isCompactFloating;
        _settingsService.Update(s => s.IsCompactFloating = _isCompactFloating);
        UpdateFloatingChrome();
    }

    private void DragHandle_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isFloatingMode && e.ClickCount == 2)
        {
            e.Handled = true;
            CompactToggle_Click(sender, e);
        }
    }

    private Point ResolveFloatingPosition(AppSettings settings, Rect widgetAnchor, Rect workArea)
    {
        double h = ActualHeight > 0 ? ActualHeight : 280;

        if (settings.FloatingLeft.HasValue && settings.FloatingTop.HasValue)
        {
            double x = settings.FloatingLeft.Value;
            double y = settings.FloatingTop.Value;

            double vx = SystemParameters.VirtualScreenLeft;
            double vy = SystemParameters.VirtualScreenTop;
            double vr = vx + SystemParameters.VirtualScreenWidth;
            double vb = vy + SystemParameters.VirtualScreenHeight;

            if (x + 60 >= vx && x <= vr - 60 && y + 40 >= vy && y <= vb - 40)
            {
                return new Point(x, y);
            }
        }

        double defaultX = Math.Max(workArea.Left + 16, widgetAnchor.Left);
        double defaultY = Math.Max(workArea.Top + 16, widgetAnchor.Top - h - 12);
        return new Point(defaultX, defaultY);
    }

    private static void ApplyIconBtnTheme(Button button, WidgetPalette palette)
    {
        button.Foreground = palette.PrimaryTextBrush;
        button.Tag = palette.ControlHoverBrush;
    }

    private void UpdateShuffleRepeatTheme()
    {
        if (_palette is null) return;

        bool shuffleOn = _currentMedia.IsShuffleActive == true;
        ShuffleBtn.Foreground = shuffleOn ? _palette.AccentBrush : _palette.SecondaryTextBrush;
        ShuffleBtn.Tag = _palette.ControlHoverBrush;

        bool repeatOn = _currentMedia.RepeatMode != RepeatModeState.None;
        RepeatBtn.Foreground = repeatOn ? _palette.AccentBrush : _palette.SecondaryTextBrush;
        RepeatBtn.Tag = _palette.ControlHoverBrush;
        RepeatGlyph.Text = _currentMedia.RepeatMode == RepeatModeState.One ? "\uE8ED" : "\uE8EE";
    }

    private void UpdateMediaUi()
    {
        var settings = _settingsService.Current;
        bool tr = settings.Language == AppLanguage.Turkish;

        SettingsBtn.ToolTip = tr ? "Ayarlar" : "Settings";
        CopyTrackBtn.ToolTip = tr ? "Şarkı bilgisini kopyala" : "Copy track info";
        HistoryBtn.ToolTip = tr ? "Son çalınanlar" : "Recent history";
        HistoryBtn.Visibility = _historyService is not null && settings.EnablePlaybackHistory ? Visibility.Visible : Visibility.Collapsed;
        HistoryHeaderText.Text = tr ? "Son Çalınanlar" : "Recent History";
        HistoryClearBtn.Content = tr ? "Temizle" : "Clear";
        HistoryEmptyText.Text = tr ? "Henüz kayıtlı parça yok" : "No tracks recorded yet";
        AudioOutputBtn.ToolTip = tr ? "Ses çıkış cihazını değiştir" : "Switch audio output device";
        SleepTimerBtn.ToolTip = _sleepTimerService.IsActive
            ? (tr ? $"Uyku zamanlayıcı: {_sleepTimerService.FormattedRemaining}" : $"Sleep timer: {_sleepTimerService.FormattedRemaining}")
            : (tr ? "Uyku zamanlayıcı" : "Sleep timer");
        LyricsToggleBtn.ToolTip = tr ? "Canlı şarkı sözleri" : "Synced lyrics";
        LyricsToggleBtn.Visibility = settings.EnableSyncedLyrics ? Visibility.Visible : Visibility.Collapsed;
        PrevBtn.ToolTip = tr ? "Önceki" : "Previous";
        NextBtn.ToolTip = tr ? "Sonraki" : "Next";
        SkipBackBtn.ToolTip = tr ? "10 sn geri" : "Back 10s";
        SkipFwdBtn.ToolTip = tr ? "10 sn ileri" : "Forward 10s";
        PlayPauseBtn.ToolTip = _currentMedia.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        ShuffleBtn.ToolTip = tr ? "Karıştır" : "Shuffle";
        RepeatBtn.ToolTip = _currentMedia.RepeatMode switch
        {
            RepeatModeState.All => tr ? "Tekrar: Tümü" : "Repeat: All",
            RepeatModeState.One => tr ? "Tekrar: Tek parça" : "Repeat: One",
            _ => tr ? "Tekrar: Kapalı" : "Repeat: Off"
        };
        FloatToggleBtn.ToolTip = _isFloatingMode
            ? (tr ? "Görev çubuğuna geri sabitle" : "Dock back to taskbar")
            : (tr ? "Yüzer pencereye ayır (sürüklenebilir)" : "Detach as floating window");

        ShuffleBtn.Visibility = settings.ShowShuffleRepeat ? Visibility.Visible : Visibility.Collapsed;
        RepeatBtn.Visibility = settings.ShowShuffleRepeat ? Visibility.Visible : Visibility.Collapsed;
        VolumePanel.Visibility = settings.ShowVolumeSlider ? Visibility.Visible : Visibility.Collapsed;

        if (!_currentMedia.HasSession)
        {
            SourceText.Text = "TaskbarBeat";
            SourceBadge.Visibility = Visibility.Visible;
            SourceBadge.ToolTip = null;
            SourceSwitcher.Visibility = Visibility.Collapsed;
            SourceSegmentBorder.Visibility = Visibility.Collapsed;
            CoverBorder.ToolTip = null;
            CopyTrackBtn.IsEnabled = false;
            FlyoutTitleText.Text = tr ? "Çalan medya yok" : "No media playing";
            FlyoutArtistText.Text = tr ? "Spotify, tarayıcı veya VLC başlatın" : "Start Spotify, browser, or VLC";
            FlyoutAlbumText.Visibility = Visibility.Collapsed;
            CoverImage.Source = null;
            CoverFallbackIcon.Visibility = Visibility.Visible;
            CompactCoverImage.Source = null;
            CompactCoverFallback.Visibility = Visibility.Visible;
            CompactTitleText.Text = tr ? "Çalan medya yok" : "No media playing";
            CompactArtistText.Text = string.Empty;
            FlyoutEqBadge.Visibility = Visibility.Collapsed;
            _flyoutEqStoryboard?.Stop(this);
            TimelinePanel.Visibility = Visibility.Collapsed;
            PrevBtn.IsEnabled = false;
            PlayPauseBtn.IsEnabled = false;
            NextBtn.IsEnabled = false;
            CompactPrevBtn.IsEnabled = false;
            CompactPlayPauseBtn.IsEnabled = false;
            CompactNextBtn.IsEnabled = false;
            ShuffleBtn.IsEnabled = false;
            RepeatBtn.IsEnabled = false;
            PlayPauseGlyph.Text = "\uE768";
            CompactPlayPauseGlyph.Text = "\uE768";
            SyncVisualizerTimer();
            UpdateLyricsView();
            return;
        }

        SourceText.Text = _currentMedia.SourceDisplayName;
        SourceBadge.ToolTip = tr
            ? $"{_currentMedia.SourceDisplayName} uygulamasını öne getir"
            : $"Focus {_currentMedia.SourceDisplayName}";
        CoverBorder.ToolTip = SourceBadge.ToolTip;
        CopyTrackBtn.IsEnabled = _currentMedia.HasTitle;

        if (_currentMedia.SessionCount is 2 or 3)
        {
            SourceBadge.Visibility = Visibility.Collapsed;
            SourceSwitcher.Visibility = Visibility.Collapsed;
            SourceSegmentBorder.Visibility = Visibility.Visible;
            RebuildSourcePills();
        }
        else if (_currentMedia.SessionCount >= 4)
        {
            SourceBadge.Visibility = Visibility.Visible;
            SourceSegmentBorder.Visibility = Visibility.Collapsed;
            SourceSwitcher.Visibility = Visibility.Visible;
            SwitchCountText.Text = $"{_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount}";
        }
        else
        {
            SourceBadge.Visibility = Visibility.Visible;
            SourceSegmentBorder.Visibility = Visibility.Collapsed;
            SourceSwitcher.Visibility = Visibility.Collapsed;
        }

        FlyoutTitleText.Text = _currentMedia.HasTitle ? _currentMedia.Title : _currentMedia.SourceDisplayName;
        FlyoutTitleText.ToolTip = FlyoutTitleText.Text;
        FlyoutArtistText.Text = _currentMedia.Artist;
        FlyoutArtistText.Visibility = string.IsNullOrWhiteSpace(_currentMedia.Artist) ? Visibility.Collapsed : Visibility.Visible;
        FlyoutAlbumText.Text = _currentMedia.AlbumTitle;
        FlyoutAlbumText.Visibility = string.IsNullOrWhiteSpace(_currentMedia.AlbumTitle) ? Visibility.Collapsed : Visibility.Visible;

        string coverKey = $"{_currentMedia.SourceAppId}|{_currentMedia.Title}|{_currentMedia.Artist}";
        bool coverChanged = !string.Equals(coverKey, _lastCoverKey, StringComparison.Ordinal);
        CoverImage.Source = _currentMedia.Thumbnail;
        CoverFallbackIcon.Visibility = _currentMedia.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
        CompactCoverImage.Source = _currentMedia.Thumbnail;
        CompactCoverFallback.Visibility = _currentMedia.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
        CompactTitleText.Text = FlyoutTitleText.Text;
        CompactArtistText.Text = _currentMedia.Artist;
        if (coverChanged && _currentMedia.Thumbnail is not null)
        {
            _lastCoverKey = coverKey;
            var fade = new DoubleAnimation(0.28, 1.0, TimeSpan.FromMilliseconds(180));
            CoverImage.BeginAnimation(OpacityProperty, fade);
            if (_settingsService.Current.EnableTrackChangeAnimation)
            {
                FlyoutTitleText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.38, 1.0, TimeSpan.FromMilliseconds(160)));
            }
        }

        PlayPauseGlyph.Text = _currentMedia.IsPlaying ? "\uE769" : "\uE768";
        PlayPauseGlyph.Margin = _currentMedia.IsPlaying ? new Thickness(0) : new Thickness(2, 0, 0, 0);
        CompactPlayPauseGlyph.Text = PlayPauseGlyph.Text;

        PrevBtn.IsEnabled = _currentMedia.CanSkipPrevious;
        PlayPauseBtn.IsEnabled = _currentMedia.CanPlayPause;
        NextBtn.IsEnabled = _currentMedia.CanSkipNext;
        CompactPrevBtn.IsEnabled = _currentMedia.CanSkipPrevious;
        CompactPlayPauseBtn.IsEnabled = _currentMedia.CanPlayPause;
        CompactNextBtn.IsEnabled = _currentMedia.CanSkipNext;
        ShuffleBtn.IsEnabled = _currentMedia.CanShuffle;
        RepeatBtn.IsEnabled = _currentMedia.CanRepeat;
        bool showFlyoutEq = _currentMedia.IsPlaying && !_settingsService.Current.EnableVisualizer;
        if (showFlyoutEq)
        {
            FlyoutEqBadge.Visibility = Visibility.Visible;
            _flyoutEqStoryboard?.Begin(this, isControllable: true);
        }
        else
        {
            FlyoutEqBadge.Visibility = Visibility.Collapsed;
            _flyoutEqStoryboard?.Stop(this);
        }
        UpdateShuffleRepeatTheme();

        if (_showHistoryPanel) RebuildHistoryPanel();
        UpdateTimeline();
        UpdateLyricsView();
        SyncVisualizerTimer();
    }

    private void SyncVisualizerTimer()
    {
        bool shouldRun = IsVisible
                         && _settingsService.Current.EnableVisualizer
                         && _currentMedia.HasSession
                         && _currentMedia.IsPlaying;

        FlyoutVisualizerCanvas.Visibility = shouldRun ? Visibility.Visible : Visibility.Collapsed;
        FlyoutVisualizerCanvas.Opacity = _settingsService.Current.VisualizerMode == VisualizerStyle.SubtleGlow ? 0.45 : 0.88;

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
        double w = FlyoutVisualizerCanvas.ActualWidth;
        double h = FlyoutVisualizerCanvas.ActualHeight;
        if (w <= 20 || h <= 4 || _palette is null) return;

        int count = _visualizerBars.Length;
        if (levels.Length < count) return;
        var mode = _settingsService.Current.VisualizerMode;
        double gap = 4;
        double barW = Math.Max(3, (w - gap * (count - 1)) / count);

        bool layoutChanged = Math.Abs(w - _lastVisCanvasWidth) > 0.5 || mode != _lastVisMode;
        if (layoutChanged)
        {
            _lastVisCanvasWidth = w;
            _lastVisMode = mode;
        }

        var visBrush = GetVisualizerBrush(_palette.AccentColor);
        for (int i = 0; i < count; i++)
        {
            double barH = SpectrumAnalyzer.ComputeBarHeight(levels[i], h, minBarHeight: 2.0, verticalPadding: 2.0);
            var bar = _visualizerBars[i];

            if (layoutChanged)
            {
                bar.Width = barW;
                bar.Opacity = 0.85;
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
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0xF0, accent.R, accent.G, accent.B), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x45, accent.R, accent.G, accent.B), 1.0));
        brush.Freeze();
        _cachedVisualizerAccent = accent;
        _cachedVisualizerBrush = brush;
        return brush;
    }

    private void RebuildSourcePills()
    {
        if (_palette is null || _currentMedia.SessionCount is not (2 or 3))
        {
            return;
        }

        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        int count = _currentMedia.AvailableSources.Count;
        string pillsKey = $"{string.Join('|', _currentMedia.AvailableSources)}#{_currentMedia.ActiveSessionIndex}#{(tr ? 'T' : 'E')}#{_lastAppliedPaletteKey}";
        if (string.Equals(pillsKey, _lastSourcePillsKey, StringComparison.Ordinal))
        {
            return;
        }
        _lastSourcePillsKey = pillsKey;
        SourcePillsPanel.Children.Clear();

        for (int i = 0; i < count; i++)
        {
            int idx = i;
            bool isActive = i == _currentMedia.ActiveSessionIndex;
            string fullName = _currentMedia.AvailableSources[i];
            string label = ShortenSourceLabel(fullName, count);

            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            if (isActive)
            {
                content.Children.Add(new Ellipse
                {
                    Width = 5,
                    Height = 5,
                    Fill = _palette.AccentBrush,
                    Margin = new Thickness(0, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }

            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10.5,
                FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
                Foreground = isActive ? _palette.PrimaryTextBrush : _palette.SecondaryTextBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var pill = new Button
            {
                Content = content,
                Cursor = Cursors.Hand,
                Focusable = false,
                Padding = new Thickness(7, 2.5, 7, 2.5),
                Margin = new Thickness(0),
                Background = isActive ? _palette.ControlHoverBrush : Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ToolTip = isActive
                    ? (tr ? $"{fullName} uygulamasını öne getir" : $"Focus {fullName}")
                    : (tr ? $"{fullName} kaynağına geç" : $"Switch to {fullName}")
            };
            pill.Template = _pillButtonTemplate;
            if (isActive)
            {
                pill.Click += (_, _) => OpenApp_Click(pill, new RoutedEventArgs());
            }
            else
            {
                pill.Click += async (_, _) => await _mediaService.SelectSessionByIndexAsync(idx);
            }
            SourcePillsPanel.Children.Add(pill);
        }
    }

    private static ControlTemplate CreatePillButtonTemplate()
    {
        var borderFactory = new FrameworkElementFactory(typeof(Border));
        borderFactory.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Button.Background)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(Button.BorderBrush)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetBinding(Border.BorderThicknessProperty, new System.Windows.Data.Binding(nameof(Button.BorderThickness)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
        borderFactory.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Button.Padding)) { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.TemplatedParent) });

        var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(contentFactory);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = borderFactory };
        template.Seal();
        return template;
    }

    private void OnSleepTimerChanged(object? sender, TimeSpan remaining)
    {
        Dispatcher.BeginInvoke(UpdateSleepTimerUi);
    }

    private void UpdateSleepTimerUi()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        if (_sleepTimerService.IsActive)
        {
            SleepTimerText.Text = _sleepTimerService.FormattedRemaining;
            SleepTimerText.Visibility = Visibility.Visible;
            if (_palette is not null) SleepTimerBtn.Foreground = _palette.AccentBrush;
            SleepTimerBtn.ToolTip = tr
                ? $"Uyku zamanlayıcı: {_sleepTimerService.FormattedRemaining}"
                : $"Sleep timer: {_sleepTimerService.FormattedRemaining}";
        }
        else
        {
            SleepTimerText.Visibility = Visibility.Collapsed;
            SleepTimerText.Text = string.Empty;
            if (_palette is not null) SleepTimerBtn.Foreground = _palette.PrimaryTextBrush;
            SleepTimerBtn.ToolTip = tr ? "Uyku zamanlayıcı" : "Sleep timer";
        }
    }

    private void UpdateLyricsView()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        bool shouldShow = _showLyricsPanel && _settingsService.Current.EnableSyncedLyrics && _currentMedia.HasSession;
        LyricsPanel.Visibility = shouldShow ? Visibility.Visible : Visibility.Collapsed;
        if (!shouldShow) return;

        if (_syncedLyrics.Count == 0)
        {
            LyricPrevText.Text = string.Empty;
            LyricCurrText.Text = tr ? "Senkronize söz bulunamadı" : "No synced lyrics found";
            LyricNextText.Text = string.Empty;
            return;
        }

        var snap = TimelineCalculator.Compute(
            _currentMedia.Position,
            _currentMedia.StartTime,
            _currentMedia.EndTime,
            _currentMedia.LastUpdatedTime,
            _currentMedia.IsPlaying,
            _currentMedia.PlaybackRate,
            DateTimeOffset.UtcNow);

        var lw = LrcParser.GetWindowAt(_syncedLyrics, snap.Elapsed);
        string curr = string.IsNullOrWhiteSpace(lw.CurrentLine) ? "♪ ♪ ♪" : lw.CurrentLine;
        if (!string.Equals(LyricPrevText.Text, lw.PreviousLine, StringComparison.Ordinal))
        {
            LyricPrevText.Text = lw.PreviousLine;
        }
        if (!string.Equals(curr, _lastLyricCurr, StringComparison.Ordinal))
        {
            _lastLyricCurr = curr;
            LyricCurrText.Text = curr;
            LyricCurrText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(180)));
        }
        if (!string.Equals(LyricNextText.Text, lw.NextLine, StringComparison.Ordinal))
        {
            LyricNextText.Text = lw.NextLine;
        }
    }

    private void HistoryToggle_Click(object sender, RoutedEventArgs e)
    {
        _showHistoryPanel = !_showHistoryPanel;
        if (_showHistoryPanel)
        {
            _showLyricsPanel = false;
            LyricsPanel.Visibility = Visibility.Collapsed;
            if (_palette is not null) LyricsToggleBtn.Foreground = _palette.PrimaryTextBrush;
            RebuildHistoryPanel();
        }
        if (_palette is not null)
        {
            HistoryBtn.Foreground = _showHistoryPanel ? _palette.AccentBrush : _palette.PrimaryTextBrush;
        }
        HistoryPanel.Visibility = _showHistoryPanel ? Visibility.Visible : Visibility.Collapsed;
    }

    private void HistoryClearBtn_Click(object sender, RoutedEventArgs e)
    {
        _historyService?.Clear();
        RebuildHistoryPanel();
    }

    private void RebuildHistoryPanel()
    {
        HistoryItemsPanel.Children.Clear();
        var entries = _historyService?.Entries ?? [];
        if (entries.Count == 0)
        {
            HistoryEmptyText.Visibility = Visibility.Visible;
            return;
        }

        HistoryEmptyText.Visibility = Visibility.Collapsed;
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        var itemStyle = TryFindResource("FlyoutIconButton") as Style;

        foreach (var entry in entries.Take(12))
        {
            var copyTarget = entry;
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
            stack.Children.Add(new TextBlock
            {
                Text = entry.Title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _palette?.PrimaryTextBrush ?? Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            string sub = string.IsNullOrWhiteSpace(entry.Artist) ? entry.SourceApp : $"{entry.Artist} • {entry.SourceApp}";
            stack.Children.Add(new TextBlock
            {
                Text = sub,
                FontSize = 10,
                Opacity = 0.72,
                Foreground = _palette?.SecondaryTextBrush ?? Brushes.LightGray,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var rowBtn = new Button
            {
                Content = stack,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 0, 0, 2),
                Tag = _palette?.ControlHoverBrush,
                Style = itemStyle,
                ToolTip = tr ? "Kopyalamak için tıklayın" : "Click to copy track info"
            };
            rowBtn.Click += (_, _) =>
            {
                _ = CopyTrackTextWithFeedbackAsync(PlaybackHistoryService.FormatTrackCopyText(copyTarget));
            };
            HistoryItemsPanel.Children.Add(rowBtn);
        }
    }

    private void AudioOutputBtn_Click(object sender, RoutedEventArgs e)
    {
        if (AudioOutputBtn.ContextMenu is null) return;

        var menu = AudioOutputBtn.ContextMenu;
        menu.Items.Clear();

        var devices = _volumeService.GetActiveOutputDevices();
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        var menuItemStyle = TryFindResource("FluentMenuItem") as Style;

        if (devices.Count == 0)
        {
            menu.Items.Add(new MenuItem
            {
                Header = tr ? "Ses cihazı bulunamadı" : "No output devices found",
                IsEnabled = false,
                Style = menuItemStyle
            });
        }
        else
        {
            foreach (var dev in devices)
            {
                string deviceId = dev.Id;
                var item = new MenuItem
                {
                    Header = dev.ShortName,
                    ToolTip = dev.FriendlyName,
                    IsCheckable = true,
                    IsChecked = dev.IsDefault,
                    Style = menuItemStyle
                };
                item.Click += (_, _) =>
                {
                    _volumeService.SetDefaultOutputDevice(deviceId);
                    _visualizerService.RestartCapture();
                    RefreshVolumeFromSystem();
                };
                menu.Items.Add(item);
            }
        }

        menu.PlacementTarget = AudioOutputBtn;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void SeekSlider_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_currentMedia.CanSeek || !_currentMedia.HasValidTimeline || SeekSlider.ActualWidth <= 0)
        {
            SeekPreviewBadge.Visibility = Visibility.Collapsed;
            return;
        }

        double ratio = ComputeRatioFromMouse(e);
        string text = ComputeSeekPreviewText(_currentMedia, ratio);
        if (string.IsNullOrEmpty(text)) return;

        SeekPreviewText.Text = text;
        double sliderOffset = SeekSlider.TranslatePoint(new Point(0, 0), TimelinePanel).X;
        double badgeW = SeekPreviewBadge.ActualWidth > 0 ? SeekPreviewBadge.ActualWidth : 40;
        double x = sliderOffset + ratio * SeekSlider.ActualWidth - (badgeW / 2.0);
        double maxX = Math.Max(0, TimelinePanel.ActualWidth - badgeW);
        Canvas.SetLeft(SeekPreviewBadge, Math.Clamp(x, 0, maxX));
        SeekPreviewBadge.Visibility = Visibility.Visible;
    }

    private void SeekSlider_MouseLeave(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSlider)
        {
            SeekPreviewBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void LyricsToggle_Click(object sender, RoutedEventArgs e)
    {
        _showLyricsPanel = !_showLyricsPanel;
        if (_showLyricsPanel)
        {
            _showHistoryPanel = false;
            HistoryPanel.Visibility = Visibility.Collapsed;
            if (_palette is not null) HistoryBtn.Foreground = _palette.PrimaryTextBrush;
        }
        if (_palette is not null)
        {
            LyricsToggleBtn.Foreground = _showLyricsPanel ? _palette.AccentBrush : _palette.PrimaryTextBrush;
        }
        _settingsService.Update(s => s.ShowLyricsPanel = _showLyricsPanel);
        UpdateLyricsView();
    }

    private void RefreshVolumeFromSystem()
    {
        if (!_settingsService.Current.ShowVolumeSlider || VolumeSlider.IsMouseCaptureWithin) return;

        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        bool useApp = _settingsService.Current.PreferAppVolume && _currentMedia.HasSession;
        if (_controlAppVolume != useApp && !_currentMedia.HasSession)
        {
            useApp = false;
        }

        int pct = 0;
        bool muted = false;
        bool available = false;

        if (useApp)
        {
            (pct, muted, available) = _volumeService.ReadAppVolume(_currentMedia.SourceAppId);
            if (!available) useApp = false;
        }

        if (!useApp)
        {
            (pct, muted, available) = _volumeService.ReadVolume();
        }

        _controlAppVolume = useApp;
        if (!available)
        {
            VolumePanel.Visibility = Visibility.Collapsed;
            return;
        }

        VolumePanel.Visibility = Visibility.Visible;
        VolumeModeText.Text = _controlAppVolume
            ? _currentMedia.SourceDisplayName
            : (tr ? "Sistem" : "System");
        VolumeModeBadge.ToolTip = tr
            ? "Uygulama sesi ve Sistem sesi arasında geçmek için tıklayın"
            : "Click to toggle between app volume and system volume";
        if (_palette is not null)
        {
            VolumeModeText.Foreground = _controlAppVolume ? _palette.AccentBrush : _palette.SecondaryTextBrush;
        }

        _updatingVolumeProgrammatically = true;
        VolumeSlider.Value = muted ? 0 : pct;
        VolumePercentText.Text = muted ? "0%" : $"{pct}%";
        VolumeGlyph.Text = (muted || pct == 0) ? "\uE74F" : (pct < 40 ? "\uE993" : "\uE767");
        _updatingVolumeProgrammatically = false;
    }

    private void VolumeModeBadge_Click(object sender, MouseButtonEventArgs e)
    {
        _settingsService.Update(s => s.PreferAppVolume = !s.PreferAppVolume);
        RefreshVolumeFromSystem();
    }

    private void UpdateTimeline()
    {
        if (_isDraggingSlider) return;

        var snapshot = TimelineCalculator.Compute(
            _currentMedia.Position,
            _currentMedia.StartTime,
            _currentMedia.EndTime,
            _currentMedia.LastUpdatedTime,
            _currentMedia.IsPlaying,
            _currentMedia.PlaybackRate,
            DateTimeOffset.UtcNow);

        if (!snapshot.HasValidTimeline)
        {
            TimelinePanel.Visibility = Visibility.Collapsed;
            return;
        }

        TimelinePanel.Visibility = Visibility.Visible;
        SeekSlider.IsEnabled = _currentMedia.CanSeek;
        SkipBackBtn.IsEnabled = _currentMedia.CanSeek;
        SkipFwdBtn.IsEnabled = _currentMedia.CanSeek;

        if (!string.Equals(_lastElapsedText, snapshot.ElapsedText, StringComparison.Ordinal))
        {
            _lastElapsedText = snapshot.ElapsedText;
            ElapsedText.Text = snapshot.ElapsedText;
        }
        if (!string.Equals(_lastDurationText, snapshot.DurationText, StringComparison.Ordinal))
        {
            _lastDurationText = snapshot.DurationText;
            DurationText.Text = snapshot.DurationText;
        }

        SeekSlider.Value = snapshot.Progress;
        if (_showLyricsPanel) UpdateLyricsView();
    }

    private void CardBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isFloatingMode) return;
        if (IsInteractiveElement(e.OriginalSource as DependencyObject)) return;

        try
        {
            DragMove();
            double newLeft = Left;
            double newTop = Top;
            _settingsService.Update(s =>
            {
                s.FloatingLeft = Math.Round(newLeft);
                s.FloatingTop = Math.Round(newTop);
            });
        }
        catch
        {
        }
    }

    private static bool IsInteractiveElement(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is ButtonBase or Slider or Thumb) return true;
            if (source is FrameworkElement fe && fe.Name is "SourceBadge" or "SourceSegmentBorder" or "CoverBorder" or "SourcePillsPanel") return true;
            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }

    private void Window_MouseEnter(object sender, MouseEventArgs e) => _isHovered = true;

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        if (_autoDismissTimer.IsEnabled && !_isFloatingMode)
        {
            _autoDismissTimer.Stop();
            _autoDismissTimer.Interval = TimeSpan.FromSeconds(1.5);
            _autoDismissTimer.Start();
        }
    }

    private double ComputeRatioFromMouse(MouseEventArgs e)
    {
        double width = SeekSlider.ActualWidth;
        if (width <= 0) return 0.0;
        double x = e.GetPosition(SeekSlider).X;
        return Math.Clamp(x / width, 0.0, 1.0);
    }

    private void UpdateSeekPreview(double ratio)
    {
        _pendingSeekRatio = Math.Clamp(ratio, 0.0, 1.0);
        SeekSlider.Value = _pendingSeekRatio;
        if (_currentMedia.HasValidTimeline)
        {
            TimeSpan target = TimelineCalculator.ComputeSeekTarget(_currentMedia.StartTime, _currentMedia.EndTime, _pendingSeekRatio);
            ElapsedText.Text = TimelineCalculator.FormatDuration(target - _currentMedia.StartTime);
        }
    }

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!_currentMedia.CanSeek || !_currentMedia.HasValidTimeline) return;

        _isDraggingSlider = true;
        UpdateSeekPreview(ComputeRatioFromMouse(e));
        SeekSlider.CaptureMouse();
        e.Handled = true;
    }

    private void SeekSlider_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSlider) return;
        UpdateSeekPreview(ComputeRatioFromMouse(e));
        e.Handled = true;
    }

    private async void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSlider) return;
        UpdateSeekPreview(ComputeRatioFromMouse(e));
        _isDraggingSlider = false;
        if (SeekSlider.IsMouseCaptured) SeekSlider.ReleaseMouseCapture();
        e.Handled = true;

        await CommitPendingSeekAsync();
    }

    private async void SeekSlider_LostMouseCapture(object sender, MouseEventArgs e)
    {
        if (!_isDraggingSlider) return;
        _isDraggingSlider = false;
        await CommitPendingSeekAsync();
    }

    private async Task CommitPendingSeekAsync()
    {
        if (!_currentMedia.HasValidTimeline) return;
        TimeSpan target = TimelineCalculator.ComputeSeekTarget(_currentMedia.StartTime, _currentMedia.EndTime, _pendingSeekRatio);
        await _mediaService.SeekAsync(target);
    }

    private async void SkipBackBtn_Click(object sender, RoutedEventArgs e)
        => await _mediaService.SkipRelativeAsync(TimeSpan.FromSeconds(-10));

    private async void SkipFwdBtn_Click(object sender, RoutedEventArgs e)
        => await _mediaService.SkipRelativeAsync(TimeSpan.FromSeconds(10));

    private async void TimelinePanel_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_currentMedia.CanSeek || !_currentMedia.HasValidTimeline) return;
        e.Handled = true;
        int seconds = e.Delta > 0 ? 5 : -5;
        await _mediaService.SkipRelativeAsync(TimeSpan.FromSeconds(seconds));
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingVolumeProgrammatically || !IsLoaded) return;
        int pct = (int)Math.Round(VolumeSlider.Value);
        if (_controlAppVolume && _currentMedia.HasSession)
        {
            if (!_volumeService.SetAppVolumePercent(_currentMedia.SourceAppId, pct))
            {
                _volumeService.SetVolumePercent(pct);
            }
        }
        else
        {
            _volumeService.SetVolumePercent(pct);
        }
        VolumePercentText.Text = $"{pct}%";
        VolumeGlyph.Text = pct == 0 ? "\uE74F" : (pct < 40 ? "\uE993" : "\uE767");
    }

    private void MuteBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_controlAppVolume && _currentMedia.HasSession)
        {
            var (handled, _) = _volumeService.ToggleAppMute(_currentMedia.SourceAppId);
            if (!handled) _volumeService.ToggleMute();
        }
        else
        {
            _volumeService.ToggleMute();
        }
        RefreshVolumeFromSystem();
    }

    private void VolumePanel_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (VolumePanel.Visibility != Visibility.Visible) return;
        e.Handled = true;
        AdjustVolumeByStep(e.Delta > 0 ? 4 : -4);
    }

    private void AdjustVolumeByStep(int delta)
    {
        int next = Math.Clamp((int)Math.Round(VolumeSlider.Value) + delta, 0, 100);
        if (Math.Abs(VolumeSlider.Value - next) < 0.5) return;

        _updatingVolumeProgrammatically = true;
        VolumeSlider.Value = next;
        _updatingVolumeProgrammatically = false;

        if (_controlAppVolume && _currentMedia.HasSession)
        {
            if (!_volumeService.SetAppVolumePercent(_currentMedia.SourceAppId, next))
            {
                _volumeService.SetVolumePercent(next);
            }
        }
        else
        {
            _volumeService.SetVolumePercent(next);
        }

        VolumePercentText.Text = $"{next}%";
        VolumeGlyph.Text = next == 0 ? "\uE74F" : (next < 40 ? "\uE993" : "\uE767");
    }

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isFloatingMode)
        {
            HideFlyout();
        }
        else if (e.Key == Key.Space && _currentMedia.CanPlayPause)
        {
            e.Handled = true;
            await _mediaService.TogglePlayPauseAsync();
        }
        else if (e.Key == Key.Left && _currentMedia.CanSeek && _currentMedia.HasValidTimeline)
        {
            e.Handled = true;
            await _mediaService.SkipRelativeAsync(TimeSpan.FromSeconds(-5));
        }
        else if (e.Key == Key.Right && _currentMedia.CanSeek && _currentMedia.HasValidTimeline)
        {
            e.Handled = true;
            await _mediaService.SkipRelativeAsync(TimeSpan.FromSeconds(5));
        }
        else if (e.Key == Key.Up && VolumePanel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            AdjustVolumeByStep(5);
        }
        else if (e.Key == Key.Down && VolumePanel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            AdjustVolumeByStep(-5);
        }
        else if (e.Key == Key.M && VolumePanel.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            MuteBtn_Click(MuteBtn, new RoutedEventArgs());
        }
    }

    private async void SwitchPrev_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(-1);
    private async void SwitchNext_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(1);
    private async void ShuffleBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.ToggleShuffleAsync();
    private async void RepeatBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.CycleRepeatModeAsync();
    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();

    private void OpenApp_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentMedia.HasSession) return;
        _mediaService.FocusActiveApp();
        if (!_isFloatingMode) HideFlyout();
    }

    private void CoverBorder_MouseEnter(object sender, MouseEventArgs e)
    {
        if (!_currentMedia.HasSession) return;
        var anim = new DoubleAnimation(1.05, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        CoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        CoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private void CoverBorder_MouseLeave(object sender, MouseEventArgs e)
    {
        var anim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        CoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        CoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }

    private async Task<bool> CopyTrackTextWithFeedbackAsync(string text, Func<string, bool>? writer = null)
    {
        if (string.IsNullOrEmpty(text)) return false;

        try
        {
            bool copied = await Task.Run(() => writer is not null ? writer(text) : ClipboardService.TrySetText(text));
            if (copied && !_isClosed)
            {
                await Dispatcher.BeginInvoke(() =>
                {
                    if (_isClosed) return;
                    CopyTrackGlyph.Text = "\uE73E";
                    if (_palette is not null) CopyTrackBtn.Foreground = _palette.AccentBrush;
                    _copyFeedbackTimer.Stop();
                    _copyFeedbackTimer.Start();
                });
            }
            return copied;
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Clipboard copy failed: {ex.Message}");
            return false;
        }
    }

    private void CopyTrackBtn_Click(object sender, RoutedEventArgs e)
    {
        string text = ClipboardService.FormatTrackText(_currentMedia);
        if (string.IsNullOrEmpty(text)) return;
        _ = CopyTrackTextWithFeedbackAsync(text);
    }

    private void SleepTimerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SleepTimerBtn.ContextMenu is not null)
        {
            SleepTimerBtn.ContextMenu.PlacementTarget = SleepTimerBtn;
            SleepTimerBtn.ContextMenu.Placement = PlacementMode.Bottom;
            SleepTimerBtn.ContextMenu.IsOpen = true;
        }
    }

    private void SleepTimerMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        string min = tr ? "dk" : "min";
        Sleep15Item.Header = $"15 {min}";
        Sleep30Item.Header = $"30 {min}";
        Sleep45Item.Header = $"45 {min}";
        Sleep60Item.Header = $"60 {min}";
        SleepCancelItem.Header = tr ? "İptal" : "Cancel";
        SleepCancelItem.IsEnabled = _sleepTimerService.IsActive;
    }

    private void SleepPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            _sleepTimerService.Start(TimeSpan.FromMinutes(minutes));
            UpdateSleepTimerUi();
        }
    }

    private void SleepCancel_Click(object sender, RoutedEventArgs e)
    {
        _sleepTimerService.Cancel();
        UpdateSleepTimerUi();
    }

    private void FloatToggle_Click(object sender, RoutedEventArgs e) => _toggleFloatingMode();

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!_isFloatingMode) HideFlyout();
        _openSettings();
    }

    private void FlyoutContextMenu_Opened(object sender, RoutedEventArgs e)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        FlyCtxPlayPause.Header = _currentMedia.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        FlyCtxPlayPause.IsEnabled = _currentMedia.HasSession;
        FlyCtxPrev.Header = tr ? "Önceki" : "Previous";
        FlyCtxPrev.IsEnabled = _currentMedia.HasSession && _currentMedia.CanSkipPrevious;
        FlyCtxNext.Header = tr ? "Sonraki" : "Next";
        FlyCtxNext.IsEnabled = _currentMedia.HasSession && _currentMedia.CanSkipNext;
        FlyCtxSwitchSource.Header = tr
            ? $"Kaynak Değiştir ({_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount})"
            : $"Switch Source ({_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount})";
        FlyCtxSwitchSource.Visibility = _currentMedia.SessionCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        FlyCtxCopyTrack.Header = tr ? "Şarkı Bilgisini Kopyala" : "Copy Track Info";
        FlyCtxCopyTrack.IsEnabled = _currentMedia.HasTitle;

        string min = tr ? "dk" : "min";
        FlyCtxSleepTimer.Header = _sleepTimerService.IsActive
            ? (tr ? $"Uyku Zamanlayıcı ({_sleepTimerService.FormattedRemaining})" : $"Sleep Timer ({_sleepTimerService.FormattedRemaining})")
            : (tr ? "Uyku Zamanlayıcı" : "Sleep Timer");
        FlyCtxSleep15.Header = $"15 {min}";
        FlyCtxSleep30.Header = $"30 {min}";
        FlyCtxSleep45.Header = $"45 {min}";
        FlyCtxSleep60.Header = $"60 {min}";
        FlyCtxSleepCancel.Header = tr ? "İptal" : "Cancel";
        FlyCtxSleepCancel.IsEnabled = _sleepTimerService.IsActive;

        FlyCtxCompactFloat.Header = tr ? "Mini Yüzer Mod" : "Compact Mini-Float";
        FlyCtxCompactFloat.IsChecked = _isCompactFloating;
        FlyCtxCompactFloat.Visibility = _isFloatingMode ? Visibility.Visible : Visibility.Collapsed;

        FlyCtxTaskbarLyrics.Header = tr ? "Görev Çubuğunda Şarkı Sözü" : "Taskbar Lyrics";
        FlyCtxTaskbarLyrics.IsChecked = _settingsService.Current.EnableSyncedLyrics && _settingsService.Current.ShowLyricsOnTaskbar;

        FlyCtxStartWithWindows.Header = tr ? "Windows ile başlat" : "Start with Windows";
        FlyCtxStartWithWindows.IsChecked = _settingsService.Current.StartWithWindows;

        FlyCtxOpenApp.Header = _currentMedia.HasSession
            ? (tr ? $"{_currentMedia.SourceDisplayName} Uygulamasını Aç" : $"Open {_currentMedia.SourceDisplayName}")
            : (tr ? "Uygulamayı Aç" : "Open App");
        FlyCtxOpenApp.IsEnabled = _currentMedia.HasSession;

        FlyCtxDockToggle.Header = _isFloatingMode
            ? (tr ? "Görev Çubuğuna Geri Sabitle" : "Dock back to taskbar")
            : (tr ? "Yüzer Pencereye Ayır" : "Detach to Floating Window");

        FlyCtxSettings.Header = tr ? "Ayarlar..." : "Settings...";
        FlyCtxExit.Header = tr ? "Çıkış" : "Exit";
        FlyCtxExit.Visibility = _exitApp is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FlyoutContextMenu_Closed(object sender, RoutedEventArgs e)
    {
        FlyCtxSleepTimer.IsSubmenuOpen = false;
    }

    private async void FlyCtxPlayPause_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void FlyCtxPrev_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void FlyCtxNext_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();
    private async void FlyCtxSwitchSource_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(1);
    private void FlyCtxCopyTrack_Click(object sender, RoutedEventArgs e)
    {
        string text = ClipboardService.FormatTrackText(_currentMedia);
        FlyoutContextMenu.IsOpen = false;
        if (string.IsNullOrEmpty(text)) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _ = CopyTrackTextWithFeedbackAsync(text));
    }
    private void FlyCtxSleepPreset_Click(object sender, RoutedEventArgs e) => SleepPreset_Click(sender, e);
    private void FlyCtxSleepCancel_Click(object sender, RoutedEventArgs e) => SleepCancel_Click(sender, e);
    private void FlyCtxCompactFloat_Click(object sender, RoutedEventArgs e) => CompactToggle_Click(sender, e);

    private void FlyCtxTaskbarLyrics_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s =>
        {
            bool enable = !(s.EnableSyncedLyrics && s.ShowLyricsOnTaskbar);
            s.ShowLyricsOnTaskbar = enable;
            if (enable) s.EnableSyncedLyrics = true;
        });
    }

    private void FlyCtxStartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        _settingsService.Update(s => s.StartWithWindows = !s.StartWithWindows);
    }

    private void FlyCtxOpenApp_Click(object sender, RoutedEventArgs e) => OpenApp_Click(sender, e);
    private void FlyCtxDockToggle_Click(object sender, RoutedEventArgs e) => FloatToggle_Click(sender, e);
    private void FlyCtxSettings_Click(object sender, RoutedEventArgs e) => Settings_Click(sender, e);
    private void FlyCtxExit_Click(object sender, RoutedEventArgs e) => _exitApp?.Invoke();
}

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
    private readonly MediaService _mediaService;
    private readonly SettingsService _settingsService;
    private readonly AudioVisualizerService _visualizerService;
    private readonly AudioVolumeService _volumeService;
    private readonly Action _openSettings;
    private readonly Action _toggleFloatingMode;

    private readonly DispatcherTimer _timelineTimer;
    private readonly DispatcherTimer _visualizerTimer;
    private readonly DispatcherTimer _autoDismissTimer;
    private readonly Rectangle[] _visualizerBars;
    private readonly float[] _bandLevels = new float[SpectrumAnalyzer.DefaultBandCount];

    private MediaSessionInfo _currentMedia = MediaSessionInfo.Empty;
    private IReadOnlyList<LyricLine> _syncedLyrics = Array.Empty<LyricLine>();
    private WidgetPalette? _palette;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _isFloatingMode;
    private bool _isHovered;
    private bool _showLyricsPanel;
    private bool _controlAppVolume;
    private bool _isDraggingSlider;
    private double _pendingSeekRatio;
    private bool _updatingVolumeProgrammatically;

    public FlyoutWindow(
        MediaService mediaService,
        SettingsService settingsService,
        AudioVisualizerService visualizerService,
        AudioVolumeService volumeService,
        Action openSettings,
        Action toggleFloatingMode)
    {
        InitializeComponent();

        _mediaService = mediaService;
        _settingsService = settingsService;
        _visualizerService = visualizerService;
        _volumeService = volumeService;
        _openSettings = openSettings;
        _toggleFloatingMode = toggleFloatingMode;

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

        _visualizerTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33)
        };
        _visualizerTimer.Tick += (_, _) => RenderVisualizerFrame();

        _autoDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _autoDismissTimer.Tick += (_, _) =>
        {
            if (!_isHovered && !_isFloatingMode)
            {
                _autoDismissTimer.Stop();
                HideFlyout();
            }
        };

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
            if (_isFloatingMode) return;
            _lastDeactivatedUtc = DateTime.UtcNow;
            HideFlyout();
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
            _timelineTimer.Stop();
            _visualizerTimer.Stop();
            _autoDismissTimer.Stop();
        };
    }

    public void SetLyrics(IReadOnlyList<LyricLine> lines)
    {
        _syncedLyrics = lines ?? Array.Empty<LyricLine>();
        UpdateLyricsView();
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
        ApplyPalette(palette);
        UpdateFloatingChrome();
        UpdateMediaUi();
        RefreshVolumeFromSystem();
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        if (!IsVisible)
        {
            ShowActivated = false;
            Opacity = 0;
            Show();
            ShowActivated = true;
            ApplyBackdrop(palette);
            PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);
            BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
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
            HideFlyout();
            return;
        }

        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250)
        {
            return;
        }

        _autoDismissTimer.Stop();
        _currentMedia = _mediaService.CurrentMedia;
        ApplyPalette(palette);
        UpdateFloatingChrome();
        UpdateMediaUi();
        RefreshVolumeFromSystem();
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        Opacity = 0;
        Show();
        ApplyBackdrop(palette);
        PositionDockedAboveWidget(widgetAnchorDipRect, monitorWorkAreaDipRect);

        Activate();
        _timelineTimer.Start();
        SyncVisualizerTimer();

        BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(150)));
    }

    public void HideFlyout()
    {
        if (_isFloatingMode) return;
        _timelineTimer.Stop();
        _visualizerTimer.Stop();
        _autoDismissTimer.Stop();
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ApplyPalette(WidgetPalette palette)
    {
        _palette = palette;
        ApplyBackdrop(palette);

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
        SourceDot.Fill = palette.AccentBrush;
        SourceText.Foreground = palette.PrimaryTextBrush;
        SourceLaunchGlyph.Foreground = palette.SecondaryTextBrush;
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
        ApplyIconBtnTheme(LyricsToggleBtn, palette);
        ApplyIconBtnTheme(FloatToggleBtn, palette);
        ApplyIconBtnTheme(SettingsBtn, palette);
        ApplyIconBtnTheme(SkipBackBtn, palette);
        ApplyIconBtnTheme(SkipFwdBtn, palette);
        ApplyIconBtnTheme(PrevBtn, palette);
        ApplyIconBtnTheme(NextBtn, palette);
        ApplyIconBtnTheme(MuteBtn, palette);
        LyricsPanel.Background = palette.BadgeBackgroundBrush;
        LyricPrevText.Foreground = palette.SecondaryTextBrush;
        LyricCurrText.Foreground = palette.AccentBrush;
        LyricNextText.Foreground = palette.SecondaryTextBrush;
        VolumeModeBadge.Background = palette.BadgeBackgroundBrush;
        VolumeModeText.Foreground = _controlAppVolume ? palette.AccentBrush : palette.SecondaryTextBrush;
        UpdateShuffleRepeatTheme();
    }

    private void ApplyBackdrop(WidgetPalette palette)
    {
        bool hasNative = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Acrylic, palette.IsDark);
        // Stronger tint keeps Acrylic frosted glass crisp & prevents background videos from shifting card color
        CardBorder.Background = hasNative
            ? new SolidColorBrush(Color.FromArgb(
                palette.IsDark ? (byte)0xB8 : (byte)0xCC,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x1C : (byte)0xFB))
            : palette.FlyoutBackgroundBrush;
    }

    private void PositionDockedAboveWidget(Rect widgetAnchorDipRect, Rect monitorWorkAreaDipRect)
    {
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
        DragHandle.Visibility = _isFloatingMode ? Visibility.Visible : Visibility.Collapsed;
        FloatToggleGlyph.Text = _isFloatingMode ? "\uE944" : "\uE8A7";
        FloatToggleBtn.ToolTip = _isFloatingMode
            ? (tr ? "Görev çubuğuna geri sabitle" : "Dock back to taskbar")
            : (tr ? "Yüzer pencereye ayır (sürüklenebilir)" : "Detach as floating window");

        if (_isFloatingMode)
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = _settingsService.Current.FloatingOpacity;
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
            SourceBadge.ToolTip = null;
            SourceLaunchGlyph.Visibility = Visibility.Collapsed;
            SourceSwitcher.Visibility = Visibility.Collapsed;
            FlyoutTitleText.Text = tr ? "Çalan medya yok" : "No media playing";
            FlyoutArtistText.Text = tr ? "Spotify, tarayıcı veya VLC başlatın" : "Start Spotify, browser, or VLC";
            FlyoutAlbumText.Visibility = Visibility.Collapsed;
            CoverImage.Source = null;
            CoverFallbackIcon.Visibility = Visibility.Visible;
            TimelinePanel.Visibility = Visibility.Collapsed;
            PrevBtn.IsEnabled = false;
            PlayPauseBtn.IsEnabled = false;
            NextBtn.IsEnabled = false;
            ShuffleBtn.IsEnabled = false;
            RepeatBtn.IsEnabled = false;
            PlayPauseGlyph.Text = "\uE768";
            SyncVisualizerTimer();
            return;
        }

        SourceText.Text = _currentMedia.SourceDisplayName;
        SourceBadge.ToolTip = tr
            ? $"{_currentMedia.SourceDisplayName} uygulamasını öne getir"
            : $"Focus {_currentMedia.SourceDisplayName}";
        SourceLaunchGlyph.Visibility = Visibility.Visible;

        if (_currentMedia.SessionCount > 1)
        {
            SourceSwitcher.Visibility = Visibility.Visible;
            SwitchCountText.Text = $"{_currentMedia.ActiveSessionIndex + 1}/{_currentMedia.SessionCount}";
        }
        else
        {
            SourceSwitcher.Visibility = Visibility.Collapsed;
        }

        FlyoutTitleText.Text = _currentMedia.HasTitle ? _currentMedia.Title : _currentMedia.SourceDisplayName;
        FlyoutTitleText.ToolTip = FlyoutTitleText.Text;
        FlyoutArtistText.Text = _currentMedia.Artist;
        FlyoutArtistText.Visibility = string.IsNullOrWhiteSpace(_currentMedia.Artist) ? Visibility.Collapsed : Visibility.Visible;
        FlyoutAlbumText.Text = _currentMedia.AlbumTitle;
        FlyoutAlbumText.Visibility = string.IsNullOrWhiteSpace(_currentMedia.AlbumTitle) ? Visibility.Collapsed : Visibility.Visible;

        CoverImage.Source = _currentMedia.Thumbnail;
        CoverFallbackIcon.Visibility = _currentMedia.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

        PlayPauseGlyph.Text = _currentMedia.IsPlaying ? "\uE769" : "\uE768";
        PlayPauseGlyph.Margin = _currentMedia.IsPlaying ? new Thickness(0) : new Thickness(2, 0, 0, 0);

        PrevBtn.IsEnabled = _currentMedia.CanSkipPrevious;
        PlayPauseBtn.IsEnabled = _currentMedia.CanPlayPause;
        NextBtn.IsEnabled = _currentMedia.CanSkipNext;
        ShuffleBtn.IsEnabled = _currentMedia.CanShuffle;
        RepeatBtn.IsEnabled = _currentMedia.CanRepeat;
        UpdateShuffleRepeatTheme();

        UpdateTimeline();
        SyncVisualizerTimer();
    }

    private void SyncVisualizerTimer()
    {
        bool shouldRun = IsVisible
                         && _settingsService.Current.EnableVisualizer
                         && _currentMedia.HasSession
                         && _currentMedia.IsPlaying;

        FlyoutVisualizerCanvas.Visibility = shouldRun ? Visibility.Visible : Visibility.Collapsed;

        if (shouldRun)
        {
            if (!_visualizerTimer.IsEnabled) _visualizerTimer.Start();
        }
        else if (_visualizerTimer.IsEnabled)
        {
            _visualizerTimer.Stop();
        }
    }

    private void RenderVisualizerFrame()
    {
        double w = FlyoutVisualizerCanvas.ActualWidth;
        double h = FlyoutVisualizerCanvas.ActualHeight;
        if (w <= 20 || h <= 4 || _palette is null) return;

        _visualizerService.CopyLevels(_bandLevels);
        var mode = _settingsService.Current.VisualizerMode;
        int count = _visualizerBars.Length;
        double gap = 4;
        double barW = Math.Max(3, (w - gap * (count - 1)) / count);

        for (int i = 0; i < count; i++)
        {
            double barH = Math.Max(2.5, _bandLevels[i] * h);
            var bar = _visualizerBars[i];
            bar.Width = barW;
            bar.Height = barH;
            bar.Fill = _palette.AccentBrush;
            bar.Opacity = 0.78;
            Canvas.SetLeft(bar, i * (barW + gap));
            Canvas.SetTop(bar, mode == VisualizerStyle.Mirror ? (h - barH) / 2.0 : h - barH);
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
        LyricPrevText.Text = lw.PreviousLine;
        LyricCurrText.Text = string.IsNullOrWhiteSpace(lw.CurrentLine) ? "♪ ♪ ♪" : lw.CurrentLine;
        LyricNextText.Text = lw.NextLine;
    }

    private void LyricsToggle_Click(object sender, RoutedEventArgs e)
    {
        _showLyricsPanel = !_showLyricsPanel;
        if (_palette is not null)
        {
            LyricsToggleBtn.Foreground = _showLyricsPanel ? _palette.AccentBrush : _palette.PrimaryTextBrush;
        }
        UpdateLyricsView();
    }

    private void RefreshVolumeFromSystem()
    {
        if (!_settingsService.Current.ShowVolumeSlider) return;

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
        ElapsedText.Text = snapshot.ElapsedText;
        DurationText.Text = snapshot.DurationText;

        SeekSlider.Value = snapshot.Progress;
        UpdateLyricsView();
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
            if (source is FrameworkElement fe && fe.Name == "SourceBadge") return true;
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

    private async void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isFloatingMode)
        {
            HideFlyout();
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

    private void FloatToggle_Click(object sender, RoutedEventArgs e) => _toggleFloatingMode();

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!_isFloatingMode) HideFlyout();
        _openSettings();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class FlyoutWindow : Window
{
    private readonly MediaService _mediaService;
    private readonly SettingsService _settingsService;
    private readonly Action _openSettings;
    private readonly Action _toggleFloatingMode;
    private readonly DispatcherTimer _timelineTimer;

    private MediaSessionInfo _currentMedia = MediaSessionInfo.Empty;
    private WidgetPalette? _palette;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _isFloatingMode;
    private bool _isDraggingSlider;
    private bool _updatingSliderProgrammatically;

    public FlyoutWindow(
        MediaService mediaService,
        SettingsService settingsService,
        Action openSettings,
        Action toggleFloatingMode)
    {
        InitializeComponent();

        _mediaService = mediaService;
        _settingsService = settingsService;
        _openSettings = openSettings;
        _toggleFloatingMode = toggleFloatingMode;

        _timelineTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _timelineTimer.Tick += (_, _) => UpdateTimeline();

        SourceInitialized += (_, _) =>
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.AddExtendedStyle(hwnd, NativeMethods.WS_EX_TOOLWINDOW);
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

        Closed += (_, _) => _timelineTimer.Stop();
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
            _currentMedia = _mediaService.CurrentMedia;
            UpdateMediaUi();
            CardBorder.Opacity = settings.FloatingOpacity;

            if (!IsVisible || !wasFloating)
            {
                var pos = ResolveFloatingPosition(settings, widgetAnchorDipRect, monitorWorkAreaDipRect);
                Left = pos.X;
                Top = pos.Y;
                Show();
                _timelineTimer.Start();
            }
        }
        else if (wasFloating)
        {
            CardBorder.Opacity = 1.0;
            HideFlyout();
        }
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

        // Prevent immediate reopen when the user clicked the widget to dismiss the flyout
        if ((DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250)
        {
            return;
        }

        _currentMedia = _mediaService.CurrentMedia;
        ApplyPalette(palette);
        UpdateFloatingChrome();
        UpdateMediaUi();

        UpdateLayout();
        double desiredHeight = ActualHeight > 0 ? ActualHeight : 236;
        double desiredWidth = ActualWidth > 0 ? ActualWidth : Width;

        double left = widgetAnchorDipRect.Left - 8;
        if (left + desiredWidth > monitorWorkAreaDipRect.Right)
        {
            left = monitorWorkAreaDipRect.Right - desiredWidth;
        }
        if (left < monitorWorkAreaDipRect.Left)
        {
            left = monitorWorkAreaDipRect.Left;
        }

        double top = widgetAnchorDipRect.Top - desiredHeight;
        if (top < monitorWorkAreaDipRect.Top)
        {
            top = monitorWorkAreaDipRect.Top;
        }

        Left = left;
        Top = top;
        CardBorder.Opacity = 1.0;

        Show();
        UpdateLayout();
        if (ActualHeight > 0)
        {
            Top = Math.Max(monitorWorkAreaDipRect.Top, widgetAnchorDipRect.Top - ActualHeight);
        }

        Activate();
        _timelineTimer.Start();

        CardBorder.Opacity = 0;
        var slideTransform = new TranslateTransform(0, 10);
        CardBorder.RenderTransform = slideTransform;

        CardBorder.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(150)));
        slideTransform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    public void HideFlyout()
    {
        if (_isFloatingMode) return;
        _timelineTimer.Stop();
        if (IsVisible)
        {
            Hide();
        }
    }

    public void ApplyPalette(WidgetPalette palette)
    {
        _palette = palette;

        CardBorder.Background = palette.FlyoutBackgroundBrush;
        CardBorder.BorderBrush = palette.BorderBrush;
        DragHandle.Background = palette.SecondaryTextBrush;

        var radial = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.15, 0.1),
            Center = new Point(0.15, 0.1),
            RadiusX = 0.85,
            RadiusY = 0.85
        };
        Color ac = palette.AccentColor;
        radial.GradientStops.Add(new GradientStop(Color.FromArgb(palette.IsDark ? (byte)0x38 : (byte)0x26, ac.R, ac.G, ac.B), 0));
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
        ElapsedText.Foreground = palette.SecondaryTextBrush;
        DurationText.Foreground = palette.SecondaryTextBrush;

        PlayPauseBtn.Background = palette.AccentBrush;

        ApplyIconBtnTheme(SwitchPrevBtn, palette);
        ApplyIconBtnTheme(SwitchNextBtn, palette);
        ApplyIconBtnTheme(FloatToggleBtn, palette);
        ApplyIconBtnTheme(SettingsBtn, palette);
        ApplyIconBtnTheme(PrevBtn, palette);
        ApplyIconBtnTheme(NextBtn, palette);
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
            CardBorder.BeginAnimation(OpacityProperty, null);
            CardBorder.Opacity = _settingsService.Current.FloatingOpacity;
            CardBorder.RenderTransform = Transform.Identity;
        }
    }

    private Point ResolveFloatingPosition(AppSettings settings, Rect widgetAnchor, Rect workArea)
    {
        double w = ActualWidth > 0 ? ActualWidth : Width;
        double h = ActualHeight > 0 ? ActualHeight : 240;

        if (settings.FloatingLeft.HasValue && settings.FloatingTop.HasValue)
        {
            double x = settings.FloatingLeft.Value;
            double y = settings.FloatingTop.Value;

            // Clamp to virtual desktop so a disconnected monitor never hides the floating window
            double vx = SystemParameters.VirtualScreenLeft;
            double vy = SystemParameters.VirtualScreenTop;
            double vr = vx + SystemParameters.VirtualScreenWidth;
            double vb = vy + SystemParameters.VirtualScreenHeight;

            bool isVisible = x + 60 >= vx && x <= vr - 60 && y + 40 >= vy && y <= vb - 40;
            if (isVisible)
            {
                return new Point(x, y);
            }
        }

        double defaultX = Math.Max(workArea.Left + 16, widgetAnchor.Left);
        double defaultY = Math.Max(workArea.Top + 16, widgetAnchor.Top - h - 8);
        return new Point(defaultX, defaultY);
    }

    private static void ApplyIconBtnTheme(Button button, WidgetPalette palette)
    {
        button.Foreground = palette.PrimaryTextBrush;
        button.Tag = palette.ControlHoverBrush;
    }

    private void UpdateMediaUi()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;

        SettingsBtn.ToolTip = tr ? "Ayarlar" : "Settings";
        PrevBtn.ToolTip = tr ? "Önceki" : "Previous";
        NextBtn.ToolTip = tr ? "Sonraki" : "Next";
        PlayPauseBtn.ToolTip = _currentMedia.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");
        FloatToggleBtn.ToolTip = _isFloatingMode
            ? (tr ? "Görev çubuğuna geri sabitle" : "Dock back to taskbar")
            : (tr ? "Yüzer pencereye ayır (sürüklenebilir)" : "Detach as floating window");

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
            PlayPauseGlyph.Text = "\uE768";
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

        UpdateTimeline();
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
        ElapsedText.Text = snapshot.ElapsedText;
        DurationText.Text = snapshot.DurationText;

        _updatingSliderProgrammatically = true;
        SeekSlider.Value = snapshot.Progress;
        _updatingSliderProgrammatically = false;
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
            // Ignore transient DragMove state exceptions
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

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_currentMedia.CanSeek && _currentMedia.HasValidTimeline)
        {
            _isDraggingSlider = true;
        }
    }

    private async void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingSlider) return;
        _isDraggingSlider = false;

        if (_currentMedia.HasValidTimeline)
        {
            TimeSpan duration = _currentMedia.EndTime - _currentMedia.StartTime;
            TimeSpan target = _currentMedia.StartTime + TimeSpan.FromSeconds(duration.TotalSeconds * SeekSlider.Value);
            await _mediaService.SeekAsync(target);
        }
    }

    private void SeekSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updatingSliderProgrammatically || !_isDraggingSlider || !_currentMedia.HasValidTimeline) return;
        TimeSpan duration = _currentMedia.EndTime - _currentMedia.StartTime;
        TimeSpan preview = TimeSpan.FromSeconds(duration.TotalSeconds * SeekSlider.Value);
        ElapsedText.Text = TimelineCalculator.FormatDuration(preview);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !_isFloatingMode)
        {
            HideFlyout();
        }
    }

    private async void SwitchPrev_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(-1);
    private async void SwitchNext_Click(object sender, RoutedEventArgs e) => await _mediaService.SwitchSessionAsync(1);
    private async void PrevBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPauseBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void NextBtn_Click(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();

    private void OpenApp_Click(object sender, RoutedEventArgs e)
    {
        if (!_currentMedia.HasSession) return;
        _mediaService.FocusActiveApp();
        if (!_isFloatingMode) HideFlyout();
    }

    private void FloatToggle_Click(object sender, RoutedEventArgs e)
    {
        _toggleFloatingMode();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!_isFloatingMode) HideFlyout();
        _openSettings();
    }
}

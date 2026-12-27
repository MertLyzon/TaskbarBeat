using System.Windows;
using System.Windows.Controls;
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
    private readonly DispatcherTimer _timelineTimer;

    private MediaSessionInfo _currentMedia = MediaSessionInfo.Empty;
    private WidgetPalette? _palette;
    private DateTime _lastDeactivatedUtc = DateTime.MinValue;
    private bool _isDraggingSlider;
    private bool _updatingSliderProgrammatically;

    public FlyoutWindow(
        MediaService mediaService,
        SettingsService settingsService,
        Action openSettings)
    {
        InitializeComponent();

        _mediaService = mediaService;
        _settingsService = settingsService;
        _openSettings = openSettings;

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
            Dispatcher.BeginInvoke(UpdateMediaUi);
        };

        Closed += (_, _) => _timelineTimer.Stop();
    }

    public void ToggleAt(Rect widgetAnchorDipRect, WidgetPalette palette)
    {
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
        UpdateMediaUi();

        // Measure desired height before positioning
        UpdateLayout();
        double desiredHeight = ActualHeight > 0 ? ActualHeight : 236;
        double desiredWidth = ActualWidth > 0 ? ActualWidth : Width;

        var workArea = SystemParameters.WorkArea;
        double left = widgetAnchorDipRect.Left - 8;
        if (left + desiredWidth > workArea.Right)
        {
            left = workArea.Right - desiredWidth;
        }
        if (left < workArea.Left)
        {
            left = workArea.Left;
        }

        double top = widgetAnchorDipRect.Top - desiredHeight;
        if (top < workArea.Top)
        {
            top = workArea.Top;
        }

        Left = left;
        Top = top;

        Show();
        UpdateLayout();
        // Re-align bottom edge precisely after first render pass
        if (ActualHeight > 0)
        {
            Top = Math.Max(workArea.Top, widgetAnchorDipRect.Top - ActualHeight);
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

        // Ambient glow gradient tinted by album accent color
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
        ApplyIconBtnTheme(OpenAppBtn, palette);
        ApplyIconBtnTheme(SettingsBtn, palette);
        ApplyIconBtnTheme(PrevBtn, palette);
        ApplyIconBtnTheme(NextBtn, palette);
    }

    private static void ApplyIconBtnTheme(Button button, WidgetPalette palette)
    {
        button.Foreground = palette.PrimaryTextBrush;
        button.Tag = palette.ControlHoverBrush;
    }

    private void UpdateMediaUi()
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;

        OpenAppBtn.ToolTip = tr ? "Oynatıcıyı öne getir" : "Focus player app";
        SettingsBtn.ToolTip = tr ? "Ayarlar" : "Settings";
        PrevBtn.ToolTip = tr ? "Önceki" : "Previous";
        NextBtn.ToolTip = tr ? "Sonraki" : "Next";
        PlayPauseBtn.ToolTip = _currentMedia.IsPlaying
            ? (tr ? "Duraklat" : "Pause")
            : (tr ? "Oynat" : "Play");

        if (!_currentMedia.HasSession)
        {
            SourceText.Text = "TaskbarBeat";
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
        if (e.Key == Key.Escape)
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
        _mediaService.FocusActiveApp();
        HideFlyout();
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        HideFlyout();
        _openSettings();
    }
}

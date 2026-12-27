using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class TrackToastWindow : Window
{
    private readonly DispatcherTimer _dismissTimer;
    private readonly Action _onClickAction;
    private IntPtr _hwnd;
    private bool _hasNativeBackdrop;
    private bool _isHovered;
    private int _currentDurationSeconds = 3;

    public TrackToastWindow(Action onClickAction)
    {
        InitializeComponent();
        _onClickAction = onClickAction;

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _dismissTimer.Tick += (_, _) =>
        {
            if (!_isHovered)
            {
                _dismissTimer.Stop();
                FadeOutAndHide();
            }
        };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            NativeMethods.AddExtendedStyle(
                _hwnd,
                NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOPMOST);
        };

        Closed += (_, _) => _dismissTimer.Stop();
    }

    internal System.Windows.Controls.Grid InlineContentElement => InlineContentGrid;
    internal System.Windows.Controls.Grid StandardContentElement => StandardContentGrid;

    public void ShowTrack(
        MediaSessionInfo media,
        AppSettings settings,
        WidgetPalette palette,
        Rect workAreaDip,
        Rect? widgetAnchorDip = null,
        SolvedInlineToastLayout? inlineLayout = null,
        IntPtr taskbarHwnd = default)
    {
        bool tr = settings.Language == AppLanguage.Turkish;
        string sourceName = media.HasSession ? media.SourceDisplayName : "TaskbarBeat";
        string titleStr = media.HasTitle ? media.Title : (tr ? "Örnek Şarkı" : "Sample Track");
        string artistStr = !string.IsNullOrWhiteSpace(media.Artist)
            ? media.Artist
            : (tr ? "Şimdi çalıyor" : "Now playing");

        bool useInline = settings.TrackToastPosition == OsdPosition.TaskbarInline
                         && inlineLayout is { FitsInline: true };

        ToastProgressBar.Background = palette.AccentBrush;

        if (useInline)
        {
            var il = inlineLayout!.Value;
            double scale = il.DpiScale > 0 ? il.DpiScale : 1.0;

            StandardContentGrid.Visibility = Visibility.Collapsed;
            InlineContentGrid.Visibility = Visibility.Visible;

            InlineTitleText.Text = titleStr;
            InlineTitleText.Foreground = palette.PrimaryTextBrush;
            InlineArtistText.Text = artistStr;
            InlineArtistText.Foreground = palette.SecondaryTextBrush;
            InlineArtBorder.Background = palette.ArtFallbackBrush;
            InlineArtFallback.Foreground = palette.SecondaryTextBrush;
            InlineArtImage.Source = media.Thumbnail;
            InlineArtFallback.Visibility = media.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
            InlineSourcePill.Background = palette.BadgeBackgroundBrush;
            InlineSourceDot.Fill = palette.AccentBrush;
            InlineSourceText.Text = FlyoutWindow.ShortenSourceLabel(sourceName, 2);
            InlineSourceText.Foreground = palette.PrimaryTextBrush;

            Width = Math.Round(il.WidthPx / scale);
            Height = Math.Round(il.HeightPx / scale);
            Left = Math.Round(il.LeftPx / scale);
            Top = Math.Round(il.TopPx / scale);
        }
        else
        {
            InlineContentGrid.Visibility = Visibility.Collapsed;
            StandardContentGrid.Visibility = Visibility.Visible;

            EyebrowText.Text = tr ? "ŞİMDİ ÇALIYOR" : "NOW PLAYING";
            EyebrowText.Foreground = palette.AccentBrush;
            SourcePill.Background = palette.BadgeBackgroundBrush;
            SourceBadgeText.Text = sourceName;
            SourceBadgeText.Foreground = palette.SecondaryTextBrush;

            TitleText.Text = titleStr;
            TitleText.Foreground = palette.PrimaryTextBrush;
            ArtistText.Text = !string.IsNullOrWhiteSpace(media.Artist)
                ? media.Artist
                : (tr ? "TaskbarBeat Bildirim Önizlemesi" : "TaskbarBeat Toast Preview");
            ArtistText.Foreground = palette.SecondaryTextBrush;

            ArtBorder.Background = palette.ArtFallbackBrush;
            ArtFallback.Foreground = palette.SecondaryTextBrush;
            ArtImage.Source = media.Thumbnail;
            ArtFallback.Visibility = media.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

            Width = 312;
            Height = 74;
            var pos = TaskbarTracker.ComputeTrackToastPosition(
                settings.TrackToastPosition,
                settings.Alignment,
                Width,
                Height,
                workAreaDip,
                widgetAnchorDip);
            Left = pos.X;
            Top = pos.Y;
        }

        // Left widget expands RIGHT (-14 -> 0); right widget expands LEFT (+14 -> 0)
        var (startX, startY) = useInline
            ? (inlineLayout!.Value.ExpandsRight ? (-14.0, 0.0) : (14.0, 0.0))
            : GetSlideStartOffset(settings.TrackToastPosition);

        ToastSlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
        ToastSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        CardRoot.BeginAnimation(OpacityProperty, null);
        BeginAnimation(OpacityProperty, null);

        // Keep Window.Opacity = 1.0 on non-layered DWM Acrylic windows; animate inner CardRoot instead
        Opacity = 1.0;
        CardRoot.Opacity = 0.0;
        ToastSlideTransform.X = startX;
        ToastSlideTransform.Y = startY;

        if (!IsVisible)
        {
            Show();
        }

        ApplyBackdropAndTint(palette);

        if (_hwnd != IntPtr.Zero)
        {
            if (useInline)
            {
                var il = inlineLayout!.Value;
                bool trayAbove = taskbarHwnd != IntPtr.Zero && !NativeMethods.IsWindowAbove(_hwnd, taskbarHwnd);
                if (trayAbove || !NativeMethods.HasTopmostStyle(_hwnd))
                {
                    NativeMethods.SetWindowPos(
                        _hwnd,
                        NativeMethods.HWND_NOTOPMOST,
                        0, 0, 0, 0,
                        NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
                }
                NativeMethods.SetWindowPos(
                    _hwnd,
                    NativeMethods.HWND_TOPMOST,
                    il.LeftPx,
                    il.TopPx,
                    il.WidthPx,
                    il.HeightPx,
                    NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);
            }
            else
            {
                NativeMethods.SetWindowPos(
                    _hwnd,
                    NativeMethods.HWND_TOPMOST,
                    0, 0, 0, 0,
                    NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            }
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        CardRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        ToastSlideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        ToastSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });

        _currentDurationSeconds = Math.Clamp(settings.TrackToastDurationSeconds, 2, 10);
        StartCountdownAnimation(TimeSpan.FromSeconds(_currentDurationSeconds));

        _dismissTimer.Stop();
        _dismissTimer.Interval = TimeSpan.FromSeconds(_currentDurationSeconds);
        _dismissTimer.Start();
    }

    private void StartCountdownAnimation(TimeSpan duration)
    {
        ToastProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ToastProgressScale.ScaleX = 1.0;
        ToastProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, 0.0, duration));
    }

    private static (double X, double Y) GetSlideStartOffset(OsdPosition position) => position switch
    {
        OsdPosition.AboveWidget => (0, 12),
        OsdPosition.TopLeft or OsdPosition.BottomLeft => (-16, 0),
        OsdPosition.TopRight or OsdPosition.BottomRight => (16, 0),
        OsdPosition.TopCenter => (0, -12),
        _ => (0, 12)
    };

    public void ApplyBackdropAndTint(WidgetPalette palette)
    {
        _hasNativeBackdrop = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Acrylic, palette.IsDark);

        // Subtle fallback fill when running on older Windows 10 without DWM Acrylic
        CardRoot.Background = _hasNativeBackdrop
            ? new SolidColorBrush(Color.FromArgb(
                palette.IsDark ? (byte)0xB8 : (byte)0xCC,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x1C : (byte)0xFB))
            : palette.FlyoutBackgroundBrush;

        var radial = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.12, 0.5),
            Center = new Point(0.12, 0.5),
            RadiusX = 0.65,
            RadiusY = 1.1
        };
        Color ac = palette.AccentColor;
        radial.GradientStops.Add(new GradientStop(Color.FromArgb(palette.IsDark ? (byte)0x30 : (byte)0x20, ac.R, ac.G, ac.B), 0));
        radial.GradientStops.Add(new GradientStop(Color.FromArgb(0, ac.R, ac.G, ac.B), 1));
        radial.Freeze();
        AccentTint.Background = radial;
    }

    private void FadeOutAndHide()
    {
        var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180));
        anim.Completed += (_, _) =>
        {
            if (!_isHovered && !_dismissTimer.IsEnabled)
            {
                Hide();
                CardRoot.BeginAnimation(OpacityProperty, null);
                CardRoot.Opacity = 1.0;
            }
        };
        CardRoot.BeginAnimation(OpacityProperty, anim);
    }

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        _isHovered = true;
        ToastProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ToastProgressScale.ScaleX = 1.0;
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        var grace = TimeSpan.FromSeconds(1.2);
        StartCountdownAnimation(grace);
        _dismissTimer.Stop();
        _dismissTimer.Interval = grace;
        _dismissTimer.Start();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dismissTimer.Stop();
        ToastProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        Hide();
        _onClickAction();
    }

    private void Root_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        _dismissTimer.Stop();
        ToastProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        Hide();
    }
}

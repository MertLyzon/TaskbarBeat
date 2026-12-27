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

    public void ShowTrack(
        MediaSessionInfo media,
        AppSettings settings,
        WidgetPalette palette,
        Rect workAreaDip)
    {
        bool tr = settings.Language == AppLanguage.Turkish;
        EyebrowText.Text = tr ? "ŞİMDİ ÇALIYOR" : "NOW PLAYING";
        EyebrowText.Foreground = palette.AccentBrush;
        SourceBadgeText.Text = media.HasSession ? media.SourceDisplayName : "TaskbarBeat";
        SourceBadgeText.Foreground = palette.SecondaryTextBrush;

        TitleText.Text = media.HasTitle ? media.Title : (tr ? "Örnek Şarkı" : "Sample Track");
        TitleText.Foreground = palette.PrimaryTextBrush;
        ArtistText.Text = !string.IsNullOrWhiteSpace(media.Artist)
            ? media.Artist
            : (tr ? "TaskbarBeat Bildirim Önizlemesi" : "TaskbarBeat Toast Preview");
        ArtistText.Foreground = palette.SecondaryTextBrush;

        ArtBorder.Background = palette.ArtFallbackBrush;
        ArtFallback.Foreground = palette.SecondaryTextBrush;
        ArtImage.Source = media.Thumbnail;
        ArtFallback.Visibility = media.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

        var pos = TaskbarTracker.ComputeOsdPosition(settings.TrackToastPosition, Width, Height, workAreaDip);
        Left = pos.X;
        Top = pos.Y;

        var (startX, startY) = GetSlideStartOffset(settings.TrackToastPosition);
        ToastSlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
        ToastSlideTransform.BeginAnimation(TranslateTransform.YProperty, null);
        BeginAnimation(OpacityProperty, null);

        ToastSlideTransform.X = startX;
        ToastSlideTransform.Y = startY;

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        ApplyBackdropAndTint(palette);

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        ToastSlideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
        ToastSlideTransform.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });

        _dismissTimer.Stop();
        _dismissTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(settings.TrackToastDurationSeconds, 2, 10));
        _dismissTimer.Start();
    }

    private static (double X, double Y) GetSlideStartOffset(OsdPosition position) => position switch
    {
        OsdPosition.TopLeft or OsdPosition.BottomLeft => (-18, 0),
        OsdPosition.TopRight or OsdPosition.BottomRight => (18, 0),
        OsdPosition.TopCenter => (0, -14),
        _ => (0, 14)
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
        var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(220));
        anim.Completed += (_, _) =>
        {
            if (!_isHovered && !_dismissTimer.IsEnabled)
            {
                Hide();
            }
        };
        BeginAnimation(OpacityProperty, anim);
    }

    private void Root_MouseEnter(object sender, MouseEventArgs e) => _isHovered = true;

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovered = false;
        _dismissTimer.Stop();
        _dismissTimer.Interval = TimeSpan.FromSeconds(1.2);
        _dismissTimer.Start();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dismissTimer.Stop();
        Hide();
        _onClickAction();
    }
}

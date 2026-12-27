using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class VolumeOsdWindow : Window
{
    private readonly DispatcherTimer _dismissTimer;
    private IntPtr _hwnd;

    public VolumeOsdWindow()
    {
        InitializeComponent();

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _dismissTimer.Tick += (_, _) =>
        {
            _dismissTimer.Stop();
            var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180));
            anim.Completed += (_, _) =>
            {
                if (!_dismissTimer.IsEnabled) Hide();
            };
            BeginAnimation(OpacityProperty, anim);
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

    public void ShowVolume(int volumePercent, bool isMuted, AppSettings settings, WidgetPalette palette, Rect workAreaDip)
    {
        int clamped = Math.Clamp(volumePercent, 0, 100);
        int display = isMuted ? 0 : clamped;

        VolumeIcon.Text = (isMuted || clamped == 0) ? "\uE74F" : (clamped < 40 ? "\uE993" : "\uE767");
        VolumeIcon.Foreground = isMuted ? palette.SecondaryTextBrush : palette.AccentBrush;

        TrackBg.Background = palette.ProgressTrackBrush;
        TrackFill.Background = isMuted ? palette.SecondaryTextBrush : palette.AccentBrush;
        PercentText.Text = isMuted ? "0%" : $"{clamped}%";
        PercentText.Foreground = palette.PrimaryTextBrush;

        var pos = TaskbarTracker.ComputeOsdPosition(settings.VolumeOsdPosition, Width, Height, workAreaDip);
        Left = pos.X;
        Top = pos.Y;

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
            UpdateLayout();
        }

        double maxBarWidth = Math.Max(40, TrackBg.ActualWidth > 0 ? TrackBg.ActualWidth : 128);
        TrackFill.Width = Math.Clamp(maxBarWidth * (display / 100.0), 0, maxBarWidth);

        bool hasBackdrop = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Acrylic, palette.IsDark);
        CardRoot.Background = hasBackdrop
            ? new SolidColorBrush(Color.FromArgb(
                palette.IsDark ? (byte)0xB8 : (byte)0xCC,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x18 : (byte)0xF8,
                palette.IsDark ? (byte)0x1C : (byte)0xFB))
            : palette.FlyoutBackgroundBrush;

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }

        BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(120)));

        _dismissTimer.Stop();
        _dismissTimer.Start();
    }
}

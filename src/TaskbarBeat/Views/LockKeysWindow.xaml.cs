using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;
using TaskbarBeat.Services;

namespace TaskbarBeat.Views;

public partial class LockKeysWindow : Window
{
    private readonly DispatcherTimer _dismissTimer;
    private IntPtr _hwnd;

    public LockKeysWindow()
    {
        InitializeComponent();

        _dismissTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1600) };
        _dismissTimer.Tick += (_, _) =>
        {
            _dismissTimer.Stop();
            var anim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(180));
            anim.Completed += (_, _) =>
            {
                if (!_dismissTimer.IsEnabled)
                {
                    Hide();
                }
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

    public void ShowLockState(
        LockKeyKind key,
        bool isOn,
        AppSettings settings,
        WidgetPalette palette,
        Rect workAreaDip)
    {
        bool tr = settings.Language == AppLanguage.Turkish;

        (string name, string glyph) = key switch
        {
            LockKeyKind.CapsLock => ("Caps Lock", "\uE72E"),
            LockKeyKind.NumLock => ("Num Lock", "\uE75F"),
            _ => ("Scroll Lock", "\uE74A")
        };

        KeyIcon.Text = glyph;
        KeyIcon.Foreground = isOn ? palette.AccentBrush : palette.SecondaryTextBrush;
        KeyNameText.Text = name;
        KeyNameText.Foreground = palette.PrimaryTextBrush;

        StateText.Text = isOn
            ? (tr ? "AÇIK" : "ON")
            : (tr ? "KAPALI" : "OFF");

        if (isOn)
        {
            StateBadge.Background = palette.AccentBrush;
            StateText.Foreground = Brushes.White;
        }
        else
        {
            StateBadge.Background = palette.BadgeBackgroundBrush;
            StateText.Foreground = palette.SecondaryTextBrush;
        }

        var pos = TaskbarTracker.ComputeOsdPosition(settings.LockKeysPosition, Width, Height, workAreaDip);
        Left = pos.X;
        Top = pos.Y;

        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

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

        BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));

        _dismissTimer.Stop();
        _dismissTimer.Start();
    }
}

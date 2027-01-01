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
    private static readonly SolidColorBrush AcrylicDarkTintBrush = FrozenBrush(Color.FromArgb(0xB8, 0x18, 0x18, 0x1C));
    private static readonly SolidColorBrush AcrylicLightTintBrush = FrozenBrush(Color.FromArgb(0xCC, 0xF8, 0xF8, 0xFB));

    private readonly DispatcherTimer _dismissTimer;
    private IntPtr _hwnd;
    private bool? _lastBackdropDark;

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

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
                    CardRoot.BeginAnimation(OpacityProperty, null);
                    CardRoot.Opacity = 1.0;
                }
            };
            CardRoot.BeginAnimation(OpacityProperty, anim);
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

        BeginAnimation(OpacityProperty, null);
        Opacity = 1.0;
        CardRoot.BeginAnimation(OpacityProperty, null);
        CardRoot.Opacity = 0.0;

        if (!IsVisible)
        {
            Show();
        }

        if (_lastBackdropDark != palette.IsDark)
        {
            bool hasBackdrop = WindowBackdropHelper.ApplyBackdrop(this, BackdropKind.Acrylic, palette.IsDark);
            _lastBackdropDark = palette.IsDark;
            CardRoot.Background = hasBackdrop
                ? (palette.IsDark ? AcrylicDarkTintBrush : AcrylicLightTintBrush)
                : palette.FlyoutBackgroundBrush;
        }

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.SetWindowPos(
                _hwnd,
                NativeMethods.HWND_TOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
        }

        CardRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));

        _dismissTimer.Stop();
        _dismissTimer.Start();
    }
}

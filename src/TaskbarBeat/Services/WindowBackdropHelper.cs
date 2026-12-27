using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using TaskbarBeat.Interop;

namespace TaskbarBeat.Services;

public enum BackdropKind
{
    Mica,
    Acrylic,
    MicaAlt
}

public static class WindowBackdropHelper
{
    public static bool ApplyBackdrop(Window window, BackdropKind kind, bool isDark)
    {
        if (window.AllowsTransparency)
        {
            return false;
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: not null } source)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
            }

            NativeMethods.ApplyDarkTitleBar(hwnd, isDark);
            NativeMethods.ApplyRoundedCorners(hwnd);

            var margins = NativeMethods.MARGINS.All(-1);
            _ = NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int backdropType = kind switch
            {
                BackdropKind.Mica => NativeMethods.DWMSBT_MAINWINDOW,
                BackdropKind.MicaAlt => NativeMethods.DWMSBT_TABBEDWINDOW,
                _ => NativeMethods.DWMSBT_TRANSIENTWINDOW
            };

            int hr = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
                ref backdropType,
                sizeof(int));

            return hr == 0;
        }
        catch
        {
            return false;
        }
    }
}

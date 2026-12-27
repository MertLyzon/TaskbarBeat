using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public readonly record struct TaskbarPlacement(
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    double DpiScale,
    bool IsTaskbarHidden,
    bool IsFullscreenOccluded);

public sealed class TaskbarTracker : IDisposable
{
    private static readonly HashSet<string> IgnoredFullscreenClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow"
    };

    private readonly DispatcherTimer _watchdogTimer;
    private readonly uint _ownProcessId;
    private IntPtr _foregroundHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;
    private bool _disposed;

    public TaskbarPlacement LastPlacement { get; private set; }
    public event EventHandler<TaskbarPlacement>? PlacementUpdated;

    public TaskbarTracker()
    {
        _ownProcessId = (uint)Environment.ProcessId;

        _watchdogTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(350)
        };
        _watchdogTimer.Tick += (_, _) => RaiseRefresh();
    }

    public void Start()
    {
        if (_foregroundHook == IntPtr.Zero)
        {
            _winEventDelegate = OnForegroundChanged;
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        _watchdogTimer.Start();
    }

    public TaskbarPlacement ComputePlacement(AppSettings settings)
    {
        IntPtr trayHwnd = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero)
        {
            LastPlacement = new TaskbarPlacement(0, 0, 248, 40, 1.0, IsTaskbarHidden: true, IsFullscreenOccluded: false);
            return LastPlacement;
        }

        if (!NativeMethods.GetWindowRect(trayHwnd, out var trayRect))
        {
            LastPlacement = new TaskbarPlacement(0, 0, 248, 40, 1.0, IsTaskbarHidden: true, IsFullscreenOccluded: false);
            return LastPlacement;
        }

        IntPtr monitor = NativeMethods.MonitorFromWindow(trayHwnd, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
        var monitorInfo = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        bool hasMonitor = NativeMethods.GetMonitorInfo(monitor, ref monitorInfo);
        var monRect = hasMonitor ? monitorInfo.rcMonitor : new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };

        uint dpi = NativeMethods.GetDpiForWindow(trayHwnd);
        double dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

        bool isHidden = !NativeMethods.IsWindowVisible(trayHwnd)
                        || trayRect.Height < 10
                        || trayRect.Top >= monRect.Bottom - 2;

        bool isFullscreen = settings.HideInFullscreen && IsFullscreenActive(monRect);

        int taskbarHeight = Math.Max(24, trayRect.Height);
        int widgetHeight = Math.Min(taskbarHeight - 4, (int)Math.Round(38 * dpiScale));
        if (widgetHeight < 20) widgetHeight = Math.Max(20, taskbarHeight - 2);

        int widgetWidth = (int)Math.Round(settings.WidgetWidth * dpiScale);
        int maxAllowedWidth = Math.Max(160, trayRect.Width / 3);
        widgetWidth = Math.Min(widgetWidth, maxAllowedWidth);

        int leftPx = trayRect.Left + (int)Math.Round(settings.LeftOffsetPx * dpiScale);
        int topPx = trayRect.Top + ((taskbarHeight - widgetHeight) / 2) + (int)Math.Round(settings.VerticalOffsetPx * dpiScale);

        LastPlacement = new TaskbarPlacement(
            LeftPx: leftPx,
            TopPx: topPx,
            WidthPx: widgetWidth,
            HeightPx: widgetHeight,
            DpiScale: dpiScale,
            IsTaskbarHidden: isHidden,
            IsFullscreenOccluded: isFullscreen);

        return LastPlacement;
    }

    public Rect GetFlyoutAnchorDipRect()
    {
        double scale = LastPlacement.DpiScale > 0 ? LastPlacement.DpiScale : 1.0;
        return new Rect(
            LastPlacement.LeftPx / scale,
            LastPlacement.TopPx / scale,
            LastPlacement.WidthPx / scale,
            LastPlacement.HeightPx / scale);
    }

    public static void ApplyPlacement(IntPtr hwnd, TaskbarPlacement placement)
    {
        if (hwnd == IntPtr.Zero) return;
        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            placement.LeftPx,
            placement.TopPx,
            placement.WidthPx,
            placement.HeightPx,
            NativeMethods.SWP_NOACTIVATE);
    }

    private bool IsFullscreenActive(NativeMethods.RECT monitorRect)
    {
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
            {
                if (state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
                {
                    return true;
                }
            }
        }
        catch
        {
        }

        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        NativeMethods.GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == _ownProcessId) return false;

        string className = NativeMethods.GetWindowClassName(fg);
        if (IgnoredFullscreenClasses.Contains(className)) return false;

        if (!NativeMethods.GetWindowRect(fg, out var fgRect)) return false;

        // Treat window as fullscreen only if it covers the entire monitor bounds
        bool coversMonitor = fgRect.Left <= monitorRect.Left + 1
                             && fgRect.Top <= monitorRect.Top + 1
                             && fgRect.Right >= monitorRect.Right - 1
                             && fgRect.Bottom >= monitorRect.Bottom - 1;

        return coversMonitor;
    }

    private void OnForegroundChanged(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        RaiseRefresh();
    }

    private void RaiseRefresh()
    {
        if (_disposed) return;
        PlacementUpdated?.Invoke(this, LastPlacement);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _watchdogTimer.Stop();

        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }
    }
}

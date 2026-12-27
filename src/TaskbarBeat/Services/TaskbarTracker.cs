using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    internal static PixelRect FromNative(NativeMethods.RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);
}

public sealed record MonitorTaskbarInfo(
    IntPtr TaskbarHwnd,
    IntPtr MonitorHandle,
    string DeviceName,
    bool IsPrimary,
    PixelRect MonitorRect,
    PixelRect WorkRect,
    PixelRect TaskbarRect,
    double DpiScale,
    bool IsTaskbarHidden)
{
    public string FormatLabel(int index, AppLanguage language)
    {
        bool tr = language == AppLanguage.Turkish;
        string displayWord = tr ? "Ekran" : "Display";
        string primarySuffix = IsPrimary ? (tr ? " (Ana)" : " (Primary)") : string.Empty;
        return $"{displayWord} {index} • {MonitorRect.Width}×{MonitorRect.Height}{primarySuffix}";
    }
}

public readonly record struct TaskbarPlacement(
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    double DpiScale,
    bool IsTaskbarHidden,
    bool IsFullscreenOccluded,
    IntPtr TargetTaskbarHwnd,
    PixelRect MonitorWorkRect,
    string DeviceName);

public sealed class TaskbarTracker : IDisposable
{
    private static readonly HashSet<string> IgnoredFullscreenClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "XamlExplorerHostIslandWindow",
        "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow"
    };

    private readonly DispatcherTimer _watchdogTimer;
    private readonly uint _ownProcessId;
    private readonly Dictionary<IntPtr, NativeMethods.RECT> _lastAppliedRects = new();
    private IntPtr _foregroundHook;
    private IntPtr _minimizeEndHook;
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
            _winEventDelegate = OnWinEvent;
            _foregroundHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _minimizeEndHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
                NativeMethods.EVENT_SYSTEM_MINIMIZEEND,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        _watchdogTimer.Start();
    }

    public static IReadOnlyList<MonitorTaskbarInfo> EnumerateTaskbars()
    {
        var results = new List<MonitorTaskbarInfo>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            string cls = NativeMethods.GetWindowClassName(hwnd);
            if (cls is not ("Shell_TrayWnd" or "Shell_SecondaryTrayWnd"))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(hwnd, out var trayRect))
            {
                return true;
            }

            IntPtr monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            var mi = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
            if (!NativeMethods.GetMonitorInfo(monitor, ref mi))
            {
                return true;
            }

            uint dpi = NativeMethods.GetDpiForWindow(hwnd);
            double dpiScale = dpi > 0 ? dpi / 96.0 : 1.0;

            bool isPrimary = (mi.dwFlags & NativeMethods.MONITORINFOF_PRIMARY) != 0 || cls == "Shell_TrayWnd";
            bool isHidden = !NativeMethods.IsWindowVisible(hwnd)
                            || trayRect.Height < 10
                            || trayRect.Top >= mi.rcMonitor.Bottom - 2;

            results.Add(new MonitorTaskbarInfo(
                TaskbarHwnd: hwnd,
                MonitorHandle: monitor,
                DeviceName: mi.szDevice ?? string.Empty,
                IsPrimary: isPrimary,
                MonitorRect: PixelRect.FromNative(mi.rcMonitor),
                WorkRect: PixelRect.FromNative(mi.rcWork),
                TaskbarRect: PixelRect.FromNative(trayRect),
                DpiScale: dpiScale,
                IsTaskbarHidden: isHidden));

            return true;
        }, IntPtr.Zero);

        return results
            .OrderByDescending(t => t.IsPrimary)
            .ThenBy(t => t.MonitorRect.Left)
            .ThenBy(t => t.MonitorRect.Top)
            .ToList();
    }

    public TaskbarPlacement ComputePlacement(AppSettings settings)
        => ComputePlacementForMonitor(settings, settings.TargetMonitorDevice);

    public TaskbarPlacement ComputePlacementForMonitor(AppSettings settings, string? specificDeviceName)
    {
        var taskbars = EnumerateTaskbars();
        if (taskbars.Count == 0)
        {
            LastPlacement = new TaskbarPlacement(
                0, 0, 248, 38, 1.0,
                IsTaskbarHidden: true,
                IsFullscreenOccluded: false,
                TargetTaskbarHwnd: IntPtr.Zero,
                MonitorWorkRect: new PixelRect(0, 0, 1920, 1040),
                DeviceName: string.Empty);
            return LastPlacement;
        }

        MonitorTaskbarInfo target = taskbars.FirstOrDefault(t =>
            !string.IsNullOrWhiteSpace(specificDeviceName)
            && !string.Equals(specificDeviceName, AppSettings.AllMonitorsToken, StringComparison.Ordinal)
            && string.Equals(t.DeviceName, specificDeviceName, StringComparison.OrdinalIgnoreCase))
            ?? taskbars.FirstOrDefault(t => t.IsPrimary)
            ?? taskbars[0];

        bool isFullscreen = settings.HideInFullscreen && IsFullscreenActiveOnMonitor(target.MonitorHandle, target.MonitorRect);

        double dpiScale = target.DpiScale > 0 ? target.DpiScale : 1.0;
        int taskbarHeight = Math.Max(24, target.TaskbarRect.Height);
        int widgetHeight = Math.Min(taskbarHeight - 4, (int)Math.Round(38 * dpiScale));
        if (widgetHeight < 20) widgetHeight = Math.Max(20, taskbarHeight - 2);

        double desiredDipWidth = settings.WidgetLayout == WidgetLayoutStyle.ArtOnly ? 44 : settings.WidgetWidth;
        int widgetWidth = (int)Math.Round(desiredDipWidth * dpiScale);
        int maxAllowedWidth = Math.Max(160, target.TaskbarRect.Width / 3);
        widgetWidth = Math.Min(widgetWidth, maxAllowedWidth);

        int offsetPx = (int)Math.Round(settings.LeftOffsetPx * dpiScale);
        int leftPx = settings.Alignment == TaskbarAlignment.Right
            ? target.TaskbarRect.Right - widgetWidth - Math.Max(offsetPx, (int)Math.Round(220 * dpiScale))
            : target.TaskbarRect.Left + offsetPx;

        leftPx = Math.Clamp(leftPx, target.TaskbarRect.Left + 2, Math.Max(target.TaskbarRect.Left + 2, target.TaskbarRect.Right - widgetWidth - 2));

        int topPx = target.TaskbarRect.Top + ((taskbarHeight - widgetHeight) / 2) + (int)Math.Round(settings.VerticalOffsetPx * dpiScale);

        var placement = new TaskbarPlacement(
            LeftPx: leftPx,
            TopPx: topPx,
            WidthPx: widgetWidth,
            HeightPx: widgetHeight,
            DpiScale: dpiScale,
            IsTaskbarHidden: target.IsTaskbarHidden,
            IsFullscreenOccluded: isFullscreen,
            TargetTaskbarHwnd: target.TaskbarHwnd,
            MonitorWorkRect: target.WorkRect,
            DeviceName: target.DeviceName);

        LastPlacement = placement;
        return placement;
    }

    public static Rect ToAnchorDipRect(TaskbarPlacement placement)
    {
        double scale = placement.DpiScale > 0 ? placement.DpiScale : 1.0;
        return new Rect(
            placement.LeftPx / scale,
            placement.TopPx / scale,
            placement.WidthPx / scale,
            placement.HeightPx / scale);
    }

    public static Rect ToWorkAreaDipRect(TaskbarPlacement placement)
    {
        double scale = placement.DpiScale > 0 ? placement.DpiScale : 1.0;
        var w = placement.MonitorWorkRect;
        if (w.Width <= 0 || w.Height <= 0)
        {
            return SystemParameters.WorkArea;
        }

        return new Rect(
            w.Left / scale,
            w.Top / scale,
            w.Width / scale,
            w.Height / scale);
    }

    public static Point ComputeOsdPosition(OsdPosition position, double widthDip, double heightDip, Rect workAreaDip, double margin = 16)
    {
        double left = position switch
        {
            OsdPosition.TopLeft or OsdPosition.BottomLeft => workAreaDip.Left + margin,
            OsdPosition.TopRight or OsdPosition.BottomRight => workAreaDip.Right - widthDip - margin,
            _ => workAreaDip.Left + (workAreaDip.Width - widthDip) / 2.0
        };

        double top = position switch
        {
            OsdPosition.TopLeft or OsdPosition.TopCenter or OsdPosition.TopRight => workAreaDip.Top + margin,
            _ => workAreaDip.Bottom - heightDip - margin
        };

        return new Point(Math.Round(left), Math.Round(top));
    }

    public Rect GetFlyoutAnchorDipRect() => ToAnchorDipRect(LastPlacement);
    public Rect GetMonitorWorkAreaDipRect() => ToWorkAreaDipRect(LastPlacement);

    public void ApplyPlacement(IntPtr hwnd, TaskbarPlacement placement, bool forceTopmostPulse = false)
    {
        if (hwnd == IntPtr.Zero) return;

        var desired = new NativeMethods.RECT
        {
            Left = placement.LeftPx,
            Top = placement.TopPx,
            Right = placement.LeftPx + placement.WidthPx,
            Bottom = placement.TopPx + placement.HeightPx
        };

        bool trayIsAboveUs = placement.TargetTaskbarHwnd != IntPtr.Zero
                             && !NativeMethods.IsWindowAbove(hwnd, placement.TargetTaskbarHwnd);

        if (forceTopmostPulse || trayIsAboveUs)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);

            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                placement.LeftPx,
                placement.TopPx,
                placement.WidthPx,
                placement.HeightPx,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);

            _lastAppliedRects[hwnd] = desired;
            return;
        }

        if (!_lastAppliedRects.TryGetValue(hwnd, out var prev) || !prev.EqualsRect(desired))
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                placement.LeftPx,
                placement.TopPx,
                placement.WidthPx,
                placement.HeightPx,
                NativeMethods.SWP_NOACTIVATE);
            _lastAppliedRects[hwnd] = desired;
        }
    }

    public void ForgetWindow(IntPtr hwnd) => _lastAppliedRects.Remove(hwnd);

    private bool IsFullscreenActiveOnMonitor(IntPtr targetMonitorHandle, PixelRect monitorRect)
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        NativeMethods.GetWindowThreadProcessId(fg, out uint fgPid);
        if (fgPid == _ownProcessId) return false;

        string className = NativeMethods.GetWindowClassName(fg);
        if (IgnoredFullscreenClasses.Contains(className)) return false;

        IntPtr fgMonitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
        if (fgMonitor != targetMonitorHandle) return false;

        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0
                && state == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
            {
                return true;
            }
        }
        catch
        {
        }

        if (!NativeMethods.GetWindowRect(fg, out var fgRect)) return false;

        return fgRect.Left <= monitorRect.Left + 1
               && fgRect.Top <= monitorRect.Top + 1
               && fgRect.Right >= monitorRect.Right - 1
               && fgRect.Bottom >= monitorRect.Bottom - 1;
    }

    private void OnWinEvent(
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

        if (_minimizeEndHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_minimizeEndHook);
            _minimizeEndHook = IntPtr.Zero;
        }
    }
}

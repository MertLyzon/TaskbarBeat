using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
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
    string DeviceName,
    WidgetLayoutStyle EffectiveLayout,
    bool FitsCleanly,
    bool UsedFallbackSide,
    int AvailableZoneWidthPx,
    int TrayReservedWidthPx);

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
    private readonly DispatcherTimer _zOrderSettleTimer;
    private readonly uint _ownProcessId;
    private readonly Dictionary<IntPtr, NativeMethods.RECT> _lastAppliedRects = new();
    private readonly HashSet<IntPtr> _fastPollWindows = new();
    private List<MonitorTaskbarInfo> _cachedTaskbars = [];
    private IntPtr _foregroundHook;
    private IntPtr _switchEndHook;
    private IntPtr _minimizeEndHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;
    private int _zOrderSettleRemaining;
    private bool _cacheDirty = true;
    private bool _disposed;

    public TaskbarPlacement LastPlacement { get; private set; }
    public event EventHandler<TaskbarPlacement>? PlacementUpdated;
    internal TimeSpan CurrentWatchdogIntervalForTest => _watchdogTimer.Interval;

    public TaskbarTracker()
    {
        _ownProcessId = (uint)Environment.ProcessId;

        _watchdogTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _watchdogTimer.Tick += (_, _) => RaiseRefresh();

        _zOrderSettleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(130)
        };
        _zOrderSettleTimer.Tick += (_, _) =>
        {
            RaiseRefresh();
            if (--_zOrderSettleRemaining <= 0)
            {
                _zOrderSettleTimer.Stop();
            }
        };

        SystemEvents.DisplaySettingsChanged += OnSystemDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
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

            _switchEndHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_SWITCHEND,
                NativeMethods.EVENT_SYSTEM_SWITCHEND,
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

    public void InvalidateCache() => _cacheDirty = true;

    public void UpdateWindowPollingState(IntPtr hwnd, bool needsFastPoll)
    {
        if (hwnd == IntPtr.Zero) return;

        if (needsFastPoll)
        {
            _fastPollWindows.Add(hwnd);
        }
        else
        {
            _fastPollWindows.Remove(hwnd);
        }

        UpdateWatchdogInterval();
    }

    private void UpdateWatchdogInterval()
    {
        var desired = _fastPollWindows.Count > 0
            ? TimeSpan.FromMilliseconds(400)
            : TimeSpan.FromMilliseconds(2000);
        if (_watchdogTimer.Interval != desired)
        {
            _watchdogTimer.Interval = desired;
        }
    }

    public static bool IsCursorOverPlacement(TaskbarPlacement placement)
    {
        if (placement.WidthPx <= 0 || placement.HeightPx <= 0) return false;
        if (!NativeMethods.GetCursorPos(out var pt)) return false;

        return pt.X >= placement.LeftPx
               && pt.X <= placement.LeftPx + placement.WidthPx
               && pt.Y >= placement.TopPx
               && pt.Y <= placement.TopPx + placement.HeightPx;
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

    public (SolvedInlineToastLayout Layout, IntPtr TaskbarHwnd) ComputeInlineToastPlacement(AppSettings settings)
    {
        EnsureTaskbarCache();
        if (_cachedTaskbars.Count == 0)
        {
            return (new SolvedInlineToastLayout(0, 0, 0, 0, FitsInline: false, ExpandsRight: true, DpiScale: 1.0), IntPtr.Zero);
        }

        MonitorTaskbarInfo target = _cachedTaskbars.FirstOrDefault(t =>
            !string.IsNullOrWhiteSpace(settings.TargetMonitorDevice)
            && !string.Equals(settings.TargetMonitorDevice, AppSettings.AllMonitorsToken, StringComparison.Ordinal)
            && string.Equals(t.DeviceName, settings.TargetMonitorDevice, StringComparison.OrdinalIgnoreCase))
            ?? _cachedTaskbars.FirstOrDefault(t => t.IsPrimary)
            ?? _cachedTaskbars[0];

        var zone = MeasureTaskbarZones(target);
        bool isHidden = !NativeMethods.IsWindowVisible(target.TaskbarHwnd)
                        || zone.TaskbarRect.Height < 10
                        || zone.TaskbarRect.Top >= target.MonitorRect.Bottom - 2;
        if (isHidden)
        {
            return (new SolvedInlineToastLayout(0, 0, 0, 0, FitsInline: false, ExpandsRight: true, DpiScale: zone.DpiScale), target.TaskbarHwnd);
        }

        return (TaskbarLayoutSolver.SolveInlineToast(zone, settings), target.TaskbarHwnd);
    }

    public TaskbarPlacement ComputePlacementForMonitor(AppSettings settings, string? specificDeviceName)
    {
        EnsureTaskbarCache();

        if (_cachedTaskbars.Count == 0)
        {
            LastPlacement = new TaskbarPlacement(
                0, 0, 248, 38, 1.0,
                IsTaskbarHidden: true,
                IsFullscreenOccluded: false,
                TargetTaskbarHwnd: IntPtr.Zero,
                MonitorWorkRect: new PixelRect(0, 0, 1920, 1040),
                DeviceName: string.Empty,
                EffectiveLayout: settings.WidgetLayout,
                FitsCleanly: false,
                UsedFallbackSide: false,
                AvailableZoneWidthPx: 0,
                TrayReservedWidthPx: 0);
            return LastPlacement;
        }

        MonitorTaskbarInfo target = _cachedTaskbars.FirstOrDefault(t =>
            !string.IsNullOrWhiteSpace(specificDeviceName)
            && !string.Equals(specificDeviceName, AppSettings.AllMonitorsToken, StringComparison.Ordinal)
            && string.Equals(t.DeviceName, specificDeviceName, StringComparison.OrdinalIgnoreCase))
            ?? _cachedTaskbars.FirstOrDefault(t => t.IsPrimary)
            ?? _cachedTaskbars[0];

        // Refresh only this taskbar's live rect & child safe zones (very fast!)
        var zone = MeasureTaskbarZones(target);
        bool isHidden = !NativeMethods.IsWindowVisible(target.TaskbarHwnd)
                        || zone.TaskbarRect.Height < 10
                        || zone.TaskbarRect.Top >= target.MonitorRect.Bottom - 2;

        bool isFullscreen = settings.HideInFullscreen && IsFullscreenActiveOnMonitor(target.MonitorHandle, target.MonitorRect);

        var solved = TaskbarLayoutSolver.Solve(zone, settings);

        var placement = new TaskbarPlacement(
            LeftPx: solved.LeftPx,
            TopPx: solved.TopPx,
            WidthPx: solved.WidthPx,
            HeightPx: solved.HeightPx,
            DpiScale: zone.DpiScale,
            IsTaskbarHidden: isHidden,
            IsFullscreenOccluded: isFullscreen,
            TargetTaskbarHwnd: target.TaskbarHwnd,
            MonitorWorkRect: target.WorkRect,
            DeviceName: target.DeviceName,
            EffectiveLayout: solved.EffectiveLayout,
            FitsCleanly: solved.FitsCleanly,
            UsedFallbackSide: solved.UsedFallbackSide,
            AvailableZoneWidthPx: solved.AvailableZoneWidthPx,
            TrayReservedWidthPx: solved.TrayReservedWidthPx);

        LastPlacement = placement;
        return placement;
    }

    private void EnsureTaskbarCache()
    {
        bool needsRefresh = _cacheDirty || _cachedTaskbars.Count == 0;
        if (!needsRefresh)
        {
            foreach (var tb in _cachedTaskbars)
            {
                if (!NativeMethods.IsWindow(tb.TaskbarHwnd))
                {
                    // Explorer restarted — force fresh HWND discovery
                    needsRefresh = true;
                    _lastAppliedRects.Clear();
                    break;
                }
            }
        }

        if (needsRefresh)
        {
            _cachedTaskbars = EnumerateTaskbars().ToList();
            _cacheDirty = false;
        }
    }

    private static TaskbarZoneSnapshot MeasureTaskbarZones(MonitorTaskbarInfo target)
    {
        PixelRect trayBounds = target.TaskbarRect;
        if (NativeMethods.GetWindowRect(target.TaskbarHwnd, out var liveTray))
        {
            trayBounds = PixelRect.FromNative(liveTray);
        }

        uint dpi = NativeMethods.GetDpiForWindow(target.TaskbarHwnd);
        double dpiScale = dpi > 0 ? dpi / 96.0 : target.DpiScale;

        PixelRect? startRect = null;
        PixelRect? taskListRect = null;
        PixelRect? trayNotifyRect = null;

        NativeMethods.EnumChildWindows(target.TaskbarHwnd, (ch, _) =>
        {
            string cls = NativeMethods.GetWindowClassName(ch);
            if (cls is not ("Start" or "TrayNotifyWnd" or "ReBarWindow32" or "MSTaskSwWClass" or "MSTaskListWClass"))
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(ch, out var cr))
            {
                return true;
            }

            var pr = PixelRect.FromNative(cr);
            if (pr.Width <= 0 || pr.Height <= 0 || pr.Width >= trayBounds.Width)
            {
                return true;
            }

            switch (cls)
            {
                case "Start":
                    startRect = pr;
                    break;
                case "TrayNotifyWnd":
                    trayNotifyRect = pr;
                    break;
                case "ReBarWindow32":
                case "MSTaskSwWClass":
                case "MSTaskListWClass":
                    if (!taskListRect.HasValue || pr.Width > taskListRect.Value.Width)
                    {
                        taskListRect = pr;
                    }
                    break;
            }

            return true;
        }, IntPtr.Zero);

        return new TaskbarZoneSnapshot(
            TaskbarRect: trayBounds,
            StartRect: startRect,
            TaskListRect: taskListRect,
            TrayNotifyRect: trayNotifyRect,
            DpiScale: dpiScale,
            IsSecondary: !target.IsPrimary);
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

    public static Point ComputeTrackToastPosition(
        OsdPosition position,
        TaskbarAlignment alignment,
        double widthDip,
        double heightDip,
        Rect workAreaDip,
        Rect? widgetAnchorDip = null,
        double margin = 12)
    {
        if (position == OsdPosition.TaskbarInline)
        {
            // When inline slot does not fit (e.g. crowded taskbar), fall back cleanly above the widget
            return ComputeTrackToastPosition(OsdPosition.AboveWidget, alignment, widthDip, heightDip, workAreaDip, widgetAnchorDip, margin);
        }

        if (position != OsdPosition.AboveWidget)
        {
            return ComputeOsdPosition(position, widthDip, heightDip, workAreaDip, 16);
        }

        if (widgetAnchorDip is { Width: > 0, Height: > 0 } anchor)
        {
            double rawLeft = alignment == TaskbarAlignment.Right
                ? anchor.Right - widthDip
                : anchor.Left;

            double minLeft = workAreaDip.Left + 8;
            double maxLeft = Math.Max(minLeft, workAreaDip.Right - widthDip - 8);
            double left = Math.Clamp(rawLeft, minLeft, maxLeft);

            double top = Math.Max(workAreaDip.Top + 8, anchor.Top - heightDip - 10);
            return new Point(Math.Round(left), Math.Round(top));
        }

        var fallback = alignment == TaskbarAlignment.Right ? OsdPosition.BottomRight : OsdPosition.BottomLeft;
        return ComputeOsdPosition(fallback, widthDip, heightDip, workAreaDip, margin);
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
        bool needsZOrderFix = forceTopmostPulse || !NativeMethods.HasTopmostStyle(hwnd) || trayIsAboveUs;

        if (needsZOrderFix)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_NOTOPMOST,
                0, 0, 0, 0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);

            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                placement.LeftPx,
                placement.TopPx,
                placement.WidthPx,
                placement.HeightPx,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);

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
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
            _lastAppliedRects[hwnd] = desired;
        }
    }

    public void ForgetWindow(IntPtr hwnd)
    {
        _lastAppliedRects.Remove(hwnd);
        _fastPollWindows.Remove(hwnd);
        UpdateWatchdogInterval();
    }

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

    private void OnSystemDisplayChanged(object? sender, EventArgs e)
    {
        InvalidateCache();
        RaiseRefresh();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            InvalidateCache();
            RaiseRefresh();
        }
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
        if (!_disposed)
        {
            // Catch delayed Shell_TrayWnd Z-order raises after Alt+Tab or taskbar clicks
            _zOrderSettleRemaining = 2;
            _zOrderSettleTimer.Stop();
            _zOrderSettleTimer.Start();
        }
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
        _zOrderSettleTimer.Stop();

        SystemEvents.DisplaySettingsChanged -= OnSystemDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;

        if (_foregroundHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_foregroundHook);
            _foregroundHook = IntPtr.Zero;
        }

        if (_switchEndHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_switchEndHook);
            _switchEndHook = IntPtr.Zero;
        }

        if (_minimizeEndHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_minimizeEndHook);
            _minimizeEndHook = IntPtr.Zero;
        }
    }
}

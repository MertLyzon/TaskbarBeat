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
    int TrayReservedWidthPx,
    double EffectiveScale = 1.0);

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
    private readonly Dictionary<IntPtr, (TaskbarZoneSnapshot Snapshot, long CachedAtTickMs)> _zoneCache = new();
    private readonly HashSet<IntPtr> _fastPollWindows = new();
    private List<MonitorTaskbarInfo> _cachedTaskbars = [];
    private IntPtr _foregroundHook;
    private IntPtr _switchEndHook;
    private IntPtr _minimizeEndHook;
    private IntPtr _cloakHook;
    private NativeMethods.WinEventDelegate? _winEventDelegate;
    private int _zOrderSettleRemaining;
    private bool _cacheDirty = true;
    private string _lastMonitorSignature = string.Empty;
    private long _lastTopologyCheckTickMs;
    private bool _disposed;

    public TaskbarPlacement LastPlacement { get; private set; }
    public event EventHandler<TaskbarPlacement>? PlacementUpdated;
    public event EventHandler? MonitorsChanged;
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
            Interval = TimeSpan.FromMilliseconds(90)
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

            _cloakHook = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_CLOAKED,
                NativeMethods.EVENT_OBJECT_UNCLOAKED,
                IntPtr.Zero,
                _winEventDelegate,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        _watchdogTimer.Start();
    }

    public void InvalidateCache()
    {
        _cacheDirty = true;
        _zoneCache.Clear();
    }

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

    internal static MonitorTaskbarInfo? SelectTargetMonitor(
        IReadOnlyList<MonitorTaskbarInfo> taskbars,
        string? specificDeviceName,
        bool allowPrimaryFallback)
    {
        if (taskbars.Count == 0) return null;

        bool hasSpecific = !string.IsNullOrWhiteSpace(specificDeviceName)
                           && !string.Equals(specificDeviceName, AppSettings.AllMonitorsToken, StringComparison.Ordinal);
        if (hasSpecific)
        {
            var match = taskbars.FirstOrDefault(t =>
                string.Equals(t.DeviceName, specificDeviceName, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
            if (!allowPrimaryFallback) return null;
        }

        return taskbars.FirstOrDefault(t => t.IsPrimary) ?? taskbars[0];
    }

    internal static TaskbarPlacement ComputePlacementFromSnapshotList(
        IReadOnlyList<MonitorTaskbarInfo> taskbars,
        AppSettings settings,
        string? specificDeviceName,
        bool allowPrimaryFallback = true)
    {
        var target = SelectTargetMonitor(taskbars, specificDeviceName, allowPrimaryFallback);
        if (target is null)
        {
            string dev = (!string.IsNullOrWhiteSpace(specificDeviceName)
                          && !string.Equals(specificDeviceName, AppSettings.AllMonitorsToken, StringComparison.Ordinal))
                ? specificDeviceName
                : string.Empty;
            var effectiveMissing = settings.ResolveForMonitor(dev);
            return new TaskbarPlacement(
                0, 0, 248, 38, 1.0,
                IsTaskbarHidden: true,
                IsFullscreenOccluded: false,
                TargetTaskbarHwnd: IntPtr.Zero,
                MonitorWorkRect: new PixelRect(0, 0, 1920, 1040),
                DeviceName: dev,
                EffectiveLayout: effectiveMissing.WidgetLayout,
                FitsCleanly: false,
                UsedFallbackSide: false,
                AvailableZoneWidthPx: 0,
                TrayReservedWidthPx: 0);
        }

        AppSettings effective = settings.ResolveForMonitor(target.DeviceName);
        var zone = new TaskbarZoneSnapshot(
            TaskbarRect: target.TaskbarRect,
            StartRect: null,
            TaskListRect: null,
            TrayNotifyRect: null,
            DpiScale: target.DpiScale,
            IsSecondary: !target.IsPrimary,
            IsTaskbarCentered: ReadWindowsTaskbarCentered(),
            MonitorWidthPx: target.MonitorRect.Width,
            MonitorHeightPx: target.MonitorRect.Height,
            IsLaptop: DisplayProfileResolver.GetHardwareInfo().IsLaptop);
        var solved = TaskbarLayoutSolver.Solve(zone, effective);

        return new TaskbarPlacement(
            LeftPx: solved.LeftPx,
            TopPx: solved.TopPx,
            WidthPx: solved.WidthPx,
            HeightPx: solved.HeightPx,
            DpiScale: zone.DpiScale,
            IsTaskbarHidden: target.IsTaskbarHidden,
            IsFullscreenOccluded: false,
            TargetTaskbarHwnd: target.TaskbarHwnd,
            MonitorWorkRect: target.WorkRect,
            DeviceName: target.DeviceName,
            EffectiveLayout: solved.EffectiveLayout,
            FitsCleanly: solved.FitsCleanly,
            UsedFallbackSide: solved.UsedFallbackSide,
            AvailableZoneWidthPx: solved.AvailableZoneWidthPx,
            TrayReservedWidthPx: solved.TrayReservedWidthPx,
            EffectiveScale: solved.EffectiveScale);
    }

    public TaskbarPlacement ComputePlacementForMonitor(
        AppSettings settings,
        string? specificDeviceName,
        bool allowPrimaryFallback = true)
    {
        EnsureTaskbarCache();

        MonitorTaskbarInfo? target = SelectTargetMonitor(_cachedTaskbars, specificDeviceName, allowPrimaryFallback);
        if (target is null)
        {
            string dev = (!string.IsNullOrWhiteSpace(specificDeviceName)
                          && !string.Equals(specificDeviceName, AppSettings.AllMonitorsToken, StringComparison.Ordinal))
                ? specificDeviceName
                : string.Empty;
            var effectiveMissing = settings.ResolveForMonitor(dev);
            LastPlacement = new TaskbarPlacement(
                0, 0, 248, 38, 1.0,
                IsTaskbarHidden: true,
                IsFullscreenOccluded: false,
                TargetTaskbarHwnd: IntPtr.Zero,
                MonitorWorkRect: new PixelRect(0, 0, 1920, 1040),
                DeviceName: dev,
                EffectiveLayout: effectiveMissing.WidgetLayout,
                FitsCleanly: false,
                UsedFallbackSide: false,
                AvailableZoneWidthPx: 0,
                TrayReservedWidthPx: 0);
            return LastPlacement;
        }

        AppSettings effective = settings.ResolveForMonitor(target.DeviceName);

        // Refresh only this taskbar's live rect & child safe zones (very fast!)
        var zone = MeasureTaskbarZones(target);
        bool isHidden = !NativeMethods.IsWindowVisible(target.TaskbarHwnd)
                        || zone.TaskbarRect.Height < 10
                        || zone.TaskbarRect.Top >= target.MonitorRect.Bottom - 2;

        bool isFullscreen = effective.HideInFullscreen && IsFullscreenActiveOnMonitor(target.MonitorHandle, target.MonitorRect);

        var solved = TaskbarLayoutSolver.Solve(zone, effective);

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
            TrayReservedWidthPx: solved.TrayReservedWidthPx,
            EffectiveScale: solved.EffectiveScale);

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
            _lastTopologyCheckTickMs = Environment.TickCount64;

            string sig = string.Join("|", _cachedTaskbars.Select(t => t.DeviceName));
            if (!string.IsNullOrEmpty(_lastMonitorSignature)
                && !string.Equals(sig, _lastMonitorSignature, StringComparison.OrdinalIgnoreCase))
            {
                _lastMonitorSignature = sig;
                MonitorsChanged?.Invoke(this, EventArgs.Empty);
            }
            else
            {
                _lastMonitorSignature = sig;
            }
        }
    }

    private TaskbarZoneSnapshot MeasureTaskbarZones(MonitorTaskbarInfo target)
    {
        PixelRect trayBounds = target.TaskbarRect;
        if (NativeMethods.GetWindowRect(target.TaskbarHwnd, out var liveTray))
        {
            trayBounds = PixelRect.FromNative(liveTray);
        }

        long nowMs = Environment.TickCount64;
        if (_zoneCache.TryGetValue(target.TaskbarHwnd, out var cached)
            && (nowMs - cached.CachedAtTickMs) < 2000
            && cached.Snapshot.TaskbarRect == trayBounds)
        {
            return cached.Snapshot;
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

        var snapshot = new TaskbarZoneSnapshot(
            TaskbarRect: trayBounds,
            StartRect: startRect,
            TaskListRect: taskListRect,
            TrayNotifyRect: trayNotifyRect,
            DpiScale: dpiScale,
            IsSecondary: !target.IsPrimary,
            IsTaskbarCentered: ReadWindowsTaskbarCentered(),
            MonitorWidthPx: target.MonitorRect.Width,
            MonitorHeightPx: target.MonitorRect.Height,
            IsLaptop: DisplayProfileResolver.GetHardwareInfo().IsLaptop);

        _zoneCache[target.TaskbarHwnd] = (snapshot, nowMs);
        return snapshot;
    }

    private static bool ReadWindowsTaskbarCentered()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", writable: false);
            if (key?.GetValue("TaskbarAl") is int align)
            {
                return align != 0;
            }
        }
        catch
        {
        }

        return true;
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

    public static bool ShouldSuppressBehindTaskbar(bool isAboveTaskbar, bool isShellOverlayForeground, int consecutiveBelowCount)
        => !isAboveTaskbar && (isShellOverlayForeground || consecutiveBelowCount >= 2);

    public bool IsShellOverlayForegroundForTaskbar(IntPtr taskbarHwnd)
    {
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;

        if (taskbarHwnd != IntPtr.Zero)
        {
            IntPtr taskbarMonitor = NativeMethods.MonitorFromWindow(taskbarHwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            IntPtr fgMonitor = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (fgMonitor != taskbarMonitor) return false;
        }

        if (NativeMethods.TryGetWindowBand(fg, out uint band) && band > 1)
        {
            return true;
        }

        string className = NativeMethods.GetWindowClassName(fg);
        return className is "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow";
    }

    public bool ApplyPlacement(IntPtr hwnd, TaskbarPlacement placement, bool forceTopmostPulse = false)
    {
        if (hwnd == IntPtr.Zero) return true;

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
            // Zero-flicker atomic raise first before resorting to a NOTOPMOST pulse.
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                placement.LeftPx,
                placement.TopPx,
                placement.WidthPx,
                placement.HeightPx,
                NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOOWNERZORDER);

            bool aboveNow = placement.TargetTaskbarHwnd == IntPtr.Zero
                            || NativeMethods.IsWindowAbove(hwnd, placement.TargetTaskbarHwnd);

            bool trayInHigherBand = placement.TargetTaskbarHwnd != IntPtr.Zero
                                    && NativeMethods.TryGetWindowBand(hwnd, out uint candBand)
                                    && NativeMethods.TryGetWindowBand(placement.TargetTaskbarHwnd, out uint trayBand)
                                    && trayBand > candBand;

            if (!aboveNow && !trayInHigherBand)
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

                aboveNow = placement.TargetTaskbarHwnd == IntPtr.Zero
                           || NativeMethods.IsWindowAbove(hwnd, placement.TargetTaskbarHwnd);
            }

            _lastAppliedRects[hwnd] = desired;
            return aboveNow;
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

        return true;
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
        if (eventType is NativeMethods.EVENT_OBJECT_CLOAKED or NativeMethods.EVENT_OBJECT_UNCLOAKED
            && (idObject != NativeMethods.OBJID_WINDOW || idChild != 0))
        {
            return;
        }

        RaiseRefresh();
        if (!_disposed)
        {
            // Catch delayed Shell_TrayWnd Z-order raises after Alt+Tab, Start Menu, or taskbar clicks
            _zOrderSettleRemaining = 4;
            _zOrderSettleTimer.Stop();
            _zOrderSettleTimer.Start();
        }
    }

    private void RaiseRefresh()
    {
        if (_disposed) return;

        long nowMs = Environment.TickCount64;
        if (nowMs - _lastTopologyCheckTickMs >= 4000)
        {
            _lastTopologyCheckTickMs = nowMs;
            int liveCount = 0;
            bool anyInvalid = false;
            foreach (var tb in _cachedTaskbars)
            {
                if (!NativeMethods.IsWindow(tb.TaskbarHwnd))
                {
                    anyInvalid = true;
                    break;
                }
            }

            if (!anyInvalid)
            {
                NativeMethods.EnumWindows((hwnd, _) =>
                {
                    string cls = NativeMethods.GetWindowClassName(hwnd);
                    if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
                    {
                        liveCount++;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (anyInvalid || liveCount != _cachedTaskbars.Count)
            {
                _cacheDirty = true;
                _zoneCache.Clear();
                EnsureTaskbarCache();
            }
        }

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

        if (_cloakHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWinEvent(_cloakHook);
            _cloakHook = IntPtr.Zero;
        }
    }
}

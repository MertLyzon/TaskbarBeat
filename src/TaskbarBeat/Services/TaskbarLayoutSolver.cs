using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed record TaskbarZoneSnapshot(
    PixelRect TaskbarRect,
    PixelRect? StartRect,
    PixelRect? TaskListRect,
    PixelRect? TrayNotifyRect,
    double DpiScale,
    bool IsSecondary,
    bool IsTaskbarCentered = true,
    int MonitorWidthPx = 0,
    int MonitorHeightPx = 0,
    bool IsLaptop = false);

public readonly record struct SolvedWidgetLayout(
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    WidgetLayoutStyle EffectiveLayout,
    bool FitsCleanly,
    bool UsedFallbackSide,
    int AvailableZoneWidthPx,
    int TrayReservedWidthPx,
    double EffectiveScale = 1.0);

/// <summary>
/// Pure geometry solver that places the widget strictly inside unoccupied taskbar safe zones,
/// guaranteeing zero overlap with the system tray (TrayNotifyWnd), Start button, and app icons.
/// </summary>
public static class TaskbarLayoutSolver
{
    public static SolvedWidgetLayout Solve(TaskbarZoneSnapshot zone, AppSettings settings)
    {
        double dpi = zone.DpiScale > 0 ? zone.DpiScale : 1.0;
        int taskbarHeight = Math.Max(24, zone.TaskbarRect.Height);
        int gapPx = (int)Math.Round(8 * dpi);
        int edgePadPx = (int)Math.Round(4 * dpi);
        int userOffsetPx = (int)Math.Round(settings.LeftOffsetPx * dpi);

        // 1. Compute real reserved width for system tray / secondary clock
        int rightSafeEdge;
        int trayReservedPx;
        if (zone.TrayNotifyRect.HasValue && zone.TrayNotifyRect.Value.Width > 0 && zone.TrayNotifyRect.Value.Left > zone.TaskbarRect.Left)
        {
            rightSafeEdge = zone.TrayNotifyRect.Value.Left - gapPx;
            trayReservedPx = Math.Max(0, zone.TaskbarRect.Right - zone.TrayNotifyRect.Value.Left);
        }
        else if (zone.IsSecondary)
        {
            // Windows 11 secondary taskbar renders its clock outside child HWND bounds
            trayReservedPx = (int)Math.Round(116 * dpi);
            rightSafeEdge = zone.TaskbarRect.Right - trayReservedPx - gapPx;
        }
        else
        {
            trayReservedPx = (int)Math.Round(240 * dpi);
            rightSafeEdge = zone.TaskbarRect.Right - trayReservedPx - gapPx;
        }

        // 2. Determine occupied app-icon / Start block
        int? centerLeft = null;
        int? centerRight = null;

        if (zone.StartRect.HasValue && zone.StartRect.Value.Width > 0)
        {
            centerLeft = zone.StartRect.Value.Left;
            centerRight = zone.StartRect.Value.Right;
        }

        if (zone.TaskListRect.HasValue && zone.TaskListRect.Value.Width > 0)
        {
            centerLeft = centerLeft.HasValue
                ? Math.Min(centerLeft.Value, zone.TaskListRect.Value.Left)
                : zone.TaskListRect.Value.Left;
            centerRight = centerRight.HasValue
                ? Math.Max(centerRight.Value, zone.TaskListRect.Value.Right)
                : zone.TaskListRect.Value.Right;
        }

        // Detect Windows 11's uninitialized full-span legacy container on secondary taskbars
        // (Start flush at left edge + MSTaskListWClass stretching all the way to TaskbarRect.Right).
        int fullSpanTolerance = (int)Math.Round(10 * dpi);
        bool isBogusFullSpan = centerLeft.HasValue
                               && centerRight.HasValue
                               && centerLeft.Value <= zone.TaskbarRect.Left + fullSpanTolerance
                               && centerRight.Value >= zone.TaskbarRect.Right - fullSpanTolerance;

        if (isBogusFullSpan)
        {
            int taskbarW = Math.Max(0, zone.TaskbarRect.Width);
            if (zone.IsTaskbarCentered)
            {
                // Reserve a conservative centered Start+Apps band so left/right widgets sit cleanly in open Win11 space
                int reservedCenter = Math.Min((int)Math.Round(taskbarW * 0.36), (int)Math.Round(560 * dpi));
                int mid = zone.TaskbarRect.Left + (taskbarW / 2);
                centerLeft = mid - (reservedCenter / 2);
                centerRight = mid + (reservedCenter / 2);
            }
            else
            {
                // Left-aligned taskbar: reserve left Start+Apps strip so Left alignment flips cleanly to Right safe zone
                int reservedLeft = Math.Min((int)Math.Round(taskbarW * 0.45), (int)Math.Round(640 * dpi));
                centerLeft = zone.TaskbarRect.Left;
                centerRight = zone.TaskbarRect.Left + reservedLeft;
            }
        }

        // 3. Compute Left and Right safe zones
        int leftZoneStart = zone.TaskbarRect.Left + edgePadPx;
        int leftZoneEnd = centerLeft.HasValue ? centerLeft.Value - gapPx : rightSafeEdge;
        int leftZoneWidth = Math.Max(0, leftZoneEnd - leftZoneStart);

        int rightZoneStart = centerRight.HasValue ? centerRight.Value + gapPx : leftZoneStart;
        int rightZoneEnd = Math.Max(rightZoneStart, rightSafeEdge);
        int rightZoneWidth = Math.Max(0, rightZoneEnd - rightZoneStart);

        int monW = zone.MonitorWidthPx > 0 ? zone.MonitorWidthPx : zone.TaskbarRect.Width;
        int monH = zone.MonitorHeightPx > 0 ? zone.MonitorHeightPx : (int)Math.Round(monW * 9.0 / 16.0);
        var rec = DisplayProfileResolver.Recommend(monW, monH, taskbarHeight, dpi, zone.IsLaptop);
        double effectiveScale = DisplayProfileResolver.ResolveEffectiveScale(settings, rec);
        double effectiveWidthDip = DisplayProfileResolver.ResolveEffectiveWidthDip(settings, rec);

        int artOnlyPx = (int)Math.Round(42 * effectiveScale * dpi);
        int minTextWidthPx = (int)Math.Round(136 * effectiveScale * dpi);

        // 4. Pick side (auto-flip from Left to Right if user has Windows taskbar icons left-aligned!)
        bool useRight = settings.Alignment == TaskbarAlignment.Right;
        bool usedFallback = false;

        if (!useRight && centerLeft.HasValue && leftZoneWidth < artOnlyPx && rightZoneWidth >= artOnlyPx)
        {
            useRight = true;
            usedFallback = true;
        }
        else if (useRight && centerRight.HasValue && rightZoneWidth < artOnlyPx && leftZoneWidth >= artOnlyPx)
        {
            useRight = false;
            usedFallback = true;
        }

        int zoneStart = useRight ? rightZoneStart : leftZoneStart;
        int zoneEnd = useRight ? rightZoneEnd : leftZoneEnd;
        int availableWidth = Math.Max(0, zoneEnd - zoneStart);

        // 5. Adapt layout cleanly if taskbar is crowded
        WidgetLayoutStyle effectiveLayout = settings.WidgetLayout;
        int desiredWidth = effectiveLayout == WidgetLayoutStyle.ArtOnly
            ? artOnlyPx
            : (int)Math.Round(effectiveWidthDip * dpi);

        bool fitsCleanly = true;
        int finalWidth = desiredWidth;

        if (availableWidth < artOnlyPx)
        {
            fitsCleanly = false;
            finalWidth = Math.Max(1, availableWidth);
        }
        else if (desiredWidth > availableWidth)
        {
            if (availableWidth >= minTextWidthPx && effectiveLayout != WidgetLayoutStyle.ArtOnly)
            {
                finalWidth = availableWidth;
            }
            else
            {
                effectiveLayout = WidgetLayoutStyle.ArtOnly;
                finalWidth = Math.Min(artOnlyPx, availableWidth);
            }
        }

        // 6. Position strictly inside [zoneStart, zoneEnd - finalWidth]
        int maxLeft = Math.Max(zoneStart, zoneEnd - finalWidth);
        int rawLeft = useRight
            ? zoneEnd - userOffsetPx - finalWidth
            : zoneStart + userOffsetPx;
        int finalLeft = Math.Clamp(rawLeft, zoneStart, maxLeft);

        // 7. Native Windows 11 vertical proportion (matches taskbar button hover pill height)
        int vPad = settings.WidgetStyle == TaskbarWidgetStyle.Seamless
            ? (int)Math.Round(8 * dpi)
            : (int)Math.Round(10 * dpi);
        int widgetHeight = Math.Clamp(taskbarHeight - vPad, 24, Math.Max(24, taskbarHeight - 2));
        int finalTop = zone.TaskbarRect.Top
                       + ((taskbarHeight - widgetHeight) / 2)
                       + (int)Math.Round(settings.VerticalOffsetPx * dpi);

        return new SolvedWidgetLayout(
            LeftPx: finalLeft,
            TopPx: finalTop,
            WidthPx: finalWidth,
            HeightPx: widgetHeight,
            EffectiveLayout: effectiveLayout,
            FitsCleanly: fitsCleanly,
            UsedFallbackSide: usedFallback,
            AvailableZoneWidthPx: availableWidth,
            TrayReservedWidthPx: trayReservedPx,
            EffectiveScale: effectiveScale);
    }
}

using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed record TaskbarZoneSnapshot(
    PixelRect TaskbarRect,
    PixelRect? StartRect,
    PixelRect? TaskListRect,
    PixelRect? TrayNotifyRect,
    double DpiScale,
    bool IsSecondary);

public readonly record struct SolvedWidgetLayout(
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    WidgetLayoutStyle EffectiveLayout,
    bool FitsCleanly,
    bool UsedFallbackSide,
    int AvailableZoneWidthPx,
    int TrayReservedWidthPx);

public readonly record struct SolvedInlineToastLayout(
    int LeftPx,
    int TopPx,
    int WidthPx,
    int HeightPx,
    bool FitsInline,
    bool PlacedOnRightSide,
    double DpiScale);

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

        // 3. Compute Left and Right safe zones
        int leftZoneStart = zone.TaskbarRect.Left + edgePadPx;
        int leftZoneEnd = centerLeft.HasValue ? centerLeft.Value - gapPx : rightSafeEdge;
        int leftZoneWidth = Math.Max(0, leftZoneEnd - leftZoneStart);

        int rightZoneStart = centerRight.HasValue ? centerRight.Value + gapPx : leftZoneStart;
        int rightZoneEnd = Math.Max(rightZoneStart, rightSafeEdge);
        int rightZoneWidth = Math.Max(0, rightZoneEnd - rightZoneStart);

        int artOnlyPx = (int)Math.Round(44 * dpi);
        int minTextWidthPx = (int)Math.Round(140 * dpi);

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
            : (int)Math.Round(settings.WidgetWidth * dpi);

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
            TrayReservedWidthPx: trayReservedPx);
    }

    /// <summary>
    /// Computes an unoccupied inline taskbar capsule slot (defaulting to the right empty taskbar zone
    /// between app icons and the system tray, or flipping to the left empty zone if the widget itself
    /// is docked on the right), guaranteeing zero overlap with app icons, system tray, and extensions.
    /// </summary>
    public static SolvedInlineToastLayout SolveInlineToast(TaskbarZoneSnapshot zone, AppSettings settings)
    {
        double dpi = zone.DpiScale > 0 ? zone.DpiScale : 1.0;
        int taskbarHeight = Math.Max(24, zone.TaskbarRect.Height);
        int gapPx = (int)Math.Round(12 * dpi);
        int edgePadPx = (int)Math.Round(8 * dpi);
        int desiredWidthPx = (int)Math.Round(308 * dpi);
        int minWidthPx = (int)Math.Round(180 * dpi);

        // 1. Safe right boundary (strictly clear of TrayNotifyWnd / tray extensions / secondary clock)
        int rightSafeEdge;
        if (zone.TrayNotifyRect.HasValue && zone.TrayNotifyRect.Value.Width > 0 && zone.TrayNotifyRect.Value.Left > zone.TaskbarRect.Left)
        {
            rightSafeEdge = zone.TrayNotifyRect.Value.Left - gapPx;
        }
        else if (zone.IsSecondary)
        {
            rightSafeEdge = zone.TaskbarRect.Right - (int)Math.Round(120 * dpi) - gapPx;
        }
        else
        {
            rightSafeEdge = zone.TaskbarRect.Right - (int)Math.Round(260 * dpi) - gapPx;
        }

        // 2. Occupied Start / app-icon region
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

        int leftZoneStart = zone.TaskbarRect.Left + edgePadPx;
        int leftZoneEnd = centerLeft.HasValue ? centerLeft.Value - gapPx : rightSafeEdge;
        int leftZoneWidth = Math.Max(0, leftZoneEnd - leftZoneStart);

        int rightZoneStart = centerRight.HasValue ? centerRight.Value + gapPx : leftZoneStart;
        int rightZoneEnd = Math.Max(rightZoneStart, rightSafeEdge);
        int rightZoneWidth = Math.Max(0, rightZoneEnd - rightZoneStart);

        // Determine where the widget itself actually lives so we never overlap it
        var widgetLayout = Solve(zone, settings);
        bool widgetOnRight = !settings.IsFloatingMode
                             && widgetLayout.FitsCleanly
                             && (widgetLayout.LeftPx + widgetLayout.WidthPx / 2) > (zone.TaskbarRect.Left + zone.TaskbarRect.Width / 2);

        // Prefer the empty right taskbar zone; if the widget occupies the right side, prefer the empty left zone.
        bool placeOnRight = !widgetOnRight;
        int zoneStart;
        int zoneEnd;
        int avail;

        if (placeOnRight && rightZoneWidth >= minWidthPx)
        {
            zoneStart = rightZoneStart;
            zoneEnd = rightZoneEnd;
            avail = rightZoneWidth;
        }
        else if (!placeOnRight && leftZoneWidth >= minWidthPx)
        {
            zoneStart = leftZoneStart;
            zoneEnd = leftZoneEnd;
            avail = leftZoneWidth;
        }
        else if (widgetOnRight && rightZoneWidth >= widgetLayout.WidthPx + gapPx + minWidthPx)
        {
            // Left taskbar icons (e.g. Win11 left-aligned Start): share the wide right safe zone to the left of the widget
            placeOnRight = true;
            zoneStart = rightZoneStart;
            zoneEnd = Math.Max(zoneStart, widgetLayout.LeftPx - gapPx);
            avail = Math.Max(0, zoneEnd - zoneStart);
        }
        else
        {
            return new SolvedInlineToastLayout(0, 0, 0, 0, FitsInline: false, PlacedOnRightSide: placeOnRight, DpiScale: dpi);
        }

        if (avail < minWidthPx)
        {
            return new SolvedInlineToastLayout(0, 0, 0, 0, FitsInline: false, PlacedOnRightSide: placeOnRight, DpiScale: dpi);
        }

        int widthPx = Math.Min(desiredWidthPx, avail);
        int leftPx = placeOnRight
            ? Math.Clamp(zoneEnd - widthPx, zoneStart, Math.Max(zoneStart, zoneEnd - widthPx))
            : Math.Clamp(zoneStart, zoneStart, Math.Max(zoneStart, zoneEnd - widthPx));

        int heightPx = Math.Clamp(taskbarHeight - (int)Math.Round(8 * dpi), 30, Math.Max(30, taskbarHeight - 4));
        int topPx = zone.TaskbarRect.Top + (taskbarHeight - heightPx) / 2;

        return new SolvedInlineToastLayout(
            LeftPx: leftPx,
            TopPx: topPx,
            WidthPx: widthPx,
            HeightPx: heightPx,
            FitsInline: true,
            PlacedOnRightSide: placeOnRight,
            DpiScale: dpi);
    }
}

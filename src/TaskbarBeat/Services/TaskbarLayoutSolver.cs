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
    bool ExpandsRight,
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
    /// Computes an unoccupied inline taskbar capsule slot expanding smoothly outward from the widget
    /// toward the center of the taskbar:
    /// - Left-aligned widget -> opens immediately to the RIGHT of the widget, strictly left of the Windows Start button.
    /// - Right-aligned widget -> opens immediately to the LEFT of the widget, strictly right of centered app icons.
    /// Falls back to the opposite empty taskbar zone if the widget's side is too tight, guaranteeing zero overlap
    /// with the widget, Start/app icons, system tray, and third-party taskbar extensions.
    /// </summary>
    public static SolvedInlineToastLayout SolveInlineToast(TaskbarZoneSnapshot zone, AppSettings settings)
    {
        double dpi = zone.DpiScale > 0 ? zone.DpiScale : 1.0;
        int taskbarHeight = Math.Max(24, zone.TaskbarRect.Height);
        int widgetGapPx = (int)Math.Round(8 * dpi);
        int safeGapPx = (int)Math.Round(12 * dpi);
        int edgePadPx = (int)Math.Round(8 * dpi);
        int desiredWidthPx = (int)Math.Round(308 * dpi);
        int minWidthPx = (int)Math.Round(180 * dpi);

        // 1. Safe right boundary (strictly clear of TrayNotifyWnd / tray extensions / secondary clock)
        int rightSafeEdge;
        if (zone.TrayNotifyRect.HasValue && zone.TrayNotifyRect.Value.Width > 0 && zone.TrayNotifyRect.Value.Left > zone.TaskbarRect.Left)
        {
            rightSafeEdge = zone.TrayNotifyRect.Value.Left - safeGapPx;
        }
        else if (zone.IsSecondary)
        {
            rightSafeEdge = zone.TaskbarRect.Right - (int)Math.Round(120 * dpi) - safeGapPx;
        }
        else
        {
            rightSafeEdge = zone.TaskbarRect.Right - (int)Math.Round(260 * dpi) - safeGapPx;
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
        int leftZoneEnd = centerLeft.HasValue ? centerLeft.Value - safeGapPx : rightSafeEdge;
        int leftZoneWidth = Math.Max(0, leftZoneEnd - leftZoneStart);

        int rightZoneStart = centerRight.HasValue ? centerRight.Value + safeGapPx : leftZoneStart;
        int rightZoneEnd = Math.Max(rightZoneStart, rightSafeEdge);
        int rightZoneWidth = Math.Max(0, rightZoneEnd - rightZoneStart);

        // 3. Locate the widget so the inline toast expands cleanly beside it without ever overlapping it
        var widgetLayout = Solve(zone, settings);
        bool hasDockedWidget = !settings.IsFloatingMode && widgetLayout.FitsCleanly;
        bool widgetOnRight = hasDockedWidget
            ? (widgetLayout.LeftPx + widgetLayout.WidthPx / 2) > (zone.TaskbarRect.Left + zone.TaskbarRect.Width / 2)
            : settings.Alignment == TaskbarAlignment.Right;

        // Primary slot: right beside the widget, expanding inward toward center
        int adjStart;
        int adjEnd;
        bool expandsRight;

        if (!widgetOnRight)
        {
            // Widget is on the LEFT -> open to the RIGHT of the widget, strictly left of Start button
            expandsRight = true;
            adjStart = hasDockedWidget
                ? Math.Max(leftZoneStart, widgetLayout.LeftPx + widgetLayout.WidthPx + widgetGapPx)
                : leftZoneStart;
            adjEnd = leftZoneEnd;
        }
        else
        {
            // Widget is on the RIGHT -> open to the LEFT of the widget, strictly right of app icons
            expandsRight = false;
            adjStart = rightZoneStart;
            adjEnd = hasDockedWidget
                ? Math.Min(rightZoneEnd, widgetLayout.LeftPx - widgetGapPx)
                : rightZoneEnd;
        }

        int avail = Math.Max(0, adjEnd - adjStart);
        int chosenStart = adjStart;
        int chosenEnd = adjEnd;

        // Fallback to the opposite empty taskbar zone if the widget's own side is crowded
        if (avail < minWidthPx)
        {
            if (!widgetOnRight && rightZoneWidth >= minWidthPx)
            {
                expandsRight = false;
                chosenStart = rightZoneStart;
                chosenEnd = rightZoneEnd;
                avail = rightZoneWidth;
            }
            else if (widgetOnRight && leftZoneWidth >= minWidthPx)
            {
                expandsRight = true;
                chosenStart = leftZoneStart;
                chosenEnd = leftZoneEnd;
                avail = leftZoneWidth;
            }
            else
            {
                return new SolvedInlineToastLayout(0, 0, 0, 0, FitsInline: false, ExpandsRight: expandsRight, DpiScale: dpi);
            }
        }

        int widthPx = Math.Min(desiredWidthPx, avail);
        int leftPx = expandsRight
            ? Math.Clamp(chosenStart, chosenStart, Math.Max(chosenStart, chosenEnd - widthPx))
            : Math.Clamp(chosenEnd - widthPx, chosenStart, Math.Max(chosenStart, chosenEnd - widthPx));

        int heightPx = Math.Clamp(taskbarHeight - (int)Math.Round(8 * dpi), 30, Math.Max(30, taskbarHeight - 4));
        int topPx = zone.TaskbarRect.Top + (taskbarHeight - heightPx) / 2;

        return new SolvedInlineToastLayout(
            LeftPx: leftPx,
            TopPx: topPx,
            WidthPx: widthPx,
            HeightPx: heightPx,
            FitsInline: true,
            ExpandsRight: expandsRight,
            DpiScale: dpi);
    }
}

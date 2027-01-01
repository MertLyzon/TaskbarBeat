using Microsoft.Win32;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public enum DisplayClass
{
    CompactLaptop,
    StandardLaptop,
    FullHdDesktop,
    QhdHiDpiDesktop,
    UltrawideOr4K
}

public sealed record HardwareDeviceInfo(string Manufacturer, string Model, bool IsLaptop)
{
    public string FormatShortName(AppLanguage language)
    {
        bool tr = language == AppLanguage.Turkish;
        string mfr = DisplayProfileResolver.NormalizeManufacturer(Manufacturer);
        string mdl = DisplayProfileResolver.CleanModel(Model);

        if (!string.IsNullOrEmpty(mfr) && !string.IsNullOrEmpty(mdl))
        {
            return mdl.StartsWith(mfr, StringComparison.OrdinalIgnoreCase)
                ? mdl
                : $"{mfr} {mdl}";
        }

        if (!string.IsNullOrEmpty(mfr))
        {
            return IsLaptop
                ? (tr ? $"{mfr} Dizüstü" : $"{mfr} Laptop")
                : $"{mfr} PC";
        }

        return IsLaptop
            ? (tr ? "Dizüstü" : "Laptop")
            : (tr ? "Masaüstü" : "Desktop");
    }
}

public readonly record struct DisplayScalingRecommendation(
    DisplayClass DisplayClass,
    double WidgetScale,
    double MaxSafeScaleForTaskbar,
    double RecommendedWidthDip,
    int RecommendedLeftOffsetDip,
    int LogicalWidthDip,
    int LogicalHeightDip,
    int DpiPercent);

public static class DisplayProfileResolver
{
    private static readonly object CacheLock = new();
    private static HardwareDeviceInfo? _cachedHardwareInfo;

    public static HardwareDeviceInfo GetHardwareInfo()
    {
        lock (CacheLock)
        {
            return _cachedHardwareInfo ??= DetectHardwareInfo();
        }
    }

    public static HardwareDeviceInfo DetectHardwareInfo()
    {
        string manufacturer = string.Empty;
        string model = string.Empty;

        try
        {
            using var biosKey = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", writable: false);
            if (biosKey is not null)
            {
                manufacturer = biosKey.GetValue("SystemManufacturer")?.ToString()?.Trim() ?? string.Empty;
                model = biosKey.GetValue("SystemProductName")?.ToString()?.Trim() ?? string.Empty;
            }
        }
        catch
        {
            // Registry read can fail on restricted environments; stay safe with empty strings.
        }

        bool isLaptop = false;
        try
        {
            if (NativeMethods.GetSystemPowerStatus(out var power))
            {
                // Bit 7 (128) = no system battery; 255 = unknown status
                isLaptop = (power.BatteryFlag & 128) == 0 && power.BatteryFlag != 255;
            }
        }
        catch
        {
            isLaptop = false;
        }

        return new HardwareDeviceInfo(
            NormalizeManufacturer(manufacturer),
            CleanModel(model),
            isLaptop);
    }

    public static string NormalizeManufacturer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        if (IsGenericPlaceholder(trimmed)) return string.Empty;

        string lower = trimmed.ToLowerInvariant();
        if (lower.Contains("asustek") || lower.Contains("asus")) return "ASUS";
        if (lower.Contains("lenovo")) return "Lenovo";
        if (lower.Contains("hewlett-packard") || lower.StartsWith("hp ", StringComparison.Ordinal) || lower == "hp") return "HP";
        if (lower.Contains("dell")) return "Dell";
        if (lower.Contains("micro-star") || lower == "msi" || lower.StartsWith("msi ", StringComparison.Ordinal)) return "MSI";
        if (lower.Contains("acer")) return "Acer";
        if (lower.Contains("microsoft")) return "Microsoft";
        if (lower.Contains("apple")) return "Apple";
        if (lower.Contains("gigabyte")) return "Gigabyte";
        if (lower.Contains("huawei")) return "Huawei";
        if (lower.Contains("xiaomi")) return "Xiaomi";
        if (lower.Contains("razer")) return "Razer";
        if (lower.Contains("samsung")) return "Samsung";
        if (lower.Contains("toshiba") || lower.Contains("dynabook")) return "Dynabook";
        if (lower.Contains("monster")) return "Monster";
        if (lower.Contains("casper")) return "Casper";
        return trimmed;
    }

    public static string CleanModel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string trimmed = raw.Trim();
        return IsGenericPlaceholder(trimmed) ? string.Empty : trimmed;
    }

    private static bool IsGenericPlaceholder(string value)
    {
        string lower = value.ToLowerInvariant();
        return lower is "to be filled by o.e.m."
            or "system product name"
            or "system manufacturer"
            or "default string"
            or "not specified"
            or "unknown"
            or "none"
            or "invalid"
            or "oem"
            or "all series"
            or "x64-based pc";
    }

    public static DisplayScalingRecommendation Recommend(
        int monitorWidthPx,
        int monitorHeightPx,
        int taskbarHeightPx,
        double dpiScale,
        bool isLaptop)
    {
        double dpi = dpiScale > 0 ? dpiScale : 1.0;
        int safeW = Math.Max(640, monitorWidthPx);
        int safeH = Math.Max(480, monitorHeightPx);
        int logW = (int)Math.Round(safeW / dpi);
        int logH = (int)Math.Round(safeH / dpi);
        int dpiPct = (int)Math.Round(dpi * 100.0);

        double taskbarDip = Math.Max(28.0, taskbarHeightPx / dpi);
        double maxSafeScale = Math.Round(Math.Clamp((taskbarDip - 8.0) / 32.0, 0.80, 1.30), 2);

        DisplayClass cls;
        double rawScale;
        double widthDip;
        int offsetDip;

        if (logW <= 1366)
        {
            cls = DisplayClass.CompactLaptop;
            rawScale = 0.88;
            widthDip = 224;
            offsetDip = 8;
        }
        else if ((isLaptop && logW <= 1720) || (!isLaptop && logW <= 1600))
        {
            cls = DisplayClass.StandardLaptop;
            rawScale = 0.92;
            widthDip = 244;
            offsetDip = 10;
        }
        else if (logW <= 2048)
        {
            cls = DisplayClass.FullHdDesktop;
            if (dpi >= 1.20)
            {
                rawScale = 0.96;
                widthDip = 244;
            }
            else
            {
                rawScale = 1.00;
                widthDip = 248;
            }
            offsetDip = 10;
        }
        else if (logW <= 2800)
        {
            cls = DisplayClass.QhdHiDpiDesktop;
            rawScale = 1.00;
            widthDip = 248;
            offsetDip = 12;
        }
        else
        {
            cls = DisplayClass.UltrawideOr4K;
            rawScale = 1.06;
            widthDip = 284;
            offsetDip = 14;
        }

        double clampedScale = Math.Round(Math.Clamp(Math.Min(rawScale, maxSafeScale), 0.80, 1.30), 2);
        return new DisplayScalingRecommendation(
            DisplayClass: cls,
            WidgetScale: clampedScale,
            MaxSafeScaleForTaskbar: maxSafeScale,
            RecommendedWidthDip: widthDip,
            RecommendedLeftOffsetDip: offsetDip,
            LogicalWidthDip: logW,
            LogicalHeightDip: logH,
            DpiPercent: dpiPct);
    }

    public static double ResolveEffectiveScale(AppSettings settings, DisplayScalingRecommendation rec)
    {
        double desired = settings.AutoAdaptDisplayScale
            ? rec.WidgetScale
            : Math.Clamp(settings.WidgetScale, 0.80, 1.30);
        return Math.Round(Math.Clamp(desired, 0.80, Math.Max(0.85, rec.MaxSafeScaleForTaskbar)), 2);
    }

    public static double ResolveEffectiveWidthDip(AppSettings settings, DisplayScalingRecommendation rec)
    {
        if (settings.AutoAdaptDisplayScale)
        {
            return Math.Clamp(Math.Round(settings.WidgetWidth * (rec.RecommendedWidthDip / 248.0)), 160, 380);
        }
        return Math.Clamp(settings.WidgetWidth, 180, 380);
    }

    public static string FormatBannerText(
        HardwareDeviceInfo hw,
        MonitorTaskbarInfo? monitor,
        DisplayScalingRecommendation rec,
        double activeScale,
        bool isAuto,
        AppLanguage language)
    {
        bool tr = language == AppLanguage.Turkish;
        string device = hw.FormatShortName(language);
        string res = monitor is not null
            ? $"{monitor.MonitorRect.Width}×{monitor.MonitorRect.Height}"
            : $"{rec.LogicalWidthDip}×{rec.LogicalHeightDip}";
        int scalePct = (int)Math.Round(activeScale * 100.0);
        string modeLabel = isAuto
            ? (tr ? $"Otomatik {scalePct}%" : $"Auto {scalePct}%")
            : (tr ? $"Özel {scalePct}%" : $"Manual {scalePct}%");

        return tr
            ? $"{device} • {res} • %{rec.DpiPercent} DPI ({rec.LogicalWidthDip}×{rec.LogicalHeightDip}) • Ölçek: {modeLabel}"
            : $"{device} • {res} • {rec.DpiPercent}% DPI ({rec.LogicalWidthDip}×{rec.LogicalHeightDip}) • Scale: {modeLabel}";
    }
}

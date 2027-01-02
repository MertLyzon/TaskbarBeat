using System.Text.Json.Serialization;

namespace TaskbarBeat.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ControlDisplayMode
{
    OnHover,
    AlwaysVisible,
    Minimal
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IdleBehavior
{
    AutoHide,
    ShowPaused,
    ShowPlaceholder
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ThemePreference
{
    Auto,
    Dark,
    Light
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AccentColorMode
{
    System,
    Fixed,
    AlbumArt
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum AppLanguage
{
    Turkish,
    English
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaskbarAlignment
{
    Left,
    Right
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum OsdPosition
{
    TopLeft,
    TopCenter,
    TopRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VisualizerStyle
{
    Bars,
    Mirror,
    SubtleGlow
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaskbarWidgetStyle
{
    Seamless,
    GlassPill,
    SolidCard
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum WidgetLayoutStyle
{
    Standard,
    CompactSingleLine,
    ArtOnly
}

public sealed class MonitorWidgetProfile
{
    public bool Enabled { get; set; } = true;
    public TaskbarAlignment Alignment { get; set; } = TaskbarAlignment.Left;
    public TaskbarWidgetStyle WidgetStyle { get; set; } = TaskbarWidgetStyle.Seamless;
    public WidgetLayoutStyle WidgetLayout { get; set; } = WidgetLayoutStyle.Standard;
    public ControlDisplayMode ControlMode { get; set; } = ControlDisplayMode.OnHover;
    public double WidgetWidth { get; set; } = 248;
    public int LeftOffsetPx { get; set; } = 12;
    public int VerticalOffsetPx { get; set; } = 0;
    public bool AutoAdaptDisplayScale { get; set; } = true;
    public double WidgetScale { get; set; } = 1.0;

    public MonitorWidgetProfile Clone() => new()
    {
        Enabled = Enabled,
        Alignment = Alignment,
        WidgetStyle = WidgetStyle,
        WidgetLayout = WidgetLayout,
        ControlMode = ControlMode,
        WidgetWidth = WidgetWidth,
        LeftOffsetPx = LeftOffsetPx,
        VerticalOffsetPx = VerticalOffsetPx,
        AutoAdaptDisplayScale = AutoAdaptDisplayScale,
        WidgetScale = WidgetScale
    };

    public void Clamp()
    {
        WidgetWidth = Math.Clamp(WidgetWidth, 180, 380);
        LeftOffsetPx = Math.Clamp(LeftOffsetPx, 0, 400);
        VerticalOffsetPx = Math.Clamp(VerticalOffsetPx, -8, 8);
        WidgetScale = Math.Clamp(WidgetScale, 0.80, 1.30);
    }

    public static MonitorWidgetProfile FromGlobal(AppSettings s) => new()
    {
        Enabled = true,
        Alignment = s.Alignment,
        WidgetStyle = s.WidgetStyle,
        WidgetLayout = s.WidgetLayout,
        ControlMode = s.ControlMode,
        WidgetWidth = s.WidgetWidth,
        LeftOffsetPx = s.LeftOffsetPx,
        VerticalOffsetPx = s.VerticalOffsetPx,
        AutoAdaptDisplayScale = s.AutoAdaptDisplayScale,
        WidgetScale = s.WidgetScale
    };
}

public sealed class AppSettings
{
    public const string AllMonitorsToken = "__ALL__";

    // General & appearance
    public ControlDisplayMode ControlMode { get; set; } = ControlDisplayMode.OnHover;
    public IdleBehavior IdleMode { get; set; } = IdleBehavior.AutoHide;
    public ThemePreference Theme { get; set; } = ThemePreference.Auto;
    public AccentColorMode AccentMode { get; set; } = AccentColorMode.System;
    public string CustomAccentHex { get; set; } = "#1DB954";
    public AppLanguage Language { get; set; } = AppLanguage.Turkish;

    // Taskbar widget layout & monitor
    public string TargetMonitorDevice { get; set; } = string.Empty;
    public TaskbarAlignment Alignment { get; set; } = TaskbarAlignment.Left;
    public TaskbarWidgetStyle WidgetStyle { get; set; } = TaskbarWidgetStyle.Seamless;
    public WidgetLayoutStyle WidgetLayout { get; set; } = WidgetLayoutStyle.Standard;
    public int AutoHideDelaySeconds { get; set; } = 5;
    public double WidgetWidth { get; set; } = 248;
    public int LeftOffsetPx { get; set; } = 12;
    public int VerticalOffsetPx { get; set; } = 0;
    public bool AutoAdaptDisplayScale { get; set; } = true;
    public double WidgetScale { get; set; } = 1.0;

    // Media Flyout & Floating Mode
    public bool IsFloatingMode { get; set; } = false;
    public bool IsCompactFloating { get; set; } = false;
    public double? FloatingLeft { get; set; } = null;
    public double? FloatingTop { get; set; } = null;
    public double FloatingOpacity { get; set; } = 0.96;
    public bool ShowFlyoutOnMediaKeys { get; set; } = true;
    public int FlyoutAutoDismissSeconds { get; set; } = 4;
    public bool ShowVolumeSlider { get; set; } = true;
    public bool ShowShuffleRepeat { get; set; } = true;

    // Real-time WASAPI Audio Visualizer (100% Free)
    public bool EnableVisualizer { get; set; } = true;
    public VisualizerStyle VisualizerMode { get; set; } = VisualizerStyle.Bars;
    public double VisualizerSensitivity { get; set; } = 1.25;

    // Synced Lyrics (LRCLIB, 100% Free)
    public bool EnableSyncedLyrics { get; set; } = true;
    public bool ShowLyricsOnTaskbar { get; set; } = false;
    public bool ShowLyricsPanel { get; set; } = false;

    // Per-monitor layout/style overrides (keyed by Windows monitor device name, e.g. \\.\DISPLAY2)
    public Dictionary<string, MonitorWidgetProfile> MonitorProfiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    // Per-App Volume & Global Hotkeys
    public bool PreferAppVolume { get; set; } = true;
    public bool EnableGlobalHotkeys { get; set; } = false;

    // Lock Keys OSD & Volume OSD
    public bool EnableLockKeysOsd { get; set; } = true;
    public OsdPosition LockKeysPosition { get; set; } = OsdPosition.BottomCenter;
    public bool EnableVolumeOsd { get; set; } = false;
    public OsdPosition VolumeOsdPosition { get; set; } = OsdPosition.BottomCenter;

    // App Filter (ignored media sources)
    public List<string> IgnoredApps { get; set; } = [];

    // Legacy compatibility property (kept in sync with AccentMode)
    public bool UseAlbumAccentColor
    {
        get => AccentMode == AccentColorMode.AlbumArt;
        set
        {
            // Do not let old v2.0 default (true) override the new stable System default on load;
            // only honor explicit false when switching away from AlbumArt.
            if (!value && AccentMode == AccentColorMode.AlbumArt)
            {
                AccentMode = AccentColorMode.System;
            }
        }
    }

    // Toggles
    public bool ShowProgressBar { get; set; } = true;
    public bool ScrollLongText { get; set; } = true;
    public bool EnableTrackChangeAnimation { get; set; } = true;
    public bool EnablePlaybackHistory { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public bool AutoUpdateEnabled { get; set; } = true;
    public int AutoUpdateIntervalHours { get; set; } = 6;
    public string LastUpdateCheckUtc { get; set; } = string.Empty;

    public AppSettings Clone() => new()
    {
        ControlMode = ControlMode,
        IdleMode = IdleMode,
        Theme = Theme,
        AccentMode = AccentMode,
        CustomAccentHex = CustomAccentHex,
        Language = Language,
        TargetMonitorDevice = TargetMonitorDevice,
        Alignment = Alignment,
        WidgetStyle = WidgetStyle,
        WidgetLayout = WidgetLayout,
        AutoHideDelaySeconds = AutoHideDelaySeconds,
        WidgetWidth = WidgetWidth,
        LeftOffsetPx = LeftOffsetPx,
        VerticalOffsetPx = VerticalOffsetPx,
        AutoAdaptDisplayScale = AutoAdaptDisplayScale,
        WidgetScale = WidgetScale,
        IsFloatingMode = IsFloatingMode,
        IsCompactFloating = IsCompactFloating,
        FloatingLeft = FloatingLeft,
        FloatingTop = FloatingTop,
        FloatingOpacity = FloatingOpacity,
        ShowFlyoutOnMediaKeys = ShowFlyoutOnMediaKeys,
        FlyoutAutoDismissSeconds = FlyoutAutoDismissSeconds,
        ShowVolumeSlider = ShowVolumeSlider,
        ShowShuffleRepeat = ShowShuffleRepeat,
        EnableVisualizer = EnableVisualizer,
        VisualizerMode = VisualizerMode,
        VisualizerSensitivity = VisualizerSensitivity,
        EnableSyncedLyrics = EnableSyncedLyrics,
        ShowLyricsOnTaskbar = ShowLyricsOnTaskbar,
        ShowLyricsPanel = ShowLyricsPanel,
        MonitorProfiles = CloneMonitorProfiles(MonitorProfiles),
        PreferAppVolume = PreferAppVolume,
        EnableGlobalHotkeys = EnableGlobalHotkeys,
        EnableLockKeysOsd = EnableLockKeysOsd,
        LockKeysPosition = LockKeysPosition,
        EnableVolumeOsd = EnableVolumeOsd,
        VolumeOsdPosition = VolumeOsdPosition,
        IgnoredApps = IgnoredApps is null ? [] : [.. IgnoredApps],
        ShowProgressBar = ShowProgressBar,
        ScrollLongText = ScrollLongText,
        EnableTrackChangeAnimation = EnableTrackChangeAnimation,
        EnablePlaybackHistory = EnablePlaybackHistory,
        HideInFullscreen = HideInFullscreen,
        StartWithWindows = StartWithWindows,
        AutoUpdateEnabled = AutoUpdateEnabled,
        AutoUpdateIntervalHours = AutoUpdateIntervalHours,
        LastUpdateCheckUtc = LastUpdateCheckUtc
    };

    public void Clamp()
    {
        TargetMonitorDevice ??= string.Empty;
        CustomAccentHex = string.IsNullOrWhiteSpace(CustomAccentHex) ? "#1DB954" : CustomAccentHex.Trim();
        IgnoredApps ??= [];
        AutoHideDelaySeconds = Math.Clamp(AutoHideDelaySeconds, 0, 60);
        AutoUpdateIntervalHours = Math.Clamp(AutoUpdateIntervalHours, 1, 168);
        LastUpdateCheckUtc ??= string.Empty;
        FloatingOpacity = Math.Clamp(FloatingOpacity, 0.60, 1.00);
        FlyoutAutoDismissSeconds = Math.Clamp(FlyoutAutoDismissSeconds, 2, 15);
        VisualizerSensitivity = Math.Clamp(VisualizerSensitivity, 0.4, 3.0);

        if (FloatingLeft.HasValue && (double.IsNaN(FloatingLeft.Value) || double.IsInfinity(FloatingLeft.Value)))
        {
            FloatingLeft = null;
        }
        if (FloatingTop.HasValue && (double.IsNaN(FloatingTop.Value) || double.IsInfinity(FloatingTop.Value)))
        {
            FloatingTop = null;
        }

        WidgetWidth = Math.Clamp(WidgetWidth, 180, 380);
        LeftOffsetPx = Math.Clamp(LeftOffsetPx, 0, 400);
        VerticalOffsetPx = Math.Clamp(VerticalOffsetPx, -8, 8);
        WidgetScale = Math.Clamp(WidgetScale, 0.80, 1.30);

        var normalized = new Dictionary<string, MonitorWidgetProfile>(StringComparer.OrdinalIgnoreCase);
        if (MonitorProfiles is not null)
        {
            foreach (var (key, profile) in MonitorProfiles)
            {
                if (string.IsNullOrWhiteSpace(key) || profile is null) continue;
                var clone = profile.Clone();
                clone.Clamp();
                normalized[key.Trim()] = clone;
            }
        }
        MonitorProfiles = normalized;
    }

    public bool TryGetMonitorProfile(string? deviceName, out MonitorWidgetProfile? profile)
    {
        profile = null;
        if (string.IsNullOrWhiteSpace(deviceName) || MonitorProfiles is null || MonitorProfiles.Count == 0)
        {
            return false;
        }

        string key = deviceName.Trim();
        if (MonitorProfiles.TryGetValue(key, out var exact))
        {
            profile = exact;
            return true;
        }

        foreach (var (k, v) in MonitorProfiles)
        {
            if (string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            {
                profile = v;
                return true;
            }
        }

        return false;
    }

    public bool IsMonitorEnabled(string? deviceName)
        => !TryGetMonitorProfile(deviceName, out var profile) || profile is null || profile.Enabled;

    public AppSettings ResolveForMonitor(string? deviceName)
    {
        if (!TryGetMonitorProfile(deviceName, out var profile) || profile is null)
        {
            return this;
        }

        var merged = Clone();
        merged.Alignment = profile.Alignment;
        merged.WidgetStyle = profile.WidgetStyle;
        merged.WidgetLayout = profile.WidgetLayout;
        merged.ControlMode = profile.ControlMode;
        merged.WidgetWidth = profile.WidgetWidth;
        merged.LeftOffsetPx = profile.LeftOffsetPx;
        merged.VerticalOffsetPx = profile.VerticalOffsetPx;
        merged.AutoAdaptDisplayScale = profile.AutoAdaptDisplayScale;
        merged.WidgetScale = profile.WidgetScale;
        merged.Clamp();
        return merged;
    }

    public void SetMonitorProfile(string deviceName, MonitorWidgetProfile profile)
    {
        if (string.IsNullOrWhiteSpace(deviceName) || profile is null) return;
        MonitorProfiles ??= new Dictionary<string, MonitorWidgetProfile>(StringComparer.OrdinalIgnoreCase);
        var copy = profile.Clone();
        copy.Clamp();
        MonitorProfiles[deviceName.Trim()] = copy;
    }

    public bool RemoveMonitorProfile(string deviceName)
    {
        if (string.IsNullOrWhiteSpace(deviceName) || MonitorProfiles is null) return false;
        string key = deviceName.Trim();
        if (MonitorProfiles.Remove(key)) return true;

        string? match = MonitorProfiles.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
        return match is not null && MonitorProfiles.Remove(match);
    }

    private static Dictionary<string, MonitorWidgetProfile> CloneMonitorProfiles(Dictionary<string, MonitorWidgetProfile>? source)
    {
        var copy = new Dictionary<string, MonitorWidgetProfile>(StringComparer.OrdinalIgnoreCase);
        if (source is null) return copy;

        foreach (var (key, value) in source)
        {
            if (string.IsNullOrWhiteSpace(key) || value is null) continue;
            copy[key.Trim()] = value.Clone();
        }
        return copy;
    }
}

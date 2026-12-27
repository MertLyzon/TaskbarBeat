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
    BottomRight,
    AboveWidget,
    TaskbarInline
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

    // Media Flyout & Floating Mode
    public bool IsFloatingMode { get; set; } = false;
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

    // Per-App Volume & Global Hotkeys
    public bool PreferAppVolume { get; set; } = true;
    public bool EnableGlobalHotkeys { get; set; } = false;

    // Track Change Toast, Lock Keys OSD & Volume OSD
    public bool EnableTrackToast { get; set; } = true;
    public OsdPosition TrackToastPosition { get; set; } = OsdPosition.TaskbarInline;
    public int TrackToastDurationSeconds { get; set; } = 3;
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
    public bool HideInFullscreen { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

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
        IsFloatingMode = IsFloatingMode,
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
        PreferAppVolume = PreferAppVolume,
        EnableGlobalHotkeys = EnableGlobalHotkeys,
        EnableTrackToast = EnableTrackToast,
        TrackToastPosition = TrackToastPosition,
        TrackToastDurationSeconds = TrackToastDurationSeconds,
        EnableLockKeysOsd = EnableLockKeysOsd,
        LockKeysPosition = LockKeysPosition,
        EnableVolumeOsd = EnableVolumeOsd,
        VolumeOsdPosition = VolumeOsdPosition,
        IgnoredApps = IgnoredApps is null ? [] : [.. IgnoredApps],
        ShowProgressBar = ShowProgressBar,
        ScrollLongText = ScrollLongText,
        HideInFullscreen = HideInFullscreen,
        StartWithWindows = StartWithWindows
    };

    public void Clamp()
    {
        TargetMonitorDevice ??= string.Empty;
        CustomAccentHex = string.IsNullOrWhiteSpace(CustomAccentHex) ? "#1DB954" : CustomAccentHex.Trim();
        IgnoredApps ??= [];
        AutoHideDelaySeconds = Math.Clamp(AutoHideDelaySeconds, 0, 60);
        FloatingOpacity = Math.Clamp(FloatingOpacity, 0.60, 1.00);
        FlyoutAutoDismissSeconds = Math.Clamp(FlyoutAutoDismissSeconds, 2, 15);
        VisualizerSensitivity = Math.Clamp(VisualizerSensitivity, 0.4, 3.0);
        TrackToastDurationSeconds = Math.Clamp(TrackToastDurationSeconds, 2, 10);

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
    }
}

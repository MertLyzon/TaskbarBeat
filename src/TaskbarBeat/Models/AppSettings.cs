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
public enum AppLanguage
{
    Turkish,
    English
}

public sealed class AppSettings
{
    public ControlDisplayMode ControlMode { get; set; } = ControlDisplayMode.OnHover;
    public IdleBehavior IdleMode { get; set; } = IdleBehavior.AutoHide;
    public ThemePreference Theme { get; set; } = ThemePreference.Auto;
    public AppLanguage Language { get; set; } = AppLanguage.Turkish;

    public double WidgetWidth { get; set; } = 248;
    public int LeftOffsetPx { get; set; } = 12;
    public int VerticalOffsetPx { get; set; } = 0;

    public bool UseAlbumAccentColor { get; set; } = true;
    public bool ShowProgressBar { get; set; } = true;
    public bool ScrollLongText { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;

    public AppSettings Clone() => new()
    {
        ControlMode = ControlMode,
        IdleMode = IdleMode,
        Theme = Theme,
        Language = Language,
        WidgetWidth = WidgetWidth,
        LeftOffsetPx = LeftOffsetPx,
        VerticalOffsetPx = VerticalOffsetPx,
        UseAlbumAccentColor = UseAlbumAccentColor,
        ShowProgressBar = ShowProgressBar,
        ScrollLongText = ScrollLongText,
        HideInFullscreen = HideInFullscreen,
        StartWithWindows = StartWithWindows
    };

    public void Clamp()
    {
        WidgetWidth = Math.Clamp(WidgetWidth, 180, 380);
        LeftOffsetPx = Math.Clamp(LeftOffsetPx, 0, 400);
        VerticalOffsetPx = Math.Clamp(VerticalOffsetPx, -8, 8);
    }
}

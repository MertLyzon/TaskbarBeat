using System.Windows.Media;

namespace TaskbarBeat.Models;

public sealed record WidgetPalette(
    bool IsDark,
    Color AccentColor,
    SolidColorBrush SurfaceBrush,
    SolidColorBrush HoverSurfaceBrush,
    SolidColorBrush BorderBrush,
    SolidColorBrush HoverBorderBrush,
    SolidColorBrush PrimaryTextBrush,
    SolidColorBrush SecondaryTextBrush,
    SolidColorBrush AccentBrush,
    SolidColorBrush AccentHoverBrush,
    SolidColorBrush ProgressTrackBrush,
    SolidColorBrush ControlsBackdropBrush,
    SolidColorBrush ControlHoverBrush,
    SolidColorBrush FlyoutBackgroundBrush,
    SolidColorBrush BadgeBackgroundBrush,
    SolidColorBrush ArtFallbackBrush)
{
    public static WidgetPalette Create(bool isDark, Color accentColor)
    {
        Color accentHover = Color.FromArgb(
            255,
            (byte)Math.Min(255, accentColor.R + 22),
            (byte)Math.Min(255, accentColor.G + 22),
            (byte)Math.Min(255, accentColor.B + 22));

        WidgetPalette palette;
        if (isDark)
        {
            palette = new WidgetPalette(
                IsDark: true,
                AccentColor: accentColor,
                SurfaceBrush: FrozenBrush(Color.FromArgb(0xC8, 0x20, 0x20, 0x22)),
                HoverSurfaceBrush: FrozenBrush(Color.FromArgb(0xE8, 0x2B, 0x2B, 0x2F)),
                BorderBrush: FrozenBrush(Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF)),
                HoverBorderBrush: FrozenBrush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF)),
                PrimaryTextBrush: FrozenBrush(Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
                SecondaryTextBrush: FrozenBrush(Color.FromArgb(0xB8, 0xE6, 0xE6, 0xEB)),
                AccentBrush: FrozenBrush(accentColor),
                AccentHoverBrush: FrozenBrush(accentHover),
                ProgressTrackBrush: FrozenBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)),
                ControlsBackdropBrush: FrozenBrush(Color.FromArgb(0xF0, 0x22, 0x22, 0x25)),
                ControlHoverBrush: FrozenBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)),
                FlyoutBackgroundBrush: FrozenBrush(Color.FromArgb(0xF2, 0x20, 0x20, 0x23)),
                BadgeBackgroundBrush: FrozenBrush(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
                ArtFallbackBrush: FrozenBrush(Color.FromArgb(0xFF, 0x30, 0x30, 0x36)));
        }
        else
        {
            palette = new WidgetPalette(
                IsDark: false,
                AccentColor: accentColor,
                SurfaceBrush: FrozenBrush(Color.FromArgb(0xD2, 0xF3, 0xF3, 0xF6)),
                HoverSurfaceBrush: FrozenBrush(Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF)),
                BorderBrush: FrozenBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00)),
                HoverBorderBrush: FrozenBrush(Color.FromArgb(0x3C, 0x00, 0x00, 0x00)),
                PrimaryTextBrush: FrozenBrush(Color.FromArgb(0xEC, 0x11, 0x11, 0x14)),
                SecondaryTextBrush: FrozenBrush(Color.FromArgb(0xB4, 0x32, 0x32, 0x38)),
                AccentBrush: FrozenBrush(accentColor),
                AccentHoverBrush: FrozenBrush(accentHover),
                ProgressTrackBrush: FrozenBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00)),
                ControlsBackdropBrush: FrozenBrush(Color.FromArgb(0xF2, 0xF7, 0xF7, 0xFA)),
                ControlHoverBrush: FrozenBrush(Color.FromArgb(0x16, 0x00, 0x00, 0x00)),
                FlyoutBackgroundBrush: FrozenBrush(Color.FromArgb(0xF6, 0xF9, 0xF9, 0xFB)),
                BadgeBackgroundBrush: FrozenBrush(Color.FromArgb(0x14, 0x00, 0x00, 0x00)),
                ArtFallbackBrush: FrozenBrush(Color.FromArgb(0xFF, 0xE2, 0xE4, 0xEA)));
        }

        return palette;
    }

    private static SolidColorBrush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

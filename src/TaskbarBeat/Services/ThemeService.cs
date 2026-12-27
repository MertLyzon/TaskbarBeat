using System.Windows.Media;
using Microsoft.Win32;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed class ThemeService : IDisposable
{
    private const string PersonalizeKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string DwmKeyPath = @"Software\Microsoft\Windows\DWM";
    private bool _disposed;

    public static readonly (string NameTr, string NameEn, string Hex)[] AccentPresets =
    [
        ("Zümrüt Yeşili", "Emerald Green", "#1DB954"),
        ("Windows Mavisi", "Windows Blue", "#0078D4"),
        ("İndigo", "Indigo", "#6366F1"),
        ("Gül Kırmızısı", "Rose", "#E11D48"),
        ("Kehribar", "Amber", "#F59E0B"),
        ("Turkuaz", "Teal", "#14B8A6"),
        ("Mor", "Violet", "#8B5CF6")
    ];

    public event EventHandler? ThemeChanged;

    public ThemeService()
    {
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool ResolveIsDark(ThemePreference preference) => preference switch
    {
        ThemePreference.Dark => true,
        ThemePreference.Light => false,
        _ => IsSystemDarkTheme()
    };

    public static Color ResolveStableAccentColor(AppSettings settings, bool isDark)
    {
        if (settings.AccentMode == AccentColorMode.Fixed)
        {
            return ColorExtractor.AdjustForContrast(ParseHexOrDefault(settings.CustomAccentHex, isDark), isDark);
        }

        return ColorExtractor.AdjustForContrast(GetWindowsSystemAccentColor(isDark), isDark);
    }

    public static Color ResolveMediaAccentColor(
        AppSettings settings,
        MediaSessionInfo media,
        bool isDark,
        ref string? cachedTrackKey,
        ref Color? cachedAlbumColor)
    {
        if (settings.AccentMode != AccentColorMode.AlbumArt)
        {
            return ResolveStableAccentColor(settings, isDark);
        }

        if (!media.HasSession)
        {
            return cachedAlbumColor ?? ResolveStableAccentColor(settings, isDark);
        }

        string trackKey = $"{media.SourceAppId}|{media.Title}|{media.Artist}|{media.AlbumTitle}|{(isDark ? 'D' : 'L')}";

        if (media.Thumbnail is not null)
        {
            if (!string.Equals(trackKey, cachedTrackKey, StringComparison.Ordinal) || !cachedAlbumColor.HasValue)
            {
                cachedTrackKey = trackKey;
                cachedAlbumColor = ColorExtractor.ExtractAccentColor(media.Thumbnail, isDark);
            }

            return cachedAlbumColor.Value;
        }

        // Retain the last valid album color on transient null thumbnails so colors never flash randomly
        return cachedAlbumColor ?? ResolveStableAccentColor(settings, isDark);
    }

    public static Color ParseHexOrDefault(string? hex, bool isDark)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            try
            {
                if (ColorConverter.ConvertFromString(hex.Trim()) is Color parsed)
                {
                    return parsed;
                }
            }
            catch
            {
            }
        }

        return isDark ? ColorExtractor.DefaultDarkAccent : ColorExtractor.DefaultLightAccent;
    }

    public static Color GetWindowsSystemAccentColor(bool isDark)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(DwmKeyPath);
            object? raw = key?.GetValue("AccentColor");
            if (raw is int abgr)
            {
                // Windows DWM AccentColor DWORD is stored as 0xAABBGGRR
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch
        {
        }

        return isDark ? ColorExtractor.DefaultDarkAccent : ColorExtractor.DefaultLightAccent;
    }

    public static bool IsSystemDarkTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeKeyPath);
            object? value = key?.GetValue("SystemUsesLightTheme");
            if (value is int intVal)
            {
                return intVal == 0;
            }
        }
        catch
        {
        }

        return true;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
        {
            ThemeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}

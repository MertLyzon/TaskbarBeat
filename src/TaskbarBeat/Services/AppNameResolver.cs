using System.Diagnostics;
using TaskbarBeat.Interop;

namespace TaskbarBeat.Services;

public static class AppNameResolver
{
    public sealed record ResolvedAppInfo(string DisplayName, string[] ProcessHints);

    private static readonly (string Pattern, string DisplayName, string[] Hints)[] KnownApps =
    [
        ("spotify", "Spotify", ["Spotify"]),
        ("chrome", "Chrome", ["chrome"]),
        ("msedge", "Microsoft Edge", ["msedge"]),
        ("edge", "Microsoft Edge", ["msedge"]),
        ("firefox", "Firefox", ["firefox"]),
        ("brave", "Brave", ["brave"]),
        ("opera", "Opera", ["opera"]),
        ("vivaldi", "Vivaldi", ["vivaldi"]),
        ("applemusic", "Apple Music", ["AppleMusic"]),
        ("appleinc.applemusic", "Apple Music", ["AppleMusic"]),
        ("itunes", "iTunes", ["iTunes"]),
        ("tidal", "TIDAL", ["TIDAL"]),
        ("deezer", "Deezer", ["Deezer"]),
        ("soundcloud", "SoundCloud", ["SoundCloud"]),
        ("vlc", "VLC", ["vlc"]),
        ("zunemusic", "Media Player", ["Microsoft.Media.Player", "Music.UI"]),
        ("music.ui", "Media Player", ["Music.UI"]),
        ("foobar2000", "foobar2000", ["foobar2000"]),
        ("musicbee", "MusicBee", ["MusicBee"]),
        ("winamp", "Winamp", ["winamp"]),
        ("aimp", "AIMP", ["AIMP"]),
        ("potplayer", "PotPlayer", ["PotPlayerMini64", "PotPlayerMini"]),
        ("mpv", "mpv", ["mpv"]),
        ("youtubemusic", "YouTube Music", ["YouTube Music", "chrome", "msedge"])
    ];

    public static ResolvedAppInfo Resolve(string? sourceAppUserModelId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppUserModelId))
        {
            return new ResolvedAppInfo("Media", []);
        }

        string lower = sourceAppUserModelId.ToLowerInvariant();
        foreach (var (pattern, displayName, hints) in KnownApps)
        {
            if (lower.Contains(pattern, StringComparison.Ordinal))
            {
                return new ResolvedAppInfo(displayName, hints);
            }
        }

        string cleaned = CleanUnknownId(sourceAppUserModelId);
        return new ResolvedAppInfo(cleaned, [cleaned]);
    }

    public static string GetDisplayName(string? sourceAppUserModelId)
        => Resolve(sourceAppUserModelId).DisplayName;

    public static bool TryFocusApp(string? sourceAppUserModelId)
    {
        var resolved = Resolve(sourceAppUserModelId);
        foreach (string hint in resolved.ProcessHints)
        {
            if (string.IsNullOrWhiteSpace(hint)) continue;
            try
            {
                var processes = Process.GetProcessesByName(hint);
                try
                {
                    IntPtr visibleTarget = IntPtr.Zero;
                    IntPtr iconicTarget = IntPtr.Zero;

                    foreach (var proc in processes)
                    {
                        IntPtr hwnd = proc.MainWindowHandle;
                        if (hwnd == IntPtr.Zero) continue;

                        if (NativeMethods.IsWindowVisible(hwnd) && !NativeMethods.IsIconic(hwnd))
                        {
                            visibleTarget = hwnd;
                            break;
                        }

                        if (iconicTarget == IntPtr.Zero && NativeMethods.IsIconic(hwnd))
                        {
                            iconicTarget = hwnd;
                        }
                    }

                    IntPtr target = visibleTarget != IntPtr.Zero ? visibleTarget : iconicTarget;
                    if (target != IntPtr.Zero)
                    {
                        if (NativeMethods.IsIconic(target))
                        {
                            NativeMethods.ShowWindow(target, NativeMethods.SW_RESTORE);
                        }

                        NativeMethods.SetForegroundWindow(target);
                        return true;
                    }
                }
                finally
                {
                    foreach (var proc in processes) proc.Dispose();
                }
            }
            catch
            {
                // Ignore inaccessible processes
            }
        }

        return false;
    }

    private static string CleanUnknownId(string rawId)
    {
        string value = rawId.Trim();

        // Remove UWP package family suffix: "Vendor.App_abc123!App"
        int bangIndex = value.IndexOf('!');
        if (bangIndex > 0)
        {
            value = value[..bangIndex];
        }

        int underscoreIndex = value.IndexOf('_');
        if (underscoreIndex > 0)
        {
            value = value[..underscoreIndex];
        }

        // Remove .exe suffix
        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            value = value[..^4];
        }

        // Take last segment after dot/slash/backslash
        int lastSep = value.LastIndexOfAny(['.', '\\', '/']);
        if (lastSep >= 0 && lastSep < value.Length - 1)
        {
            value = value[(lastSep + 1)..];
        }

        return string.IsNullOrWhiteSpace(value) ? "Media" : value;
    }
}

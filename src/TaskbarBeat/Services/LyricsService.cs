using System.Net.Http;
using System.Text.Json;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed class LyricsService
{
    private const int MaxCacheEntries = 64;
    private static readonly HttpClient Http = CreateClient();

    private readonly object _cacheLock = new();
    private readonly Dictionary<string, IReadOnlyList<LyricLine>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _cacheOrder = new();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(4.5)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"{UpdateCheckService.GetUserAgent()} (https://github.com/MertLyzon/TaskbarBeat)");
        return client;
    }

    public async Task<IReadOnlyList<LyricLine>> GetLyricsAsync(MediaSessionInfo media, CancellationToken ct = default)
    {
        if (!media.HasSession || !media.HasTitle)
        {
            return Array.Empty<LyricLine>();
        }

        string title = CleanTrackTitle(media.Title);
        string artist = media.Artist?.Trim() ?? string.Empty;
        int durationSec = media.HasValidTimeline ? (int)Math.Round((media.EndTime - media.StartTime).TotalSeconds) : 0;

        if (string.IsNullOrWhiteSpace(title))
        {
            return Array.Empty<LyricLine>();
        }

        string key = $"{artist}|{title}|{durationSec}";
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        IReadOnlyList<LyricLine> fetched = Array.Empty<LyricLine>();
        try
        {
            // 1. Exact lookup when artist is known
            if (!string.IsNullOrWhiteSpace(artist))
            {
                string url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
                if (durationSec > 0)
                {
                    url += $"&duration={durationSec}";
                }

                using var resp = await Http.GetAsync(url, ct);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct);
                    fetched = ExtractSyncedLinesFromObject(json);
                }
            }

            // 2. Fallback search query (works great for YouTube titles too)
            if (fetched.Count == 0)
            {
                string query = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} {title}";
                string searchUrl = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(query)}";
                using var resp = await Http.GetAsync(searchUrl, ct);
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct);
                    fetched = ExtractSyncedLinesFromSearchArray(json);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return Array.Empty<LyricLine>();
        }
        catch
        {
            // Offline or API unreachable — keep silent and cache nothing transient
            return Array.Empty<LyricLine>();
        }

        lock (_cacheLock)
        {
            if (!_cache.ContainsKey(key))
            {
                if (_cacheOrder.Count >= MaxCacheEntries)
                {
                    string oldest = _cacheOrder.Dequeue();
                    _cache.Remove(oldest);
                }
                _cacheOrder.Enqueue(key);
            }
            _cache[key] = fetched;
        }

        return fetched;
    }

    private static IReadOnlyList<LyricLine> ExtractSyncedLinesFromObject(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty("syncedLyrics", out var synced)
            && synced.ValueKind == JsonValueKind.String)
        {
            return LrcParser.Parse(synced.GetString());
        }
        return Array.Empty<LyricLine>();
    }

    private static IReadOnlyList<LyricLine> ExtractSyncedLinesFromSearchArray(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return Array.Empty<LyricLine>();

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("syncedLyrics", out var synced)
                && synced.ValueKind == JsonValueKind.String)
            {
                var parsed = LrcParser.Parse(synced.GetString());
                if (parsed.Count > 0) return parsed;
            }
        }

        return Array.Empty<LyricLine>();
    }

    private static string CleanTrackTitle(string raw)
    {
        string value = raw.Trim();
        // Strip common video suffixes like " (Official Video)" or " [Lyrics]" for better match rate
        string[] suffixes = ["(official video)", "(official music video)", "(lyric video)", "(official audio)", "[official video]", "[lyrics]", "(lyrics)"];
        foreach (string suffix in suffixes)
        {
            int idx = value.IndexOf(suffix, StringComparison.OrdinalIgnoreCase);
            if (idx > 2)
            {
                value = value[..idx].Trim();
            }
        }
        return value;
    }
}

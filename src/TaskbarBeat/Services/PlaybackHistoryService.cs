using System.IO;
using System.Text.Json;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed record PlaybackHistoryEntry(
    string Title,
    string Artist,
    string Album,
    string SourceApp,
    DateTimeOffset PlayedAtUtc);

/// <summary>
/// Persists a bounded, deduplicated history of recently played media tracks using atomic disk writes.
/// </summary>
public sealed class PlaybackHistoryService
{
    public const int MaxEntries = 50;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly object _sync = new();
    private readonly string _filePath;
    private List<PlaybackHistoryEntry> _entries;

    public event EventHandler? HistoryChanged;

    public PlaybackHistoryService()
        : this(GetDefaultHistoryPath())
    {
    }

    public PlaybackHistoryService(string filePath)
    {
        _filePath = filePath;
        _entries = LoadFromDisk();
    }

    public static string GetDefaultHistoryPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "TaskbarBeat", "history.json");
    }

    public IReadOnlyList<PlaybackHistoryEntry> Entries
    {
        get
        {
            lock (_sync)
            {
                return _entries.ToArray();
            }
        }
    }

    public static string FormatTrackCopyText(PlaybackHistoryEntry entry)
        => string.IsNullOrWhiteSpace(entry.Artist)
            ? entry.Title
            : $"{entry.Title} - {entry.Artist}";

    public bool Record(MediaSessionInfo info)
    {
        if (!info.HasSession || !info.HasTitle) return false;

        string title = info.Title.Trim();
        string artist = (info.Artist ?? string.Empty).Trim();
        string album = (info.AlbumTitle ?? string.Empty).Trim();
        string source = string.IsNullOrWhiteSpace(info.SourceDisplayName) ? "Media" : info.SourceDisplayName.Trim();

        bool changed = false;
        lock (_sync)
        {
            if (_entries.Count > 0)
            {
                var top = _entries[0];
                if (string.Equals(top.Title, title, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(top.Artist, artist, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(top.SourceApp, source, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            _entries.RemoveAll(e =>
                string.Equals(e.Title, title, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Artist, artist, StringComparison.OrdinalIgnoreCase));

            _entries.Insert(0, new PlaybackHistoryEntry(title, artist, album, source, DateTimeOffset.UtcNow));

            if (_entries.Count > MaxEntries)
            {
                _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
            }

            SaveToDiskLocked();
            changed = true;
        }

        if (changed)
        {
            HistoryChanged?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public void Clear()
    {
        lock (_sync)
        {
            _entries.Clear();
            SaveToDiskLocked();
        }

        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private List<PlaybackHistoryEntry> LoadFromDisk()
    {
        try
        {
            if (!File.Exists(_filePath)) return [];
            string json = File.ReadAllText(_filePath);
            var loaded = JsonSerializer.Deserialize<List<PlaybackHistoryEntry>>(json, JsonOptions);
            if (loaded is null) return [];

            return loaded
                .Where(e => e is not null && !string.IsNullOrWhiteSpace(e.Title))
                .Take(MaxEntries)
                .ToList();
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"PlaybackHistoryService reset unreadable history: {ex.Message}");
            return [];
        }
    }

    private void SaveToDiskLocked()
    {
        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(_entries, JsonOptions);
            string tmpPath = _filePath + ".tmp";
            try
            {
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, _filePath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tmpPath)) File.Delete(tmpPath);
                }
                catch { }
                File.WriteAllText(_filePath, json);
            }
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"PlaybackHistoryService save skipped: {ex.Message}");
        }
    }
}

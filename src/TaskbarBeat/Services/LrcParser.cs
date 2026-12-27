using System.Text.RegularExpressions;

namespace TaskbarBeat.Services;

public sealed record LyricLine(TimeSpan Timestamp, string Text);

public readonly record struct LyricWindow(
    string PreviousLine,
    string CurrentLine,
    string NextLine,
    bool HasSyncedLyrics);

public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\]")]
    private static partial Regex TimestampRegex();

    public static IReadOnlyList<LyricLine> Parse(string? lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return Array.Empty<LyricLine>();
        }

        var results = new List<LyricLine>();
        var regex = TimestampRegex();

        using var reader = new System.IO.StringReader(lrcContent);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            var matches = regex.Matches(rawLine);
            if (matches.Count == 0) continue;

            // Remove all leading/inline timestamps to get the lyric text
            string text = regex.Replace(rawLine, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(text)) continue;

            foreach (Match match in matches)
            {
                if (!int.TryParse(match.Groups[1].Value, out int minutes)) continue;
                if (!int.TryParse(match.Groups[2].Value, out int seconds)) continue;

                int ms = 0;
                if (match.Groups[3].Success)
                {
                    string frac = match.Groups[3].Value;
                    ms = frac.Length switch
                    {
                        1 => int.Parse(frac) * 100,
                        2 => int.Parse(frac) * 10,
                        _ => int.Parse(frac[..3])
                    };
                }

                var ts = new TimeSpan(0, 0, minutes, seconds, ms);
                results.Add(new LyricLine(ts, text));
            }
        }

        results.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return results;
    }

    public static LyricWindow GetWindowAt(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        if (lines.Count == 0)
        {
            return new LyricWindow(string.Empty, string.Empty, string.Empty, HasSyncedLyrics: false);
        }

        // Binary search for the last line with Timestamp <= position
        int lo = 0;
        int hi = lines.Count - 1;
        int activeIdx = -1;

        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (lines[mid].Timestamp <= position)
            {
                activeIdx = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (activeIdx < 0)
        {
            return new LyricWindow(
                PreviousLine: string.Empty,
                CurrentLine: string.Empty,
                NextLine: lines[0].Text,
                HasSyncedLyrics: true);
        }

        string prev = activeIdx > 0 ? lines[activeIdx - 1].Text : string.Empty;
        string curr = lines[activeIdx].Text;
        string next = activeIdx + 1 < lines.Count ? lines[activeIdx + 1].Text : string.Empty;

        return new LyricWindow(prev, curr, next, HasSyncedLyrics: true);
    }
}

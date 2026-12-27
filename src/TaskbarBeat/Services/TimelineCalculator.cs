namespace TaskbarBeat.Services;

public readonly record struct TimelineSnapshot(
    TimeSpan Elapsed,
    TimeSpan Duration,
    double Progress,
    bool HasValidTimeline,
    string ElapsedText,
    string DurationText);

public static class TimelineCalculator
{
    public static TimelineSnapshot Compute(
        TimeSpan position,
        TimeSpan startTime,
        TimeSpan endTime,
        DateTimeOffset lastUpdatedTime,
        bool isPlaying,
        double playbackRate,
        DateTimeOffset now)
    {
        if (endTime <= startTime)
        {
            return new TimelineSnapshot(
                TimeSpan.Zero,
                TimeSpan.Zero,
                0.0,
                HasValidTimeline: false,
                ElapsedText: "0:00",
                DurationText: "0:00");
        }

        TimeSpan duration = endTime - startTime;
        TimeSpan currentPos = position;

        if (isPlaying && lastUpdatedTime != default)
        {
            double rate = playbackRate > 0 ? playbackRate : 1.0;
            TimeSpan delta = now - lastUpdatedTime;
            if (delta > TimeSpan.Zero)
            {
                currentPos += TimeSpan.FromTicks((long)(delta.Ticks * rate));
            }
        }

        if (currentPos < startTime) currentPos = startTime;
        if (currentPos > endTime) currentPos = endTime;

        TimeSpan elapsed = currentPos - startTime;
        double progress = duration.TotalSeconds > 0
            ? Math.Clamp(elapsed.TotalSeconds / duration.TotalSeconds, 0.0, 1.0)
            : 0.0;

        return new TimelineSnapshot(
            elapsed,
            duration,
            progress,
            HasValidTimeline: true,
            ElapsedText: FormatDuration(elapsed),
            DurationText: FormatDuration(duration));
    }

    public static string FormatDuration(TimeSpan time)
    {
        if (time < TimeSpan.Zero) time = TimeSpan.Zero;
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:D2}:{time.Seconds:D2}"
            : $"{(int)time.TotalMinutes}:{time.Seconds:D2}";
    }
}

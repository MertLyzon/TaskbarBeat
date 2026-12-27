namespace TaskbarBeat.Services;

public readonly record struct TimelineSnapshot(
    TimeSpan Elapsed,
    TimeSpan Duration,
    double Progress,
    bool HasValidTimeline,
    string ElapsedText,
    string DurationText);

/// <summary>
/// Pure seek-settle guard preventing stale SMTC position updates from snapping the slider back right after a seek.
/// </summary>
public sealed class SeekReconciliationGuard
{
    private readonly TimeSpan _settleWindow;
    private readonly TimeSpan _matchTolerance;
    private TimeSpan? _pendingTarget;
    private DateTimeOffset _expiresAtUtc = DateTimeOffset.MinValue;

    public SeekReconciliationGuard(TimeSpan? settleWindow = null, TimeSpan? matchTolerance = null)
    {
        _settleWindow = settleWindow ?? TimeSpan.FromMilliseconds(1100);
        _matchTolerance = matchTolerance ?? TimeSpan.FromSeconds(3.0);
    }

    public bool IsActive(DateTimeOffset nowUtc)
        => _pendingTarget.HasValue && nowUtc < _expiresAtUtc;

    public void BeginSeek(TimeSpan targetPosition, DateTimeOffset nowUtc)
    {
        _pendingTarget = targetPosition;
        _expiresAtUtc = nowUtc + _settleWindow;
    }

    public void Clear()
    {
        _pendingTarget = null;
        _expiresAtUtc = DateTimeOffset.MinValue;
    }

    /// <summary>
    /// Reconciles an incoming SMTC position against any active optimistic seek.
    /// Returns the effective (Position, LastUpdatedTime) to publish.
    /// </summary>
    public (TimeSpan Position, DateTimeOffset LastUpdatedTime, bool UsedOptimistic) Reconcile(
        TimeSpan reportedPosition,
        DateTimeOffset reportedUpdatedUtc,
        DateTimeOffset nowUtc)
    {
        if (!_pendingTarget.HasValue || nowUtc >= _expiresAtUtc)
        {
            _pendingTarget = null;
            return (reportedPosition, reportedUpdatedUtc, false);
        }

        TimeSpan target = _pendingTarget.Value;
        TimeSpan diff = (reportedPosition - target).Duration();
        if (diff <= _matchTolerance)
        {
            _pendingTarget = null;
            return (reportedPosition, reportedUpdatedUtc, false);
        }

        return (target, nowUtc, true);
    }
}

public static class TimelineCalculator
{
    /// <summary>
    /// WinRT DateTimeOffset defaults to 1601-01-01 (Win32 FILETIME zero) when unset by browsers/players.
    /// Treat anything before year 2000 or wildly out of range (>12h old or >5s in the future) as invalid.
    /// </summary>
    public static bool IsValidTimestamp(DateTimeOffset timestamp, DateTimeOffset nowUtc)
    {
        if (timestamp == default || timestamp.Year < 2000)
        {
            return false;
        }

        TimeSpan delta = nowUtc - timestamp;
        if (delta < TimeSpan.FromSeconds(-5))
        {
            return false;
        }

        if (delta > TimeSpan.FromHours(12))
        {
            return false;
        }

        return true;
    }

    public static DateTimeOffset NormalizeTimestamp(DateTimeOffset reported, DateTimeOffset nowUtc)
        => IsValidTimestamp(reported, nowUtc) ? reported : nowUtc;

    public static TimeSpan ComputeSeekTarget(TimeSpan startTime, TimeSpan endTime, double normalizedProgress)
    {
        if (endTime <= startTime)
        {
            return TimeSpan.Zero;
        }

        double clamped = Math.Clamp(normalizedProgress, 0.0, 1.0);
        TimeSpan duration = endTime - startTime;
        return startTime + TimeSpan.FromTicks((long)Math.Round(duration.Ticks * clamped));
    }

    public static TimeSpan ComputeRelativeSkip(TimeSpan currentPosition, TimeSpan startTime, TimeSpan endTime, TimeSpan delta)
    {
        if (endTime <= startTime)
        {
            return TimeSpan.Zero;
        }

        TimeSpan target = currentPosition + delta;
        if (target < startTime) return startTime;
        if (target > endTime) return endTime;
        return target;
    }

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

        if (isPlaying && IsValidTimestamp(lastUpdatedTime, now))
        {
            double rate = playbackRate > 0 ? playbackRate : 1.0;
            TimeSpan delta = now - lastUpdatedTime;
            if (delta > TimeSpan.Zero && delta <= duration + TimeSpan.FromMinutes(10))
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

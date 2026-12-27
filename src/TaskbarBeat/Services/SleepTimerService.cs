using System.Windows.Threading;

namespace TaskbarBeat.Services;

public sealed class SleepTimerService : IDisposable
{
    private readonly DispatcherTimer? _timer;
    private DateTimeOffset? _endTimeUtc;
    private TimeSpan _remaining = TimeSpan.Zero;
    private bool _isActive;
    private bool _disposed;

    public bool IsActive => _isActive;
    public TimeSpan Remaining => _isActive ? _remaining : TimeSpan.Zero;
    public string FormattedRemaining => FormatRemaining(Remaining);

    public event EventHandler<TimeSpan>? RemainingChanged;
    public event EventHandler? Expired;

    public SleepTimerService(bool enableDispatcherTimer = true)
    {
        if (enableDispatcherTimer)
        {
            _timer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _timer.Tick += (_, _) => Tick(DateTimeOffset.UtcNow);
        }
    }

    public void Start(TimeSpan duration) => Start(duration, DateTimeOffset.UtcNow);

    public void Start(TimeSpan duration, DateTimeOffset nowUtc)
    {
        if (_disposed) return;

        if (duration <= TimeSpan.Zero)
        {
            Cancel();
            return;
        }

        _endTimeUtc = nowUtc + duration;
        _remaining = duration;
        _isActive = true;
        _timer?.Start();
        RemainingChanged?.Invoke(this, _remaining);
    }

    public void Cancel()
    {
        if (!_isActive && _endTimeUtc is null) return;

        _timer?.Stop();
        _isActive = false;
        _endTimeUtc = null;
        _remaining = TimeSpan.Zero;
        RemainingChanged?.Invoke(this, TimeSpan.Zero);
    }

    public bool Tick(DateTimeOffset nowUtc)
    {
        if (_disposed || !_isActive || !_endTimeUtc.HasValue)
        {
            return false;
        }

        TimeSpan remaining = _endTimeUtc.Value - nowUtc;
        if (remaining <= TimeSpan.Zero)
        {
            _timer?.Stop();
            _isActive = false;
            _endTimeUtc = null;
            _remaining = TimeSpan.Zero;
            RemainingChanged?.Invoke(this, TimeSpan.Zero);
            Expired?.Invoke(this, EventArgs.Empty);
            return true;
        }

        _remaining = remaining;
        RemainingChanged?.Invoke(this, _remaining);
        return false;
    }

    public static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero) return "00:00";

        int totalSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;
        return $"{minutes:D2}:{seconds:D2}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Stop();
        _isActive = false;
        _endTimeUtc = null;
    }
}

using System.IO;
using System.Windows.Media.Imaging;
using TaskbarBeat.Models;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace TaskbarBeat.Services;

public sealed class MediaService : IDisposable
{
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly HashSet<string> _seenAppNames = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<GlobalSystemMediaTransportControlsSession> _monitoredSessions = new();
    private readonly SeekReconciliationGuard _seekGuard = new();
    private HashSet<string> _ignoredAppNames = new(StringComparer.OrdinalIgnoreCase);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private SessionPinState _pinState = SessionPinState.None;
    private string? _lastTrackKey;
    private BitmapSource? _cachedThumbnail;
    private ulong _cachedThumbnailHash;
    private int _cachedThumbnailLength;
    private volatile bool _thumbnailDirty;
    private volatile bool _refreshPending;
    private string? _lastTimelineTrackKey;
    private TimeSpan _lastRawTimelinePos = TimeSpan.MinValue;
    private DateTimeOffset _lastObservedPosUtc = DateTimeOffset.UtcNow;
    private CancellationTokenSource? _seekReconcileCts;
    private bool _disposed;

    public MediaSessionInfo CurrentMedia { get; private set; } = MediaSessionInfo.Empty;
    public event EventHandler<MediaSessionInfo>? MediaChanged;

    public IReadOnlyList<string> GetSeenAppNames()
    {
        lock (_seenAppNames)
        {
            return _seenAppNames.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    public void SetIgnoredApps(IEnumerable<string>? ignoredApps)
    {
        _ignoredAppNames = ignoredApps is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(ignoredApps.Where(s => !string.IsNullOrWhiteSpace(s)), StringComparer.OrdinalIgnoreCase);

        _ = RefreshSessionsAsync();
    }

    public async Task InitializeAsync()
    {
        if (_disposed) return;

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += OnManagerChanged;
            _manager.CurrentSessionChanged += OnManagerChanged;
            await RefreshSessionsAsync();
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"SMTC initialize failed: {ex.Message}");
            Publish(MediaSessionInfo.Empty);
        }
    }

    public async Task RefreshSessionsAsync()
    {
        if (_disposed || _manager is null) return;

        // Coalesce rapid bursts of SMTC events into at most one trailing refresh
        _refreshPending = true;
        if (!await _refreshGate.WaitAsync(0))
        {
            return;
        }

        try
        {
            while (_refreshPending && !_disposed && _manager is not null)
            {
                _refreshPending = false;
                await RefreshSessionsCoreAsync();
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private async Task RefreshSessionsCoreAsync()
    {
        if (_disposed || _manager is null) return;

        try
        {
            var allRaw = _manager.GetSessions().ToList();
            foreach (var s in allRaw)
            {
                string name = AppNameResolver.GetDisplayName(SafeGetSourceId(s));
                if (!string.IsNullOrWhiteSpace(name))
                {
                    lock (_seenAppNames) { _seenAppNames.Add(name); }
                }
            }

            var sessionList = allRaw
                .Where(s => !IsIgnored(s))
                .ToList();

            var systemCurrent = _manager.GetCurrentSession();
            if (systemCurrent is not null && IsIgnored(systemCurrent))
            {
                systemCurrent = null;
            }

            SyncBackgroundSessionMonitors(sessionList);

            var chosen = await SelectActiveSessionAsync(sessionList, systemCurrent);

            if (!ReferenceEquals(chosen, _activeSession))
            {
                DetachActiveSession();
                _activeSession = chosen;
                _thumbnailDirty = true;
                _seekGuard.Clear();
                AttachActiveSession();
            }

            if (_activeSession is null)
            {
                _lastTrackKey = null;
                _cachedThumbnail = null;
                _cachedThumbnailHash = 0;
                _cachedThumbnailLength = 0;
                _thumbnailDirty = false;
                _seekGuard.Clear();
                Publish(MediaSessionInfo.Empty);
                return;
            }

            var info = await ReadSessionInfoAsync(_activeSession, sessionList);
            Publish(info);
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"SMTC refresh transient error: {ex.Message}");
            if (_activeSession is null)
            {
                Publish(MediaSessionInfo.Empty);
            }
        }
    }

    public async Task SwitchSessionAsync(int delta)
    {
        if (_disposed || _manager is null || delta == 0) return;

        var sessionList = _manager.GetSessions().Where(s => !IsIgnored(s)).ToList();
        if (sessionList.Count <= 1) return;

        int currentIdx = -1;
        if (_activeSession is not null)
        {
            string activeId = SafeGetSourceId(_activeSession);
            currentIdx = sessionList.FindIndex(s => string.Equals(SafeGetSourceId(s), activeId, StringComparison.OrdinalIgnoreCase));
        }

        if (currentIdx < 0) currentIdx = 0;
        int nextIdx = (currentIdx + delta) % sessionList.Count;
        if (nextIdx < 0) nextIdx += sessionList.Count;

        var target = sessionList[nextIdx];
        _pinState = new SessionPinState(SafeGetSourceId(target), IsPlaying(target), DateTimeOffset.UtcNow);
        _seekGuard.Clear();
        await RefreshSessionsAsync();
    }

    public async Task SelectSessionByIndexAsync(int index)
    {
        if (_disposed || _manager is null || index < 0) return;

        var sessionList = _manager.GetSessions().Where(s => !IsIgnored(s)).ToList();
        if (index >= sessionList.Count) return;

        var target = sessionList[index];
        _pinState = new SessionPinState(SafeGetSourceId(target), IsPlaying(target), DateTimeOffset.UtcNow);
        _seekGuard.Clear();
        await RefreshSessionsAsync();
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        try { await session.TryTogglePlayPauseAsync(); } catch { }
    }

    public async Task PauseAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        try { await session.TryPauseAsync(); } catch { }
    }

    public async Task NextAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        _seekGuard.Clear();
        try { await session.TrySkipNextAsync(); } catch { }
    }

    public async Task PreviousAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        _seekGuard.Clear();
        try { await session.TrySkipPreviousAsync(); } catch { }
    }

    public async Task SeekAsync(TimeSpan targetPosition)
    {
        var session = _activeSession;
        var current = CurrentMedia;
        if (session is null || !current.HasSession || !current.HasValidTimeline) return;

        TimeSpan clamped = targetPosition;
        if (clamped < current.StartTime) clamped = current.StartTime;
        if (clamped > current.EndTime) clamped = current.EndTime;

        DateTimeOffset now = DateTimeOffset.UtcNow;
        _seekGuard.BeginSeek(clamped, now);

        // Immediately publish optimistic position so UI responds crisply without snapping back
        Publish(current with { Position = clamped, LastUpdatedTime = now });

        try
        {
            bool accepted = await session.TryChangePlaybackPositionAsync(clamped.Ticks);
            if (!accepted)
            {
                LoggerService.Warn($"Player '{current.SourceDisplayName}' returned false for seek to {clamped}.");
            }
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Seek failed for '{current.SourceDisplayName}': {ex.Message}");
        }

        ScheduleSeekReconciliation();
    }

    public async Task SkipRelativeAsync(TimeSpan delta)
    {
        var current = CurrentMedia;
        if (!current.HasSession || !current.HasValidTimeline) return;

        var live = TimelineCalculator.Compute(
            current.Position,
            current.StartTime,
            current.EndTime,
            current.LastUpdatedTime,
            current.IsPlaying,
            current.PlaybackRate,
            DateTimeOffset.UtcNow);

        TimeSpan currentAbsolute = current.StartTime + live.Elapsed;
        TimeSpan target = TimelineCalculator.ComputeRelativeSkip(currentAbsolute, current.StartTime, current.EndTime, delta);
        await SeekAsync(target);
    }

    private void ScheduleSeekReconciliation()
    {
        _seekReconcileCts?.Cancel();
        _seekReconcileCts?.Dispose();
        var cts = new CancellationTokenSource();
        _seekReconcileCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(750, cts.Token);
                if (!_disposed && !cts.IsCancellationRequested)
                {
                    await RefreshSessionsAsync();
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    public async Task ToggleShuffleAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        try
        {
            bool nextState = !(CurrentMedia.IsShuffleActive ?? false);
            await session.TryChangeShuffleActiveAsync(nextState);
            await RefreshSessionsAsync();
        }
        catch
        {
        }
    }

    public async Task CycleRepeatModeAsync()
    {
        var session = _activeSession;
        if (session is null) return;
        try
        {
            var next = CurrentMedia.RepeatMode switch
            {
                RepeatModeState.None => MediaPlaybackAutoRepeatMode.List,
                RepeatModeState.All => MediaPlaybackAutoRepeatMode.Track,
                _ => MediaPlaybackAutoRepeatMode.None
            };
            await session.TryChangeAutoRepeatModeAsync(next);
            await RefreshSessionsAsync();
        }
        catch
        {
        }
    }

    public bool FocusActiveApp()
    {
        if (!CurrentMedia.HasSession) return false;
        return AppNameResolver.TryFocusApp(CurrentMedia.SourceAppId);
    }

    private bool IsIgnored(GlobalSystemMediaTransportControlsSession session)
    {
        if (_ignoredAppNames.Count == 0) return false;
        string rawId = SafeGetSourceId(session);
        string display = AppNameResolver.GetDisplayName(rawId);
        return _ignoredAppNames.Contains(display) || _ignoredAppNames.Contains(rawId);
    }

    private async Task<GlobalSystemMediaTransportControlsSession?> SelectActiveSessionAsync(
        List<GlobalSystemMediaTransportControlsSession> sessions,
        GlobalSystemMediaTransportControlsSession? systemCurrent)
    {
        if (sessions.Count == 0)
        {
            _pinState = SessionPinState.None;
            return null;
        }

        string systemCurrentId = systemCurrent is not null ? SafeGetSourceId(systemCurrent) : string.Empty;
        bool[] playingFlags = new bool[sessions.Count];
        bool anyPlaying = false;
        for (int i = 0; i < sessions.Count; i++)
        {
            playingFlags[i] = IsPlaying(sessions[i]);
            if (playingFlags[i]) anyPlaying = true;
        }

        // Only inspect titles asynchronously when nothing is playing across multiple sessions,
        // avoiding ghost empty sessions with zero overhead during active playback.
        bool checkTitles = !anyPlaying && sessions.Count > 1;
        var candidates = new SessionCandidate[sessions.Count];
        for (int i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            string sourceId = SafeGetSourceId(s);
            bool isSystemCurr = systemCurrent is not null
                                && (ReferenceEquals(s, systemCurrent)
                                    || string.Equals(sourceId, systemCurrentId, StringComparison.OrdinalIgnoreCase));
            bool hasTitle = true;
            if (checkTitles)
            {
                if (ReferenceEquals(s, _activeSession))
                {
                    hasTitle = CurrentMedia.HasTitle;
                }
                else
                {
                    try
                    {
                        var props = await s.TryGetMediaPropertiesAsync();
                        hasTitle = !string.IsNullOrWhiteSpace(props?.Title);
                    }
                    catch
                    {
                        hasTitle = false;
                    }
                }
            }

            candidates[i] = new SessionCandidate(sourceId, playingFlags[i], hasTitle, isSystemCurr);
        }

        var result = SessionSelectionEngine.Select(candidates, _pinState, DateTimeOffset.UtcNow);
        _pinState = result.NextPinState;
        return result.SelectedIndex >= 0 && result.SelectedIndex < sessions.Count
            ? sessions[result.SelectedIndex]
            : null;
    }

    private async Task<MediaSessionInfo> ReadSessionInfoAsync(
        GlobalSystemMediaTransportControlsSession session,
        List<GlobalSystemMediaTransportControlsSession> allSessions)
    {
        string sourceId = SafeGetSourceId(session);
        string sourceName = AppNameResolver.GetDisplayName(sourceId);

        string title = string.Empty;
        string artist = string.Empty;
        string album = string.Empty;
        IRandomAccessStreamReference? thumbRef = null;

        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (props is not null)
            {
                title = props.Title?.Trim() ?? string.Empty;
                artist = props.Artist?.Trim() ?? string.Empty;
                album = props.AlbumTitle?.Trim() ?? string.Empty;
                thumbRef = props.Thumbnail;
            }
        }
        catch
        {
        }

        bool isPlaying = false;
        double playbackRate = 1.0;
        bool canSeek = false;
        bool canPrev = true;
        bool canNext = true;
        bool canPlayPause = true;
        bool? isShuffle = null;
        bool canShuffle = false;
        RepeatModeState repeatMode = RepeatModeState.None;
        bool canRepeat = false;

        try
        {
            var playback = session.GetPlaybackInfo();
            if (playback is not null)
            {
                isPlaying = playback.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                playbackRate = playback.PlaybackRate ?? 1.0;
                isShuffle = playback.IsShuffleActive;
                repeatMode = playback.AutoRepeatMode switch
                {
                    MediaPlaybackAutoRepeatMode.List => RepeatModeState.All,
                    MediaPlaybackAutoRepeatMode.Track => RepeatModeState.One,
                    _ => RepeatModeState.None
                };

                if (playback.Controls is not null)
                {
                    canSeek = playback.Controls.IsPlaybackPositionEnabled;
                    canPrev = playback.Controls.IsPreviousEnabled;
                    canNext = playback.Controls.IsNextEnabled;
                    canPlayPause = playback.Controls.IsPlayPauseToggleEnabled || playback.Controls.IsPlayEnabled || playback.Controls.IsPauseEnabled;
                    canShuffle = playback.Controls.IsShuffleEnabled;
                    canRepeat = playback.Controls.IsRepeatEnabled;
                }
            }
        }
        catch
        {
        }

        string trackKey = $"{sourceId}|{title}|{artist}|{album}";
        bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
        if (trackChanged)
        {
            _seekGuard.Clear();
        }

        TimeSpan position = TimeSpan.Zero;
        TimeSpan startTime = TimeSpan.Zero;
        TimeSpan endTime = TimeSpan.Zero;
        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
        DateTimeOffset lastUpdated = nowUtc;

        try
        {
            var timeline = session.GetTimelineProperties();
            if (timeline is not null)
            {
                position = timeline.Position;
                startTime = timeline.StartTime;
                endTime = timeline.EndTime;

                if (TimelineCalculator.IsValidTimestamp(timeline.LastUpdatedTime, nowUtc))
                {
                    lastUpdated = timeline.LastUpdatedTime;
                }
                else
                {
                    // Many browsers/players leave LastUpdatedTime at WinRT 1601 epoch:
                    // anchor timestamp locally whenever raw position or track changes.
                    if (!string.Equals(trackKey, _lastTimelineTrackKey, StringComparison.Ordinal)
                        || position != _lastRawTimelinePos)
                    {
                        _lastTimelineTrackKey = trackKey;
                        _lastRawTimelinePos = position;
                        _lastObservedPosUtc = nowUtc;
                    }
                    lastUpdated = _lastObservedPosUtc;
                }
            }
        }
        catch
        {
        }

        (position, lastUpdated, _) = _seekGuard.Reconcile(position, lastUpdated, nowUtc);

        BitmapSource? thumbnail = _cachedThumbnail;
        if (trackChanged || _thumbnailDirty || (_cachedThumbnail is null && thumbRef is not null))
        {
            _lastTrackKey = trackKey;
            _thumbnailDirty = false;
            var (loadedThumb, hash, length) = await LoadThumbnailAsync(thumbRef);
            if (loadedThumb is not null
                && _cachedThumbnail is not null
                && !trackChanged
                && length == _cachedThumbnailLength
                && hash == _cachedThumbnailHash)
            {
                // Identical cover payload — keep cached BitmapSource to avoid flicker/re-decode
                thumbnail = _cachedThumbnail;
            }
            else if (loadedThumb is not null || trackChanged)
            {
                thumbnail = loadedThumb;
                _cachedThumbnail = loadedThumb;
                _cachedThumbnailHash = hash;
                _cachedThumbnailLength = length;
            }
        }

        var availableNames = allSessions
            .Select(s => AppNameResolver.GetDisplayName(SafeGetSourceId(s)))
            .ToArray();

        int activeIdx = allSessions.FindIndex(s =>
            string.Equals(SafeGetSourceId(s), sourceId, StringComparison.OrdinalIgnoreCase));

        bool hasTimeline = endTime > startTime;
        // Allow seeking on valid non-livestream timelines even when Chromium briefly reports IsPlaybackPositionEnabled=false
        bool effectiveCanSeek = hasTimeline && (canSeek || (endTime - startTime) < TimeSpan.FromHours(12));

        return new MediaSessionInfo(
            HasSession: true,
            SourceAppId: sourceId,
            SourceDisplayName: sourceName,
            Title: title,
            Artist: artist,
            AlbumTitle: album,
            IsPlaying: isPlaying,
            Thumbnail: thumbnail,
            Position: position,
            StartTime: startTime,
            EndTime: endTime,
            LastUpdatedTime: lastUpdated,
            PlaybackRate: playbackRate,
            CanSeek: effectiveCanSeek,
            CanSkipPrevious: canPrev,
            CanSkipNext: canNext,
            CanPlayPause: canPlayPause,
            IsShuffleActive: isShuffle,
            CanShuffle: canShuffle,
            RepeatMode: repeatMode,
            CanRepeat: canRepeat,
            AvailableSources: availableNames,
            ActiveSessionIndex: activeIdx);
    }

    private static async Task<(BitmapSource? Image, ulong Hash, int Length)> LoadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null) return (null, 0, 0);

        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            if (stream is null || stream.Size == 0) return (null, 0, 0);

            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            int length = (int)ms.Length;
            ulong hash = ComputeSampledHash(ms.GetBuffer(), length);
            ms.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 96;
            image.StreamSource = ms;
            image.EndInit();
            image.Freeze();
            return (image, hash, length);
        }
        catch
        {
            return (null, 0, 0);
        }
    }

    private static ulong ComputeSampledHash(byte[] buffer, int length)
    {
        // Fast FNV-1a sampled hash across the image stream (avoids full re-decode on identical thumbnails)
        ulong hash = 14695981039346656037UL;
        int step = Math.Max(1, length / 512);
        for (int i = 0; i < length; i += step)
        {
            hash ^= buffer[i];
            hash *= 1099511628211UL;
        }
        return hash;
    }

    private static string SafeGetSourceId(GlobalSystemMediaTransportControlsSession session)
    {
        try { return session.SourceAppUserModelId ?? string.Empty; }
        catch { return string.Empty; }
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try { return session.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; }
        catch { return false; }
    }

    private void AttachActiveSession()
    {
        if (_activeSession is null) return;
        _activeSession.MediaPropertiesChanged += OnSessionMediaPropertiesChanged;
        _activeSession.PlaybackInfoChanged += OnSessionUpdated;
        _activeSession.TimelinePropertiesChanged += OnSessionUpdated;
    }

    private void DetachActiveSession()
    {
        if (_activeSession is null) return;
        try
        {
            _activeSession.MediaPropertiesChanged -= OnSessionMediaPropertiesChanged;
            _activeSession.PlaybackInfoChanged -= OnSessionUpdated;
            _activeSession.TimelinePropertiesChanged -= OnSessionUpdated;
        }
        catch { }
        _activeSession = null;
    }

    private void OnSessionMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        // Browsers (e.g. YouTube) often emit updated thumbnail bytes ~400ms after the title changes.
        _thumbnailDirty = true;
        _ = RefreshSessionsAsync();
    }

    private void SyncBackgroundSessionMonitors(List<GlobalSystemMediaTransportControlsSession> sessions)
    {
        for (int i = _monitoredSessions.Count - 1; i >= 0; i--)
        {
            var existing = _monitoredSessions[i];
            if (!sessions.Contains(existing))
            {
                try { existing.PlaybackInfoChanged -= OnBackgroundSessionPlaybackChanged; } catch { }
                _monitoredSessions.RemoveAt(i);
            }
        }

        foreach (var session in sessions)
        {
            if (!_monitoredSessions.Contains(session))
            {
                try
                {
                    session.PlaybackInfoChanged += OnBackgroundSessionPlaybackChanged;
                    _monitoredSessions.Add(session);
                }
                catch { }
            }
        }
    }

    private void DetachAllBackgroundSessionMonitors()
    {
        foreach (var existing in _monitoredSessions)
        {
            try { existing.PlaybackInfoChanged -= OnBackgroundSessionPlaybackChanged; } catch { }
        }
        _monitoredSessions.Clear();
    }

    private void OnBackgroundSessionPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        if (ReferenceEquals(sender, _activeSession)) return;
        _ = RefreshSessionsAsync();
    }

    private void OnManagerChanged(GlobalSystemMediaTransportControlsSessionManager sender, object args)
        => _ = RefreshSessionsAsync();

    private void OnSessionUpdated(GlobalSystemMediaTransportControlsSession sender, object args)
        => _ = RefreshSessionsAsync();

    private void Publish(MediaSessionInfo info)
    {
        CurrentMedia = info;
        MediaChanged?.Invoke(this, info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _seekReconcileCts?.Cancel();
        _seekReconcileCts?.Dispose();

        DetachAllBackgroundSessionMonitors();
        DetachActiveSession();
        if (_manager is not null)
        {
            try
            {
                _manager.SessionsChanged -= OnManagerChanged;
                _manager.CurrentSessionChanged -= OnManagerChanged;
            }
            catch { }
            _manager = null;
        }

        _refreshGate.Dispose();
    }
}

using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace TaskbarBeat.Services;

public sealed class AudioVolumeService : IDisposable
{
    private const int MaxPidCacheEntries = 128;

    private readonly object _sync = new();
    private readonly Dictionary<uint, string> _pidNameCache = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _notificationDevice;
    private bool _notificationsEnabled;
    private bool _disposed;

    public event EventHandler<(int VolumePercent, bool IsMuted)>? MasterVolumeChanged;

    public AudioVolumeService()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"AudioVolumeService init skipped: {ex.Message}");
        }
    }

    public void SetVolumeNotificationsEnabled(bool enabled)
    {
        lock (_sync)
        {
            if (_disposed || _notificationsEnabled == enabled) return;
            _notificationsEnabled = enabled;
            if (enabled)
            {
                AttachVolumeNotification();
            }
            else
            {
                DetachVolumeNotification();
            }
        }
    }

    public (int VolumePercent, bool IsMuted, bool IsAvailable) ReadVolume()
    {
        lock (_sync)
        {
            if (_disposed || _enumerator is null) return (0, false, false);

            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var ep = device.AudioEndpointVolume;
                int pct = (int)Math.Round(ep.MasterVolumeLevelScalar * 100f);
                return (Math.Clamp(pct, 0, 100), ep.Mute, true);
            }
            catch
            {
                return (0, false, false);
            }
        }
    }

    public void SetVolumePercent(int percent)
    {
        lock (_sync)
        {
            if (_disposed || _enumerator is null) return;

            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var ep = device.AudioEndpointVolume;
                ep.MasterVolumeLevelScalar = Math.Clamp(percent, 0, 100) / 100f;
                if (percent > 0 && ep.Mute)
                {
                    ep.Mute = false;
                }
            }
            catch
            {
            }
        }
    }

    public bool ToggleMute()
    {
        lock (_sync)
        {
            if (_disposed || _enumerator is null) return false;

            try
            {
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var ep = device.AudioEndpointVolume;
                ep.Mute = !ep.Mute;
                return ep.Mute;
            }
            catch
            {
                return false;
            }
        }
    }

    public (int VolumePercent, bool IsMuted, bool IsAvailable) ReadAppVolume(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId)) return (0, false, false);

        lock (_sync)
        {
            if (_disposed || _enumerator is null) return (0, false, false);

            try
            {
                var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
                if (hints.Length == 0) return (0, false, false);

                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                int count = sessions.Count;
                var result = (0, false, false);
                bool found = false;

                for (int i = 0; i < count; i++)
                {
                    using var s = sessions[i];
                    if (!found && MatchesProcessHints(s, hints))
                    {
                        var sv = s.SimpleAudioVolume;
                        int pct = (int)Math.Round(sv.Volume * 100f);
                        result = (Math.Clamp(pct, 0, 100), sv.Mute, true);
                        found = true;
                    }
                }

                return result;
            }
            catch
            {
                return (0, false, false);
            }
        }
    }

    public bool SetAppVolumePercent(string? sourceAppId, int percent)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId)) return false;

        lock (_sync)
        {
            if (_disposed || _enumerator is null) return false;

            try
            {
                var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
                if (hints.Length == 0) return false;

                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                int count = sessions.Count;
                bool updated = false;

                for (int i = 0; i < count; i++)
                {
                    using var s = sessions[i];
                    if (MatchesProcessHints(s, hints))
                    {
                        s.SimpleAudioVolume.Volume = Math.Clamp(percent, 0, 100) / 100f;
                        if (percent > 0 && s.SimpleAudioVolume.Mute)
                        {
                            s.SimpleAudioVolume.Mute = false;
                        }
                        updated = true;
                    }
                }

                return updated;
            }
            catch
            {
                return false;
            }
        }
    }

    public (bool Handled, bool IsMuted) ToggleAppMute(string? sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId)) return (false, false);

        lock (_sync)
        {
            if (_disposed || _enumerator is null) return (false, false);

            try
            {
                var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
                if (hints.Length == 0) return (false, false);

                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                int count = sessions.Count;
                bool? newMute = null;

                for (int i = 0; i < count; i++)
                {
                    using var s = sessions[i];
                    if (MatchesProcessHints(s, hints))
                    {
                        newMute ??= !s.SimpleAudioVolume.Mute;
                        s.SimpleAudioVolume.Mute = newMute.Value;
                    }
                }

                return newMute.HasValue ? (true, newMute.Value) : (false, false);
            }
            catch
            {
                return (false, false);
            }
        }
    }

    private bool MatchesProcessHints(AudioSessionControl session, string[] hints)
    {
        try
        {
            uint pid = session.GetProcessID;
            if (pid == 0) return false;

            if (!_pidNameCache.TryGetValue(pid, out string? procName))
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
                if (_pidNameCache.Count >= MaxPidCacheEntries)
                {
                    _pidNameCache.Clear();
                }
                _pidNameCache[pid] = procName;
            }

            foreach (string hint in hints)
            {
                if (procName.Contains(hint, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    private void AttachVolumeNotification()
    {
        if (_enumerator is null || _notificationDevice is not null) return;
        try
        {
            _notificationDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            _notificationDevice.AudioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
        }
        catch
        {
            _notificationDevice = null;
        }
    }

    private void DetachVolumeNotification()
    {
        try
        {
            if (_notificationDevice is not null)
            {
                _notificationDevice.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
                _notificationDevice.Dispose();
                _notificationDevice = null;
            }
        }
        catch
        {
            _notificationDevice = null;
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        if (_disposed) return;
        int pct = Math.Clamp((int)Math.Round(data.MasterVolume * 100f), 0, 100);
        MasterVolumeChanged?.Invoke(this, (pct, data.Muted));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_sync)
        {
            DetachVolumeNotification();
            _pidNameCache.Clear();
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}

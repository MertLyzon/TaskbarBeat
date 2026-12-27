using System.Diagnostics;
using NAudio.CoreAudioApi;

namespace TaskbarBeat.Services;

public sealed class AudioVolumeService : IDisposable
{
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _notificationDevice;
    private bool _disposed;

    public event EventHandler<(int VolumePercent, bool IsMuted)>? MasterVolumeChanged;

    public AudioVolumeService()
    {
        try
        {
            _enumerator = new MMDeviceEnumerator();
            AttachVolumeNotification();
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"AudioVolumeService init skipped: {ex.Message}");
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
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var session = FindMatchingAudioSession(device, sourceAppId);
                if (session is null) return (0, false, false);

                var sv = session.SimpleAudioVolume;
                int pct = (int)Math.Round(sv.Volume * 100f);
                return (Math.Clamp(pct, 0, 100), sv.Mute, true);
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
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var sessions = device.AudioSessionManager.Sessions;
                var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
                bool updated = false;

                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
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
                using var device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var session = FindMatchingAudioSession(device, sourceAppId);
                if (session is null) return (false, false);

                bool newMute = !session.SimpleAudioVolume.Mute;
                var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
                var sessions = device.AudioSessionManager.Sessions;
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    if (MatchesProcessHints(s, hints))
                    {
                        s.SimpleAudioVolume.Mute = newMute;
                    }
                }

                return (true, newMute);
            }
            catch
            {
                return (false, false);
            }
        }
    }

    private static AudioSessionControl? FindMatchingAudioSession(MMDevice device, string sourceAppId)
    {
        var hints = AppNameResolver.Resolve(sourceAppId).ProcessHints;
        if (hints.Length == 0) return null;

        var sessions = device.AudioSessionManager.Sessions;
        for (int i = 0; i < sessions.Count; i++)
        {
            var s = sessions[i];
            if (MatchesProcessHints(s, hints))
            {
                return s;
            }
        }
        return null;
    }

    private static bool MatchesProcessHints(AudioSessionControl session, string[] hints)
    {
        try
        {
            uint pid = session.GetProcessID;
            if (pid == 0) return false;
            using var proc = Process.GetProcessById((int)pid);
            string procName = proc.ProcessName;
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
        if (_enumerator is null) return;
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
            }

            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}

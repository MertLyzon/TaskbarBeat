using NAudio.CoreAudioApi;

namespace TaskbarBeat.Services;

public sealed class AudioVolumeService : IDisposable
{
    private readonly object _sync = new();
    private MMDeviceEnumerator? _enumerator;
    private bool _disposed;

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

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_sync)
        {
            _enumerator?.Dispose();
            _enumerator = null;
        }
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace TaskbarBeat.Services;

public sealed record AudioOutputDeviceInfo(
    string Id,
    string FriendlyName,
    string ShortName,
    bool IsDefault);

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

    public static string ShortenDeviceName(string? friendlyName)
    {
        string raw = (friendlyName ?? string.Empty).Trim();
        if (raw.Length == 0) return "Audio Output";

        int parenStart = raw.IndexOf('(');
        int parenEnd = raw.LastIndexOf(')');
        if (parenStart > 0 && parenEnd > parenStart + 1)
        {
            string outer = raw[..parenStart].Trim();
            string inner = raw[(parenStart + 1)..parenEnd].Trim();

            bool genericOuter = outer.Equals("Speakers", StringComparison.OrdinalIgnoreCase)
                                || outer.Equals("Hoparlör", StringComparison.OrdinalIgnoreCase)
                                || outer.Equals("Headphones", StringComparison.OrdinalIgnoreCase)
                                || outer.Equals("Kulaklık", StringComparison.OrdinalIgnoreCase)
                                || outer.Equals("Headset", StringComparison.OrdinalIgnoreCase)
                                || outer.Equals("Output", StringComparison.OrdinalIgnoreCase);

            if (genericOuter && inner.Length > 0)
            {
                string cleanInner = inner.Replace("High Definition Audio", "HD Audio", StringComparison.OrdinalIgnoreCase)
                                         .Replace("Technology", string.Empty, StringComparison.OrdinalIgnoreCase)
                                         .Trim();
                if (cleanInner.Length > 24) cleanInner = cleanInner[..23].TrimEnd() + "…";
                return $"{outer} ({cleanInner})";
            }

            if (outer.Length > 28) outer = outer[..27].TrimEnd() + "…";
            return outer;
        }

        return raw.Length > 30 ? raw[..29].TrimEnd() + "…" : raw;
    }

    public IReadOnlyList<AudioOutputDeviceInfo> GetActiveOutputDevices()
    {
        lock (_sync)
        {
            if (_disposed || _enumerator is null) return [];

            try
            {
                string defaultId = string.Empty;
                try
                {
                    using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                    defaultId = def.ID;
                }
                catch
                {
                }

                var list = new List<AudioOutputDeviceInfo>();
                var collection = _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
                foreach (var dev in collection)
                {
                    using (dev)
                    {
                        string name = dev.FriendlyName ?? dev.ID;
                        bool isDef = !string.IsNullOrEmpty(defaultId)
                                     && string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase);
                        list.Add(new AudioOutputDeviceInfo(dev.ID, name, ShortenDeviceName(name), isDef));
                    }
                }

                return list
                    .OrderByDescending(d => d.IsDefault)
                    .ThenBy(d => d.ShortName, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"GetActiveOutputDevices failed: {ex.Message}");
                return [];
            }
        }
    }

    public bool SetDefaultOutputDevice(string? deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;

        lock (_sync)
        {
            if (_disposed) return false;

            object? comObj = null;
            try
            {
                comObj = new PolicyConfigClient();
                if (comObj is not IPolicyConfig policy) return false;

                int hr0 = policy.SetDefaultEndpoint(deviceId, 0); // eConsole
                int hr1 = policy.SetDefaultEndpoint(deviceId, 1); // eMultimedia
                int hr2 = policy.SetDefaultEndpoint(deviceId, 2); // eCommunications

                if (_notificationsEnabled)
                {
                    DetachVolumeNotification();
                    AttachVolumeNotification();
                }

                return hr0 == 0 && hr1 == 0 && hr2 == 0;
            }
            catch (Exception ex)
            {
                LoggerService.Warn($"SetDefaultOutputDevice failed: {ex.Message}");
                return false;
            }
            finally
            {
                if (comObj is not null && Marshal.IsComObject(comObj))
                {
                    try { Marshal.FinalReleaseComObject(comObj); } catch { }
                }
            }
        }
    }

    [ComImport]
    [Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private sealed class PolicyConfigClient
    {
    }

    [ComImport]
    [Guid("f8679f50-850a-41cf-9c72-430f290290c8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string wszDeviceId, int eRole);
        [PreserveSig] int SetEndpointVisibility(string pszDeviceName, bool bVisible);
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

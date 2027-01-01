using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public sealed class SettingsService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppRunName = "TaskbarBeat";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    private readonly string _settingsFilePath;
    private readonly object _flushLock = new();
    private System.Threading.Timer? _deferredWriteTimer;
    private bool _hasPendingDiskWrite;

    public AppSettings Current { get; private set; }
    public event EventHandler<AppSettings>? SettingsChanged;

    public SettingsService()
        : this(GetDefaultSettingsPath())
    {
    }

    public SettingsService(string settingsFilePath)
    {
        _settingsFilePath = settingsFilePath;
        Current = LoadFromDisk();
    }

    public static string GetDefaultSettingsPath()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return Path.Combine(appData, "TaskbarBeat", "settings.json");
    }

    public void Save(AppSettings settings)
    {
        bool startChanged = Current.StartWithWindows != settings.StartWithWindows;
        settings.Clamp();
        Current = settings.Clone();

        lock (_flushLock)
        {
            _deferredWriteTimer?.Dispose();
            _deferredWriteTimer = null;
            _hasPendingDiskWrite = false;
        }

        WriteCurrentToDisk();

        if (startChanged && _settingsFilePath == GetDefaultSettingsPath())
        {
            ApplyStartWithWindows(Current.StartWithWindows);
        }

        SettingsChanged?.Invoke(this, Current.Clone());
    }

    public void SaveLive(AppSettings settings)
    {
        bool startChanged = Current.StartWithWindows != settings.StartWithWindows;
        settings.Clamp();
        Current = settings.Clone();

        if (startChanged && _settingsFilePath == GetDefaultSettingsPath())
        {
            ApplyStartWithWindows(Current.StartWithWindows);
        }

        lock (_flushLock)
        {
            _hasPendingDiskWrite = true;
            if (_deferredWriteTimer is null)
            {
                _deferredWriteTimer = new System.Threading.Timer(_ => FlushPendingSave(), null, 250, Timeout.Infinite);
            }
            else
            {
                _deferredWriteTimer.Change(250, Timeout.Infinite);
            }
        }

        SettingsChanged?.Invoke(this, Current.Clone());
    }

    public void FlushPendingSave()
    {
        lock (_flushLock)
        {
            if (!_hasPendingDiskWrite) return;
            _hasPendingDiskWrite = false;
            _deferredWriteTimer?.Dispose();
            _deferredWriteTimer = null;
        }

        WriteCurrentToDisk();
    }

    private void WriteCurrentToDisk()
    {
        string? directory = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(Current, JsonOptions);
        string tmpPath = _settingsFilePath + ".tmp";
        try
        {
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, _settingsFilePath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tmpPath)) File.Delete(tmpPath);
            }
            catch { }
            File.WriteAllText(_settingsFilePath, json);
        }
    }

    public void Update(Action<AppSettings> mutator)
    {
        var copy = Current.Clone();
        mutator(copy);
        Save(copy);
    }

    public void ResetDefaults()
    {
        Save(new AppSettings());
    }

    public void ExportToFile(string destinationPath)
    {
        string? directory = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(destinationPath, json);
    }

    public AppSettings ImportFromFile(string sourcePath)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
        {
            throw new FileNotFoundException("Settings file not found.", sourcePath);
        }

        string json = File.ReadAllText(sourcePath);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Settings file must contain a JSON object.");
        }

        var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                     ?? throw new InvalidDataException("Settings file could not be deserialized.");

        loaded.Clamp();
        Save(loaded);
        return Current.Clone();
    }

    public static bool IsStartWithWindowsEnabled()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(AppRunName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return false;
        }
    }

    public static void ApplyStartWithWindows(bool enabled)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null) return;

            if (enabled)
            {
                string? exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                {
                    key.SetValue(AppRunName, $"\"{exePath}\"");
                }
            }
            else
            {
                key.DeleteValue(AppRunName, throwOnMissingValue: false);
            }
        }
        catch
        {
            // Ignore registry permission errors gracefully
        }
    }

    private AppSettings LoadFromDisk()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                string json = File.ReadAllText(_settingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.Clamp();
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to defaults on corrupted JSON
        }

        var defaults = new AppSettings();
        try
        {
            if (_settingsFilePath == GetDefaultSettingsPath())
            {
                defaults.StartWithWindows = IsStartWithWindowsEnabled();
            }

            string? dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(defaults, JsonOptions));
        }
        catch
        {
            // Ignore write errors during startup
        }

        return defaults;
    }
}

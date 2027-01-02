using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using TaskbarBeat.Interop;
using TaskbarBeat.Models;

namespace TaskbarBeat.Services;

public enum UpdateInstallMode
{
    Installer,
    Portable
}

public readonly record struct AutoUpdateApplyResult(
    bool Started,
    string? ErrorMessage,
    bool DeferredForFullscreen = false);

internal sealed class UpdateAttemptState
{
    public string LastAttemptedVersion { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public string LastAttemptUtc { get; set; } = string.Empty;
}

/// <summary>
/// Periodically checks GitHub Releases, downloads and SHA-256 verifies the appropriate update
/// artifact (Installer EXE or Portable ZIP), defers silent installation while fullscreen apps
/// are running, and seamlessly applies &amp; relaunches the new version.
/// </summary>
public sealed class AutoUpdateService : IDisposable
{
    private const string StateFileName = "update_state.json";
    private static readonly TimeSpan InitialCheckDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TimerPollInterval = TimeSpan.FromMinutes(30);

    private static readonly HttpClient DownloadClient = CreateDownloadClient();

    private readonly SettingsService _settingsService;
    private readonly Action _requestApplicationExit;
    private readonly string _updatesDir;
    private readonly SemaphoreSlim _checkLock = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private System.Threading.Timer? _timer;
    private bool _hasDeferredUpdate;
    private bool _disposed;

    public AutoUpdateService(
        SettingsService settingsService,
        Action requestApplicationExit,
        string? updatesDir = null)
    {
        _settingsService = settingsService;
        _requestApplicationExit = requestApplicationExit;
        _updatesDir = updatesDir ?? GetDefaultUpdatesDirectory();
    }

    public static string GetDefaultUpdatesDirectory()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "TaskbarBeat", "updates");
    }

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UpdateCheckService.GetUserAgent());
        return client;
    }

    public static UpdateInstallMode DetectInstallMode(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath)) return UpdateInstallMode.Portable;
        string? dir = Path.GetDirectoryName(executablePath);
        if (string.IsNullOrWhiteSpace(dir)) return UpdateInstallMode.Portable;
        return File.Exists(Path.Combine(dir, "unins000.exe"))
            ? UpdateInstallMode.Installer
            : UpdateInstallMode.Portable;
    }

    public static bool ShouldCheckNow(AppSettings settings, DateTime utcNow)
    {
        if (!settings.AutoUpdateEnabled) return false;
        if (string.IsNullOrWhiteSpace(settings.LastUpdateCheckUtc)) return true;
        if (!DateTime.TryParse(
                settings.LastUpdateCheckUtc,
                null,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal,
                out var lastCheck))
        {
            return true;
        }

        int intervalHours = Math.Clamp(settings.AutoUpdateIntervalHours, 1, 168);
        return (utcNow - lastCheck).TotalHours >= intervalHours;
    }

    public static string ComputeFileSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool ValidateDownloadedArtifact(
        string filePath,
        UpdateInstallMode mode,
        string? expectedSha256,
        out string? error)
    {
        error = null;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = "Downloaded update file does not exist.";
            return false;
        }

        var info = new FileInfo(filePath);
        if (info.Length == 0)
        {
            error = "Downloaded update file is empty.";
            return false;
        }

        try
        {
            if (mode == UpdateInstallMode.Installer)
            {
                using var fs = File.OpenRead(filePath);
                if (fs.Length < 2 || fs.ReadByte() != 0x4D || fs.ReadByte() != 0x5A)
                {
                    error = "Installer file is not a valid Windows executable (missing MZ header).";
                    return false;
                }
            }
            else
            {
                using var archive = ZipFile.OpenRead(filePath);
                bool hasExe = archive.Entries.Any(e =>
                    string.Equals(Path.GetFileName(e.FullName), "TaskbarBeat.exe", StringComparison.OrdinalIgnoreCase));
                if (!hasExe)
                {
                    error = "Portable archive does not contain TaskbarBeat.exe.";
                    return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(expectedSha256))
            {
                string actual = ComputeFileSha256(filePath);
                if (!string.Equals(actual, expectedSha256.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    error = $"SHA-256 mismatch (expected {expectedSha256}, got {actual}).";
                    return false;
                }
            }

            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public static string BuildInstallerArguments()
        => "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /AUTORESTART";

    public static string BuildPortableSwapScript(
        int waitPid,
        string stagedExePath,
        string targetExePath,
        string stagingDir)
    {
        string Esc(string s) => s.Replace("'", "''", StringComparison.Ordinal);
        return $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            $waitPid = {{waitPid}}
            $staged = '{{Esc(stagedExePath)}}'
            $target = '{{Esc(targetExePath)}}'
            $stagingDir = '{{Esc(stagingDir)}}'
            for ($i = 0; $i -lt 40; $i++) {
                if (-not (Get-Process -Id $waitPid -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 500
            }
            $copied = $false
            for ($j = 0; $j -lt 10; $j++) {
                try {
                    Copy-Item -Path $staged -Destination $target -Force -ErrorAction Stop
                    $copied = $true
                    break
                } catch {
                    Start-Sleep -Milliseconds 500
                }
            }
            if ($copied -and (Test-Path $target)) {
                Start-Process -FilePath $target
            }
            if (Test-Path $stagingDir) {
                Remove-Item -Path $stagingDir -Recurse -Force -ErrorAction SilentlyContinue
            }
            Remove-Item -Path $PSCommandPath -Force -ErrorAction SilentlyContinue
            """;
    }

    public void Start()
    {
        if (_disposed || _timer is not null) return;

        Version current = UpdateCheckService.GetCurrentVersion();
        CleanupStaleUpdates($"{current.Major}.{current.Minor}.{current.Build}");

        _timer = new System.Threading.Timer(
            _ => _ = RunBackgroundTickAsync(),
            state: null,
            dueTime: InitialCheckDelay,
            period: TimerPollInterval);
    }

    private async Task RunBackgroundTickAsync()
    {
        if (_disposed || _disposeCts.IsCancellationRequested) return;
        if (!_settingsService.Current.AutoUpdateEnabled) return;

        if (!_hasDeferredUpdate && !ShouldCheckNow(_settingsService.Current, DateTime.UtcNow))
        {
            return;
        }

        try
        {
            await CheckAndInstallAsync(isManual: false, statusProgress: null, _disposeCts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Background auto-update check failed: {ex.Message}");
        }
    }

    public bool CanAttemptAutoInstall(string targetVersion, int maxAttempts = 2)
    {
        var state = LoadState();
        if (!string.Equals(state.LastAttemptedVersion, targetVersion, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        return state.AttemptCount < Math.Max(1, maxAttempts);
    }

    public void RecordInstallAttempt(string targetVersion)
    {
        var state = LoadState();
        if (string.Equals(state.LastAttemptedVersion, targetVersion, StringComparison.OrdinalIgnoreCase))
        {
            state.AttemptCount++;
        }
        else
        {
            state.LastAttemptedVersion = targetVersion;
            state.AttemptCount = 1;
        }
        state.LastAttemptUtc = DateTime.UtcNow.ToString("O");
        SaveState(state);
    }

    public void CleanupStaleUpdates(string currentVersion)
    {
        try
        {
            if (!Directory.Exists(_updatesDir)) return;

            var state = LoadState();
            if (Version.TryParse(currentVersion, out var curr)
                && Version.TryParse(state.LastAttemptedVersion, out var lastAttempted)
                && curr >= lastAttempted)
            {
                string statePath = Path.Combine(_updatesDir, StateFileName);
                if (File.Exists(statePath))
                {
                    File.Delete(statePath);
                }

                foreach (string file in Directory.GetFiles(_updatesDir))
                {
                    string name = Path.GetFileName(file);
                    if (name.StartsWith("TaskbarBeat-", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
                        || name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(file); } catch { }
                    }
                }

                foreach (string dir in Directory.GetDirectories(_updatesDir, "staging_*"))
                {
                    try { Directory.Delete(dir, recursive: true); } catch { }
                }
            }
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"CleanupStaleUpdates failed: {ex.Message}");
        }
    }

    public async Task<(UpdateCheckResult Check, AutoUpdateApplyResult Apply)> CheckAndInstallAsync(
        bool isManual,
        IProgress<string>? statusProgress = null,
        CancellationToken ct = default)
    {
        bool tr = _settingsService.Current.Language == AppLanguage.Turkish;
        if (!await _checkLock.WaitAsync(0, ct))
        {
            return (
                new UpdateCheckResult(false, GetCurrentVersionText(), GetCurrentVersionText(), string.Empty, null),
                new AutoUpdateApplyResult(false, tr ? "Güncelleme işlemi zaten sürüyor." : "Update check already in progress."));
        }

        try
        {
            statusProgress?.Report(tr ? "Güncellemeler denetleniyor..." : "Checking for updates...");
            var check = await UpdateCheckService.CheckForUpdatesAsync(ct);

            if (!string.IsNullOrWhiteSpace(check.ErrorMessage))
            {
                return (check, new AutoUpdateApplyResult(false, check.ErrorMessage));
            }

            _settingsService.Update(s => s.LastUpdateCheckUtc = DateTime.UtcNow.ToString("O"));

            if (!check.UpdateAvailable)
            {
                _hasDeferredUpdate = false;
                return (check, new AutoUpdateApplyResult(false, null));
            }

            if (!isManual && !CanAttemptAutoInstall(check.LatestVersion))
            {
                LoggerService.Warn($"Auto-update skipped for v{check.LatestVersion}: max retry attempts reached.");
                return (check, new AutoUpdateApplyResult(false, "Max auto-update attempts reached for this version."));
            }

            var mode = DetectInstallMode(Environment.ProcessPath);
            string? downloadUrl = mode == UpdateInstallMode.Installer
                ? (check.InstallerDownloadUrl ?? check.PortableZipDownloadUrl)
                : (check.PortableZipDownloadUrl ?? check.InstallerDownloadUrl);

            if (mode == UpdateInstallMode.Portable && downloadUrl == check.InstallerDownloadUrl && downloadUrl is not null)
            {
                mode = UpdateInstallMode.Installer;
            }
            else if (mode == UpdateInstallMode.Installer && downloadUrl == check.PortableZipDownloadUrl && downloadUrl is not null)
            {
                mode = UpdateInstallMode.Portable;
            }

            if (string.IsNullOrWhiteSpace(downloadUrl) || !UpdateCheckService.IsTrustedDownloadUrl(downloadUrl))
            {
                return (check, new AutoUpdateApplyResult(false, null));
            }

            if (!isManual && IsFullscreenOrPresentationActive())
            {
                _hasDeferredUpdate = true;
                LoggerService.Info($"Deferring auto-update to v{check.LatestVersion} until fullscreen ends.");
                return (check, new AutoUpdateApplyResult(false, null, DeferredForFullscreen: true));
            }

            Directory.CreateDirectory(_updatesDir);
            string fileName = Path.GetFileName(new Uri(downloadUrl).AbsolutePath);
            string targetPath = Path.Combine(_updatesDir, fileName);
            string partPath = targetPath + ".part";

            string? expectedSha256 = null;
            if (!string.IsNullOrWhiteSpace(check.ChecksumsDownloadUrl))
            {
                expectedSha256 = await UpdateCheckService.FetchExpectedSha256Async(check.ChecksumsDownloadUrl, fileName, ct);
            }

            if (!ValidateDownloadedArtifact(targetPath, mode, expectedSha256, out _))
            {
                statusProgress?.Report(tr
                    ? $"v{check.LatestVersion} indiriliyor..."
                    : $"Downloading v{check.LatestVersion}...");
                await DownloadFileWithProgressAsync(downloadUrl, partPath, check.LatestVersion, tr, statusProgress, ct);

                if (!ValidateDownloadedArtifact(partPath, mode, expectedSha256, out string? validationError))
                {
                    try { if (File.Exists(partPath)) File.Delete(partPath); } catch { }
                    LoggerService.Warn($"Downloaded update failed verification: {validationError}");
                    return (check, new AutoUpdateApplyResult(false, validationError));
                }

                File.Move(partPath, targetPath, overwrite: true);
            }

            if (!isManual && IsFullscreenOrPresentationActive())
            {
                _hasDeferredUpdate = true;
                return (check, new AutoUpdateApplyResult(false, null, DeferredForFullscreen: true));
            }

            statusProgress?.Report(tr
                ? $"v{check.LatestVersion} kuruluyor..."
                : $"Installing v{check.LatestVersion}...");

            RecordInstallAttempt(check.LatestVersion);
            _settingsService.FlushPendingSave();

            bool started = mode == UpdateInstallMode.Installer
                ? LaunchInstaller(targetPath)
                : LaunchPortableSwapper(targetPath);

            if (!started)
            {
                return (check, new AutoUpdateApplyResult(false, tr ? "Güncelleme başlatılamadı." : "Could not start updater."));
            }

            _hasDeferredUpdate = false;
            LoggerService.Info($"Auto-update to v{check.LatestVersion} ({mode}) launched; exiting current instance.");
            _requestApplicationExit();
            return (check, new AutoUpdateApplyResult(true, null));
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Auto-update error: {ex.Message}");
            return (
                new UpdateCheckResult(false, GetCurrentVersionText(), GetCurrentVersionText(), string.Empty, ex.Message),
                new AutoUpdateApplyResult(false, ex.Message));
        }
        finally
        {
            _checkLock.Release();
        }
    }

    private static async Task DownloadFileWithProgressAsync(
        string url,
        string destinationPartPath,
        string version,
        bool tr,
        IProgress<string>? statusProgress,
        CancellationToken ct)
    {
        using var resp = await DownloadClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long totalBytes = resp.Content.Headers.ContentLength ?? -1;
        await using var source = await resp.Content.ReadAsStreamAsync(ct);
        await using var dest = new FileStream(destinationPartPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        byte[] buffer = new byte[81920];
        long totalRead = 0;
        int lastPct = -1;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            await dest.WriteAsync(buffer.AsMemory(0, read), ct);
            totalRead += read;
            if (totalBytes > 0 && statusProgress is not null)
            {
                int pct = (int)Math.Clamp((totalRead * 100L) / totalBytes, 0, 100);
                if (pct >= lastPct + 5 || pct == 100)
                {
                    lastPct = pct;
                    statusProgress.Report(tr
                        ? $"v{version} indiriliyor... %{pct}"
                        : $"Downloading v{version}... {pct}%");
                }
            }
        }
    }

    private static bool LaunchInstaller(string installerPath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = installerPath,
                Arguments = BuildInstallerArguments(),
                UseShellExecute = true
            };
            return Process.Start(psi) is not null;
        }
        catch (Exception ex)
        {
            LoggerService.Error("Failed to launch silent update installer.", ex);
            return false;
        }
    }

    private bool LaunchPortableSwapper(string zipPath)
    {
        try
        {
            string? targetExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(targetExe)) return false;

            string stagingDir = Path.Combine(_updatesDir, $"staging_{Guid.NewGuid():N}");
            Directory.CreateDirectory(stagingDir);
            ZipFile.ExtractToDirectory(zipPath, stagingDir, overwriteFiles: true);

            string? stagedExe = Directory.GetFiles(stagingDir, "TaskbarBeat.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (string.IsNullOrWhiteSpace(stagedExe)) return false;

            string scriptPath = Path.Combine(_updatesDir, $"apply_update_{Guid.NewGuid():N}.ps1");
            File.WriteAllText(scriptPath, BuildPortableSwapScript(Environment.ProcessId, stagedExe, targetExe, stagingDir));

            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true
            };
            return Process.Start(psi) is not null;
        }
        catch (Exception ex)
        {
            LoggerService.Error("Failed to launch portable auto-updater.", ex);
            return false;
        }
    }

    private static bool IsFullscreenOrPresentationActive()
    {
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
            {
                return state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                    or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            }
        }
        catch
        {
        }
        return false;
    }

    private UpdateAttemptState LoadState()
    {
        try
        {
            string path = Path.Combine(_updatesDir, StateFileName);
            if (!File.Exists(path)) return new UpdateAttemptState();
            return JsonSerializer.Deserialize<UpdateAttemptState>(File.ReadAllText(path)) ?? new UpdateAttemptState();
        }
        catch
        {
            return new UpdateAttemptState();
        }
    }

    private void SaveState(UpdateAttemptState state)
    {
        try
        {
            Directory.CreateDirectory(_updatesDir);
            string path = Path.Combine(_updatesDir, StateFileName);
            File.WriteAllText(path, JsonSerializer.Serialize(state));
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Failed to persist update state: {ex.Message}");
        }
    }

    private static string GetCurrentVersionText()
    {
        var v = UpdateCheckService.GetCurrentVersion();
        return $"{v.Major}.{v.Minor}.{v.Build}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _disposeCts.Cancel(); } catch { }
        _timer?.Dispose();
        _timer = null;
        _disposeCts.Dispose();
        _checkLock.Dispose();
    }
}

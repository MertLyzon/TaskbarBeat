using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace TaskbarBeat.Services;

public readonly record struct UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage,
    string? InstallerDownloadUrl = null,
    long InstallerSizeBytes = 0,
    string? PortableZipDownloadUrl = null,
    long PortableZipSizeBytes = 0,
    string? ChecksumsDownloadUrl = null);

public static class UpdateCheckService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/MertLyzon/TaskbarBeat/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/MertLyzon/TaskbarBeat/releases/latest";
    private const string TrustedRepoDownloadPrefix = "/MertLyzon/TaskbarBeat/releases/download/";

    private static readonly HttpClient Http = CreateClient();

    internal static string GetUserAgent()
    {
        var v = GetCurrentVersion();
        return $"TaskbarBeat/{v.Major}.{v.Minor}.{v.Build}";
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(GetUserAgent());
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? new Version(3, 1, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    public static bool IsTrustedDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string host = uri.Host;
        if (string.Equals(host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            return uri.AbsolutePath.StartsWith(TrustedRepoDownloadPrefix, StringComparison.OrdinalIgnoreCase);
        }

        return string.Equals(host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
               || string.Equals(host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    public static UpdateCheckResult ParseReleaseJson(string json, Version currentVersion)
    {
        var normalizedCurrent = new Version(currentVersion.Major, currentVersion.Minor, Math.Max(0, currentVersion.Build));
        string currentText = $"{normalizedCurrent.Major}.{normalizedCurrent.Minor}.{normalizedCurrent.Build}";

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
            string cleanTag = tag.Trim().TrimStart('v', 'V');

            string? installerUrl = null;
            long installerSize = 0;
            string? portableUrl = null;
            long portableSize = 0;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assetsEl) && assetsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assetsEl.EnumerateArray())
                {
                    string name = asset.TryGetProperty("name", out var nameEl) ? (nameEl.GetString() ?? string.Empty) : string.Empty;
                    string dlUrl = asset.TryGetProperty("browser_download_url", out var dlEl) ? (dlEl.GetString() ?? string.Empty) : string.Empty;
                    long size = asset.TryGetProperty("size", out var sizeEl) && sizeEl.TryGetInt64(out long parsedSize) ? parsedSize : 0;

                    if (!IsTrustedDownloadUrl(dlUrl)) continue;

                    if (name.StartsWith("TaskbarBeat-Setup-", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        installerUrl = dlUrl;
                        installerSize = size;
                    }
                    else if (name.StartsWith("TaskbarBeat-", StringComparison.OrdinalIgnoreCase)
                             && name.EndsWith("-win-x64-portable.zip", StringComparison.OrdinalIgnoreCase))
                    {
                        portableUrl = dlUrl;
                        portableSize = size;
                    }
                    else if (string.Equals(name, "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase))
                    {
                        checksumsUrl = dlUrl;
                    }
                }
            }

            if (Version.TryParse(cleanTag, out var latest))
            {
                var normalizedLatest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
                return new UpdateCheckResult(
                    UpdateAvailable: normalizedLatest > normalizedCurrent,
                    CurrentVersion: currentText,
                    LatestVersion: $"{normalizedLatest.Major}.{normalizedLatest.Minor}.{normalizedLatest.Build}",
                    ReleaseUrl: htmlUrl,
                    ErrorMessage: null,
                    InstallerDownloadUrl: installerUrl,
                    InstallerSizeBytes: installerSize,
                    PortableZipDownloadUrl: portableUrl,
                    PortableZipSizeBytes: portableSize,
                    ChecksumsDownloadUrl: checksumsUrl);
            }

            return new UpdateCheckResult(false, currentText, currentText, htmlUrl, "Invalid tag format");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, currentText, currentText, ReleasesPageUrl, ex.Message);
        }
    }

    public static string? ParseSha256Sums(string content, string fileName)
    {
        if (string.IsNullOrWhiteSpace(content) || string.IsNullOrWhiteSpace(fileName)) return null;
        string target = Path.GetFileName(fileName.Trim());

        foreach (string rawLine in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length < 66) continue;

            int sep = line.IndexOfAny([' ', '\t']);
            if (sep != 64) continue;

            string hash = line[..64];
            if (!IsHexString(hash)) continue;

            string entryName = line[(sep + 1)..].Trim().TrimStart('*');
            entryName = Path.GetFileName(entryName);
            if (string.Equals(entryName, target, StringComparison.OrdinalIgnoreCase))
            {
                return hash.ToLowerInvariant();
            }
        }

        return null;
    }

    private static bool IsHexString(string value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            bool ok = (c >= '0' && c <= '9')
                      || (c >= 'a' && c <= 'f')
                      || (c >= 'A' && c <= 'F');
            if (!ok) return false;
        }
        return true;
    }

    public static async Task<string?> FetchExpectedSha256Async(string checksumsUrl, string fileName, CancellationToken ct = default)
    {
        if (!IsTrustedDownloadUrl(checksumsUrl)) return null;
        try
        {
            using var resp = await Http.GetAsync(checksumsUrl, ct);
            if (!resp.IsSuccessStatusCode) return null;
            string text = await resp.Content.ReadAsStringAsync(ct);
            return ParseSha256Sums(text, fileName);
        }
        catch (Exception ex)
        {
            LoggerService.Warn($"Could not fetch SHA256SUMS.txt: {ex.Message}");
            return null;
        }
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(CancellationToken ct = default)
    {
        Version current = GetCurrentVersion();
        string currentText = $"{current.Major}.{current.Minor}.{current.Build}";

        try
        {
            using var resp = await Http.GetAsync(LatestReleaseApiUrl, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(false, currentText, currentText, ReleasesPageUrl, $"HTTP {(int)resp.StatusCode}");
            }

            string json = await resp.Content.ReadAsStringAsync(ct);
            return ParseReleaseJson(json, current);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, currentText, currentText, ReleasesPageUrl, ex.Message);
        }
    }
}

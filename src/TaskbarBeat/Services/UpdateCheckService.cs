using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace TaskbarBeat.Services;

public readonly record struct UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string? ErrorMessage);

public static class UpdateCheckService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/MertLyzon/TaskbarBeat/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/MertLyzon/TaskbarBeat/releases/latest";

    private static readonly HttpClient Http = CreateClient();

    internal static string GetUserAgent()
    {
        var v = GetCurrentVersion();
        return $"TaskbarBeat/{v.Major}.{v.Minor}.{v.Build}";
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(GetUserAgent());
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version GetCurrentVersion()
    {
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        return v is null ? new Version(2, 2, 0) : new Version(v.Major, v.Minor, Math.Max(0, v.Build));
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
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            string tag = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty) : string.Empty;
            string htmlUrl = root.TryGetProperty("html_url", out var urlEl) ? (urlEl.GetString() ?? ReleasesPageUrl) : ReleasesPageUrl;
            string cleanTag = tag.Trim().TrimStart('v', 'V');

            if (Version.TryParse(cleanTag, out var latest))
            {
                var normalizedLatest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
                return new UpdateCheckResult(
                    UpdateAvailable: normalizedLatest > current,
                    CurrentVersion: currentText,
                    LatestVersion: $"{normalizedLatest.Major}.{normalizedLatest.Minor}.{normalizedLatest.Build}",
                    ReleaseUrl: htmlUrl,
                    ErrorMessage: null);
            }

            return new UpdateCheckResult(false, currentText, currentText, htmlUrl, "Invalid tag format");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, currentText, currentText, ReleasesPageUrl, ex.Message);
        }
    }
}

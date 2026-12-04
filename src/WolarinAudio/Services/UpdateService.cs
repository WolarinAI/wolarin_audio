using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace WolarinAudio.Services;

public sealed record UpdateCheckResult(
    bool Success,
    bool IsUpdateAvailable,
    string CurrentVersion,
    string LatestTag,
    string ReleaseUrl);

/// <summary>
/// Zero-telemetry GitHub Releases update checker for WolarinAI/wolarin_audio.
/// </summary>
public static class UpdateService
{
    private const string LatestReleaseApi = "https://api.github.com/repos/WolarinAI/wolarin_audio/releases/latest";
    private const string ReleasesPageUrl = "https://github.com/WolarinAI/wolarin_audio/releases";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };

    static UpdateService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("WolarinAudio/1.1");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static string CurrentVersionString
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "1.1.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public static async Task<UpdateCheckResult> CheckLatestAsync()
    {
        var currentStr = CurrentVersionString;
        try
        {
            using var response = await Http.GetAsync(LatestReleaseApi);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(false, false, currentStr, "", ReleasesPageUrl);

            using var stream = await response.Content.ReadAsStreamAsync();
            using var doc = await JsonDocument.ParseAsync(stream);
            var root = doc.RootElement;

            var tag = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() ?? "" : "";
            var htmlUrl = root.TryGetProperty("html_url", out var urlProp) ? urlProp.GetString() ?? ReleasesPageUrl : ReleasesPageUrl;

            var cleanTag = tag.Trim().TrimStart('v', 'V');
            var isNewer = Version.TryParse(cleanTag, out var latestVer) &&
                          Version.TryParse(currentStr, out var curVer) &&
                          latestVer > curVer;

            return new UpdateCheckResult(true, isNewer, currentStr, string.IsNullOrWhiteSpace(tag) ? cleanTag : tag, htmlUrl);
        }
        catch
        {
            return new UpdateCheckResult(false, false, currentStr, "", ReleasesPageUrl);
        }
    }
}

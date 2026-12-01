using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BetterJoyForCemu;

/// <summary>A published release that is newer than the running app.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string Name, string PageUrl);

/// <summary>
/// Checks the fork's GitHub releases for a newer BetterJoy. Anonymous, read-only request to the public GitHub API:
/// nothing about the user or PC is sent. At most once a day automatically; on demand from the Notifications menu.
/// </summary>
public static class UpdateChecker
{
    public const string EnabledKey = "CheckForUpdates";
    public const string RepositoryKey = "UpdateRepository";
    public const string DefaultRepository = "SirMustaxe/BetterJoy";
    private const string LastCheckKey = "LastUpdateCheck";
    private static readonly TimeSpan AutoCheckInterval = TimeSpan.FromHours(24);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = RequestTimeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BetterJoy-UpdateCheck");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    public static Version CurrentVersion => Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));

    public static string Repository
    {
        get
        {
            string repo = AppSettings.GetString(RepositoryKey, DefaultRepository).Trim();
            return IsValidRepository(repo) ? repo : DefaultRepository;
        }
    }

    /// <summary>"owner/name" with GitHub's allowed characters only (the value goes into a URL).</summary>
    public static bool IsValidRepository(string repo) =>
        !string.IsNullOrEmpty(repo) && System.Text.RegularExpressions.Regex.IsMatch(repo, @"^[A-Za-z0-9-]{1,39}/[A-Za-z0-9._-]{1,100}$");

    /// <summary>True when the automatic check is enabled and the last one was more than a day ago.</summary>
    public static bool AutoCheckDue()
    {
        if (!AppSettings.GetBool(EnabledKey, true)) return false;
        string last = AppSettings.GetString(LastCheckKey, "");
        return !DateTime.TryParse(last, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime when)
            || DateTime.UtcNow - when >= AutoCheckInterval;
    }

    /// <summary>
    /// Returns the newer release, or null when up to date or there are no releases yet.
    /// Throws <see cref="HttpRequestException"/> / <see cref="TaskCanceledException"/> on network problems.
    /// </summary>
    public static async Task<UpdateInfo> CheckAsync(CancellationToken cancellationToken = default)
    {
        string url = $"https://api.github.com/repos/{Repository}/releases/latest";
        using HttpResponseMessage response = await Http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        AppSettings.SetAndSave(LastCheckKey, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));

        if (response.StatusCode == HttpStatusCode.NotFound) return null; // no release published yet
        response.EnsureSuccessStatusCode();

        string json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseLatestRelease(json, CurrentVersion);
    }

    /// <summary>Picks the release out of a GitHub "latest release" response if it is newer than <paramref name="current"/>.</summary>
    public static UpdateInfo ParseLatestRelease(string json, Version current)
    {
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;
        if (GetBool(root, "draft") || GetBool(root, "prerelease")) return null;

        string tag = GetString(root, "tag_name");
        if (!TryParseVersion(tag, out Version remote) || !IsNewer(remote, current)) return null;

        string page = GetString(root, "html_url");
        if (!page.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return null; // only open GitHub pages
        return new UpdateInfo(remote, tag, GetString(root, "name"), page);
    }

    /// <summary>"v8.1", "8.1.0", "v8.1.0-beta" → 8.1.0. Returns false for tags without a version.</summary>
    public static bool TryParseVersion(string tag, out Version version)
    {
        version = null;
        if (string.IsNullOrWhiteSpace(tag)) return false;
        string s = tag.Trim().TrimStart('v', 'V');
        int end = 0;
        while (end < s.Length && (char.IsDigit(s[end]) || s[end] == '.')) end++;
        s = s.Substring(0, end).Trim('.');
        if (s.Length == 0) return false;
        if (!s.Contains('.')) s += ".0";
        if (!Version.TryParse(s, out Version parsed)) return false;
        version = Normalize(parsed);
        return true;
    }

    public static bool IsNewer(Version remote, Version current) => Normalize(remote) > Normalize(current);

    /// <summary>Compares on major.minor.build only (the 4th part is not used in release tags).</summary>
    private static Version Normalize(Version v) => new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    private static string GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";

    private static bool GetBool(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.True;
}

using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Anarres.Core.Settings;

// One release on GitHub, with its notes read into lines; Mandatory when its notes say "Mandatory: yes"
public sealed record Release(Version Version, string Tag, string Name, string Url, DateTimeOffset? Published,
                             bool Mandatory, IReadOnlyList<ReleaseLine> Notes);

// Asks GitHub for the app's releases, so newer versions and their notes can be shown; pre-releases are left out
public static class UpdateCheck
{
    public const string APP = "Anarres";
    public const string REPOSITORY = "https://github.com/TheSCREWEDSoftware/Anarres";
    public const string RELEASES = "https://api.github.com/repos/TheSCREWEDSoftware/Anarres/releases?per_page=30";
    private static readonly TimeSpan TIMEOUT = TimeSpan.FromSeconds(10);

    // 0.2.0 from "v0.2.0", "0.2.0-beta.1" or "0.1.0+7a41306"; null when there's no version in it
    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        string version = text.Trim().TrimStart('v', 'V');
        int end = version.IndexOfAny(new[] { '+', '-', ' ' });
        if (end >= 0)
            version = version[..end];
        return Version.TryParse(version, out Version? parsed) ? Normalised(parsed) : null;
    }

    // Every published release, newest first; null when GitHub couldn't be asked
    public static async Task<List<Release>?> ReleasesAsync(HttpClient http, string currentVersion)
    {
        try
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, RELEASES);
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue(APP, Parse(currentVersion)?.ToString() ?? "0"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            using CancellationTokenSource timeout = new CancellationTokenSource(TIMEOUT);
            using HttpResponseMessage response = await http.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode)
                return null;
            return Read(await response.Content.ReadAsStringAsync(timeout.Token));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or
                                              JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // GitHub's list of releases, drafts and pre-releases left out, newest first
    public static List<Release> Read(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        List<Release> releases = new List<Release>();
        foreach (JsonElement item in document.RootElement.EnumerateArray())
        {
            if (Flag(item, "draft") || Flag(item, "prerelease"))
                continue;
            string? tag = Text(item, "tag_name");
            string? url = Text(item, "html_url");
            if (Parse(tag) is not { } version || tag == null || url == null)
                continue;
            string body = Text(item, "body") ?? string.Empty;
            string name = Text(item, "name") is { Length: > 0 } title ? title : APP + " " + version;
            releases.Add(new Release(version, tag, name, url, Time(Text(item, "published_at")),
                                     ReleaseNotes.IsMandatory(body), ReleaseNotes.Parse(body)));
        }

        return releases.OrderByDescending(release => release.Version).ToList();
    }

    // The releases newer than this version, newest first
    public static List<Release> Newer(IEnumerable<Release> releases, string currentVersion)
    {
        Version current = Parse(currentVersion) ?? new Version(0, 0, 0);
        return releases.Where(release => release.Version > current).ToList();
    }

    private static bool Flag(JsonElement item, string name)
    {
        return item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;
    }

    private static string? Text(JsonElement item, string name)
    {
        return item.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static DateTimeOffset? Time(string? text)
    {
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal,
                                       out DateTimeOffset time)
            ? time
            : null;
    }

    // 0.2 and 0.2.0 compare equal
    private static Version Normalised(Version version)
    {
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build));
    }
}

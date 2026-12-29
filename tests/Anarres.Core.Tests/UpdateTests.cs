using Anarres.Core.Settings;

namespace Anarres.Core.Tests;

public static class UpdateTests
{
    private const string BODY = "Mandatory: yes\r\n## What's Changed\r\n" +
                                "* feat(UI): Badges by @ryan in https://github.com/TheSCREWEDSoftware/Anarres/pull/12" +
                                "\r\nFixed: A crash on start (#9)\r\n**Full Changelog**: v0.2.0...v0.3.0";

    private static readonly string Releases = "[" +
        "{\"tag_name\": \"v0.4.0-beta.1\", \"prerelease\": true, \"html_url\": \"https://x/b\", \"body\": \"\"}," +
        "{\"tag_name\": \"v0.3.0\", \"name\": \"Anarres 0.3.0\", \"html_url\": \"https://x/v0.3.0\"," +
        " \"published_at\": \"2026-12-20T10:00:00Z\", \"body\": " +
        System.Text.Json.JsonSerializer.Serialize(BODY) + "}," +
        "{\"tag_name\": \"v0.2.0\", \"html_url\": \"https://x/v0.2.0\", \"body\": \"Added: Tabs\"}," +
        "{\"tag_name\": \"v9.0.0\", \"draft\": true, \"html_url\": \"https://x/v9\", \"body\": \"\"}]";

    public static void OffersOnlyNewerReleases()
    {
        List<Release> releases = UpdateCheck.Read(Releases);
        Assert.Equal("v0.3.0,v0.2.0", string.Join(",", releases.Select(release => release.Tag)),
                     "newest first, without pre-releases and drafts");
        Assert.Equal(2, UpdateCheck.Newer(releases, "0.1.0+abc").Count, "both are newer than 0.1.0");
        Assert.Equal("v0.3.0", UpdateCheck.Newer(releases, "0.2.0").Single().Tag, "only 0.3.0 after 0.2.0");
        Assert.True(UpdateCheck.Newer(releases, "0.3.0").Count == 0, "nothing after the latest");
        Assert.True(releases[0].Mandatory && !releases[1].Mandatory, "the Mandatory line marks a required one");
        Assert.Equal("Anarres 0.2.0", releases[1].Name, "a release without a name gets one");
    }

    public static void ReadsReleaseNotes()
    {
        Release release = UpdateCheck.Read(Releases)[0];
        Assert.Equal("Heading:What's Changed|New:Badges by @ryan in #12|Fixed:A crash on start (#9)|" +
                     "Text:Full Changelog: v0.2.0...v0.3.0",
                     string.Join("|", release.Notes.Select(line => line.Kind + ":" + line.Text)),
                     "the Mandatory line is hidden; commit titles and Fixed: lines get their kind");
        List<ReleasePiece> pieces = ReleaseNotes.Pieces("Badges by @ryan in #12", UpdateCheck.REPOSITORY);
        Assert.Equal(UpdateCheck.REPOSITORY + "/issues/12", pieces[^1].Link, "#12 links to it");
        Assert.Equal("https://github.com/ryan", pieces[1].Link, "@ryan links to the profile");
    }
}

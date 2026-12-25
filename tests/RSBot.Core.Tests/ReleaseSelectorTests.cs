using System;
using System.Linq;
using System.Text.Json;
using RSBot.Core.Updates;
using Xunit;

namespace RSBot.Core.Tests;

// SEC-02 / DAT-02: the updater announces only a newer, stable, version-tagged release.
// It never downloads or runs anything; it only offers the official release page.
public class ReleaseSelectorTests
{
    private static readonly Version Installed = new(2, 10, 1, 0);

    private static string Release(
        string tag,
        bool draft = false,
        bool prerelease = false,
        string publishedAt = "2026-10-11T07:59:59Z",
        string body = "Notes"
    )
    {
        return "{"
            + $"\"tag_name\":\"{tag}\","
            + $"\"draft\":{(draft ? "true" : "false")},"
            + $"\"prerelease\":{(prerelease ? "true" : "false")},"
            + $"\"published_at\":\"{publishedAt}\","
            + $"\"body\":\"{body}\""
            + "}";
    }

    private static string Releases(params string[] releases)
    {
        return "[" + string.Join(",", releases) + "]";
    }

    [Fact]
    public void Select_EmptyList_OffersNothing()
    {
        var selection = ReleaseSelector.Select("[]", Installed);

        Assert.False(selection.IsUpdateAvailable);
        Assert.Null(selection.LatestVersion);
        Assert.Empty(selection.SkippedTags);
    }

    [Fact]
    public void Select_DraftWithNewerVersion_IsIgnored()
    {
        var selection = ReleaseSelector.Select(Releases(Release("v2.11.0", draft: true)), Installed);

        Assert.False(selection.IsUpdateAvailable);
        Assert.Null(selection.LatestVersion);
    }

    [Fact]
    public void Select_PrereleaseWithNewerVersion_IsIgnored()
    {
        var selection = ReleaseSelector.Select(Releases(Release("v2.11.0", prerelease: true)), Installed);

        Assert.False(selection.IsUpdateAvailable);
        Assert.Null(selection.LatestVersion);
    }

    [Fact]
    public void Select_StableDateTag_IsSkippedAndReported()
    {
        var selection = ReleaseSelector.Select(Releases(Release("2026-12-22")), Installed);

        Assert.False(selection.IsUpdateAvailable);
        Assert.Contains("2026-12-22", selection.SkippedTags);
    }

    [Fact]
    public void Select_OlderVersion_OffersNothing()
    {
        var selection = ReleaseSelector.Select(Releases(Release("v2.10.0")), Installed);

        Assert.False(selection.IsUpdateAvailable);
        Assert.Equal(new Version(2, 10, 0, 0), selection.LatestVersion);
    }

    [Fact]
    public void Select_SameVersion_OffersNothing()
    {
        var selection = ReleaseSelector.Select(Releases(Release("v2.10.1")), Installed);

        Assert.False(selection.IsUpdateAvailable);
    }

    [Fact]
    public void Select_NewerVersion_OffersOfficialReleasePage()
    {
        var selection = ReleaseSelector.Select(Releases(Release("v2.10.2", body: "Fixes")), Installed);

        Assert.True(selection.IsUpdateAvailable);
        Assert.Equal("v2.10.2", selection.LatestTag);
        Assert.Equal(ReleaseSelector.ReleasePageBaseUrl + "v2.10.2", selection.LatestPageUrl);
        Assert.Equal("Fixes", selection.LatestBody);
    }

    [Fact]
    public void Select_HighestVersionWins_NotArrayPositionOrPublishDate()
    {
        var selection = ReleaseSelector.Select(
            Releases(
                Release("v2.10.0", publishedAt: "2026-12-01T00:00:00Z"),
                Release("v2.10.2", publishedAt: "2026-10-30T00:00:00Z")
            ),
            Installed
        );

        Assert.Equal(new Version(2, 10, 2, 0), selection.LatestVersion);
        Assert.Equal("v2.10.2", selection.LatestTag);
    }

    [Fact]
    public void Select_IgnoresDraftsAndPrereleasesBeforeChoosingHighest()
    {
        var selection = ReleaseSelector.Select(
            Releases(Release("v3.0.0", draft: true), Release("v2.11.0", prerelease: true), Release("v2.10.2")),
            Installed
        );

        Assert.Equal("v2.10.2", selection.LatestTag);
    }

    [Fact]
    public void Select_UnparseableStableTags_AreSkippedAndReported()
    {
        var selection = ReleaseSelector.Select(
            Releases(Release("release-candidate"), Release("2.10.x"), Release("v2.11.0-beta"), Release("v2.10.2")),
            Installed
        );

        Assert.Equal(new[] { "release-candidate", "2.10.x", "v2.11.0-beta" }, selection.SkippedTags.ToArray());
        Assert.Equal("v2.10.2", selection.LatestTag);
    }

    [Fact]
    public void Select_ReleaseWithoutExplicitFlags_IsExcluded()
    {
        var selection = ReleaseSelector.Select("[{\"tag_name\":\"v2.11.0\"}]", Installed);

        Assert.False(selection.IsUpdateAvailable);
    }

    [Fact]
    public void Select_InvalidJson_Throws()
    {
        // JsonReaderException derives from JsonException; accept the family, not the exact type.
        Assert.ThrowsAny<JsonException>(() =>
        {
            ReleaseSelector.Select("{not json", Installed);
        });
    }

    [Theory]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/2.10.2")]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/v2.10.2")]
    public void IsOfficialReleasePage_AcceptsVersionTagPages(string url)
    {
        Assert.True(ReleaseSelector.IsOfficialReleasePage(url));
    }

    [Theory]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot/releases/download/2.10.2/x.exe")]
    [InlineData("http://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/2.10.2")]
    [InlineData("https://github.com.evil.example/Silkroad-Developer-Community/OasisBot/releases/tag/2.10.2")]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot-fork/releases/tag/2.10.2")]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/2.10.2/../x")]
    [InlineData("https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/2.10.2?download=1")]
    [InlineData("")]
    [InlineData(null)]
    public void IsOfficialReleasePage_RejectsDownloadsAndLookalikes(string url)
    {
        Assert.False(ReleaseSelector.IsOfficialReleasePage(url));
    }
}

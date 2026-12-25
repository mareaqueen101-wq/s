using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RSBot.Core.Updates;

/// <summary>
///     Result of choosing which release the updater should announce.
/// </summary>
public sealed record ReleaseSelection(
    bool IsUpdateAvailable,
    Version LatestVersion,
    string LatestTag,
    string LatestPageUrl,
    string LatestBody,
    IReadOnlyList<string> SkippedTags
);

/// <summary>
///     Chooses the release to announce. Pure logic: no network, no UI, no file access.
///     Only stable (non-draft, non-prerelease) releases with a plain version tag are considered; the highest
///     version wins, regardless of array position or publish date. The result only ever points at an official
///     release page; nothing is downloaded or executed.
/// </summary>
public static class ReleaseSelector
{
    /// <summary>GitHub release list for this project (drafts and prereleases are filtered out).</summary>
    public const string ReleasesApiUrl =
        "https://api.github.com/repos/Silkroad-Developer-Community/OasisBot/releases?per_page=100";

    /// <summary>Base of the official release page. The updater only ever opens pages under this prefix.</summary>
    public const string ReleasePageBaseUrl = "https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/";

    // A plain version tag: 1-3 numeric components, optionally prefixed with "v". Date tags and suffixes do not match.
    private static readonly Regex VersionTagPattern = new(@"^\d+\.\d+(\.\d+){0,2}$", RegexOptions.CultureInvariant);

    // Tags allowed inside an opened release page URL (same shape, with an optional leading "v").
    private static readonly Regex SafePageTagPattern = new(@"^v?\d+\.\d+(\.\d+){0,2}$", RegexOptions.CultureInvariant);

    /// <summary>
    ///     Selects the newest stable, version-tagged release and reports whether it is newer than
    ///     <paramref name="installedVersion" />. Throws <see cref="JsonException" /> if the payload is not valid JSON
    ///     or not an array, so the caller can fail closed.
    /// </summary>
    public static ReleaseSelection Select(string releasesJson, Version installedVersion)
    {
        ArgumentNullException.ThrowIfNull(installedVersion);

        var installed = Normalize(installedVersion);
        var skipped = new List<string>();
        Candidate best = null;

        using var document = JsonDocument.Parse(releasesJson ?? "[]");
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new JsonException("Release list is not a JSON array.");

        foreach (var release in document.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object)
                continue;

            // Fail closed: both flags must be present and explicitly false.
            if (!IsFalse(release, "draft") || !IsFalse(release, "prerelease"))
                continue;

            var tag = ReadString(release, "tag_name");
            if (tag == null)
            {
                skipped.Add("(missing tag_name)");
                continue;
            }

            var bare = tag.StartsWith('v') ? tag[1..] : tag;
            if (!VersionTagPattern.IsMatch(bare) || !Version.TryParse(bare, out var parsed))
            {
                skipped.Add(tag);
                continue;
            }

            var candidate = new Candidate(
                tag,
                Normalize(parsed),
                ReadString(release, "body") ?? string.Empty,
                ReadDate(release, "published_at")
            );

            if (
                best == null
                || candidate.Version > best.Version
                || (candidate.Version == best.Version && candidate.PublishedAt > best.PublishedAt)
            )
                best = candidate;
        }

        if (best == null)
            return new ReleaseSelection(false, null, null, null, null, skipped);

        return new ReleaseSelection(
            best.Version > installed,
            best.Version,
            best.Tag,
            ReleasePageBaseUrl + Uri.EscapeDataString(best.Tag),
            best.Body,
            skipped
        );
    }

    /// <summary>
    ///     Returns true only for an https page under the official repository's release tag pages.
    ///     Download links, other repositories and lookalike hosts are rejected.
    /// </summary>
    public static bool IsOfficialReleasePage(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(ReleasePageBaseUrl, StringComparison.Ordinal))
            return false;

        return SafePageTagPattern.IsMatch(url[ReleasePageBaseUrl.Length..]);
    }

    // TEMPORARY test-first stub: delegates to the old official-only check until the fork change lands.
    public static bool IsTrustedReleasePage(string url) => IsOfficialReleasePage(url);

    private static Version Normalize(Version version)
    {
        return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
    }

    private static bool IsFalse(JsonElement release, string name)
    {
        return release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.False;
    }

    private static string ReadString(JsonElement release, string name)
    {
        return release.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static DateTimeOffset ReadDate(JsonElement release, string name)
    {
        var text = ReadString(release, name);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : DateTimeOffset.MinValue;
    }

    private sealed record Candidate(string Tag, Version Version, string Body, DateTimeOffset PublishedAt);
}

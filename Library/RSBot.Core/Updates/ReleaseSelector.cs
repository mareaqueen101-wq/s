using System;
using System.Collections.Generic;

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
/// </summary>
public static class ReleaseSelector
{
    /// <summary>GitHub release list for this project (drafts and prereleases are filtered out).</summary>
    public const string ReleasesApiUrl =
        "https://api.github.com/repos/Silkroad-Developer-Community/OasisBot/releases?per_page=100";

    /// <summary>Base of the official release page. The updater only ever opens pages under this prefix.</summary>
    public const string ReleasePageBaseUrl = "https://github.com/Silkroad-Developer-Community/OasisBot/releases/tag/";

    // STUB (test-first step): no selection yet.
    public static ReleaseSelection Select(string releasesJson, Version installedVersion)
    {
        return new ReleaseSelection(false, null, null, null, null, Array.Empty<string>());
    }

    // STUB (test-first step): nothing is accepted yet.
    public static bool IsOfficialReleasePage(string url)
    {
        return false;
    }
}

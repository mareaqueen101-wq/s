using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace RSBot.Core.Tests;

// SEC-03: a third-party action that receives GITHUB_TOKEN must be pinned to a full commit SHA and must run
// with an explicit, minimal permissions block. These tests read the real workflow files from the checkout.
public class WorkflowSecurityTests
{
    // jay2610/delete-older-releases tag 1.0.0 (lightweight tag -> commit, verified against the action's repository).
    private const string DeleteOlderReleasesCommit = "727a6f47fc7e3cf1b88e817882b71d259b305098";

    [Fact]
    public void CleanNightlies_PinsThirdPartyActionToFullCommitSha()
    {
        var workflow = ReadWorkflow("clean_nightlies.yml");

        var uses = workflow
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith("uses:"))
            .ToList();

        Assert.Single(uses);
        Assert.StartsWith($"uses: jay2610/delete-older-releases@{DeleteOlderReleasesCommit}", uses[0]);
    }

    [Fact]
    public void CleanNightlies_DeclaresExplicitContentsWritePermission()
    {
        var workflow = ReadWorkflow("clean_nightlies.yml");

        var permissions = new Regex(@"(?m)^\s+permissions:\s*\n\s+contents:\s*write\s*$");
        Assert.True(
            permissions.IsMatch(workflow),
            "clean_nightlies.yml must declare an explicit permissions block with contents: write.");
    }

    private static string ReadWorkflow(string fileName)
    {
        var directory = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (directory != null)
        {
            var candidate = Path.Combine(directory.FullName, ".github", "workflows", fileName);
            if (File.Exists(candidate))
                return File.ReadAllText(candidate);

            directory = directory.Parent;
        }

        throw new FileNotFoundException($"Could not find .github/workflows/{fileName} above the test output folder.");
    }
}

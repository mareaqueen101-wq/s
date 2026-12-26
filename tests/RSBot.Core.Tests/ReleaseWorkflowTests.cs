using System;
using System.IO;
using Xunit;

namespace RSBot.Core.Tests;

// release.yml (approved for this branch): the GitHub release must target the commit that was built, after the
// version bump, not the default-branch tip. A dispatch from main without source must stop before anything is pushed.
// These tests read the real workflow file from the checkout.
public class ReleaseWorkflowTests
{
    private const string VersionBumpStep = "stefanzweifel/git-auto-commit-action";
    private const string TargetStepId = "id: release_target";
    private const string ReleaseStep = "softprops/action-gh-release";
    private const string GuardStepName = "name: Refuse to release from main without source";

    [Fact]
    public void Release_TargetsTheBuiltCommitAfterTheVersionBump()
    {
        var workflow = ReadWorkflow("release.yml");

        Assert.Contains("target_commitish: ${{ steps.release_target.outputs.sha }}", workflow);

        var bump = workflow.IndexOf(VersionBumpStep, StringComparison.Ordinal);
        var target = workflow.IndexOf(TargetStepId, StringComparison.Ordinal);
        var release = workflow.IndexOf(ReleaseStep, StringComparison.Ordinal);
        Assert.True(
            bump >= 0 && target > bump && target < release,
            "release.yml must record the target SHA after the version bump and before the release step."
        );
    }

    [Fact]
    public void Release_RefusesMainWithoutSourceBeforeAnyPush()
    {
        var workflow = ReadWorkflow("release.yml");

        var guard = workflow.IndexOf(GuardStepName, StringComparison.Ordinal);
        var push = workflow.IndexOf(VersionBumpStep, StringComparison.Ordinal);
        Assert.True(
            guard >= 0 && push > guard,
            "release.yml must fail on main without source before the version-bump push step."
        );

        var guardBlock = workflow.Substring(guard, push - guard);
        Assert.Contains("refs/heads/main", guardBlock);
        Assert.Contains("OasisBot.csproj", guardBlock);
        Assert.Contains("exit 1", guardBlock);
    }

    [Fact]
    public void Release_IsManualOnly_WithNoScheduleTrigger()
    {
        var workflow = ReadWorkflow("release.yml");

        Assert.Contains("workflow_dispatch:", workflow);
        Assert.DoesNotContain("schedule:", workflow);
        Assert.DoesNotContain("cron:", workflow);
    }

    private static string ReadWorkflow(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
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

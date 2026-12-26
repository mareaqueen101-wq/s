using System;
using System.IO;
using Xunit;

namespace RSBot.Core.Tests;

// Batch C (DOC-01, DOC-02, DEP-02, DEP-01): these read the real repository files, in the same style as
// ReleaseWorkflowTests. They fail while the stale text or the unguarded behaviour is still present.
public class DocsAndScriptConsistencyTests
{
    private const string ReleaseCheckStepName = "- name: Check for new commits since last tag";
    private const string ReleaseNextStepName = "- name: Get current date";

    // DOC-01: PlayerConfig.Save() documented an editing-scope no-op that the code no longer has (8a155b7).
    [Fact]
    public void PlayerConfigSaveDoc_DoesNotClaimAnEditingScopeNoOp()
    {
        var source = ReadRepoFile("Library/RSBot.Core/Config/PlayerConfig.cs");

        Assert.DoesNotContain("editing scope", source, StringComparison.OrdinalIgnoreCase);
    }

    // DOC-02: the Bot Manager Configure window and its Query Live Data button were removed in 8a155b7.
    // The live validation guide has since been removed from the repository. If it is absent, nothing in the
    // repository instructs the removed dialog. If it is present, it must not.
    [Fact]
    public void LiveValidationDoc_DoesNotInstructTheRemovedConfigureDialog()
    {
        var doc = TryReadRepoFile("docs/phase4-live-validation.md");
        if (doc == null)
            return;

        Assert.DoesNotContain("Query Live Data", doc);
        Assert.DoesNotContain("Config dialog", doc);
        Assert.DoesNotContain("Save Character Config", doc);
    }

    // DEP-02: on a repository with no tags, 'git describe' fails and the step must say so explicitly.
    [Fact]
    public void ReleaseCommitCheck_HandlesARepositoryWithoutTags()
    {
        var workflow = ReadRepoFile(".github/workflows/release.yml");
        var start = workflow.IndexOf(ReleaseCheckStepName, StringComparison.Ordinal);
        var end = workflow.IndexOf(ReleaseNextStepName, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "release.yml: the 'Check for new commits' step was not found.");

        var step = workflow.Substring(start, end - start);
        Assert.Contains("$LASTEXITCODE", step);
        Assert.Contains("No tags", step);
    }

    // DEP-01: build.ps1 must not kill running OasisBot/sro_client processes without asking. It must accept -Force,
    // prompt only when input is interactive, and never block on a prompt in a non-interactive run.
    [Fact]
    public void BuildScript_AsksBeforeStoppingProcesses_AndNeverPromptsWhenNonInteractive()
    {
        var script = ReadRepoFile("scripts/build.ps1");

        Assert.Contains("[switch]$Force", script);
        Assert.Contains("[Console]::IsInputRedirected", script);
        Assert.Contains("Read-Host", script);
    }

    private static string ReadRepoFile(string relativePath)
    {
        var text = TryReadRepoFile(relativePath);
        if (text == null)
            throw new FileNotFoundException($"Could not find '{relativePath}' above {AppContext.BaseDirectory}.");

        return text;
    }

    private static string TryReadRepoFile(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        var segments = relativePath.Split('/');
        while (directory != null)
        {
            var candidate = directory.FullName;
            foreach (var segment in segments)
                candidate = Path.Combine(candidate, segment);

            if (File.Exists(candidate))
                return File.ReadAllText(candidate);

            directory = directory.Parent;
        }

        return null;
    }
}

using System;
using System.IO;
using RSBot.Core.MultiChar;
using Xunit;

namespace RSBot.Core.Tests;

// DAT-03: a character listed in the store whose config file is missing loads with default settings. That must be
// reported, once per character per app session, naming the character and the file. Nothing else changes: a file
// that is empty, unreadable, or corrupt keeps its existing behaviour, and a newly saved character never warns.
public class CharacterConfigMissingFileTests : IDisposable
{
    private readonly string _root;
    private readonly string _configurationsRoot;
    private readonly string _userDirectory;

    public CharacterConfigMissingFileTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "OasisBotMissingTests_" + Guid.NewGuid().ToString("N"));
        _configurationsRoot = Path.Combine(_root, "Configurations");
        _userDirectory = Path.Combine(_root, "User");
        Directory.CreateDirectory(_userDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void LoadConfiguration_WhenFileMissing_WarnsWithCharacterPathAndDefaults()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var id = Guid.NewGuid().ToString("N");
        var path = store.GetCharacterConfigPath(id);

        var config = store.LoadConfiguration(id, out var warning);

        Assert.NotNull(config.Settings);
        Assert.False(string.IsNullOrEmpty(warning), "A missing config file must be reported.");
        Assert.Contains(id, warning);
        Assert.Contains(path, warning);
        Assert.Contains("default", warning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoadConfiguration_WhenFileMissing_WarnsOncePerSession()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var id = Guid.NewGuid().ToString("N");

        store.LoadConfiguration(id, out var first);
        var second = store.LoadConfiguration(id, out var repeat);
        store.LoadConfiguration(id, out var third);

        Assert.False(string.IsNullOrEmpty(first));
        Assert.True(string.IsNullOrEmpty(repeat), "The same missing file must not warn again in this session.");
        Assert.True(string.IsNullOrEmpty(third), "The same missing file must not warn again in this session.");
        Assert.NotNull(second.Settings);
    }

    [Fact]
    public void SaveThenLoad_NewCharacter_ReportsNoWarning()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var id = Guid.NewGuid().ToString("N");

        store.SaveConfiguration(id, new CharacterConfiguration { CharacterId = id, Settings = new() });
        var loaded = store.LoadConfiguration(id, out var warning);

        Assert.True(string.IsNullOrEmpty(warning), $"A saved character must not warn: {warning}");
        Assert.Equal(id, loaded.CharacterId);
    }

    [Fact]
    public void LoadConfiguration_WhenFileEmpty_KeepsExistingBehaviourWithoutWarning()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var id = Guid.NewGuid().ToString("N");
        var path = store.GetCharacterConfigPath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, string.Empty);

        var config = store.LoadConfiguration(id, out var warning);

        Assert.NotNull(config.Settings);
        Assert.True(string.IsNullOrEmpty(warning), "An empty file keeps its existing behaviour: no new warning.");
        Assert.True(File.Exists(path), "An empty file must not be deleted or replaced.");
    }
}

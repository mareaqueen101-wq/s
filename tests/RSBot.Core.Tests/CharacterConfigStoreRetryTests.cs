using System;
using System.Collections.Generic;
using System.IO;
using RSBot.Core.MultiChar;
using Xunit;

namespace RSBot.Core.Tests;

// DAT-01 (character store): a file that cannot be read is not corrupt. It must not be backed up or replaced,
// saves must be refused until a read succeeds, and the next read or save must retry.
[Collection("GlobalConfigIsolation")]
public class CharacterConfigStoreRetryTests : IDisposable
{
    private const string CharacterId = "a1b2c3";
    private readonly string _root;
    private readonly string _configurationsRoot;
    private readonly string _userDirectory;

    public CharacterConfigStoreRetryTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "OasisBotStoreTests_" + Guid.NewGuid().ToString("N"));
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
    public void SaveManifest_AfterUnreadableLoad_MergesWithFileInsteadOfOverwriting()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var manifestPath = Path.Combine(_configurationsRoot, CharacterConfigStore.ManifestFileName);
        store.SaveManifest(new BotManagerManifest { Characters = new List<CharacterProfile> { Profile("alphachar") } });

        BotManagerManifest unreadable;
        using (new FileStream(manifestPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            unreadable = store.LoadManifest(out var warning);
            Assert.False(string.IsNullOrEmpty(warning));
        }

        // An IO failure is not corruption: the file is not backed up or replaced.
        Assert.False(File.Exists(manifestPath + ".corrupt"));

        unreadable.Characters ??= new List<CharacterProfile>();
        unreadable.Characters.Add(Profile("betachar"));
        store.SaveManifest(unreadable);

        var onDisk = File.ReadAllText(manifestPath);
        Assert.Contains("alphachar", onDisk);
        Assert.Contains("betachar", onDisk);
    }

    [Fact]
    public void LoadConfiguration_WhenFileUnreadable_SaveIsRefusedUntilReadSucceeds()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var path = store.GetCharacterConfigPath(CharacterId);
        store.SaveConfiguration(CharacterId, Configuration("saved-value"));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store.LoadConfiguration(CharacterId, out var warning);
            Assert.False(string.IsNullOrEmpty(warning));
        }

        Assert.False(File.Exists(path + ".corrupt"));

        store.SaveConfiguration(CharacterId, Configuration("overwrite"));

        var onDisk = File.ReadAllText(path);
        Assert.Contains("saved-value", onDisk);
        Assert.DoesNotContain("overwrite", onDisk);
    }

    [Fact]
    public void LoadConfiguration_AfterUnreadableLoad_RetriesAndAllowsSaveOnceReadable()
    {
        var store = new CharacterConfigStore(_configurationsRoot, _userDirectory);
        var path = store.GetCharacterConfigPath(CharacterId);
        store.SaveConfiguration(CharacterId, Configuration("saved-value"));

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            store.LoadConfiguration(CharacterId, out _);
        }

        var reloaded = store.LoadConfiguration(CharacterId, out var secondWarning);
        Assert.Null(secondWarning);
        Assert.Equal("saved-value", reloaded.Settings.LastWhisper);

        store.SaveConfiguration(CharacterId, Configuration("overwrite"));
        Assert.Contains("overwrite", File.ReadAllText(path));
    }

    private static CharacterProfile Profile(string characterName)
    {
        return new CharacterProfile { CharacterName = characterName, ServerName = "TestServer" };
    }

    private static CharacterConfiguration Configuration(string lastWhisper)
    {
        return new CharacterConfiguration
        {
            CharacterId = CharacterId,
            Settings = new PlayerConfig.PlayerConfigProfile { LastWhisper = lastWhisper },
        };
    }
}

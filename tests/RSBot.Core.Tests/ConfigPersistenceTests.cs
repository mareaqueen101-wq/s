using System;
using System.IO;
using RSBot.Core;
using Xunit;

namespace RSBot.Core.Tests;

public sealed class ConfigPersistenceTests
{
    [Fact]
    public void TryUpdate_RestoresLastPersistedDataWhenAtomicWriteFails()
    {
        var root = Path.Combine(Path.GetTempPath(), "RSBot.ConfigPersistenceTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var configPath = Path.Combine(root, "Settings.json");
        Directory.CreateDirectory(configPath);
        var config = new Config<TestConfig>(configPath);

        try
        {
            Assert.False(config.TryUpdate(data => data.Value = "not persisted"));
            Assert.Equal(string.Empty, config.Data.Value);
        }
        finally
        {
            Directory.Delete(configPath, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void TrySave_RestoresDefaultDataWhenDestinationIsNotAFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "RSBot.ConfigPersistenceTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var configPath = Path.Combine(root, "Settings.json");
        Directory.CreateDirectory(configPath);
        var config = new Config<TestConfig>(configPath);
        config.Data.Value = "not persisted";

        try
        {
            Assert.False(config.TrySave());
            Assert.Equal(string.Empty, config.Data.Value);
        }
        finally
        {
            Directory.Delete(configPath, recursive: true);
            Directory.Delete(root, recursive: true);
        }
    }

    public sealed class TestConfig
    {
        public string Value { get; set; } = string.Empty;
    }
}

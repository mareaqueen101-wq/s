using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace RSBot.Core.Tests;

public class ConfigTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "OasisBotTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void Load_WhenFileMissing_CreatesDefaultConfigFile()
    {
        var path = Path.Combine(_tempDir, "nested", "settings.json");
        var cfg = new Config<SampleConfig>(path);

        cfg.Load();

        Assert.True(File.Exists(path));
        Assert.Equal("default", cfg.Data.Name);
        Assert.Equal(SampleMode.Standard, cfg.Data.Mode);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path), "*.tmp"));
    }

    [Fact]
    public void SaveAndLoad_RoundTripsPropertiesAndEnums()
    {
        var path = Path.Combine(_tempDir, "roundtrip.json");
        var writer = new Config<SampleConfig>(path);
        writer.Data.Name = "Oasis";
        writer.Data.Retries = 7;
        writer.Data.Mode = SampleMode.Advanced;

        writer.Save();

        var rawJson = File.ReadAllText(path);
        Assert.Contains("\"Advanced\"", rawJson);
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        var reader = new Config<SampleConfig>(path);
        reader.Load();

        Assert.Equal("Oasis", reader.Data.Name);
        Assert.Equal(7, reader.Data.Retries);
        Assert.Equal(SampleMode.Advanced, reader.Data.Mode);
    }

    [Fact]
    public void Load_WhenJsonIsCorrupt_BacksUpFileAndResetsToDefaults()
    {
        var path = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(path, "{ invalid json");

        var cfg = new Config<SampleConfig>(path);
        cfg.Load();

        var backupPath = path + ".corrupt";
        Assert.True(File.Exists(backupPath));
        Assert.Equal("{ invalid json", File.ReadAllText(backupPath));
        Assert.Equal("default", cfg.Data.Name);
        Assert.Equal(SampleMode.Standard, cfg.Data.Mode);
    }

    [Fact]
    public void Load_WhenFileIsWhitespace_ResetsToDefaultsWithoutCorruptBackup()
    {
        var path = Path.Combine(_tempDir, "empty.json");
        File.WriteAllText(path, "   \r\n  ");

        var cfg = new Config<SampleConfig>(path);
        cfg.Load();

        Assert.False(File.Exists(path + ".corrupt"));
        Assert.Equal("default", cfg.Data.Name);
    }

    [Fact]
    public async Task Save_WhenCalledConcurrently_ProducesValidJsonWithoutTempLeftovers()
    {
        var path = Path.Combine(_tempDir, "concurrent.json");
        var cfg = new Config<SampleConfig>(path);

        var tasks = Enumerable
            .Range(0, 16)
            .Select(i =>
                Task.Run(() =>
                {
                    cfg.Data = new SampleConfig { Name = $"run-{i}", Retries = i };
                    cfg.Save();
                })
            )
            .ToArray();

        await Task.WhenAll(tasks);

        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        var verifier = new Config<SampleConfig>(path);
        verifier.Load();
        Assert.False(File.Exists(path + ".corrupt"));
        Assert.StartsWith("run-", verifier.Data.Name);
    }

    public enum SampleMode
    {
        Standard,
        Advanced,
    }

    public class SampleConfig
    {
        public string Name { get; set; } = "default";
        public int Retries { get; set; } = 3;
        public SampleMode Mode { get; set; } = SampleMode.Standard;
    }
}

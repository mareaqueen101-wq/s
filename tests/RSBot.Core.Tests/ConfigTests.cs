using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Core.Tests;

[Collection("GlobalConfigIsolation")]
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

    [Fact]
    public void Save_WithBoundedLockTimeout_SkipsWriteWhenMutexHeld()
    {
        var path = Path.Combine(_tempDir, "contended.json");
        var cfg = new Config<SampleConfig>(path);
        cfg.Data.Name = "bounded";

        using var locked = new ManualResetEventSlim(false);
        using var release = new ManualResetEventSlim(false);
        var mutexName = ConfigFileLock.BuildMutexName(path);

        var holder = new Thread(() =>
        {
            using var mutex = new Mutex(initiallyOwned: true, mutexName, out _);
            try
            {
                locked.Set();
                release.Wait(TimeSpan.FromSeconds(5));
            }
            finally
            {
                mutex.ReleaseMutex();
            }
        });
        holder.IsBackground = true;

        holder.Start();
        try
        {
            Assert.True(locked.Wait(TimeSpan.FromSeconds(2)));

            var sw = Stopwatch.StartNew();
            cfg.Save(lockTimeoutMs: 150);
            sw.Stop();

            Assert.True(
                sw.ElapsedMilliseconds < 2000,
                $"Expected bounded save <2000ms, got {sw.ElapsedMilliseconds}ms."
            );
        }
        finally
        {
            release.Set();
            holder.Join(TimeSpan.FromSeconds(2));
        }

        // SIL-02: a lock timeout skips the write instead of racing another process.
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));
    }

    [Fact]
    public void GlobalAndPlayerConfig_SaveSilent_DoNotFireSaveOrLogEvents()
    {
        var charName = "SilentSave_" + Guid.NewGuid().ToString("N")[..8];
        var playerPath = PlayerConfig.GetConfigPath(charName);
        var globalSaveEvents = 0;
        var playerSaveEvents = 0;
        var saveLogEvents = 0;

        Action onGlobalSave = () => Interlocked.Increment(ref globalSaveEvents);
        Action onPlayerSave = () => Interlocked.Increment(ref playerSaveEvents);
        Action<string, LogLevel> onLog = (msg, _) =>
        {
            if (msg == "[Global] settings have been saved!" || msg == "[Player] have been saved!")
                Interlocked.Increment(ref saveLogEvents);
        };

        EventManager.SubscribeEvent("OnSaveGlobalConfig", onGlobalSave);
        EventManager.SubscribeEvent("OnSavePlayerConfig", onPlayerSave);
        EventManager.SubscribeEvent("OnAddLog", onLog);
        try
        {
            GlobalConfig.Load();
            PlayerConfig.Load(charName);
            PlayerConfig.Profile.LastWhisper = "silent-check";

            GlobalConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);
            PlayerConfig.SaveSilent(ConfigFileLock.ShutdownTimeoutMs);

            Assert.Equal(0, globalSaveEvents);
            Assert.Equal(0, playerSaveEvents);
            Assert.Equal(0, saveLogEvents);
            Assert.True(File.Exists(playerPath));
            Assert.Contains("silent-check", File.ReadAllText(playerPath));
        }
        finally
        {
            EventManager.UnsubscribeEvent("OnSaveGlobalConfig", onGlobalSave);
            EventManager.UnsubscribeEvent("OnSavePlayerConfig", onPlayerSave);
            EventManager.UnsubscribeEvent("OnAddLog", onLog);

            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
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

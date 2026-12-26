using System;
using System.IO;
using System.Threading;
using RSBot.Core.Components;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Core.Tests;

// SIL-01: a failed config save must be reported as an error, not as success.
// SIL-02: a cross-process lock timeout must skip the write, never run it unlocked.
// DAT-01: an unreadable config must keep the last good data and must not be overwritten with defaults.
[Collection("GlobalConfigIsolation")]
public class ConfigPersistenceTests : IDisposable
{
    private readonly string _tempDir;
    private int _errorLogs;
    private int _playerSaveEvents;

    public ConfigPersistenceTests()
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
    public void WithFileLock_WhenMutexHeldByAnotherOwner_DoesNotRunActionAndReturnsFalse()
    {
        var path = Path.Combine(_tempDir, "locked-action.json");
        var ran = false;

        using var held = new HeldMutex(ConfigFileLock.BuildMutexName(path));

        ConfigFileLock.WithFileLock(path, () => ran = true, timeoutMs: 150);

        Assert.False(ran, "The action must not run unlocked after a lock timeout.");
    }

    [Fact]
    public void Save_WhenWriteFails_LogsErrorLevelMessage()
    {
        var path = Path.Combine(_tempDir, "blocked.json");
        // A directory at the file path makes the final move fail.
        Directory.CreateDirectory(path);
        var cfg = new Config<ConfigTests.SampleConfig>(path);

        Action<string, LogLevel> onLog = (_, level) =>
        {
            if (level == LogLevel.Error)
            {
                Interlocked.Increment(ref _errorLogs);
            }
        };

        EventManager.SubscribeEvent("OnAddLog", onLog);
        try
        {
            cfg.Save();
        }
        finally
        {
            EventManager.UnsubscribeEvent("OnAddLog", onLog);
        }

        Assert.True(_errorLogs > 0, "A failed config save must be logged at Error level.");
    }

    [Fact]
    public void Load_WhenFileIsLockedByAnotherHandle_KeepsPriorDataAndBlocksDefaultOverwrite()
    {
        var path = Path.Combine(_tempDir, "unreadable.json");
        File.WriteAllText(path, "{\"Name\":\"saved\",\"Retries\":9,\"Mode\":\"Standard\"}");

        var cfg = new Config<ConfigTests.SampleConfig>(path);
        cfg.Load();
        Assert.Equal("saved", cfg.Data.Name);

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            cfg.Load();
            Assert.Equal("saved", cfg.Data.Name);
        }

        cfg.Data.Name = "unsaved-edit";
        cfg.Save();

        Assert.Contains("\"saved\"", File.ReadAllText(path));
        Assert.DoesNotContain("default", File.ReadAllText(path));

        cfg.Load();
        Assert.Equal("saved", cfg.Data.Name);
    }

    [Fact]
    public void Save_AfterFailedRead_ReloadsOnRetryAndWritesOnNextCall()
    {
        var path = Path.Combine(_tempDir, "retry.json");
        File.WriteAllText(path, "{\"Name\":\"saved\",\"Retries\":9,\"Mode\":\"Standard\"}");
        var cfg = new Config<ConfigTests.SampleConfig>(path);
        cfg.Load();

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            cfg.Load();
        }

        // The first save after a failed read retries the load from disk and reports that nothing was written.
        Assert.False(cfg.Save());
        Assert.Equal("saved", cfg.Data.Name);

        // The next save writes normally, so a brief lock cannot block saving until restart.
        cfg.Data.Name = "edited";
        Assert.True(cfg.Save());
        Assert.Contains("\"edited\"", File.ReadAllText(path));
    }

    [Fact]
    public void Save_WhenLoadWasSkippedByLock_ReadsFileFirstAndNeverWritesDefaults()
    {
        var path = Path.Combine(_tempDir, "skipped-load.json");
        File.WriteAllText(path, "{\"Name\":\"saved\",\"Retries\":9,\"Mode\":\"Standard\"}");
        var cfg = new Config<ConfigTests.SampleConfig>(path);

        using (new HeldMutex(ConfigFileLock.BuildMutexName(path)))
        {
            cfg.Load();
        }

        Assert.False(cfg.Save());
        Assert.Equal("saved", cfg.Data.Name);
        Assert.Contains("\"saved\"", File.ReadAllText(path));
    }

    [Fact]
    public void ApplyProfile_WhenSaveFails_DoesNotFireSavePlayerConfigEvent()
    {
        // Writes under the real profile directory (ProfileManager); the file is removed in finally.
        var charName = "ApplyFail_" + Guid.NewGuid().ToString("N")[..8];
        var previousServer = Game.JoinedServer;
        Game.JoinedServer = "ApplyFailServer";
        var playerPath = PlayerConfig.GetConfigPath(charName);
        Action onPlayerSave = () => Interlocked.Increment(ref _playerSaveEvents);

        PlayerConfig.Load(charName);
        EventManager.SubscribeEvent("OnSavePlayerConfig", onPlayerSave);
        try
        {
            using (new FileStream(playerPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                PlayerConfig.ApplyProfile(new PlayerConfig.PlayerConfigProfile { LastWhisper = "applied" }, charName);
            }

            Assert.Equal(0, _playerSaveEvents);
        }
        finally
        {
            EventManager.UnsubscribeEvent("OnSavePlayerConfig", onPlayerSave);
            Game.JoinedServer = previousServer;
            if (File.Exists(playerPath))
                File.Delete(playerPath);
        }
    }

    // Holds a named mutex on its own thread until disposed, to simulate another process.
    private sealed class HeldMutex : IDisposable
    {
        private readonly ManualResetEventSlim _started = new(false);
        private readonly ManualResetEventSlim _release = new(false);
        private readonly Thread _thread;

        public HeldMutex(string mutexName)
        {
            _thread = new Thread(() =>
            {
                using var mutex = new Mutex(initiallyOwned: true, mutexName, out _);
                _started.Set();
                _release.Wait(TimeSpan.FromSeconds(10));
                mutex.ReleaseMutex();
            });
            _thread.IsBackground = true;
            _thread.Start();

            if (!_started.Wait(TimeSpan.FromSeconds(5)))
            {
                throw new InvalidOperationException("Test mutex holder did not start.");
            }
        }

        public void Dispose()
        {
            _release.Set();
            _thread.Join(TimeSpan.FromSeconds(5));
            _started.Dispose();
            _release.Dispose();
        }
    }
}

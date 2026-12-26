using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.PlayerConfigProfile;
using Xunit;

namespace RSBot.Core.Tests;

/// <summary>
/// Independent-review reliability suite: configuration saves racing lifecycle transitions,
/// reload failure honesty, batch apply reporting, live-session sync isolation, and
/// telemetry-driven server metadata correction.
/// </summary>
[Collection("GlobalConfigIsolation")]
public sealed class MultiCharPhase5Tests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _configRoot;
    private readonly string _userRoot;
    private readonly Dictionary<string, InstrumentedRuntime> _runtimes = new(StringComparer.OrdinalIgnoreCase);

    public MultiCharPhase5Tests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"OasisBot_Phase5Tests_{Guid.NewGuid():N}");
        _configRoot = Path.Combine(_tempRoot, "Configurations");
        _userRoot = Path.Combine(_tempRoot, "User");
        Directory.CreateDirectory(_configRoot);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of isolated test directory.
        }
    }

    private BotManager CreateManager(Action<CharacterProfile, InstrumentedRuntime> configureRuntime = null)
    {
        _runtimes.Clear();
        var manager = new BotManager(
            _configRoot,
            _userRoot,
            (profile, _) =>
            {
                var runtime = new InstrumentedRuntime();
                configureRuntime?.Invoke(profile, runtime);
                _runtimes[profile.Id] = runtime;
                return runtime;
            }
        );
        manager.Load();
        return manager;
    }

    private static CharacterProfile MakeProfile(string name, string server = "Aege") =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            CharacterName = name,
            ServerName = server,
            ProfileName = "Default",
            LaunchMode = BotLaunchMode.Headless,
        };

    private static CharacterConfiguration ConfigWithHpPercent(int percent) =>
        new()
        {
            Settings = new PlayerConfig.PlayerConfigProfile
            {
                Protection = new ProtectionConfig { MinHpPotionPercent = percent },
            },
        };

    [Fact]
    public async Task SaveConfigurationAsync_TwoConsecutiveSaves_LastWriteWinsAndEachReloads()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Twice"));
        var runtime = _runtimes[profile.Id];

        var started = await manager.StartInstanceAsync(profile.Id);
        Assert.True(started.Success);
        Assert.Equal(0, runtime.ReloadCalls);

        var first = await manager.SaveConfigurationAsync(profile.Id, ConfigWithHpPercent(70));
        Assert.True(first.Success);
        Assert.True(first.ReloadAttempted);
        Assert.True(first.ReloadSucceeded);
        Assert.Equal(1, runtime.ReloadCalls);

        var second = await manager.SaveConfigurationAsync(profile.Id, ConfigWithHpPercent(71));
        Assert.True(second.Success);
        Assert.Equal(2, runtime.ReloadCalls);

        Assert.Equal(71, manager.GetConfiguration(profile.Id).Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public async Task SaveConfigurationAsync_WhileStopping_DoesNotReloadAndNextStartAppliesSavedConfig()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Stopper"));
        var runtime = _runtimes[profile.Id];
        runtime.StopDelayMs = 800;

        var initial = manager.GetConfiguration(profile.Id);
        initial.Settings.Protection.MinHpPotionPercent = 60;
        manager.SaveConfiguration(profile.Id, initial);

        var started = await manager.StartInstanceAsync(profile.Id);
        Assert.True(started.Success);

        var stopTask = manager.StopInstanceAsync(profile.Id);
        await Task.Delay(150);

        var saved = manager.GetConfiguration(profile.Id);
        saved.Settings.Protection.MinHpPotionPercent = 91;
        var outcome = await manager.SaveConfigurationAsync(profile.Id, saved);

        // Stopping is not an active state: the save persists but honestly reports that no
        // reload was attempted and the config applies on the next start.
        Assert.True(outcome.Success);
        Assert.False(outcome.ReloadAttempted);
        Assert.Equal(0, runtime.ReloadCalls);

        var stopResult = await stopTask;
        Assert.True(stopResult.Success);

        var restarted = await manager.StartInstanceAsync(profile.Id);
        Assert.True(restarted.Success);
        Assert.Equal(91, runtime.LastStartedConfiguration.Settings.Protection.MinHpPotionPercent);

        // Config was unchanged between store and start, so the reconcile must not reload.
        Assert.Equal(0, runtime.ReloadCalls);
    }

    [Fact]
    public async Task SaveConfigurationAsync_DuringRestart_ReconcilesSavedConfigIntoStartedInstance()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Restarter"));
        var runtime = _runtimes[profile.Id];
        runtime.StopDelayMs = 800;
        runtime.StartDelayMs = 200;

        var initial = manager.GetConfiguration(profile.Id);
        initial.Settings.Protection.MinHpPotionPercent = 75;
        manager.SaveConfiguration(profile.Id, initial);

        var started = await manager.StartInstanceAsync(profile.Id);
        Assert.True(started.Success);

        // Restart: synchronous status transitions lead into an 800 ms stop delay, so the save
        // below deterministically lands while the instance is stopping.
        var restartTask = manager.RestartInstanceAsync(profile.Id);
        await Task.Delay(150);

        var saved = manager.GetConfiguration(profile.Id);
        saved.Settings.Protection.MinHpPotionPercent = 93;
        var outcome = await manager.SaveConfigurationAsync(profile.Id, saved);

        Assert.True(outcome.Success);
        Assert.False(outcome.ReloadAttempted);
        Assert.Equal(0, runtime.ReloadCalls);

        var restartResult = await restartTask;
        Assert.True(restartResult.Success);

        // The restart consumed the pre-save configuration; the reconcile must detect the
        // divergence and push the saved settings into the running instance.
        Assert.True(runtime.ReloadCalls >= 1);
        Assert.Equal(93, manager.GetConfiguration(profile.Id).Settings.Protection.MinHpPotionPercent);
        Assert.True(HasLog(manager.GetLogs(profile.Id), "Applied configuration saved while the instance was starting"));
    }

    [Fact]
    public async Task SaveConfigurationAsync_WhileStarting_WaitsForLifecycleAndReloads()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Starter"));
        var runtime = _runtimes[profile.Id];
        runtime.StartDelayMs = 700;

        var startTask = manager.StartInstanceAsync(profile.Id);
        await Task.Delay(150);
        Assert.Equal(BotInstanceStatus.Starting, manager.GetSnapshot(profile.Id).Status);

        var saved = manager.GetConfiguration(profile.Id);
        saved.Settings.Protection.MinHpPotionPercent = 88;
        var outcome = await manager.SaveConfigurationAsync(profile.Id, saved);

        // The reload is serialized behind the in-flight start instead of racing the spawn.
        Assert.True(outcome.ReloadAttempted);
        Assert.True(outcome.ReloadSucceeded);
        Assert.True(outcome.Success);
        Assert.True(runtime.ReloadCalls >= 1);

        var startResult = await startTask;
        Assert.True(startResult.Success);
        Assert.Equal(88, manager.GetConfiguration(profile.Id).Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public async Task SaveConfigurationAsync_ReloadFailureWithEmptyMessage_ReportsHonestFailure()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Rejecter"));
        var runtime = _runtimes[profile.Id];

        var started = await manager.StartInstanceAsync(profile.Id);
        Assert.True(started.Success);

        runtime.ReloadResult = BotOperationResult.Fail(
            string.Empty,
            string.Empty,
            BotInstanceStatus.Error,
            string.Empty
        );
        var rejected = await manager.SaveConfigurationAsync(profile.Id, ConfigWithHpPercent(55));
        Assert.False(rejected.Success);
        Assert.True(rejected.ReloadAttempted);
        Assert.False(rejected.ReloadSucceeded);
        Assert.False(string.IsNullOrWhiteSpace(rejected.ErrorMessage));

        runtime.ReloadResult = BotOperationResult.Fail(
            string.Empty,
            string.Empty,
            BotInstanceStatus.Error,
            "IPC channel is not connected."
        );
        var failed = await manager.SaveConfigurationAsync(profile.Id, ConfigWithHpPercent(56));
        Assert.False(failed.Success);
        Assert.Contains("IPC channel is not connected", failed.ErrorMessage);

        // Persistence is independent of the reload outcome: reopening reads the saved values.
        Assert.Equal(56, manager.GetConfiguration(profile.Id).Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public async Task ApplyConfigurationToMany_ReloadFailure_SurfacesFailedResultNotSilentSuccess()
    {
        using var manager = CreateManager();
        var good = manager.AddCharacter(MakeProfile("GoodTarget"));
        var bad = manager.AddCharacter(MakeProfile("BadTarget"));

        Assert.True((await manager.StartInstanceAsync(good.Id)).Success);
        Assert.True((await manager.StartInstanceAsync(bad.Id)).Success);

        _runtimes[bad.Id].ReloadResult = BotOperationResult.Fail(
            string.Empty,
            string.Empty,
            BotInstanceStatus.Error,
            string.Empty
        );

        var source = ConfigWithHpPercent(44);
        var results = await manager.ApplyConfigurationToManyAsync(new[] { good.Id, bad.Id }, source);

        Assert.Equal(2, results.Count);
        var goodResult = results.Single(r => r.InstanceId == good.Id);
        var badResult = results.Single(r => r.InstanceId == bad.Id);

        Assert.True(goodResult.Success);
        Assert.False(badResult.Success);
        Assert.Contains("reload failed", badResult.ErrorMessage);
        Assert.False(string.IsNullOrWhiteSpace(badResult.ErrorMessage));

        // Both targets' stores received the configuration regardless of reload outcome.
        Assert.Equal(44, manager.GetConfiguration(good.Id).Settings.Protection.MinHpPotionPercent);
        Assert.Equal(44, manager.GetConfiguration(bad.Id).Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public void RegisterCurrentCharacter_SwitchingCharacters_KeepsSyncedSettingsIsolated()
    {
        using var manager = CreateManager();
        var charA = manager.AddCharacter(MakeProfile("SyncA"));
        var charB = manager.AddCharacter(MakeProfile("SyncB"));

        var settingsA1 = new PlayerConfig.PlayerConfigProfile
        {
            Protection = new ProtectionConfig { MinHpPotionPercent = 31 },
        };
        var settingsB = new PlayerConfig.PlayerConfigProfile
        {
            Protection = new ProtectionConfig { MinHpPotionPercent = 32 },
        };
        var settingsA2 = new PlayerConfig.PlayerConfigProfile
        {
            Protection = new ProtectionConfig { MinHpPotionPercent = 33 },
        };

        manager.RegisterCurrentCharacter("SyncA", "Aege", "Default", null, settingsA1);
        manager.RegisterCurrentCharacter("SyncB", "Aege", "Default", null, settingsB);
        manager.RegisterCurrentCharacter("SyncA", "Aege", "Default", null, settingsA2);

        Assert.Equal(33, manager.GetConfiguration(charA.Id).Settings.Protection.MinHpPotionPercent);
        Assert.Equal(32, manager.GetConfiguration(charB.Id).Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public void ServerMetadataCorrection_CorrectsPersistsResyncsLegacyAndRaisesCollectionChanged()
    {
        BotRuntimePollResult TelemetryFor(CharacterProfile profile) =>
            new()
            {
                Status = BotInstanceStatus.Running,
                Stage = BotHealthStage.Hunting,
                ProcessRunning = true,
                IpcConnected = true,
                IpcStatus = "Connected",
                ServerName = "RealServer",
                CharacterName = profile.CharacterName,
            };

        // The factory re-runs when RegisterCurrentCharacter flips LaunchMode to AttachCurrent
        // and the instance is recreated, so telemetry must be configured at creation time.
        using var manager = CreateManager(
            (profile, runtime) =>
            {
                if (string.Equals(profile.CharacterName, "Healer", StringComparison.OrdinalIgnoreCase))
                    runtime.PollOverride = TelemetryFor(profile);
            }
        );
        var profile = manager.AddCharacter(MakeProfile("Healer", server: "WrongServer"));

        var collectionChanged = false;
        manager.CollectionChanged += () => collectionChanged = true;

        // Registration polls the runtime, which reports the actually joined server.
        manager.RegisterCurrentCharacter("Healer", "WrongServer", "Default");

        Assert.Equal("RealServer", manager.GetProfile(profile.Id).ServerName);
        Assert.True(collectionChanged);
        Assert.True(HasLog(manager.GetLogs(profile.Id), "Server metadata corrected to 'RealServer'"));

        // Legacy mirror exists under the corrected identity, not the stale one.
        var safeServer = ProfileManager.SanitizeFileSegment("RealServer");
        var safeChar = ProfileManager.SanitizeFileSegment("Healer");
        var correctedLegacy = Path.Combine(_userRoot, "Default", $"{safeServer}_{safeChar}.json");
        Assert.True(File.Exists(correctedLegacy));
        Assert.False(File.Exists(Path.Combine(_userRoot, "Default", $"WrongServer_{safeChar}.json")));

        // Correction is persisted: a fresh manager reload still sees the real server.
        using var reloaded = new BotManager(_configRoot, _userRoot, (_, _) => new InstrumentedRuntime());
        reloaded.Load();
        Assert.Equal("RealServer", reloaded.GetProfile(profile.Id).ServerName);
    }

    [Fact]
    public void ServerMetadataCorrection_IgnoresTelemetryForDifferentCharacter()
    {
        using var manager = CreateManager(
            (profile, runtime) =>
            {
                if (string.Equals(profile.CharacterName, "Guarded", StringComparison.OrdinalIgnoreCase))
                {
                    runtime.PollOverride = new BotRuntimePollResult
                    {
                        Status = BotInstanceStatus.Running,
                        Stage = BotHealthStage.Hunting,
                        ProcessRunning = true,
                        ServerName = "RealServer",
                        CharacterName = "SomeoneElse",
                    };
                }
            }
        );
        var profile = manager.AddCharacter(MakeProfile("Guarded", server: "WrongServer"));

        manager.RegisterCurrentCharacter("Guarded", "WrongServer", "Default");

        // Identity mismatch: the stored server must stay untouched (no cross-character merge).
        Assert.Equal("WrongServer", manager.GetProfile(profile.Id).ServerName);
        Assert.False(HasLog(manager.GetLogs(profile.Id), "Server metadata corrected"));
    }

    [Fact]
    public void SaveConfiguration_NullConfiguration_Throws()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("InvalidNull"));

        Assert.Throws<ArgumentNullException>(() => manager.SaveConfiguration(profile.Id, null));
    }

    [Fact]
    public void SaveConfiguration_NullSettings_RoundTripsWithDefaults()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("InvalidSettings"));

        var cfg = manager.GetConfiguration(profile.Id);
        cfg.Settings = null;
        manager.SaveConfiguration(profile.Id, cfg);

        var loaded = manager.GetConfiguration(profile.Id);
        Assert.NotNull(loaded.Settings);
        Assert.Equal(75, loaded.Settings.Protection.MinHpPotionPercent);
    }

    [Fact]
    public void GetConfiguration_WithoutLiveSession_NeverAltersStoredValues()
    {
        using var manager = CreateManager();
        var profile = manager.AddCharacter(MakeProfile("Offline"));

        var cfg = manager.GetConfiguration(profile.Id);
        cfg.Settings.Protection.MinHpPotionPercent = 64;
        manager.SaveConfiguration(profile.Id, cfg);

        // Game.Player is null in tests: the live-session sync must be a strict no-op.
        for (var i = 0; i < 3; i++)
            Assert.Equal(64, manager.GetConfiguration(profile.Id).Settings.Protection.MinHpPotionPercent);
    }

    private static bool HasLog(IReadOnlyList<CharacterLogEntry> logs, string fragment) =>
        logs.Any(entry => entry.Message.Contains(fragment));

    private sealed class InstrumentedRuntime : IBotInstanceRuntime
    {
        private int _reloadCalls;
        private volatile bool _started;

        public bool IsCurrentProcess { get; init; }
        public bool SupportsPause => true;
        public int StartDelayMs { get; set; }
        public int StopDelayMs { get; set; }
        public BotRuntimePollResult PollOverride { get; set; }

        public BotOperationResult ReloadResult { get; set; } =
            BotOperationResult.Ok(string.Empty, string.Empty, BotInstanceStatus.Running);

        public CharacterConfiguration LastStartedConfiguration { get; private set; }
        public int ReloadCalls => Volatile.Read(ref _reloadCalls);

        public event Action<string, LogLevel> LogEmitted;

        public async Task StartAsync(
            CharacterProfile profile,
            CharacterConfiguration configuration,
            CancellationToken token
        )
        {
            LastStartedConfiguration = configuration?.DeepClone();
            if (StartDelayMs > 0)
                await Task.Delay(StartDelayMs, token).ConfigureAwait(false);

            _started = true;
            LogEmitted?.Invoke($"Started {profile.CharacterName}", LogLevel.Notify);
        }

        public async Task StopAsync(CancellationToken token)
        {
            if (StopDelayMs > 0)
                await Task.Delay(StopDelayMs, token).ConfigureAwait(false);

            _started = false;
            LogEmitted?.Invoke("Stopped", LogLevel.Notify);
        }

        public Task PauseAsync(CancellationToken token) => Task.CompletedTask;

        public Task ResumeAsync(CancellationToken token) => Task.CompletedTask;

        public BotRuntimePollResult PollStatus() =>
            PollOverride
            ?? new BotRuntimePollResult
            {
                Status = _started ? BotInstanceStatus.Running : BotInstanceStatus.Stopped,
                ProcessRunning = _started,
            };

        public Task<BotOperationResult> ReloadConfigAsync(CancellationToken token)
        {
            Interlocked.Increment(ref _reloadCalls);
            return Task.FromResult(ReloadResult);
        }

        public void Dispose() { }
    }
}

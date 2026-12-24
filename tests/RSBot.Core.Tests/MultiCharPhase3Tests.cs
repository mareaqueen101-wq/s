using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
using Xunit;

namespace RSBot.Core.Tests;

[Collection("GlobalConfigIsolation")]
public sealed class MultiCharPhase3Tests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _tempRoot;
    private readonly string _configRoot;
    private readonly string _userRoot;

    public MultiCharPhase3Tests(ITestOutputHelper output)
    {
        _output = output;
        _tempRoot = Path.Combine(Path.GetTempPath(), "OasisBot_Phase3Tests_" + Guid.NewGuid().ToString("N"));
        _configRoot = Path.Combine(_tempRoot, "Configurations");
        _userRoot = Path.Combine(_tempRoot, "User");
        Directory.CreateDirectory(_configRoot);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        ProfileManager.ClearSelectedProfileOverride();
        GeneralConfig.ClearInstanceIsolation();
        InstanceRuntimeContext.Clear();
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { }
    }

    [Fact]
    public void InstanceRuntimeContext_IsolatesLogAndBootErrorPaths_AndRestoresStandalone()
    {
        var defaultLog = InstanceRuntimeContext.ResolveLogPath("Exceptions", "test.txt");
        var defaultBoot = InstanceRuntimeContext.ResolveBootErrorLogPath();
        Assert.DoesNotContain(Path.Combine("User", "Instances"), defaultLog, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(
            Path.Combine("Data", "Logs", "boot-error.log"),
            defaultBoot,
            StringComparison.OrdinalIgnoreCase
        );

        InstanceRuntimeContext.SetInstance("char-alpha", _userRoot);
        var isolatedLog = InstanceRuntimeContext.ResolveLogPath("Exceptions", "test.txt");
        var isolatedBoot = InstanceRuntimeContext.ResolveBootErrorLogPath();
        var isolatedTemp = InstanceRuntimeContext.ResolveTempDirectory();

        Assert.True(InstanceRuntimeContext.IsIsolated);
        Assert.StartsWith(Path.Combine(_userRoot, "Instances", "char-alpha"), isolatedLog);
        Assert.EndsWith(Path.Combine("Logs", "Exceptions", "test.txt"), isolatedLog);
        Assert.StartsWith(Path.Combine(_userRoot, "Instances", "char-alpha"), isolatedBoot);
        Assert.EndsWith(Path.Combine("Logs", "boot-error.log"), isolatedBoot);
        Assert.StartsWith(Path.Combine(_userRoot, "Instances", "char-alpha"), isolatedTemp);

        InstanceRuntimeContext.Clear();
        Assert.False(InstanceRuntimeContext.IsIsolated);
    }

    [Fact]
    public void ProfileManager_OverrideSelectedProfile_DoesNotMutatePersistedProfilesJson()
    {
        var originalSelected = ProfileManager.SelectedProfile;
        var profilesPath = Path.Combine(Kernel.BasePath, "User", "Profiles.json");
        var beforeText = File.Exists(profilesPath) ? File.ReadAllText(profilesPath) : null;

        Assert.True(ProfileManager.OverrideSelectedProfile("IsolatedChildProfile"));
        Assert.Equal("IsolatedChildProfile", ProfileManager.SelectedProfile);

        var afterText = File.Exists(profilesPath) ? File.ReadAllText(profilesPath) : null;
        Assert.Equal(beforeText, afterText);

        ProfileManager.ClearSelectedProfileOverride();
        Assert.Equal(originalSelected, ProfileManager.SelectedProfile);
    }

    [Fact]
    public void CharacterConfigStore_SkipsInstancesDirectoryDuringLegacyImport()
    {
        var instancesDir = Path.Combine(_userRoot, "Instances", "inst-01");
        Directory.CreateDirectory(instancesDir);
        File.WriteAllText(Path.Combine(instancesDir, "Settings.json"), "{ \"test\": true }");
        File.WriteAllText(Path.Combine(instancesDir, "FakeChar.json"), "{ \"Training\": {} }");

        var realProfileDir = Path.Combine(_userRoot, "MainProfile");
        Directory.CreateDirectory(realProfileDir);
        File.WriteAllText(Path.Combine(realProfileDir, "RealHero.json"), "{ \"Training\": { \"Index\": 0 } }");

        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var manifest = new BotManagerManifest();
        var imported = store.MigrateLegacyUserProfiles(manifest);

        Assert.Equal(1, imported);
        Assert.Single(manifest.Characters);
        Assert.Equal("RealHero", manifest.Characters[0].CharacterName);
    }

    [Fact]
    public async Task CharacterConfigStore_ConcurrentWrites_PreserveAllConfigurations()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var tasks = Enumerable
            .Range(0, 12)
            .Select(i =>
                Task.Run(() =>
                {
                    var id = $"char-{i:00}";
                    for (var round = 0; round < 10; round++)
                    {
                        var cfg = new CharacterConfiguration { CharacterId = id };
                        cfg.Settings.Training.Index = round;
                        store.SaveConfiguration(id, cfg);
                    }
                })
            )
            .ToArray();

        await Task.WhenAll(tasks);

        for (var i = 0; i < 12; i++)
        {
            var id = $"char-{i:00}";
            var loaded = store.LoadConfiguration(id, out var warning);
            Assert.True(string.IsNullOrEmpty(warning), $"Unexpected warning for {id}: {warning}");
            Assert.Equal(9, loaded.Settings.Training.Index);
        }
    }

    [Fact]
    public async Task ConfigFileLock_SerializesConcurrentUpdatesWithoutLostIncrements()
    {
        var path = Path.Combine(_tempRoot, "counter.json");
        var cfg = new Config<CounterModel>(path);
        cfg.Save();

        var writers = Enumerable
            .Range(0, 8)
            .Select(_ =>
                Task.Run(() =>
                {
                    for (var i = 0; i < 10; i++)
                        cfg.Update(data => data.Count++);
                })
            )
            .ToArray();

        await Task.WhenAll(writers);

        var verify = new Config<CounterModel>(path);
        verify.Load();
        Assert.Equal(80, verify.Data.Count);
    }

    [Fact]
    public async Task Ipc_GetLiveGameData_RoundTripsLargePayloadAndTracksLatency()
    {
        var pipeName = IpcPipeName.Create("phase3-live");
        var handler = new Phase3FakeHandler(skillCount: 120, itemCount: 40);

        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 500);

        var acceptTask = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await acceptTask;

        var live = await server.RequestLiveGameDataAsync(5000);
        Assert.NotNull(live);
        Assert.True(live.HasLiveSession);
        Assert.Equal("LiveMage", live.CharacterName);
        Assert.Equal("Oasis", live.ServerName);
        Assert.Equal((ushort)25000, live.RegionId);
        Assert.Equal(120, live.KnownSkills.Count);
        Assert.Equal(40, live.InventoryItems.Count);
        Assert.Equal(new[] { "AllyOne", "AllyTwo" }, live.PartyMembers);
        Assert.True(server.LastLatencyMs >= 0);

        var pingAck = await server.SendAckCommandAsync(IpcCommandTypes.Ping);
        Assert.True(pingAck.Success);
        Assert.Equal((ushort)25000, pingAck.Telemetry.RegionId);
        Assert.True(pingAck.Telemetry.IsTeleporting);
        Assert.True(server.LastLatencyMs > 0);
    }

    [Fact]
    public async Task Ipc_MoveTo_ForwardsTargetPositionAndReturnsAck()
    {
        var pipeName = IpcPipeName.Create("phase3-move");
        var handler = new Phase3FakeHandler(skillCount: 0, itemCount: 0);

        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 500);

        var acceptTask = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await acceptTask;

        var ack = await server.MoveToAsync(
            new IpcMoveToPayload
            {
                RegionId = 25000,
                XOffset = 100f,
                YOffset = -200f,
                ZOffset = 12f,
            },
            5000
        );

        Assert.True(ack.Success);
        Assert.NotNull(handler.LastMoveTarget);
        Assert.Equal((ushort)25000, handler.LastMoveTarget.RegionId);
        Assert.Equal(100f, handler.LastMoveTarget.XOffset);
        Assert.Equal(-200f, handler.LastMoveTarget.YOffset);
        Assert.Equal(12f, handler.LastMoveTarget.ZOffset);
    }

    [Fact]
    public async Task BotManager_BatchControls_ExecuteIndependentlyWhenOneFails()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var runtimes = new Dictionary<string, ScriptableFakeRuntime>(StringComparer.OrdinalIgnoreCase);

        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (profile, _) =>
            {
                var rt = new ScriptableFakeRuntime(profile.CharacterName == "BoomChar");
                runtimes[profile.Id] = rt;
                return rt;
            }
        );

        var good1 = manager.AddCharacter(MakeProfile("GoodOne", BotLaunchMode.Headless));
        var boom = manager.AddCharacter(MakeProfile("BoomChar", BotLaunchMode.Headless));
        var good2 = manager.AddCharacter(MakeProfile("GoodTwo", BotLaunchMode.Headless));

        var startResults = await manager.StartManyAsync(new[] { good1.Id, boom.Id, good2.Id });
        Assert.Equal(3, startResults.Count);
        Assert.True(startResults.Single(r => r.InstanceId == good1.Id).Success);
        Assert.False(startResults.Single(r => r.InstanceId == boom.Id).Success);
        Assert.True(startResults.Single(r => r.InstanceId == good2.Id).Success);

        var pauseResults = await manager.PauseManyAsync(new[] { good1.Id, boom.Id, good2.Id });
        Assert.True(pauseResults.Single(r => r.InstanceId == good1.Id).Success);
        Assert.True(pauseResults.Single(r => r.InstanceId == good2.Id).Success);

        var resumeResults = await manager.ResumeManyAsync(new[] { good1.Id, good2.Id });
        Assert.All(resumeResults, r => Assert.True(r.Success));

        var stopResults = await manager.StopManyAsync(new[] { good1.Id, boom.Id, good2.Id });
        Assert.All(stopResults, r => Assert.True(r.Success));
    }

    [Fact]
    public async Task BotManager_ApplyConfigurationToMany_PreservesTargetTrainingAreas()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new ScriptableFakeRuntime(false));

        var src = manager.AddCharacter(MakeProfile("SourceChar", BotLaunchMode.Headless));
        var dst1 = manager.AddCharacter(MakeProfile("TargetOne", BotLaunchMode.Headless));
        var dst2 = manager.AddCharacter(MakeProfile("TargetTwo", BotLaunchMode.Headless));

        var srcCfg = manager.GetConfiguration(src.Id);
        srcCfg.Settings.Protection.MinHpPotionPercent = 77;
        srcCfg.Settings.Training.Areas = new List<TrainingAreaConfig>
        {
            new()
            {
                Name = "SourceSpot",
                Region = 1111,
                Radius = 40,
            },
        };
        manager.SaveConfiguration(src.Id, srcCfg);

        var dst1Cfg = manager.GetConfiguration(dst1.Id);
        dst1Cfg.Settings.Training.Areas = new List<TrainingAreaConfig>
        {
            new()
            {
                Name = "TargetOneSpot",
                Region = 2222,
                Radius = 60,
            },
        };
        manager.SaveConfiguration(dst1.Id, dst1Cfg);

        var results = await manager.ApplyConfigurationToManyAsync(
            new[] { dst1.Id, dst2.Id },
            srcCfg,
            includeTrainingAreas: false
        );

        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.True(r.Success));

        var reloaded1 = manager.GetConfiguration(dst1.Id);
        Assert.Equal(77, reloaded1.Settings.Protection.MinHpPotionPercent);
        Assert.Equal("TargetOneSpot", reloaded1.Settings.Training.Areas[0].Name);
        Assert.Equal((ushort)2222, reloaded1.Settings.Training.Areas[0].Region);
    }

    [Fact]
    public async Task BotManager_StartEligible_RespectsAutoStartOrderAndConcurrencyLimit()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new ScriptableFakeRuntime(false));
        manager.SetMaxConcurrentInstances(2);

        var normal = manager.AddCharacter(MakeProfile("NormalA", BotLaunchMode.Headless, autoStart: false));
        var auto1 = manager.AddCharacter(MakeProfile("AutoB", BotLaunchMode.Headless, autoStart: true));
        var auto2 = manager.AddCharacter(MakeProfile("AutoC", BotLaunchMode.Headless, autoStart: true));

        var results = await manager.StartEligibleAsync(autoStartOnly: false);
        Assert.Equal(3, results.Count);
        Assert.True(results.Single(r => r.InstanceId == auto1.Id).Success);
        Assert.True(results.Single(r => r.InstanceId == auto2.Id).Success);
        Assert.False(results.Single(r => r.InstanceId == normal.Id).Success);
        Assert.Equal(2, manager.GetSummary().ActiveCount);
    }

    [Fact]
    public void AdvancedConfig_SkillMatrixBuffingMembersRouteScriptsAndAreas_RoundTrip()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var cfg = new CharacterConfiguration { CharacterId = "adv-01" };
        cfg.Settings.Skills.AttackSkillsByRarity[0] = new List<uint> { 101, 102, 103 };
        cfg.Settings.Skills.AttackSkillsByRarity[2] = new List<uint> { 201, 202 };
        cfg.Settings.Shopping.PotionGroup = new List<string> { "ITEM_ETC_HP_POTION_04" };
        cfg.Settings.Shopping.WeaponGroup = new List<string> { "ITEM_CH_SPEAR_08" };

        var member = new BuffingPartyMember
        {
            Name = "ClericAlly",
            Group = "Support",
            Buffs = new List<uint> { 9001, 9002 },
        };
        cfg.Settings.Party.Buffing.SelectedGroup = "Support";
        cfg.Settings.Party.Buffing.Groups = new List<string> { "Default", "Support" };
        cfg.Settings.Party.Buffing.Members = member.Serialize();

        cfg.Settings.Trade.RouteScriptList = new List<string> { "JanganToDW" };
        cfg.Settings.Trade.RouteScripts["JanganToDW"] = new List<string>
        {
            @"Scripts\Trade\jg_dw_1.txt",
            @"Scripts\Trade\jg_dw_2.txt",
        };
        cfg.Settings.Lure.Area = new TrainingAreaConfig
        {
            Name = "LureSpot",
            Region = 24698,
            X = 1234.5f,
            Y = -678.25f,
            Z = 10.0f,
            Radius = 55,
            IsActive = true,
        };

        store.SaveConfiguration("adv-01", cfg);
        var reloaded = store.LoadConfiguration("adv-01", out var warning);
        Assert.True(string.IsNullOrEmpty(warning));
        Assert.Equal(new uint[] { 101, 102, 103 }, reloaded.Settings.Skills.AttackSkillsByRarity[0]);
        Assert.Equal(new uint[] { 201, 202 }, reloaded.Settings.Skills.AttackSkillsByRarity[2]);
        Assert.Equal("ITEM_ETC_HP_POTION_04", reloaded.Settings.Shopping.PotionGroup[0]);
        Assert.Equal("Support", reloaded.Settings.Party.Buffing.SelectedGroup);

        var parsed = new BuffingPartyMember(
            reloaded.Settings.Party.Buffing.Members.Split(';', StringSplitOptions.RemoveEmptyEntries)[0]
        );
        Assert.Equal("ClericAlly", parsed.Name);
        Assert.Equal("Support", parsed.Group);
        Assert.Equal(new uint[] { 9001, 9002 }, parsed.Buffs);
        Assert.Equal(2, reloaded.Settings.Trade.RouteScripts["JanganToDW"].Count);
        Assert.Equal((ushort)24698, reloaded.Settings.Lure.Area.Region);
    }

    [Fact]
    public async Task ScalabilityBenchmark_ConcurrentIpcChannels_MeasuresLatencyAndCleansUp()
    {
        var counts = new[] { 1, 4, 8, 12 };
        foreach (var count in counts)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            using var proc = Process.GetCurrentProcess();
            proc.Refresh();
            var memBefore = proc.WorkingSet64;
            var threadsBefore = proc.Threads.Count;
            var handlesBefore = proc.HandleCount;

            var swStart = Stopwatch.StartNew();
            var servers = new List<BotIpcServer>(count);
            var clients = new List<BotIpcClient>(count);
            var connectTasks = new List<Task>(count);

            for (var i = 0; i < count; i++)
            {
                var pipe = IpcPipeName.Create($"bench-{count}-{i}");
                var server = new BotIpcServer(pipe);
                var client = new BotIpcClient(pipe, new Phase3FakeHandler(10, 5), telemetryIntervalMs: 500);
                servers.Add(server);
                clients.Add(client);
                var accept = server.WaitForConnectionAsync(5000);
                connectTasks.Add(Task.WhenAll(accept, client.ConnectAsync(5000)));
            }

            await Task.WhenAll(connectTasks);
            swStart.Stop();

            var latencies = new List<double>(count * 5);
            for (var round = 0; round < 5; round++)
            {
                var pingSw = servers
                    .Select(async s =>
                    {
                        var sw = Stopwatch.StartNew();
                        var ack = await s.SendAckCommandAsync(IpcCommandTypes.Ping, 5000);
                        sw.Stop();
                        Assert.True(ack.Success);
                        return sw.Elapsed.TotalMilliseconds;
                    })
                    .ToArray();
                latencies.AddRange(await Task.WhenAll(pingSw));
            }

            latencies.Sort();
            var avgMs = latencies.Average();
            var p95Ms = latencies[(int)Math.Clamp(Math.Ceiling(latencies.Count * 0.95) - 1, 0, latencies.Count - 1)];

            proc.Refresh();
            var memDeltaMb = (proc.WorkingSet64 - memBefore) / (1024d * 1024d);
            var threadDelta = proc.Threads.Count - threadsBefore;
            var handleDelta = proc.HandleCount - handlesBefore;

            var swStop = Stopwatch.StartNew();
            foreach (var c in clients)
                c.Dispose();
            foreach (var s in servers)
                s.Dispose();
            swStop.Stop();

            var benchLine =
                $"[BENCH N={count, 2}] start={swStart.ElapsedMilliseconds, 4}ms | "
                + $"avgPing={avgMs:F2}ms p95={p95Ms:F2}ms | "
                + $"stop={swStop.ElapsedMilliseconds, 3}ms | "
                + $"dMem={memDeltaMb:+0.0;-0.0}MB dThr={threadDelta:+0;-0} dHnd={handleDelta:+0;-0}";
            _output.WriteLine(benchLine);
            try
            {
                File.AppendAllText(
                    Path.Combine(Path.GetTempPath(), "oasisbot-phase3-bench.txt"),
                    benchLine + Environment.NewLine
                );
            }
            catch { }

            Assert.True(avgMs < 250, $"Unexpected IPC ping latency ({avgMs:F1}ms) at N={count}.");
        }
    }

    [Fact]
    public async Task ProcessBotRuntime_MissingExecutable_FailsGracefullyWithoutLeakingState()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var missingExe = Path.Combine(_tempRoot, "NonExistent_OasisBot.exe");
        using var runtime = new ProcessBotRuntime(store, missingExe, ipcConnectTimeoutMs: 500);

        var profile = MakeProfile("MissingBin", BotLaunchMode.Headless);
        var cfg = new CharacterConfiguration { CharacterId = profile.Id };

        await Assert.ThrowsAsync<FileNotFoundException>(() => runtime.StartAsync(profile, cfg, CancellationToken.None));
        var poll = runtime.PollStatus();
        Assert.Equal(BotInstanceStatus.Stopped, poll.Status);
        Assert.False(poll.IpcConnected);
    }

    private static CharacterProfile MakeProfile(string name, BotLaunchMode mode, bool autoStart = false) =>
        new()
        {
            CharacterName = name,
            ServerName = "Oasis",
            ProfileName = "Default",
            LaunchMode = mode,
            AutoStart = autoStart,
        };

    private sealed class CounterModel
    {
        public int Count { get; set; }
    }

    private sealed class Phase3FakeHandler : IBotIpcCommandHandler
    {
        private readonly int _skillCount;
        private readonly int _itemCount;

        public Phase3FakeHandler(int skillCount, int itemCount)
        {
            _skillCount = skillCount;
            _itemCount = itemCount;
        }

        public IpcTelemetryPayload GetTelemetry() =>
            new()
            {
                ProcessRunning = true,
                BotInitialized = true,
                ClientConnected = true,
                CharacterLoggedIn = true,
                BotRunning = true,
                Stage = BotHealthStage.Hunting,
                Status = BotInstanceStatus.Running,
                CharacterName = "LiveMage",
                ServerName = "Oasis",
                RegionId = 25000,
                PosX = 6400f,
                PosY = 1100f,
                PosZ = 15f,
                IsTeleporting = true,
                Level = 95,
                Health = 22000,
                MaxHealth = 25000,
                Mana = 30000,
                MaxMana = 32000,
                TimestampUtc = DateTime.UtcNow,
            };

        public IpcLiveGameDataPayload GetLiveGameData()
        {
            var payload = new IpcLiveGameDataPayload
            {
                HasLiveSession = true,
                ClientConnected = true,
                CharacterName = "LiveMage",
                ServerName = "Oasis",
                RegionId = 25000,
                PosX = 6400f,
                PosY = 1100f,
                PosZ = 15f,
                CurrentAreaName = "JanganWest",
                PartyMembers = new List<string> { "AllyOne", "AllyTwo" },
                DataSourceMessage = "Live test fixture.",
            };

            for (var i = 0; i < _skillCount; i++)
            {
                payload.KnownSkills.Add(
                    new IpcSkillInfo
                    {
                        Id = (uint)(1000 + i),
                        Name = $"Skill_{i}",
                        CodeName = $"SKILL_TEST_{i}",
                        Level = 10,
                        TargetsEnemy = true,
                    }
                );
            }

            for (var i = 0; i < _itemCount; i++)
            {
                payload.InventoryItems.Add(
                    new IpcItemInfo
                    {
                        ItemId = (uint)(5000 + i),
                        Name = $"Item_{i}",
                        CodeName = $"ITEM_TEST_{i}",
                        Slot = (byte)(13 + i),
                        Amount = 1,
                    }
                );
            }

            return payload;
        }

        public IpcAckPayload StartBot() => new() { Success = true, Telemetry = GetTelemetry() };

        public IpcAckPayload StopBot() => new() { Success = true, Telemetry = GetTelemetry() };

        public IpcAckPayload PauseBot() => new() { Success = true, Telemetry = GetTelemetry() };

        public IpcAckPayload ResumeBot() => new() { Success = true, Telemetry = GetTelemetry() };

        public IpcAckPayload ReloadConfig() => new() { Success = true, Telemetry = GetTelemetry() };

        public IpcMoveToPayload LastMoveTarget { get; private set; }

        public IpcAckPayload MoveTo(IpcMoveToPayload target)
        {
            LastMoveTarget = target;
            return new IpcAckPayload { Success = target != null, Message = "Move forwarded." };
        }

        public void RequestShutdown() { }
    }

    private sealed class ScriptableFakeRuntime : IBotInstanceRuntime
    {
        private readonly bool _failStart;
        private bool _running;
        private bool _paused;

        public bool IsCurrentProcess => false;
        public bool SupportsPause => true;

        public event Action<string, LogLevel> LogEmitted;

        public ScriptableFakeRuntime(bool failStart)
        {
            _failStart = failStart;
        }

        public Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token)
        {
            if (_failStart)
                throw new InvalidOperationException($"Simulated start failure for '{profile.CharacterName}'.");

            _running = true;
            _paused = false;
            LogEmitted?.Invoke("Started fake runtime.", LogLevel.Notify);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken token)
        {
            _running = false;
            _paused = false;
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken token)
        {
            _paused = true;
            return Task.CompletedTask;
        }

        public Task ResumeAsync(CancellationToken token)
        {
            _paused = false;
            return Task.CompletedTask;
        }

        public BotRuntimePollResult PollStatus()
        {
            var status = BotInstanceStatus.Stopped;
            var stage = BotHealthStage.Stopped;
            if (_running)
            {
                status = _paused ? BotInstanceStatus.Paused : BotInstanceStatus.Running;
                stage = _paused ? BotHealthStage.Paused : BotHealthStage.Hunting;
            }

            return new BotRuntimePollResult
            {
                Status = status,
                Stage = stage,
                ProcessRunning = _running,
                IpcConnected = _running,
                IpcStatus = _running ? "Connected" : "Disconnected",
                BotRunning = _running,
                BotPaused = _paused,
            };
        }

        public void Dispose() { }
    }
}

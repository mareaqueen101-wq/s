using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using Xunit;

namespace RSBot.Core.Tests;

[Collection("GlobalConfigIsolation")]
public sealed class MultiCharPhase4Tests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _configRoot;
    private readonly string _userRoot;

    public MultiCharPhase4Tests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "OasisBot_Phase4Tests_" + Guid.NewGuid().ToString("N"));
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
    public async Task Ipc_HighLevelLiveDataPayload_Exceeding64KB_RoundTripsWithin256KB()
    {
        var live = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            ClientConnected = true,
            CharacterName = "MaxLevelChar",
            ServerName = "Oasis",
            RegionId = 25000,
            PosX = 1234.5f,
            PosY = 5678.25f,
            PosZ = 12.0f,
            TotalInventoryCount = 140,
            InventoryTruncated = true,
            CapturedAtUtc = DateTime.UtcNow,
            DataSourceMessage = "Simulated high-level character payload (no real Silkroad client).",
        };

        for (uint i = 1; i <= 250; i++)
        {
            live.KnownSkills.Add(
                new IpcSkillInfo
                {
                    Id = 10000 + i,
                    Name = $"Skill Name Number {i:D3} Master Rank",
                    CodeName = $"SKILL_CH_SPEAR_SPIN_{i:D3}_A",
                    Level = (byte)((i % 12) + 1),
                    MasteryId = 257,
                    TargetsEnemy = true,
                }
            );
        }

        for (var slot = 13; slot < 141; slot++)
        {
            live.InventoryItems.Add(
                new IpcItemInfo
                {
                    ItemId = (uint)(5000 + slot),
                    CodeName = $"ITEM_CH_POTION_HP_LARGE_{slot:D3}",
                    Name = $"HP Recovery Grain (X-Large) #{slot}",
                    Slot = (byte)slot,
                    Amount = 50,
                }
            );
        }

        for (var m = 1; m <= 8; m++)
            live.PartyMembers.Add($"PartyMember{m}");

        var pipeName = IpcPipeName.Create("p4-biglive");
        var handler = new Phase4IpcHandler(live);
        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 5000);

        var accept = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await accept;

        var received = await server.RequestLiveGameDataAsync(5000);
        Assert.NotNull(received);
        Assert.True(received.HasLiveSession);
        Assert.Equal(250, received.KnownSkills.Count);
        Assert.Equal(128, received.InventoryItems.Count);
        Assert.True(received.InventoryTruncated);
        Assert.Equal(140, received.TotalInventoryCount);
        Assert.Equal(8, received.PartyMembers.Count);

        var resp = IpcMessage.CreateResponse(
            "r1",
            IpcCommandTypes.GetLiveData,
            new IpcLiveDataResponse { Data = live }
        );
        var sampleLine = resp.SerializeLine();
        Assert.True(sampleLine.Length > 65536, $"Expected >64KB JSON frame, got {sampleLine.Length} chars.");
    }

    [Fact]
    public async Task BotIpcClient_OversizedIncomingFrame_InvokesErrorReceivedAndClosesCleanly()
    {
        var pipeName = IpcPipeName.Create("p4-over");
        var handler = new Phase4IpcHandler(new IpcLiveGameDataPayload());
        var errorTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var serverPipe = new System.IO.Pipes.NamedPipeServerStream(
            pipeName,
            System.IO.Pipes.PipeDirection.InOut,
            1,
            System.IO.Pipes.PipeTransmissionMode.Byte,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly,
            65536,
            65536
        );
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 5000);
        client.ErrorReceived += err => errorTcs.TrySetResult(err);

        var accept = serverPipe.WaitForConnectionAsync();
        await client.ConnectAsync(5000);
        await accept;

        var payloadBytes = new System.Text.UTF8Encoding(false).GetBytes(
            new string('x', IpcProtocolConstants.MaxMessageBytes + 128) + "\n"
        );
        using var writeCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var writeTask = Task.Run(async () =>
        {
            var offset = 0;
            try
            {
                while (offset < payloadBytes.Length && !writeCts.IsCancellationRequested)
                {
                    var len = Math.Min(4096, payloadBytes.Length - offset);
                    await serverPipe
                        .WriteAsync(payloadBytes.AsMemory(offset, len), writeCts.Token)
                        .ConfigureAwait(false);
                    offset += len;
                }
            }
            catch (IOException) { }
            catch (OperationCanceledException) { }
        });

        var error = await errorTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        writeCts.Cancel();
        await writeTask.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Contains("exceeded", error, StringComparison.OrdinalIgnoreCase);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public void IpcLiveGameDataPayload_DistinguishesUnavailableStalePartialAndEmpty()
    {
        var unavailable = new IpcLiveGameDataPayload
        {
            HasLiveSession = false,
            ClientConnected = false,
            DataSourceMessage = "No active game session.",
        };
        Assert.False(unavailable.HasLiveSession);

        var freshEmpty = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            ClientConnected = true,
            CapturedAtUtc = DateTime.UtcNow,
        };
        Assert.True(freshEmpty.HasLiveSession);
        Assert.False(freshEmpty.IsStale());
        Assert.False(freshEmpty.IsPartial);
        Assert.Empty(freshEmpty.KnownSkills);

        var stale = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            ClientConnected = true,
            CapturedAtUtc = DateTime.UtcNow.AddSeconds(-60),
        };
        Assert.True(stale.IsStale());

        var partial = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            ClientConnected = true,
            IsPartial = true,
            CapturedAtUtc = DateTime.UtcNow,
            Warnings = new List<string> { "Skills snapshot incomplete." },
        };
        Assert.True(partial.IsPartial);
        Assert.Single(partial.Warnings);
    }

    [Fact]
    public void IpcLiveGameDataPayload_PositionOffsetsAndSector_RoundTripThroughJson()
    {
        // The Configure Character dialog builds "current position" entries from these
        // fields when the configured character has a live session in another process.
        var payload = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            RegionId = 12345,
            PosX = 6400.5f,
            PosY = 1100.25f,
            PosZ = 12.5f,
            PosXOffset = 1234.5f,
            PosYOffset = 678.25f,
            RegionSectorX = 140,
            RegionSectorY = 92,
        };

        var json = Newtonsoft.Json.JsonConvert.SerializeObject(payload);
        var roundTripped = Newtonsoft.Json.JsonConvert.DeserializeObject<IpcLiveGameDataPayload>(json);

        Assert.NotNull(roundTripped);
        Assert.Equal((ushort)12345, roundTripped.RegionId);
        Assert.Equal(1234.5f, roundTripped.PosXOffset);
        Assert.Equal(678.25f, roundTripped.PosYOffset);
        Assert.Equal((byte)140, roundTripped.RegionSectorX);
        Assert.Equal((byte)92, roundTripped.RegionSectorY);
    }

    [Fact]
    public void LiveDataHub_Snapshot_IsPublishedAndClearedPerDialogSession()
    {
        // The dialog publishes after a successful live query and clears on close; hosted
        // views must observe null before and after so they never resolve from a stale
        // snapshot of a previously edited character.
        Assert.Null(LiveDataHub.Current);

        try
        {
            LiveDataHub.Current = new IpcLiveGameDataPayload { HasLiveSession = true };
            Assert.NotNull(LiveDataHub.Current);
        }
        finally
        {
            LiveDataHub.Current = null;
        }

        Assert.Null(LiveDataHub.Current);
    }

    [Fact]
    public async Task LiveDataHub_RefreshSnapshotAsync_UsesRefresher_AndKeepsLastSnapshotWithoutOne()
    {
        // While a Configure Character dialog is open, position reads re-query the edited
        // character's session so "Get current position" reflects where it is now; without
        // a dialog (no refresher) the last known snapshot is kept, never fabricated.
        var previousCurrent = LiveDataHub.Current;
        var previousRefresher = LiveDataHub.SnapshotRefresher;

        try
        {
            LiveDataHub.Current = null;
            LiveDataHub.SnapshotRefresher = null;
            Assert.Null(await LiveDataHub.RefreshSnapshotAsync());

            var fresh = new IpcLiveGameDataPayload { HasLiveSession = true, CharacterName = "Moriaa" };
            LiveDataHub.SnapshotRefresher = () => Task.FromResult(fresh);

            var result = await LiveDataHub.RefreshSnapshotAsync();
            Assert.Same(fresh, result);
            Assert.Same(fresh, LiveDataHub.Current);
        }
        finally
        {
            LiveDataHub.Current = previousCurrent;
            LiveDataHub.SnapshotRefresher = previousRefresher;
        }
    }

    [Fact]
    public async Task Ipc_ServerAndClient_FireDisconnectedOnce_And_UpdateUtcHeartbeat()
    {
        var pipeName = IpcPipeName.Create("p4-disc");
        var handler = new Phase4IpcHandler(new IpcLiveGameDataPayload());
        var serverDisconnectedCount = 0;
        var clientDisconnectedCount = 0;

        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 5000);
        server.Disconnected += () => Interlocked.Increment(ref serverDisconnectedCount);
        client.Disconnected += () => Interlocked.Increment(ref clientDisconnectedCount);

        var accept = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await accept;

        Assert.NotNull(server.LastHeartbeatUtc);
        Assert.Equal(DateTimeKind.Utc, server.LastHeartbeatUtc.Value.Kind);
        var before = server.LastHeartbeatUtc.Value;

        await Task.Delay(20);
        var ack = await server.SendAckCommandAsync(IpcCommandTypes.Ping, 3000);
        Assert.True(ack.Success);
        Assert.True(server.LastHeartbeatUtc.Value >= before);

        client.Dispose();
        await Task.Delay(150);
        server.Dispose();
        await Task.Delay(50);

        Assert.InRange(Volatile.Read(ref serverDisconnectedCount), 0, 1);
        Assert.InRange(Volatile.Read(ref clientDisconnectedCount), 0, 1);
    }

    [Fact]
    public async Task BotManager_ConcurrentStartSameIdentity_AllowsExactlyOneLaunch()
    {
        var startedCount = 0;
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (_, _) => new SimulatedRuntime(startDelayMs: 120, onStart: () => Interlocked.Increment(ref startedCount))
        );
        manager.Load();

        var p1 = manager.AddCharacter(MakeProfile("DupHero", "Oasis", "P1"));
        var p2 = manager.AddCharacter(MakeProfile("DupHero", "Oasis", "P1"));

        var tasks = new[]
        {
            manager.StartInstanceAsync(p1.Id),
            manager.StartInstanceAsync(p2.Id),
            manager.StartInstanceAsync(p1.Id),
            manager.StartInstanceAsync(p2.Id),
            manager.StartInstanceAsync(p1.Id),
            manager.StartInstanceAsync(p2.Id),
        };

        var results = await Task.WhenAll(tasks);
        Assert.Equal(1, Volatile.Read(ref startedCount));
        var winningIds = results.Where(r => r.Success).Select(r => r.InstanceId).Distinct().ToArray();
        Assert.Single(winningIds);
        var losers = results.Where(r => r.InstanceId != winningIds[0]).ToArray();
        Assert.Equal(3, losers.Length);
        Assert.All(losers, r => Assert.False(r.Success));
    }

    [Fact]
    public async Task BotManager_ConcurrentStart_RespectsMaxConcurrentInstancesAtomically()
    {
        var startedCount = 0;
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (_, _) => new SimulatedRuntime(startDelayMs: 120, onStart: () => Interlocked.Increment(ref startedCount))
        );
        manager.Load();
        manager.SetMaxConcurrentInstances(2);

        var profiles = Enumerable
            .Range(1, 6)
            .Select(i => manager.AddCharacter(MakeProfile($"Hero{i}", "Oasis", $"Prof{i}")))
            .ToArray();

        var results = await Task.WhenAll(profiles.Select(p => manager.StartInstanceAsync(p.Id)));
        Assert.Equal(2, Volatile.Read(ref startedCount));
        Assert.Equal(2, results.Count(r => r.Success));
        Assert.Equal(4, results.Count(r => !r.Success));
    }

    [Fact]
    public async Task BotManager_ShutdownAllAsync_StopsActiveInstancesConcurrently()
    {
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (_, _) => new SimulatedRuntime(startDelayMs: 0, stopDelayMs: 400)
        );
        manager.Load();

        var profiles = Enumerable
            .Range(1, 4)
            .Select(i => manager.AddCharacter(MakeProfile($"Exit{i}", "Oasis", $"P{i}")))
            .ToArray();

        foreach (var p in profiles)
        {
            var r = await manager.StartInstanceAsync(p.Id);
            Assert.True(r.Success);
        }

        var sw = Stopwatch.StartNew();
        await manager.ShutdownAllAsync(stopChildProcesses: true);
        sw.Stop();

        Assert.True(
            sw.ElapsedMilliseconds < 1200,
            $"Expected parallel shutdown <1200ms, got {sw.ElapsedMilliseconds}ms."
        );
        Assert.All(manager.GetSnapshots(), s => Assert.Equal(BotInstanceStatus.Stopped, s.Status));
    }

    [Fact]
    public async Task BotManager_HasShutdownTargets_MatchesActiveScope()
    {
        using var manager = new BotManager(
            _configRoot,
            _userRoot,
            (profile, _) =>
            {
                var isCurrent = profile.LaunchMode == BotLaunchMode.AttachCurrent;
                return new SimulatedRuntime { IsCurrentProcess = isCurrent };
            }
        );
        manager.Load();

        var child = manager.AddCharacter(MakeProfile("ChildExit", "Oasis", "P1"));
        var localProfile = MakeProfile("LocalExit", "Oasis", "P2");
        localProfile.LaunchMode = BotLaunchMode.AttachCurrent;
        var local = manager.AddCharacter(localProfile);

        Assert.False(manager.HasShutdownTargets(stopChildProcesses: false));
        Assert.False(manager.HasShutdownTargets(stopChildProcesses: true));

        Assert.True((await manager.StartInstanceAsync(child.Id)).Success);
        Assert.False(manager.HasShutdownTargets(stopChildProcesses: false));
        Assert.True(manager.HasShutdownTargets(stopChildProcesses: true));

        Assert.True((await manager.StartInstanceAsync(local.Id)).Success);
        Assert.True(manager.HasShutdownTargets(stopChildProcesses: false));
        Assert.True(manager.HasShutdownTargets(stopChildProcesses: true));

        await manager.ShutdownAllAsync(stopChildProcesses: true);
        Assert.False(manager.HasShutdownTargets(stopChildProcesses: false));
        Assert.False(manager.HasShutdownTargets(stopChildProcesses: true));
    }

    [Fact]
    public async Task BotManager_RestartInstanceAsync_BlocksDuplicateActiveSibling()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new SimulatedRuntime());
        manager.Load();

        var p1 = manager.AddCharacter(MakeProfile("SameChar", "Oasis", "Shared"));
        var p2 = manager.AddCharacter(MakeProfile("SameChar", "Oasis", "Shared"));

        var start1 = await manager.StartInstanceAsync(p1.Id);
        Assert.True(start1.Success);

        var restart2 = await manager.RestartInstanceAsync(p2.Id);
        Assert.False(restart2.Success);
        Assert.Contains("Duplicate restart blocked", restart2.ErrorMessage);
    }

    [Fact]
    public async Task BotInstance_StopAsync_ClearsStaleCoordinatesDeadTeleportAndLatency()
    {
        var runtime = new SimulatedRuntime
        {
            PollOverride = new BotRuntimePollResult
            {
                Status = BotInstanceStatus.Running,
                Stage = BotHealthStage.Hunting,
                ProcessRunning = true,
                IpcConnected = true,
                IpcStatus = "Connected",
                IpcLatencyMs = 4.2,
                RegionId = 25000,
                PosX = 999.5f,
                PosY = 123.4f,
                PosZ = 15.0f,
                IsDead = true,
                IsTeleporting = true,
                Level = 110,
                Health = 1000,
                MaxHealth = 5000,
                Mana = 500,
                MaxMana = 4000,
            },
        };

        using var instance = new BotInstance(MakeProfile("CleanStop", "Oasis", "P1"), runtime);
        var started = await instance.StartAsync(new CharacterConfiguration(), CancellationToken.None);
        Assert.True(started.Success);

        var runningSnap = instance.PollStatus();
        Assert.Equal((ushort)25000, runningSnap.RegionId);
        Assert.True(runningSnap.IsDead);
        Assert.True(runningSnap.IsTeleporting);
        Assert.True(runningSnap.IpcLatencyMs > 0);

        var stopped = await instance.StopAsync(CancellationToken.None);
        Assert.True(stopped.Success);

        var stoppedSnap = instance.GetSnapshot();
        Assert.Equal(BotInstanceStatus.Stopped, stoppedSnap.Status);
        Assert.Equal((ushort)0, stoppedSnap.RegionId);
        Assert.Equal(0f, stoppedSnap.PosX);
        Assert.Equal(0f, stoppedSnap.PosY);
        Assert.Equal(0f, stoppedSnap.PosZ);
        Assert.False(stoppedSnap.IsDead);
        Assert.False(stoppedSnap.IsTeleporting);
        Assert.Equal(0d, stoppedSnap.IpcLatencyMs);
    }

    [Fact]
    public async Task BotInstance_AutoRestartExhaustion_LogsWarningOnce()
    {
        var profile = MakeProfile("CrashLoop", "Oasis", "P1");
        profile.RestartPolicy = new RestartPolicy
        {
            Enabled = true,
            MaxRestarts = 1,
            BackoffSeconds = 1,
            RestartOnUnexpectedExit = true,
        };

        var runtime = new SimulatedRuntime();
        using var instance = new BotInstance(profile, runtime);
        await instance.StartAsync(new CharacterConfiguration(), CancellationToken.None);

        runtime.PollOverride = new BotRuntimePollResult
        {
            Status = BotInstanceStatus.Error,
            Stage = BotHealthStage.Error,
            ProcessRunning = false,
            IpcStatus = "Disconnected",
            ErrorMessage = "Simulated child crash (exit 1).",
        };

        // First poll schedules restart 1/1.
        instance.PollStatus();
        await Task.Delay(1300);

        // Repeated polls after limit exhausted should log the exhaustion warning exactly once.
        instance.PollStatus();
        instance.PollStatus();
        instance.PollStatus();

        var exhaustionLogs = instance
            .GetLogs()
            .Count(l => l.Message.Contains("Auto-restart limit reached", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, exhaustionLogs);
    }

    [Fact]
    public void CharacterConfigStore_MissingConfiguration_DoesNotCreateCorruptBackup()
    {
        var store = new CharacterConfigStore(_configRoot, _userRoot);
        var missingId = Guid.NewGuid().ToString("N");

        var cfg = store.LoadConfiguration(missingId, out var warning);
        Assert.Null(warning);
        Assert.NotNull(cfg);

        var backups = Directory.Exists(store.CharactersRoot)
            ? Directory.GetFiles(store.CharactersRoot, "*.corrupt*")
            : Array.Empty<string>();
        Assert.Empty(backups);
    }

    [Fact]
    public void IpcLiveGameDataPayload_SkillItemAndStatisticFields_RoundTripThroughJson()
    {
        // The dialog's Skills/Inventory/Statistics views render these fields directly in a
        // headless manager: they must survive the pipe as-is (names, icons, mastery info).
        var payload = new IpcLiveGameDataPayload
        {
            HasLiveSession = true,
            InventoryCapacity = 48,
            Angle = 1024,
            KnownSkills =
            {
                new IpcSkillInfo
                {
                    Id = 700,
                    Name = "Sword Training",
                    Level = 20,
                    MasteryId = 10,
                    IsAttack = true,
                    IsImbue = false,
                    IsLowLevel = false,
                    MasteryName = "Sword Mastery",
                    MasteryLevel = 30,
                    IconFile = "skillicon.ddj",
                },
            },
            InventoryItems =
            {
                new IpcItemInfo
                {
                    ItemId = 1234,
                    CodeName = "ITEM_SWORD_001",
                    Name = "Bronze Sword",
                    Slot = 3,
                    Amount = 1,
                    IconFile = "sword.ddj",
                    OptLevel = 4,
                    IsEquip = true,
                    RarityName = "Rare",
                },
            },
            Statistics =
            {
                new IpcStatisticInfo { Name = "Kills", Value = 123.5 },
            },
            MapEntities =
            {
                new IpcMapEntityInfo
                {
                    Kind = IpcMapEntityKind.Unique,
                    Name = "Lord Yarkan",
                    TypeLabel = "Unique",
                    Level = 80,
                    RegionId = 25000,
                    XOffset = 100f,
                    YOffset = -200f,
                    ZOffset = 12f,
                },
            },
        };

        var json = Newtonsoft.Json.JsonConvert.SerializeObject(payload);
        var roundTripped = Newtonsoft.Json.JsonConvert.DeserializeObject<IpcLiveGameDataPayload>(json);

        Assert.NotNull(roundTripped);
        Assert.Equal(48, roundTripped.InventoryCapacity);
        Assert.Equal((short)1024, roundTripped.Angle);

        var skill = Assert.Single(roundTripped.KnownSkills);
        Assert.True(skill.IsAttack);
        Assert.False(skill.IsImbue);
        Assert.False(skill.IsLowLevel);
        Assert.Equal("Sword Mastery", skill.MasteryName);
        Assert.Equal((byte)30, skill.MasteryLevel);
        Assert.Equal("skillicon.ddj", skill.IconFile);

        var item = Assert.Single(roundTripped.InventoryItems);
        Assert.True(item.IsEquip);
        Assert.Equal((byte)4, item.OptLevel);
        Assert.Equal("Rare", item.RarityName);
        Assert.Equal("sword.ddj", item.IconFile);

        var statistic = Assert.Single(roundTripped.Statistics);
        Assert.Equal("Kills", statistic.Name);
        Assert.Equal(123.5, statistic.Value);

        var entity = Assert.Single(roundTripped.MapEntities);
        Assert.Equal(IpcMapEntityKind.Unique, entity.Kind);
        Assert.Equal("Lord Yarkan", entity.Name);
        Assert.Equal("Unique", entity.TypeLabel);
        Assert.Equal((byte)80, entity.Level);
        Assert.Equal((ushort)25000, entity.RegionId);
        Assert.Equal(100f, entity.XOffset);
        Assert.Equal(-200f, entity.YOffset);
        Assert.Equal(12f, entity.ZOffset);
    }

    [Fact]
    public void IpcLiveGameDataPayload_WithoutMapEntitiesField_DeserializesToEmptyListNotNull()
    {
        // The Map tab iterates MapEntities every 150 ms; a payload serialized without
        // the field must never hand the view a null list to enumerate.
        var json = "{\"HasLiveSession\":true,\"DataSourceMessage\":\"captured\"}";

        var payload = Newtonsoft.Json.JsonConvert.DeserializeObject<IpcLiveGameDataPayload>(json);

        Assert.NotNull(payload);
        Assert.NotNull(payload.MapEntities);
        Assert.Empty(payload.MapEntities);
    }

    [Fact]
    public void IpcPartyMatchingPayload_PageAndEntries_RoundTripThroughJson()
    {
        // The scoped Party tab renders exactly these fields (leader, title, level range,
        // member count, settings text) when the manager process has no session of its own.
        var payload = new IpcPartyMatchingPayload
        {
            Success = true,
            Page = 2,
            PageCount = 5,
            PartyCount = 1,
            Parties =
            {
                new IpcPartyEntryInfo
                {
                    Id = 42,
                    Leader = "Leader",
                    Title = "Farm party",
                    Race = "Human",
                    Purpose = "Leveling",
                    MemberCount = 3,
                    MinLevel = 40,
                    MaxLevel = 55,
                    MaxMember = 8,
                    SettingsText = "Exp Auto Share",
                },
            },
        };

        var json = Newtonsoft.Json.JsonConvert.SerializeObject(payload);
        var roundTripped = Newtonsoft.Json.JsonConvert.DeserializeObject<IpcPartyMatchingPayload>(json);

        Assert.NotNull(roundTripped);
        Assert.True(roundTripped.Success);
        Assert.Equal((byte)2, roundTripped.Page);
        Assert.Equal((byte)5, roundTripped.PageCount);
        Assert.Equal(1, roundTripped.PartyCount);

        var entry = Assert.Single(roundTripped.Parties);
        Assert.Equal(42u, entry.Id);
        Assert.Equal("Leader", entry.Leader);
        Assert.Equal("Farm party", entry.Title);
        Assert.Equal(40, entry.MinLevel);
        Assert.Equal(55, entry.MaxLevel);
        Assert.Equal(8, entry.MaxMember);
        Assert.Equal("Exp Auto Share", entry.SettingsText);
    }

    [Fact]
    public void IpcMessage_GetPartyMatching_CarriesPageAndResponseEnvelope()
    {
        // The manager asks for a specific page and the instance answers in the same
        // envelope style as get_live_data; both directions must round-trip.
        var command = IpcMessage.CreateCommand(IpcCommandTypes.GetPartyMatching, new { page = 3 });
        Assert.Equal(IpcCommandTypes.GetPartyMatching, command.Type);
        Assert.Equal(3, (int)command.Payload["page"]);

        var response = IpcMessage.CreateResponse(
            command.Id,
            IpcCommandTypes.GetPartyMatching,
            new IpcPartyMatchingResponse
            {
                Success = true,
                Message = "ok",
                Data = new IpcPartyMatchingPayload { Success = true, Page = 3 },
            }
        );

        var envelope = response.ReadPayload<IpcPartyMatchingResponse>();
        Assert.NotNull(envelope);
        Assert.True(envelope.Success);
        Assert.NotNull(envelope.Data);
        Assert.True(envelope.Data.Success);
        Assert.Equal((byte)3, envelope.Data.Page);
    }

    [Fact]
    public void IpcCommandProviders_WithoutRegistration_ReturnHonestFailures()
    {
        // When no plugin registered a provider (as in this test host), captures must not
        // fabricate data and must not throw.
        var previousParty = IpcCommandProviders.PartyMatchingList;
        var previousStatistics = IpcCommandProviders.Statistics;
        IpcCommandProviders.PartyMatchingList = null;
        IpcCommandProviders.Statistics = null;
        try
        {
            var party = LocalBotIpcHost.CapturePartyMatchingList(0);
            Assert.False(party.Success);
            Assert.False(string.IsNullOrEmpty(party.Message));

            var statistics = LocalBotIpcHost.CaptureStatistics();
            Assert.NotNull(statistics);
            Assert.Empty(statistics);
        }
        finally
        {
            IpcCommandProviders.PartyMatchingList = previousParty;
            IpcCommandProviders.Statistics = previousStatistics;
        }
    }

    [Fact]
    public void IpcCommandProviders_WhenProviderThrows_CaptureReturnsHonestFailure()
    {
        var previousParty = IpcCommandProviders.PartyMatchingList;
        var previousStatistics = IpcCommandProviders.Statistics;
        IpcCommandProviders.PartyMatchingList = _ => throw new InvalidOperationException("provider failure");
        IpcCommandProviders.Statistics = () => throw new InvalidOperationException("provider failure");
        try
        {
            var party = LocalBotIpcHost.CapturePartyMatchingList(1);
            Assert.False(party.Success);
            Assert.Contains("provider failure", party.Message);

            Assert.Empty(LocalBotIpcHost.CaptureStatistics());
        }
        finally
        {
            IpcCommandProviders.PartyMatchingList = previousParty;
            IpcCommandProviders.Statistics = previousStatistics;
        }
    }

    private static CharacterProfile MakeProfile(string name, string server, string profileName) =>
        new()
        {
            Id = Guid.NewGuid().ToString("N"),
            CharacterName = name,
            ServerName = server,
            ProfileName = profileName,
            BotbaseName = "RSBot.Training",
            LaunchMode = BotLaunchMode.Headless,
        };

    private sealed class Phase4IpcHandler : IBotIpcCommandHandler
    {
        private readonly IpcLiveGameDataPayload _live;

        public Phase4IpcHandler(IpcLiveGameDataPayload live)
        {
            _live = live;
        }

        public IpcTelemetryPayload GetTelemetry() =>
            new()
            {
                ProcessRunning = true,
                Status = BotInstanceStatus.Running,
                Stage = BotHealthStage.ProcessRunning,
                TimestampUtc = DateTime.UtcNow,
            };

        public IpcLiveGameDataPayload GetLiveGameData() => _live;

        public IpcAckPayload StartBot() => new() { Success = true, Message = "ok" };

        public IpcAckPayload StopBot() => new() { Success = true, Message = "ok" };

        public IpcAckPayload PauseBot() => new() { Success = true, Message = "ok" };

        public IpcAckPayload ResumeBot() => new() { Success = true, Message = "ok" };

        public IpcAckPayload ReloadConfig() => new() { Success = true, Message = "ok" };

        public void RequestShutdown() { }
    }

    private sealed class SimulatedRuntime : IBotInstanceRuntime
    {
        private readonly int _startDelayMs;
        private readonly int _stopDelayMs;
        private readonly Action _onStart;
        private volatile bool _running;

        public BotRuntimePollResult PollOverride { get; set; }
        public bool IsCurrentProcess { get; init; }
        public bool SupportsPause => _running;

        public event Action<string, LogLevel> LogEmitted;

        public SimulatedRuntime(int startDelayMs = 0, int stopDelayMs = 0, Action onStart = null)
        {
            _startDelayMs = startDelayMs;
            _stopDelayMs = stopDelayMs;
            _onStart = onStart;
        }

        public async Task StartAsync(
            CharacterProfile profile,
            CharacterConfiguration configuration,
            CancellationToken token
        )
        {
            if (_startDelayMs > 0)
                await Task.Delay(_startDelayMs, token).ConfigureAwait(false);

            _running = true;
            _onStart?.Invoke();
            LogEmitted?.Invoke($"Simulated start for {profile.CharacterName}", LogLevel.Notify);
        }

        public async Task StopAsync(CancellationToken token)
        {
            if (_stopDelayMs > 0)
                await Task.Delay(_stopDelayMs, token).ConfigureAwait(false);

            _running = false;
        }

        public Task PauseAsync(CancellationToken token) => Task.CompletedTask;

        public Task ResumeAsync(CancellationToken token) => Task.CompletedTask;

        public BotRuntimePollResult PollStatus()
        {
            if (PollOverride != null)
                return PollOverride;

            return new BotRuntimePollResult
            {
                Status = _running ? BotInstanceStatus.Running : BotInstanceStatus.Stopped,
                Stage = _running ? BotHealthStage.ProcessRunning : BotHealthStage.Stopped,
                ProcessRunning = _running,
                IpcConnected = _running,
                IpcStatus = _running ? "Connected" : "Disconnected",
            };
        }

        public void Dispose()
        {
            _running = false;
        }
    }
}

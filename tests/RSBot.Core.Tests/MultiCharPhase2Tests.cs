using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RSBot.Core;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using Xunit;

namespace RSBot.Core.Tests;

[Collection("GlobalConfigIsolation")]
public sealed class MultiCharPhase2Tests : IDisposable
{
    private readonly string _tempRoot;
    private readonly string _configRoot;
    private readonly string _userRoot;

    public MultiCharPhase2Tests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), "OasisBot_Phase2Tests_" + Guid.NewGuid().ToString("N"));
        _configRoot = Path.Combine(_tempRoot, "Configurations");
        _userRoot = Path.Combine(_tempRoot, "User");
        Directory.CreateDirectory(_configRoot);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        GeneralConfig.ClearInstanceIsolation();
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch { }
    }

    [Fact]
    public async Task Ipc_BidirectionalCommands_TelemetryAndLogs_RoundTrip()
    {
        var pipeName = IpcPipeName.Create("unit-rt");
        var handler = new FakeCommandHandler();
        IpcTelemetryPayload receivedTelemetry = null;
        var telemetrySignal = new TaskCompletionSource<IpcTelemetryPayload>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var logSignal = new TaskCompletionSource<(LogLevel Level, string Message)>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var shutdownSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, handler, telemetryIntervalMs: 120);

        server.TelemetryReceived += t =>
        {
            receivedTelemetry = t;
            telemetrySignal.TrySetResult(t);
        };
        server.LogReceived += (level, msg) => logSignal.TrySetResult((level, msg));
        client.ShutdownRequested += () => shutdownSignal.TrySetResult(true);

        var acceptTask = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await acceptTask;

        var initial = await telemetrySignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(receivedTelemetry);
        Assert.Equal("TestChar", initial.CharacterName);
        Assert.Equal(80, initial.Level);
        Assert.Equal(BotHealthStage.LoggedIn, initial.Stage);

        var startAck = await server.SendAckCommandAsync(IpcCommandTypes.StartBot);
        Assert.True(startAck.Success);
        Assert.True(handler.Running);
        Assert.Equal(BotHealthStage.Hunting, startAck.Telemetry.Stage);

        var pauseAck = await server.SendAckCommandAsync(IpcCommandTypes.PauseBot);
        Assert.True(pauseAck.Success);
        Assert.True(handler.Paused);
        Assert.Equal(BotHealthStage.Paused, pauseAck.Telemetry.Stage);

        var resumeAck = await server.SendAckCommandAsync(IpcCommandTypes.ResumeBot);
        Assert.True(resumeAck.Success);
        Assert.False(handler.Paused);
        Assert.Equal(BotHealthStage.Hunting, resumeAck.Telemetry.Stage);

        var reloadAck = await server.SendAckCommandAsync(IpcCommandTypes.ReloadConfig);
        Assert.True(reloadAck.Success);
        Assert.Equal(1, handler.ReloadCount);

        await client.SendLogAsync(LogLevel.Notify, "Killed Tiger Girl");
        var log = await logSignal.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(LogLevel.Notify, log.Level);
        Assert.Equal("Killed Tiger Girl", log.Message);

        var stopAck = await server.SendAckCommandAsync(IpcCommandTypes.StopBot);
        Assert.True(stopAck.Success);
        Assert.False(handler.Running);

        var shutdownAck = await server.SendAckCommandAsync(IpcCommandTypes.Shutdown);
        Assert.True(shutdownAck.Success);
        Assert.True(await shutdownSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Ipc_MultipleSimultaneousChannels_StayIsolated()
    {
        var count = 3;
        var servers = new List<BotIpcServer>();
        var clients = new List<BotIpcClient>();
        var handlers = new List<FakeCommandHandler>();

        try
        {
            for (var i = 0; i < count; i++)
            {
                var pipe = IpcPipeName.Create($"multi-{i}");
                var handler = new FakeCommandHandler { CharacterName = $"Char{i}", Level = 50 + i };
                var server = new BotIpcServer(pipe);
                var client = new BotIpcClient(pipe, handler, telemetryIntervalMs: 500);
                servers.Add(server);
                clients.Add(client);
                handlers.Add(handler);

                var accept = server.WaitForConnectionAsync(5000);
                await client.ConnectAsync(5000);
                await accept;
            }

            await servers[1].SendAckCommandAsync(IpcCommandTypes.StartBot);
            await servers[1].SendAckCommandAsync(IpcCommandTypes.PauseBot);

            Assert.False(handlers[0].Running);
            Assert.True(handlers[1].Running);
            Assert.True(handlers[1].Paused);
            Assert.False(handlers[2].Running);

            var status0 = await servers[0].SendAckCommandAsync(IpcCommandTypes.GetStatus);
            var status1 = await servers[1].SendAckCommandAsync(IpcCommandTypes.GetStatus);
            var status2 = await servers[2].SendAckCommandAsync(IpcCommandTypes.GetStatus);
            Assert.Equal("Char0", status0.Telemetry.CharacterName);
            Assert.Equal("Char1", status1.Telemetry.CharacterName);
            Assert.Equal("Char2", status2.Telemetry.CharacterName);
        }
        finally
        {
            foreach (var c in clients)
                c.Dispose();
            foreach (var s in servers)
                s.Dispose();
        }
    }

    [Fact]
    public async Task Ipc_CommandTimeout_IncrementsCounter_AndDisconnectCleansUp()
    {
        var pipeName = IpcPipeName.Create("timeout");
        var slowHandler = new FakeCommandHandler { PauseDelayMs = 800 };
        var disconnectedSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var server = new BotIpcServer(pipeName);
        using var client = new BotIpcClient(pipeName, slowHandler, telemetryIntervalMs: 500);
        server.Disconnected += () => disconnectedSignal.TrySetResult(true);

        var accept = server.WaitForConnectionAsync(5000);
        await client.ConnectAsync(5000);
        await accept;

        await Assert.ThrowsAsync<TimeoutException>(() => server.SendAckCommandAsync(IpcCommandTypes.PauseBot, 120));
        Assert.Equal(1, server.ConsecutiveTimeouts);

        // Wait for client's delayed pause handler to finish, then confirm recovery on Ping.
        await Task.Delay(950);
        var ping = await server.SendAckCommandAsync(IpcCommandTypes.Ping, 2000);
        Assert.True(ping.Success);
        Assert.Equal(0, server.ConsecutiveTimeouts);

        client.Dispose();
        Assert.True(await disconnectedSignal.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(server.IsConnected);
    }

    [Fact]
    public void Ipc_ValidatorAndPipeNames_RejectInvalidInputs()
    {
        Assert.False(IpcMessage.TryDeserializeLine("", out _, out _));
        Assert.False(IpcMessage.TryDeserializeLine("{not json", out _, out _));

        var badVersion = new IpcMessage
        {
            Version = 99,
            Kind = IpcMessageKind.Command,
            Type = IpcCommandTypes.Ping,
        };
        Assert.False(IpcMessageValidator.TryValidate(badVersion, out _));

        var missingReplyTo = new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Kind = IpcMessageKind.Response,
            Type = IpcCommandTypes.Ack,
        };
        Assert.False(IpcMessageValidator.TryValidate(missingReplyTo, out _));

        var oversized = new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Kind = IpcMessageKind.Log,
            Type = IpcCommandTypes.LogEntry,
            Payload = new JObject { ["Message"] = new string('x', IpcProtocolConstants.MaxMessageBytes + 128) },
        };
        Assert.Throws<InvalidOperationException>(() => oversized.SerializeLine());

        Assert.True(IpcPipeName.IsValid(IpcPipeName.Create("alpha_01")));
        Assert.False(IpcPipeName.IsValid("../evil"));
        Assert.False(IpcPipeName.IsValid("pipe/slash"));
        Assert.False(IpcPipeName.IsValid("pipe\\slash"));
        Assert.False(IpcPipeName.IsValid(""));
    }

    [Fact]
    public void HealthStage_DistinguishesProcessFromFunctioningBot()
    {
        Assert.Equal(
            BotHealthStage.Stopped,
            IpcTelemetryPayload.ComputeStage(false, false, false, false, false, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.ProcessRunning,
            IpcTelemetryPayload.ComputeStage(true, false, false, false, false, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.BotInitialized,
            IpcTelemetryPayload.ComputeStage(true, true, false, false, false, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.ClientConnected,
            IpcTelemetryPayload.ComputeStage(true, true, true, false, false, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.LoggedIn,
            IpcTelemetryPayload.ComputeStage(true, true, true, true, false, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.Hunting,
            IpcTelemetryPayload.ComputeStage(true, true, true, true, true, false, false, null)
        );
        Assert.Equal(
            BotHealthStage.Paused,
            IpcTelemetryPayload.ComputeStage(true, true, true, true, true, true, false, null)
        );
        Assert.Equal(
            BotHealthStage.Disconnected,
            IpcTelemetryPayload.ComputeStage(true, true, false, true, false, false, true, null)
        );
        Assert.Equal(
            BotHealthStage.Error,
            IpcTelemetryPayload.ComputeStage(true, true, false, false, false, false, false, "Crash")
        );
    }

    [Fact]
    public void GeneralConfig_InstanceIsolation_SeedsPreferencesAndPreventsCrossOverwrite()
    {
        var sharedPath = Path.Combine(_userRoot, "Settings.json");
        var seed = new Config<GeneralConfig.GeneralConfigProfile>(sharedPath);
        seed.Data.Language = "de_DE";
        seed.Data.AutoTheme = false;
        seed.Data.ShowExitDialog = false;
        seed.Save();

        GeneralConfig.UseInstanceIsolation("instA", _userRoot);
        Assert.Equal("de_DE", GeneralConfig.Profile.Language);
        Assert.False(GeneralConfig.Profile.AutoTheme);
        GeneralConfig.Update(p => p.Language = "tr_TR");

        GeneralConfig.UseInstanceIsolation("instB", _userRoot);
        Assert.Equal("de_DE", GeneralConfig.Profile.Language);
        GeneralConfig.Update(p => p.ShowExitDialog = true);

        var sharedCheck = new Config<GeneralConfig.GeneralConfigProfile>(sharedPath);
        sharedCheck.Load();
        Assert.Equal("de_DE", sharedCheck.Data.Language);
        Assert.False(sharedCheck.Data.ShowExitDialog);

        var checkA = new Config<GeneralConfig.GeneralConfigProfile>(
            Path.Combine(_userRoot, "Instances", "instA", "Settings.json")
        );
        checkA.Load();
        Assert.Equal("tr_TR", checkA.Data.Language);
        Assert.False(checkA.Data.ShowExitDialog);

        var checkB = new Config<GeneralConfig.GeneralConfigProfile>(
            Path.Combine(_userRoot, "Instances", "instB", "Settings.json")
        );
        checkB.Load();
        Assert.Equal("de_DE", checkB.Data.Language);
        Assert.True(checkB.Data.ShowExitDialog);
    }

    [Fact]
    public async Task Config_ConcurrentAtomicUpdates_DoNotLoseWrites()
    {
        var path = Path.Combine(_tempRoot, "concurrent.json");
        var tasks = new[]
        {
            Task.Run(() =>
            {
                var cfg = new Config<GeneralConfig.GeneralConfigProfile>(path);
                for (var i = 0; i < 20; i++)
                    cfg.Update(p => p.Language = "fr_FR");
            }),
            Task.Run(() =>
            {
                var cfg = new Config<GeneralConfig.GeneralConfigProfile>(path);
                for (var i = 0; i < 20; i++)
                    cfg.Update(p => p.AutoUpdate = false);
            }),
        };

        await Task.WhenAll(tasks);

        var verify = new Config<GeneralConfig.GeneralConfigProfile>(path);
        verify.Load();
        Assert.Equal("fr_FR", verify.Data.Language);
        Assert.False(verify.Data.AutoUpdate);
    }

    [Fact]
    public async Task BotManager_DuplicateActiveGuard_BlocksSecondLaunchOfSameCharacter()
    {
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => new ControlledFakeRuntime());
        manager.Load();

        var first = manager.AddCharacter(
            new CharacterProfile
            {
                CharacterName = "Warrior",
                ServerName = "Aege",
                ProfileName = "Default",
                LaunchMode = BotLaunchMode.Headless,
            }
        );
        var duplicate = manager.AddCharacter(
            new CharacterProfile
            {
                CharacterName = "Warrior",
                ServerName = "Aege",
                ProfileName = "Default",
                LaunchMode = BotLaunchMode.Clientless,
            }
        );

        var res1 = await manager.StartInstanceAsync(first.Id);
        Assert.True(res1.Success);

        var res2 = await manager.StartInstanceAsync(duplicate.Id);
        Assert.False(res2.Success);
        Assert.Contains("Duplicate", res2.ErrorMessage, StringComparison.OrdinalIgnoreCase);

        await manager.StopInstanceAsync(first.Id);
        var res3 = await manager.StartInstanceAsync(duplicate.Id);
        Assert.True(res3.Success);
    }

    [Fact]
    public async Task BotInstance_RestartPolicy_IsBoundedAndNeverInfinite()
    {
        var policy = new RestartPolicy
        {
            Enabled = true,
            MaxRestarts = 999,
            BackoffSeconds = 1,
            RestartOnUnexpectedExit = true,
        };
        Assert.Equal(RestartPolicy.AbsoluteMaxRestarts, policy.EffectiveMaxRestarts);

        var fake = new ControlledFakeRuntime();
        using var manager = new BotManager(_configRoot, _userRoot, (_, _) => fake);
        manager.Load();

        var profile = manager.AddCharacter(
            new CharacterProfile
            {
                CharacterName = "Phoenix",
                ServerName = "Troy",
                ProfileName = "Default",
                LaunchMode = BotLaunchMode.Headless,
                RestartPolicy = new RestartPolicy
                {
                    Enabled = true,
                    MaxRestarts = 2,
                    BackoffSeconds = 1,
                    RestartOnUnexpectedExit = true,
                },
            }
        );

        Assert.True((await manager.StartInstanceAsync(profile.Id)).Success);
        Assert.Equal(1, fake.StartCount);

        // Crash #1 -> auto-restart #1
        fake.SimulateCrash();
        manager.RefreshStatuses();
        await WaitUntilAsync(() => fake.StartCount == 2, 4000);

        // Crash #2 -> auto-restart #2
        fake.SimulateCrash();
        manager.RefreshStatuses();
        await WaitUntilAsync(() => fake.StartCount == 3, 4000);

        // Crash #3 -> exceeds MaxRestarts (2), MUST NOT restart again!
        fake.SimulateCrash();
        manager.RefreshStatuses();
        await Task.Delay(1400);
        Assert.Equal(3, fake.StartCount);
        Assert.Equal(BotInstanceStatus.Error, manager.GetSnapshot(profile.Id).Status);

        // Manual stop must also never trigger restart.
        Assert.True((await manager.StartInstanceAsync(profile.Id)).Success);
        Assert.True((await manager.StopInstanceAsync(profile.Id)).Success);
        await Task.Delay(1200);
        Assert.Equal(4, fake.StartCount);
    }

    [Fact]
    public async Task ProcessBotRuntime_BuildArguments_IncludesIsolationAndIpc_AndFailsCleanlyOnMissingExe()
    {
        var profile = new CharacterProfile
        {
            Id = "char42",
            CharacterName = "Archer",
            ServerName = "Oasis",
            ProfileName = "MainProfile",
            AccountName = "acc1",
            LaunchMode = BotLaunchMode.Headless,
        };

        var args = ProcessBotRuntime.BuildArguments(profile, "char42", "oasisbot-ipc-char42-abc");
        Assert.Contains("--instance-id", args);
        Assert.Contains("char42", args);
        Assert.Contains("--ipc-pipe", args);
        Assert.Contains("oasisbot-ipc-char42-abc", args);

        var store = new CharacterConfigStore(_configRoot, _userRoot);
        using var runtime = new ProcessBotRuntime(store, Path.Combine(_tempRoot, "missing_oasisbot.exe"));
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            runtime.StartAsync(profile, new CharacterConfiguration { CharacterId = profile.Id }, CancellationToken.None)
        );
        Assert.Equal(BotInstanceStatus.Stopped, runtime.PollStatus().Status);
    }

    private static async Task WaitUntilAsync(Func<bool> predicate, int timeoutMs)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (predicate())
                return;

            await Task.Delay(50);
        }

        Assert.True(predicate(), $"Condition was not met within {timeoutMs}ms.");
    }

    private sealed class FakeCommandHandler : IBotIpcCommandHandler
    {
        public string CharacterName { get; set; } = "TestChar";
        public int Level { get; set; } = 80;
        public bool Running { get; private set; }
        public bool Paused { get; private set; }
        public int ReloadCount { get; private set; }
        public int PauseDelayMs { get; set; }

        public IpcTelemetryPayload GetTelemetry()
        {
            var stage = IpcTelemetryPayload.ComputeStage(
                processRunning: true,
                botInitialized: true,
                clientConnected: true,
                characterLoggedIn: true,
                botRunning: Running,
                botPaused: Paused,
                botDisconnected: false,
                lastError: string.Empty
            );
            return new IpcTelemetryPayload
            {
                ProcessRunning = true,
                BotInitialized = true,
                ClientConnected = true,
                CharacterLoggedIn = true,
                BotRunning = Running,
                BotPaused = Paused,
                Stage = stage,
                Status = IpcTelemetryPayload.ComputeStatus(stage),
                CharacterName = CharacterName,
                ServerName = "Oasis",
                AreaName = "Jangan",
                ActivityState = Running ? (Paused ? "Paused" : "Hunting") : "Idle",
                Level = Level,
                Health = 5000,
                MaxHealth = 6000,
                Mana = 3000,
                MaxMana = 4000,
                ProcessId = Environment.ProcessId,
            };
        }

        public IpcAckPayload StartBot()
        {
            Running = true;
            Paused = false;
            return new IpcAckPayload
            {
                Success = true,
                Message = "Started",
                Telemetry = GetTelemetry(),
            };
        }

        public IpcAckPayload StopBot()
        {
            Running = false;
            Paused = false;
            return new IpcAckPayload
            {
                Success = true,
                Message = "Stopped",
                Telemetry = GetTelemetry(),
            };
        }

        public IpcAckPayload PauseBot()
        {
            if (PauseDelayMs > 0)
                Thread.Sleep(PauseDelayMs);

            Paused = true;
            return new IpcAckPayload
            {
                Success = true,
                Message = "Paused",
                Telemetry = GetTelemetry(),
            };
        }

        public IpcAckPayload ResumeBot()
        {
            Paused = false;
            return new IpcAckPayload
            {
                Success = true,
                Message = "Resumed",
                Telemetry = GetTelemetry(),
            };
        }

        public IpcAckPayload ReloadConfig()
        {
            ReloadCount++;
            return new IpcAckPayload
            {
                Success = true,
                Message = "Reloaded",
                Telemetry = GetTelemetry(),
            };
        }

        public void RequestShutdown()
        {
            Running = false;
        }
    }

    private sealed class ControlledFakeRuntime : IBotInstanceRuntime
    {
        private bool _crashed;
        private bool _running;

        public int StartCount { get; private set; }
        public bool IsCurrentProcess => false;
        public bool SupportsPause => true;

        public event Action<string, LogLevel> LogEmitted;

        public Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token)
        {
            StartCount++;
            _crashed = false;
            _running = true;
            LogEmitted?.Invoke($"Started #{StartCount}", LogLevel.Notify);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken token)
        {
            _running = false;
            return Task.CompletedTask;
        }

        public Task PauseAsync(CancellationToken token) => Task.CompletedTask;

        public Task ResumeAsync(CancellationToken token) => Task.CompletedTask;

        public void SimulateCrash()
        {
            _running = false;
            _crashed = true;
        }

        public BotRuntimePollResult PollStatus()
        {
            if (_crashed)
            {
                return new BotRuntimePollResult
                {
                    Status = BotInstanceStatus.Error,
                    Stage = BotHealthStage.Error,
                    ProcessRunning = false,
                    IpcConnected = false,
                    IpcStatus = "Disconnected",
                    ErrorMessage = "Simulated crash",
                };
            }

            if (_running)
            {
                return new BotRuntimePollResult
                {
                    Status = BotInstanceStatus.Running,
                    Stage = BotHealthStage.Hunting,
                    ProcessRunning = true,
                    BotInitialized = true,
                    ClientConnected = true,
                    CharacterLoggedIn = true,
                    BotRunning = true,
                    IpcConnected = true,
                    IpcStatus = "Connected",
                };
            }

            return new BotRuntimePollResult
            {
                Status = BotInstanceStatus.Stopped,
                Stage = BotHealthStage.Stopped,
                IpcStatus = "Disconnected",
            };
        }

        public void Dispose() { }
    }
}

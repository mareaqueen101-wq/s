using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Bridge;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using Xunit;

namespace RSBot.Bridge.Tests;

[CollectionDefinition("BridgePipe", DisableParallelization = true)]
public sealed class BridgePipeCollection { }

[Collection("BridgePipe")]
public sealed class BridgePipeIntegrationTests
{
    [Fact]
    public async Task AuthenticatedGetStatus_ReturnsFakeRuntimeSnapshot_AndInitialEvents()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        var first = await client.ReadMessageAsync();
        var second = await client.ReadMessageAsync();
        Assert.Contains(new[] { EventName(first), EventName(second) }, name => name == "status");
        Assert.Contains(new[] { EventName(first), EventName(second) }, name => name == "characterStats");
        first.Dispose();
        second.Dispose();

        using var response = await client.SendCommandAsync("getStatus");
        Assert.True(IsSuccess(response.RootElement));
        Assert.Equal(
            "TestCharacter",
            response.RootElement.GetProperty("data").GetProperty("characterName").GetString()
        );
        Assert.Equal("RSBot.Test", response.RootElement.GetProperty("data").GetProperty("botbaseName").GetString());
    }

    [Fact]
    public async Task ReadOnlyFeatureQueries_ReturnTypedInventoryPartyAndQuestSnapshots()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.InventorySnapshot = new
        {
            characterName = "TestCharacter",
            gold = 1234UL,
            items = new[]
            {
                new
                {
                    slot = 17,
                    itemId = 42U,
                    amount = 3,
                },
            },
        };
        harness.Runtime.PartySnapshot = new
        {
            inParty = true,
            memberCount = 1,
            members = new[] { new { name = "TestMember", level = 42 } },
        };
        harness.Runtime.QuestSnapshot = new
        {
            statusKnown = true,
            activeQuests = new[] { new { questId = 9001U, status = "InProgress" } },
        };

        using var inventory = await client.SendCommandAsync("getInventory");
        using var party = await client.SendCommandAsync("getPartyStatus");
        using var quests = await client.SendCommandAsync("getQuestStatus");

        Assert.True(IsSuccess(inventory.RootElement));
        Assert.Equal(1234UL, inventory.RootElement.GetProperty("data").GetProperty("gold").GetUInt64());
        Assert.Equal(
            42U,
            inventory.RootElement.GetProperty("data").GetProperty("items")[0].GetProperty("itemId").GetUInt32()
        );
        Assert.True(IsSuccess(party.RootElement));
        Assert.Equal(
            "TestMember",
            party.RootElement.GetProperty("data").GetProperty("members")[0].GetProperty("name").GetString()
        );
        Assert.True(IsSuccess(quests.RootElement));
        Assert.Equal(
            9001U,
            quests.RootElement.GetProperty("data").GetProperty("activeQuests")[0].GetProperty("questId").GetUInt32()
        );
    }

    [Fact]
    public async Task StartStopCommands_AreSuccessfulAndRepeatedRequestsAreIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var start = await client.SendCommandAsync("startBot");
        using var startAgain = await client.SendCommandAsync("startBot");
        using var stop = await client.SendCommandAsync("stopBot");
        using var stopAgain = await client.SendCommandAsync("stopBot");

        Assert.True(IsSuccess(start.RootElement));
        Assert.True(IsSuccess(startAgain.RootElement));
        Assert.True(IsSuccess(stop.RootElement));
        Assert.True(IsSuccess(stopAgain.RootElement));
        Assert.Equal(1, harness.Runtime.StartCalls);
        Assert.Equal(1, harness.Runtime.StopCalls);
        Assert.Equal(2, harness.Runtime.Ui.StatusPublications);
        Assert.Equal(1, harness.Runtime.Ui.StopNotifications);
    }

    [Fact]
    public async Task PauseResumeCommands_AreReversibleAndRepeatedRequestsAreIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        harness.Runtime.BotRunning = true;

        using var pause = await client.SendCommandAsync("pauseBot");
        using var pauseAgain = await client.SendCommandAsync("pauseBot");
        using var resume = await client.SendCommandAsync("resumeBot");
        using var resumeAgain = await client.SendCommandAsync("resumeBot");

        Assert.True(IsSuccess(pause.RootElement));
        Assert.True(IsSuccess(pauseAgain.RootElement));
        Assert.True(IsSuccess(resume.RootElement));
        Assert.True(IsSuccess(resumeAgain.RootElement));
        Assert.False(harness.Runtime.BotPaused);
        Assert.Equal(1, harness.Runtime.PauseCalls);
        Assert.Equal(1, harness.Runtime.ResumeCalls);
    }

    [Fact]
    public async Task LifecycleCommands_ReturnWrongStateAndFailureResults()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        harness.Runtime.AgentConnected = false;
        using var disconnected = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(disconnected.RootElement));
        Assert.Contains("not connected", Error(disconnected.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.AgentConnected = true;
        harness.Runtime.BotInitialized = false;
        using var noBot = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(noBot.RootElement));
        Assert.Contains("not initialized", Error(noBot.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.BotInitialized = true;
        harness.Runtime.CharacterLoaded = false;
        using var noCharacter = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(noCharacter.RootElement));
        Assert.Contains("character", Error(noCharacter.RootElement), StringComparison.OrdinalIgnoreCase);

        harness.Runtime.CharacterLoaded = true;
        harness.Runtime.StartFailure = new InvalidOperationException("fake start failure");
        using var startFailure = await client.SendCommandAsync("startBot");
        Assert.False(IsSuccess(startFailure.RootElement));
        Assert.Contains("fake start failure", Error(startFailure.RootElement));

        harness.Runtime.StartFailure = null;
        harness.Runtime.BotRunning = true;
        harness.Runtime.StopFailure = new InvalidOperationException("fake stop failure");
        using var stopFailure = await client.SendCommandAsync("stopBot");
        Assert.False(IsSuccess(stopFailure.RootElement));
        Assert.Contains("fake stop failure", Error(stopFailure.RootElement));
    }

    [Fact]
    public async Task WindowAndShutdownCommands_AreAuthenticatedIdempotentAndFailSafely()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        harness.Runtime.UiAvailable = false;
        using var noUi = await client.SendCommandAsync("showWindow");
        Assert.False(IsSuccess(noUi.RootElement));
        Assert.Contains("UI", Error(noUi.RootElement), StringComparison.OrdinalIgnoreCase);
        using var noUiShutdown = await client.SendCommandAsync("shutdown");
        Assert.False(IsSuccess(noUiShutdown.RootElement));
        Assert.Equal(0, harness.Runtime.ShutdownRequests);

        harness.Runtime.UiAvailable = true;
        harness.Runtime.UiFailure = new InvalidOperationException("fake UI failure");
        using var failedHide = await client.SendCommandAsync("hideWindow");
        Assert.False(IsSuccess(failedHide.RootElement));
        Assert.Contains("fake UI failure", Error(failedHide.RootElement));
        Assert.True(harness.Runtime.WindowVisible);

        harness.Runtime.UiFailure = null;
        using var hide = await client.SendCommandAsync("hideWindow");
        using var hideAgain = await client.SendCommandAsync("hideWindow");
        using var show = await client.SendCommandAsync("showWindow");
        using var showAgain = await client.SendCommandAsync("showWindow");
        using var hideOnceMore = await client.SendCommandAsync("hideWindow");
        using var shutdown = await client.SendCommandAsync("shutdown");
        using var shutdownAgain = await client.SendCommandAsync("shutdown");

        Assert.True(IsSuccess(show.RootElement));
        Assert.True(IsSuccess(showAgain.RootElement));
        Assert.True(IsSuccess(hide.RootElement));
        Assert.True(IsSuccess(hideAgain.RootElement));
        Assert.True(IsSuccess(hideOnceMore.RootElement));
        Assert.True(IsSuccess(shutdown.RootElement));
        Assert.True(IsSuccess(shutdownAgain.RootElement));
        Assert.False(harness.Runtime.WindowVisible);
        Assert.Equal(1, harness.Runtime.WindowShowTransitions);
        Assert.Equal(2, harness.Runtime.WindowHideTransitions);
        Assert.Equal(1, harness.Runtime.ShutdownRequests);
    }

    [Fact]
    public async Task SessionCommands_AreFixedValidatedAndIdempotent()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var status = await client.SendCommandAsync("getSessionStatus");
        Assert.True(IsSuccess(status.RootElement));
        Assert.Equal("TestCharacter", status.RootElement.GetProperty("data").GetProperty("characters")[0].GetString());

        harness.Runtime.SessionFailure = true;
        using var failure = await client.SendCommandAsync("startClientless");
        Assert.False(IsSuccess(failure.RootElement));
        Assert.Contains("fake session failure", Error(failure.RootElement));
        harness.Runtime.SessionFailure = false;

        using var wrongState = await client.SendCommandAsync("disconnect");
        Assert.False(IsSuccess(wrongState.RootElement));
        Assert.Contains("No connected", Error(wrongState.RootElement), StringComparison.OrdinalIgnoreCase);

        using var start = await client.SendCommandAsync("startClient");
        using var startAgain = await client.SendCommandAsync("startClient");
        Assert.True(IsSuccess(start.RootElement));
        Assert.False(IsSuccess(startAgain.RootElement));
        Assert.Equal(1, harness.Runtime.ClientStartEffects);

        using var invalidCharacter = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "invalid-character",
                ["command"] = "selectCharacter",
                ["characterName"] = "not-currently-listed",
            }
        );
        Assert.False(IsSuccess(invalidCharacter.RootElement));
        Assert.Contains(
            "current character list",
            Error(invalidCharacter.RootElement),
            StringComparison.OrdinalIgnoreCase
        );

        using var selected = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "select-character",
                ["command"] = "selectCharacter",
                ["characterName"] = "TestCharacter",
            }
        );
        Assert.True(IsSuccess(selected.RootElement));
        Assert.Equal(1, harness.Runtime.SelectedCharacterCalls);

        using var malformed = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "bad-visibility",
                ["command"] = "showClient",
                ["path"] = "arbitrary",
            }
        );
        Assert.False(IsSuccess(malformed.RootElement));
        Assert.Contains("Unsupported command field", Error(malformed.RootElement));
    }

    [Fact]
    public async Task ProductionRuntime_UsesTypedSessionRequestsWithFakeGeneralController()
    {
        using var fakeGeneral = new FakeLocalSessionController();
        await using var harness = new BridgeHarness(new AppBridgeRuntime(uiContext: null));
        using var client = await harness.ConnectAsync();

        using var status = await client.SendCommandAsync("getSessionStatus");
        Assert.True(IsSuccess(status.RootElement));
        Assert.False(status.RootElement.GetProperty("data").GetProperty("clientRunning").GetBoolean());

        fakeGeneral.PublishCharacters();
        using var characters = await client.ReadUntilEventAsync("characters");
        Assert.Equal("TestCharacter", characters.RootElement.GetProperty("data").GetProperty("names")[0].GetString());

        using var start = await client.SendCommandAsync("startClient");
        using var repeatedStart = await client.SendCommandAsync("startClient");
        Assert.True(IsSuccess(start.RootElement));
        Assert.False(IsSuccess(repeatedStart.RootElement));
        Assert.Equal(1, fakeGeneral.ClientStarts);

        using var shown = await client.SendCommandAsync("showClient");
        Assert.True(IsSuccess(shown.RootElement));
        Assert.True(fakeGeneral.ClientVisible);

        using var wrongState = await client.SendCommandAsync("disconnect");
        Assert.False(IsSuccess(wrongState.RootElement));
        Assert.Contains("No connected", Error(wrongState.RootElement));

        fakeGeneral.FailNextCommand = LocalSessionCommand.StartClientless;
        using var failure = await client.SendCommandAsync("startClientless");
        Assert.False(IsSuccess(failure.RootElement));
        Assert.Contains("fake General failure", Error(failure.RootElement));
    }

    [Fact]
    public async Task ProductionRuntime_ReturnsClearErrorWhenGeneralIsUnavailable()
    {
        await using var harness = new BridgeHarness(new AppBridgeRuntime(uiContext: null));
        using var client = await harness.ConnectAsync();

        using var response = await client.SendCommandAsync("getSessionStatus");
        Assert.False(IsSuccess(response.RootElement));
        Assert.Contains("General session controller is unavailable", Error(response.RootElement));
    }

    [Fact]
    public async Task EmailPromptResponse_IsCorrelatedOneShotAndNeverEchoed()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        using var initialStatus = await client.ReadUntilEventAsync("status");
        using var prompt = InteractivePromptBroker.CreateEmailCodePrompt();

        using var promptEvent = await client.ReadUntilEventAsync("prompt");
        Assert.Equal(
            prompt.Descriptor.RequestId,
            promptEvent.RootElement.GetProperty("data").GetProperty("requestId").GetString()
        );
        var promptData = promptEvent.RootElement.GetProperty("data");
        Assert.False(promptData.TryGetProperty("email", out _));
        Assert.False(promptData.TryGetProperty("response", out _));

        using var wrongId = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "wrong-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = "not-the-active-request",
                ["response"] = "991234",
            }
        );
        Assert.False(IsSuccess(wrongId.RootElement));

        const string invalidCode = "123456789012345678901234567890123";
        using var invalid = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "invalid-prompt-response",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = invalidCode,
            }
        );
        Assert.False(IsSuccess(invalid.RootElement));
        Assert.DoesNotContain(invalidCode, invalid.RootElement.GetRawText(), StringComparison.Ordinal);

        const string code = "secret-one-time-code";
        using var accepted = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "valid-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = code,
            }
        );
        Assert.True(IsSuccess(accepted.RootElement));
        Assert.DoesNotContain(code, accepted.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(code, await prompt.TakeResponseAsync());

        using var repeated = await client.SendRawAsync(
            new Dictionary<string, object>
            {
                ["version"] = BridgeProtocol.Version,
                ["type"] = "command",
                ["requestId"] = "repeated-prompt",
                ["command"] = "submitPromptResponse",
                ["promptId"] = prompt.Descriptor.RequestId,
                ["response"] = code,
            }
        );
        Assert.False(IsSuccess(repeated.RootElement));
        Assert.DoesNotContain(code, repeated.RootElement.GetRawText(), StringComparison.Ordinal);

        using var exhaustedPrompt = InteractivePromptBroker.CreateEmailCodePrompt();
        for (var attempt = 0; attempt < InteractivePromptBroker.MaximumInvalidAttempts; attempt++)
        {
            using var rejected = await client.SendRawAsync(
                new Dictionary<string, object>
                {
                    ["version"] = BridgeProtocol.Version,
                    ["type"] = "command",
                    ["requestId"] = $"invalid-attempt-{attempt}",
                    ["command"] = "submitPromptResponse",
                    ["promptId"] = exhaustedPrompt.Descriptor.RequestId,
                    ["response"] = invalidCode,
                }
            );
            Assert.False(IsSuccess(rejected.RootElement));
            Assert.DoesNotContain(invalidCode, rejected.RootElement.GetRawText(), StringComparison.Ordinal);
        }
        Assert.False(InteractivePromptBroker.IsPending(exhaustedPrompt.Descriptor.RequestId));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exhaustedPrompt.TakeResponseAsync());
    }

    [Fact]
    public async Task InvalidCommandsProtocolVersionsAndFields_AreRejected()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();

        using var unknown = await client.SendCommandAsync("notACommand");
        Assert.False(IsSuccess(unknown.RootElement));
        Assert.Contains("Unknown command", Error(unknown.RootElement));

        using var invalidVersion = await client.SendRawAsync(
            new
            {
                version = 999,
                type = "command",
                requestId = "unsupported-version",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(invalidVersion.RootElement));
        Assert.Contains("protocol version", Error(invalidVersion.RootElement), StringComparison.OrdinalIgnoreCase);

        using var wrongType = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "event",
                requestId = "wrong-type",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(wrongType.RootElement));
        Assert.Contains("Expected a command", Error(wrongType.RootElement));

        using var blankRequest = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "",
                command = "getStatus",
            }
        );
        Assert.False(IsSuccess(blankRequest.RootElement));
        Assert.Contains("requestId is required", Error(blankRequest.RootElement));

        using var blankCommand = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "blank-command",
                command = "",
            }
        );
        Assert.False(IsSuccess(blankCommand.RootElement));
        Assert.Contains("command is required", Error(blankCommand.RootElement));

        using var unexpectedField = await client.SendRawAsync(
            new
            {
                version = BridgeProtocol.Version,
                type = "command",
                requestId = "unexpected-field",
                command = "hideWindow",
                file = "arbitrary-path",
            }
        );
        Assert.False(IsSuccess(unexpectedField.RootElement));
        Assert.Contains("Unsupported command field", Error(unexpectedField.RootElement));

        await client.SendInvalidJsonAsync("not-json");
        using var invalidJson = await client.ReadUntilTypeAsync("error");
        Assert.Contains("valid JSON", Error(invalidJson.RootElement), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WrongToken_IsRejectedGenerically_AndDoesNotEchoCredential()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectWithoutAuthenticationAsync();
        const string wrongToken = "never-log-this-test-token";
        await client.SendAuthenticationAsync(wrongToken);

        using var result = await client.ReadMessageAsync();
        Assert.Equal("authenticated", result.RootElement.GetProperty("type").GetString());
        Assert.False(IsSuccess(result.RootElement));
        Assert.Equal("Authentication failed.", Error(result.RootElement));
        Assert.DoesNotContain(wrongToken, result.RootElement.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OversizedFrame_IsRejectedByTheRealPipeReader()
    {
        await using var harness = new BridgeHarness();
        using var client = await harness.ConnectAsync();
        var oversized = Encoding.UTF8.GetBytes(
            "{\"padding\":\"" + new string('x', BridgeProtocol.MaximumMessageBytes) + "\"}\n"
        );
        await client.Pipe.WriteAsync(oversized);
        await client.Pipe.FlushAsync();

        using var response = await client.ReadUntilTypeAsync("error");
        Assert.Contains("limit", Error(response.RootElement), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EventsCarryChangedStatusStatsAndBoundedLog_AndReconnectWorks()
    {
        await using var harness = new BridgeHarness();
        var client = await harness.ConnectAsync();
        await client.ReadUntilEventAsync("status");
        await client.ReadUntilEventAsync("characterStats");

        harness.Runtime.Status = new
        {
            processId = 12,
            characterLoaded = true,
            characterName = "Changed",
            botRunning = true,
            botPaused = false,
            botbaseName = "ChangedBase",
        };
        harness.Runtime.Stats = new
        {
            characterLoaded = true,
            characterName = "Changed",
            health = 42,
            maxHealth = 100,
            mana = 9,
            maxMana = 20,
        };
        EventManager.FireEvent("OnStartBot");
        EventManager.FireEvent("OnUpdateHP");
        EventManager.FireEvent("OnAddLog", new string('L', 8193), LogLevel.Notify);

        using var status = await client.ReadUntilEventAsync("status");
        using var stats = await client.ReadUntilEventAsync("characterStats");
        using var log = await client.ReadUntilEventAsync("log");
        Assert.Equal("Changed", status.RootElement.GetProperty("data").GetProperty("characterName").GetString());
        Assert.Equal(42, stats.RootElement.GetProperty("data").GetProperty("health").GetInt32());
        var boundedLog = log.RootElement.GetProperty("data").GetProperty("message").GetString();
        Assert.StartsWith(new string('L', 8192), boundedLog);
        Assert.EndsWith(" [truncated]", boundedLog);

        client.Dispose();
        await Task.Delay(100);
        await using var reconnected = await harness.ConnectAsync();
        await reconnected.ReadUntilEventAsync("status");
        using var response = await reconnected.SendCommandAsync("getStatus");
        Assert.True(IsSuccess(response.RootElement));
    }

    private static bool IsSuccess(JsonElement root) =>
        root.TryGetProperty("success", out var success) && success.ValueKind == JsonValueKind.True;

    private static string Error(JsonElement root) =>
        root.TryGetProperty("error", out var error) ? error.GetString() ?? string.Empty : string.Empty;

    private static string EventName(JsonDocument document) =>
        document.RootElement.TryGetProperty("event", out var name) ? name.GetString() : null;

    private sealed class BridgeHarness : IAsyncDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            "RSBotBridgeTests_" + Guid.NewGuid().ToString("N")
        );
        private readonly BridgeServer _server;
        public FakeBridgeRuntime Runtime { get; } = new();
        public BridgeManifest Manifest { get; }

        public BridgeHarness()
            : this(runtime: null) { }

        public BridgeHarness(IBridgeRuntime runtime)
        {
            _server = new BridgeServer(
                runtime ?? Runtime,
                new EventManagerBridgeEventSource(),
                new BridgeManifestStore(_directory)
            );
            _server.Start();
            var path = Directory.GetFiles(_directory, "bridge-*.json").Single();
            Manifest = JsonSerializer.Deserialize<BridgeManifest>(
                File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
            );
        }

        public async Task<PipeTestClient> ConnectAsync()
        {
            var client = await ConnectWithoutAuthenticationAsync();
            await client.SendAuthenticationAsync(Manifest.Token);
            using var response = await client.ReadMessageAsync();
            Assert.Equal("authenticated", response.RootElement.GetProperty("type").GetString());
            Assert.True(IsSuccess(response.RootElement));
            return client;
        }

        public async Task<PipeTestClient> ConnectWithoutAuthenticationAsync()
        {
            var pipe = new NamedPipeClientStream(".", Manifest.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await pipe.ConnectAsync(timeout.Token);
            return new PipeTestClient(pipe);
        }

        public async ValueTask DisposeAsync()
        {
            _server.Dispose();
            await Task.Delay(100);
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakeLocalSessionController : IDisposable
    {
        private readonly Action<LocalSessionControlRequest> _handler;
        private bool _clientRunning;
        private bool _clientless;
        private bool _gatewayConnected;
        private bool _agentConnected;
        private string[] _characters = { "TestCharacter" };

        public int ClientStarts { get; private set; }
        public bool ClientVisible { get; private set; }
        public LocalSessionCommand? FailNextCommand { get; set; }

        public FakeLocalSessionController()
        {
            _handler = Handle;
            EventManager.SubscribeEvent(LocalSessionControl.RequestEventName, _handler);
        }

        private void Handle(LocalSessionControlRequest request)
        {
            if (FailNextCommand == request.Command)
            {
                FailNextCommand = null;
                request.Complete(LocalSessionCommandResult.Rejected("fake General failure"));
                return;
            }

            switch (request.Command)
            {
                case LocalSessionCommand.GetStatus:
                    request.Complete(LocalSessionCommandResult.Completed(status: CaptureStatus()));
                    break;
                case LocalSessionCommand.StartClient:
                    if (_clientRunning || _clientless || _gatewayConnected || _agentConnected)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("A client or session is already active."));
                        break;
                    }
                    _clientRunning = true;
                    ClientStarts++;
                    request.Complete(LocalSessionCommandResult.Completed("Client startup accepted."));
                    break;
                case LocalSessionCommand.SetClientVisible:
                    if (!_clientRunning)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("The game client is not running."));
                        break;
                    }
                    ClientVisible = request.ClientVisible;
                    request.Complete(
                        LocalSessionCommandResult.Completed(request.ClientVisible ? "Client shown." : "Client hidden.")
                    );
                    break;
                case LocalSessionCommand.SelectCharacter:
                    if (
                        !_gatewayConnected
                        || _agentConnected
                        || !_characters.Contains(request.CharacterName, StringComparer.Ordinal)
                    )
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("Character selection is not available."));
                        break;
                    }
                    request.Complete(LocalSessionCommandResult.Completed("Character selection sent."));
                    break;
                case LocalSessionCommand.Disconnect:
                    if (!_gatewayConnected && !_agentConnected)
                    {
                        request.Complete(LocalSessionCommandResult.Rejected("No connected game session is available."));
                        break;
                    }
                    _gatewayConnected = false;
                    _agentConnected = false;
                    request.Complete(LocalSessionCommandResult.Completed("Disconnect requested."));
                    break;
                case LocalSessionCommand.StartClientless:
                    _clientless = true;
                    request.Complete(LocalSessionCommandResult.Completed("Clientless startup accepted."));
                    break;
                default:
                    request.Complete(LocalSessionCommandResult.Rejected("Unsupported fake General command."));
                    break;
            }
        }

        public void PublishCharacters() => EventManager.FireEvent("OnBridgeCharacterList", (object)_characters);

        private LocalSessionSnapshot CaptureStatus() =>
            new()
            {
                ClientRunning = _clientRunning,
                ClientProcessId = _clientRunning ? 123 : 0,
                Clientless = _clientless,
                GatewayConnected = _gatewayConnected,
                AgentConnected = _agentConnected,
                Characters = _characters,
            };

        public void Dispose() => EventManager.UnsubscribeEvent(LocalSessionControl.RequestEventName, _handler);
    }

    private sealed class PipeTestClient : IDisposable, IAsyncDisposable
    {
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        public NamedPipeClientStream Pipe { get; }

        public PipeTestClient(NamedPipeClientStream pipe)
        {
            Pipe = pipe;
            _reader = new StreamReader(pipe, new UTF8Encoding(false, true), false, 4096, leaveOpen: true);
            _writer = new StreamWriter(pipe, new UTF8Encoding(false, true), 4096, leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n",
            };
        }

        public Task SendAuthenticationAsync(string token) =>
            SendRawLineAsync(
                JsonSerializer.Serialize(
                    new
                    {
                        version = BridgeProtocol.Version,
                        type = "authenticate",
                        token,
                    }
                )
            );

        public Task<JsonDocument> SendCommandAsync(string command) =>
            SendRawAsync(
                new
                {
                    version = BridgeProtocol.Version,
                    type = "command",
                    requestId = Guid.NewGuid().ToString("N"),
                    command,
                }
            );

        public async Task<JsonDocument> SendRawAsync(object request)
        {
            var json = JsonSerializer.Serialize(request);
            using var expected = JsonDocument.Parse(json);
            var requestId = expected.RootElement.TryGetProperty("requestId", out var id) ? id.GetString() : null;
            if (string.IsNullOrWhiteSpace(requestId))
                requestId = null;
            await SendRawLineAsync(json);
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                var root = message.RootElement;
                if (
                    root.TryGetProperty("type", out var type)
                    && type.GetString() == "response"
                    && (
                        requestId == null
                        || (root.TryGetProperty("requestId", out var responseId) && responseId.GetString() == requestId)
                    )
                )
                    return message;
                message.Dispose();
            }
            throw new TimeoutException("Timed out waiting for the bridge command response.");
        }

        public Task SendInvalidJsonAsync(string line) => SendRawLineAsync(line);

        public async Task<JsonDocument> ReadUntilTypeAsync(string expectedType)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                if (message.RootElement.TryGetProperty("type", out var type) && type.GetString() == expectedType)
                    return message;
                message.Dispose();
            }
            throw new TimeoutException($"Timed out waiting for '{expectedType}' message.");
        }

        public async Task<JsonDocument> ReadUntilEventAsync(string eventName)
        {
            var until = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < until)
            {
                var message = await ReadMessageAsync();
                if (EventName(message) == eventName)
                    return message;
                message.Dispose();
            }
            throw new TimeoutException($"Timed out waiting for '{eventName}' bridge event.");
        }

        public async Task<JsonDocument> ReadMessageAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var line = await _reader.ReadLineAsync(timeout.Token);
            if (line == null)
                throw new EndOfStreamException("Bridge closed the named pipe before replying.");
            return JsonDocument.Parse(line);
        }

        private async Task SendRawLineAsync(string line)
        {
            await _writer.WriteLineAsync(line);
            await _writer.FlushAsync();
        }

        public void Dispose()
        {
            _writer.Dispose();
            _reader.Dispose();
            Pipe.Dispose();
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeBridgeRuntime : IBridgeRuntime
    {
        public bool AgentConnected { get; set; } = true;
        public bool BotInitialized { get; set; } = true;
        public bool CharacterLoaded { get; set; } = true;
        public bool BotRunning { get; set; }
        public bool BotPaused { get; set; }
        public int PauseCalls { get; private set; }
        public int ResumeCalls { get; private set; }
        public bool UiAvailable { get; set; } = true;
        public bool WindowVisible { get; set; } = true;
        public Exception UiFailure { get; set; }
        public int WindowShowTransitions { get; private set; }
        public int WindowHideTransitions { get; private set; }
        public int ShutdownRequests { get; private set; }
        private bool _shutdownAwaitingResponse;
        private bool _shutdownWasRequested;
        public Exception StartFailure { get; set; }
        public Exception StopFailure { get; set; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public FakeUi Ui { get; } = new();
        public bool SessionAvailable { get; set; }
        public bool SessionFailure { get; set; }
        public int SelectedCharacterCalls { get; private set; }
        public int ClientStartEffects { get; private set; }
        public Dictionary<string, int> SessionCommandCalls { get; } = new(StringComparer.Ordinal);
        private object _sessionStatus = new { generalAvailable = true, characters = new[] { "TestCharacter" } };
        public object Status { get; set; } = new
        {
            processId = 12,
            characterLoaded = true,
            characterName = "TestCharacter",
            botRunning = false,
            botPaused = false,
            botbaseName = "RSBot.Test",
        };
        public object Stats { get; set; } = new
        {
            characterLoaded = true,
            characterName = "TestCharacter",
            health = 100,
            maxHealth = 100,
            mana = 50,
            maxMana = 50,
        };

        public object InventorySnapshot { get; set; } = new { characterLoaded = true, items = Array.Empty<object>() };
        public object PartySnapshot { get; set; } = new { inParty = false, members = Array.Empty<object>() };
        public object QuestSnapshot { get; set; } = new { statusKnown = false, activeQuests = Array.Empty<object>() };

        public object CaptureStatus() => Status;

        public object CaptureCharacterStats() => Stats;

        public object CaptureInventory() => InventorySnapshot;

        public object CapturePartyStatus() => PartySnapshot;

        public object CaptureQuestStatus() => QuestSnapshot;

        public object CaptureSessionStatus() => _sessionStatus;

        public void UpdateSessionStatus(LocalSessionSnapshot status) => _sessionStatus = status;

        public InteractivePromptDescriptor[] CapturePendingPrompts() => InteractivePromptBroker.GetPendingPrompts();

        public Task<BridgeCommandResult> ExecuteSessionCommandAsync(
            string command,
            string characterName,
            CancellationToken token
        )
        {
            SessionCommandCalls.TryGetValue(command, out var calls);
            SessionCommandCalls[command] = calls + 1;
            if (command == "getSessionStatus")
                return Task.FromResult(new BridgeCommandResult(true, data: _sessionStatus));
            if (SessionFailure)
                return Task.FromResult(new BridgeCommandResult(false, error: "fake session failure"));
            if (command == "disconnect" && !SessionAvailable)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: "No connected game session is available.")
                );
            if (command == "startClient" && SessionAvailable)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: "A client or game session is already active.")
                );
            if (command == "startClient")
                ClientStartEffects++;
            if (command == "selectCharacter")
            {
                if (characterName != "TestCharacter")
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: "Character is not in the current character list.")
                    );
                SelectedCharacterCalls++;
            }
            SessionAvailable = true;
            return Task.FromResult(new BridgeCommandResult(true, data: new { accepted = true }));
        }

        public BridgeCommandResult SubmitPromptResponse(string requestId, string response) =>
            InteractivePromptBroker.TryRespond(requestId, response, out var error)
                ? new BridgeCommandResult(true)
                : new BridgeCommandResult(false, error: error);

        public Task<BridgeCommandResult> ExecuteUiCommandAsync(string command, CancellationToken token)
        {
            if (!UiAvailable)
                return Task.FromResult(new BridgeCommandResult(false, error: "Windows UI is unavailable."));
            if (UiFailure != null)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: $"UI command failed: {UiFailure.Message}")
                );

            switch (command)
            {
                case "showWindow":
                    if (!WindowVisible)
                    {
                        WindowVisible = true;
                        WindowShowTransitions++;
                    }
                    break;
                case "hideWindow":
                    if (WindowVisible)
                    {
                        WindowVisible = false;
                        WindowHideTransitions++;
                    }
                    break;
                case "shutdown":
                    if (!_shutdownWasRequested)
                        _shutdownAwaitingResponse = true;
                    break;
                default:
                    return Task.FromResult(new BridgeCommandResult(false, error: "Unsupported UI command."));
            }

            return Task.FromResult(new BridgeCommandResult(true));
        }

        public void OnCommandResponseSent(string command, bool sent, CancellationToken token)
        {
            if (!string.Equals(command, "shutdown", StringComparison.Ordinal) || !_shutdownAwaitingResponse)
                return;

            _shutdownAwaitingResponse = false;
            if (sent)
            {
                _shutdownWasRequested = true;
                ShutdownRequests++;
            }
        }

        public Task<BridgeCommandResult> ExecuteLifecycleCommandAsync(string command, CancellationToken token)
        {
            if (!AgentConnected)
                return Task.FromResult(new BridgeCommandResult(false, error: "Agent server is not connected."));
            if (!BotInitialized)
                return Task.FromResult(new BridgeCommandResult(false, error: "Bot is not initialized."));
            if (!CharacterLoaded)
                return Task.FromResult(new BridgeCommandResult(false, error: "No character is loaded."));

            if (command is "pauseBot" or "resumeBot")
            {
                if (!BotRunning)
                    return Task.FromResult(new BridgeCommandResult(false, error: "Bot is not running."));

                var pause = command == "pauseBot";
                if (BotPaused == pause)
                    return Task.FromResult(new BridgeCommandResult(true));
                if (pause)
                    PauseCalls++;
                else
                    ResumeCalls++;
                BotPaused = pause;
                return Task.FromResult(new BridgeCommandResult(true));
            }

            if (command == "startBot")
            {
                if (BotRunning)
                    return Task.FromResult(
                        new BridgeCommandResult(true, data: new { message = "Bot is already running." })
                    );
                StartCalls++;
                if (StartFailure != null)
                    return Task.FromResult(
                        new BridgeCommandResult(false, error: $"Could not start bot: {StartFailure.Message}")
                    );
                BotRunning = true;
                Ui.StatusPublications++;
                return Task.FromResult(new BridgeCommandResult(true));
            }

            if (!BotRunning)
                return Task.FromResult(
                    new BridgeCommandResult(true, data: new { message = "Bot is already stopped." })
                );
            Ui.StopNotifications++;
            StopCalls++;
            if (StopFailure != null)
                return Task.FromResult(
                    new BridgeCommandResult(false, error: $"Could not stop bot: {StopFailure.Message}")
                );
            BotRunning = false;
            Ui.StatusPublications++;
            return Task.FromResult(new BridgeCommandResult(true));
        }
    }

    private sealed class FakeUi
    {
        public int StatusPublications { get; set; }
        public int StopNotifications { get; set; }
    }
}

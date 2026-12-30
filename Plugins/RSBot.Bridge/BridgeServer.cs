using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;

namespace RSBot.Bridge;

internal sealed class BridgeServer : IDisposable
{
    private static readonly TimeSpan AuthenticationTimeout = TimeSpan.FromSeconds(5);
    private const int RecentLogCapacity = 100;

    private readonly object _logBufferLock = new();
    private readonly Queue<object> _recentLogs = new();
    private readonly IBridgeRuntime _runtime;
    private readonly IBridgeEventSource _eventSource;
    private readonly BridgeManifestStore _manifestStore;
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Channel<QueuedCommand> _commands = Channel.CreateBounded<QueuedCommand>(
        new BoundedChannelOptions(32)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false,
        }
    );
    private readonly object _activePipeLock = new();
    private readonly object _chatSendLock = new();
    private readonly Action _statusChangedHandler;
    private readonly Action _characterChangedHandler;
    private readonly Action _statsChangedHandler;
    private readonly Action<string, LogLevel> _logHandler;
    private readonly Action<LocalSessionSnapshot> _sessionChangedHandler;
    private readonly Action<string[]> _charactersAvailableHandler;
    private readonly Action<InteractivePromptDescriptor> _promptCreatedHandler;
    private readonly Action<string> _promptClosedHandler;
    private readonly Action<string, string, RSBot.Core.Objects.ChatType> _chatMessageReceivedHandler;

    private BridgeConnection _activeConnection;
    private NamedPipeServerStream _activePipe;
    private string _pipeName = string.Empty;
    private string _token = string.Empty;
    private DateTime _lastChatSendUtc = DateTime.MinValue;
    private int _disposed;
    private bool _subscribed;

    public BridgeServer(SynchronizationContext uiContext)
        : this(new AppBridgeRuntime(uiContext), new EventManagerBridgeEventSource(), new BridgeManifestStore()) { }

    internal BridgeServer(IBridgeRuntime runtime, IBridgeEventSource eventSource, BridgeManifestStore manifestStore)
    {
        _runtime = runtime ?? throw new ArgumentNullException(nameof(runtime));
        _eventSource = eventSource ?? throw new ArgumentNullException(nameof(eventSource));
        _manifestStore = manifestStore ?? throw new ArgumentNullException(nameof(manifestStore));
        _statusChangedHandler = OnStatusChanged;
        _characterChangedHandler = OnCharacterChanged;
        _statsChangedHandler = OnStatsChanged;
        _logHandler = OnLogAdded;
        _sessionChangedHandler = OnSessionChanged;
        _charactersAvailableHandler = OnCharactersAvailable;
        _promptCreatedHandler = OnPromptCreated;
        _promptClosedHandler = OnPromptClosed;
        _chatMessageReceivedHandler = OnChatMessageReceived;
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        var nonce = Guid.NewGuid().ToString("N");
        _pipeName = $"oasisbot-bridge-{Environment.ProcessId}-{nonce}";
        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        _manifestStore.PrepareAndWrite(
            new BridgeManifest
            {
                PipeName = _pipeName,
                Token = _token,
                ProcessId = Environment.ProcessId,
                ProtocolVersion = BridgeProtocol.Version,
                ProcessStartTimeUtcTicks = process.StartTime.ToUniversalTime().Ticks,
            }
        );

        SubscribeEvents();
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        _ = Task.Run(() => CommandLoopAsync(_shutdown.Token));
        _ = Task.Run(() => AcceptLoopAsync(_shutdown.Token));
    }

    public void PublishSnapshot()
    {
        Volatile.Read(ref _activeConnection)?.QueueSnapshot();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        UnsubscribeEvents();
        _shutdown.Cancel();
        _commands.Writer.TryComplete();

        lock (_activePipeLock)
        {
            try
            {
                _activePipe?.Dispose();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            _activePipe = null;
        }

        Volatile.Read(ref _activeConnection)?.Dispose();
        _manifestStore.Delete();
    }

    private bool TryAcquireChatSendSlot()
    {
        lock (_chatSendLock)
        {
            var now = DateTime.UtcNow;
            if (now - _lastChatSendUtc < TimeSpan.FromSeconds(1))
                return false;

            _lastChatSendUtc = now;
            return true;
        }
    }

    private void OnProcessExit(object sender, EventArgs e) => Dispose();

    private void SubscribeEvents()
    {
        if (_subscribed)
            return;

        _eventSource.Subscribe(
            _statusChangedHandler,
            _characterChangedHandler,
            _statsChangedHandler,
            _logHandler,
            _sessionChangedHandler,
            _charactersAvailableHandler,
            _promptCreatedHandler,
            _promptClosedHandler,
            _chatMessageReceivedHandler
        );
        _subscribed = true;
    }

    private void UnsubscribeEvents()
    {
        if (!_subscribed)
            return;

        _eventSource.Unsubscribe(
            _statusChangedHandler,
            _characterChangedHandler,
            _statsChangedHandler,
            _logHandler,
            _sessionChangedHandler,
            _charactersAvailableHandler,
            _promptCreatedHandler,
            _promptClosedHandler,
            _chatMessageReceivedHandler
        );
        _subscribed = false;
    }

    private void OnStatusChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueStatus();
    }

    private void OnCharacterChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueSnapshot();
    }

    private void OnStatsChanged()
    {
        Volatile.Read(ref _activeConnection)?.QueueCharacterStats();
    }

    private void OnLogAdded(string message, LogLevel level)
    {
        var boundedMessage = message ?? string.Empty;
        if (boundedMessage.Length > 8192)
            boundedMessage = boundedMessage[..8192] + " [truncated]";

        lock (_logBufferLock)
        {
            if (_recentLogs.Count >= RecentLogCapacity)
                _recentLogs.Dequeue();
            _recentLogs.Enqueue(
                new
                {
                    timestampUtc = DateTime.UtcNow,
                    level = level.ToString(),
                    message = boundedMessage,
                }
            );
        }

        Volatile.Read(ref _activeConnection)?.QueueLog(message, level);
    }

    private object CaptureRecentLogs()
    {
        lock (_logBufferLock)
            return new
            {
                capacity = RecentLogCapacity,
                count = _recentLogs.Count,
                logs = _recentLogs.ToArray(),
            };
    }

    private void OnSessionChanged(LocalSessionSnapshot status)
    {
        _runtime.UpdateSessionStatus(status);
        Volatile.Read(ref _activeConnection)?.QueueSessionStatus();
    }

    private void OnCharactersAvailable(string[] characters)
    {
        Volatile.Read(ref _activeConnection)?.QueueCharacters(characters);
    }

    private void OnPromptCreated(InteractivePromptDescriptor prompt)
    {
        Volatile.Read(ref _activeConnection)?.QueuePrompt(prompt);
    }

    private void OnPromptClosed(string requestId)
    {
        Volatile.Read(ref _activeConnection)?.QueuePromptClosed(requestId);
    }

    private void OnChatMessageReceived(string message, string sender, RSBot.Core.Objects.ChatType type)
    {
        Volatile.Read(ref _activeConnection)?.QueueChatMessage(message, sender, type);
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    maxNumberOfServerInstances: 1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize: 4096,
                    outBufferSize: 4096
                );

                lock (_activePipeLock)
                    _activePipe = pipe;

                await pipe.WaitForConnectionAsync(token).ConfigureAwait(false);
                await RunConnectionAsync(pipe, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (token.IsCancellationRequested) { }
            catch (IOException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                Log.Error($"[RSBot.Bridge] Pipe connection failed: {ex.Message}");
            }
            finally
            {
                lock (_activePipeLock)
                {
                    if (ReferenceEquals(_activePipe, pipe))
                        _activePipe = null;
                }

                try
                {
                    pipe?.Dispose();
                }
                catch (IOException) { }
                catch (ObjectDisposedException) { }
            }
        }
    }

    private async Task RunConnectionAsync(NamedPipeServerStream pipe, CancellationToken serverToken)
    {
        using var writeLock = new SemaphoreSlim(1, 1);
        using var connection = new BridgeConnection(pipe, serverToken, writeLock, _runtime);
        var reader = new BoundedPipeLineReader(pipe);

        string authLine;
        using (var authTimeout = CancellationTokenSource.CreateLinkedTokenSource(connection.Token))
        {
            authTimeout.CancelAfter(AuthenticationTimeout);
            try
            {
                authLine = await reader.ReadLineAsync(authTimeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!serverToken.IsCancellationRequested)
            {
                return;
            }
            catch (InvalidDataException ex)
            {
                await TryWriteAsync(pipe, writeLock, BridgeProtocol.Error(ex.Message), serverToken)
                    .ConfigureAwait(false);
                return;
            }
        }

        if (authLine == null)
        {
            await TryWriteAsync(
                    pipe,
                    writeLock,
                    BridgeProtocol.AuthenticationResult(false, "Authentication message is missing."),
                    serverToken
                )
                .ConfigureAwait(false);
            return;
        }

        if (!BridgeProtocol.TryParse(authLine, out var authDocument, out var parseError))
        {
            await TryWriteAsync(pipe, writeLock, BridgeProtocol.AuthenticationResult(false, parseError), serverToken)
                .ConfigureAwait(false);
            return;
        }

        using (authDocument)
        {
            var auth = authDocument.RootElement;
            if (
                !BridgeProtocol.TryGetInt32(auth, "version", out var version)
                || version != BridgeProtocol.Version
                || !string.Equals(BridgeProtocol.GetString(auth, "type"), "authenticate", StringComparison.Ordinal)
            )
            {
                await TryWriteAsync(
                        pipe,
                        writeLock,
                        BridgeProtocol.AuthenticationResult(false, "Unsupported or malformed authentication message."),
                        serverToken
                    )
                    .ConfigureAwait(false);
                return;
            }

            var suppliedToken = BridgeProtocol.GetString(auth, "token") ?? string.Empty;
            if (!TokenMatches(suppliedToken))
            {
                await TryWriteAsync(
                        pipe,
                        writeLock,
                        BridgeProtocol.AuthenticationResult(false, "Authentication failed."),
                        serverToken
                    )
                    .ConfigureAwait(false);
                return;
            }
        }

        if (
            !await TryWriteAsync(pipe, writeLock, BridgeProtocol.AuthenticationResult(true), serverToken)
                .ConfigureAwait(false)
        )
            return;

        Volatile.Write(ref _activeConnection, connection);
        connection.QueueSnapshot();

        var writerTask = Task.Run(() => connection.WriteEventsAsync(writeLock));
        var updateTask = Task.Run(() => connection.PeriodicUpdatesAsync());

        try
        {
            while (!connection.Token.IsCancellationRequested && pipe.IsConnected)
            {
                string line;
                try
                {
                    line = await reader.ReadLineAsync(connection.Token).ConfigureAwait(false);
                }
                catch (InvalidDataException ex)
                {
                    await connection.TryWriteAsync(BridgeProtocol.Error(ex.Message)).ConfigureAwait(false);
                    break;
                }

                if (line == null)
                    break;

                if (!BridgeProtocol.TryParse(line, out var requestDocument, out var error))
                {
                    await connection.TryWriteAsync(BridgeProtocol.Error(error)).ConfigureAwait(false);
                    continue;
                }

                using (requestDocument)
                {
                    var root = requestDocument.RootElement;
                    var requestId = LimitField(BridgeProtocol.GetString(root, "requestId"));
                    var command = LimitField(BridgeProtocol.GetString(root, "command"));
                    if (
                        !BridgeProtocol.TryGetInt32(root, "version", out var requestVersion)
                        || requestVersion != BridgeProtocol.Version
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "Unsupported protocol version.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (!string.Equals(BridgeProtocol.GetString(root, "type"), "command", StringComparison.Ordinal))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "Expected a command message.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(requestId))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    null,
                                    command,
                                    false,
                                    error: "requestId is required and must be 1-64 characters."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(command))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    null,
                                    false,
                                    error: "command is required and must be 1-64 characters."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    var optionalFields = command switch
                    {
                        "selectCharacter" => new[] { "characterName" },
                        "submitPromptResponse" => new[] { "promptId", "response" },
                        "createProfile" or "selectProfile" or "prepareProfileDelete" => new[] { "profileName" },
                        "deleteProfile" => new[] { "profileName", "value" },
                        "selectBotbase" => new[] { "botbaseName" },
                        "setProfileDialogPreference" => new[] { "value" },
                        "sendChat" => new[] { "chatType", "recipient", "message" },
                        "prepareGlobalChat" => new[] { "chatType", "message" },
                        "sendGlobalChat" => new[] { "chatType", "message", "value" },
                        "searchItems" => new[] { "query", "category", "degreeFrom", "degreeTo", "gender", "rareOnly" },
                        "getPartyMatchingPage" or "joinMatchingParty" or "invitePartyMember" => new[] { "setting" },
                        "commandCenterAction" => new[] { "setting", "value" },
                        "selectTarget" => new[] { "setting" },
                        "moveCharacter"
                        or "castSkill"
                        or "castAttackSkill"
                        or "multiCharacterAction"
                        or "selectMultiCharacterProfile"
                        or "prepareQuestAbandon"
                        or "abandonQuest"
                        or "preparePartyKick"
                        or "kickPartyMember"
                        or "prepareStatPoint"
                        or "spendStatPoint"
                        or "prepareItemDrop"
                        or "dropItem"
                        or "prepareItemUse"
                        or "useItem"
                        or "prepareItemSell"
                        or "sellItem" => new[] { "setting", "value" },
                        "setGeneralSetting"
                        or "setTrainingSetting"
                        or "setSkillSetting"
                        or "setProtectionSetting"
                        or "setLureSetting"
                        or "setTradeSetting"
                        or "setPartySetting"
                        or "setQuestTracking"
                        or "setTrainingArea"
                        or "setWalkbackScript"
                        or "setAttackSkills"
                        or "setBuffSkills"
                        or "setPickupSetting"
                        or "setPickupFilter"
                        or "setShoppingFilter"
                        or "setShoppingListEntry"
                        or "setShoppingSetting" => new[] { "setting", "value" },
                        _ => Array.Empty<string>(),
                    };
                    if (
                        root.EnumerateObject()
                            .Any(property =>
                                property.Name is not "version" and not "type" and not "requestId" and not "command"
                                && !optionalFields.Contains(property.Name, StringComparer.Ordinal)
                            )
                    )
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "Unsupported command field."))
                            .ConfigureAwait(false);
                        continue;
                    }

                    var searchQuery = BridgeProtocol.GetString(root, "query");
                    var searchCategory = root.TryGetProperty("category", out var categoryProperty)
                        ? categoryProperty.ValueKind == JsonValueKind.String
                            ? categoryProperty.GetString()
                            : null
                        : "all";
                    var searchGender = root.TryGetProperty("gender", out var genderProperty)
                        ? genderProperty.ValueKind == JsonValueKind.String
                            ? genderProperty.GetString()
                            : null
                        : "any";
                    var degreeFrom = 0;
                    var degreeTo = 0;
                    var rareOnly = false;
                    var validDegreeFrom =
                        !root.TryGetProperty("degreeFrom", out var degreeFromProperty)
                        || degreeFromProperty.TryGetInt32(out degreeFrom);
                    var validDegreeTo =
                        !root.TryGetProperty("degreeTo", out var degreeToProperty)
                        || degreeToProperty.TryGetInt32(out degreeTo);
                    var validRareOnly = true;
                    if (root.TryGetProperty("rareOnly", out var rareOnlyProperty))
                    {
                        if (rareOnlyProperty.ValueKind is JsonValueKind.True or JsonValueKind.False)
                            rareOnly = rareOnlyProperty.GetBoolean();
                        else
                            validRareOnly = false;
                    }
                    var validSearchCategory =
                        searchCategory
                        is "all"
                            or "equipment"
                            or "weapon"
                            or "armor"
                            or "accessory"
                            or "shield"
                            or "stackable"
                            or "quest"
                            or "alchemy"
                            or "ammo"
                            or "trading";
                    var validSearchGender = searchGender is "any" or "neutral" or "male" or "female";
                    if (
                        command == "searchItems"
                        && (
                            string.IsNullOrWhiteSpace(searchQuery)
                            || searchQuery.Length is < 2 or > 64
                            || searchQuery.Any(char.IsControl)
                            || !validSearchCategory
                            || !validSearchGender
                            || !validDegreeFrom
                            || !validDegreeTo
                            || degreeFrom is < 0 or > 15
                            || degreeTo is < 0 or > 15
                            || (degreeFrom != 0 && degreeTo != 0 && degreeFrom > degreeTo)
                            || !validRareOnly
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "Search query or filters are invalid.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (string.Equals(command, "getStatus", StringComparison.Ordinal))
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, true, data: _runtime.CaptureStatus()))
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (
                        command
                        is "searchItems"
                            or "getInventory"
                            or "getPickupSettings"
                            or "getShoppingSettings"
                            or "getPartyStatus"
                            or "getQuestStatus"
                            or "getMapStatus"
                            or "getLureSettings"
                            or "getTradeSettings"
                            or "getAlchemySettings"
                            or "getStatisticsStatus"
                            or "getMultiCharacterStatus"
                            or "getServerInformation"
                            or "getCommandCenterStatus"
                            or "getPythonPluginStatus"
                            or "getRecentLogs"
                            or "getProfileStatus"
                            or "getBotbaseStatus"
                            or "getGeneralSettings"
                            or "getTrainingSettings"
                            or "getSkillSettings"
                            or "getProtectionSettings"
                    )
                    {
                        try
                        {
                            var snapshot = command switch
                            {
                                "searchItems" => _runtime.SearchItems(
                                    searchQuery,
                                    searchCategory,
                                    degreeFrom,
                                    degreeTo,
                                    searchGender,
                                    rareOnly
                                ),
                                "getInventory" => _runtime.CaptureInventory(),
                                "getPickupSettings" => _runtime.CapturePickupSettings(),
                                "getShoppingSettings" => _runtime.CaptureShoppingSettings(),
                                "getPartyStatus" => _runtime.CapturePartyStatus(),
                                "getQuestStatus" => _runtime.CaptureQuestStatus(),
                                "getMapStatus" => _runtime.CaptureMapStatus(),
                                "getLureSettings" => _runtime.CaptureLureSettings(),
                                "getTradeSettings" => _runtime.CaptureTradeSettings(),
                                "getAlchemySettings" => _runtime.CaptureAlchemySettings(),
                                "getStatisticsStatus" => _runtime.CaptureStatistics(),
                                "getMultiCharacterStatus" => _runtime.CaptureMultiCharacterStatus(),
                                "getServerInformation" => _runtime.CaptureServerInformation(),
                                "getCommandCenterStatus" => _runtime.CaptureCommandCenterStatus(),
                                "getPythonPluginStatus" => _runtime.CapturePythonPluginStatus(),
                                "getRecentLogs" => CaptureRecentLogs(),
                                "getProfileStatus" => _runtime.CaptureProfileStatus(),
                                "getBotbaseStatus" => _runtime.CaptureBotbaseStatus(),
                                "getGeneralSettings" => _runtime.CaptureGeneralSettings(),
                                "getTrainingSettings" => _runtime.CaptureTrainingSettings(),
                                "getSkillSettings" => _runtime.CaptureSkillSettings(),
                                _ => _runtime.CaptureProtectionSettings(),
                            };
                            await connection
                                .TryWriteAsync(MakeResponse(requestId, command, true, data: snapshot))
                                .ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            Log.Error($"[RSBot.Bridge] {command} snapshot failed: {ex.Message}");
                            await connection
                                .TryWriteAsync(
                                    MakeResponse(
                                        requestId,
                                        command,
                                        false,
                                        error: "Snapshot is temporarily unavailable."
                                    )
                                )
                                .ConfigureAwait(false);
                        }
                        continue;
                    }

                    var isLifecycleCommand = command is "startBot" or "stopBot" or "pauseBot" or "resumeBot";
                    var isConfigurationCommand =
                        command
                        is "createProfile"
                            or "selectProfile"
                            or "prepareProfileDelete"
                            or "deleteProfile"
                            or "selectBotbase"
                            or "setProfileDialogPreference"
                            or "setGeneralSetting"
                            or "setTrainingSetting"
                            or "setSkillSetting"
                            or "setProtectionSetting"
                            or "setLureSetting"
                            or "setTradeSetting"
                            or "setPartySetting"
                            or "commandCenterAction"
                            or "selectTarget"
                            or "moveCharacter"
                            or "castSkill"
                            or "castAttackSkill"
                            or "multiCharacterAction"
                            or "selectMultiCharacterProfile"
                            or "setLureCenter"
                            or "prepareQuestAbandon"
                            or "abandonQuest"
                            or "getPartyMatchingPage"
                            or "joinMatchingParty"
                            or "invitePartyMember"
                            or "preparePartyKick"
                            or "kickPartyMember"
                            or "prepareStatPoint"
                            or "spendStatPoint"
                            or "prepareItemDrop"
                            or "dropItem"
                            or "prepareItemUse"
                            or "useItem"
                            or "prepareItemSell"
                            or "sellItem"
                            or "setQuestTracking"
                            or "setTrainingArea"
                            or "setWalkbackScript"
                            or "setAttackSkills"
                            or "setBuffSkills"
                            or "setPickupSetting"
                            or "setPickupFilter"
                            or "setShoppingFilter"
                            or "setShoppingListEntry"
                            or "setShoppingSetting";
                    var isUiCommand = command is "showWindow" or "hideWindow" or "shutdown" or "leaveParty";
                    var isChatCommand = command is "sendChat" or "prepareGlobalChat" or "sendGlobalChat";
                    var isSessionCommand =
                        command
                        is "getSessionStatus"
                            or "startClient"
                            or "startClientless"
                            or "switchToClientless"
                            or "disconnect"
                            or "showClient"
                            or "hideClient"
                            or "startLogin"
                            or "selectCharacter"
                            or "submitPromptResponse";
                    if (
                        !isLifecycleCommand
                        && !isConfigurationCommand
                        && !isUiCommand
                        && !isSessionCommand
                        && !isChatCommand
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "Unknown command. Use only a documented bridge command."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    var characterName = BridgeProtocol.GetString(root, "characterName");
                    var promptId = BridgeProtocol.GetString(root, "promptId");
                    var promptResponse = BridgeProtocol.GetString(root, "response");
                    var profileName = BridgeProtocol.GetString(root, "profileName");
                    var botbaseName = BridgeProtocol.GetString(root, "botbaseName");
                    var settingName = BridgeProtocol.GetString(root, "setting");
                    var settingValue = BridgeProtocol.GetString(root, "value");
                    var chatType = BridgeProtocol.GetString(root, "chatType");
                    var chatRecipient = BridgeProtocol.GetString(root, "recipient");
                    var chatMessage = BridgeProtocol.GetString(root, "message");
                    if (
                        command == "selectCharacter"
                        && (
                            string.IsNullOrWhiteSpace(characterName)
                            || characterName.Length > 32
                            || characterName.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "characterName is required and must be 1-32 characters."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "submitPromptResponse"
                        && (string.IsNullOrWhiteSpace(promptId) || promptId.Length > 64 || promptId.Any(char.IsControl))
                    )
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "promptId is invalid."))
                            .ConfigureAwait(false);
                        continue;
                    }

                    if (
                        (command is "createProfile" or "selectProfile" or "prepareProfileDelete" or "deleteProfile")
                        && (
                            string.IsNullOrWhiteSpace(profileName)
                            || profileName.Length > 64
                            || profileName.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "profileName is required."))
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "selectBotbase"
                        && (
                            string.IsNullOrWhiteSpace(botbaseName)
                            || botbaseName.Length > 64
                            || botbaseName.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "botbaseName is required."))
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "getPartyMatchingPage"
                        && !byte.TryParse(settingName, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be a page from 0 through 255."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (command == "joinMatchingParty" && !PartyJoinSelectionStore.IsSelectionId(settingName))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be a valid unexpired party selection ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "commandCenterAction"
                        && (
                            settingName is not "start" and not "stop" and not "show" and not "area" and not "buff"
                            || (
                                settingName == "area"
                                && settingValue != null
                                && (
                                    !int.TryParse(
                                        settingValue,
                                        NumberStyles.None,
                                        CultureInfo.InvariantCulture,
                                        out var radius
                                    )
                                    || radius < 5
                                    || radius > 100
                                )
                            )
                            || (settingName != "area" && !string.IsNullOrEmpty(settingValue))
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "Command Center action or value is not on the typed allowlist."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "selectTarget"
                        && (
                            string.IsNullOrWhiteSpace(settingName)
                            || settingName.Length > 32
                            || settingName != settingName.Trim()
                            || settingName.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an exact visible monster name."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "moveCharacter"
                        && (
                            !float.TryParse(
                                settingName,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out var moveX
                            )
                            || !float.TryParse(
                                settingValue,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out var moveY
                            )
                            || !float.IsFinite(moveX)
                            || !float.IsFinite(moveY)
                            || moveX is < 0 or > 1920
                            || moveY is < 0 or > 1920
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "Move offsets must be finite values from 0 through 1920."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "castSkill"
                        && (
                            !uint.TryParse(
                                settingName,
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out var skillId
                            )
                            || skillId == 0
                            || (
                                settingValue != null
                                && !uint.TryParse(settingValue, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "Skill and optional target IDs must be unsigned integers."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "selectMultiCharacterProfile"
                        && (
                            string.IsNullOrWhiteSpace(settingName)
                            || settingName.Length > 32
                            || settingName != settingName.Trim()
                            || settingName.Any(char.IsControl)
                            || string.IsNullOrWhiteSpace(settingValue)
                            || settingValue.Length > 64
                            || settingValue != settingValue.Trim()
                            || settingValue.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an exact managed character and value an existing profile name."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "multiCharacterAction"
                        && (
                            settingName is not "start" and not "stop"
                            || string.IsNullOrWhiteSpace(settingValue)
                            || settingValue.Length > 32
                            || settingValue != settingValue.Trim()
                            || settingValue.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be start or stop and value an exact managed character name."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "deleteProfile"
                        && (
                            settingValue == null
                            || settingValue.Length != 32
                            || settingValue.Any(character => !Uri.IsHexDigit(character))
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "value must be the prepareProfileDelete confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "prepareItemSell" or "sellItem")
                        && (
                            !byte.TryParse(settingName, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                            || (command == "prepareItemSell" && settingValue != null)
                            || (
                                command == "sellItem"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be a current bag slot; execute requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "prepareItemUse" or "useItem")
                        && (
                            !byte.TryParse(settingName, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                            || (command == "prepareItemUse" && settingValue != null)
                            || (
                                command == "useItem"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an inventory slot; execute requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "prepareItemDrop" or "dropItem")
                        && (
                            !byte.TryParse(settingName, NumberStyles.None, CultureInfo.InvariantCulture, out _)
                            || (command == "prepareItemDrop" && settingValue != null)
                            || (
                                command == "dropItem"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an inventory slot; execute requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "prepareStatPoint" or "spendStatPoint")
                        && (
                            settingName is not "strength" and not "intelligence"
                            || (command == "prepareStatPoint" && settingValue != null)
                            || (
                                command == "spendStatPoint"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be strength or intelligence; execute requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "preparePartyKick" or "kickPartyMember")
                        && (
                            string.IsNullOrWhiteSpace(settingName)
                            || settingName.Length > 64
                            || settingName.Any(char.IsControl)
                            || (command == "preparePartyKick" && settingValue != null)
                            || (
                                command == "kickPartyMember"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an exact party member name; execute requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        (command is "prepareQuestAbandon" or "abandonQuest")
                        && (
                            !uint.TryParse(
                                settingName,
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out var questId
                            )
                            || questId == 0
                            || (command == "prepareQuestAbandon" && settingValue != null)
                            || (
                                command == "abandonQuest"
                                && (
                                    settingValue == null
                                    || settingValue.Length != 32
                                    || settingValue.Any(character => !Uri.IsHexDigit(character))
                                )
                            )
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be a positive quest ID; execute also requires the prepare confirmation ID."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "castAttackSkill"
                        && (
                            !uint.TryParse(
                                settingName,
                                NumberStyles.None,
                                CultureInfo.InvariantCulture,
                                out var attackSkillId
                            )
                            || attackSkillId == 0
                            || string.IsNullOrWhiteSpace(settingValue)
                            || settingValue.Length > 32
                            || settingValue != settingValue.Trim()
                            || settingValue.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be a skill ID and value an exact visible monster name."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (
                        command == "invitePartyMember"
                        && (
                            string.IsNullOrWhiteSpace(settingName)
                            || settingName.Length > 64
                            || settingName != settingName.Trim()
                            || settingName.Any(char.IsControl)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting must be an exact visible player name."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (command == "setProfileDialogPreference" && !bool.TryParse(settingValue, out _))
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(requestId, command, false, error: "value must be true or false.")
                            )
                            .ConfigureAwait(false);
                        continue;
                    }
                    if (command is "sendChat" or "prepareGlobalChat" or "sendGlobalChat")
                    {
                        var isGlobalConfirmation = command is "prepareGlobalChat" or "sendGlobalChat";
                        var validChatType = isGlobalConfirmation
                            ? chatType == "Global"
                            : chatType
                                is "All"
                                    or "Private"
                                    or "Party"
                                    or "Guild"
                                    or "Global"
                                    or "Stall"
                                    or "Union"
                                    or "Academy";
                        var validMessage =
                            !string.IsNullOrWhiteSpace(chatMessage)
                            && chatMessage.Length <= 500
                            && !chatMessage.Any(char.IsControl);
                        var validRecipient =
                            chatType == "Private"
                                ? !string.IsNullOrWhiteSpace(chatRecipient)
                                    && chatRecipient.Length <= 32
                                    && chatRecipient.All(character =>
                                        char.IsLetterOrDigit(character) || character == '_'
                                    )
                                : string.IsNullOrEmpty(chatRecipient);
                        var validConfirmation = command switch
                        {
                            "prepareGlobalChat" => settingValue == null,
                            "sendGlobalChat" => settingValue?.Length == 32 && settingValue.All(Uri.IsHexDigit),
                            _ => true,
                        };
                        if (!validChatType || !validMessage || !validRecipient || !validConfirmation)
                        {
                            await connection
                                .TryWriteAsync(
                                    MakeResponse(
                                        requestId,
                                        command,
                                        false,
                                        error: "Chat type, message, recipient, or confirmation is invalid."
                                    )
                                )
                                .ConfigureAwait(false);
                            continue;
                        }
                    }

                    var maximumSettingValueLength = command is "setAttackSkills" or "setBuffSkills" ? 4096 : 128;
                    if (
                        (
                            command
                            is "setGeneralSetting"
                                or "setTrainingSetting"
                                or "setSkillSetting"
                                or "setProtectionSetting"
                                or "setLureSetting"
                                or "setTradeSetting"
                                or "setPartySetting"
                                or "commandCenterAction"
                                or "selectTarget"
                                or "moveCharacter"
                                or "castSkill"
                                or "castAttackSkill"
                                or "multiCharacterAction"
                                or "selectMultiCharacterProfile"
                                or "prepareQuestAbandon"
                                or "abandonQuest"
                                or "setQuestTracking"
                                or "setTrainingArea"
                                or "setWalkbackScript"
                                or "setAttackSkills"
                                or "setBuffSkills"
                                or "setPickupSetting"
                                or "setPickupFilter"
                                or "setShoppingFilter"
                                or "setShoppingListEntry"
                                or "setShoppingSetting"
                        )
                        && (
                            string.IsNullOrWhiteSpace(settingName)
                            || settingName.Length > 64
                            || settingName.Any(char.IsControl)
                            || (
                                settingValue == null
                                && command
                                    is not "commandCenterAction"
                                        and not "castSkill"
                                        and not "selectTarget"
                                        and not "prepareQuestAbandon"
                                        and not "preparePartyKick"
                                        and not "prepareStatPoint"
                                        and not "prepareItemDrop"
                                        and not "prepareItemUse"
                                        and not "prepareItemSell"
                            )
                            || (settingValue?.Length ?? 0) > maximumSettingValueLength
                            || (settingValue?.Any(char.IsControl) ?? false)
                        )
                    )
                    {
                        await connection
                            .TryWriteAsync(
                                MakeResponse(
                                    requestId,
                                    command,
                                    false,
                                    error: "setting and value are required and bounded."
                                )
                            )
                            .ConfigureAwait(false);
                        continue;
                    }

                    var work = new QueuedCommand(
                        command,
                        requestId,
                        connection,
                        characterName,
                        promptId,
                        promptResponse,
                        profileName,
                        botbaseName,
                        settingName,
                        settingValue,
                        chatType,
                        chatRecipient,
                        chatMessage
                    );
                    try
                    {
                        await _commands.Writer.WriteAsync(work, connection.Token).ConfigureAwait(false);
                        var response = await work.Completion.Task.WaitAsync(connection.Token).ConfigureAwait(false);
                        var responseSent = await connection.TryWriteAsync(response).ConfigureAwait(false);
                        if (string.Equals(command, "shutdown", StringComparison.Ordinal))
                            _runtime.OnCommandResponseSent(command, responseSent, _shutdown.Token);
                    }
                    catch (OperationCanceledException) when (connection.Token.IsCancellationRequested)
                    {
                        if (string.Equals(command, "shutdown", StringComparison.Ordinal))
                            _runtime.OnCommandResponseSent(command, sent: false, token: _shutdown.Token);
                    }
                    catch (ChannelClosedException)
                    {
                        await connection
                            .TryWriteAsync(MakeResponse(requestId, command, false, error: "Bridge is shutting down."))
                            .ConfigureAwait(false);
                        break;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (connection.Token.IsCancellationRequested) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        finally
        {
            Volatile.Write(ref _activeConnection, null);
            connection.Stop();
            try
            {
                await Task.WhenAll(writerTask, updateTask).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (TimeoutException) { }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private async Task CommandLoopAsync(CancellationToken token)
    {
        try
        {
            await foreach (var command in _commands.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                if (command.Connection.Token.IsCancellationRequested)
                {
                    command.Completion.TrySetResult(
                        MakeResponse(
                            command.RequestId,
                            command.Command,
                            false,
                            error: "Client disconnected before command execution."
                        )
                    );
                    continue;
                }

                BridgeCommandResult response;
                try
                {
                    if (command.Command is "sendChat" or "prepareGlobalChat" or "sendGlobalChat")
                    {
                        var isActualSend = command.Command is "sendChat" or "sendGlobalChat";
                        response =
                            (!isActualSend || TryAcquireChatSendSlot())
                                ? await _runtime
                                    .ExecuteChatCommandAsync(
                                        command.Command,
                                        command.ChatType,
                                        command.ChatRecipient,
                                        command.ChatMessage,
                                        command.SettingValue,
                                        token
                                    )
                                    .ConfigureAwait(false)
                                : new BridgeCommandResult(
                                    false,
                                    error: "Chat rate limit exceeded; wait before sending again."
                                );
                    }
                    else if (command.Command is "startBot" or "stopBot" or "pauseBot" or "resumeBot")
                        response = await _runtime
                            .ExecuteLifecycleCommandAsync(command.Command, token)
                            .ConfigureAwait(false);
                    else if (
                        command.Command
                        is "createProfile"
                            or "selectProfile"
                            or "prepareProfileDelete"
                            or "deleteProfile"
                            or "selectBotbase"
                            or "setProfileDialogPreference"
                            or "setGeneralSetting"
                            or "setTrainingSetting"
                            or "setSkillSetting"
                            or "setProtectionSetting"
                            or "setLureSetting"
                            or "setTradeSetting"
                            or "setPartySetting"
                            or "commandCenterAction"
                            or "selectTarget"
                            or "moveCharacter"
                            or "castSkill"
                            or "castAttackSkill"
                            or "multiCharacterAction"
                            or "selectMultiCharacterProfile"
                            or "setLureCenter"
                            or "prepareQuestAbandon"
                            or "abandonQuest"
                            or "getPartyMatchingPage"
                            or "joinMatchingParty"
                            or "invitePartyMember"
                            or "preparePartyKick"
                            or "kickPartyMember"
                            or "prepareStatPoint"
                            or "spendStatPoint"
                            or "prepareItemDrop"
                            or "dropItem"
                            or "prepareItemUse"
                            or "useItem"
                            or "prepareItemSell"
                            or "sellItem"
                            or "setQuestTracking"
                            or "setTrainingArea"
                            or "setWalkbackScript"
                            or "setAttackSkills"
                            or "setBuffSkills"
                            or "setPickupSetting"
                            or "setPickupFilter"
                            or "setShoppingFilter"
                            or "setShoppingListEntry"
                            or "setShoppingSetting"
                    )
                        response = await _runtime
                            .ExecuteConfigurationCommandAsync(
                                command.Command,
                                command.ProfileName,
                                command.BotbaseName,
                                command.SettingName,
                                command.SettingValue,
                                token
                            )
                            .ConfigureAwait(false);
                    else if (command.Command is "showWindow" or "hideWindow" or "shutdown" or "leaveParty")
                        response = await _runtime.ExecuteUiCommandAsync(command.Command, token).ConfigureAwait(false);
                    else if (command.Command == "submitPromptResponse")
                        response = _runtime.SubmitPromptResponse(command.PromptId, command.PromptResponse);
                    else
                        response = await _runtime
                            .ExecuteSessionCommandAsync(command.Command, command.CharacterName, token)
                            .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    response =
                        command.Command == "sendChat"
                            ? new BridgeCommandResult(false, error: "Chat could not be sent.")
                            : new BridgeCommandResult(false, error: $"Command failed: {ex.Message}");
                }

                command.Completion.TrySetResult(
                    MakeResponse(
                        command.RequestId,
                        command.Command,
                        response.Success,
                        error: response.Error,
                        warning: response.Warning,
                        data: response.Data
                    )
                );
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private bool TokenMatches(string candidate)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(_token);
        var candidateBytes = Encoding.UTF8.GetBytes(candidate ?? string.Empty);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, candidateBytes);
    }

    private static string LimitField(string value) => value != null && value.Length <= 64 ? value : null;

    private static BridgeWireResponse MakeResponse(
        string requestId,
        string command,
        bool success,
        string error = null,
        string warning = null,
        object data = null
    ) => new(requestId, command, success, error, warning, data);

    private static async Task<bool> TryWriteAsync(
        Stream stream,
        SemaphoreSlim writeLock,
        object message,
        CancellationToken token
    )
    {
        var lockTaken = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await writeLock.WaitAsync(timeout.Token).ConfigureAwait(false);
            lockTaken = true;
            var bytes = BridgeProtocol.SerializeLine(message);
            await stream.WriteAsync(bytes.AsMemory(), timeout.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) { }
        catch (TimeoutException) { }
        catch (IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidDataException) { }
        finally
        {
            if (lockTaken)
                writeLock.Release();
        }

        return false;
    }

    private sealed class BridgeConnection : IDisposable
    {
        private readonly NamedPipeServerStream _pipe;
        private readonly CancellationTokenSource _cancel;
        private readonly CancellationToken _token;
        private readonly SemaphoreSlim _writeLock;
        private readonly IBridgeRuntime _runtime;
        private readonly Channel<object> _events = Channel.CreateBounded<object>(
            new BoundedChannelOptions(128)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
                SingleWriter = false,
            }
        );
        private int _disposed;

        public CancellationToken Token => _token;

        public BridgeConnection(
            NamedPipeServerStream pipe,
            CancellationToken serverToken,
            SemaphoreSlim writeLock,
            IBridgeRuntime runtime
        )
        {
            _pipe = pipe;
            _writeLock = writeLock;
            _runtime = runtime;
            _cancel = CancellationTokenSource.CreateLinkedTokenSource(serverToken);
            _token = _cancel.Token;
        }

        public void QueueSnapshot()
        {
            QueueStatus();
            QueueCharacterStats();
            QueueSessionStatus();
            foreach (var prompt in _runtime.CapturePendingPrompts())
                QueuePrompt(prompt);
        }

        public void QueueStatus()
        {
            TryQueueEvent("status", _runtime.CaptureStatus());
        }

        public void QueueCharacterStats()
        {
            TryQueueEvent("characterStats", _runtime.CaptureCharacterStats());
        }

        public void QueueSessionStatus()
        {
            TryQueueEvent("clientState", _runtime.CaptureSessionStatus());
        }

        public void QueueCharacters(string[] characters)
        {
            TryQueueEvent("characters", new { names = characters ?? Array.Empty<string>() });
        }

        public void QueuePrompt(InteractivePromptDescriptor prompt)
        {
            if (prompt == null)
                return;
            TryQueueEvent(
                "prompt",
                new
                {
                    requestId = prompt.RequestId,
                    kind = prompt.Kind.ToString(),
                    expiresAtUtc = prompt.ExpiresAtUtc,
                }
            );
        }

        public void QueuePromptClosed(string requestId)
        {
            if (!string.IsNullOrWhiteSpace(requestId))
                TryQueueEvent("promptResolved", new { requestId });
        }

        public void QueueLog(string message, LogLevel level)
        {
            var boundedMessage = message ?? string.Empty;
            if (boundedMessage.Length > 8192)
                boundedMessage = boundedMessage[..8192] + " [truncated]";

            TryQueueEvent("log", new { level = level.ToString(), message = boundedMessage });
        }

        public void QueueChatMessage(string message, string sender, RSBot.Core.Objects.ChatType type)
        {
            if (!Enum.IsDefined(type))
                return;

            var boundedMessage = message ?? string.Empty;
            if (boundedMessage.Length > 4096)
                boundedMessage = boundedMessage[..4096];

            var boundedSender = sender ?? string.Empty;
            if (boundedSender.Length > 64)
                boundedSender = boundedSender[..64];

            TryQueueEvent(
                "chatReceived",
                new
                {
                    message = boundedMessage,
                    sender = boundedSender,
                    chatType = type.ToString(),
                }
            );
        }

        public async Task WriteEventsAsync(SemaphoreSlim writeLock)
        {
            try
            {
                await foreach (var message in _events.Reader.ReadAllAsync(Token).ConfigureAwait(false))
                {
                    if (!await BridgeServer.TryWriteAsync(_pipe, writeLock, message, Token).ConfigureAwait(false))
                    {
                        Stop();
                        return;
                    }
                }
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public async Task PeriodicUpdatesAsync()
        {
            try
            {
                while (!Token.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(1), Token).ConfigureAwait(false);
                    QueueSnapshot();
                }
            }
            catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
        }

        public async Task<bool> TryWriteAsync(object message)
        {
            var written = await BridgeServer.TryWriteAsync(_pipe, _writeLock, message, Token).ConfigureAwait(false);
            if (!written)
                Stop();
            return written;
        }

        private void TryQueueEvent(string eventName, object data)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            _events.Writer.TryWrite(
                new
                {
                    version = BridgeProtocol.Version,
                    type = "event",
                    @event = eventName,
                    data,
                }
            );
        }

        public void Stop()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            _cancel.Cancel();
            _events.Writer.TryComplete();
            try
            {
                _pipe.Dispose();
            }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            Stop();
            _cancel.Dispose();
        }
    }

    private sealed class BridgeWireResponse
    {
        public int Version => BridgeProtocol.Version;
        public string Type => "response";
        public string RequestId { get; }
        public string Command { get; }
        public bool Success { get; }
        public string Error { get; }
        public string Warning { get; }
        public object Data { get; }

        public BridgeWireResponse(
            string requestId,
            string command,
            bool success,
            string error,
            string warning,
            object data
        )
        {
            RequestId = requestId;
            Command = command;
            Success = success;
            Error = error;
            Warning = warning;
            Data = data;
        }
    }

    private sealed class QueuedCommand
    {
        public string Command { get; }
        public string RequestId { get; }
        public BridgeConnection Connection { get; }
        public string CharacterName { get; }
        public string PromptId { get; }
        public string PromptResponse { get; }
        public string ProfileName { get; }
        public string BotbaseName { get; }
        public string SettingName { get; }
        public string SettingValue { get; }
        public string ChatType { get; }
        public string ChatRecipient { get; }
        public string ChatMessage { get; }
        public TaskCompletionSource<BridgeWireResponse> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public QueuedCommand(
            string command,
            string requestId,
            BridgeConnection connection,
            string characterName,
            string promptId,
            string promptResponse,
            string profileName,
            string botbaseName,
            string settingName,
            string settingValue,
            string chatType,
            string chatRecipient,
            string chatMessage
        )
        {
            Command = command;
            RequestId = requestId;
            Connection = connection;
            CharacterName = characterName;
            PromptId = promptId;
            PromptResponse = promptResponse;
            ProfileName = profileName;
            BotbaseName = botbaseName;
            SettingName = settingName;
            SettingValue = settingValue;
            ChatType = chatType;
            ChatRecipient = chatRecipient;
            ChatMessage = chatMessage;
        }
    }
}

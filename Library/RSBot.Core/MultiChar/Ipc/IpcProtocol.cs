using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
/// Shared constants for the OasisBot parent-child Named Pipe IPC protocol (v1).
/// </summary>
public static class IpcProtocolConstants
{
    public const int CurrentVersion = 1;
    public const int MaxMessageBytes = 262144;
    public const int DefaultCommandTimeoutMs = 5000;
    public const int DefaultConnectTimeoutMs = 15000;
    public const int DefaultTelemetryIntervalMs = 1000;
    public const int HeartbeatTimeoutMs = 10000;
    public const int LiveDataStaleAfterSeconds = 30;
}

public enum IpcMessageKind
{
    Command,
    Response,
    Telemetry,
    Log,
    Event,
}

public static class IpcCommandTypes
{
    public const string Ping = "ping";
    public const string GetStatus = "get_status";
    public const string StartBot = "start_bot";
    public const string StopBot = "stop_bot";
    public const string PauseBot = "pause_bot";
    public const string ResumeBot = "resume_bot";
    public const string ReloadConfig = "reload_config";
    public const string GetLiveData = "get_live_data";
    public const string GetPartyMatching = "get_party_matching";
    public const string MoveTo = "move_to";
    public const string Shutdown = "shutdown";
    public const string StatusUpdate = "status_update";
    public const string LogEntry = "log_entry";
    public const string Error = "error";
    public const string Ack = "ack";
}

/// <summary>
/// Versioned JSON message envelope exchanged over per-instance Named Pipes.
/// </summary>
public sealed class IpcMessage
{
    public static readonly JsonSerializerSettings SerializerSettings = new()
    {
        Formatting = Formatting.None,
        NullValueHandling = NullValueHandling.Include,
        Converters = { new StringEnumConverter() },
    };

    public int Version { get; set; } = IpcProtocolConstants.CurrentVersion;
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ReplyTo { get; set; }
    public IpcMessageKind Kind { get; set; }
    public string Type { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public JObject Payload { get; set; }

    public static IpcMessage CreateCommand(string type, object payload = null)
    {
        return new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Id = Guid.NewGuid().ToString("N"),
            Kind = IpcMessageKind.Command,
            Type = type ?? string.Empty,
            TimestampUtc = DateTime.UtcNow,
            Payload = payload == null ? null : JObject.FromObject(payload, JsonSerializer.Create(SerializerSettings)),
        };
    }

    public static IpcMessage CreateResponse(string replyTo, string type, object payload)
    {
        return new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Id = Guid.NewGuid().ToString("N"),
            ReplyTo = replyTo,
            Kind = IpcMessageKind.Response,
            Type = type ?? IpcCommandTypes.Ack,
            TimestampUtc = DateTime.UtcNow,
            Payload = payload == null ? null : JObject.FromObject(payload, JsonSerializer.Create(SerializerSettings)),
        };
    }

    public static IpcMessage CreateTelemetry(IpcTelemetryPayload telemetry)
    {
        return new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Id = Guid.NewGuid().ToString("N"),
            Kind = IpcMessageKind.Telemetry,
            Type = IpcCommandTypes.StatusUpdate,
            TimestampUtc = DateTime.UtcNow,
            Payload =
                telemetry == null ? null : JObject.FromObject(telemetry, JsonSerializer.Create(SerializerSettings)),
        };
    }

    public static IpcMessage CreateLog(LogLevel level, string message)
    {
        var payload = new IpcLogPayload { Level = level, Message = message ?? string.Empty };
        return new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Id = Guid.NewGuid().ToString("N"),
            Kind = IpcMessageKind.Log,
            Type = IpcCommandTypes.LogEntry,
            TimestampUtc = DateTime.UtcNow,
            Payload = JObject.FromObject(payload, JsonSerializer.Create(SerializerSettings)),
        };
    }

    public static IpcMessage CreateErrorEvent(string errorMessage)
    {
        var payload = new IpcAckPayload { Success = false, Message = errorMessage ?? "Unknown IPC error." };
        return new IpcMessage
        {
            Version = IpcProtocolConstants.CurrentVersion,
            Id = Guid.NewGuid().ToString("N"),
            Kind = IpcMessageKind.Event,
            Type = IpcCommandTypes.Error,
            TimestampUtc = DateTime.UtcNow,
            Payload = JObject.FromObject(payload, JsonSerializer.Create(SerializerSettings)),
        };
    }

    public T ReadPayload<T>()
        where T : class
    {
        if (Payload == null)
            return null;

        return Payload.ToObject<T>(JsonSerializer.Create(SerializerSettings));
    }

    public string SerializeLine()
    {
        var json = JsonConvert.SerializeObject(this, SerializerSettings);
        var bytes = Encoding.UTF8.GetByteCount(json);
        if (bytes > IpcProtocolConstants.MaxMessageBytes)
            throw new InvalidOperationException($"IPC message exceeds {IpcProtocolConstants.MaxMessageBytes} bytes.");

        return json;
    }

    public static bool TryDeserializeLine(string line, out IpcMessage message, out string error)
    {
        message = null;
        error = null;

        if (string.IsNullOrWhiteSpace(line))
        {
            error = "Empty IPC message.";
            return false;
        }

        if (Encoding.UTF8.GetByteCount(line) > IpcProtocolConstants.MaxMessageBytes)
        {
            error = $"IPC message exceeds max frame size ({IpcProtocolConstants.MaxMessageBytes} bytes).";
            return false;
        }

        try
        {
            var parsed = JsonConvert.DeserializeObject<IpcMessage>(line, SerializerSettings);
            if (!IpcMessageValidator.TryValidate(parsed, out error))
                return false;

            message = parsed;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Malformed IPC JSON: {ex.Message}";
            return false;
        }
    }
}

public static class IpcMessageValidator
{
    public static bool TryValidate(IpcMessage message, out string error)
    {
        error = null;
        if (message == null)
        {
            error = "IPC message is null.";
            return false;
        }

        if (message.Version != IpcProtocolConstants.CurrentVersion)
        {
            error = $"Unsupported IPC protocol version {message.Version}.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(message.Id) || message.Id.Length > 64)
        {
            error = "IPC message ID is missing or invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(message.Type) || message.Type.Length > 64)
        {
            error = "IPC message type is missing or invalid.";
            return false;
        }

        if (!Enum.IsDefined(typeof(IpcMessageKind), message.Kind))
        {
            error = "IPC message kind is invalid.";
            return false;
        }

        if (message.Kind == IpcMessageKind.Response && string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            error = "IPC response is missing ReplyTo correlation ID.";
            return false;
        }

        return true;
    }
}

public sealed class IpcAckPayload
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public IpcTelemetryPayload Telemetry { get; set; }
}

public sealed class IpcSkillInfo
{
    public uint Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string CodeName { get; set; } = string.Empty;
    public byte Level { get; set; }
    public uint MasteryId { get; set; }
    public bool IsPassive { get; set; }
    public bool TargetsEnemy { get; set; }
    public bool TargetsSelf { get; set; }
    public bool TargetsParty { get; set; }

    /// <summary>
    ///     Whether the skill is an attack (reference-data derived on the instance).
    /// </summary>
    public bool IsAttack { get; set; }

    /// <summary>
    ///     Whether the skill is an imbue (reference-data derived on the instance).
    /// </summary>
    public bool IsImbue { get; set; }

    /// <summary>
    ///     Whether the skill counts as low level for the character (needs the live
    ///     character's mastery list, so it can only be computed on the instance).
    /// </summary>
    public bool IsLowLevel { get; set; }

    /// <summary>
    ///     Translated mastery name for grouping the skill book (falls back to empty).
    /// </summary>
    public string MasteryName { get; set; } = string.Empty;

    /// <summary>
    ///     The character's level in the skill's mastery (0 when unknown/not learned).
    /// </summary>
    public byte MasteryLevel { get; set; }

    /// <summary>
    ///     Reference-data icon file name (e.g. "skillicon.ddj") for local media lookup.
    /// </summary>
    public string IconFile { get; set; } = string.Empty;
}

public sealed class IpcItemInfo
{
    public uint ItemId { get; set; }
    public string CodeName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public byte Slot { get; set; }
    public ushort Amount { get; set; }

    /// <summary>
    ///     Reference-data icon file name for local media lookup.
    /// </summary>
    public string IconFile { get; set; } = string.Empty;

    /// <summary>
    ///     Enhancement/opt level of the item (0 when not enhanced).
    /// </summary>
    public byte OptLevel { get; set; }

    /// <summary>
    ///     Whether the item is an equipment piece (reference-data derived).
    /// </summary>
    public bool IsEquip { get; set; }

    /// <summary>
    ///     Localized rarity name for equipment (reference-data derived, empty otherwise).
    /// </summary>
    public string RarityName { get; set; } = string.Empty;
}

/// <summary>
///     A single statistics calculator value captured from an instance session.
/// </summary>
public sealed class IpcStatisticInfo
{
    public string Name { get; set; } = string.Empty;
    public double Value { get; set; }
}

/// <summary>
///     One entry of the server's party matching list.
/// </summary>
public sealed class IpcPartyEntryInfo
{
    public uint Id { get; set; }
    public string Leader { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Race { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public int MemberCount { get; set; }
    public int MinLevel { get; set; }
    public int MaxLevel { get; set; }

    /// <summary>
    ///     Max member count of the party settings (computed on the instance, because the
    ///     settings' own MaxMember derives from packet-only state).
    /// </summary>
    public int MaxMember { get; set; }

    /// <summary>
    ///     Party settings as displayed text (computed on the instance via ToString()).
    /// </summary>
    public string SettingsText { get; set; } = string.Empty;
}

/// <summary>
///     Response payload for the get_party_matching command: one page of the server's
///     party matching list as seen by the instance's live session.
/// </summary>
public sealed class IpcPartyMatchingPayload
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public byte Page { get; set; }
    public byte PageCount { get; set; }
    public int PartyCount { get; set; }
    public System.Collections.Generic.List<IpcPartyEntryInfo> Parties { get; set; } = new();
}

/// <summary>
///     Envelope returned by an instance for the get_party_matching command.
/// </summary>
public sealed class IpcPartyMatchingResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public IpcPartyMatchingPayload Data { get; set; }
}

/// <summary>
/// Map marker categories mirrored from the live spawn render path so the Map tab can filter
/// and draw snapshot entities exactly like it draws this process's own spawns.
/// </summary>
public enum IpcMapEntityKind
{
    Monster,
    Unique,
    Player,
    Npc,
    Cos,
    Party,
    Portal,
}

/// <summary>
/// One nearby entity captured for the Map tab's grid and markers while the dialog edits a
/// character whose live session runs in another process.
/// </summary>
public sealed class IpcMapEntityInfo
{
    public IpcMapEntityKind Kind { get; set; }
    public string Name { get; set; } = string.Empty;
    public string TypeLabel { get; set; } = string.Empty;
    public byte Level { get; set; }
    public ushort RegionId { get; set; }
    public float XOffset { get; set; }
    public float YOffset { get; set; }
    public float ZOffset { get; set; }
}

/// <summary>
/// Target of a map click-to-move forwarded to the edited character's own instance.
/// </summary>
public sealed class IpcMoveToPayload
{
    public ushort RegionId { get; set; }
    public float XOffset { get; set; }
    public float YOffset { get; set; }
    public float ZOffset { get; set; }
}

public sealed class IpcLiveGameDataPayload
{
    public bool HasLiveSession { get; set; }
    public bool ClientConnected { get; set; }
    public string DataSourceMessage { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public ushort RegionId { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float PosZ { get; set; }
    public float PosXOffset { get; set; }
    public float PosYOffset { get; set; }
    public byte RegionSectorX { get; set; }
    public byte RegionSectorY { get; set; }
    public string CurrentAreaName { get; set; } = string.Empty;
    public bool IsDead { get; set; }
    public bool IsTeleporting { get; set; }
    public bool IsPartial { get; set; }
    public bool InventoryTruncated { get; set; }
    public int TotalInventoryCount { get; set; }

    /// <summary>
    ///     Capacity of the normal inventory part in slots (0 when no session).
    /// </summary>
    public int InventoryCapacity { get; set; }

    /// <summary>
    ///     Facing angle of the character for map rendering.
    /// </summary>
    public short Angle { get; set; }

    public System.Collections.Generic.List<string> Warnings { get; set; } = new();
    public System.Collections.Generic.List<IpcSkillInfo> KnownSkills { get; set; } = new();
    public System.Collections.Generic.List<string> PartyMembers { get; set; } = new();
    public System.Collections.Generic.List<IpcItemInfo> InventoryItems { get; set; } = new();

    /// <summary>
    /// Nearby spawns (monsters, players, party, NPCs, COS, portals) captured around the
    /// character for the Map tab while this process has no session of its own.
    /// </summary>
    public System.Collections.Generic.List<IpcMapEntityInfo> MapEntities { get; set; } = new();

    /// <summary>
    ///     Statistics calculator values captured from the instance's session.
    /// </summary>
    public System.Collections.Generic.List<IpcStatisticInfo> Statistics { get; set; } = new();
    public DateTime CapturedAtUtc { get; set; } = DateTime.UtcNow;

    public bool IsStale(int maxAgeSeconds = IpcProtocolConstants.LiveDataStaleAfterSeconds)
    {
        if (CapturedAtUtc == default)
            return true;

        var ageSeconds = (DateTime.UtcNow - CapturedAtUtc).TotalSeconds;
        return ageSeconds > Math.Max(1, maxAgeSeconds);
    }
}

public sealed class IpcLiveDataResponse
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public IpcLiveGameDataPayload Data { get; set; }
}

public sealed class IpcLogPayload
{
    public LogLevel Level { get; set; }
    public string Message { get; set; } = string.Empty;
}

public sealed class IpcTelemetryPayload
{
    public bool ProcessRunning { get; set; }
    public bool BotInitialized { get; set; }
    public bool ClientConnected { get; set; }
    public bool CharacterLoggedIn { get; set; }
    public bool BotRunning { get; set; }
    public bool BotPaused { get; set; }
    public bool BotDisconnected { get; set; }
    public BotHealthStage Stage { get; set; }
    public BotInstanceStatus Status { get; set; }
    public string CharacterName { get; set; } = string.Empty;
    public string ServerName { get; set; } = string.Empty;
    public string BotbaseName { get; set; } = string.Empty;
    public string ActivityState { get; set; } = string.Empty;
    public string AreaName { get; set; } = string.Empty;
    public int Level { get; set; }
    public int Health { get; set; }
    public int MaxHealth { get; set; }
    public int Mana { get; set; }
    public int MaxMana { get; set; }
    public int ProcessId { get; set; }
    public long MemoryBytes { get; set; }
    public ushort RegionId { get; set; }
    public float PosX { get; set; }
    public float PosY { get; set; }
    public float PosZ { get; set; }
    public bool IsDead { get; set; }
    public bool IsTeleporting { get; set; }
    public string LastError { get; set; } = string.Empty;
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;

    public static BotHealthStage ComputeStage(
        bool processRunning,
        bool botInitialized,
        bool clientConnected,
        bool characterLoggedIn,
        bool botRunning,
        bool botPaused,
        bool botDisconnected,
        string lastError
    )
    {
        if (!string.IsNullOrWhiteSpace(lastError) && !botRunning)
            return BotHealthStage.Error;

        if (!processRunning)
            return BotHealthStage.Stopped;

        if (botDisconnected)
            return BotHealthStage.Disconnected;

        if (botRunning && botPaused)
            return BotHealthStage.Paused;

        if (botRunning && characterLoggedIn)
            return BotHealthStage.Hunting;

        if (characterLoggedIn)
            return BotHealthStage.LoggedIn;

        if (clientConnected)
            return BotHealthStage.ClientConnected;

        if (botInitialized)
            return BotHealthStage.BotInitialized;

        return BotHealthStage.ProcessRunning;
    }

    public static BotInstanceStatus ComputeStatus(BotHealthStage stage)
    {
        switch (stage)
        {
            case BotHealthStage.Hunting:
                return BotInstanceStatus.Running;
            case BotHealthStage.Paused:
                return BotInstanceStatus.Paused;
            case BotHealthStage.Disconnected:
                return BotInstanceStatus.Disconnected;
            case BotHealthStage.Error:
                return BotInstanceStatus.Error;
            case BotHealthStage.Starting:
                return BotInstanceStatus.Starting;
            case BotHealthStage.ProcessRunning:
            case BotHealthStage.BotInitialized:
            case BotHealthStage.ClientConnected:
            case BotHealthStage.LoggedIn:
                return BotInstanceStatus.Running;
            default:
                return BotInstanceStatus.Stopped;
        }
    }
}

public static class IpcPipeName
{
    public static string Create(string instanceId)
    {
        var safe = SanitizeSegment(instanceId);
        var nonce = Guid.NewGuid().ToString("N")[..12];
        return $"oasisbot-ipc-{safe}-{nonce}";
    }

    public static bool IsValid(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName) || pipeName.Length > 120)
            return false;

        if (pipeName.Contains(Path.DirectorySeparatorChar) || pipeName.Contains(Path.AltDirectorySeparatorChar))
            return false;

        if (pipeName.Contains(".."))
            return false;

        foreach (var ch in pipeName)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
                return false;
        }

        return true;
    }

    private static string SanitizeSegment(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "inst";

        var sb = new StringBuilder(Math.Min(value.Length, 24));
        foreach (var ch in value)
        {
            if (sb.Length >= 24)
                break;

            if (char.IsLetterOrDigit(ch) || ch is '-' or '_')
                sb.Append(ch);
        }

        return sb.Length == 0 ? "inst" : sb.ToString();
    }
}

/// <summary>
/// Chunked async line reader enforcing a strict character bound without per-byte async overhead.
/// </summary>
internal sealed class BufferedLineReader
{
    private readonly StreamReader _reader;
    private readonly int _maxChars;
    private readonly char[] _buffer = new char[1024];
    private int _offset;
    private int _count;

    public BufferedLineReader(StreamReader reader, int maxChars)
    {
        _reader = reader;
        _maxChars = maxChars;
    }

    public async System.Threading.Tasks.Task<string> ReadLineAsync(System.Threading.CancellationToken token)
    {
        var sb = new StringBuilder(256);

        while (true)
        {
            if (_offset >= _count)
            {
                _offset = 0;
                _count = await _reader.ReadAsync(_buffer.AsMemory(0, _buffer.Length), token).ConfigureAwait(false);
                if (_count == 0)
                    return sb.Length > 0 ? sb.ToString() : null;
            }

            while (_offset < _count)
            {
                var ch = _buffer[_offset++];
                if (ch == '\n')
                    return sb.ToString();

                if (ch == '\r')
                    continue;

                if (sb.Length >= _maxChars)
                    throw new InvalidDataException($"IPC line exceeded {_maxChars} characters.");

                sb.Append(ch);
            }
        }
    }
}

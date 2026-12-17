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
    public const int MaxMessageBytes = 65536;
    public const int DefaultCommandTimeoutMs = 5000;
    public const int DefaultConnectTimeoutMs = 15000;
    public const int DefaultTelemetryIntervalMs = 1000;
    public const int HeartbeatTimeoutMs = 10000;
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

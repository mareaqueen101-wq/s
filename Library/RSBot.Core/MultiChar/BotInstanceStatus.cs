using System;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Runtime lifecycle state for a managed OasisBot character instance.
/// </summary>
public enum BotInstanceStatus
{
    Stopped,
    Starting,
    Running,
    Pausing,
    Paused,
    Stopping,
    Restarting,
    Error,
    Disconnected,
}

/// <summary>
/// Granular runtime health stage distinguishing an active OS process from a functioning bot.
/// </summary>
public enum BotHealthStage
{
    Stopped,
    Starting,
    ProcessRunning,
    BotInitialized,
    ClientConnected,
    LoggedIn,
    Hunting,
    Paused,
    Disconnected,
    Error,
}

/// <summary>
/// Execution mode used to run a managed character instance.
/// </summary>
public enum BotLaunchMode
{
    /// <summary>
    /// Attaches to the bot runtime hosted inside the current OasisBot process.
    /// Supports live vitals, area telemetry, and pause/resume.
    /// </summary>
    AttachCurrent,

    /// <summary>
    /// Launches a headless OasisBot.exe child process with IPC, then starts a separate game client.
    /// </summary>
    Headless,

    /// <summary>
    /// Launches an isolated OasisBot.exe child process with clientless launch arguments and IPC.
    /// </summary>
    Clientless,

    /// <summary>
    /// Launches an isolated OasisBot.exe child process configured to launch a game client with IPC.
    /// </summary>
    Client,
}

/// <summary>
/// Point-in-time telemetry returned by an <see cref="IBotInstanceRuntime" /> poll.
/// </summary>
public sealed class BotRuntimePollResult
{
    public BotInstanceStatus Status { get; init; }
    public BotHealthStage Stage { get; init; }
    public bool ProcessRunning { get; init; }
    public bool BotInitialized { get; init; }
    public bool ClientConnected { get; init; }
    public bool CharacterLoggedIn { get; init; }
    public bool BotRunning { get; init; }
    public bool BotPaused { get; init; }
    public bool IpcConnected { get; init; }
    public string IpcStatus { get; init; } = "N/A";
    public DateTime? LastHeartbeatUtc { get; init; }
    public int ProcessId { get; init; }
    public long MemoryBytes { get; init; }
    public double IpcLatencyMs { get; init; }
    public ushort RegionId { get; init; }
    public float PosX { get; init; }
    public float PosY { get; init; }
    public float PosZ { get; init; }
    public bool IsDead { get; init; }
    public bool IsTeleporting { get; init; }
    public string ActivityState { get; init; } = string.Empty;
    public string AreaName { get; init; } = string.Empty;
    public int Level { get; init; }
    public int Health { get; init; }
    public int MaxHealth { get; init; }
    public int Mana { get; init; }
    public int MaxMana { get; init; }

    /// <summary>
    /// Server reported by the live session/telemetry, when known. Used to self-heal profile
    /// server metadata so legacy configuration sync targets the file the bot actually loads.
    /// </summary>
    public string ServerName { get; init; } = string.Empty;

    /// <summary>
    /// Character reported by the live session/telemetry, when known. Server corrections are only
    /// applied when this matches the profile's character name.
    /// </summary>
    public string CharacterName { get; init; } = string.Empty;

    public string ErrorMessage { get; init; } = string.Empty;
}

/// <summary>
/// Immutable, UI-safe snapshot of a managed character instance.
/// </summary>
public sealed class BotRuntimeSnapshot
{
    public string InstanceId { get; init; } = string.Empty;
    public string CharacterName { get; init; } = string.Empty;
    public string ServerName { get; init; } = string.Empty;
    public string ProfileName { get; init; } = string.Empty;
    public string AccountName { get; init; } = string.Empty;
    public string BotbaseName { get; init; } = string.Empty;
    public BotLaunchMode LaunchMode { get; init; }
    public BotInstanceStatus Status { get; init; }
    public BotHealthStage Stage { get; init; }
    public bool ProcessRunning { get; init; }
    public bool BotInitialized { get; init; }
    public bool ClientConnected { get; init; }
    public bool CharacterLoggedIn { get; init; }
    public bool BotRunning { get; init; }
    public bool BotPaused { get; init; }
    public bool IpcConnected { get; init; }
    public string IpcStatus { get; init; } = "N/A";
    public DateTime? LastHeartbeatUtc { get; init; }
    public int RestartAttempts { get; init; }
    public int ProcessId { get; init; }
    public long MemoryBytes { get; init; }
    public double IpcLatencyMs { get; init; }
    public ushort RegionId { get; init; }
    public float PosX { get; init; }
    public float PosY { get; init; }
    public float PosZ { get; init; }
    public bool IsDead { get; init; }
    public bool IsTeleporting { get; init; }
    public string ActivityState { get; init; } = string.Empty;
    public string AreaName { get; init; } = string.Empty;
    public int Level { get; init; }
    public int Health { get; init; }
    public int MaxHealth { get; init; }
    public int Mana { get; init; }
    public int MaxMana { get; init; }
    public DateTime? StartedAtUtc { get; init; }
    public TimeSpan Uptime { get; init; }
    public string LastError { get; init; } = string.Empty;
    public DateTime LastUpdatedUtc { get; init; }
    public bool IsCurrentProcess { get; init; }
    public bool SupportsPause { get; init; }
    public int LogCount { get; init; }
}

/// <summary>
/// Aggregate status counters for the Bot Manager header and monitoring surfaces.
/// </summary>
public sealed class BotManagerSummary
{
    public int TotalCount { get; init; }
    public int RunningCount { get; init; }
    public int HuntingCount { get; init; }
    public int PausedCount { get; init; }
    public int ErrorCount { get; init; }
    public int DisconnectedCount { get; init; }
    public int StoppedCount { get; init; }
    public int ActiveCount { get; init; }
    public int IpcConnectedCount { get; init; }
    public int MaxConcurrentInstances { get; init; }
    public long TotalMemoryBytes { get; init; }
    public double AvgIpcLatencyMs { get; init; }
}

/// <summary>
/// Outcome of an individual or batch instance lifecycle operation.
/// </summary>
public sealed class BotOperationResult
{
    public bool Success { get; init; }
    public string InstanceId { get; init; } = string.Empty;
    public string CharacterName { get; init; } = string.Empty;
    public BotInstanceStatus Status { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;

    public static BotOperationResult Ok(string instanceId, string characterName, BotInstanceStatus status) =>
        new()
        {
            Success = true,
            InstanceId = instanceId ?? string.Empty,
            CharacterName = characterName ?? string.Empty,
            Status = status,
        };

    public static BotOperationResult Fail(
        string instanceId,
        string characterName,
        BotInstanceStatus status,
        string errorMessage
    ) =>
        new()
        {
            Success = false,
            InstanceId = instanceId ?? string.Empty,
            CharacterName = characterName ?? string.Empty,
            Status = status,
            ErrorMessage = errorMessage ?? "Unknown error.",
        };
}

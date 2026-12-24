using System;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Abstraction over a character's execution runtime so <see cref="BotManager" />
/// supports local in-process control, IPC-enabled isolated child processes, and test doubles.
/// </summary>
public interface IBotInstanceRuntime : IDisposable
{
    /// <summary>
    /// True when this runtime drives the bot inside the current OasisBot process.
    /// </summary>
    bool IsCurrentProcess { get; }

    /// <summary>
    /// True when the runtime currently supports pausing and resuming without stopping.
    /// </summary>
    bool SupportsPause { get; }

    /// <summary>
    /// Raised when the runtime produces a character-scoped log line.
    /// </summary>
    event Action<string, LogLevel> LogEmitted;

    Task StartAsync(CharacterProfile profile, CharacterConfiguration configuration, CancellationToken token);
    Task StopAsync(CancellationToken token);
    Task PauseAsync(CancellationToken token);
    Task ResumeAsync(CancellationToken token);
    BotRuntimePollResult PollStatus();

    /// <summary>
    /// Instructs the runtime to reload its persisted character configuration.
    /// </summary>
    Task<BotOperationResult> ReloadConfigAsync(CancellationToken token) =>
        Task.FromResult(
            BotOperationResult.Fail(string.Empty, string.Empty, BotInstanceStatus.Stopped, "Config reload unsupported.")
        );

    /// <summary>
    /// Requests a live game-data snapshot (learned skills, position, party members, inventory).
    /// Returns an honest offline payload when no game session is active.
    /// </summary>
    Task<Ipc.IpcLiveGameDataPayload> GetLiveGameDataAsync(CancellationToken token) =>
        Task.FromResult(
            new Ipc.IpcLiveGameDataPayload
            {
                HasLiveSession = false,
                DataSourceMessage = "Live game data query is not supported by this runtime.",
            }
        );

    /// <summary>
    /// Requests one page of the party matching list from the runtime's live session.
    /// Returns an honest failure payload when the query is not supported.
    /// </summary>
    Task<Ipc.IpcPartyMatchingPayload> RequestPartyMatchingListAsync(byte page, CancellationToken token) =>
        Task.FromResult(
            new Ipc.IpcPartyMatchingPayload
            {
                Success = false,
                Message = "Party matching query is not supported by this runtime.",
            }
        );

    /// <summary>
    /// Moves the runtime's live character to a map position (click-to-move from the Configure
    /// Character dialog). Returns an honest failure when the move is not supported.
    /// </summary>
    Task<Ipc.IpcAckPayload> MoveToAsync(Ipc.IpcMoveToPayload target, CancellationToken token) =>
        Task.FromResult(
            new Ipc.IpcAckPayload { Success = false, Message = "Move-to is not supported by this runtime." }
        );
}

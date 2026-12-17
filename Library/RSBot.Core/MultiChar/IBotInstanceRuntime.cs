using System;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Abstraction over a character's execution runtime so <see cref="BotManager" />
/// supports local in-process control, isolated child processes, and test doubles.
/// </summary>
public interface IBotInstanceRuntime : IDisposable
{
    /// <summary>
    /// True when this runtime drives the bot inside the current OasisBot process.
    /// </summary>
    bool IsCurrentProcess { get; }

    /// <summary>
    /// True when the runtime supports pausing and resuming without stopping.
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
}

namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
///     Holds the most recent live game-data snapshot so views can resolve game-dependent
///     state (skill names, positions, ...) without fabricating data. Null when no live
///     session snapshot has been published.
/// </summary>
public static class LiveDataHub
{
    /// <summary>
    ///     Gets or sets the latest published payload, or null when no live session is available.
    /// </summary>
    public static IpcLiveGameDataPayload Current { get; set; }
}

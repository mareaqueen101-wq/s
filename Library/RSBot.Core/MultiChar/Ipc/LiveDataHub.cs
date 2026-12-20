namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
///     Holds the most recent live game-data snapshot published by the Configure Character
///     dialog so hosted original views can resolve game-dependent state (skill names, the
///     configured character's current position, ...) without fabricating data. The dialog
///     publishes after every successful live query and clears the snapshot when it closes.
/// </summary>
public static class LiveDataHub
{
    /// <summary>
    ///     Gets or sets the latest published payload, or null when no live session is available.
    /// </summary>
    public static IpcLiveGameDataPayload Current { get; set; }
}

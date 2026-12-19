namespace RSBot.Core.MultiChar;

/// <summary>
/// Outcome of a Bot Manager configuration save: whether persistence succeeded and whether the
/// updated settings were pushed to the live session or to a running remote instance, so the UI
/// can report the real state instead of assuming success.
/// </summary>
public sealed class CharacterConfigSaveOutcome
{
    public bool Success { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public bool AppliedToLiveSession { get; init; }
    public bool ReloadAttempted { get; init; }
    public bool ReloadSucceeded { get; init; }
    public BotInstanceStatus Status { get; init; }
}

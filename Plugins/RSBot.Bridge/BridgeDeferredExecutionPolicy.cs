namespace RSBot.Bridge;

internal static class BridgeDeferredExecutionPolicy
{
    internal static bool IsDeferredBotbase(string? botbaseName) =>
        botbaseName is "RSBot.Alchemy" or "RSBot.Lure" or "RSBot.Trade";
}

namespace RSBot.Training.Bundle.Buff;

/// <summary>
///     Decides whether buffs may be cast right now. Buffs are blocked while untouchable. While the bot is in an action,
///     buffs are blocked unless "cast buffs between attacks" is enabled.
/// </summary>
internal static class BuffCastRules
{
    /// <summary>
    ///     Whether buffs may be cast this tick.
    /// </summary>
    /// <param name="untouchable">Whether the player is untouchable.</param>
    /// <param name="inAction">Whether the player is in an action (for example, an attack).</param>
    /// <param name="buffBetweenAttacks">Whether buffs may be cast between attacks.</param>
    public static bool MayCast(bool untouchable, bool inAction, bool buffBetweenAttacks)
    {
        if (untouchable)
            return false;

        return !inAction || buffBetweenAttacks;
    }
}

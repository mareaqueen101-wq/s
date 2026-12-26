namespace RSBot.Training.Bundle.Berzerk;

/// <summary>
///     Decides whether the bot should request berserk entry. The inputs are read by <see cref="BerzerkBundle" />,
///     so the decision can be tested without a live player.
/// </summary>
internal static class BerzerkEntryRules
{
    /// <summary>
    ///     Whether berserk entry should be requested this tick.
    /// </summary>
    /// <param name="config">The berserk configuration.</param>
    /// <param name="canEnterBerzerk">Whether the character has full berserk points and is not in Hwan.</param>
    /// <param name="hasActiveVehicle">Whether a vehicle is active.</param>
    /// <param name="inCombat">Whether a living monster is the selected target.</param>
    /// <param name="surroundingMonsterCount">The number of monsters attacking the player within range.</param>
    /// <param name="selectedMonsterWantsBerserk">Whether the selected monster's rarity is on the berserk list.</param>
    /// <param name="selectedMonsterIsAvoided">Whether the selected monster's rarity is on the avoidance list.</param>
    public static bool ShouldRequestEntry(
        BerzerkConfig config,
        bool canEnterBerzerk,
        bool hasActiveVehicle,
        bool inCombat,
        int surroundingMonsterCount,
        bool selectedMonsterWantsBerserk,
        bool selectedMonsterIsAvoided
    )
    {
        if (!canEnterBerzerk || hasActiveVehicle)
            return false;

        // Full points only count while fighting. A full bar between fights does not enter berserk.
        if (config.WhenFull && inCombat)
            return true;

        if (config.SurroundedByMonsters && surroundingMonsterCount >= config.SurroundingMonsterAmount)
            return true;

        if (config.WhenTargetSpecificRartiyMonster && selectedMonsterWantsBerserk)
            return true;

        return config.BeeingAttackedByAwareMonster && selectedMonsterIsAvoided;
    }
}

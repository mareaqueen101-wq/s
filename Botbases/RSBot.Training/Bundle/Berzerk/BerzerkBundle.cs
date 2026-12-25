using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;

namespace RSBot.Training.Bundle.Berzerk;

internal class BerzerkBundle : IBundle
{
    /// <summary>
    ///     Gets or sets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public BerzerkConfig Config { get; set; }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    /// <exception cref="System.NotImplementedException"></exception>
    public void Invoke()
    {
        if (!Game.Player.CanEnterBerzerk || Game.Player.HasActiveVehicle)
            return;

        if (Config.WhenFull && IsInCombat())
        {
            Game.Player.EnterBerzerkMode();

            return;
        }

        if (Config.SurroundedByMonsters)
        {
            var mobAmount = SpawnManager.Count<SpawnedMonster>(m => m.AttackingPlayer && m.DistanceToPlayer < 20);
            if (mobAmount >= Config.SurroundingMonsterAmount)
            {
                Game.Player.EnterBerzerkMode();
                return;
            }
        }

        if (Config.WhenTargetSpecificRartiyMonster)
        {
            if (Game.SelectedEntity is SpawnedMonster e && Bundles.Avoidance.UseBerserkOnMonster(e.Rarity))
            {
                Game.Player.EnterBerzerkMode();
                return;
            }
        }

        if (!Config.BeeingAttackedByAwareMonster)
            return;

        if (Game.SelectedEntity is not SpawnedMonster entity)
            return;

        if (Bundles.Avoidance.AvoidMonster(entity.Rarity))
            Game.Player.EnterBerzerkMode();
    }

    /// <summary>
    ///     Whether the character is currently fighting, i.e. a living monster is the selected target.
    ///     <see cref="Player.InCombat" /> is only set at login, and <c>SpawnedBionic.AttackingPlayer</c>
    ///     expires after a few seconds, so neither is a reliable combat signal on its own.
    /// </summary>
    /// <returns><c>true</c> if a living monster is selected; otherwise, <c>false</c>.</returns>
    private static bool IsInCombat()
    {
        return Game.SelectedEntity is SpawnedMonster monster && monster.State.LifeState == LifeState.Alive;
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new BerzerkConfig
        {
            WhenFull = PlayerConfig.Profile.Training.BerserkWhenFull,
            BeeingAttackedByAwareMonster = PlayerConfig.Profile.Training.BerserkAvoidance,
            SurroundedByMonsters = PlayerConfig.Profile.Training.BerserkOnMonsterAmount,
            SurroundingMonsterAmount = PlayerConfig.Profile.Training.MinBerserkMonsterAmount,
            WhenTargetSpecificRartiyMonster = PlayerConfig.Profile.Training.BerserkOnMonsterRarity,
        };
    }

    public void Stop()
    {
        //Nothing to do
    }
}

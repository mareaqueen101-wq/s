using System;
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

    // Limits berserk entry requests to one per cooldown, so an unanswered request cannot stall or flood the bot loop.
    private readonly BerzerkRequestGate _entryGate = new(() => Environment.TickCount64);

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    /// <exception cref="System.NotImplementedException"></exception>
    public void Invoke()
    {
        if (!Game.Player.CanEnterBerzerk || Game.Player.HasActiveVehicle)
            return;

        var selected = Game.SelectedEntity as SpawnedMonster;
        var surrounding = Config.SurroundedByMonsters
            ? SpawnManager.Count<SpawnedMonster>(m => m.AttackingPlayer && m.DistanceToPlayer < 20)
            : 0;
        var wantsBerserk =
            Config.WhenTargetSpecificRartiyMonster
            && selected != null
            && Bundles.Avoidance.UseBerserkOnMonster(selected.Rarity);
        var avoided =
            Config.BeeingAttackedByAwareMonster && selected != null && Bundles.Avoidance.AvoidMonster(selected.Rarity);

        var enter = BerzerkEntryRules.ShouldRequestEntry(
            Config,
            Game.Player.CanEnterBerzerk,
            Game.Player.HasActiveVehicle,
            IsInCombat(),
            surrounding,
            wantsBerserk,
            avoided
        );
        if (enter)
            RequestBerzerkMode();
    }

    /// <summary>
    ///     Requests berserk mode through the cooldown gate. It never waits for the server reply.
    /// </summary>
    private void RequestBerzerkMode()
    {
        _entryGate.TryRequest(() => Game.Player.EnterBerzerkModeAsync());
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

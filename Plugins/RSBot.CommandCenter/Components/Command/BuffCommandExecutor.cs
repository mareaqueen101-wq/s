using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Objects;

namespace RSBot.CommandCenter.Components.Command;

internal class BuffCommandExecutor : ICommandExecutorWithArgs
{
    public string CommandName => "buff";
    public string CommandDescription => "Casts all ready configured buff skills";
    public IReadOnlyList<string> Aliases => new[] { "buffs" };
    public string Usage => "buff";
    public bool RequiresGameReady => true;

    public bool Execute(bool silent = false) => Execute(Array.Empty<string>(), silent).Succeeded;

    public CommandResult Execute(IReadOnlyList<string> args, bool silent = false)
    {
        if (args != null && args.Count > 0)
            return CommandResult.InvalidArgs(
                $"Command '{CommandName}' does not accept arguments. Usage: {Usage}",
                CommandName
            );

        var player = Game.Player;
        if (!Game.Ready || player?.State == null)
            return CommandResult.Blocked("Player is not loaded in game.", CommandName);

        if (player.State.LifeState != LifeState.Alive)
            return CommandResult.Blocked("Cannot cast buffs while dead.", CommandName);

        if (player.HasActiveVehicle)
            return CommandResult.Blocked("Cannot cast buffs while mounted on a vehicle.", CommandName);

        if (player.Exchanging)
            return CommandResult.Blocked("Cannot cast buffs while exchanging.", CommandName);

        if (player.Untouchable)
            return CommandResult.Blocked("Cannot cast buffs while untouchable/teleporting.", CommandName);

        if (player.State.ScrollState != ScrollState.Cancel)
            return CommandResult.Blocked("Cannot cast buffs while using a return scroll.", CommandName);

        var configuredBuffs = SkillManager.Buffs;
        if (configuredBuffs == null || configuredBuffs.Count == 0)
            return CommandResult.NoOp("No buffs are configured.", CommandName);

        var readyBuffs = configuredBuffs
            .Where(p => p != null && !player.State.HasActiveBuff(p, out _) && p.CanBeCasted)
            .ToList();

        if (readyBuffs.Count == 0)
            return CommandResult.NoOp("All configured buffs are already active or on cooldown.", CommandName);

        if (!silent)
            Game.ShowNotification($"[RSBot] Casting {readyBuffs.Count} buff(s)...");

        Log.Status("Buffing");
        var castCount = 0;

        foreach (var buff in readyBuffs)
        {
            if (player.State.LifeState != LifeState.Alive || player.HasActiveVehicle || player.Exchanging)
                break;

            if (player.State.HasActiveBuff(buff, out _) && !buff.HasCooldown)
                continue;

            buff.Cast(buff: true);
            castCount++;
        }

        if (castCount == 0)
            return CommandResult.Blocked("Buff casting interrupted by game state change.", CommandName);

        return CommandResult.Ok($"Requested {castCount} buff cast(s).", CommandName);
    }
}

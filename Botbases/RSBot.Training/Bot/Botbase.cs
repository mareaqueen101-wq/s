using System;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Training.Bundle;
using RSBot.Training.Bundle.Loop;

namespace RSBot.Training.Bot;

internal class Botbase
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Botbase" /> class.
    /// </summary>
    public Botbase()
    {
        EventManager.SubscribeEvent("OnSetTrainingArea", Reload);
    }

    /// <summary>
    ///     Gets the assistant bot state machine used when AssistantModeEnabled is active.
    /// </summary>
    public AssistantBot Assistant { get; } = new();

    private readonly SettleDeadline _vehicleSettle = new();

    /// <summary>
    ///     Gets the dynamic navigator used to steer toward the training area without generated scripts.
    /// </summary>
    public DynamicNavigator Navigator { get; } = new();

    /// <summary>
    ///     Gets the area.
    /// </summary>
    /// <value>
    ///     The area.
    /// </value>
    public Area Area { get; private set; }

    /// <summary>
    ///     Reloads this instance by re-reading the configuration.
    /// </summary>
    public void Reload()
    {
        var currentArea = PlayerConfig.Profile.Training.Areas.Find(p => p.IsActive);

        if (currentArea == null)
        {
            Log.Error("[Botbase] No active training area found!");
            return;
        }

        Area = new Area
        {
            Name = currentArea.Name,
            Position = new Position(currentArea.Region, currentArea.X, currentArea.Y, currentArea.Z),
            Radius = Math.Clamp(currentArea.Radius, 5, 100),
        };
    }

    /// <summary>
    ///     Returns whether the speed drug is enabled in the given loop configuration.
    /// </summary>
    /// <summary>
    ///     Releases the dismount hold. Called when the bot stops (PERF-02).
    /// </summary>
    public void ClearVehicleSettle() => _vehicleSettle.Clear();

    internal static bool ShouldUseSpeedDrug(LoopConfig config)
    {
        return config?.UseSpeedDrug == true;
    }

    /// <summary>
    ///     Ticks this instance.
    /// </summary>
    public void Tick()
    {
        if (!Kernel.Bot.Running)
            return;

        var keepMount =
            PlayerConfig.Profile.Training.AssistantModeEnabled
            && Assistant.IsNavigating
            && Bundles.Loop.Config?.UseVehicle == true;

        //Dismount once; hold the dependent actions below until it settles, without blocking the tick (PERF-02)
        if (Game.Player.HasActiveVehicle && !keepMount && !_vehicleSettle.IsPending())
        {
            Game.Player.Vehicle.Dismount();
            _vehicleSettle.Start(SettleDeadline.VehicleMilliseconds);
        }

        var vehicleSettling = _vehicleSettle.IsPending();

        //Wait for the pickup manager to finish
        if (PickupManager.RunningPlayerPickup)
            return;

        if (
            ShouldUseSpeedDrug(Bundles.Loop.Config)
            && Game.Player.State.ActiveBuffs.FindIndex(p => p.Record.Params.Contains(1752396901)) < 0
        )
        {
            var item = Game.Player.Inventory.GetItem(
                new TypeIdFilter(3, 3, 13, 1),
                p => p.Record.Desc1.Contains("_SPEED_")
            );
            item?.Use();
        }

        if (PlayerConfig.Profile.Training.AssistantModeEnabled)
        {
            Bundles.Protection.Invoke();
            if (!vehicleSettling)
                Bundles.Resurrect.Invoke();
            Bundles.Buff.Invoke();
            Bundles.PartyBuff.Invoke();
            if (!vehicleSettling)
                Assistant.Tick();
            return;
        }

        var noAttack = PlayerConfig.Profile.Skills.DoNotAttack;

        //Check for protection
        Bundles.Protection.Invoke();

        //Resurrect party members if needed (moves, so it waits for the dismount)
        if (!vehicleSettling)
            Bundles.Resurrect.Invoke();

        //Cast buffs
        Bundles.Buff.Invoke();

        // Buff the configured party members if needed
        Bundles.PartyBuff.Invoke();

        //Loot items (moves, so it waits for the dismount)
        if (!vehicleSettling)
            Bundles.Loot.Invoke();

        //Select next target
        if (!noAttack && !vehicleSettling)
            Bundles.Target.Invoke();

        //Check for berzerk
        Bundles.Berzerk.Invoke();

        //Cast skill against enemy
        if (!noAttack && !vehicleSettling)
            Bundles.Attack.Invoke();

        //Move around (maybe)
        if (!vehicleSettling)
            Bundles.Movement.Invoke();
    }
}

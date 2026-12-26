using System.IO;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Training.Bot;

namespace RSBot.Training.Bundle.Loop;

internal class LoopBundle : IBundle
{
    private System.DateTime _lastAutopathAttempt = System.DateTime.MinValue;
    private readonly SettleDeadline _summonSettle = new();

    /// <summary>
    ///     Gets the configuration.
    /// </summary>
    /// <value>
    ///     The configuration.
    /// </value>
    public LoopConfig Config { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether this <see cref="LoopBundle" /> is running.
    /// </summary>
    /// <value>
    ///     <c>true</c> if running; otherwise, <c>false</c>.
    /// </value>
    public bool Running { get; private set; }

    /// <summary>
    ///     Gets a value indicating whether [townscript running].
    /// </summary>
    /// <value>
    ///     <c>true</c> if [townscript running]; otherwise, <c>false</c>.
    /// </value>
    public bool TownscriptRunning { get; private set; }

    /// <summary>
    ///     Invokes this instance.
    /// </summary>
    public void Invoke()
    {
        if (!Running)
            return;

        //Summon once; buffs keep running while the vehicle spawns (PERF-02)
        if (
            Config.UseVehicle
            && !Game.Player.HasActiveVehicle
            && !Game.Player.IsInDungeon
            && !_summonSettle.IsPending()
        )
        {
            Game.Player.SummonVehicle();
            _summonSettle.Start(SettleDeadline.VehicleMilliseconds);
        }

        //We don't need to use buffs in town...
        if (Config.CastBuffs && !TownscriptRunning)
            Bundles.Buff.Invoke();
    }

    /// <summary>
    ///     Refreshes this instance.
    /// </summary>
    public void Refresh()
    {
        Config = new LoopConfig
        {
            WalkScript = PlayerConfig.Profile.Training.WalkbackFile,
            UseSpeedDrug = PlayerConfig.Profile.Training.UseSpeedDrug,
            UseVehicle = PlayerConfig.Profile.Training.UseMount,
            CastBuffs = PlayerConfig.Profile.Skills.CastBuffsInTowns,
            UseReverse = PlayerConfig.Profile.Training.UseReverseScroll,
        };
    }

    public void Stop()
    {
        _summonSettle.Clear();

        if (ScriptManager.Running)
            ScriptManager.Stop();

        if (ShoppingManager.Running)
            ShoppingManager.Stop();

        Running = false;
        _lastAutopathAttempt = System.DateTime.MinValue;
    }

    /// <summary>
    ///     Starts this instance.
    /// </summary>
    public void Start()
    {
        Running = true;

        Refresh();
        CheckForTownScript();

        Running = false;
    }

    /// <summary>
    ///     Checks for town script.
    /// </summary>
    public void CheckForTownScript()
    {
        if (ScriptManager.Running)
            return;

        var filename = Path.Combine(
            ScriptManager.InitialDirectory,
            "Towns",
            Game.Player.Movement.Source.Region + ".rbs"
        );

        //The player is in town, therefore, we need to run the town script first.
        if (!File.Exists(filename))
        {
            CheckForWalkbackScript();
            return;
        }

        if (PlayerConfig.Profile.Protection.StopBotOnReturnToTown)
        {
            Kernel.Bot.Stop();
            return;
        }

        Log.NotifyLang("LoadingTownScript", filename);

        TownscriptRunning = true;

        ScriptManager.Load(filename);
        ScriptManager.RunScript(false);

        if (Running && Config.UseReverse)
        {
            var filter = new TypeIdFilter(3, 3, 3, 3);
            var item = Game.Player.Inventory.GetItem(filter);
            if (item != null)
                /*
                    2 => go to last recall point
                    3 => go to last died position
                    7 => select position on map

                    error codes:
                        85: Cannot find the place where you selected as recall point.
                        86: Cannot find the place where you died.
                 */
                if (item.UseTo(3))
                {
                    TownscriptRunning = false;
                    return;
                }
        }

        TownscriptRunning = false;

        Invoke();

        CheckForWalkbackScript(true);
    }

    /// <summary>
    ///     Checks for walkback script.
    /// </summary>
    public void CheckForWalkbackScript(bool startFromTown = false)
    {
        if (ScriptManager.Running || !Kernel.Bot.Running || Container.Bot.Navigator.IsActive)
            return;

        if (Config.WalkScript == null || !File.Exists(Config.WalkScript))
        {
            var area = Container.Bot.Area;
            if (!AreaRules.ShouldWalkBack(AreaRules.IsConfigured(area), area, Game.Player.Position))
                return;

            var areaPos = area.Position;

            if (System.DateTime.UtcNow - _lastAutopathAttempt < System.TimeSpan.FromSeconds(30))
                return;

            _lastAutopathAttempt = System.DateTime.UtcNow;

            Log.Notify("No walkback script found. Starting dynamic navigation...");
            var waypoints = NavigationManager.CalculatePathToTrainingArea();
            var canDirectFallback = NavigationManager.CanUseDirectFallback(Game.Player.Movement.Source, areaPos);
            if ((waypoints == null || waypoints.Count == 0) && canDirectFallback)
            {
                Log.Notify("Linkage route unavailable; using direct NavMesh steering to training area.");
                waypoints = new System.Collections.Generic.List<NavigationWaypoint>
                {
                    NavigationWaypoint.CreateWalk(areaPos),
                };
            }

            if (waypoints == null || waypoints.Count == 0)
                return;

            Invoke();
            Container.Bot.Navigator.SetRoute(waypoints, areaPos);
            return;
        }

        Invoke();
        Log.NotifyLang("LoadingWalkScript", Config.WalkScript);

        ScriptManager.Load(Config.WalkScript);
        ScriptManager.RunScript(!startFromTown);
    }
}

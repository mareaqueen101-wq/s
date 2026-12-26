using System;
using System.Collections.Generic;
using System.Threading;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.Objects.Spawn;
using RSBot.Training.Bundle;

namespace RSBot.Training.Bot;

internal enum AssistantState
{
    Following,
    Engaging,
    CastingBuff,
    Returning,
}

/// <summary>
/// Party-following operating mode inside RSBot.Training.
/// Maintains short distance to the party master, follows across maps via
/// NavigationManager and DynamicNavigator (with NavMesh obstacle avoidance),
/// and reuses the Training bot's Skills, Party, Items, Berserk, and Advanced setup.
/// </summary>
internal sealed class AssistantBot
{
    private const double MaxMoveStepDistance = DynamicNavigator.DefaultStepDistance;
    private const double CrossMapFollowDistance = 140.0;
    private const int NavigationRetryCooldownSeconds = 30;
    private const double MoveRefreshDriftThreshold = 2.0;

    private readonly DynamicNavigator _navigator = new();
    private DateTime _lastNavigationAttempt = DateTime.MinValue;
    private Position _lastMoveDestination;
    private bool _hasLastMoveDestination;
    private float _lastDodgeAngle;
    private bool _loggedMoveBlocked;
    private readonly SettleDeadline _summonSettle = new();
    private List<NavigationWaypoint> _pendingCrossMapRoute;
    private Position _pendingCrossMapTarget;

    public bool IsNavigating => _navigator.IsActive;

    public AssistantState State { get; private set; } = AssistantState.Following;

    public string CurrentStateName => $"Assistant: {State}";

    public event Action<AssistantState> StateChanged;

    public void Stop()
    {
        _navigator.Clear();
        _hasLastMoveDestination = false;
        _lastNavigationAttempt = DateTime.MinValue;
        _lastDodgeAngle = 0f;
        _loggedMoveBlocked = false;
        _summonSettle.Clear();
        _pendingCrossMapRoute = null;
        SetState(AssistantState.Following);
    }

    public void Tick()
    {
        if (!Kernel.Bot.Running || !Game.Ready || Game.Player == null)
            return;

        if (!string.Equals(Kernel.Bot.ActivityState, CurrentStateName, StringComparison.Ordinal))
            Kernel.Bot.SetActivityState(CurrentStateName);

        if (Game.Player.State.LifeState == LifeState.Dead || Game.Player.Untouchable)
            return;

        var config = PlayerConfig.Profile.Training;
        var followDistance = Math.Clamp(config.FollowDistance, 1, 30);
        var combatRadius = Math.Clamp(config.CombatRadius, 1, 50);
        var combatEnabled = config.AssistantCombatEnabled && !PlayerConfig.Profile.Skills.DoNotAttack;
        var leashDistance = combatEnabled ? Math.Max(followDistance, combatRadius) : followDistance;

        var master = ResolveMaster();
        if (master == null)
        {
            Log.Status("Assistant: waiting for party master");
            SetState(AssistantState.Following);
            return;
        }

        var playerPos = Game.Player.Movement.Source;
        var masterPlayer = master.Player;
        var masterPos = masterPlayer != null ? masterPlayer.Movement.Source : master.Position;

        if (masterPos.X == 0 && masterPos.Y == 0)
        {
            Log.Status($"Assistant: waiting for {master.Name} position");
            return;
        }

        var sameRegion = masterPos.Region.Id == playerPos.Region.Id;
        var distanceToMaster = playerPos.DistanceTo(masterPos);

        if (_navigator.IsActive)
        {
            if (sameRegion && masterPlayer != null && distanceToMaster <= followDistance)
            {
                _navigator.Clear();
                StopFollowingMovement(playerPos);
            }
            else
            {
                SetState(AssistantState.Returning);
                var result = _navigator.Tick();
                if (result != NavigationStepResult.Reached)
                {
                    Log.Status($"Assistant: navigating to {master.Name}");
                    return;
                }
            }
        }

        if (!sameRegion || (masterPlayer == null && distanceToMaster > CrossMapFollowDistance))
        {
            SetState(AssistantState.Returning);
            TryNavigateCrossMap(master.Name, masterPos, sameRegion);
            return;
        }

        if (!combatEnabled)
        {
            if (Game.SelectedEntity != null)
                ClearSelectedTarget();

            if (distanceToMaster > followDistance)
            {
                SetState(AssistantState.Returning);
                MoveToward(playerPos, masterPos, followDistance, master.Name);
            }
            else
            {
                StopFollowingMovement(playerPos);

                // Reuse the Items tab pickup configuration anchored on the party master instead of a saved training spot.
                Bundles.Loot.Invoke(masterPos, followDistance);
                if (PickupManager.RunningPlayerPickup)
                    return;

                SetState(AssistantState.Following);
                Log.Status($"Assistant: following {master.Name} (combat off)");
            }

            return;
        }

        if (ShouldReturnToMaster(distanceToMaster, followDistance, combatRadius, Game.SelectedEntity != null, true))
        {
            if (Game.SelectedEntity != null)
                ClearSelectedTarget();

            SetState(AssistantState.Returning);
            MoveToward(playerPos, masterPos, followDistance, master.Name);
            return;
        }

        // Reuse the Items tab pickup configuration anchored on the party master instead of a saved training spot.
        Bundles.Loot.Invoke(masterPos, leashDistance);
        if (PickupManager.RunningPlayerPickup)
            return;

        if (
            Game.SelectedEntity is SpawnedMonster currentTarget
            && (
                currentTarget.State.LifeState != LifeState.Alive
                || currentTarget.IsBehindObstacle
                || currentTarget.Movement.Source.DistanceTo(masterPos) > combatRadius
            )
        )
        {
            ClearSelectedTarget();
        }

        var masterTargetId = masterPlayer?.TargetId ?? 0;
        Bundles.Target.Invoke(masterPos, combatRadius, masterTargetId);
        Bundles.Berzerk.Invoke();
        Bundles.Attack.Invoke(masterPos, combatRadius);

        if (Game.SelectedEntity is SpawnedMonster { State.LifeState: LifeState.Alive } activeTarget)
        {
            _hasLastMoveDestination = false;
            SetState(AssistantState.Engaging);
            Log.Status($"Assistant: engaging {activeTarget.Record?.GetRealName() ?? "target"}");
            return;
        }

        if (distanceToMaster > followDistance)
        {
            SetState(AssistantState.Returning);
            MoveToward(playerPos, masterPos, followDistance, master.Name);
            return;
        }

        StopFollowingMovement(playerPos);
        SetState(AssistantState.Following);
        Log.Status($"Assistant: following {master.Name}");
    }

    private void MoveToward(Position playerPos, Position masterPos, int followDistance, string masterName)
    {
        if (Game.Player.InAction)
            return;

        var followTarget = ComputeFollowTarget(playerPos, masterPos, followDistance);
        if (followTarget.DistanceTo(playerPos) <= 0.25)
        {
            StopFollowingMovement(playerPos);
            return;
        }

        var clampedStep = ClampStepPosition(playerPos, followTarget, MaxMoveStepDistance);
        var hasClearStep = _navigator.TryComputeAvoidanceStep(
            playerPos,
            clampedStep,
            MaxMoveStepDistance,
            out var destination,
            out var dodgeAngle
        );
        if (!hasClearStep)
        {
            if (!_loggedMoveBlocked)
            {
                _loggedMoveBlocked = true;
                Log.Debug($"[Assistant] All steering directions blocked while moving toward '{masterName}'.");
            }

            return;
        }

        _loggedMoveBlocked = false;
        if (Math.Abs(dodgeAngle - _lastDodgeAngle) > 0.1f)
        {
            _lastDodgeAngle = dodgeAngle;
            if (Math.Abs(dodgeAngle) > 0.1f)
                Log.Debug($"[Assistant] Obstacle ahead; steering {dodgeAngle:+0;-0;0} deg toward '{masterName}'.");
        }

        if (
            Game.Player.Movement.Moving
            && _hasLastMoveDestination
            && _lastMoveDestination.DistanceTo(destination) < MoveRefreshDriftThreshold
        )
        {
            return;
        }

        _lastMoveDestination = destination;
        _hasLastMoveDestination = true;
        Log.Status($"Assistant: moving to {masterName}");
        Game.Player.MoveTo(destination, sleep: false);
    }

    private void TryNavigateCrossMap(string masterName, Position masterPos, bool sameRegion)
    {
        //The mount is still being summoned. Set the route once it settles, without blocking the tick (PERF-02)
        if (_summonSettle.IsPending())
            return;

        if (_pendingCrossMapRoute != null)
        {
            var route = _pendingCrossMapRoute;
            _pendingCrossMapRoute = null;
            _navigator.SetRoute(route, _pendingCrossMapTarget);
            _navigator.Tick();
            return;
        }

        var elapsed = DateTime.UtcNow - _lastNavigationAttempt;
        if (elapsed < TimeSpan.FromSeconds(NavigationRetryCooldownSeconds))
        {
            Log.Status($"Assistant: waiting to retry navigation to {masterName}");
            return;
        }

        _lastNavigationAttempt = DateTime.UtcNow;
        Log.Notify($"[Assistant] Master '{masterName}' is in another map/area. Calculating dynamic route...");

        var waypoints = NavigationManager.CalculatePathToPosition(masterPos);
        var playerPos = Game.Player.Movement.Source;
        if ((waypoints == null || waypoints.Count == 0) && NavigationManager.CanUseDirectFallback(playerPos, masterPos))
        {
            waypoints = new List<NavigationWaypoint> { NavigationWaypoint.CreateWalk(masterPos) };
            Log.Notify($"[Assistant] Linkage route unavailable; using direct steering to '{masterName}'.");
        }

        if (waypoints == null || waypoints.Count == 0)
        {
            Log.Warn($"[Assistant] Could not calculate a route to master '{masterName}'.");
            return;
        }

        if (Bundles.Loop.Config?.UseVehicle == true && !Game.Player.HasActiveVehicle && !Game.Player.IsInDungeon)
        {
            Game.Player.SummonVehicle();
            _summonSettle.Start(SettleDeadline.VehicleMilliseconds);
            _pendingCrossMapRoute = waypoints;
            _pendingCrossMapTarget = masterPos;
            return;
        }

        _navigator.SetRoute(waypoints, masterPos);
        _navigator.Tick();
    }

    private PartyMember ResolveMaster()
    {
        var party = Game.Party;
        if (party == null || !party.IsInParty)
            return null;

        var configuredName = PlayerConfig.Profile.Party?.MasterCharacterName;
        PartyMember candidate = null;

        if (!string.IsNullOrWhiteSpace(configuredName))
            candidate = party.GetMemberByName(configuredName.Trim());

        if (candidate == null)
            candidate = party.Leader;

        if (candidate == null || string.Equals(candidate.Name, Game.Player?.Name, StringComparison.Ordinal))
            return null;

        return candidate;
    }

    internal static bool ShouldReturnToMaster(
        double distanceToMaster,
        int followDistance,
        int combatRadius,
        bool hasTarget,
        bool combatEnabled = true
    )
    {
        if (!combatEnabled)
            return distanceToMaster > followDistance;

        var leashLimit = Math.Max(followDistance, combatRadius);
        if (distanceToMaster > leashLimit)
            return true;

        return !hasTarget && distanceToMaster > followDistance;
    }

    private void StopFollowingMovement(Position playerPos)
    {
        if (_hasLastMoveDestination && Game.Player.Movement.Moving && !Game.Player.InAction)
            Game.Player.MoveTo(playerPos, sleep: false);

        _hasLastMoveDestination = false;
    }

    internal static Position ComputeFollowTarget(Position playerPos, Position masterPos, int followDistance)
    {
        var distance = playerPos.DistanceTo(masterPos);
        if (distance <= followDistance || distance <= 0.001)
            return playerPos;

        // Stop slightly inside followDistance so rounding or minor drift doesn't immediately re-trigger movement.
        var stopMargin = Math.Min(0.5, followDistance * 0.1);
        var desiredDistanceFromMaster = Math.Max(0.0, followDistance - stopMargin);
        var travelDistance = Math.Max(0.0, distance - desiredDistanceFromMaster);
        if (travelDistance <= 0.001)
            return playerPos;

        return ClampStepPosition(playerPos, masterPos, travelDistance);
    }

    internal static Position ClampStepPosition(Position from, Position to, double maxStep)
    {
        var distance = from.DistanceTo(to);
        if (distance <= maxStep || distance <= 0.001)
            return to;

        var ratio = (float)(maxStep / distance);
        if (from.Region.Id == to.Region.Id)
        {
            return new Position(
                from.Region,
                from.XOffset + (to.XOffset - from.XOffset) * ratio,
                from.YOffset + (to.YOffset - from.YOffset) * ratio,
                from.ZOffset + (to.ZOffset - from.ZOffset) * ratio
            );
        }

        return new Position(from.X + (to.X - from.X) * ratio, from.Y + (to.Y - from.Y) * ratio, from.Region)
        {
            ZOffset = from.ZOffset + (to.ZOffset - from.ZOffset) * ratio,
        };
    }

    private static void ClearSelectedTarget()
    {
        if (Game.Player?.InAction == true && SkillManager.IsLastCastedBasic)
            SkillManager.CancelAction();

        Game.SelectedEntity?.TryDeselect();
        Game.SelectedEntity = null;
    }

    private void SetState(AssistantState nextState)
    {
        if (State == nextState)
            return;

        State = nextState;
        Kernel.Bot?.SetActivityState(CurrentStateName);
        StateChanged?.Invoke(nextState);
    }
}

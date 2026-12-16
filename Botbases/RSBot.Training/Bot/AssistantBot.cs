using System;
using System.Collections.Generic;
using System.Linq;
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
                MoveToward(playerPos, masterPos, master.Name);
            }
            else
            {
                // Reuse the Items tab pickup configuration anchored on the party master instead of a saved training spot.
                Bundles.Loot.Invoke(masterPos, followDistance);
                if (PickupManager.RunningPlayerPickup)
                    return;

                _hasLastMoveDestination = false;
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
            MoveToward(playerPos, masterPos, master.Name);
            return;
        }

        // Reuse the Items tab pickup configuration anchored on the party master instead of a saved training spot.
        Bundles.Loot.Invoke(masterPos, leashDistance);
        if (PickupManager.RunningPlayerPickup)
            return;

        switch (State)
        {
            case AssistantState.Returning:
                HandleReturning(playerPos, masterPos, master.Name, distanceToMaster, followDistance);
                break;

            case AssistantState.Engaging:
                HandleEngaging(
                    master,
                    masterPlayer,
                    masterPos,
                    playerPos,
                    distanceToMaster,
                    followDistance,
                    combatRadius,
                    leashDistance
                );
                break;

            default:
                HandleFollowing(
                    master,
                    masterPlayer,
                    masterPos,
                    playerPos,
                    distanceToMaster,
                    followDistance,
                    combatRadius
                );
                break;
        }
    }

    private void HandleReturning(
        Position playerPos,
        Position masterPos,
        string masterName,
        double distanceToMaster,
        int followDistance
    )
    {
        if (distanceToMaster <= followDistance)
        {
            _hasLastMoveDestination = false;
            SetState(AssistantState.Following);
            return;
        }

        MoveToward(playerPos, masterPos, masterName);
    }

    private void HandleFollowing(
        PartyMember master,
        SpawnedPlayer masterPlayer,
        Position masterPos,
        Position playerPos,
        double distanceToMaster,
        int followDistance,
        int combatRadius
    )
    {
        if (distanceToMaster > followDistance)
        {
            MoveToward(playerPos, masterPos, master.Name);
            return;
        }

        _hasLastMoveDestination = false;

        var target = SelectCombatTarget(masterPlayer, masterPos, combatRadius);
        if (target != null && target.TrySelect())
        {
            SetState(AssistantState.Engaging);
            Log.Status($"Assistant: engaging {target.Record?.GetRealName() ?? "target"}");
        }
        else
        {
            Log.Status($"Assistant: following {master.Name}");
        }
    }

    private void HandleEngaging(
        PartyMember master,
        SpawnedPlayer masterPlayer,
        Position masterPos,
        Position playerPos,
        double distanceToMaster,
        int followDistance,
        int combatRadius,
        int leashDistance
    )
    {
        if (distanceToMaster > leashDistance)
        {
            ClearSelectedTarget();
            SetState(AssistantState.Returning);
            MoveToward(playerPos, masterPos, master.Name);
            return;
        }

        if (
            Game.SelectedEntity is not SpawnedMonster currentTarget
            || currentTarget.State.LifeState != LifeState.Alive
            || currentTarget.IsBehindObstacle
            || currentTarget.Movement.Source.DistanceTo(masterPos) > combatRadius
        )
        {
            ClearSelectedTarget();
            var nextTarget = SelectCombatTarget(masterPlayer, masterPos, combatRadius);
            if (nextTarget == null || !nextTarget.TrySelect())
            {
                SetState(distanceToMaster > followDistance ? AssistantState.Returning : AssistantState.Following);
                return;
            }
        }

        Bundles.Berzerk.Invoke();
        Bundles.Attack.Invoke(masterPos, combatRadius);
    }

    private void MoveToward(Position playerPos, Position masterPos, string masterName)
    {
        if (Game.Player.InAction)
            return;

        var clampedStep = ClampStepPosition(playerPos, masterPos, MaxMoveStepDistance);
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
        var elapsed = DateTime.UtcNow - _lastNavigationAttempt;
        if (elapsed < TimeSpan.FromSeconds(NavigationRetryCooldownSeconds))
        {
            Log.Status($"Assistant: waiting to retry navigation to {masterName}");
            return;
        }

        _lastNavigationAttempt = DateTime.UtcNow;
        Log.Notify($"[Assistant] Master '{masterName}' is in another map/area. Calculating dynamic route...");

        var waypoints = NavigationManager.CalculatePathToPosition(masterPos);
        if ((waypoints == null || waypoints.Count == 0) && sameRegion)
        {
            waypoints = new List<NavigationWaypoint> { NavigationWaypoint.CreateWalk(masterPos) };
            Log.Debug($"[Assistant] Linkage route unavailable; falling back to direct steering to '{masterName}'.");
        }

        if (waypoints == null || waypoints.Count == 0)
        {
            Log.Warn($"[Assistant] Could not calculate a route to master '{masterName}'.");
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

    private SpawnedMonster SelectCombatTarget(SpawnedPlayer masterPlayer, Position masterPos, int combatRadius)
    {
        var warlockMode = PlayerConfig.Profile.Skills.WarlockMode;
        var training = PlayerConfig.Profile.Training;
        var ignorePillar = training.IgnoreDimensionPillar || training.AttackWeakerFirst;
        var masterTargetId = masterPlayer?.TargetId ?? 0;

        bool IsCandidate(SpawnedMonster m)
        {
            if (m.State.LifeState != LifeState.Alive || m.IsBehindObstacle)
                return false;

            if (warlockMode && m.State.HasTwoDots())
                return false;

            if (m.Record.IsPandora || m.Record.IsSummonFlower)
                return false;

            if (m.Record.IsDimensionPillar && ignorePillar)
                return false;

            if (m.Movement.Source.DistanceTo(masterPos) > combatRadius)
                return false;

            return m.UniqueId == masterTargetId || m.AttackingPlayer || !Bundles.Avoidance.AvoidMonster(m.Rarity);
        }

        if (!SpawnManager.TryGetEntities<SpawnedMonster>(IsCandidate, out var candidates))
            return null;

        return candidates
            .OrderByDescending(m => masterTargetId != 0 && m.UniqueId == masterTargetId)
            .ThenByDescending(m => m.AttackingPlayer)
            .ThenByDescending(m => Bundles.Avoidance.PreferMonster(m.Rarity))
            .ThenBy(m => m.Movement.Source.DistanceTo(masterPos))
            .FirstOrDefault();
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

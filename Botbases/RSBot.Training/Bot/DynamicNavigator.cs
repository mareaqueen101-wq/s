using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Spawn;
using RSBot.NavMeshApi;

namespace RSBot.Training.Bot;

internal enum NavigationStepResult
{
    Idle,
    Stepping,
    Teleported,
    Waiting,
    Blocked,
    Reached,
}

internal sealed class NavigationWaypoint
{
    private NavigationWaypoint(Position position, bool isTeleport, string teleportNpc, int teleportDest)
    {
        Position = position;
        IsTeleport = isTeleport;
        TeleportNpc = teleportNpc;
        TeleportDest = teleportDest;
    }

    public Position Position { get; }
    public bool IsTeleport { get; }
    public string TeleportNpc { get; }
    public int TeleportDest { get; }

    public static NavigationWaypoint CreateWalk(Position position) => new(position, false, null, 0);

    public static NavigationWaypoint CreateTeleport(Position position, string npcCodeName, int destinationId) =>
        new(position, true, npcCodeName, destinationId);
}

/// <summary>
/// Drives dynamic, scriptless waypoint movement one short step per bot tick using
/// <see cref="Player.MoveTo"/> and <see cref="NavMeshManager"/> local raycasting
/// for obstacle avoidance. Uses no <c>.rbs</c> files, busy-wait loops, or <c>Thread.Sleep</c>.
/// </summary>
internal sealed class DynamicNavigator
{
    public const double DefaultStepDistance = 25.0;
    public const double DefaultArrivalDistance = 5.0;
    private const double MoveRefreshDriftThreshold = 2.0;
    private const int TeleportRetryCooldownSeconds = 3;
    private const float SectorWorldSize = 192.0f;
    private const float SectorOffsetSize = 1920.0f;
    private const float OffsetPerWorldUnit = 10.0f;

    // Sample straight ahead first, then alternate left/right fan directions (±30° to ±60°).
    internal static readonly float[] AvoidanceFanAnglesDegrees = { 0f, 30f, -30f, 45f, -45f, 60f, -60f };

    private readonly List<NavigationWaypoint> _waypoints = new();
    private int _currentIndex;
    private Position _lastMoveDestination;
    private bool _hasLastMoveDestination;
    private bool _loggedBlocked;
    private bool _loggedNavMeshUnavailable;
    private float _lastDodgeAngle;
    private DateTime _lastTeleportAttempt = DateTime.MinValue;

    public bool IsActive => _currentIndex < _waypoints.Count;

    public Position TargetPosition { get; private set; }

    public int CurrentWaypointIndex => _currentIndex;

    public int WaypointCount => _waypoints.Count;

    public void SetRoute(IReadOnlyList<NavigationWaypoint> waypoints, Position targetPosition)
    {
        _waypoints.Clear();
        _currentIndex = 0;
        _hasLastMoveDestination = false;
        _loggedBlocked = false;
        _loggedNavMeshUnavailable = false;
        _lastDodgeAngle = 0f;
        _lastTeleportAttempt = DateTime.MinValue;
        TargetPosition = targetPosition;

        if (waypoints != null)
            _waypoints.AddRange(waypoints);

        if (_waypoints.Count > 0)
            Log.Debug($"[DynamicNav] Route set with {_waypoints.Count} waypoint(s).");
    }

    public void SetRoute(IReadOnlyList<Position> positions, Position targetPosition)
    {
        var waypoints = new List<NavigationWaypoint>(positions?.Count ?? 0);
        if (positions != null)
        {
            foreach (var pos in positions)
                waypoints.Add(NavigationWaypoint.CreateWalk(pos));
        }

        SetRoute(waypoints, targetPosition);
    }

    public void Clear()
    {
        _waypoints.Clear();
        _currentIndex = 0;
        _hasLastMoveDestination = false;
        _loggedBlocked = false;
        _lastDodgeAngle = 0f;
        _lastTeleportAttempt = DateTime.MinValue;
    }

    public NavigationStepResult Tick(double maxStep = DefaultStepDistance)
    {
        if (!IsActive || !Game.Ready || Game.Player == null)
            return NavigationStepResult.Idle;

        if (Game.Player.InAction)
            return NavigationStepResult.Waiting;

        var playerPos = Game.Player.Movement.Source;
        AdvanceReachedWalkWaypoints(playerPos);

        if (!IsActive)
        {
            Log.Debug("[DynamicNav] Destination reached.");
            return NavigationStepResult.Reached;
        }

        var waypoint = _waypoints[_currentIndex];
        if (waypoint.IsTeleport)
            return ExecuteTeleportWaypoint(waypoint);

        if (!TryComputeAvoidanceStep(playerPos, waypoint.Position, maxStep, out var steeredPos, out var dodgeAngle))
        {
            if (!_loggedBlocked)
            {
                _loggedBlocked = true;
                Log.Debug($"[DynamicNav] All steering directions blocked toward waypoint {_currentIndex}.");
            }

            return NavigationStepResult.Blocked;
        }

        _loggedBlocked = false;

        if (Math.Abs(dodgeAngle - _lastDodgeAngle) > 0.1f)
        {
            _lastDodgeAngle = dodgeAngle;
            if (Math.Abs(dodgeAngle) > 0.1f)
                Log.Debug($"[DynamicNav] Obstacle ahead; steering {dodgeAngle:+0;-0;0} deg around blockage.");
        }

        if (
            Game.Player.Movement.Moving
            && _hasLastMoveDestination
            && _lastMoveDestination.DistanceTo(steeredPos) < MoveRefreshDriftThreshold
        )
        {
            return NavigationStepResult.Stepping;
        }

        _lastMoveDestination = steeredPos;
        _hasLastMoveDestination = true;
        Game.Player.MoveTo(steeredPos, sleep: false);
        return NavigationStepResult.Stepping;
    }

    public bool TryComputeAvoidanceStep(
        Position from,
        Position to,
        double maxStep,
        out Position steeredPosition,
        out float selectedAngleDegrees
    )
    {
        var canRaycast = CanResolveNavMesh(from);
        if (!canRaycast && !_loggedNavMeshUnavailable)
        {
            _loggedNavMeshUnavailable = true;
            Log.Debug("[DynamicNav] NavMesh unavailable for current region; falling back to direct steering.");
        }

        if (!canRaycast)
        {
            steeredPosition = ComputeOffsetStep(from, to, maxStep, 0f);
            selectedAngleDegrees = 0f;
            return true;
        }

        _loggedNavMeshUnavailable = false;
        return TrySelectClearStep(from, to, maxStep, IsRayClear, out steeredPosition, out selectedAngleDegrees);
    }

    private void AdvanceReachedWalkWaypoints(Position playerPos)
    {
        while (_currentIndex < _waypoints.Count)
        {
            var current = _waypoints[_currentIndex];
            if (current.IsTeleport)
                break;

            if (current.Position.Region.Id != playerPos.Region.Id)
                break;

            if (ComputeWorldDistance(playerPos, current.Position) > DefaultArrivalDistance)
                break;

            _currentIndex++;
            _hasLastMoveDestination = false;
            _loggedBlocked = false;
            _lastDodgeAngle = 0f;

            if (_currentIndex < _waypoints.Count)
                Log.Debug($"[DynamicNav] Reached waypoint {_currentIndex - 1}; advancing to {_currentIndex}.");
        }
    }

    private NavigationStepResult ExecuteTeleportWaypoint(NavigationWaypoint waypoint)
    {
        if (DateTime.UtcNow - _lastTeleportAttempt < TimeSpan.FromSeconds(TeleportRetryCooldownSeconds))
            return NavigationStepResult.Waiting;

        _lastTeleportAttempt = DateTime.UtcNow;

        if (!SpawnManager.TryGetEntity<SpawnedBionic>(p => p.Record.CodeName == waypoint.TeleportNpc, out _))
        {
            Log.Debug($"[DynamicNav] Teleport NPC '{waypoint.TeleportNpc}' not in range yet.");
            return NavigationStepResult.Waiting;
        }

        var handler = ScriptManager.CommandHandlers?.FirstOrDefault(h => h.Name == "teleport");
        if (handler == null)
        {
            Log.Warn("[DynamicNav] Teleport command handler is not registered.");
            Clear();
            return NavigationStepResult.Idle;
        }

        Log.Debug(
            $"[DynamicNav] Teleporting via '{waypoint.TeleportNpc}' (dest={waypoint.TeleportDest}) "
                + $"at waypoint {_currentIndex}."
        );

        var ok = handler.Execute(new[] { waypoint.TeleportNpc, waypoint.TeleportDest.ToString() });
        if (!ok)
        {
            Log.Debug($"[DynamicNav] Teleport attempt via '{waypoint.TeleportNpc}' failed; will retry.");
            return NavigationStepResult.Waiting;
        }

        _currentIndex++;
        _hasLastMoveDestination = false;
        _loggedBlocked = false;
        _lastDodgeAngle = 0f;
        return NavigationStepResult.Teleported;
    }

    private static bool CanResolveNavMesh(Position position)
    {
        var transform = CreateTransform(position);
        return NavMeshManager.ResolveCellAndHeight(transform);
    }

    private static bool IsRayClear(Position from, Position to, out Position snappedDestination)
    {
        snappedDestination = to;

        var src = CreateTransform(from);
        if (!NavMeshManager.ResolveCellAndHeight(src))
            return true;

        var dst = CreateTransform(to);
        if (!NavMeshManager.ResolveCellAndHeight(dst))
            return false;

        if (src.Region == dst.Region && Vector3.DistanceSquared(src.Offset, dst.Offset) < 0.0025f)
        {
            snappedDestination = to;
            return true;
        }

        var snappedRegion = new Region(dst.Region.X, dst.Region.Z);
        if (dst.Region.IsDungeon)
            snappedRegion = to.Region;

        snappedDestination = new Position(snappedRegion, dst.Offset.X, dst.Offset.Z, dst.Offset.Y);

        // NavMeshManager.Raycast mutates src/dst in-place across transitions; pass fresh resolved copies.
        return NavMeshManager.Raycast(src, dst, NavMeshRaycastType.Move);
    }

    private static NavMeshTransform CreateTransform(Position pos)
    {
        return new NavMeshTransform(pos.Region.Id, new Vector3(pos.XOffset, pos.ZOffset, pos.YOffset));
    }

    internal static bool TrySelectClearStep(
        Position from,
        Position to,
        double maxStep,
        Func<Position, Position, bool> isClear,
        out Position steeredPosition,
        out float selectedAngleDegrees
    )
    {
        return TrySelectClearStep(
            from,
            to,
            maxStep,
            (Position src, Position dst, out Position snapped) =>
            {
                snapped = dst;
                return isClear(src, dst);
            },
            out steeredPosition,
            out selectedAngleDegrees
        );
    }

    private delegate bool ClearCheck(Position from, Position to, out Position snappedDestination);

    private static bool TrySelectClearStep(
        Position from,
        Position to,
        double maxStep,
        ClearCheck isClear,
        out Position steeredPosition,
        out float selectedAngleDegrees
    )
    {
        foreach (var angleDeg in AvoidanceFanAnglesDegrees)
        {
            var candidate = ComputeOffsetStep(from, to, maxStep, angleDeg);
            if (isClear(from, candidate, out var snapped))
            {
                steeredPosition = snapped;
                selectedAngleDegrees = angleDeg;
                return true;
            }
        }

        steeredPosition = from;
        selectedAngleDegrees = 0f;
        return false;
    }

    internal static Position ComputeOffsetStep(Position from, Position to, double maxStep, float angleDegrees)
    {
        var (dxWorld, dyWorld) = ComputeWorldDelta(from, to);
        var distance = Math.Sqrt(dxWorld * dxWorld + dyWorld * dyWorld);
        if (distance <= 0.001)
            return to;

        var stepDistance = Math.Min(distance, Math.Max(0.1, maxStep));
        var dirX = (float)(dxWorld / distance);
        var dirY = (float)(dyWorld / distance);

        if (Math.Abs(angleDegrees) > 0.001f)
        {
            var radians = angleDegrees * MathF.PI / 180f;
            var cos = MathF.Cos(radians);
            var sin = MathF.Sin(radians);
            var rotX = dirX * cos - dirY * sin;
            var rotY = dirX * sin + dirY * cos;
            dirX = rotX;
            dirY = rotY;
        }
        else if (distance <= maxStep)
        {
            return to;
        }

        var ratio = (float)(stepDistance / distance);
        var raw = new Position(
            from.Region,
            from.XOffset + dirX * (float)stepDistance * OffsetPerWorldUnit,
            from.YOffset + dirY * (float)stepDistance * OffsetPerWorldUnit,
            from.ZOffset + (to.ZOffset - from.ZOffset) * ratio
        );

        return NormalizePosition(raw);
    }

    internal static (double Dx, double Dy) ComputeWorldDelta(Position from, Position to)
    {
        if (from.Region.IsDungeon || to.Region.IsDungeon)
        {
            var ddx = (to.XOffset - from.XOffset) / OffsetPerWorldUnit;
            var ddy = (to.YOffset - from.YOffset) / OffsetPerWorldUnit;
            return (ddx, ddy);
        }

        var dx = (to.Region.X - from.Region.X) * SectorWorldSize + (to.XOffset - from.XOffset) / OffsetPerWorldUnit;
        var dy = (to.Region.Y - from.Region.Y) * SectorWorldSize + (to.YOffset - from.YOffset) / OffsetPerWorldUnit;
        return (dx, dy);
    }

    internal static double ComputeWorldDistance(Position from, Position to)
    {
        var (dx, dy) = ComputeWorldDelta(from, to);
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal static Position NormalizePosition(Position position)
    {
        if (position.Region.IsDungeon)
            return position;

        var region = position.Region;
        var xOffset = position.XOffset;
        var yOffset = position.YOffset;

        while (xOffset >= SectorOffsetSize)
        {
            region.X++;
            xOffset -= SectorOffsetSize;
        }

        while (xOffset < 0f)
        {
            region.X--;
            xOffset += SectorOffsetSize;
        }

        while (yOffset >= SectorOffsetSize)
        {
            region.Y++;
            yOffset -= SectorOffsetSize;
        }

        while (yOffset < 0f)
        {
            region.Y--;
            yOffset += SectorOffsetSize;
        }

        return new Position(region, xOffset, yOffset, position.ZOffset);
    }
}

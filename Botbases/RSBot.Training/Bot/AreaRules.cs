using RSBot.Core.Objects;

namespace RSBot.Training.Bot;

/// <summary>
///     Decisions about walking to the training area. A default <see cref="Area" /> sits at (0,0) with radius 0, so
///     every rule takes whether an area was loaded and must not walk anywhere when none was.
/// </summary>
internal static class AreaRules
{
    /// <summary>
    ///     How far outside the radius the player may be before the bot walks back to the area.
    /// </summary>
    public const int WalkBackMargin = 50;

    /// <summary>
    ///     Whether the bot should walk back to the training area.
    /// </summary>
    /// <param name="hasArea">Whether an area was loaded.</param>
    /// <param name="area">The training area.</param>
    /// <param name="player">The player position.</param>
    public static bool ShouldWalkBack(bool hasArea, Area area, Position player)
    {
        // Current behavior: ignores hasArea. Kept so the tests can show the problem.
        return area.Position.DistanceTo(player) > area.Radius + WalkBackMargin;
    }

    /// <summary>
    ///     Whether the movement bundle should walk the player to the centre of the training area.
    /// </summary>
    /// <param name="hasArea">Whether an area was loaded.</param>
    /// <param name="area">The training area.</param>
    /// <param name="player">The player position.</param>
    /// <param name="walkToCenter">Whether the player should always walk to the centre.</param>
    /// <param name="hasCollision">Whether an obstacle lies between the player and the centre.</param>
    public static bool ShouldWalkToCenter(
        bool hasArea,
        Area area,
        Position player,
        bool walkToCenter,
        bool hasCollision
    )
    {
        // Current behavior: ignores hasArea. Kept so the tests can show the problem.
        var distance = player.DistanceTo(area.Position);
        return (distance > area.Radius || (walkToCenter && distance > 3)) && !hasCollision;
    }
}

using RSBot.Core.Objects;
using RSBot.Training.Bot;
using Xunit;

namespace RSBot.Core.Tests;

// Finding 1: with no training area loaded, the bot must not walk toward the default area at (0,0).
public class AreaRulesTests
{
    private static Area LoadedArea() =>
        new()
        {
            Name = "Test",
            Position = new Position(1000f, 1000f),
            Radius = 10,
        };

    [Fact]
    public void ShouldWalkBack_WithoutLoadedArea_IsFalse()
    {
        // The default area is at (0,0); the player is far from it, so only hasArea can stop the walk.
        var result = AreaRules.ShouldWalkBack(false, default(Area), new Position(1000f, 1000f));

        Assert.False(result);
    }

    [Fact]
    public void ShouldWalkToCenter_WithoutLoadedArea_IsFalse()
    {
        var result = AreaRules.ShouldWalkToCenter(false, default(Area), new Position(1000f, 1000f), false, false);

        Assert.False(result);
    }

    [Fact]
    public void ShouldWalkBack_WithLoadedAreaFarAway_IsTrue()
    {
        var result = AreaRules.ShouldWalkBack(true, LoadedArea(), new Position(0f, 0f));

        Assert.True(result);
    }

    [Fact]
    public void ShouldWalkBack_WithLoadedAreaNearby_IsFalse()
    {
        var result = AreaRules.ShouldWalkBack(true, LoadedArea(), new Position(1000f, 1000f));

        Assert.False(result);
    }

    [Fact]
    public void ShouldWalkToCenter_OutsideRadiusWithLoadedArea_IsTrue()
    {
        var result = AreaRules.ShouldWalkToCenter(true, LoadedArea(), new Position(900f, 900f), false, false);

        Assert.True(result);
    }

    [Fact]
    public void ShouldWalkToCenter_WithCollision_IsFalse()
    {
        var result = AreaRules.ShouldWalkToCenter(true, LoadedArea(), new Position(900f, 900f), false, true);

        Assert.False(result);
    }
}

using RSBot.Training.Bundle.Buff;
using Xunit;

namespace RSBot.Core.Tests;

// TEST-01 (T10): buffs stay castable between attacks, and untouchable blocks every cast.
public class BuffCastRulesTests
{
    [Fact]
    public void BetweenAttacksEnabled_WhileInAction_MayCast()
    {
        Assert.True(BuffCastRules.MayCast(untouchable: false, inAction: true, buffBetweenAttacks: true));
    }

    [Fact]
    public void BetweenAttacksDisabled_WhileInAction_DoesNotCast()
    {
        Assert.False(BuffCastRules.MayCast(untouchable: false, inAction: true, buffBetweenAttacks: false));
    }

    [Fact]
    public void BetweenAttacksDisabled_WhileIdle_MayCast()
    {
        Assert.True(BuffCastRules.MayCast(untouchable: false, inAction: false, buffBetweenAttacks: false));
    }

    [Fact]
    public void Untouchable_BlocksCast_WithBetweenAttacksEnabled()
    {
        Assert.False(BuffCastRules.MayCast(untouchable: true, inAction: true, buffBetweenAttacks: true));
    }

    [Fact]
    public void Untouchable_BlocksCast_WhenIdle()
    {
        Assert.False(BuffCastRules.MayCast(untouchable: true, inAction: false, buffBetweenAttacks: true));
    }
}

using RSBot.Training.Bundle.Berzerk;
using Xunit;

namespace RSBot.Core.Tests;

// TEST-01 (T10): berserk entry is requested only for the configured reasons, and "when full" needs a living target.
public class BerzerkEntryRulesTests
{
    private static BerzerkConfig Config(
        bool whenFull = false,
        bool surrounded = false,
        byte amount = 3,
        bool rarity = false,
        bool avoidance = false
    ) =>
        new()
        {
            WhenFull = whenFull,
            SurroundedByMonsters = surrounded,
            SurroundingMonsterAmount = amount,
            WhenTargetSpecificRartiyMonster = rarity,
            BeeingAttackedByAwareMonster = avoidance,
        };

    [Fact]
    public void WhenFull_WithoutSelectedMonster_DoesNotRequest()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(whenFull: true),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: false,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: false
        );

        Assert.False(result);
    }

    [Fact]
    public void WhenFull_WithLivingSelectedMonster_Requests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(whenFull: true),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: false
        );

        Assert.True(result);
    }

    [Fact]
    public void CannotEnterBerzerk_NeverRequests_EvenWhenFullInCombat()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(whenFull: true, surrounded: true, rarity: true, avoidance: true),
            canEnterBerzerk: false,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 10,
            selectedMonsterWantsBerserk: true,
            selectedMonsterIsAvoided: true
        );

        Assert.False(result);
    }

    [Fact]
    public void ActiveVehicle_NeverRequests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(whenFull: true),
            canEnterBerzerk: true,
            hasActiveVehicle: true,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: false
        );

        Assert.False(result);
    }

    [Fact]
    public void Surrounded_AtThreshold_Requests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(surrounded: true, amount: 3),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: false,
            surroundingMonsterCount: 3,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: false
        );

        Assert.True(result);
    }

    [Fact]
    public void Surrounded_BelowThreshold_DoesNotRequest()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(surrounded: true, amount: 3),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: false,
            surroundingMonsterCount: 2,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: false
        );

        Assert.False(result);
    }

    [Fact]
    public void RarityWanted_WithoutFlag_DoesNotRequest()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(rarity: false),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: true,
            selectedMonsterIsAvoided: false
        );

        Assert.False(result);
    }

    [Fact]
    public void RarityWanted_WithFlag_Requests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(rarity: true),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: true,
            selectedMonsterIsAvoided: false
        );

        Assert.True(result);
    }

    [Fact]
    public void Avoidance_WithoutFlag_DoesNotRequest()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(avoidance: false),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: true
        );

        Assert.False(result);
    }

    [Fact]
    public void Avoidance_WithFlag_Requests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(avoidance: true),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 0,
            selectedMonsterWantsBerserk: false,
            selectedMonsterIsAvoided: true
        );

        Assert.True(result);
    }

    [Fact]
    public void AllFlagsOff_NeverRequests()
    {
        var result = BerzerkEntryRules.ShouldRequestEntry(
            Config(),
            canEnterBerzerk: true,
            hasActiveVehicle: false,
            inCombat: true,
            surroundingMonsterCount: 10,
            selectedMonsterWantsBerserk: true,
            selectedMonsterIsAvoided: true
        );

        Assert.False(result);
    }
}

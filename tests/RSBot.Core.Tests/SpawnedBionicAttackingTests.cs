using System;
using RSBot.Core.Client;
using RSBot.Core.Objects.Spawn;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-04: the attacking flag must expire. It used to stay true for the life of the entity, so a monster that
// attacked once kept counting as an attacker for berserk and movement decisions.
[Collection("SpawnManager")]
public class SpawnedBionicAttackingTests : IDisposable
{
    private readonly ReferenceManager _previousReferenceManager;

    public SpawnedBionicAttackingTests()
    {
        // The SpawnedBionic constructor reads Game.ReferenceManager; give it an empty one.
        _previousReferenceManager = Game.ReferenceManager;
        Game.ReferenceManager = new ReferenceManager();
    }

    public void Dispose()
    {
        Game.ReferenceManager = _previousReferenceManager;
    }

    [Fact]
    public void AttackingPlayer_WhenNeverAttacked_IsFalse()
    {
        var monster = new SpawnedBionic(1) { UniqueId = 0xDEAD0101 };

        Assert.False(monster.AttackingPlayer);
    }

    [Fact]
    public void AttackingPlayer_RightAfterAttack_IsTrue()
    {
        long now = 1_000;
        var monster = new SpawnedBionic(1) { TickSource = () => now };

        monster.StartAttackingTimer();

        Assert.True(monster.AttackingPlayer);
    }

    [Fact]
    public void AttackingPlayer_JustInsideMemoryWindow_IsTrue()
    {
        long now = 1_000;
        var monster = new SpawnedBionic(1) { TickSource = () => now };
        monster.StartAttackingTimer();

        now += SpawnedBionic.AttackMemoryMilliseconds - 1;

        Assert.True(monster.AttackingPlayer);
    }

    [Fact]
    public void AttackingPlayer_AfterMemoryWindow_IsFalse()
    {
        long now = 1_000;
        var monster = new SpawnedBionic(1) { TickSource = () => now };
        monster.StartAttackingTimer();

        now += 11_000;

        Assert.False(monster.AttackingPlayer);
    }

    [Fact]
    public void AttackingPlayer_NewAttackRestartsWindow()
    {
        long now = 1_000;
        var monster = new SpawnedBionic(1) { TickSource = () => now };
        monster.StartAttackingTimer();

        now += 8_000;
        monster.StartAttackingTimer();
        now += 8_000; // 16 s after the first attack, but only 8 s after the second.

        Assert.True(monster.AttackingPlayer);
    }
}

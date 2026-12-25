using System;
using RSBot.Core.Client;
using RSBot.Core.Objects.Spawn;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-01 follow-up: GetAttackers feeds callers that use it without null checks
// (TransportBundle.cs dereferences it). It must return an empty list, never null.
[Collection("SpawnManager")]
public class SpawnedBionicAttackersTests : IDisposable
{
    private readonly ReferenceManager _previousReferenceManager;

    public SpawnedBionicAttackersTests()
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
    public void GetAttackers_WhenNothingIsAttacking_ReturnsEmptyList()
    {
        var victim = new SpawnedBionic(1) { UniqueId = 0xDEAD0001 };

        var attackers = victim.GetAttackers();

        Assert.NotNull(attackers);
        Assert.Empty(attackers);
    }
}

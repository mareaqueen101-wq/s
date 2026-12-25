using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core.Client;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Objects.Spawn;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-01: SpawnManager reads must take the same lock as writes, and spawn events must fire after the lock is
// released. These tests share SpawnManager and Game.ReferenceManager, so they run in one collection, one at a time.
[Collection("SpawnManager")]
public class SpawnManagerLockingTests : IDisposable
{
    private const uint PortalRefId = 0x7001;
    private const uint PortalUniqueId = 0x9001;

    private readonly ReferenceManager _previousReferenceManager;

    public SpawnManagerLockingTests()
    {
        _previousReferenceManager = Game.ReferenceManager;
        Game.ReferenceManager = new ReferenceManager();
        Game.ReferenceManager.CharacterData[PortalRefId] = new RefObjChar { ID = PortalRefId, TypeID1 = 4 };
        SpawnManager.Clear();
    }

    public void Dispose()
    {
        SpawnManager.Clear();
        Game.ReferenceManager = _previousReferenceManager;
    }

    [Fact]
    public void GetEntityByUniqueId_WaitsForLockHeldByAnotherThread()
    {
        AssertReadWaitsForLock(() => SpawnManager.GetEntity<SpawnedBionic>(1u));
    }

    [Fact]
    public void GetEntityByCondition_WaitsForLockHeldByAnotherThread()
    {
        AssertReadWaitsForLock(() => SpawnManager.GetEntity<SpawnedBionic>(e => e.UniqueId == 1u));
    }

    [Fact]
    public void TryGetEntities_WaitsForLockHeldByAnotherThread()
    {
        AssertReadWaitsForLock(() => SpawnManager.TryGetEntities<SpawnedBionic>(out _));
    }

    [Fact]
    public void SpawnEvent_FiresAfterTheLockIsReleased()
    {
        var otherThreadFinishedDuringEvent = false;

        void OnSpawnPortal(SpawnedPortal portal)
        {
            // Runs while the spawn is being published. If the lock were still held, this read could not finish.
            var reader = Task.Run(() => SpawnManager.TryGetEntities<SpawnedPortal>(out _));
            otherThreadFinishedDuringEvent = reader.Wait(TimeSpan.FromSeconds(2));
        }

        Action<SpawnedPortal> handler = OnSpawnPortal;
        EventManager.SubscribeEvent("OnSpawnPortal", handler);
        try
        {
            using var packet = new Packet(0x3001);
            packet.WriteUInt(PortalRefId); // ref object id (read by Parse)
            packet.WriteUInt(PortalUniqueId); // portal unique id (read by SpawnedPortal.FromPacket)
            packet.WriteUShort(1); // region
            packet.WriteFloat(10f); // x
            packet.WriteFloat(0f); // z
            packet.WriteFloat(20f); // y
            packet.WriteShort(0); // angle
            packet.WriteByte(1); // state byte (read by Parse when not a group packet)
            packet.Lock();

            SpawnManager.Parse(packet);
        }
        finally
        {
            EventManager.UnsubscribeEvent("OnSpawnPortal", handler);
        }

        Assert.True(
            SpawnManager.TryGetEntity<SpawnedPortal>(PortalUniqueId, out _),
            "the portal was not added by Parse"
        );
        Assert.True(
            otherThreadFinishedDuringEvent,
            "another thread could not read SpawnManager while the spawn event fired (event was fired under the lock)"
        );
    }

    [Fact]
    public void ConcurrentAddRemoveAndRead_NeverThrows()
    {
        var failures = new ConcurrentQueue<Exception>();
        var stopAt = DateTime.UtcNow.AddSeconds(5);
        var workers = new List<Task>();

        for (var worker = 0; worker < 8; worker++)
        {
            var role = worker % 4;
            var seed = worker;
            var task = Task.Run(() =>
            {
                var random = new Random(seed);
                try
                {
                    while (DateTime.UtcNow < stopAt)
                    {
                        var uniqueId = (uint)random.Next(1, 200);
                        switch (role)
                        {
                            case 0:
                                SpawnManager.AddForTesting(new SpawnedBionic(1) { UniqueId = uniqueId });
                                break;
                            case 1:
                                SpawnManager.TryRemove(uniqueId, out _);
                                break;
                            case 2:
                                SpawnManager.GetEntity<SpawnedBionic>(uniqueId);
                                break;
                            default:
                                if (SpawnManager.TryGetEntities<SpawnedBionic>(out var entities))
                                {
                                    foreach (var entity in entities)
                                        _ = entity.UniqueId;
                                }
                                break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    failures.Enqueue(ex);
                }
            });

            workers.Add(task);
        }

        Task.WaitAll(workers.ToArray());

        Assert.Empty(failures);
    }

    private static void AssertReadWaitsForLock(Action read)
    {
        var started = new ManualResetEventSlim(false);
        var finished = new ManualResetEventSlim(false);

        lock (SpawnManager.LockForTesting)
        {
            _ = Task.Run(() =>
            {
                started.Set();
                read();
                finished.Set();
            });

            // Only a reader that has started and still not finished proves it waits for the lock.
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)), "the reader thread never started");
            Assert.False(
                finished.Wait(TimeSpan.FromMilliseconds(300)),
                "the read completed while another thread held the SpawnManager lock"
            );
        }

        Assert.True(finished.Wait(TimeSpan.FromSeconds(5)), "the read never completed after the lock was released");
    }
}

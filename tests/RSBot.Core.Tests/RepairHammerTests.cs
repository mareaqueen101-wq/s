using System;
using Newtonsoft.Json;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.PlayerConfigProfile;
using Xunit;

namespace RSBot.Core.Tests;

public class RepairHammerTests
{
    [Fact]
    public void ProtectionConfig_AutoRepairDefaultsToFalse_AndRoundTripsJson()
    {
        var defaults = new ProtectionConfig();
        Assert.False(defaults.AutoRepairWeaponWithHammer);

        defaults.AutoRepairWeaponWithHammer = true;
        var json = JsonConvert.SerializeObject(defaults);
        var restored = JsonConvert.DeserializeObject<ProtectionConfig>(json);

        Assert.NotNull(restored);
        Assert.True(restored.AutoRepairWeaponWithHammer);

        var legacy = JsonConvert.DeserializeObject<ProtectionConfig>("{\"CheckDurability\":true}");
        Assert.NotNull(legacy);
        Assert.True(legacy.CheckDurability);
        Assert.False(legacy.AutoRepairWeaponWithHammer);
    }

    [Theory]
    [InlineData(11, 100, false)]
    [InlineData(10, 100, false)]
    [InlineData(9, 100, true)]
    [InlineData(0, 100, true)]
    [InlineData(5, 50, false)]
    [InlineData(4, 50, true)]
    public void ShouldTriggerRepair_EnforcesStrictLessThanTenPercent(uint current, double maximum, bool expected)
    {
        var snapshot = new DurabilitySnapshot(current, maximum, maximum > 0);
        Assert.Equal(expected, WeaponDurabilityHelper.ShouldTriggerRepair(snapshot));
    }

    [Theory]
    [InlineData(0f, 0f, 0)]
    [InlineData(-10f, 50f, 0)]
    [InlineData(80f, 40f, 0)]
    [InlineData(float.NaN, 50f, 0)]
    [InlineData(40f, float.PositiveInfinity, 0)]
    public void CalculateMaximumDurability_RejectsInvalidBounds(float durLow, float durHigh, byte variance)
    {
        var maxDur = WeaponDurabilityHelper.CalculateMaximumDurability(durLow, durHigh, variance);
        Assert.Equal(0.0, maxDur);

        var snapshot = new DurabilitySnapshot(0, maxDur, maxDur > 0.0);
        Assert.False(snapshot.IsValid);
        Assert.False(WeaponDurabilityHelper.ShouldTriggerRepair(snapshot));
    }

    [Fact]
    public void CalculateMaximumDurability_AppliesVarianceAndMagicOptions()
    {
        // Matches RefObjItem.cs reference example: Min=46, Max=68, Variance=27 -> 65.
        var baseDur = WeaponDurabilityHelper.CalculateMaximumDurability(46f, 68f, 27);
        Assert.Equal(65.0, baseDur);

        var boosted = WeaponDurabilityHelper.CalculateMaximumDurability(46f, 68f, 27, 100.0, 0.0);
        Assert.Equal(130.0, boosted);

        var reduced = WeaponDurabilityHelper.CalculateMaximumDurability(46f, 68f, 27, 0.0, 20.0);
        Assert.Equal(52.0, reduced);
    }

    [Fact]
    public void IsEquippedWeapon_RejectsNull()
    {
        Assert.False(WeaponDurabilityHelper.IsEquippedWeapon(null));
    }

    [Fact]
    public void RepairHammerStateTracker_BlocksDuplicateAttemptsWhilePending()
    {
        var tracker = new RepairHammerStateTracker(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));
        var start = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 3, 5, start);
        Assert.True(tracker.IsPending);
        Assert.False(tracker.CanAttempt(1001, 5, start.AddSeconds(1)));

        Assert.Throws<InvalidOperationException>(() =>
            tracker.BeginAttempt(6, 1001, 5, 13, 2001, 3, 5, start.AddSeconds(1))
        );

        // Delayed packet before timeout keeps pending without failing or re-triggering.
        var interim = tracker.EvaluatePending(true, true, 1001, 5, true, 3, 5, start.AddSeconds(5));
        Assert.Equal(RepairEvaluationOutcome.None, interim);
        Assert.True(tracker.IsPending);
    }

    [Fact]
    public void RepairHammerStateTracker_ConfirmsSuccessOnlyAfterDurabilityIncreaseAndConsumption()
    {
        var tracker = new RepairHammerStateTracker(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));
        var start = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 2, 2, start);

        // Consumption without durability increase yet must remain pending.
        tracker.MarkUseItemEvent(13);
        var onlyConsumed = tracker.EvaluatePending(true, true, 1001, 5, true, 1, 1, start.AddSeconds(1));
        Assert.Equal(RepairEvaluationOutcome.None, onlyConsumed);

        // Durability increased plus confirmed consumption -> Succeeded.
        var outcome = tracker.EvaluatePending(true, true, 1001, 65, true, 1, 1, start.AddSeconds(2));
        Assert.Equal(RepairEvaluationOutcome.Succeeded, outcome);
        Assert.False(tracker.IsPending);
        Assert.True(tracker.CanAttempt(1001, 65, start.AddSeconds(3)));
    }

    [Fact]
    public void RepairHammerStateTracker_HandlesTimeoutAndBackoffWithoutInfiniteRetries()
    {
        var sync = TimeSpan.FromSeconds(10);
        var retry = TimeSpan.FromSeconds(30);
        var backoff = TimeSpan.FromMinutes(5);
        var tracker = new RepairHammerStateTracker(sync, retry, backoff);
        var start = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 2, 2, start);
        var failedFirst = tracker.EvaluatePending(true, true, 1001, 5, true, 2, 2, start.AddSeconds(10));
        Assert.Equal(RepairEvaluationOutcome.Failed, failedFirst);
        Assert.False(tracker.IsPending);
        Assert.False(tracker.CanAttempt(1001, 5, start.AddSeconds(20)));
        Assert.True(tracker.CanAttempt(1001, 5, start.AddSeconds(41)));

        // Second consecutive failure for identical weapon & durability triggers extended backoff.
        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 2, 2, start.AddSeconds(41));
        var failedSecond = tracker.EvaluatePending(true, true, 1001, 5, true, 2, 2, start.AddSeconds(51));
        Assert.Equal(RepairEvaluationOutcome.Failed, failedSecond);
        Assert.False(tracker.CanAttempt(1001, 5, start.AddMinutes(3)));
        Assert.True(tracker.CanAttempt(1001, 5, start.AddMinutes(6)));
    }

    [Fact]
    public void RepairHammerStateTracker_HandlesWeaponChangeAndDisableDuringPending()
    {
        var tracker = new RepairHammerStateTracker();
        var start = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 1, 1, start);
        var changed = tracker.EvaluatePending(true, true, 2002, 50, true, 1, 1, start.AddSeconds(1));
        Assert.Equal(RepairEvaluationOutcome.WeaponChanged, changed);
        Assert.False(tracker.IsPending);

        tracker.BeginAttempt(6, 2002, 4, 13, 2001, 1, 1, start.AddSeconds(2));
        var disabled = tracker.EvaluatePending(false, true, 2002, 4, true, 1, 1, start.AddSeconds(3));
        Assert.Equal(RepairEvaluationOutcome.Disabled, disabled);
        Assert.False(tracker.IsPending);
    }

    [Fact]
    public void RepairHammerStateTracker_AcceptsDelayedDurabilityIncreaseAfterTimeout()
    {
        var tracker = new RepairHammerStateTracker(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30));
        var start = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);

        tracker.BeginAttempt(6, 1001, 5, 13, 2001, 2, 2, start);
        tracker.MarkDurabilityUpdate(6, 1001, 65);
        var outcome = tracker.EvaluatePending(true, true, 1001, 65, true, 2, 2, start.AddSeconds(10));
        Assert.Equal(RepairEvaluationOutcome.Succeeded, outcome);
        Assert.False(tracker.IsPending);
    }

    [Fact]
    public void RepairHammerStateTracker_IgnoresZeroItemCountCrashAndCountsSafely()
    {
        Assert.Equal(0, WeaponDurabilityHelper.CountTotalAmount(null));
        Assert.Empty(WeaponDurabilityHelper.GetUsableRepairHammers(null, 13));
    }
}

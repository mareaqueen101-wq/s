using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core.Client.ReferenceObjects;

namespace RSBot.Core.Objects.Inventory;

public readonly struct DurabilitySnapshot
{
    public DurabilitySnapshot(uint current, double maximum, bool isValid)
    {
        Current = current;
        Maximum = maximum;
        IsValid = isValid;
        Percentage = isValid && maximum > 0 ? current / maximum * 100.0 : -1.0;
    }

    public uint Current { get; }
    public double Maximum { get; }
    public double Percentage { get; }
    public bool IsValid { get; }

    public double DisplayPercentage => IsValid ? Math.Clamp(Percentage, 0.0, 100.0) : -1.0;
}

public enum RepairHammerStatus
{
    Disabled,
    Monitoring,
    BelowThreshold,
    HammerUnavailable,
    InProgress,
    Succeeded,
    Failed,
}

public enum RepairEvaluationOutcome
{
    None,
    Succeeded,
    Failed,
    WeaponChanged,
    Disabled,
}

public sealed class RepairAttemptSnapshot
{
    public RepairAttemptSnapshot(
        byte weaponSlot,
        uint weaponItemId,
        uint previousDurability,
        byte hammerSlot,
        uint hammerItemId,
        ushort previousHammerAmount,
        int previousTotalHammerCount,
        DateTime startedUtc
    )
    {
        WeaponSlot = weaponSlot;
        WeaponItemId = weaponItemId;
        PreviousDurability = previousDurability;
        HammerSlot = hammerSlot;
        HammerItemId = hammerItemId;
        PreviousHammerAmount = previousHammerAmount;
        PreviousTotalHammerCount = previousTotalHammerCount;
        StartedUtc = startedUtc;
    }

    public byte WeaponSlot { get; }
    public uint WeaponItemId { get; }
    public uint PreviousDurability { get; }
    public byte HammerSlot { get; }
    public uint HammerItemId { get; }
    public ushort PreviousHammerAmount { get; }
    public int PreviousTotalHammerCount { get; }
    public DateTime StartedUtc { get; }
    public bool HammerConsumedConfirmed { get; set; }
    public bool DurabilityIncreasedConfirmed { get; set; }
    public bool SendReturnedFalse { get; set; }
}

/// <summary>
/// Pure helper methods for equipped weapon durability calculation, Repair Hammer selection,
/// and duplicate-safe repair state transitions.
/// </summary>
public static class WeaponDurabilityHelper
{
    public const byte PrimaryWeaponSlot = 6;
    public const double DefaultRepairThresholdPercent = 10.0;
    public const string MaterialDecreaseMaxDurability = "MATTR_DEC_MAXDUR";

    /// <summary>
    /// Matches Silkroad's Repair Hammer item type used by <c>DurabilityLowHandler</c>.
    /// </summary>
    public static readonly TypeIdFilter RepairHammerFilter = new(3, 3, 13, 7);

    /// <summary>
    /// Calculates maximum durability from reference bounds, natural durability variance, and magic options.
    /// Returns 0 when reference data is missing or invalid.
    /// </summary>
    public static double CalculateMaximumDurability(
        float durLow,
        float durHigh,
        byte durabilityVariance,
        double magicDurabilityIncreasePercent = 0.0,
        double magicMaxDurabilityDecreasePercent = 0.0
    )
    {
        if (
            float.IsNaN(durLow)
            || float.IsNaN(durHigh)
            || float.IsInfinity(durLow)
            || float.IsInfinity(durHigh)
            || durLow <= 0f
            || durHigh <= 0f
            || durHigh < durLow
        )
        {
            return 0.0;
        }

        var clampedVariance = Math.Min(durabilityVariance, (byte)31);
        var ratio = clampedVariance / 31.0;
        var baseMax = Math.Round(durLow + (durHigh - durLow) * ratio);

        if (magicDurabilityIncreasePercent > 0.0 && double.IsFinite(magicDurabilityIncreasePercent))
            baseMax *= 1.0 + magicDurabilityIncreasePercent / 100.0;

        if (magicMaxDurabilityDecreasePercent > 0.0 && double.IsFinite(magicMaxDurabilityDecreasePercent))
            baseMax *= Math.Max(0.0, 1.0 - magicMaxDurabilityDecreasePercent / 100.0);

        var finalMax = Math.Round(baseMax);
        return double.IsFinite(finalMax) && finalMax > 0.0 ? finalMax : 0.0;
    }

    public static DurabilitySnapshot Calculate(InventoryItem weapon)
    {
        if (weapon == null || weapon.Record == null || !weapon.Record.IsWeapon)
            return new DurabilitySnapshot(0, 0, false);

        double increasePercent = 0.0;
        double decreasePercent = 0.0;

        if (weapon.MagicOptions != null)
        {
            foreach (var opt in weapon.MagicOptions)
            {
                var group = opt?.Record?.Group;
                if (string.IsNullOrEmpty(group))
                    continue;

                if (string.Equals(group, RefMagicOpt.MaterialDurability, StringComparison.OrdinalIgnoreCase))
                    increasePercent += opt.Value;
                else if (string.Equals(group, MaterialDecreaseMaxDurability, StringComparison.OrdinalIgnoreCase))
                    decreasePercent += opt.Value;
            }
        }

        var maxDurability = CalculateMaximumDurability(
            weapon.Record.Dur_L,
            weapon.Record.Dur_U,
            weapon.Attributes[ItemAttributesInfo.WeaponDurability],
            increasePercent,
            decreasePercent
        );

        return new DurabilitySnapshot(weapon.Durability, maxDurability, maxDurability > 0.0);
    }

    /// <summary>
    /// Returns true only when durability data is valid and strictly below <paramref name="thresholdPercent"/>.
    /// </summary>
    public static bool ShouldTriggerRepair(
        DurabilitySnapshot snapshot,
        double thresholdPercent = DefaultRepairThresholdPercent
    )
    {
        if (!snapshot.IsValid || snapshot.Maximum <= 0.0)
            return false;

        if (double.IsNaN(thresholdPercent) || double.IsInfinity(thresholdPercent) || thresholdPercent <= 0.0)
            return false;

        return snapshot.Percentage < thresholdPercent;
    }

    public static bool IsEquippedWeapon(InventoryItem item)
    {
        return item != null && item.Slot == PrimaryWeaponSlot && item.Record != null && item.Record.IsWeapon;
    }

    public static bool IsUsableRepairHammer(InventoryItem item, byte normalInventoryMinSlot)
    {
        if (item == null || item.Slot < normalInventoryMinSlot || item.Amount == 0)
            return false;

        var record = item.Record;
        if (record == null || !RepairHammerFilter.EqualsRefItem(record))
            return false;

        return (record.CanUse & ObjectUseType.Yes) != 0;
    }

    public static List<InventoryItem> GetUsableRepairHammers(
        IEnumerable<InventoryItem> items,
        byte normalInventoryMinSlot,
        ICollection<string> preferredCodeNames = null
    )
    {
        if (items == null)
            return new List<InventoryItem>();

        var usable = items.Where(i => IsUsableRepairHammer(i, normalInventoryMinSlot));
        if (preferredCodeNames != null && preferredCodeNames.Count > 0)
        {
            return usable
                .OrderByDescending(i => preferredCodeNames.Contains(i.Record.CodeName))
                .ThenBy(i => i.Slot)
                .ToList();
        }

        return usable.OrderBy(i => i.Slot).ToList();
    }

    public static int CountTotalAmount(IEnumerable<InventoryItem> items)
    {
        if (items == null)
            return 0;

        var total = 0;
        foreach (var item in items)
        {
            if (item != null)
                total += item.Amount;
        }

        return total;
    }
}

/// <summary>
/// Thread-safe pending-attempt and failure-backoff tracker ensuring at most one active Repair Hammer
/// operation and preventing duplicate consumption during delayed packet updates.
/// </summary>
public sealed class RepairHammerStateTracker
{
    public static readonly TimeSpan DefaultSyncTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan DefaultRetryCooldown = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultUnrepairableBackoff = TimeSpan.FromMinutes(5);

    private readonly TimeSpan _syncTimeout;
    private readonly TimeSpan _retryCooldown;
    private readonly TimeSpan _unrepairableBackoff;

    private RepairAttemptSnapshot _pending;
    private DateTime _nextAllowedAttemptUtc = DateTime.MinValue;
    private uint _lastFailedWeaponItemId;
    private uint _lastFailedDurability;
    private int _consecutiveFailuresForSameState;

    public RepairHammerStateTracker(
        TimeSpan? syncTimeout = null,
        TimeSpan? retryCooldown = null,
        TimeSpan? unrepairableBackoff = null
    )
    {
        _syncTimeout = syncTimeout ?? DefaultSyncTimeout;
        _retryCooldown = retryCooldown ?? DefaultRetryCooldown;
        _unrepairableBackoff = unrepairableBackoff ?? DefaultUnrepairableBackoff;
    }

    public bool IsPending => _pending != null;

    public RepairAttemptSnapshot PendingAttempt => _pending;

    public DateTime NextAllowedAttemptUtc => _nextAllowedAttemptUtc;

    public bool CanAttempt(uint weaponItemId, uint currentDurability, DateTime nowUtc)
    {
        if (_pending != null)
            return false;

        if (weaponItemId != _lastFailedWeaponItemId || currentDurability != _lastFailedDurability)
            return true;

        return nowUtc >= _nextAllowedAttemptUtc;
    }

    public RepairAttemptSnapshot BeginAttempt(
        byte weaponSlot,
        uint weaponItemId,
        uint currentDurability,
        byte hammerSlot,
        uint hammerItemId,
        ushort hammerAmount,
        int totalHammerCount,
        DateTime nowUtc
    )
    {
        if (_pending != null)
            throw new InvalidOperationException("A repair attempt is already pending.");

        _pending = new RepairAttemptSnapshot(
            weaponSlot,
            weaponItemId,
            currentDurability,
            hammerSlot,
            hammerItemId,
            hammerAmount,
            totalHammerCount,
            nowUtc
        );
        return _pending;
    }

    public void MarkUseItemEvent(byte slot)
    {
        if (_pending != null && _pending.HammerSlot == slot)
            _pending.HammerConsumedConfirmed = true;
    }

    public void MarkDurabilityUpdate(byte slot, uint weaponItemId, uint newDurability)
    {
        if (_pending == null || _pending.WeaponSlot != slot || _pending.WeaponItemId != weaponItemId)
            return;

        if (newDurability > _pending.PreviousDurability)
            _pending.DurabilityIncreasedConfirmed = true;
    }

    public void MarkSendReturnedFalse()
    {
        if (_pending != null)
            _pending.SendReturnedFalse = true;
    }

    public void ResetFailureBackoffIfChanged(uint weaponItemId, uint currentDurability)
    {
        if (weaponItemId != _lastFailedWeaponItemId || currentDurability != _lastFailedDurability)
        {
            _lastFailedWeaponItemId = 0;
            _lastFailedDurability = 0;
            _consecutiveFailuresForSameState = 0;
            _nextAllowedAttemptUtc = DateTime.MinValue;
        }
    }

    public RepairEvaluationOutcome CancelPending(bool disabled = false)
    {
        if (_pending == null)
            return RepairEvaluationOutcome.None;

        _pending = null;
        return disabled ? RepairEvaluationOutcome.Disabled : RepairEvaluationOutcome.WeaponChanged;
    }

    public RepairEvaluationOutcome EvaluatePending(
        bool optionEnabled,
        bool weaponPresent,
        uint currentWeaponItemId,
        uint currentDurability,
        bool hammerSlotStillMatches,
        ushort currentHammerSlotAmount,
        int currentTotalHammerCount,
        DateTime nowUtc
    )
    {
        var pending = _pending;
        if (pending == null)
            return RepairEvaluationOutcome.None;

        if (!optionEnabled)
        {
            _pending = null;
            return RepairEvaluationOutcome.Disabled;
        }

        if (!weaponPresent || currentWeaponItemId != pending.WeaponItemId)
        {
            _pending = null;
            return RepairEvaluationOutcome.WeaponChanged;
        }

        if (currentDurability > pending.PreviousDurability)
            pending.DurabilityIncreasedConfirmed = true;

        var hammerConsumed =
            pending.HammerConsumedConfirmed
            || currentTotalHammerCount < pending.PreviousTotalHammerCount
            || !hammerSlotStillMatches
            || currentHammerSlotAmount < pending.PreviousHammerAmount;

        if (hammerConsumed)
            pending.HammerConsumedConfirmed = true;

        if (pending.DurabilityIncreasedConfirmed && pending.HammerConsumedConfirmed)
        {
            ClearPendingSuccess();
            return RepairEvaluationOutcome.Succeeded;
        }

        if (nowUtc - pending.StartedUtc < _syncTimeout)
            return RepairEvaluationOutcome.None;

        // Bounded sync window elapsed.
        if (pending.DurabilityIncreasedConfirmed)
        {
            ClearPendingSuccess();
            return RepairEvaluationOutcome.Succeeded;
        }

        RecordFailure(pending.WeaponItemId, pending.PreviousDurability, nowUtc);
        return RepairEvaluationOutcome.Failed;
    }

    public void FailPending(DateTime nowUtc)
    {
        if (_pending == null)
            return;

        RecordFailure(_pending.WeaponItemId, _pending.PreviousDurability, nowUtc);
    }

    private void ClearPendingSuccess()
    {
        _pending = null;
        _lastFailedWeaponItemId = 0;
        _lastFailedDurability = 0;
        _consecutiveFailuresForSameState = 0;
        _nextAllowedAttemptUtc = DateTime.MinValue;
    }

    private void RecordFailure(uint weaponItemId, uint durability, DateTime nowUtc)
    {
        _pending = null;

        if (_lastFailedWeaponItemId == weaponItemId && _lastFailedDurability == durability)
            _consecutiveFailuresForSameState++;
        else
            _consecutiveFailuresForSameState = 1;

        _lastFailedWeaponItemId = weaponItemId;
        _lastFailedDurability = durability;

        var cooldown = _consecutiveFailuresForSameState >= 2 ? _unrepairableBackoff : _retryCooldown;
        _nextAllowedAttemptUtc = nowUtc + cooldown;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;

namespace RSBot.Protection.Components.Player;

public readonly struct RepairHammerUiSnapshot
{
    public RepairHammerUiSnapshot(
        RepairHammerStatus status,
        bool hasWeapon,
        DurabilitySnapshot durability,
        int hammerCount,
        string statusText
    )
    {
        Status = status;
        HasWeapon = hasWeapon;
        Durability = durability;
        HammerCount = hammerCount;
        StatusText = statusText;
    }

    public RepairHammerStatus Status { get; }
    public bool HasWeapon { get; }
    public DurabilitySnapshot Durability { get; }
    public int HammerCount { get; }
    public string StatusText { get; }
}

/// <summary>
/// Event-driven Protection handler that monitors the equipped primary weapon (slot 6)
/// and uses one valid Repair Hammer when durability drops strictly below 10%.
/// Enforces single-pending execution, authoritative durability verification, and rate-limited logging.
/// </summary>
public static class RepairHammerHandler
{
    private const string PluginLangKey = "RSBot.Protection";
    private const int PeriodicCheckIntervalMs = 2000;
    private static readonly TimeSpan LogThrottleInterval = TimeSpan.FromSeconds(30);

    private static readonly object _sync = new();
    private static readonly RepairHammerStateTracker _tracker = new();
    private static readonly Dictionary<string, DateTime> _lastLogUtc = new();

    private static readonly Action<byte, uint> _durabilityHandler = OnUpdateItemDurability;
    private static readonly Action<byte> _updateItemHandler = OnUpdateInventoryItem;
    private static readonly Action<byte> _useItemHandler = OnUseItem;

    private static bool _initialized;
    private static DateTime _lastPeriodicCheckUtc = DateTime.MinValue;
    private static RepairHammerUiSnapshot _currentSnapshot = new(
        RepairHammerStatus.Disabled,
        false,
        new DurabilitySnapshot(0, 0, false),
        0,
        "Disabled"
    );

    public static event Action<RepairHammerUiSnapshot> SnapshotChanged;

    public static RepairHammerUiSnapshot CurrentSnapshot
    {
        get
        {
            lock (_sync)
                return _currentSnapshot;
        }
    }

    public static void Initialize()
    {
        lock (_sync)
        {
            if (_initialized)
                return;

            _initialized = true;
        }

        EventManager.SubscribeEvent("OnTick", OnTick);
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnUpdateItemDurability", _durabilityHandler);
        EventManager.SubscribeEvent("OnUpdateInventoryItem", _updateItemHandler);
        EventManager.SubscribeEvent("OnInventoryUpdate", OnInventoryUpdate);
        EventManager.SubscribeEvent("OnUseItem", _useItemHandler);

        Evaluate(allowStartAttempt: false, forceNotify: true);
    }

    public static void Shutdown()
    {
        lock (_sync)
        {
            if (!_initialized)
                return;

            _initialized = false;
            _tracker.CancelPending(disabled: true);
        }

        EventManager.UnsubscribeEvent("OnTick", OnTick);
        EventManager.UnsubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.UnsubscribeEvent("OnUpdateItemDurability", _durabilityHandler);
        EventManager.UnsubscribeEvent("OnUpdateInventoryItem", _updateItemHandler);
        EventManager.UnsubscribeEvent("OnInventoryUpdate", OnInventoryUpdate);
        EventManager.UnsubscribeEvent("OnUseItem", _useItemHandler);
    }

    public static void OnSettingChanged()
    {
        if (!IsEnabled())
        {
            var cancelledPending = false;
            lock (_sync)
            {
                if (_tracker.IsPending)
                {
                    _tracker.CancelPending(disabled: true);
                    cancelledPending = true;
                }
            }

            if (cancelledPending)
            {
                LogWarningThrottled(
                    "disabled_pending",
                    "RepairHammerLogDisabledPending",
                    "[Protection] Automatic Repair Hammer disabled during a pending repair operation.",
                    throttle: false
                );
            }
        }

        Evaluate(allowStartAttempt: IsEnabled(), forceNotify: true);
    }

    public static void RefreshSnapshot()
    {
        Evaluate(allowStartAttempt: false, forceNotify: true);
    }

    private static void OnLoadCharacter()
    {
        lock (_sync)
        {
            _tracker.CancelPending(disabled: true);
            _lastLogUtc.Clear();
            _lastPeriodicCheckUtc = DateTime.MinValue;
        }

        Evaluate(allowStartAttempt: false, forceNotify: true);
    }

    private static void OnTick()
    {
        if (!Game.Ready || Game.Player?.Inventory == null)
            return;

        if (!IsEnabled())
        {
            HandleDisabledIfPending();
            return;
        }

        var now = DateTime.UtcNow;
        bool isPending;
        lock (_sync)
        {
            isPending = _tracker.IsPending;
            if (!isPending && (now - _lastPeriodicCheckUtc).TotalMilliseconds < PeriodicCheckIntervalMs)
                return;

            _lastPeriodicCheckUtc = now;
        }

        Evaluate(allowStartAttempt: !isPending, forceNotify: false);
    }

    private static void OnUpdateItemDurability(byte slot, uint durability)
    {
        if (slot != WeaponDurabilityHelper.PrimaryWeaponSlot)
            return;

        var weapon = GetEquippedWeapon();
        if (weapon != null)
        {
            lock (_sync)
                _tracker.MarkDurabilityUpdate(slot, weapon.ItemId, durability);
        }

        Evaluate(allowStartAttempt: IsEnabled(), forceNotify: true);
    }

    private static void OnUpdateInventoryItem(byte slot)
    {
        if (slot == WeaponDurabilityHelper.PrimaryWeaponSlot)
        {
            Evaluate(allowStartAttempt: IsEnabled(), forceNotify: true);
            return;
        }

        bool isRelevant;
        lock (_sync)
            isRelevant = _tracker.IsPending || slot >= CharacterInventory.NORMAL_PART_MIN_SLOT;

        if (isRelevant)
            Evaluate(allowStartAttempt: IsEnabled(), forceNotify: false);
    }

    private static void OnInventoryUpdate()
    {
        Evaluate(allowStartAttempt: IsEnabled(), forceNotify: false);
    }

    private static void OnUseItem(byte slot)
    {
        bool matchesPending;
        lock (_sync)
        {
            matchesPending = _tracker.IsPending && _tracker.PendingAttempt?.HammerSlot == slot;
            if (matchesPending)
                _tracker.MarkUseItemEvent(slot);
        }

        if (matchesPending)
            Evaluate(allowStartAttempt: false, forceNotify: true);
    }

    private static void HandleDisabledIfPending()
    {
        var cancelled = false;
        RepairHammerUiSnapshot snapshot;

        lock (_sync)
        {
            if (_tracker.IsPending)
            {
                _tracker.CancelPending(disabled: true);
                cancelled = true;
            }

            if (!cancelled && _currentSnapshot.Status == RepairHammerStatus.Disabled)
                return;

            snapshot = BuildSnapshot(RepairHammerStatus.Disabled, false, new DurabilitySnapshot(0, 0, false), 0);
            _currentSnapshot = snapshot;
        }

        if (cancelled)
        {
            LogWarningThrottled(
                "disabled_pending",
                "RepairHammerLogDisabledPending",
                "[Protection] Automatic Repair Hammer disabled during a pending repair operation.",
                throttle: false
            );
        }

        SnapshotChanged?.Invoke(snapshot);
    }

    private static void Evaluate(bool allowStartAttempt, bool forceNotify)
    {
        RepairAttemptSnapshot attemptToDispatch = null;
        RepairHammerUiSnapshot nextSnapshot;
        bool shouldNotify;
        var pendingOutcome = RepairEvaluationOutcome.None;
        string weaponNameForLog = null;
        DurabilitySnapshot weaponDurabilityForLog = default;
        byte hammerSlotForLog = 0;

        var enabled = IsEnabled();
        var weapon = GetEquippedWeapon();
        var hasWeapon = WeaponDurabilityHelper.IsEquippedWeapon(weapon);
        var durability = hasWeapon ? WeaponDurabilityHelper.Calculate(weapon) : new DurabilitySnapshot(0, 0, false);
        var shouldTrigger = WeaponDurabilityHelper.ShouldTriggerRepair(durability);
        var hammers = GetUsableHammersSafe();
        var totalHammerCount = WeaponDurabilityHelper.CountTotalAmount(hammers);
        var now = DateTime.UtcNow;

        lock (_sync)
        {
            if (!enabled)
            {
                if (_tracker.IsPending)
                    pendingOutcome = _tracker.CancelPending(disabled: true);

                nextSnapshot = BuildSnapshot(RepairHammerStatus.Disabled, hasWeapon, durability, totalHammerCount);
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else if (_tracker.IsPending)
            {
                var pending = _tracker.PendingAttempt;
                var slotItem = GetItemAtSafe(pending.HammerSlot);
                var hammerSlotMatches =
                    slotItem != null && slotItem.ItemId == pending.HammerItemId && slotItem.Amount > 0;
                var hammerSlotAmount = hammerSlotMatches ? slotItem.Amount : (ushort)0;

                pendingOutcome = _tracker.EvaluatePending(
                    optionEnabled: true,
                    weaponPresent: hasWeapon,
                    currentWeaponItemId: hasWeapon ? weapon.ItemId : 0,
                    currentDurability: hasWeapon ? weapon.Durability : 0,
                    hammerSlotStillMatches: hammerSlotMatches,
                    currentHammerSlotAmount: hammerSlotAmount,
                    currentTotalHammerCount: totalHammerCount,
                    nowUtc: now
                );

                weaponNameForLog = hasWeapon ? GetItemDisplayName(weapon) : string.Empty;
                weaponDurabilityForLog = durability;

                var status = pendingOutcome switch
                {
                    RepairEvaluationOutcome.Succeeded => RepairHammerStatus.Succeeded,
                    RepairEvaluationOutcome.Failed => RepairHammerStatus.Failed,
                    RepairEvaluationOutcome.WeaponChanged => RepairHammerStatus.Monitoring,
                    RepairEvaluationOutcome.Disabled => RepairHammerStatus.Disabled,
                    _ => RepairHammerStatus.InProgress,
                };

                nextSnapshot = BuildSnapshot(status, hasWeapon, durability, totalHammerCount);
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else if (!hasWeapon || !durability.IsValid || !shouldTrigger)
            {
                if (hasWeapon)
                    _tracker.ResetFailureBackoffIfChanged(weapon.ItemId, weapon.Durability);

                nextSnapshot = BuildSnapshot(RepairHammerStatus.Monitoring, hasWeapon, durability, totalHammerCount);
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else if (hammers.Count == 0)
            {
                weaponNameForLog = GetItemDisplayName(weapon);
                weaponDurabilityForLog = durability;
                nextSnapshot = BuildSnapshot(
                    RepairHammerStatus.HammerUnavailable,
                    hasWeapon,
                    durability,
                    totalHammerCount
                );
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else if (!_tracker.CanAttempt(weapon.ItemId, weapon.Durability, now))
            {
                nextSnapshot = BuildSnapshot(RepairHammerStatus.Failed, hasWeapon, durability, totalHammerCount);
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else if (allowStartAttempt && CanPlayerUseItemNow())
            {
                var hammer = hammers[0];
                attemptToDispatch = _tracker.BeginAttempt(
                    weapon.Slot,
                    weapon.ItemId,
                    weapon.Durability,
                    hammer.Slot,
                    hammer.ItemId,
                    hammer.Amount,
                    totalHammerCount,
                    now
                );

                weaponNameForLog = GetItemDisplayName(weapon);
                weaponDurabilityForLog = durability;
                hammerSlotForLog = hammer.Slot;

                nextSnapshot = BuildSnapshot(RepairHammerStatus.InProgress, hasWeapon, durability, totalHammerCount);
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
            else
            {
                weaponNameForLog = GetItemDisplayName(weapon);
                weaponDurabilityForLog = durability;
                nextSnapshot = BuildSnapshot(
                    RepairHammerStatus.BelowThreshold,
                    hasWeapon,
                    durability,
                    totalHammerCount
                );
                shouldNotify = forceNotify || HasSnapshotChanged(_currentSnapshot, nextSnapshot);
                _currentSnapshot = nextSnapshot;
            }
        }

        EmitLogsForTransition(
            pendingOutcome,
            nextSnapshot.Status,
            attemptToDispatch != null,
            weaponNameForLog,
            weaponDurabilityForLog,
            hammerSlotForLog
        );

        if (shouldNotify)
            SnapshotChanged?.Invoke(nextSnapshot);

        if (attemptToDispatch != null)
            Task.Run(() => ExecuteRepairUse(attemptToDispatch));
    }

    private static void ExecuteRepairUse(RepairAttemptSnapshot attempt)
    {
        try
        {
            if (!IsEnabled())
            {
                CancelIfStillSameAttempt(attempt, disabled: true);
                return;
            }

            if (!CanPlayerUseItemNow())
            {
                CancelIfStillSameAttempt(attempt, disabled: false, logWeaponChanged: false);
                return;
            }

            var weapon = GetEquippedWeapon();
            if (!WeaponDurabilityHelper.IsEquippedWeapon(weapon) || weapon.ItemId != attempt.WeaponItemId)
            {
                CancelIfStillSameAttempt(attempt, disabled: false, logWeaponChanged: true);
                return;
            }

            var durability = WeaponDurabilityHelper.Calculate(weapon);
            if (!WeaponDurabilityHelper.ShouldTriggerRepair(durability))
            {
                CancelIfStillSameAttempt(attempt, disabled: false, logWeaponChanged: false);
                return;
            }

            var hammer = GetItemAtSafe(attempt.HammerSlot);
            if (
                !WeaponDurabilityHelper.IsUsableRepairHammer(hammer, CharacterInventory.NORMAL_PART_MIN_SLOT)
                || hammer.ItemId != attempt.HammerItemId
            )
            {
                CancelIfStillSameAttempt(attempt, disabled: false, logWeaponChanged: false);
                return;
            }

            var sent = hammer.Use();
            if (!sent)
            {
                lock (_sync)
                {
                    if (ReferenceEquals(_tracker.PendingAttempt, attempt))
                        _tracker.MarkSendReturnedFalse();
                }

                // Wait for the bounded sync window before failing so delayed 0xB04C/0x3052 packets
                // cannot trigger a duplicate Repair Hammer use.
                LogWarningThrottled(
                    "failed",
                    "RepairHammerLogFailed",
                    "[Protection] Repair Hammer use failed or timed out; waiting for inventory sync before retrying."
                );
            }
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                if (ReferenceEquals(_tracker.PendingAttempt, attempt))
                    _tracker.FailPending(DateTime.UtcNow);
            }

            LogWarningThrottled(
                "failed",
                "RepairHammerLogFailed",
                "[Protection] Repair Hammer use failed ({0}).",
                throttle: true,
                ex.Message
            );
            Evaluate(allowStartAttempt: false, forceNotify: true);
        }
    }

    private static void CancelIfStillSameAttempt(
        RepairAttemptSnapshot attempt,
        bool disabled,
        bool logWeaponChanged = false
    )
    {
        var cancelled = false;
        lock (_sync)
        {
            if (ReferenceEquals(_tracker.PendingAttempt, attempt))
            {
                _tracker.CancelPending(disabled);
                cancelled = true;
            }
        }

        if (!cancelled)
            return;

        if (disabled)
        {
            LogWarningThrottled(
                "disabled_pending",
                "RepairHammerLogDisabledPending",
                "[Protection] Automatic Repair Hammer disabled during a pending repair operation.",
                throttle: false
            );
        }
        else if (logWeaponChanged)
        {
            LogWarningThrottled(
                "weapon_changed",
                "RepairHammerLogWeaponChanged",
                "[Protection] Equipped weapon changed before Repair Hammer use could complete.",
                throttle: false
            );
        }

        Evaluate(allowStartAttempt: false, forceNotify: true);
    }

    private static void EmitLogsForTransition(
        RepairEvaluationOutcome pendingOutcome,
        RepairHammerStatus status,
        bool startedAttempt,
        string weaponName,
        DurabilitySnapshot durability,
        byte hammerSlot
    )
    {
        switch (pendingOutcome)
        {
            case RepairEvaluationOutcome.Disabled:
                LogWarningThrottled(
                    "disabled_pending",
                    "RepairHammerLogDisabledPending",
                    "[Protection] Automatic Repair Hammer disabled during a pending repair operation.",
                    throttle: false
                );
                break;

            case RepairEvaluationOutcome.WeaponChanged:
                LogWarningThrottled(
                    "weapon_changed",
                    "RepairHammerLogWeaponChanged",
                    "[Protection] Equipped weapon changed before Repair Hammer use could complete.",
                    throttle: false
                );
                break;

            case RepairEvaluationOutcome.Succeeded:
                LogNotify(
                    "RepairHammerLogSucceeded",
                    "[Protection] Repair Hammer restored {0} durability to {1:0.#}% ({2}/{3:0}).",
                    weaponName,
                    durability.DisplayPercentage,
                    durability.Current,
                    durability.Maximum
                );
                break;

            case RepairEvaluationOutcome.Failed:
                LogWarningThrottled(
                    "failed",
                    "RepairHammerLogFailed",
                    "[Protection] Repair Hammer attempt did not increase weapon durability; retrying after cooldown.",
                    throttle: true
                );
                break;
        }

        if (startedAttempt)
        {
            LogNotify(
                "RepairHammerLogInitiated",
                "[Protection] Using Repair Hammer (slot {0}) for {1} ({2:0.#}% durability).",
                hammerSlot,
                weaponName,
                durability.DisplayPercentage
            );
            return;
        }

        if (status == RepairHammerStatus.HammerUnavailable)
        {
            LogWarningThrottled(
                "not_found",
                "RepairHammerLogNotFound",
                "[Protection] Weapon {0} is at {1:0.#}% durability, but no usable Repair Hammer was found.",
                throttle: true,
                weaponName,
                durability.DisplayPercentage
            );
        }
        else if (status == RepairHammerStatus.BelowThreshold)
        {
            LogWarningThrottled(
                "below_threshold",
                "RepairHammerLogBelowThreshold",
                "[Protection] Equipped weapon {0} durability is below 10% ({1:0.#}%).",
                throttle: true,
                weaponName,
                durability.DisplayPercentage
            );
        }
    }

    private static bool IsEnabled()
    {
        return PlayerConfig.Profile?.Protection?.AutoRepairWeaponWithHammer == true;
    }

    private static bool CanPlayerUseItemNow()
    {
        var player = Game.Player;
        if (!Game.Ready || player?.Inventory == null)
            return false;

        if (player.State.LifeState == LifeState.Dead || player.Exchanging || player.Untouchable)
            return false;

        if (player.State.ScrollState != ScrollState.Cancel)
            return false;

        if (player.InAction || player.Inventory.IsSorting)
            return false;

        return true;
    }

    private static InventoryItem GetEquippedWeapon()
    {
        try
        {
            return Game.Player?.Inventory?.GetItemAt(WeaponDurabilityHelper.PrimaryWeaponSlot);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static InventoryItem GetItemAtSafe(byte slot)
    {
        try
        {
            return Game.Player?.Inventory?.GetItemAt(slot);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static List<InventoryItem> GetUsableHammersSafe()
    {
        try
        {
            var inventory = Game.Player?.Inventory;
            if (inventory == null)
                return new List<InventoryItem>();

            var normalItems = inventory.GetNormalPartItems().ToList();
            var preferred = PlayerConfig.Profile?.Inventory?.AutoUseAccordingToPurpose;
            return WeaponDurabilityHelper.GetUsableRepairHammers(
                normalItems,
                CharacterInventory.NORMAL_PART_MIN_SLOT,
                preferred
            );
        }
        catch (InvalidOperationException)
        {
            return new List<InventoryItem>();
        }
    }

    private static string GetItemDisplayName(InventoryItem item)
    {
        if (item?.Record == null)
            return "weapon";

        var realName = item.Record.GetRealName();
        return string.IsNullOrWhiteSpace(realName) ? item.Record.CodeName : realName;
    }

    private static RepairHammerUiSnapshot BuildSnapshot(
        RepairHammerStatus status,
        bool hasWeapon,
        DurabilitySnapshot durability,
        int hammerCount
    )
    {
        var text = status switch
        {
            RepairHammerStatus.Disabled => Localize("RepairHammerStatusDisabled", "Disabled"),
            RepairHammerStatus.Monitoring => Localize("RepairHammerStatusMonitoring", "Monitoring weapon durability"),
            RepairHammerStatus.BelowThreshold => Localize(
                "RepairHammerStatusBelowThreshold",
                "Weapon durability below threshold"
            ),
            RepairHammerStatus.HammerUnavailable => Localize(
                "RepairHammerStatusUnavailable",
                "Repair Hammer unavailable"
            ),
            RepairHammerStatus.InProgress => Localize("RepairHammerStatusInProgress", "Repair in progress"),
            RepairHammerStatus.Succeeded => Localize("RepairHammerStatusSucceeded", "Repair successful"),
            RepairHammerStatus.Failed => Localize("RepairHammerStatusFailed", "Repair failed"),
            _ => Localize("RepairHammerStatusDisabled", "Disabled"),
        };

        return new RepairHammerUiSnapshot(status, hasWeapon, durability, hammerCount, text);
    }

    private static bool HasSnapshotChanged(RepairHammerUiSnapshot previous, RepairHammerUiSnapshot next)
    {
        if (previous.Status != next.Status || previous.HasWeapon != next.HasWeapon)
            return true;

        if (previous.HammerCount != next.HammerCount || previous.StatusText != next.StatusText)
            return true;

        if (previous.Durability.IsValid != next.Durability.IsValid)
            return true;

        if (previous.Durability.Current != next.Durability.Current)
            return true;

        return Math.Abs(previous.Durability.Maximum - next.Durability.Maximum) > 0.1;
    }

    private static void LogNotify(string key, string fallback, params object[] args)
    {
        Log.Notify(Localize(key, fallback, args));
    }

    private static void LogWarningThrottled(
        string throttleKey,
        string langKey,
        string fallback,
        bool throttle = true,
        params object[] args
    )
    {
        if (throttle)
        {
            var now = DateTime.UtcNow;
            lock (_sync)
            {
                if (_lastLogUtc.TryGetValue(throttleKey, out var last) && now - last < LogThrottleInterval)
                    return;

                _lastLogUtc[throttleKey] = now;
            }
        }

        Log.Warn(Localize(langKey, fallback, args));
    }

    public static string Localize(string key, string fallback, params object[] args)
    {
        var template = LanguageManager.GetLangBySpecificKey(PluginLangKey, key, fallback);
        if (string.IsNullOrWhiteSpace(template))
            template = fallback;

        if (args == null || args.Length == 0)
            return template;

        try
        {
            return string.Format(template, args);
        }
        catch (FormatException)
        {
            return string.Format(fallback, args);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace RSBot.Bridge;

/// <summary>
/// Bounded, process-local one-use confirmation storage for future destructive bridge operations.
/// Confirmation IDs never authorize an operation on their own; callers must supply a freshly
/// resolved target fingerprint when consuming an ID, and must consume it before dispatch.
/// </summary>
internal sealed class BridgeConfirmationStore
{
    internal static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private const int MaximumEntries = 256;

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Func<DateTimeOffset> _utcNow;

    internal BridgeConfirmationStore(Func<DateTimeOffset> utcNow = null)
    {
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    internal bool TryPrepare(string action, string target, long quantity, string fingerprint, out string confirmationId)
    {
        confirmationId = null;
        if (
            string.IsNullOrWhiteSpace(action)
            || action.Length > 64
            || string.IsNullOrWhiteSpace(target)
            || target.Length > 128
            || quantity < 0
            || string.IsNullOrWhiteSpace(fingerprint)
            || fingerprint.Length > 256
        )
            return false;

        lock (_gate)
        {
            var now = _utcNow();
            RemoveExpired(now);
            if (
                _entries.Count >= MaximumEntries
                || _entries.Values.Any(entry =>
                    entry.Quantity == quantity
                    && string.Equals(entry.Action, action, StringComparison.Ordinal)
                    && string.Equals(entry.Target, target, StringComparison.Ordinal)
                    && string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)
                )
            )
                return false;

            confirmationId = Guid.NewGuid().ToString("N");
            _entries.Add(confirmationId, new Entry(action, target, quantity, fingerprint, now + Lifetime));
            return true;
        }
    }

    /// <summary>
    /// Atomically removes the ID before checking its binding. Any attempted use—including stale
    /// or mismatched use—burns the ID, so a caller can never correct and replay an old confirmation.
    /// </summary>
    internal bool TryConsume(
        string confirmationId,
        string action,
        string target,
        long quantity,
        string currentFingerprint
    )
    {
        if (string.IsNullOrWhiteSpace(confirmationId))
            return false;

        lock (_gate)
        {
            var now = _utcNow();
            if (!_entries.Remove(confirmationId, out var entry))
                return false;

            return entry.ExpiresAtUtc > now
                && string.Equals(entry.Action, action, StringComparison.Ordinal)
                && string.Equals(entry.Target, target, StringComparison.Ordinal)
                && entry.Quantity == quantity
                && string.Equals(entry.Fingerprint, currentFingerprint, StringComparison.Ordinal);
        }
    }

    private void RemoveExpired(DateTimeOffset now)
    {
        foreach (
            var expired in _entries.Where(pair => pair.Value.ExpiresAtUtc <= now).Select(pair => pair.Key).ToArray()
        )
            _entries.Remove(expired);
    }

    private sealed record Entry(
        string Action,
        string Target,
        long Quantity,
        string Fingerprint,
        DateTimeOffset ExpiresAtUtc
    );
}

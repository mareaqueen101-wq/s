using System;

namespace RSBot.Bridge;

/// <summary>
/// Action-specific wrapper around the one-use store. The caller supplies only a fresh state reader
/// and a single dispatch callback; confirmation is burned before the second state read and dispatch.
/// </summary>
internal sealed class BridgeDestructiveConfirmationFlow
{
    private readonly BridgeConfirmationStore _store;

    internal BridgeDestructiveConfirmationFlow(BridgeConfirmationStore store = null)
    {
        _store = store ?? new BridgeConfirmationStore();
    }

    internal BridgeCommandResult Prepare(
        string action,
        string target,
        long quantity,
        Func<string> readCurrentFingerprint
    )
    {
        try
        {
            var fingerprint = readCurrentFingerprint?.Invoke();
            if (fingerprint == null || !_store.TryPrepare(action, target, quantity, fingerprint, out var id))
                return new BridgeCommandResult(
                    false,
                    error: "Current target state is unavailable or confirmation could not be prepared."
                );

            return new BridgeCommandResult(
                true,
                data: new
                {
                    action,
                    target,
                    quantity,
                    confirmationId = id,
                    expiresInSeconds = (int)BridgeConfirmationStore.Lifetime.TotalSeconds,
                }
            );
        }
        catch
        {
            return new BridgeCommandResult(
                false,
                error: "Current target state is unavailable or confirmation could not be prepared."
            );
        }
    }

    internal BridgeCommandResult Execute(
        string confirmationId,
        string action,
        string target,
        long quantity,
        Func<string> readCurrentFingerprint,
        Action dispatch
    )
    {
        string fingerprint;
        try
        {
            fingerprint = readCurrentFingerprint?.Invoke();
        }
        catch
        {
            fingerprint = null;
        }

        if (!_store.TryConsume(confirmationId, action, target, quantity, fingerprint))
            return new BridgeCommandResult(
                false,
                error: "Confirmation is missing, expired, mismatched, or stale; no action was performed."
            );

        try
        {
            var immediatelyBeforeDispatch = readCurrentFingerprint?.Invoke();
            if (!string.Equals(fingerprint, immediatelyBeforeDispatch, StringComparison.Ordinal))
                return new BridgeCommandResult(
                    false,
                    error: "Target state changed; confirmation was consumed and no action was performed."
                );

            dispatch();
            return new BridgeCommandResult(
                true,
                data: new
                {
                    action,
                    target,
                    quantity,
                    dispatched = true,
                }
            );
        }
        catch
        {
            return new BridgeCommandResult(
                false,
                error: "Action outcome may be uncertain; confirmation was consumed and no retry was attempted."
            );
        }
    }
}

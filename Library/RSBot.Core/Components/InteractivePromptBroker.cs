using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace RSBot.Core.Components;

public enum InteractivePromptKind
{
    EmailConfirmationCode,
}

/// <summary>Redacted prompt metadata. It intentionally contains no address, code, token, or page data.</summary>
public sealed class InteractivePromptDescriptor
{
    public string RequestId { get; }
    public InteractivePromptKind Kind { get; }
    public DateTimeOffset ExpiresAtUtc { get; }

    internal InteractivePromptDescriptor(string requestId, InteractivePromptKind kind, DateTimeOffset expiresAtUtc)
    {
        RequestId = requestId;
        Kind = kind;
        ExpiresAtUtc = expiresAtUtc;
    }
}

/// <summary>One active, expiring prompt lease. The response is held only until its caller consumes it.</summary>
public sealed class InteractivePromptLease : IDisposable
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _expiration = new();
    private string _response;
    private int _closed;

    public InteractivePromptDescriptor Descriptor { get; }

    public async Task<string> TakeResponseAsync()
    {
        await _completion.Task.ConfigureAwait(false);
        return Interlocked.Exchange(ref _response, null);
    }

    internal CancellationToken ExpirationToken => _expiration.Token;

    internal InteractivePromptLease(InteractivePromptDescriptor descriptor)
    {
        Descriptor = descriptor;
    }

    internal bool TryComplete(string response)
    {
        if (Interlocked.CompareExchange(ref _response, response, null) != null)
            return false;
        if (_completion.TrySetResult(true))
            return true;
        Interlocked.Exchange(ref _response, null);
        return false;
    }

    internal bool TryCancel()
    {
        if (!_completion.TrySetCanceled())
            return false;
        InteractivePromptBroker.Remove(this);
        NotifyClosed();
        return true;
    }

    internal bool MarkClosed() => Interlocked.Exchange(ref _closed, 1) == 0;

    public void Dispose() => TryCancel();

    private void NotifyClosed()
    {
        if (MarkClosed())
        {
            _expiration.Cancel();
            InteractivePromptBroker.RaiseClosed(Descriptor.RequestId);
        }
    }

    internal void NotifyCompleted() => NotifyClosed();
}

/// <summary>
/// Broker for a narrowly defined one-time email confirmation response. Consumers race through TryRespond;
/// the first well-formed response wins and later submissions cannot retrieve or replace it.
/// </summary>
public static class InteractivePromptBroker
{
    public static readonly TimeSpan PromptLifetime = TimeSpan.FromMinutes(2);
    public const int MaximumResponseLength = 32;
    public const int MaximumInvalidAttempts = 3;

    private sealed class PendingPrompt
    {
        public InteractivePromptLease Lease { get; }
        public int InvalidAttempts;

        public PendingPrompt(InteractivePromptLease lease)
        {
            Lease = lease;
        }
    }

    private static readonly ConcurrentDictionary<string, PendingPrompt> Pending = new(StringComparer.Ordinal);

    public static event Action<InteractivePromptDescriptor> PromptCreated;
    public static event Action<string> PromptClosed;

    public static InteractivePromptLease CreateEmailCodePrompt()
    {
        string requestId = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var descriptor = new InteractivePromptDescriptor(
            requestId,
            InteractivePromptKind.EmailConfirmationCode,
            DateTimeOffset.UtcNow.Add(PromptLifetime)
        );
        var lease = new InteractivePromptLease(descriptor);
        Pending[requestId] = new PendingPrompt(lease);
        RaiseCreated(descriptor);
        _ = ExpireAsync(lease);
        return lease;
    }

    public static InteractivePromptDescriptor[] GetPendingPrompts() =>
        Pending.Values.Select(value => value.Lease.Descriptor).ToArray();

    public static bool IsPending(string requestId) =>
        !string.IsNullOrWhiteSpace(requestId) && Pending.ContainsKey(requestId);

    public static bool Cancel(string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId) || !Pending.TryRemove(requestId, out var pending))
            return false;
        return pending.Lease.TryCancel();
    }

    /// <summary>Accepts only a response for the exact active request ID. Never includes the response in errors.</summary>
    public static bool TryRespond(string requestId, string response, out string error)
    {
        error = "Prompt is not pending or the response is invalid.";
        if (string.IsNullOrWhiteSpace(requestId) || !Pending.TryGetValue(requestId, out var pending))
            return false;

        if (DateTimeOffset.UtcNow >= pending.Lease.Descriptor.ExpiresAtUtc)
        {
            if (Pending.TryRemove(requestId, out var expired))
                expired.Lease.TryCancel();
            return false;
        }

        if (!IsValidResponse(response))
        {
            if (Interlocked.Increment(ref pending.InvalidAttempts) >= MaximumInvalidAttempts)
            {
                if (Pending.TryRemove(requestId, out var exhausted))
                    exhausted.Lease.TryCancel();
            }
            return false;
        }

        if (!Pending.TryRemove(requestId, out var current) || !ReferenceEquals(current, pending))
            return false;

        if (!pending.Lease.TryComplete(response))
            return false;

        pending.Lease.NotifyCompleted();
        error = null;
        return true;
    }

    internal static void Remove(InteractivePromptLease lease)
    {
        if (
            lease != null
            && Pending.TryGetValue(lease.Descriptor.RequestId, out var pending)
            && ReferenceEquals(pending.Lease, lease)
        )
            ((ICollection<KeyValuePair<string, PendingPrompt>>)Pending).Remove(
                new KeyValuePair<string, PendingPrompt>(lease.Descriptor.RequestId, pending)
            );
    }

    internal static void RaiseClosed(string requestId)
    {
        InvokeSafely(PromptClosed, requestId);
    }

    private static async Task ExpireAsync(InteractivePromptLease lease)
    {
        var delay = lease.Descriptor.ExpiresAtUtc - DateTimeOffset.UtcNow;
        try
        {
            if (delay > TimeSpan.Zero)
                await Task.Delay(delay, lease.ExpirationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (lease.ExpirationToken.IsCancellationRequested)
        {
            return;
        }

        if (Pending.TryRemove(lease.Descriptor.RequestId, out var expired) && ReferenceEquals(expired.Lease, lease))
            lease.TryCancel();
    }

    private static bool IsValidResponse(string response) =>
        !string.IsNullOrWhiteSpace(response)
        && response.Length <= MaximumResponseLength
        && !response.Any(char.IsControl)
        && string.Equals(response, response.Trim(), StringComparison.Ordinal);

    private static void RaiseCreated(InteractivePromptDescriptor descriptor) => InvokeSafely(PromptCreated, descriptor);

    private static void InvokeSafely<T>(Action<T> handlers, T value)
    {
        if (handlers == null)
            return;

        foreach (Action<T> handler in handlers.GetInvocationList())
        {
            try
            {
                handler(value);
            }
            catch
            {
                // Prompt consumers are isolated; never log response-bearing work from this broker.
            }
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace RSBot.Core.Event;

public class EventManager
{
    private readonly record struct ListenerEntry(Delegate Handler, Action ActionHandler, int ParameterCount);

    private static readonly object _writeLock = new();

    [ThreadStatic]
    private static bool _isPacketThread;

    /// <summary>
    ///     True on the packet dispatcher thread. The packet loop sets it. Events fired on that thread are dispatched
    ///     asynchronously (SIL-03). Seam: not used by dispatch yet.
    /// </summary>
    public static bool IsPacketThread
    {
        get => _isPacketThread;
        set => _isPacketThread = value;
    }
    private static readonly ConcurrentDictionary<string, ListenerEntry[]> _listeners = new(StringComparer.Ordinal);

    /// <summary>
    ///     Registers the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void SubscribeEvent(string name, Delegate handler)
    {
        if (string.IsNullOrEmpty(name) || handler == null)
            return;

        var entry = new ListenerEntry(handler, handler as Action, handler.Method.GetParameters().Length);

        lock (_writeLock)
        {
            if (_listeners.TryGetValue(name, out var existing))
            {
                var updated = new ListenerEntry[existing.Length + 1];
                Array.Copy(existing, updated, existing.Length);
                updated[existing.Length] = entry;
                _listeners[name] = updated;
            }
            else
            {
                _listeners[name] = new[] { entry };
            }
        }
    }

    /// <summary>
    ///     Registers the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void SubscribeEvent(string name, Action handler)
    {
        SubscribeEvent(name, (Delegate)handler);
    }

    /// <summary>
    ///     Unregisters a previously subscribed event handler.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void UnsubscribeEvent(string name, Delegate handler)
    {
        if (string.IsNullOrEmpty(name) || handler == null)
            return;

        lock (_writeLock)
        {
            if (!_listeners.TryGetValue(name, out var existing))
                return;

            var matchIndex = -1;
            for (var i = existing.Length - 1; i >= 0; i--)
            {
                if (existing[i].Handler == handler)
                {
                    matchIndex = i;
                    break;
                }
            }

            if (matchIndex < 0)
                return;

            if (existing.Length == 1)
            {
                _listeners.TryRemove(name, out _);
                return;
            }

            var updated = new ListenerEntry[existing.Length - 1];
            Array.Copy(existing, 0, updated, 0, matchIndex);
            Array.Copy(existing, matchIndex + 1, updated, matchIndex, existing.Length - matchIndex - 1);
            _listeners[name] = updated;
        }
    }

    /// <summary>
    ///     Unregisters a previously subscribed event action.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="handler">The handler.</param>
    public static void UnsubscribeEvent(string name, Action handler)
    {
        UnsubscribeEvent(name, (Delegate)handler);
    }

    /// <summary>
    ///     Fires the event.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="parameters">The parameters.</param>
    public static void FireEvent(string name, params object[] parameters)
    {
        if (string.IsNullOrEmpty(name) || !_listeners.TryGetValue(name, out var targets))
            return;

        var args = parameters ?? Array.Empty<object>();
        var argCount = args.Length;
        var dispatchAsync = IsPacketThread;

        foreach (var target in targets)
        {
            if (target.ParameterCount != argCount)
            {
                ReportParameterMismatch(name, target, argCount);
                continue;
            }

            if (dispatchAsync)
            {
                var capturedTarget = target;
                Task.Run(() => InvokeSafely(capturedTarget, args));
            }
            else
            {
                InvokeSafely(target, args);
            }
        }
    }

    private static void ReportParameterMismatch(string name, ListenerEntry target, int argCount)
    {
        //OnAddLog is the log channel itself. Reporting a mismatch there would recurse.
        if (name == "OnAddLog")
            return;

        var method = target.Handler.Method;
        var key = $"{name}|{method.DeclaringType?.FullName}.{method.Name}/{target.ParameterCount}";
        if (!ErrorLogOnce.MarkFirstOccurrence(key))
            return;

        Log.Warn(
            $"[EventManager] Listener '{method.Name}' for event '{name}' was skipped: it takes "
                + $"{target.ParameterCount} parameter(s), but the event passes {argCount}."
        );
    }

    private static void InvokeSafely(ListenerEntry target, object[] parameters)
    {
        try
        {
            if (target.ActionHandler != null && parameters.Length == 0)
                target.ActionHandler();
            else
                target.Handler.DynamicInvoke(parameters);
        }
        catch (Exception e)
        {
            Log.Fatal(e);
        }
    }
}

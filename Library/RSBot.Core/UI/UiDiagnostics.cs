using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace RSBot.Core.UI;

/// <summary>
/// Immutable snapshot of a single opt-in UI timing measurement.
/// </summary>
public readonly record struct UiTimingEntry(
    string Operation,
    double DurationMs,
    int ThreadId,
    bool OnUiThread,
    bool Succeeded,
    DateTime TimestampUtc
);

/// <summary>
/// Lightweight opt-in Stopwatch diagnostics for UI responsiveness investigations.
/// Disabled by default so normal runtime incurs only a volatile boolean check.
/// </summary>
public static class UiDiagnostics
{
    public const int DefaultMaxEntries = 512;

    private static readonly object Sync = new();
    private static readonly Queue<UiTimingEntry> Entries = new();
    private static volatile bool _enabled;
    private static int _maxEntries = DefaultMaxEntries;

    public static bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public static int MaxEntries
    {
        get => _maxEntries;
        set => _maxEntries = Math.Max(16, value);
    }

    /// <summary>
    /// Measures a synchronous operation when diagnostics are enabled.
    /// </summary>
    public static void Measure(string operation, Action action, bool isUiThread = true)
    {
        if (action == null)
            throw new ArgumentNullException(nameof(action));

        if (!_enabled)
        {
            action();
            return;
        }

        using var scope = MeasureScope(operation, isUiThread);
        try
        {
            action();
        }
        catch
        {
            scope.MarkFailed();
            throw;
        }
    }

    /// <summary>
    /// Measures an asynchronous operation when diagnostics are enabled.
    /// </summary>
    public static async Task MeasureAsync(string operation, Func<Task> action, bool isUiThread = true)
    {
        if (action == null)
            throw new ArgumentNullException(nameof(action));

        if (!_enabled)
        {
            await action().ConfigureAwait(true);
            return;
        }

        using var scope = MeasureScope(operation, isUiThread);
        try
        {
            await action().ConfigureAwait(true);
        }
        catch
        {
            scope.MarkFailed();
            throw;
        }
    }

    /// <summary>
    /// Starts a disposable timing scope for manual instrumentation.
    /// </summary>
    public static TimingScope MeasureScope(string operation, bool isUiThread = true)
    {
        return _enabled ? new TimingScope(operation ?? "unknown", isUiThread) : default;
    }

    public static void Record(string operation, double durationMs, bool isUiThread, bool succeeded)
    {
        if (!_enabled)
            return;

        var entry = new UiTimingEntry(
            operation ?? "unknown",
            durationMs,
            Environment.CurrentManagedThreadId,
            isUiThread,
            succeeded,
            DateTime.UtcNow
        );

        lock (Sync)
        {
            Entries.Enqueue(entry);
            while (Entries.Count > _maxEntries)
                Entries.Dequeue();
        }
    }

    public static IReadOnlyList<UiTimingEntry> GetSnapshot()
    {
        lock (Sync)
            return Entries.ToArray();
    }

    public static void Clear()
    {
        lock (Sync)
            Entries.Clear();
    }

    public struct TimingScope : IDisposable
    {
        private readonly string _operation;
        private readonly bool _isUiThread;
        private readonly long _startTimestamp;
        private bool _active;
        private bool _failed;

        internal TimingScope(string operation, bool isUiThread)
        {
            _operation = operation;
            _isUiThread = isUiThread;
            _startTimestamp = Stopwatch.GetTimestamp();
            _active = true;
            _failed = false;
        }

        public void MarkFailed()
        {
            _failed = true;
        }

        public void Dispose()
        {
            if (!_active)
                return;

            _active = false;
            var elapsedMs = Stopwatch.GetElapsedTime(_startTimestamp).TotalMilliseconds;
            Record(_operation, elapsedMs, _isUiThread, !_failed);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace RSBot.Statistics.Stats;

/// <summary>
///     Publishes Statistics-window values without advancing calculator sampling state from bridge reads.
/// </summary>
public static class StatisticsRateSnapshot
{
    private static readonly object Sync = new();
    private static Dictionary<string, object> _rates = new(StringComparer.Ordinal);
    private static Dictionary<string, object> _sessionGains = new(StringComparer.Ordinal);
    private static DateTime? _updatedAtUtc;
    private static string _characterName = string.Empty;

    /// <summary>
    ///     Replaces the published values from a normal Statistics-window refresh.
    /// </summary>
    public static void Publish(
        string characterName,
        IReadOnlyDictionary<string, object> rates,
        IReadOnlyDictionary<string, object> sessionGains
    )
    {
        lock (Sync)
        {
            _characterName = characterName ?? string.Empty;
            _rates = FilterScalars(rates);
            _sessionGains = FilterScalars(sessionGains);
            _updatedAtUtc = DateTime.UtcNow;
        }
    }

    /// <summary>
    ///     Invalidates cached values when the active character session changes.
    /// </summary>
    public static void Invalidate()
    {
        lock (Sync)
        {
            _rates.Clear();
            _sessionGains.Clear();
            _characterName = string.Empty;
            _updatedAtUtc = null;
        }
    }

    /// <summary>
    ///     Captures the last published values for the requested character without advancing calculator state.
    /// </summary>
    public static object Capture(string characterName)
    {
        lock (Sync)
        {
            var current =
                !string.IsNullOrWhiteSpace(characterName)
                && string.Equals(_characterName, characterName, StringComparison.Ordinal)
                && _updatedAtUtc.HasValue
                && DateTime.UtcNow - _updatedAtUtc.Value <= TimeSpan.FromSeconds(10);
            return new
            {
                statusKnown = current,
                updatedAtUtc = current ? _updatedAtUtc : null,
                ratesPerHour = current
                    ? new Dictionary<string, object>(_rates, StringComparer.Ordinal)
                    : new Dictionary<string, object>(),
                sessionGains = current
                    ? new Dictionary<string, object>(_sessionGains, StringComparer.Ordinal)
                    : new Dictionary<string, object>(),
            };
        }
    }

    private static Dictionary<string, object> FilterScalars(IReadOnlyDictionary<string, object> values) =>
        (values ?? new Dictionary<string, object>())
            .Where(entry =>
                !string.IsNullOrWhiteSpace(entry.Key)
                && entry.Key.Length <= 64
                && entry.Key.All(character => !char.IsControl(character))
                && IsScalar(entry.Value)
            )
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Take(16)
            .ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);

    private static bool IsScalar(object value) =>
        value is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
}

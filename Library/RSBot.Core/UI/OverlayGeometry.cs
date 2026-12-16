using System;
using System.Drawing;
using System.Globalization;
using RSBot.Core.GlobalConfigProfile;

namespace RSBot.Core.UI;

/// <summary>
/// Pure layout and formatting helpers for the floating Summary Overlay HUD.
/// </summary>
public static class OverlayGeometry
{
    public const double MinOpacity = 0.25;
    public const double MaxOpacity = 1.0;
    public const int MaxOffset = 2000;

    public static double ClampOpacity(double opacity)
    {
        if (double.IsNaN(opacity) || double.IsInfinity(opacity))
            return 0.85;

        return Math.Clamp(opacity, MinOpacity, MaxOpacity);
    }

    public static int ClampOffset(int offset) => Math.Clamp(offset, 0, MaxOffset);

    public static Point ComputeLocation(
        Rectangle clientBounds,
        Size overlaySize,
        OverlayCorner corner,
        int offsetX,
        int offsetY
    )
    {
        var dx = ClampOffset(offsetX);
        var dy = ClampOffset(offsetY);

        var x = corner switch
        {
            OverlayCorner.TopRight or OverlayCorner.BottomRight => clientBounds.Right - overlaySize.Width - dx,
            _ => clientBounds.Left + dx,
        };

        var y = corner switch
        {
            OverlayCorner.BottomLeft or OverlayCorner.BottomRight => clientBounds.Bottom - overlaySize.Height - dy,
            _ => clientBounds.Top + dy,
        };

        var minX = clientBounds.Left;
        var maxX = Math.Max(minX, clientBounds.Right - overlaySize.Width);
        var minY = clientBounds.Top;
        var maxY = Math.Max(minY, clientBounds.Bottom - overlaySize.Height);

        return new Point(Math.Clamp(x, minX, maxX), Math.Clamp(y, minY, maxY));
    }

    public static double ComputeRatio(double current, double max)
    {
        if (double.IsNaN(current) || double.IsNaN(max) || double.IsInfinity(current) || double.IsInfinity(max))
            return 0.0;

        if (max <= 0.0)
            return 0.0;

        return Math.Clamp(current / max, 0.0, 1.0);
    }

    public static string TruncateWithEllipsis(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
            return "—";

        if (maxLength <= 0)
            return string.Empty;

        if (text.Length <= maxLength)
            return text;

        if (maxLength == 1)
            return "…";

        return string.Concat(text.AsSpan(0, maxLength - 1), "…");
    }

    public static string FormatCompactNumber(ulong value)
    {
        if (value >= 1_000_000_000UL)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##}B", value / 1_000_000_000.0);

        if (value >= 1_000_000UL)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.##}M", value / 1_000_000.0);

        if (value >= 10_000UL)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.#}K", value / 1_000.0);

        return value.ToString("N0", CultureInfo.InvariantCulture);
    }

    public static string FormatCompactNumber(long value)
    {
        if (value < 0)
            return "—";

        return FormatCompactNumber((ulong)value);
    }

    public static string ResolveBotStatusText(
        bool running,
        string botbaseDisplayName,
        bool assistantModeEnabled,
        string activityState
    )
    {
        if (!running)
            return "Idle";

        if (assistantModeEnabled && !string.IsNullOrWhiteSpace(activityState))
            return TruncateWithEllipsis(activityState.Trim(), 28);

        if (!string.IsNullOrWhiteSpace(botbaseDisplayName))
            return TruncateWithEllipsis(botbaseDisplayName.Trim(), 28);

        return "Running";
    }

    public static string FormatExpRatePerHour(double percentPerHour)
    {
        if (double.IsNaN(percentPerHour) || double.IsInfinity(percentPerHour) || percentPerHour < 0)
            return "—";

        return string.Format(CultureInfo.InvariantCulture, "{0:0.#}%/h", percentPerHour);
    }

    public static string FormatGoldRatePerHour(double goldPerHour)
    {
        if (double.IsNaN(goldPerHour) || double.IsInfinity(goldPerHour) || goldPerHour < 0)
            return "—";

        return $"{FormatCompactNumber((ulong)Math.Round(goldPerHour))} g/h";
    }
}

public readonly record struct OverlayRateSnapshot(bool HasData, double ExpPercentPerHour, double GoldPerHour);

/// <summary>
/// Tracks live EXP%/h and Gold/h rates for the Summary Overlay across level-ups and town spending.
/// </summary>
public sealed class OverlayRateTracker
{
    public static readonly TimeSpan MinimumSmoothingWindow = TimeSpan.FromSeconds(60);

    private bool _initialized;
    private string _characterName;
    private DateTime _sessionStartUtc;
    private byte _lastLevel;
    private double _lastExpPercent;
    private ulong _lastGold;
    private double _totalExpPercentGained;
    private double _totalGoldGained;

    public void Reset()
    {
        _initialized = false;
        _characterName = null;
        _sessionStartUtc = default;
        _lastLevel = 0;
        _lastExpPercent = 0;
        _lastGold = 0;
        _totalExpPercentGained = 0;
        _totalGoldGained = 0;
    }

    public OverlayRateSnapshot Sample(
        string characterName,
        byte level,
        ulong currentExp,
        ulong levelExpCap,
        ulong currentGold,
        DateTime utcNow
    )
    {
        if (string.IsNullOrWhiteSpace(characterName))
        {
            Reset();
            return default;
        }

        var currentExpPercent =
            levelExpCap > 0 ? Math.Clamp(currentExp / (double)levelExpCap * 100.0, 0.0, 100.0) : 0.0;

        if (
            !_initialized
            || !string.Equals(_characterName, characterName, StringComparison.Ordinal)
            || level < _lastLevel
        )
        {
            _initialized = true;
            _characterName = characterName;
            _sessionStartUtc = utcNow;
            _lastLevel = level;
            _lastExpPercent = currentExpPercent;
            _lastGold = currentGold;
            _totalExpPercentGained = 0;
            _totalGoldGained = 0;
            return new OverlayRateSnapshot(true, 0, 0);
        }

        if (level == _lastLevel)
        {
            if (currentExpPercent > _lastExpPercent)
                _totalExpPercentGained += currentExpPercent - _lastExpPercent;
        }
        else
        {
            var fullLevelsBetween = level - _lastLevel - 1;
            _totalExpPercentGained += (100.0 - _lastExpPercent) + fullLevelsBetween * 100.0 + currentExpPercent;
        }

        if (currentGold > _lastGold)
            _totalGoldGained += currentGold - _lastGold;

        _lastLevel = level;
        _lastExpPercent = currentExpPercent;
        _lastGold = currentGold;

        var elapsed = utcNow - _sessionStartUtc;
        if (elapsed < TimeSpan.Zero)
            elapsed = TimeSpan.Zero;

        var effectiveHours = Math.Max(elapsed.TotalHours, MinimumSmoothingWindow.TotalHours);
        var expRate = _totalExpPercentGained / effectiveHours;
        var goldRate = _totalGoldGained / effectiveHours;
        return new OverlayRateSnapshot(true, expRate, goldRate);
    }
}

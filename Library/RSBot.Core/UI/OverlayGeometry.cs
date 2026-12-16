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
}

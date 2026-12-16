using System;
using System.Collections.Concurrent;
using System.Drawing;

namespace RSBot.Core.UI;

/// <summary>
/// Semantic font roles shared across OasisBot and plugins to avoid repeated GDI Font allocations.
/// </summary>
public enum UiFontRole
{
    PageTitle,
    SectionHeading,
    Body,
    BodyBold,
    Secondary,
    Label,
    Button,
    Caption,
}

/// <summary>
/// Immutable semantic color palette for OasisBot desktop surfaces, text, borders, and states.
/// </summary>
public sealed class UiPalette
{
    public bool IsDark { get; init; }
    public Color AppBackground { get; init; }
    public Color NavigationBackground { get; init; }
    public Color ContentBackground { get; init; }
    public Color Surface { get; init; }
    public Color SurfaceElevated { get; init; }
    public Color PrimaryAccent { get; init; }
    public Color PrimaryAccentHover { get; init; }
    public Color SecondaryAccent { get; init; }
    public Color TextPrimary { get; init; }
    public Color TextSecondary { get; init; }
    public Color TextMuted { get; init; }
    public Color Border { get; init; }
    public Color Divider { get; init; }
    public Color Success { get; init; }
    public Color Warning { get; init; }
    public Color Error { get; init; }
    public Color Info { get; init; }
    public Color Danger { get; init; }
    public Color Hover { get; init; }
    public Color Pressed { get; init; }
    public Color Selected { get; init; }
    public Color Disabled { get; init; }
    public Color StatusBarBackground { get; init; }
    public Color StatusBarForeground { get; init; }
}

/// <summary>
/// Centralized design tokens (palette, spacing, sizing, typography) for consistent Windows desktop UI.
/// </summary>
public static class UiDesignTokens
{
    // Refined spacing scale (px at 96 DPI)
    public const int Space4 = 4;
    public const int Space8 = 8;
    public const int Space12 = 12;
    public const int Space16 = 16;
    public const int Space20 = 20;
    public const int Space24 = 24;
    public const int Space32 = 32;

    // Consistent control sizing & radii
    public const int RadiusSmall = 4;
    public const int RadiusMedium = 6;
    public const int ButtonHeight = 32;
    public const int InputHeight = 28;
    public const int StatusBarHeight = 26;
    public const int MinMainWindowWidth = 1024;
    public const int MinMainWindowHeight = 680;

    // Neutral dark & light base anchors
    public static readonly Color DefaultDarkBase = Color.FromArgb(20, 22, 27);
    public static readonly Color DefaultLightBase = Color.FromArgb(245, 246, 248);

    private static readonly ConcurrentDictionary<UiFontRole, Font> FontCache = new();

    /// <summary>
    /// Refined dark desktop palette with calm slate surfaces and restrained blue-indigo accent.
    /// </summary>
    public static UiPalette Dark { get; } =
        new()
        {
            IsDark = true,
            AppBackground = DefaultDarkBase,
            NavigationBackground = Color.FromArgb(25, 28, 34),
            ContentBackground = Color.FromArgb(20, 22, 27),
            Surface = Color.FromArgb(29, 32, 39),
            SurfaceElevated = Color.FromArgb(37, 41, 50),
            PrimaryAccent = Color.FromArgb(79, 124, 245),
            PrimaryAccentHover = Color.FromArgb(99, 140, 250),
            SecondaryAccent = Color.FromArgb(96, 108, 130),
            TextPrimary = Color.FromArgb(236, 239, 244),
            TextSecondary = Color.FromArgb(180, 187, 198),
            TextMuted = Color.FromArgb(132, 141, 156),
            Border = Color.FromArgb(52, 57, 68),
            Divider = Color.FromArgb(42, 46, 56),
            Success = Color.FromArgb(46, 146, 92),
            Warning = Color.FromArgb(204, 148, 42),
            Error = Color.FromArgb(202, 72, 72),
            Info = Color.FromArgb(59, 130, 214),
            Danger = Color.FromArgb(182, 56, 56),
            Hover = Color.FromArgb(45, 50, 61),
            Pressed = Color.FromArgb(33, 37, 46),
            Selected = Color.FromArgb(44, 62, 102),
            Disabled = Color.FromArgb(96, 102, 114),
            StatusBarBackground = Color.FromArgb(26, 30, 38),
            StatusBarForeground = Color.FromArgb(214, 220, 230),
        };

    /// <summary>
    /// Refined light desktop palette with high readability and restrained slate-blue accent.
    /// </summary>
    public static UiPalette Light { get; } =
        new()
        {
            IsDark = false,
            AppBackground = DefaultLightBase,
            NavigationBackground = Color.FromArgb(238, 240, 244),
            ContentBackground = Color.FromArgb(250, 251, 252),
            Surface = Color.FromArgb(255, 255, 255),
            SurfaceElevated = Color.FromArgb(242, 244, 247),
            PrimaryAccent = Color.FromArgb(45, 98, 214),
            PrimaryAccentHover = Color.FromArgb(36, 82, 186),
            SecondaryAccent = Color.FromArgb(98, 108, 124),
            TextPrimary = Color.FromArgb(26, 31, 39),
            TextSecondary = Color.FromArgb(72, 80, 94),
            TextMuted = Color.FromArgb(112, 120, 134),
            Border = Color.FromArgb(212, 217, 224),
            Divider = Color.FromArgb(224, 228, 234),
            Success = Color.FromArgb(38, 128, 76),
            Warning = Color.FromArgb(182, 120, 18),
            Error = Color.FromArgb(188, 52, 52),
            Info = Color.FromArgb(37, 99, 194),
            Danger = Color.FromArgb(172, 44, 44),
            Hover = Color.FromArgb(232, 236, 242),
            Pressed = Color.FromArgb(218, 224, 234),
            Selected = Color.FromArgb(216, 228, 248),
            Disabled = Color.FromArgb(156, 163, 175),
            StatusBarBackground = Color.FromArgb(45, 98, 214),
            StatusBarForeground = Color.FromArgb(255, 255, 255),
        };

    /// <summary>
    /// Derives a semantic palette from a user-selected base color while preserving contrast.
    /// </summary>
    public static UiPalette CreatePalette(Color baseColor, bool? forceDark = null)
    {
        var opaqueBase = Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B);
        var isDark = forceDark ?? IsDarkColor(opaqueBase);

        if (opaqueBase.ToArgb() == DefaultDarkBase.ToArgb() && isDark)
            return Dark;

        if (opaqueBase.ToArgb() == DefaultLightBase.ToArgb() && !isDark)
            return Light;

        var anchor = isDark ? Dark : Light;
        var shiftTarget = isDark ? Color.White : Color.Black;
        var surface = Mix(opaqueBase, shiftTarget, isDark ? 0.05f : 0.02f);
        var surfaceElevated = Mix(opaqueBase, shiftTarget, isDark ? 0.10f : 0.06f);
        var border = Mix(opaqueBase, shiftTarget, isDark ? 0.18f : 0.16f);
        var divider = Mix(opaqueBase, shiftTarget, isDark ? 0.12f : 0.10f);

        return new UiPalette
        {
            IsDark = isDark,
            AppBackground = opaqueBase,
            NavigationBackground = Mix(opaqueBase, shiftTarget, isDark ? 0.03f : 0.04f),
            ContentBackground = opaqueBase,
            Surface = surface,
            SurfaceElevated = surfaceElevated,
            PrimaryAccent = anchor.PrimaryAccent,
            PrimaryAccentHover = anchor.PrimaryAccentHover,
            SecondaryAccent = anchor.SecondaryAccent,
            TextPrimary = anchor.TextPrimary,
            TextSecondary = anchor.TextSecondary,
            TextMuted = anchor.TextMuted,
            Border = border,
            Divider = divider,
            Success = anchor.Success,
            Warning = anchor.Warning,
            Error = anchor.Error,
            Info = anchor.Info,
            Danger = anchor.Danger,
            Hover = Mix(opaqueBase, shiftTarget, isDark ? 0.14f : 0.08f),
            Pressed = Mix(opaqueBase, shiftTarget, isDark ? 0.08f : 0.14f),
            Selected = Mix(opaqueBase, anchor.PrimaryAccent, isDark ? 0.30f : 0.20f),
            Disabled = anchor.Disabled,
            StatusBarBackground = isDark ? Mix(opaqueBase, Color.Black, 0.18f) : anchor.StatusBarBackground,
            StatusBarForeground = isDark ? anchor.StatusBarForeground : Color.White,
        };
    }

    /// <summary>
    /// Returns a cached shared <see cref="Font" /> for the requested semantic role.
    /// Callers must NOT dispose returned instances.
    /// </summary>
    public static Font GetFont(UiFontRole role)
    {
        return FontCache.GetOrAdd(
            role,
            static r =>
                r switch
                {
                    UiFontRole.PageTitle => new Font("Segoe UI Semibold", 13.5f, FontStyle.Bold),
                    UiFontRole.SectionHeading => new Font("Segoe UI Semibold", 10.5f, FontStyle.Bold),
                    UiFontRole.Body => new Font("Segoe UI", 9f, FontStyle.Regular),
                    UiFontRole.BodyBold => new Font("Segoe UI", 9f, FontStyle.Bold),
                    UiFontRole.Secondary => new Font("Segoe UI", 8.5f, FontStyle.Regular),
                    UiFontRole.Label => new Font("Segoe UI", 9f, FontStyle.Regular),
                    UiFontRole.Button => new Font("Segoe UI Semibold", 9.25f, FontStyle.Bold),
                    UiFontRole.Caption => new Font("Segoe UI", 8f, FontStyle.Regular),
                    _ => new Font("Segoe UI", 9f, FontStyle.Regular),
                }
        );
    }

    /// <summary>
    /// Determines whether a color reads as dark using relative sRGB luminance.
    /// </summary>
    public static bool IsDarkColor(Color color)
    {
        return GetLuminance(color) < 0.42;
    }

    /// <summary>
    /// Computes WCAG relative sRGB luminance (0 = black, 1 = white).
    /// </summary>
    public static double GetLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var s = value / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    /// <summary>
    /// Computes WCAG contrast ratio between two opaque colors (1.0 to 21.0).
    /// </summary>
    public static double GetContrastRatio(Color first, Color second)
    {
        var l1 = GetLuminance(first);
        var l2 = GetLuminance(second);
        var bright = Math.Max(l1, l2);
        var dark = Math.Min(l1, l2);
        return (bright + 0.05) / (dark + 0.05);
    }

    /// <summary>
    /// Linearly mixes two colors in RGB space, preserving full opacity.
    /// </summary>
    public static Color Mix(Color from, Color to, float amount)
    {
        var t = Math.Clamp(amount, 0f, 1f);
        var r = (int)Math.Round(from.R + (to.R - from.R) * t);
        var g = (int)Math.Round(from.G + (to.G - from.G) * t);
        var b = (int)Math.Round(from.B + (to.B - from.B) * t);
        return Color.FromArgb(255, Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }
}

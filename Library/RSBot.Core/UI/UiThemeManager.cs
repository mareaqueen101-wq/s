using System;
using System.Drawing;
using System.Windows.Forms;

namespace RSBot.Core.UI;

/// <summary>
/// Centralized theme state manager and non-destructive control tree theming helper.
/// Respects controls tagged "private" so semantic action/status colors are preserved.
/// </summary>
public static class UiThemeManager
{
    private const string PrivateTag = "private";

    public static UiPalette Current { get; private set; } = UiDesignTokens.Dark;

    public static bool IsDark => Current.IsDark;

    public static event EventHandler<UiPalette> ThemeChanged;

    /// <summary>
    /// Converts a persisted ARGB theme integer into a guaranteed opaque color,
    /// falling back to the default dark or light base when unset (0) or transparent.
    /// </summary>
    public static Color ResolveSafeThemeColor(int argb, bool preferDark = true)
    {
        var fallback = preferDark ? UiDesignTokens.DefaultDarkBase : UiDesignTokens.DefaultLightBase;
        if (argb == 0)
            return fallback;

        var candidate = Color.FromArgb(argb);
        if (candidate.A == 0)
            return fallback;

        return Color.FromArgb(255, candidate.R, candidate.G, candidate.B);
    }

    /// <summary>
    /// Updates the active palette and notifies subscribed components.
    /// </summary>
    public static UiPalette ApplyTheme(Color baseColor, bool? forceDark = null)
    {
        var palette = UiDesignTokens.CreatePalette(baseColor, forceDark);
        Current = palette;
        ThemeChanged?.Invoke(null, palette);
        return palette;
    }

    /// <summary>
    /// Recursively applies semantic palette colors to a control tree without replacing plugin views
    /// or overwriting controls explicitly tagged "private".
    /// </summary>
    public static void ApplyToControlTree(Control root, UiPalette palette = null)
    {
        if (root == null || root.IsDisposed || root.Disposing)
            return;

        palette ??= Current;
        root.SuspendLayout();
        try
        {
            ApplyNode(root, palette, isRoot: true);
        }
        finally
        {
            root.ResumeLayout(performLayout: false);
        }
    }

    private static void ApplyNode(Control control, UiPalette palette, bool isRoot)
    {
        if (control == null || control.IsDisposed || control.Disposing)
            return;

        if (IsPrivate(control))
            return;

        switch (control)
        {
            case StatusStrip statusStrip:
                statusStrip.BackColor = palette.StatusBarBackground;
                statusStrip.ForeColor = palette.StatusBarForeground;
                ApplyToolStripItems(statusStrip.Items, palette.StatusBarForeground, palette);
                return;

            case ToolStrip toolStrip:
                toolStrip.BackColor = palette.NavigationBackground;
                toolStrip.ForeColor = palette.TextPrimary;
                ApplyToolStripItems(toolStrip.Items, palette.TextPrimary, palette);
                return;

            case ListView listView:
                listView.BackColor = palette.Surface;
                listView.ForeColor = palette.TextPrimary;
                return;

            case RichTextBox richTextBox:
                richTextBox.BackColor = palette.Surface;
                richTextBox.ForeColor = palette.TextPrimary;
                return;

            case TextBoxBase textBox:
                textBox.BackColor = palette.Surface;
                textBox.ForeColor = palette.TextPrimary;
                return;

            case ComboBox comboBox:
                comboBox.BackColor = palette.Surface;
                comboBox.ForeColor = palette.TextPrimary;
                return;

            case Label label:
                label.ForeColor = palette.TextPrimary;
                break;

            case Form form:
                form.BackColor = palette.AppBackground;
                form.ForeColor = palette.TextPrimary;
                break;

            default:
                if (isRoot)
                {
                    control.BackColor = palette.AppBackground;
                    control.ForeColor = palette.TextPrimary;
                }
                else
                {
                    control.ForeColor = palette.TextPrimary;
                }
                break;
        }

        if (!control.HasChildren)
            return;

        foreach (Control child in control.Controls)
            ApplyNode(child, palette, isRoot: false);
    }

    private static void ApplyToolStripItems(ToolStripItemCollection items, Color foreColor, UiPalette palette)
    {
        foreach (ToolStripItem item in items)
        {
            if (IsPrivateTag(item.Tag))
                continue;

            item.ForeColor = foreColor;

            if (item is ToolStripDropDownItem dropDown && dropDown.HasDropDownItems)
                ApplyToolStripItems(dropDown.DropDownItems, palette.TextPrimary, palette);
        }
    }

    private static bool IsPrivate(Control control)
    {
        return IsPrivateTag(control.Tag);
    }

    private static bool IsPrivateTag(object tag)
    {
        return tag is string text && string.Equals(text, PrivateTag, StringComparison.OrdinalIgnoreCase);
    }
}

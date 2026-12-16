using System.Drawing;
using System.Windows.Forms;
using RSBot.Core.UI;

namespace RSBot.Views;

/// <summary>
/// Disposable-safe menu renderer replacing SDUI's MenuRenderer (which allocates undisposed
/// Brushes, Pens, and GraphicsPaths on every paint pass) for OasisBot's main menu strip.
/// </summary>
internal sealed class OasisMenuRenderer : ToolStripProfessionalRenderer
{
    public OasisMenuRenderer()
        : base(new OasisMenuColorTable())
    {
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        using var brush = new SolidBrush(palette.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        using var brush = new SolidBrush(palette.Surface);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        var rect = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        using var pen = new Pen(palette.Border);
        e.Graphics.DrawRectangle(pen, rect);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        var bounds = new Rectangle(Point.Empty, e.Item.Size);
        var y = bounds.Height / 2;
        using var pen = new Pen(palette.Divider);
        e.Graphics.DrawLine(pen, 8, y, bounds.Width - 8, y);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(2, 1, e.Item.Width - 4, e.Item.Height - 2);
        var palette = UiThemeManager.Current;

        if (e.Item.Selected || e.Item.Pressed)
        {
            using var brush = new SolidBrush(palette.SurfaceHover);
            e.Graphics.FillRectangle(brush, rect);
            return;
        }

        using var baseBrush = new SolidBrush(Color.Transparent);
        e.Graphics.FillRectangle(baseBrush, rect);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        e.TextColor = e.Item.Enabled ? palette.TextPrimary : palette.TextDisabled;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        e.ArrowColor = e.Item != null && e.Item.Enabled ? palette.TextSecondary : palette.TextDisabled;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var palette = UiThemeManager.Current;
        var rect = e.ImageRectangle;
        using var fill = new SolidBrush(palette.AccentSoft);
        using var border = new Pen(palette.Accent);
        e.Graphics.FillRectangle(fill, rect);
        e.Graphics.DrawRectangle(border, rect);

        if (rect.Width >= 8 && rect.Height >= 8)
        {
            using var checkPen = new Pen(palette.Accent, 2f);
            var p1 = new Point(rect.Left + 3, rect.Top + rect.Height / 2);
            var p2 = new Point(rect.Left + rect.Width / 2 - 1, rect.Bottom - 4);
            var p3 = new Point(rect.Right - 3, rect.Top + 4);
            e.Graphics.DrawLines(checkPen, new[] { p1, p2, p3 });
        }
    }

    private sealed class OasisMenuColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => UiThemeManager.Current.Border;
        public override Color MenuItemBorder => UiThemeManager.Current.Border;
        public override Color MenuItemSelected => UiThemeManager.Current.SurfaceHover;
        public override Color MenuItemSelectedGradientBegin => UiThemeManager.Current.SurfaceHover;
        public override Color MenuItemSelectedGradientEnd => UiThemeManager.Current.SurfaceHover;
        public override Color MenuItemPressedGradientBegin => UiThemeManager.Current.SurfaceElevated;
        public override Color MenuItemPressedGradientEnd => UiThemeManager.Current.SurfaceElevated;
        public override Color ToolStripDropDownBackground => UiThemeManager.Current.Surface;
        public override Color ImageMarginGradientBegin => UiThemeManager.Current.Surface;
        public override Color ImageMarginGradientMiddle => UiThemeManager.Current.Surface;
        public override Color ImageMarginGradientEnd => UiThemeManager.Current.Surface;
        public override Color SeparatorDark => UiThemeManager.Current.Divider;
        public override Color SeparatorLight => UiThemeManager.Current.Divider;
    }
}

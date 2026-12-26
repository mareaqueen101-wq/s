using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using RSBot.Core.UI;
using SDUI.Controls;
using Label = SDUI.Controls.Label;
using ProgressBar = SDUI.Controls.ProgressBar;

namespace RSBot.Views.Controls;

[ToolboxItem(false)]
public class CosControlBase : DoubleBufferedControl
{
    private Label label1;
    protected Label labelLevel;
    protected Label lblPetName;
    private Panel panel1;
    protected ProgressBar progressHP;

    public CosControlBase()
    {
        MiniCosControl = new MiniCosControl();
        MiniCosControl.Dock = System.Windows.Forms.DockStyle.Left;
        InitializeComponent();
    }

    public MiniCosControl MiniCosControl { get; }

    public virtual void Initialize() { }

    public virtual void Reset()
    {
        progressHP.Value = 0;
        MiniCosControl.Hp.Value = 0;

        progressHP.Maximum = 1;
        MiniCosControl.Hp.Maximum = 1;
    }

    private void InitializeComponent()
    {
        var palette = UiThemeManager.Current;
        var boldFont = UiDesignTokens.GetFont(UiFontRole.BodyBold);

        label1 = new Label();
        lblPetName = new Label();
        progressHP = new ProgressBar();
        panel1 = new Panel();
        labelLevel = new Label();
        panel1.SuspendLayout();
        SuspendLayout();
        //
        // label1
        //
        label1.ApplyGradient = false;
        label1.AutoSize = true;
        label1.ForeColor = palette.TextSecondary;
        label1.Gradient = new Color[] { Color.Gray, Color.Black };
        label1.GradientAnimation = false;
        label1.Location = new Point(14, 44);
        label1.Name = "label1";
        label1.Size = new Size(31, 20);
        label1.TabIndex = 20;
        label1.Text = "HP:";
        //
        // lblPetName
        //
        lblPetName.ApplyGradient = false;
        lblPetName.AutoSize = true;
        lblPetName.Dock = System.Windows.Forms.DockStyle.Left;
        lblPetName.Font = boldFont;
        lblPetName.ForeColor = palette.TextPrimary;
        lblPetName.Gradient = new Color[] { Color.Gray, Color.Black };
        lblPetName.GradientAnimation = false;
        lblPetName.Location = new Point(0, 0);
        lblPetName.Name = "lblPetName";
        lblPetName.Size = new Size(103, 20);
        lblPetName.TabIndex = 19;
        lblPetName.Text = "No pet found";
        //
        // progressHP
        //
        progressHP.BackColor = Color.Transparent;
        progressHP.DrawHatch = false;
        progressHP.ForeColor = palette.Error;
        progressHP.Gradient = new Color[] { Color.Empty, Color.Empty };
        progressHP.HatchType = HatchStyle.Percent10;
        progressHP.Location = new Point(48, 45);
        progressHP.Maximum = 100L;
        progressHP.MaxPercentShowValue = 100F;
        progressHP.Name = "progressHP";
        progressHP.PercentIndices = 2;
        progressHP.Radius = UiDesignTokens.RadiusSmall;
        progressHP.ShowAsPercent = false;
        progressHP.ShowValue = true;
        progressHP.Size = new Size(180, 16);
        progressHP.TabIndex = 18;
        progressHP.Text = "0 / 100";
        progressHP.Value = 0L;
        //
        // panel1
        //
        panel1.BackColor = Color.Transparent;
        panel1.Border = new System.Windows.Forms.Padding(0, 0, 0, 0);
        panel1.BorderColor = Color.Transparent;
        panel1.Controls.Add(labelLevel);
        panel1.Controls.Add(lblPetName);
        panel1.Location = new Point(48, 18);
        panel1.Name = "panel1";
        panel1.Radius = UiDesignTokens.RadiusMedium;
        panel1.ShadowDepth = 0F;
        panel1.Size = new Size(180, 21);
        panel1.TabIndex = 21;
        //
        // labelLevel
        //
        labelLevel.ApplyGradient = false;
        labelLevel.AutoSize = true;
        labelLevel.Dock = System.Windows.Forms.DockStyle.Left;
        labelLevel.Font = boldFont;
        labelLevel.ForeColor = palette.TextPrimary;
        labelLevel.Gradient = new Color[] { Color.Gray, Color.Black };
        labelLevel.GradientAnimation = false;
        labelLevel.Location = new Point(103, 0);
        labelLevel.Name = "labelLevel";
        labelLevel.Size = new Size(0, 20);
        labelLevel.TabIndex = 20;
        //
        // CosControlBase
        //
        Controls.Add(panel1);
        Controls.Add(label1);
        Controls.Add(progressHP);
        Name = "CosControlBase";
        Size = new Size(243, 79);
        panel1.ResumeLayout(false);
        panel1.PerformLayout();
        ResumeLayout(false);
        PerformLayout();
    }
}

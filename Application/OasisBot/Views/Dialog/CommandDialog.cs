using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core.Components;
using RSBot.Core.Components.Scripting;
using RSBot.Core.UI;
using SDUI.Controls;
using Label = SDUI.Controls.Label;
using Panel = System.Windows.Forms.Panel;
using TextBox = SDUI.Controls.TextBox;

namespace RSBot.Views.Dialog;

public partial class CommandDialog : UIWindowBase
{
    #region Members

    private readonly IScriptCommand _command;

    #endregion Members

    #region Constructor

    public CommandDialog(IScriptCommand command)
    {
        _command = command;
        Arguments = new Dictionary<string, string>(command.Arguments.Count);
        InitializeComponent();
        Text = $"Add command: {command.Name}";

        var palette = UiThemeManager.Current;
        var rowHeight = this.ScaleLogical(85);
        var panelWidth = this.ScaleLogical(268);
        var inputWidth = this.ScaleLogical(220);

        SuspendLayout();
        try
        {
            foreach (var arg in command.Arguments)
            {
                var panel = new Panel
                {
                    Dock = DockStyle.Top,
                    BackColor = palette.Surface,
                    ForeColor = palette.TextPrimary,
                    Size = new Size(panelWidth, rowHeight),
                    Padding = new Padding(
                        this.ScaleLogical(UiDesignTokens.Space12),
                        this.ScaleLogical(UiDesignTokens.Space4),
                        this.ScaleLogical(UiDesignTokens.Space12),
                        this.ScaleLogical(UiDesignTokens.Space4)
                    ),
                };

                var input = new TextBox
                {
                    Location = new Point(this.ScaleLogical(UiDesignTokens.Space16), this.ScaleLogical(26)),
                    Size = new Size(inputWidth, this.ScaleLogical(UiDesignTokens.InputHeight)),
                    Name = arg.Key,
                };

                input.TextChanged += Input_TextChanged;

                panel.Controls.AddRange(
                    new Control[]
                    {
                        new Label
                        {
                            Location = new Point(this.ScaleLogical(UiDesignTokens.Space12), this.ScaleLogical(2)),
                            Text = arg.Key,
                            BackColor = Color.Transparent,
                            ForeColor = palette.TextPrimary,
                            Font = UiDesignTokens.GetFont(UiFontRole.BodyBold),
                        },
                        input,
                        new Label
                        {
                            Location = new Point(this.ScaleLogical(UiDesignTokens.Space12), this.ScaleLogical(56)),
                            Text = arg.Value,
                            ForeColor = palette.TextSecondary,
                            Font = UiDesignTokens.GetFont(UiFontRole.Caption),
                            Size = new Size(
                                panelWidth - this.ScaleLogical(UiDesignTokens.Space24),
                                this.ScaleLogical(16)
                            ),
                        },
                        new Separator { Location = new Point(0, rowHeight - 2), Dock = DockStyle.Bottom },
                    }
                );

                Controls.Add(panel);
            }

            var count = Math.Max(1, command.Arguments.Count);
            Size = new Size(panelWidth, rowHeight + rowHeight * count);
            UiThemeManager.ApplyToControlTree(this, palette);
        }
        finally
        {
            ResumeLayout(performLayout: true);
        }
    }

    #endregion Constructor

    #region Events

    private void Input_TextChanged(object sender, EventArgs e)
    {
        if (sender is TextBox textBox)
            Arguments[textBox.Name] = textBox.Text;
    }

    #endregion Events

    #region Properties

    public Dictionary<string, string> Arguments { get; }

    /// <summary>
    ///     Gets the command text.
    /// </summary>
    /// <value>
    ///     The command text.
    /// </value>
    public string CommandText
    {
        get
        {
            return Arguments.Aggregate(
                _command.Name,
                (current, arg) => current + ScriptManager.ArgumentSeparator + arg.Value
            );
        }
    }

    #endregion Properties
}

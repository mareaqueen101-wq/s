using System;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views;

internal partial class AboutDialog : UIWindowBase
{
    public AboutDialog()
    {
        InitializeComponent();
        labelName.Text = Program.AssemblyTitle;
        labelDescription.Text = Program.AssemblyDescription;
        labelVersion.Text = Program.AssemblyVersion;
        UiThemeManager.ApplyToControlTree(this);
    }

    private void buttonOk_Click(object sender, EventArgs e)
    {
        Close();
    }
}

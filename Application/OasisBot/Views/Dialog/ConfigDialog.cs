using System;
using System.Text;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views;

public partial class ConfigDialog : UIWindowBase
{
    public ConfigDialog()
    {
        InitializeComponent();
        Text = "Config";
    }

    private void ExitDialog_Load(object sender, EventArgs e)
    {
        LanguageManager.Translate(this, Kernel.Language);
        UiThemeManager.ApplyToControlTree(this);

        var proxy = GlobalConfig.Profile.Bot.Proxy;
        if (proxy == null)
            return;

        try
        {
            var isActive = proxy.IsActive;
            checkBoxOnOf.Checked = isActive;
            textBoxProxyIp.Text = proxy.Ip;

            var proxyPort = proxy.Port;
            if (proxyPort > 0)
                textBoxPort.Text = proxyPort.ToString();
            textBoxId.Text = proxy.Username;
            textBoxPw.Text = proxy.Password;

            comboBoxProxyVersion.SelectedIndex = proxy.Version == 4 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log.Warn($"[ConfigDialog] Failed to populate proxy fields: {ex.Message}");
        }
    }

    private void ConfigDialog_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private void btnConfirm_Click(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(textBoxProxyIp.Text))
        {
            DialogResult = DialogResult.Retry;
            return;
        }

        if (!int.TryParse(textBoxPort.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            DialogResult = DialogResult.Retry;
            return;
        }

        GlobalConfig.Profile.Bot.Proxy.IsActive = checkBoxOnOf.Checked;
        GlobalConfig.Profile.Bot.Proxy.Ip = textBoxProxyIp.Text.Trim();
        GlobalConfig.Profile.Bot.Proxy.Port = port;
        GlobalConfig.Profile.Bot.Proxy.Username = textBoxId.Text;
        GlobalConfig.Profile.Bot.Proxy.Password = textBoxPw.Text;
        GlobalConfig.Profile.Bot.Proxy.Version = (byte)(comboBoxProxyVersion.SelectedIndex == 0 ? 4 : 5);

        GlobalConfig.Save();
    }
}

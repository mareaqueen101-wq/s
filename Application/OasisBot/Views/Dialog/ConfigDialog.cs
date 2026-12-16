using System;
using System.Drawing;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.GlobalConfigProfile;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views;

/// <summary>
/// Application configuration dialog for proxy and floating Summary Overlay settings.
/// Overlay controls are added programmatically here (rather than in the Training tab or
/// Designer.cs) because this is the existing app-level general settings dialog.
/// </summary>
public partial class ConfigDialog : UIWindowBase
{
    private System.Windows.Forms.CheckBox _chkOverlayEnabled;
    private System.Windows.Forms.CheckBox _chkOverlayClickThrough;
    private System.Windows.Forms.CheckBox _chkOverlayHideUnfocused;
    private System.Windows.Forms.NumericUpDown _numOverlayOpacity;
    private System.Windows.Forms.ComboBox _cmbOverlayCorner;
    private System.Windows.Forms.NumericUpDown _numOverlayOffsetX;
    private System.Windows.Forms.NumericUpDown _numOverlayOffsetY;
    private System.Windows.Forms.CheckBox _chkShowVitals;
    private System.Windows.Forms.CheckBox _chkShowLocation;
    private System.Windows.Forms.CheckBox _chkShowEconomy;
    private System.Windows.Forms.CheckBox _chkShowParty;
    private System.Windows.Forms.CheckBox _chkShowProtection;

    public ConfigDialog()
    {
        InitializeComponent();
        Text = "Overlay & Proxy Settings";
        InitializeOverlaySettingsSection();
    }

    private void InitializeOverlaySettingsSection()
    {
        var marginX = this.ScaleLogical(13);
        var groupWidth = Math.Max(this.ScaleLogical(301), ClientSize.Width - marginX * 2);
        var groupHeight = this.ScaleLogical(208);
        var groupTop = comboBoxProxyVersion.Bottom + this.ScaleLogical(14);
        var footerHeight = panel1.Height > 0 ? panel1.Height : this.ScaleLogical(49);

        ClientSize = new Size(ClientSize.Width, groupTop + groupHeight + this.ScaleLogical(14) + footerHeight);

        var group = new System.Windows.Forms.GroupBox
        {
            Text = "Summary Overlay",
            Location = new Point(marginX, groupTop),
            Size = new Size(groupWidth, groupHeight),
            Name = "groupSummaryOverlay",
        };

        var col1 = this.ScaleLogical(10);
        var col2 = this.ScaleLogical(152);
        var rowY = this.ScaleLogical(20);
        var rowStep = this.ScaleLogical(24);

        _chkOverlayEnabled = new System.Windows.Forms.CheckBox
        {
            Text = "Enable overlay",
            AutoSize = true,
            Location = new Point(col1, rowY),
        };

        _chkOverlayClickThrough = new System.Windows.Forms.CheckBox
        {
            Text = "Click-through",
            AutoSize = true,
            Location = new Point(col2, rowY),
        };

        rowY += rowStep;
        _chkOverlayHideUnfocused = new System.Windows.Forms.CheckBox
        {
            Text = "Hide when client not focused",
            AutoSize = true,
            Location = new Point(col1, rowY),
        };

        rowY += rowStep + this.ScaleLogical(2);
        var lblOpacity = new System.Windows.Forms.Label
        {
            Text = "Opacity %:",
            AutoSize = true,
            Location = new Point(col1, rowY + this.ScaleLogical(3)),
        };
        _numOverlayOpacity = new System.Windows.Forms.NumericUpDown
        {
            Minimum = 25,
            Maximum = 100,
            Value = 85,
            Location = new Point(this.ScaleLogical(76), rowY),
            Size = new Size(this.ScaleLogical(56), this.ScaleLogical(22)),
        };

        var lblCorner = new System.Windows.Forms.Label
        {
            Text = "Corner:",
            AutoSize = true,
            Location = new Point(col2, rowY + this.ScaleLogical(3)),
        };
        _cmbOverlayCorner = new System.Windows.Forms.ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(this.ScaleLogical(198), rowY),
            Size = new Size(this.ScaleLogical(92), this.ScaleLogical(22)),
        };
        _cmbOverlayCorner.Items.AddRange(new object[] { "TopLeft", "TopRight", "BottomLeft", "BottomRight" });

        rowY += rowStep + this.ScaleLogical(4);
        var lblOffsetX = new System.Windows.Forms.Label
        {
            Text = "Offset X:",
            AutoSize = true,
            Location = new Point(col1, rowY + this.ScaleLogical(3)),
        };
        _numOverlayOffsetX = new System.Windows.Forms.NumericUpDown
        {
            Minimum = 0,
            Maximum = OverlayGeometry.MaxOffset,
            Location = new Point(this.ScaleLogical(76), rowY),
            Size = new Size(this.ScaleLogical(56), this.ScaleLogical(22)),
        };

        var lblOffsetY = new System.Windows.Forms.Label
        {
            Text = "Offset Y:",
            AutoSize = true,
            Location = new Point(col2, rowY + this.ScaleLogical(3)),
        };
        _numOverlayOffsetY = new System.Windows.Forms.NumericUpDown
        {
            Minimum = 0,
            Maximum = OverlayGeometry.MaxOffset,
            Location = new Point(this.ScaleLogical(212), rowY),
            Size = new Size(this.ScaleLogical(56), this.ScaleLogical(22)),
        };

        rowY += rowStep + this.ScaleLogical(6);
        _chkShowVitals = new System.Windows.Forms.CheckBox
        {
            Text = "Vitals",
            AutoSize = true,
            Location = new Point(col1, rowY),
        };
        _chkShowLocation = new System.Windows.Forms.CheckBox
        {
            Text = "Location",
            AutoSize = true,
            Location = new Point(this.ScaleLogical(102), rowY),
        };
        _chkShowEconomy = new System.Windows.Forms.CheckBox
        {
            Text = "Economy",
            AutoSize = true,
            Location = new Point(this.ScaleLogical(196), rowY),
        };

        rowY += rowStep;
        _chkShowParty = new System.Windows.Forms.CheckBox
        {
            Text = "Party / Aux",
            AutoSize = true,
            Location = new Point(col1, rowY),
        };
        _chkShowProtection = new System.Windows.Forms.CheckBox
        {
            Text = "Protection",
            AutoSize = true,
            Location = new Point(this.ScaleLogical(102), rowY),
        };

        group.Controls.AddRange(
            new Control[]
            {
                _chkOverlayEnabled,
                _chkOverlayClickThrough,
                _chkOverlayHideUnfocused,
                lblOpacity,
                _numOverlayOpacity,
                lblCorner,
                _cmbOverlayCorner,
                lblOffsetX,
                _numOverlayOffsetX,
                lblOffsetY,
                _numOverlayOffsetY,
                _chkShowVitals,
                _chkShowLocation,
                _chkShowEconomy,
                _chkShowParty,
                _chkShowProtection,
            }
        );

        Controls.Add(group);
    }

    private void ExitDialog_Load(object sender, EventArgs e)
    {
        LanguageManager.Translate(this, Kernel.Language);
        Text = "Overlay & Proxy Settings";
        UiThemeManager.ApplyToControlTree(this);

        LoadProxyFields();
        LoadOverlayFields();
    }

    private void LoadProxyFields()
    {
        var proxy = GlobalConfig.Profile.Bot.Proxy;
        if (proxy == null)
            return;

        try
        {
            checkBoxOnOf.Checked = proxy.IsActive;
            textBoxProxyIp.Text = proxy.Ip;

            if (proxy.Port > 0)
                textBoxPort.Text = proxy.Port.ToString();
            textBoxId.Text = proxy.Username;
            textBoxPw.Text = proxy.Password;

            comboBoxProxyVersion.SelectedIndex = proxy.Version == 4 ? 0 : 1;
        }
        catch (Exception ex)
        {
            Log.Warn($"[ConfigDialog] Failed to populate proxy fields: {ex.Message}");
        }
    }

    private void LoadOverlayFields()
    {
        var overlay = GlobalConfig.Profile.Overlay ??= new OverlayConfig();
        _chkOverlayEnabled.Checked = overlay.OverlayEnabled;
        _chkOverlayClickThrough.Checked = overlay.OverlayClickThrough;
        _chkOverlayHideUnfocused.Checked = overlay.HideWhenNotForeground;

        var pct = (int)Math.Round(OverlayGeometry.ClampOpacity(overlay.OverlayOpacity) * 100.0);
        _numOverlayOpacity.Value = Math.Clamp(pct, 25, 100);

        var cornerIndex = (int)overlay.OverlayCorner;
        _cmbOverlayCorner.SelectedIndex = cornerIndex is >= 0 and <= 3 ? cornerIndex : 1;

        _numOverlayOffsetX.Value = OverlayGeometry.ClampOffset(overlay.OverlayOffsetX);
        _numOverlayOffsetY.Value = OverlayGeometry.ClampOffset(overlay.OverlayOffsetY);

        _chkShowVitals.Checked = overlay.ShowVitals;
        _chkShowLocation.Checked = overlay.ShowLocation;
        _chkShowEconomy.Checked = overlay.ShowEconomy;
        _chkShowParty.Checked = overlay.ShowParty;
        _chkShowProtection.Checked = overlay.ShowProtection;
    }

    private void ConfigDialog_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private void btnConfirm_Click(object sender, EventArgs e)
    {
        var proxyIp = textBoxProxyIp.Text?.Trim() ?? string.Empty;
        var proxyPortText = textBoxPort.Text?.Trim() ?? string.Empty;
        var hasProxyInput =
            checkBoxOnOf.Checked
            || !string.IsNullOrWhiteSpace(proxyIp)
            || (!string.IsNullOrWhiteSpace(proxyPortText) && proxyPortText != "0");

        if (hasProxyInput)
        {
            if (string.IsNullOrWhiteSpace(proxyIp))
            {
                DialogResult = DialogResult.Retry;
                return;
            }

            if (!int.TryParse(proxyPortText, out var port) || port is < 1 or > 65535)
            {
                DialogResult = DialogResult.Retry;
                return;
            }

            GlobalConfig.Profile.Bot.Proxy.IsActive = checkBoxOnOf.Checked;
            GlobalConfig.Profile.Bot.Proxy.Ip = proxyIp;
            GlobalConfig.Profile.Bot.Proxy.Port = port;
            GlobalConfig.Profile.Bot.Proxy.Username = textBoxId.Text;
            GlobalConfig.Profile.Bot.Proxy.Password = textBoxPw.Text;
            GlobalConfig.Profile.Bot.Proxy.Version = (byte)(comboBoxProxyVersion.SelectedIndex == 0 ? 4 : 5);
        }
        else
        {
            GlobalConfig.Profile.Bot.Proxy.IsActive = false;
        }

        SaveOverlayFields();
        GlobalConfig.Save();
    }

    private void SaveOverlayFields()
    {
        var overlay = GlobalConfig.Profile.Overlay ??= new OverlayConfig();
        overlay.OverlayEnabled = _chkOverlayEnabled.Checked;
        overlay.OverlayClickThrough = _chkOverlayClickThrough.Checked;
        overlay.HideWhenNotForeground = _chkOverlayHideUnfocused.Checked;
        overlay.OverlayOpacity = OverlayGeometry.ClampOpacity((double)_numOverlayOpacity.Value / 100.0);
        overlay.OverlayCorner = Enum.IsDefined(typeof(OverlayCorner), _cmbOverlayCorner.SelectedIndex)
            ? (OverlayCorner)_cmbOverlayCorner.SelectedIndex
            : OverlayCorner.TopRight;
        overlay.OverlayOffsetX = OverlayGeometry.ClampOffset((int)_numOverlayOffsetX.Value);
        overlay.OverlayOffsetY = OverlayGeometry.ClampOffset((int)_numOverlayOffsetY.Value);
        overlay.ShowVitals = _chkShowVitals.Checked;
        overlay.ShowLocation = _chkShowLocation.Checked;
        overlay.ShowEconomy = _chkShowEconomy.Checked;
        overlay.ShowParty = _chkShowParty.Checked;
        overlay.ShowProtection = _chkShowProtection.Checked;
    }
}

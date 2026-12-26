using System;
using System.Drawing;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.GlobalConfigProfile;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views;

/// <summary>
/// Application configuration dialog for proxy and floating Summary Overlay settings.
/// Overlay controls are added programmatically here (rather than in the Training tab or
/// Designer.cs) because this is the existing app-level general settings dialog.
/// </summary>
public partial class ConfigDialog : UIWindow
{
    private SDUI.Controls.CheckBox _chkOverlayEnabled;
    private SDUI.Controls.CheckBox _chkOverlayClickThrough;
    private SDUI.Controls.CheckBox _chkOverlayHideUnfocused;
    private NumUpDown _numOverlayOpacity;
    private SDUI.Controls.ComboBox _cmbOverlayCorner;
    private NumUpDown _numOverlayOffsetX;
    private NumUpDown _numOverlayOffsetY;
    private SDUI.Controls.CheckBox _chkShowVitals;
    private SDUI.Controls.CheckBox _chkShowLocation;
    private SDUI.Controls.CheckBox _chkShowEconomy;
    private SDUI.Controls.CheckBox _chkShowParty;
    private SDUI.Controls.CheckBox _chkShowProtection;

    public ConfigDialog()
    {
        InitializeComponent();
        ControlBox = false;
        ShowTitle = true;
        Movable = true;
        DwmMargin = 0;
        Text = "Overlay & Proxy Settings";
        MaximizeBox = false;
        MinimizeBox = false;
        InitializeOverlaySettingsSection();
    }

    private void InitializeOverlaySettingsSection()
    {
        var contentPanel = new System.Windows.Forms.Panel { Dock = DockStyle.Fill, Name = "contentPanel" };
        var existingControls = new System.Collections.Generic.List<Control>();
        foreach (Control control in Controls)
        {
            if (control != panel1)
                existingControls.Add(control);
        }

        foreach (var control in existingControls)
        {
            Controls.Remove(control);
            contentPanel.Controls.Add(control);
        }

        Controls.Add(contentPanel);
        panel1.BringToFront();
        contentPanel.BringToFront();

        var marginX = this.ScaleLogical(13);
        var targetWidth = Math.Max(ClientSize.Width, this.ScaleLogical(396));
        var extraWidth = targetWidth - ClientSize.Width;
        if (extraWidth > 0)
        {
            textBoxProxyIp.Width += extraWidth;
            label2.Left += extraWidth;
            textBoxPort.Left += extraWidth;
            textBoxId.Width += extraWidth;
            textBoxPw.Width += extraWidth;
            comboBoxProxyVersion.Width += extraWidth;
        }

        var groupWidth = targetWidth - marginX * 2;
        var groupHeight = this.ScaleLogical(232);
        var groupTop = comboBoxProxyVersion.Bottom + this.ScaleLogical(14);
        var footerHeight = panel1.Height > 0 ? panel1.Height : this.ScaleLogical(49);
        var titleHeight = Padding.Top > 0 ? Padding.Top : this.ScaleLogical(32);

        ClientSize = new Size(targetWidth, titleHeight + groupTop + groupHeight + this.ScaleLogical(14) + footerHeight);

        var group = new SDUI.Controls.GroupBox
        {
            Text = "Summary Overlay",
            Location = new Point(marginX, groupTop),
            Size = new Size(groupWidth, groupHeight),
            Name = "groupSummaryOverlay",
            Radius = 8,
        };

        var col1 = this.ScaleLogical(12);
        var col2 = this.ScaleLogical(188);
        var rowY = this.ScaleLogical(32);
        var rowStep = this.ScaleLogical(26);

        _chkOverlayEnabled = CreateOverlayCheck("Enable overlay", col1, rowY, this.ScaleLogical(162));
        _chkOverlayClickThrough = CreateOverlayCheck("Click-through", col2, rowY, this.ScaleLogical(150));

        rowY += rowStep;
        _chkOverlayHideUnfocused = CreateOverlayCheck(
            "Hide when client not focused",
            col1,
            rowY,
            groupWidth - col1 * 2
        );

        rowY += rowStep + this.ScaleLogical(4);
        var lblOpacity = new SDUI.Controls.Label
        {
            Text = "Opacity %:",
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(col1, rowY + this.ScaleLogical(4)),
        };
        _numOverlayOpacity = CreateOverlayNumber(25, 100, 85, this.ScaleLogical(84), rowY);

        var lblCorner = new SDUI.Controls.Label
        {
            Text = "Corner:",
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(col2, rowY + this.ScaleLogical(4)),
        };
        _cmbOverlayCorner = new SDUI.Controls.ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Location = new Point(this.ScaleLogical(246), rowY),
            Size = new Size(this.ScaleLogical(108), this.ScaleLogical(25)),
        };
        _cmbOverlayCorner.Items.AddRange(new object[] { "TopLeft", "TopRight", "BottomLeft", "BottomRight" });

        rowY += rowStep + this.ScaleLogical(6);
        var lblOffsetX = new SDUI.Controls.Label
        {
            Text = "Offset X:",
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(col1, rowY + this.ScaleLogical(4)),
        };
        _numOverlayOffsetX = CreateOverlayNumber(0, OverlayGeometry.MaxOffset, 0, this.ScaleLogical(84), rowY);

        var lblOffsetY = new SDUI.Controls.Label
        {
            Text = "Offset Y:",
            AutoSize = true,
            BackColor = Color.Transparent,
            Location = new Point(col2, rowY + this.ScaleLogical(4)),
        };
        _numOverlayOffsetY = CreateOverlayNumber(0, OverlayGeometry.MaxOffset, 0, this.ScaleLogical(246), rowY);

        rowY += rowStep + this.ScaleLogical(8);
        _chkShowVitals = CreateOverlayCheck("Vitals", col1, rowY, this.ScaleLogical(96));
        _chkShowLocation = CreateOverlayCheck("Location", this.ScaleLogical(122), rowY, this.ScaleLogical(106));
        _chkShowEconomy = CreateOverlayCheck("Economy", this.ScaleLogical(240), rowY, this.ScaleLogical(112));

        rowY += rowStep;
        _chkShowParty = CreateOverlayCheck("Party / Aux", col1, rowY, this.ScaleLogical(106));
        _chkShowProtection = CreateOverlayCheck("Protection", this.ScaleLogical(122), rowY, this.ScaleLogical(120));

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

        contentPanel.Controls.Add(group);
    }

    private SDUI.Controls.CheckBox CreateOverlayCheck(string text, int x, int y, int width)
    {
        return new SDUI.Controls.CheckBox
        {
            Text = text,
            AutoSize = false,
            Ripple = false,
            Location = new Point(x, y),
            Size = new Size(width, this.ScaleLogical(22)),
        };
    }

    private NumUpDown CreateOverlayNumber(decimal min, decimal max, decimal value, int x, int y)
    {
        return new NumUpDown
        {
            Minimum = min,
            Maximum = max,
            Value = value,
            MinimumSize = new Size(this.ScaleLogical(80), this.ScaleLogical(25)),
            Padding = new Padding(this.ScaleLogical(8), 0, 0, 0),
            Location = new Point(x, y),
            Size = new Size(this.ScaleLogical(84), this.ScaleLogical(25)),
        };
    }

    private void ExitDialog_Load(object sender, EventArgs e)
    {
        LanguageManager.Translate(this, Kernel.Language);
        Text = "Overlay & Proxy Settings";
        ColorScheme.BackColor = UiThemeManager.Current.AppBackground;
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

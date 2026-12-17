using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

/// <summary>
/// Dark/light-themed dialog for creating or editing a managed character's metadata
/// and bounded automatic restart policy.
/// </summary>
public sealed class CharacterEditorDialog : UIWindowBase
{
    private readonly CharacterProfile _working;
    private readonly bool _isEditMode;

    private readonly System.Windows.Forms.TextBox _txtCharacterName = new();
    private readonly System.Windows.Forms.TextBox _txtServerName = new();
    private readonly System.Windows.Forms.ComboBox _comboProfile = new();
    private readonly System.Windows.Forms.TextBox _txtAccountName = new();
    private readonly System.Windows.Forms.ComboBox _comboBotbase = new();
    private readonly System.Windows.Forms.ComboBox _comboLaunchMode = new();
    private readonly System.Windows.Forms.CheckBox _chkAutoStart = new();
    private readonly System.Windows.Forms.CheckBox _chkRestartEnabled = new();
    private readonly System.Windows.Forms.CheckBox _chkRestartOnExit = new();
    private readonly System.Windows.Forms.CheckBox _chkRestartOnIpcTimeout = new();
    private readonly System.Windows.Forms.NumericUpDown _numMaxRestarts = new();
    private readonly System.Windows.Forms.NumericUpDown _numBackoffSec = new();
    private readonly System.Windows.Forms.NumericUpDown _numResetWindowSec = new();
    private readonly System.Windows.Forms.TextBox _txtNotes = new();
    private readonly System.Windows.Forms.Label _lblModeHint = new();
    private readonly System.Windows.Forms.Label _lblRestartHeader = new();
    private readonly System.Windows.Forms.Button _btnSave = new();
    private readonly System.Windows.Forms.Button _btnCancel = new();
    private readonly List<System.Windows.Forms.Label> _labels = new();

    public CharacterProfile ResultProfile => _working.Clone();

    public CharacterEditorDialog(CharacterProfile existing = null)
    {
        _isEditMode = existing != null;
        _working = existing?.Clone() ?? new CharacterProfile { ProfileName = ProfileManager.SelectedProfile };
        _working.RestartPolicy ??= new RestartPolicy();

        DwmMargin = 0;
        Text = _isEditMode ? "Edit Character" : "Add Character";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(480, 566);

        BuildLayout();
        PopulateChoices();
        LoadValues();

        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) => UiThemeManager.ThemeChanged -= OnThemeChanged;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyTheme();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var bg = BackColor.A == 255 ? BackColor : UiThemeManager.Current.AppBackground;
        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, ClientRectangle);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(UiThemeManager.Current.Border, 1f);
        e.Graphics.DrawRectangle(pen, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
    }

    private void BuildLayout()
    {
        var y = 18;
        AddRow("Character Name *", _txtCharacterName, ref y);
        AddRow("Server Name *", _txtServerName, ref y);

        _comboProfile.DropDownStyle = ComboBoxStyle.DropDown;
        AddRow("OasisBot Profile *", _comboProfile, ref y);

        AddRow("Account Name", _txtAccountName, ref y);

        _comboBotbase.DropDownStyle = ComboBoxStyle.DropDown;
        AddRow("Botbase", _comboBotbase, ref y);

        _comboLaunchMode.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLaunchMode.SelectedIndexChanged += (_, _) => UpdateModeHint();
        AddRow("Launch Mode", _comboLaunchMode, ref y);

        _lblModeHint.AutoSize = false;
        _lblModeHint.Bounds = new Rectangle(150, y - 4, 306, 36);
        _lblModeHint.Font = UiDesignTokens.GetFont(UiFontRole.Caption);
        Controls.Add(_lblModeHint);
        y += 38;

        _chkAutoStart.Text = "Mark for auto-start (informational flag)";
        _chkAutoStart.Bounds = new Rectangle(150, y, 306, 22);
        Controls.Add(_chkAutoStart);
        y += 28;

        _lblRestartHeader.Text = "Controlled Restart Policy (bounded — never infinite)";
        _lblRestartHeader.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
        _lblRestartHeader.Bounds = new Rectangle(20, y, 436, 20);
        Controls.Add(_lblRestartHeader);
        y += 22;

        _chkRestartEnabled.Text = "Enable automatic restart on failure";
        _chkRestartEnabled.Bounds = new Rectangle(20, y, 250, 22);
        _chkRestartEnabled.CheckedChanged += (_, _) => UpdateRestartControlsEnabled();
        Controls.Add(_chkRestartEnabled);

        _chkRestartOnExit.Text = "Unexpected exit";
        _chkRestartOnExit.Bounds = new Rectangle(276, y, 118, 22);
        Controls.Add(_chkRestartOnExit);

        _chkRestartOnIpcTimeout.Text = "IPC timeout";
        _chkRestartOnIpcTimeout.Bounds = new Rectangle(396, y, 80, 22);
        Controls.Add(_chkRestartOnIpcTimeout);
        y += 26;

        _numMaxRestarts.Minimum = 0;
        _numMaxRestarts.Maximum = RestartPolicy.AbsoluteMaxRestarts;
        AddCompactMetric("Max (0..20)", _numMaxRestarts, 20, y);

        _numBackoffSec.Minimum = 1;
        _numBackoffSec.Maximum = 300;
        AddCompactMetric("Backoff (s)", _numBackoffSec, 174, y);

        _numResetWindowSec.Minimum = 30;
        _numResetWindowSec.Maximum = 3600;
        AddCompactMetric("Reset (s)", _numResetWindowSec, 326, y);
        y += 36;

        _txtNotes.Multiline = true;
        _txtNotes.ScrollBars = ScrollBars.Vertical;
        AddRow("Notes", _txtNotes, ref y, height: 60);

        _btnSave.Text = _isEditMode ? "Save Changes" : "Add Character";
        _btnSave.Bounds = new Rectangle(248, ClientSize.Height - 48, 108, 32);
        _btnSave.FlatStyle = FlatStyle.Flat;
        _btnSave.FlatAppearance.BorderSize = 0;
        _btnSave.Tag = "private";
        _btnSave.Click += OnSaveClick;

        _btnCancel.Text = "Cancel";
        _btnCancel.Bounds = new Rectangle(364, ClientSize.Height - 48, 92, 32);
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.FlatAppearance.BorderSize = 1;
        _btnCancel.DialogResult = DialogResult.Cancel;
        _btnCancel.Tag = "private";

        Controls.Add(_btnSave);
        Controls.Add(_btnCancel);
        AcceptButton = _btnSave;
        CancelButton = _btnCancel;
    }

    private void AddCompactMetric(string caption, System.Windows.Forms.NumericUpDown num, int x, int y)
    {
        var label = new System.Windows.Forms.Label
        {
            Text = caption,
            AutoSize = false,
            Bounds = new Rectangle(x, y + 2, 74, 20),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _labels.Add(label);
        Controls.Add(label);

        num.Bounds = new Rectangle(x + 74, y, 60, 24);
        Controls.Add(num);
    }

    private void AddRow(string caption, Control input, ref int y, int height = 25)
    {
        var label = new System.Windows.Forms.Label
        {
            Text = caption,
            AutoSize = false,
            Bounds = new Rectangle(20, y, 124, Math.Min(height, 25)),
            TextAlign = ContentAlignment.MiddleLeft,
        };
        _labels.Add(label);
        Controls.Add(label);

        input.Bounds = new Rectangle(150, y, 306, height);
        Controls.Add(input);
        y += height + 10;
    }

    private void PopulateChoices()
    {
        _comboProfile.Items.Clear();
        foreach (var profile in ProfileManager.Profiles)
            _comboProfile.Items.Add(profile);

        if (_comboProfile.Items.Count == 0)
            _comboProfile.Items.Add("Default");

        _comboBotbase.Items.Clear();
        var botbases = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RSBot.Training" };
        if (Kernel.BotbaseManager?.Bots != null)
        {
            foreach (var key in Kernel.BotbaseManager.Bots.Keys)
                botbases.Add(key);
        }

        foreach (var name in botbases.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            _comboBotbase.Items.Add(name);

        _comboLaunchMode.Items.Clear();
        foreach (BotLaunchMode mode in Enum.GetValues(typeof(BotLaunchMode)))
            _comboLaunchMode.Items.Add(mode);
    }

    private void LoadValues()
    {
        _txtCharacterName.Text = _working.CharacterName;
        _txtServerName.Text = _working.ServerName;
        _comboProfile.Text = string.IsNullOrWhiteSpace(_working.ProfileName) ? "Default" : _working.ProfileName;
        _txtAccountName.Text = _working.AccountName;
        _comboBotbase.Text = string.IsNullOrWhiteSpace(_working.BotbaseName) ? "RSBot.Training" : _working.BotbaseName;
        _comboLaunchMode.SelectedItem = _working.LaunchMode;
        _chkAutoStart.Checked = _working.AutoStart;
        _txtNotes.Text = _working.Notes;

        var policy = _working.RestartPolicy ?? new RestartPolicy();
        _chkRestartEnabled.Checked = policy.Enabled;
        _chkRestartOnExit.Checked = policy.RestartOnUnexpectedExit;
        _chkRestartOnIpcTimeout.Checked = policy.RestartOnIpcTimeout;
        _numMaxRestarts.Value = Math.Clamp(policy.EffectiveMaxRestarts, 0, RestartPolicy.AbsoluteMaxRestarts);
        _numBackoffSec.Value = Math.Clamp(policy.EffectiveBackoffSeconds, 1, 300);
        _numResetWindowSec.Value = Math.Clamp(policy.EffectiveResetWindowSeconds, 30, 3600);

        UpdateModeHint();
        UpdateRestartControlsEnabled();
    }

    private void UpdateRestartControlsEnabled()
    {
        var enabled = _chkRestartEnabled.Checked;
        _chkRestartOnExit.Enabled = enabled;
        _chkRestartOnIpcTimeout.Enabled = enabled;
        _numMaxRestarts.Enabled = enabled;
        _numBackoffSec.Enabled = enabled;
        _numResetWindowSec.Enabled = enabled;
    }

    private void UpdateModeHint()
    {
        var mode = _comboLaunchMode.SelectedItem is BotLaunchMode m ? m : BotLaunchMode.Headless;
        switch (mode)
        {
            case BotLaunchMode.AttachCurrent:
                _lblModeHint.Text =
                    "Controls the active in-process bot. Live HP/MP, area, and Pause/Resume are supported.";
                break;
            case BotLaunchMode.Headless:
                _lblModeHint.Text =
                    "Spawns an isolated --headless process with Named Pipe IPC, live telemetry, and Pause/Resume.";
                break;
            case BotLaunchMode.Clientless:
                _lblModeHint.Text =
                    "Spawns an isolated --launch-clientless process with Named Pipe IPC telemetry and Pause/Resume.";
                break;
            case BotLaunchMode.Client:
                _lblModeHint.Text =
                    "Spawns an isolated --launch-client GUI process with Named Pipe IPC telemetry and Pause/Resume.";
                break;
            default:
                _lblModeHint.Text = string.Empty;
                break;
        }
    }

    private void OnSaveClick(object sender, EventArgs e)
    {
        var candidate = _working.Clone();
        candidate.CharacterName = _txtCharacterName.Text.Trim();
        candidate.ServerName = _txtServerName.Text.Trim();
        candidate.ProfileName = _comboProfile.Text.Trim();
        candidate.AccountName = _txtAccountName.Text.Trim();
        var botbase = _comboBotbase.Text.Trim();
        candidate.BotbaseName = string.IsNullOrWhiteSpace(botbase) ? "RSBot.Training" : botbase;
        candidate.LaunchMode = _comboLaunchMode.SelectedItem is BotLaunchMode m ? m : BotLaunchMode.Headless;
        candidate.AutoStart = _chkAutoStart.Checked;
        candidate.Notes = _txtNotes.Text.Trim();
        candidate.RestartPolicy = new RestartPolicy
        {
            Enabled = _chkRestartEnabled.Checked,
            RestartOnUnexpectedExit = _chkRestartOnExit.Checked,
            RestartOnIpcTimeout = _chkRestartOnIpcTimeout.Checked,
            MaxRestarts = (int)_numMaxRestarts.Value,
            BackoffSeconds = (int)_numBackoffSec.Value,
            ResetWindowSeconds = (int)_numResetWindowSec.Value,
        };

        try
        {
            CharacterProfileValidator.ValidateProfile(candidate);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Invalid Character", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (!ProfileManager.ProfileExists(candidate.ProfileName))
        {
            var create = MessageBox.Show(
                this,
                $"OasisBot profile '{candidate.ProfileName}' does not exist yet.\nCreate it now?",
                "Create Profile",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question
            );
            if (create == DialogResult.Yes && !ProfileManager.Add(candidate.ProfileName))
            {
                MessageBox.Show(
                    this,
                    $"Could not create profile '{candidate.ProfileName}'.",
                    "Profile Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
                return;
            }
        }

        _working.CharacterName = candidate.CharacterName;
        _working.ServerName = candidate.ServerName;
        _working.ProfileName = candidate.ProfileName;
        _working.AccountName = candidate.AccountName;
        _working.BotbaseName = candidate.BotbaseName;
        _working.LaunchMode = candidate.LaunchMode;
        _working.AutoStart = candidate.AutoStart;
        _working.Notes = candidate.Notes;
        _working.RestartPolicy = candidate.RestartPolicy.Clone();

        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => ApplyTheme(palette));
    }

    private void ApplyTheme(UiPalette palette = null)
    {
        if (IsDisposed || Disposing)
            return;

        palette ??= UiThemeManager.Current;
        ColorScheme.BackColor = palette.AppBackground;
        BackColor = palette.AppBackground;
        ForeColor = palette.TextPrimary;

        foreach (var lbl in _labels)
        {
            lbl.BackColor = palette.AppBackground;
            lbl.ForeColor = palette.TextPrimary;
        }

        _lblRestartHeader.BackColor = palette.AppBackground;
        _lblRestartHeader.ForeColor = palette.TextPrimary;
        _lblModeHint.BackColor = palette.AppBackground;
        _lblModeHint.ForeColor = palette.TextSecondary;
        _chkAutoStart.BackColor = palette.AppBackground;
        _chkAutoStart.ForeColor = palette.TextPrimary;
        _chkRestartEnabled.BackColor = palette.AppBackground;
        _chkRestartEnabled.ForeColor = palette.TextPrimary;
        _chkRestartOnExit.BackColor = palette.AppBackground;
        _chkRestartOnIpcTimeout.BackColor = palette.AppBackground;
        _chkRestartOnExit.ForeColor = palette.TextPrimary;
        _chkRestartOnIpcTimeout.ForeColor = palette.TextPrimary;

        StyleInput(_txtCharacterName, palette);
        StyleInput(_txtServerName, palette);
        StyleInput(_comboProfile, palette);
        StyleInput(_txtAccountName, palette);
        StyleInput(_comboBotbase, palette);
        StyleInput(_comboLaunchMode, palette);
        StyleInput(_numMaxRestarts, palette);
        StyleInput(_numBackoffSec, palette);
        StyleInput(_numResetWindowSec, palette);
        StyleInput(_txtNotes, palette);

        _btnSave.BackColor = palette.PrimaryAccent;
        _btnSave.ForeColor = Color.White;
        _btnCancel.BackColor = palette.Surface;
        _btnCancel.ForeColor = palette.TextPrimary;
        _btnCancel.FlatAppearance.BorderColor = palette.Border;

        Invalidate(true);
    }

    private static void StyleInput(Control control, UiPalette palette)
    {
        control.BackColor = palette.Surface;
        control.ForeColor = palette.TextPrimary;
        if (control is System.Windows.Forms.TextBox tb)
            tb.BorderStyle = BorderStyle.FixedSingle;
    }
}

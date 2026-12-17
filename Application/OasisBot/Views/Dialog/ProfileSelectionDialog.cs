using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core.Components;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

public partial class ProfileSelectionDialog : UIWindowBase
{
    public ProfileSelectionDialog()
    {
        InitializeComponent();

        // Disable Designer DwmMargin = -1 glass sheet, which breaks dark background painting
        // and causes ClearType/DrawParentBackground ghosting on Windows 10/11.
        DwmMargin = 0;

        btnOK.Tag = "private";
        buttonCreateProfile.Tag = "private";
        buttonDeleteProfile.Tag = "private";

        LoadProfiles();
        checkSaveSelection.Checked = !ProfileManager.ShowProfileDialog;
        UpdateDeleteButtonState();

        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) => UiThemeManager.ThemeChanged -= OnThemeChanged;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyDialogTheme();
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

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => ApplyDialogTheme(palette));
    }

    private void ApplyDialogTheme(UiPalette palette = null)
    {
        if (IsDisposed || Disposing)
            return;

        palette ??= UiThemeManager.Current;
        ColorScheme.BackColor = palette.AppBackground;
        BackColor = palette.AppBackground;
        ForeColor = palette.TextPrimary;

        UiThemeManager.ApplyToControlTree(this, palette);

        label1.AutoSize = false;
        label1.BackColor = palette.AppBackground;
        label1.ForeColor = palette.TextPrimary;
        label1.TextAlign = ContentAlignment.MiddleLeft;
        var labelLeft = this.ScaleLogical(16);
        label1.Bounds = new Rectangle(
            labelLeft,
            comboProfiles.Top,
            Math.Max(this.ScaleLogical(92), comboProfiles.Left - labelLeft - this.ScaleLogical(6)),
            comboProfiles.Height
        );

        checkSaveSelection.AutoSize = false;
        checkSaveSelection.BackColor = palette.AppBackground;
        checkSaveSelection.ForeColor = palette.TextPrimary;
        checkSaveSelection.Bounds = new Rectangle(
            comboProfiles.Left,
            checkSaveSelection.Top,
            Math.Max(this.ScaleLogical(160), comboProfiles.Width),
            this.ScaleLogical(24)
        );

        comboProfiles.BackColor = palette.Surface;
        comboProfiles.ForeColor = palette.TextPrimary;

        btnOK.Color = palette.PrimaryAccent;
        btnOK.ForeColor = Color.White;
        buttonCreateProfile.Color = palette.Success;
        buttonCreateProfile.ForeColor = Color.White;
        buttonDeleteProfile.Color = palette.Danger;
        buttonDeleteProfile.ForeColor = Color.White;

        UpdateDeleteButtonState();
        Invalidate(true);
    }

    /// <summary>
    ///     Gets the selected profile.
    /// </summary>
    /// <value>
    ///     The selected profile.
    /// </value>
    public string SelectedProfile { get; private set; }

    #region Methods

    private void LoadProfiles()
    {
        comboProfiles.BeginUpdate();
        try
        {
            comboProfiles.Items.Clear();
            comboProfiles.Items.AddRange(ProfileManager.Profiles);
            comboProfiles.SelectedItem = ProfileManager.SelectedProfile;
        }
        finally
        {
            comboProfiles.EndUpdate();
        }

        UpdateDeleteButtonState();
    }

    private void UpdateDeleteButtonState()
    {
        var selected = comboProfiles.SelectedItem as string;
        buttonDeleteProfile.Enabled =
            !string.IsNullOrWhiteSpace(selected)
            && !string.Equals(selected, "Default", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(selected, ProfileManager.SelectedProfile, StringComparison.OrdinalIgnoreCase);
    }

    private string CreateNewProfile()
    {
        using var inputDialog = new InputDialog("New profile", "New profile", "Please enter a profile name");
        if (inputDialog.ShowDialog(this) != DialogResult.OK)
            return string.Empty;

        var profile = (inputDialog.Value as string)?.Trim() ?? string.Empty;

        if (!ProfileManager.IsValidProfileName(profile))
        {
            MessageBox.Show(
                this,
                "The profile name contains invalid characters!",
                "Invalid name",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return string.Empty;
        }

        if (ProfileManager.ProfileExists(profile))
        {
            MessageBox.Show(
                this,
                $"The profile name '{profile}' already exists!",
                "Invalid name",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return string.Empty;
        }

        string[] reservedNames = { "Profiles", "Default", "Settings" };
        if (reservedNames.Any(n => n.Equals(profile, StringComparison.InvariantCultureIgnoreCase)))
        {
            MessageBox.Show(
                this,
                $"The name '{profile}' is reserved and cannot be used!",
                "Reserved name",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return string.Empty;
        }

        if (ProfileManager.Add(profile, false))
            return profile;

        return string.Empty;
    }

    #endregion Methods

    #region Events

    private void comboProfiles_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboProfiles.SelectedItem == null)
        {
            UpdateDeleteButtonState();
            return;
        }

        SelectedProfile = (string)comboProfiles.SelectedItem;
        UpdateDeleteButtonState();
    }

    private void checkSaveSelection_CheckedChanged(object sender, EventArgs e)
    {
        ProfileManager.ShowProfileDialog = !checkSaveSelection.Checked;
    }

    private void buttonDeleteProfile_Click(object sender, EventArgs e)
    {
        var selectedProfile = (string)comboProfiles.SelectedItem;
        if (selectedProfile == "Default") //Default
        {
            MessageBox.Show(
                "You can not delete the default profile!",
                "Default profile",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return;
        }

        if (ProfileManager.SelectedProfile == (string)comboProfiles.SelectedItem) //Active profile?
        {
            MessageBox.Show(
                "You can not delete the active profile!",
                "Profile active",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );

            return;
        }

        if (
            MessageBox.Show(
                $"Do you want to delete the profile {comboProfiles.SelectedItem} from the list?\nThis will not delete the user data.",
                "Delete profile?",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question
            ) != DialogResult.OK
        )
            return;

        ProfileManager.Remove((string)comboProfiles.SelectedItem);

        LoadProfiles();
    }

    private void buttonCreateProfile_Click(object sender, EventArgs e)
    {
        SelectedProfile = CreateNewProfile();

        LoadProfiles();
    }

    #endregion Events
}

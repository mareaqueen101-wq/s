using System;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core.Components;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

public partial class ProfileSelectionDialog : UIWindowBase
{
    public ProfileSelectionDialog()
    {
        InitializeComponent();

        LoadProfiles();
        checkSaveSelection.Checked = !ProfileManager.ShowProfileDialog;
        UiThemeManager.ApplyToControlTree(this);
        UpdateDeleteButtonState();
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

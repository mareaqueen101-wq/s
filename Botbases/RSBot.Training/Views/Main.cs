using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.UI;
using RSBot.Training.Bot;
using RSBot.Training.Views.Dialogs;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;

namespace RSBot.Training.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, IConfigurationReloadable
{
    private const int ScriptRecorderOwnerId = 2000;

    #region Fields

    private bool _settingsLoaded;
    private bool _updatingMasterDropdown;
    private Action<PartyMember> _onPartyMemberChanged;
    private SDUI.Controls.Button _btnRefetchNavLink;
    private SDUI.Controls.GroupBox _groupBoxAssistant;
    private CheckBox _chkAssistantMode;
    private CheckBox _chkAssistantCombat;
    private System.Windows.Forms.Label _lblFollow;
    private NumUpDown _numFollowDistance;
    private System.Windows.Forms.Label _lblCombat;
    private NumUpDown _numCombatRadius;
    private System.Windows.Forms.Label _lblMaster;
    private SDUI.Controls.ComboBox _comboMasterName;
    private System.Windows.Forms.Label _lblAssistantState;

    #endregion Fields

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        InitializeCustomComponents();
        SubscribeEvents();

        lvAvoidance.Items[0].Tag = MonsterRarity.General;
        lvAvoidance.Items[1].Tag = MonsterRarity.Champion;
        lvAvoidance.Items[2].Tag = MonsterRarity.Giant;
        lvAvoidance.Items[3].Tag = MonsterRarity.GeneralParty;
        lvAvoidance.Items[4].Tag = MonsterRarity.ChampionParty;
        lvAvoidance.Items[5].Tag = MonsterRarity.GiantParty;
        lvAvoidance.Items[6].Tag = MonsterRarity.Unique | MonsterRarity.Unique2;
        lvAvoidance.Items[7].Tag = MonsterRarity.EliteStrong;
        lvAvoidance.Items[8].Tag = MonsterRarity.Elite;
        lvAvoidance.Items[9].Tag = MonsterRarity.Event;
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        _onPartyMemberChanged = _ => OnPartyChanged();
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnSetTrainingArea", OnSetTrainingArea);
        EventManager.SubscribeEvent("OnSaveScript", new Action<int, string>(OnSaveScript));
        EventManager.SubscribeEvent("OnPartyData", OnPartyChanged);
        EventManager.SubscribeEvent("OnPartyDismiss", OnPartyChanged);
        EventManager.SubscribeEvent("OnPartyLeaderChange", OnPartyChanged);
        EventManager.SubscribeEvent("OnPartyMemberJoin", _onPartyMemberChanged);
        EventManager.SubscribeEvent("OnPartyMemberLeave", _onPartyMemberChanged);
        EventManager.SubscribeEvent("OnPartyMemberBanned", _onPartyMemberChanged);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnPartyChanged);
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkBoxDontFollowMobs":
                    checkbox.Checked = PlayerConfig.Profile.Training.AttackWeakerFirst;
                    break;
                case "checkAttackWeakerFirst":
                    checkbox.Checked = PlayerConfig.Profile.Training.DontFollowMobs;
                    break;
                case "checkBoxDimensionPillar":
                    checkbox.Checked = PlayerConfig.Profile.Training.IgnoreDimensionPillar;
                    break;
            }
        }

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkBerzerkWhenFull":
                    checkbox.Checked = PlayerConfig.Profile.Training.BerserkWhenFull;
                    break;
                case "checkBerserkOnMonsterRarity":
                    checkbox.Checked = PlayerConfig.Profile.Training.BerserkOnMonsterRarity;
                    break;
                case "checkBerzerkMonsterAmount":
                    checkbox.Checked = PlayerConfig.Profile.Training.BerserkOnMonsterAmount;
                    break;
                case "checkBerzerkAvoidance":
                    checkbox.Checked = PlayerConfig.Profile.Training.BerserkAvoidance;
                    break;
            }
        }

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numBerzerkMonsterAmount":
                    num.Value = (decimal)PlayerConfig.Profile.Training.MinBerserkMonsterAmount;
                    break;
            }
        }

        foreach (var checkbox in groupBoxWalkback.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffs":
                    checkbox.Checked = PlayerConfig.Profile.Training.CastBuffs;
                    break;
                case "checkUseMount":
                    checkbox.Checked = PlayerConfig.Profile.Training.UseMount;
                    break;
                case "checkUseSpeedDrug":
                    checkbox.Checked = PlayerConfig.Profile.Training.UseSpeedDrug;
                    break;
                case "checkBoxUseReverse":
                    checkbox.Checked = PlayerConfig.Profile.Training.UseReverseScroll;
                    break;
            }
        }

        radioCenter.Checked = PlayerConfig.Profile.Training.ReturnToCenter;
        radioWalkAround.Checked = PlayerConfig.Profile.Training.WalkAround;

        var training = PlayerConfig.Profile.Training;
        if (_chkAssistantMode != null)
        {
            _chkAssistantMode.Checked = training.AssistantModeEnabled;
            _chkAssistantCombat.Checked = training.AssistantCombatEnabled;
            _numFollowDistance.Value = Math.Clamp(training.FollowDistance, 1, 30);
            _numCombatRadius.Value = Math.Clamp(training.CombatRadius, 1, 50);
            _numCombatRadius.Enabled = training.AssistantCombatEnabled;
            groupBoxArea.Enabled = !training.AssistantModeEnabled;
            RefreshMasterMembers(PlayerConfig.Profile.Party?.MasterCharacterName ?? string.Empty);
            var assistant = Training.Container.Bot?.Assistant;
            UpdateAssistantStateLabel(assistant?.State ?? AssistantState.Following);
        }

        LoadAvoidance();
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void ApplySettings()
    {
        foreach (var checkbox in groupBoxAdvanced.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkBoxDontFollowMobs":
                    PlayerConfig.Profile.Training.AttackWeakerFirst = checkbox.Checked;
                    break;
                case "checkAttackWeakerFirst":
                    PlayerConfig.Profile.Training.DontFollowMobs = checkbox.Checked;
                    break;
                case "checkBoxDimensionPillar":
                    PlayerConfig.Profile.Training.IgnoreDimensionPillar = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxBerserk.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkBerzerkWhenFull":
                    PlayerConfig.Profile.Training.BerserkWhenFull = checkbox.Checked;
                    break;
                case "checkBerserkOnMonsterRarity":
                    PlayerConfig.Profile.Training.BerserkOnMonsterRarity = checkbox.Checked;
                    break;
                case "checkBerzerkMonsterAmount":
                    PlayerConfig.Profile.Training.BerserkOnMonsterAmount = checkbox.Checked;
                    break;
                case "checkBerzerkAvoidance":
                    PlayerConfig.Profile.Training.BerserkAvoidance = checkbox.Checked;
                    break;
            }
        }

        foreach (var num in groupBoxBerserk.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numBerzerkMonsterAmount":
                    PlayerConfig.Profile.Training.MinBerserkMonsterAmount = (byte)num.Value;
                    break;
            }
        }

        foreach (var checkbox in groupBoxWalkback.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffs":
                    PlayerConfig.Profile.Training.CastBuffs = checkbox.Checked;
                    break;
                case "checkUseMount":
                    PlayerConfig.Profile.Training.UseMount = checkbox.Checked;
                    break;
                case "checkUseSpeedDrug":
                    PlayerConfig.Profile.Training.UseSpeedDrug = checkbox.Checked;
                    break;
                case "checkBoxUseReverse":
                    PlayerConfig.Profile.Training.UseReverseScroll = checkbox.Checked;
                    break;
            }
        }

        PlayerConfig.Profile.Training.ReturnToCenter = radioCenter.Checked;
        PlayerConfig.Profile.Training.WalkAround = radioWalkAround.Checked;

        if (_chkAssistantMode != null)
        {
            PlayerConfig.Profile.Training.AssistantModeEnabled = _chkAssistantMode.Checked;
            PlayerConfig.Profile.Training.AssistantCombatEnabled = _chkAssistantCombat.Checked;
            PlayerConfig.Profile.Training.FollowDistance = (int)_numFollowDistance.Value;
            PlayerConfig.Profile.Training.CombatRadius = (int)_numCombatRadius.Value;
            _numCombatRadius.Enabled = _chkAssistantCombat.Checked;
            groupBoxArea.Enabled = !_chkAssistantMode.Checked;
            if (PlayerConfig.Profile.Party != null)
            {
                var selectedMaster = (_comboMasterName.SelectedItem as MasterPartyOption)?.Name ?? string.Empty;
                PlayerConfig.Profile.Party.MasterCharacterName = selectedMaster;
            }
        }

        PlayerConfig.Save();
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the settings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void settings_CheckedChanged(object sender, EventArgs e)
    {
        if (_settingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Handles the ValueChanged event of the numSettings control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void numSettings_ValueChanged(object sender, EventArgs e)
    {
        if (_settingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Called when the script recorder saves a script.
    /// </summary>
    /// <param name="ownerId"></param>
    /// <param name="path"></param>
    private void OnSaveScript(int ownerId, string path)
    {
        if (IsDisposed || Disposing)
            return;

        if (ownerId != ScriptRecorderOwnerId)
            return;

        txtWalkscript.Text = path;
        PlayerConfig.Profile.Training.WalkbackFile = path;
        PlayerConfig.Save();
    }

    /// <summary>
    ///     Called when the training area has been set to a certain location. Will append a new script command "area" and
    ///     update the UI.
    /// </summary>
    private void OnSetTrainingArea()
    {
        if (IsDisposed || Disposing)
            return;

        if (InvokeRequired)
        {
            // Fired from bot/script/network threads: the scope check and the text updates
            // must run on the UI thread, where an editing scope (if any) is active for the
            // Configure Character dialog.
            if (IsHandleCreated)
                BeginInvoke(new System.Action(OnSetTrainingArea));
            return;
        }

        var area = PlayerConfig.IsScopeActive ? null : Kernel.Bot?.Botbase?.Area;

        if (area == null)
        {
            // Configure Character dialog or no running botbase: reflect the saved
            // configuration instead of dereferencing live runtime state that may not exist.
            // Appending a script command is a runtime operation of a running bot and is
            // skipped in that case.
            var configured = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);
            if (configured == null)
            {
                // This character has no configured area yet: clear instead of leaving a
                // previous character's coordinates on screen - Apply would save them into
                // this character's profile.
                if (PlayerConfig.IsScopeActive)
                    ClearTrainingAreaFields();
                return;
            }

            txtXCoord.Text = configured.X.ToString("0.0");
            txtYCoord.Text = configured.Y.ToString("0.0");
            txtRadius.Text = configured.Radius.ToString();
            txtRegion.Text = configured.Region.ToString();
            return;
        }

        txtXCoord.Text = area.Value.Position.X.ToString("0.0");
        txtYCoord.Text = area.Value.Position.Y.ToString("0.0");
        txtRadius.Text = area.Value.Radius.ToString();
        txtRegion.Text = area.Value.Position.Region.Id.ToString();

        EventManager.FireEvent("AppendScriptCommand", area.Value.GetScriptLine());
    }

    /// <summary>
    ///     Saves the avoidance.
    /// </summary>
    private void SaveAvoidance()
    {
        var avoid = new List<MonsterRarity>();
        var prefer = new List<MonsterRarity>();
        var berserk = new List<MonsterRarity>();
        foreach (ListViewItem item in lvAvoidance.Items)
            if (item.Group == lvAvoidance.Groups["grpAvoid"])
                avoid.Add((MonsterRarity)item.Tag);
            else if (item.Group == lvAvoidance.Groups["grpPrefer"])
                prefer.Add((MonsterRarity)item.Tag);
            else if (item.Group == lvAvoidance.Groups["grpBerserk"])
                berserk.Add((MonsterRarity)item.Tag);

        PlayerConfig.Profile.Avoidance.AvoidMonsters = avoid;
        PlayerConfig.Profile.Avoidance.PreferMonsters = prefer;
        PlayerConfig.Profile.Avoidance.BerserkMonsters = berserk;

        PlayerConfig.Save();
    }

    /// <summary>
    ///     Loads the avoidance.
    /// </summary>
    private void LoadAvoidance()
    {
        var prefer = (PlayerConfig.Profile.Avoidance.PreferMonsters ?? new List<MonsterRarity>()).ToLookup(
            p => "Prefer",
            p => p
        );
        var avoid = (PlayerConfig.Profile.Avoidance.AvoidMonsters ?? new List<MonsterRarity>()).ToLookup(
            p => "Avoid",
            p => p
        );
        var berserk = (PlayerConfig.Profile.Avoidance.BerserkMonsters ?? new List<MonsterRarity>()).ToLookup(
            p => "Berserk",
            p => p
        );

        foreach (var group in avoid.Union(prefer).Union(berserk))
        foreach (var item in group)
        {
            var listViewItem = lvAvoidance
                .Items.Cast<ListViewItem>()
                .FirstOrDefault(p => ((MonsterRarity)p.Tag & item) == item);
            if (listViewItem == null)
                continue;

            listViewItem.Group = lvAvoidance.Groups[$"grp{group.Key}"];
        }
    }

    /// <summary>
    ///     Handles the Click event of the btnGetCurrent control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void btnGetCurrent_Click(object sender, EventArgs e)
    {
        ushort region;
        float xOffset;
        float yOffset;
        float zOffset;

        if (PlayerConfig.IsScopeActive)
        {
            // Configure Character dialog: the position must come from the configured
            // character's own live session, never from a different logged-in character.
            // Re-query first so the position reflects where the character is NOW rather
            // than where it was when the dialog opened.
            var live = await LiveDataHub.RefreshSnapshotAsync();
            if (IsDisposed || Disposing)
                return;

            if (live is not { HasLiveSession: true })
            {
                Log.Warn("No live session for this character: cannot read its current position.");
                return;
            }

            region = live.RegionId;
            xOffset = live.PosXOffset;
            yOffset = live.PosYOffset;
            zOffset = live.PosZ;
        }
        else
        {
            if (Game.Player == null)
                return;

            var pos = Game.Player.Position;
            region = pos.Region.Id;
            xOffset = pos.XOffset;
            yOffset = pos.YOffset;
            zOffset = pos.ZOffset;
        }

        var currentArea = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);
        if (currentArea == null)
        {
            currentArea = new Core.PlayerConfigProfile.TrainingAreaConfig { IsActive = true };
            PlayerConfig.Profile.Training.Areas.Add(currentArea);
        }

        currentArea.Region = region;
        currentArea.X = xOffset;
        currentArea.Y = yOffset;
        currentArea.Z = zOffset;

        PlayerConfig.Save();

        EventManager.FireEvent("OnSetTrainingArea");
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtXCoord control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtXCoord_TextChanged(object sender, EventArgs e)
    {
        if (!float.TryParse(txtXCoord.Text, out var result))
            return;
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtYCoord control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtYCoord_TextChanged(object sender, EventArgs e)
    {
        if (!float.TryParse(txtYCoord.Text, out var result))
            return;
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtRadius control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtRadius_TextChanged(object sender, EventArgs e)
    {
        if (!int.TryParse(txtRadius.Text, out var result))
            return;

        var currentArea = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);

        if (currentArea == null)
        {
            currentArea = new Core.PlayerConfigProfile.TrainingAreaConfig { Name = "Default", IsActive = true };
            PlayerConfig.Profile.Training.Areas.Add(currentArea);
        }

        PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive).Radius = result;
        PlayerConfig.Save();
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtRegion control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtRegion_TextChanged(object sender, EventArgs e)
    {
        if (!ushort.TryParse(txtRegion.Text, out ushort result))
            return;
    }

    /// <summary>
    ///     Handles the Click event of the btnApplyArea control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnApplyArea_Click(object sender, EventArgs e)
    {
        if (
            !float.TryParse(txtYCoord.Text, out var y)
            || !float.TryParse(txtXCoord.Text, out var x)
            || !ushort.TryParse(txtRegion.Text, out ushort region)
        )
        {
            Log.Warn("[Training area] Check that the X, Y, and Region coordinates have been entered correctly.");
            return;
        }

        TrainingManager.ApplyTrainingArea(x, y, region);
    }

    /// <summary>
    ///     Handles the Click event of the btnBrowse control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnBrowse_Click(object sender, EventArgs e)
    {
        var diag = new OpenFileDialog
        {
            Filter = @"RSBot Bot script (*.rbs)|*.rbs",
            Title = @"Browse for a walkback script",
        };

        if (diag.ShowDialog() != DialogResult.OK)
            return;

        txtWalkscript.Text = diag.FileName;
        PlayerConfig.Profile.Training.WalkbackFile = txtWalkscript.Text;
        PlayerConfig.Save();
        btnRemove.Visible = true;
    }

    /// <summary>
    ///     Handles the Click event of the btnAvoid control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void btnAvoid_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;

        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpAvoid"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnPrefer control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnPrefer_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpPrefer"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnBerserk control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnBerserk_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpBerserk"];

        SaveAvoidance();
    }

    /// <summary>
    ///     Handles the Click event of the btnNoCustomBehavior control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnNoCustomBehavior_Click(object sender, EventArgs e)
    {
        if (lvAvoidance.SelectedItems.Count <= 0)
            return;
        foreach (ListViewItem item in lvAvoidance.SelectedItems)
            item.Group = lvAvoidance.Groups["grpNone"];

        SaveAvoidance();
    }

    /// <summary>
    /// </summary>
    private void OnLoadCharacter()
    {
        if (IsDisposed || Disposing)
            return;

        if (InvokeRequired)
        {
            // Fired from the network thread-pool (character data) and other background
            // threads: run on the UI thread so the scope check sees the dialog state.
            if (IsHandleCreated)
                BeginInvoke(new System.Action(OnLoadCharacter));
            return;
        }

        if (PlayerConfig.IsScopeActive)
        {
            // Configure Character dialog: show the configured active area of the isolated
            // copy instead of the live bot's runtime area.
            var activeArea = PlayerConfig.Profile.Training.Areas.Find(a => a.IsActive);
            if (activeArea != null)
            {
                txtXCoord.Text = activeArea.X.ToString("0.0");
                txtYCoord.Text = activeArea.Y.ToString("0.0");
                txtRadius.Text = activeArea.Radius.ToString();
                txtRegion.Text = activeArea.Region.ToString();
            }
            else
            {
                // No area configured for this character yet: never show a previous
                // character's coordinates (Apply would save them into this profile).
                ClearTrainingAreaFields();
            }
        }
        else
        {
            var area = Kernel.Bot?.Botbase?.Area;
            if (area != null)
            {
                //Training Area
                txtXCoord.Text = area.Value.Position.X.ToString("0.0");
                txtYCoord.Text = area.Value.Position.Y.ToString("0.0");
                txtRadius.Text = area.Value.Radius.ToString();
                txtRegion.Text = area.Value.Position.Region.Id.ToString();
            }
        }

        //Walkback
        txtWalkscript.Text = PlayerConfig.Profile.Training.WalkbackFile;
        btnRemove.Visible = !string.IsNullOrEmpty(txtWalkscript.Text);
    }

    /// <summary>
    ///     Clears the training area coordinate fields so a character without a configured
    ///     area never displays (or saves through Apply) another character's coordinates.
    /// </summary>
    private void ClearTrainingAreaFields()
    {
        txtXCoord.Text = string.Empty;
        txtYCoord.Text = string.Empty;
        txtRadius.Text = string.Empty;
        txtRegion.Text = string.Empty;
    }

    /// <summary>
    ///     Re-reads the training configuration into this view (Configure Character dialog).
    /// </summary>
    public void ReloadFromConfiguration()
    {
        if (IsDisposed || Disposing)
            return;

        _settingsLoaded = false;
        LoadSettings();
        _settingsLoaded = true;
        LayoutTrainingPanels();
        LoadAvoidance();
        OnLoadCharacter();

        // "Get current position" needs a real position: the configured character's live
        // session while scoped, otherwise the locally logged-in character.
        btnGetCurrent.Enabled = PlayerConfig.IsScopeActive
            ? LiveDataHub.Current is { HasLiveSession: true }
            : Game.Player != null;
    }

    private void buttonSelectTrainingArea_Click(object sender, EventArgs e)
    {
        var trainingArea = new TrainingAreasDialog();
        if (trainingArea.ShowDialog(this) == DialogResult.OK)
            EventManager.FireEvent("OnSetTrainingArea");
    }

    private void linkAttackWeakerMobsHelp_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        MessageBox.Show(
            "If the player is under attack by a monster that is set to be avoided the bot will counter attack weaker mobs that are currently attacking the player first before targeting the avoided monster again. The bot will only kill weaker monsters that are attacking the player and won't start to pull new mobs to the battle.",
            "Attack weaker mobs first",
            MessageBoxButtons.OK,
            MessageBoxIcon.Question
        );
    }

    private void linkRecord_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        EventManager.FireEvent("OnShowScriptRecorder", ScriptRecorderOwnerId, true);
    }

    private void Main_Load(object sender, EventArgs e)
    {
        _settingsLoaded = false;
        LoadSettings();
        _settingsLoaded = true;
        LayoutTrainingPanels();
    }

    private void btnRemove_Click(object sender, EventArgs e)
    {
        txtWalkscript.Text = string.Empty;
        PlayerConfig.Profile.Training.WalkbackFile = txtWalkscript.Text;
        PlayerConfig.Save();
        btnRemove.Visible = false;
    }

    /// <summary>
    ///    Initializes custom components that are not handled by the designer.
    /// </summary>
    private void InitializeCustomComponents()
    {
        AutoScroll = true;
        AutoScrollMargin = new System.Drawing.Size(this.ScaleLogical(8), this.ScaleLogical(12));

        _btnRefetchNavLink = new SDUI.Controls.Button
        {
            Text = "Update NavLink",
            Size = new System.Drawing.Size(this.ScaleLogical(110), this.ScaleLogical(23)),
            Location = new System.Drawing.Point(this.ScaleLogical(180), this.ScaleLogical(24)),
            Color = System.Drawing.Color.Transparent,
            Radius = 6,
            ShadowDepth = 4F,
        };

        _btnRefetchNavLink.Click += async (s, e) =>
        {
            _btnRefetchNavLink.Enabled = false;
            _btnRefetchNavLink.Text = "Updating...";

            await Bot.NavigationManager.FetchRemoteLinkageData();

            _btnRefetchNavLink.Text = "Update NavLink";
            _btnRefetchNavLink.Enabled = true;
        };

        groupBoxWalkback.Controls.Add(_btnRefetchNavLink);
        InitializeAssistantGroup();
        LayoutTrainingPanels();

        Resize += (_, _) => LayoutTrainingPanels();
        DpiChangedAfterParent += (_, _) => LayoutTrainingPanels();
    }

    private void InitializeAssistantGroup()
    {
        _groupBoxAssistant = new SDUI.Controls.GroupBox
        {
            Text = "Assistant Mode (Party Follow & Combat)",
            Location = new System.Drawing.Point(groupBoxAdvanced.Left, groupBoxAdvanced.Bottom + this.ScaleLogical(8)),
            Size = new System.Drawing.Size(groupBoxAdvanced.Width, this.ScaleLogical(96)),
            Name = "groupBoxAssistant",
        };

        _chkAssistantMode = new CheckBox
        {
            Text = "Assistant Mode",
            AutoSize = false,
            Name = "chkAssistantMode",
        };
        _chkAssistantMode.CheckedChanged += settings_CheckedChanged;

        _chkAssistantCombat = new CheckBox
        {
            Text = "Enable combat",
            AutoSize = false,
            Name = "chkAssistantCombat",
        };
        _chkAssistantCombat.CheckedChanged += settings_CheckedChanged;

        _lblFollow = new System.Windows.Forms.Label
        {
            Text = "Follow:",
            AutoSize = true,
            BackColor = System.Drawing.Color.Transparent,
        };

        var initialNumSize = new System.Drawing.Size(this.ScaleLogical(80), this.ScaleLogical(25));
        _numFollowDistance = new NumUpDown
        {
            BackColor = System.Drawing.Color.Transparent,
            Font = numBerzerkMonsterAmount.Font,
            Minimum = 1,
            Maximum = 30,
            MinimumSize = initialNumSize,
            Size = initialNumSize,
            Value = 7,
            Name = "numFollowDistance",
        };
        _numFollowDistance.ValueChanged += numSettings_ValueChanged;

        _lblCombat = new System.Windows.Forms.Label
        {
            Text = "Combat:",
            AutoSize = true,
            BackColor = System.Drawing.Color.Transparent,
        };

        _numCombatRadius = new NumUpDown
        {
            BackColor = System.Drawing.Color.Transparent,
            Font = numBerzerkMonsterAmount.Font,
            Minimum = 1,
            Maximum = 50,
            MinimumSize = initialNumSize,
            Size = initialNumSize,
            Value = 15,
            Name = "numCombatRadius",
        };
        _numCombatRadius.ValueChanged += numSettings_ValueChanged;

        _lblMaster = new System.Windows.Forms.Label
        {
            Text = "Master:",
            AutoSize = true,
            BackColor = System.Drawing.Color.Transparent,
        };

        _comboMasterName = new SDUI.Controls.ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Name = "comboAssistantMaster",
        };
        _comboMasterName.DropDown += (_, _) => RefreshMasterMembers();
        _comboMasterName.SelectedIndexChanged += (_, _) =>
        {
            if (!_updatingMasterDropdown && _settingsLoaded)
                ApplySettings();
        };

        _lblAssistantState = new System.Windows.Forms.Label
        {
            Text = "State: Following",
            AutoSize = false,
            AutoEllipsis = true,
            BackColor = System.Drawing.Color.Transparent,
            TextAlign = System.Drawing.ContentAlignment.MiddleRight,
        };

        _groupBoxAssistant.Controls.AddRange(
            new Control[]
            {
                _chkAssistantMode,
                _chkAssistantCombat,
                _lblFollow,
                _numFollowDistance,
                _lblCombat,
                _numCombatRadius,
                _lblMaster,
                _comboMasterName,
                _lblAssistantState,
            }
        );

        Controls.Add(_groupBoxAssistant);
        UiThemeManager.ApplyToControlTree(_groupBoxAssistant);
        UiThemeManager.ThemeChanged += OnAssistantThemeChanged;

        if (Training.Container.Bot?.Assistant != null)
            Training.Container.Bot.Assistant.StateChanged += OnAssistantStateChanged;

        Disposed += (_, _) =>
        {
            UiThemeManager.ThemeChanged -= OnAssistantThemeChanged;
            EventManager.UnsubscribeEvent("OnPartyData", OnPartyChanged);
            EventManager.UnsubscribeEvent("OnPartyDismiss", OnPartyChanged);
            EventManager.UnsubscribeEvent("OnPartyLeaderChange", OnPartyChanged);
            if (_onPartyMemberChanged != null)
            {
                EventManager.UnsubscribeEvent("OnPartyMemberJoin", _onPartyMemberChanged);
                EventManager.UnsubscribeEvent("OnPartyMemberLeave", _onPartyMemberChanged);
                EventManager.UnsubscribeEvent("OnPartyMemberBanned", _onPartyMemberChanged);
            }

            EventManager.UnsubscribeEvent("OnAgentServerDisconnected", OnPartyChanged);
            if (Training.Container.Bot?.Assistant != null)
                Training.Container.Bot.Assistant.StateChanged -= OnAssistantStateChanged;
        };

        RefreshMasterMembers();
    }

    private void LayoutTrainingPanels()
    {
        if (IsDisposed || groupBoxAdvanced == null || _groupBoxAssistant == null)
            return;

        // Place Update NavLink neatly between Walkscript label and [Record], above txtWalkscript.
        if (_btnRefetchNavLink != null && !_btnRefetchNavLink.IsDisposed)
        {
            var navW = this.ScaleLogical(108);
            var navH = this.ScaleLogical(22);
            var rightLimit = linkRecord.Left - this.ScaleLogical(8);
            var navX = Math.Max(label4.Right + this.ScaleLogical(8), rightLimit - navW);
            var navY = Math.Max(this.ScaleLogical(18), txtWalkscript.Top - navH - this.ScaleLogical(4));
            _btnRefetchNavLink.Bounds = new System.Drawing.Rectangle(navX, navY, navW, navH);
        }

        // Keep Advanced checkboxes single-line with generous vertical spacing so text never overlaps.
        var advPadX = this.ScaleLogical(14);
        var advPadTop = this.ScaleLogical(24);
        var advRowH = this.ScaleLogical(24);
        var advGapY = this.ScaleLogical(2);
        var helpW = this.ScaleLogical(22);
        var advInnerW = Math.Max(this.ScaleLogical(220), groupBoxAdvanced.ClientSize.Width - advPadX * 2);
        var cbW = Math.Max(this.ScaleLogical(180), advInnerW - helpW - this.ScaleLogical(4));

        checkBoxDimensionPillar.AutoSize = false;
        checkBoxDimensionPillar.Bounds = new System.Drawing.Rectangle(advPadX, advPadTop, advInnerW, advRowH);

        var row2Y = advPadTop + advRowH + advGapY;
        checkAttackWeakerFirst.AutoSize = false;
        checkAttackWeakerFirst.Bounds = new System.Drawing.Rectangle(advPadX, row2Y, cbW, advRowH);
        linkAttackWeakerMobsHelp.Bounds = new System.Drawing.Rectangle(
            advPadX + cbW + this.ScaleLogical(4),
            row2Y + this.ScaleLogical(4),
            helpW,
            this.ScaleLogical(18)
        );

        var row3Y = row2Y + advRowH + advGapY;
        checkBoxDontFollowMobs.AutoSize = false;
        checkBoxDontFollowMobs.Bounds = new System.Drawing.Rectangle(advPadX, row3Y, advInnerW, advRowH);

        var minAdvH = row3Y + advRowH + this.ScaleLogical(10);
        if (groupBoxAdvanced.Height < minAdvH)
            groupBoxAdvanced.Height = minAdvH;

        // Dock Assistant Mode directly beneath Advanced matching its exact scaled X/Width.
        var assistantTop = groupBoxAdvanced.Bottom + this.ScaleLogical(8);
        var assistantH = this.ScaleLogical(94);
        _groupBoxAssistant.Bounds = new System.Drawing.Rectangle(
            groupBoxAdvanced.Left,
            assistantTop,
            groupBoxAdvanced.Width,
            assistantH
        );

        var pad = this.ScaleLogical(12);
        var innerW = Math.Max(this.ScaleLogical(300), _groupBoxAssistant.ClientSize.Width - pad * 2);
        var y1 = this.ScaleLogical(24);
        var y2 = this.ScaleLogical(57);
        var ctrlH = this.ScaleLogical(25);
        var numW = this.ScaleLogical(80);
        var numH = this.ScaleLogical(25);
        var numSize = new System.Drawing.Size(numW, numH);

        // Row 1: Assistant Mode | Enable combat | Master [dropdown]
        var chkW = this.ScaleLogical(116);
        var combatChkW = this.ScaleLogical(110);
        _chkAssistantMode.Bounds = new System.Drawing.Rectangle(pad, y1, chkW, ctrlH);
        var x = pad + chkW + this.ScaleLogical(6);

        _chkAssistantCombat.Bounds = new System.Drawing.Rectangle(x, y1, combatChkW, ctrlH);
        x += combatChkW + this.ScaleLogical(10);

        _lblMaster.Location = new System.Drawing.Point(x, y1 + this.ScaleLogical(4));
        x += _lblMaster.PreferredWidth + this.ScaleLogical(6);
        var masterW = Math.Max(this.ScaleLogical(90), pad + innerW - x);
        _comboMasterName.Bounds = new System.Drawing.Rectangle(x, y1 + this.ScaleLogical(1), masterW, ctrlH);

        // Row 2: Follow [n] | Combat [n] | State: Following
        x = pad;
        _lblFollow.Location = new System.Drawing.Point(x, y2 + this.ScaleLogical(4));
        x += _lblFollow.PreferredWidth + this.ScaleLogical(6);
        _numFollowDistance.MinimumSize = numSize;
        _numFollowDistance.Bounds = new System.Drawing.Rectangle(x, y2, numW, numH);
        x += numW + this.ScaleLogical(12);

        _lblCombat.Location = new System.Drawing.Point(x, y2 + this.ScaleLogical(4));
        x += _lblCombat.PreferredWidth + this.ScaleLogical(6);
        _numCombatRadius.MinimumSize = numSize;
        _numCombatRadius.Bounds = new System.Drawing.Rectangle(x, y2, numW, numH);
        x += numW + this.ScaleLogical(10);

        var stateW = Math.Max(this.ScaleLogical(90), pad + innerW - x);
        _lblAssistantState.Bounds = new System.Drawing.Rectangle(x, y2 + this.ScaleLogical(1), stateW, ctrlH);
    }

    private void OnAssistantThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() =>
        {
            if (_groupBoxAssistant != null && !_groupBoxAssistant.IsDisposed)
                UiThemeManager.ApplyToControlTree(_groupBoxAssistant, palette);
        });
    }

    private void OnAssistantStateChanged(AssistantState state)
    {
        this.SafeUi(() => UpdateAssistantStateLabel(state));
    }

    private void UpdateAssistantStateLabel(AssistantState state)
    {
        if (_lblAssistantState != null && !_lblAssistantState.IsDisposed)
            _lblAssistantState.Text = $"State: {state}";
    }

    private void OnPartyChanged()
    {
        this.SafeUi(() => RefreshMasterMembers());
    }

    private void RefreshMasterMembers(string preferredName = null)
    {
        if (_comboMasterName == null || _comboMasterName.IsDisposed)
            return;

        var selectedName = preferredName;
        if (selectedName == null)
        {
            selectedName =
                _settingsLoaded && _comboMasterName.SelectedItem is MasterPartyOption current
                    ? current.Name
                    : PlayerConfig.Profile?.Party?.MasterCharacterName ?? string.Empty;
        }

        selectedName = selectedName.Trim();

        var options = new List<MasterPartyOption> { new(string.Empty, "(Party Leader)") };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var selfName = Game.Player?.Name;
        var party = Game.Party;
        var leaderName = party?.Leader?.Name;
        var members = party?.Members;

        if (members != null)
        {
            var orderedMembers = members
                .Where(m =>
                    m != null
                    && !string.IsNullOrWhiteSpace(m.Name)
                    && !string.Equals(m.Name, selfName, StringComparison.Ordinal)
                )
                .OrderByDescending(m => string.Equals(m.Name, leaderName, StringComparison.Ordinal))
                .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase);

            foreach (var member in orderedMembers)
            {
                if (!seen.Add(member.Name))
                    continue;

                var label = string.Equals(member.Name, leaderName, StringComparison.Ordinal)
                    ? $"{member.Name} (Leader)"
                    : member.Name;
                options.Add(new MasterPartyOption(member.Name, label));
            }
        }

        if (!string.IsNullOrEmpty(selectedName) && seen.Add(selectedName))
            options.Add(new MasterPartyOption(selectedName, $"{selectedName} (not in party)"));

        var selectedIndex = options.FindIndex(o => string.Equals(o.Name, selectedName, StringComparison.Ordinal));
        if (selectedIndex < 0)
            selectedIndex = 0;

        _updatingMasterDropdown = true;
        try
        {
            _comboMasterName.BeginUpdate();
            _comboMasterName.Items.Clear();
            foreach (var option in options)
                _comboMasterName.Items.Add(option);

            _comboMasterName.SelectedIndex = selectedIndex;
        }
        finally
        {
            _comboMasterName.EndUpdate();
            _updatingMasterDropdown = false;
        }
    }

    private sealed class MasterPartyOption
    {
        public MasterPartyOption(string name, string displayText)
        {
            Name = name;
            DisplayText = displayText;
        }

        public string Name { get; }
        public string DisplayText { get; }

        public override string ToString() => DisplayText;
    }
}

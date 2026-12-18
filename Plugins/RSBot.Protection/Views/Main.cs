using System;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.Objects.Skill;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using RSBot.Protection.Components.Player;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;

namespace RSBot.Protection.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, ICharacterConfigurationLiveDataConsumer
{
    private readonly CharacterConfigurationContext _configurationContext;

    private ProtectionConfig Configuration =>
        _configurationContext?.Profile.Protection ?? PlayerConfig.Profile.Protection;

    public Main()
        : this(null) { }

    public Main(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        InitializeComponent();
        InitializeRepairHammerGroup();
        if (_configurationContext == null)
            SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);

        EventManager.SubscribeEvent("OnSkillLearned", new Action<SkillInfo>(OnSkillLearned));
        EventManager.SubscribeEvent("OnSkillUpgraded", new Action<SkillInfo, SkillInfo>(OnSkillUpgraded));

        EventManager.SubscribeEvent("OnIncreaseStrength", OnIncreaseStat);
        EventManager.SubscribeEvent("OnIncreaseIntelligence", OnIncreaseStat);
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        var config = Configuration;

        // groupHPMP
        checkUseHPPotionsPlayer.Checked = config.UseHpPotions;
        numPlayerHPPotionMin.Value = config.MinHpPotionPercent;

        checkUseMPPotionsPlayer.Checked = config.UseMpPotions;
        numPlayerMPPotionMin.Value = config.MinMpPotionPercent;

        checkUseVigorHP.Checked = config.UseVigorHp;
        numPlayerHPVigorPotionMin.Value = config.MinPlayerHpVigorPercent;

        checkUseVigorMP.Checked = config.UseVigorMp;
        numPlayerMPVigorPotionMin.Value = config.MinPlayerMpVigorPercent;

        checkUseSkillHP.Checked = config.UseSkillHp;
        numPlayerSkillHPMin.Value = config.MinSkillHpPercent;

        checkUseSkillMP.Checked = config.UseSkillMp;
        numPlayerSkillMPMin.Value = config.MinSkillMpPercent;

        // groupBadStatus
        checkUseUniversalPills.Checked = config.UseUniversalPills;
        checkUseBadStatusSkill.Checked = config.UseBadStatusSkill;

        // groupPet
        checkUsePetHP.Checked = config.UsePetHp;
        numPetMinHP.Value = config.MinPetHpPercent;

        checkUseHGP.Checked = config.UsePetHgp;
        numPetMinHGP.Value = config.MinPetHgpPercent;

        checkAutoSummonAttackPet.Checked = config.AutoSummonAttackPet;
        checkReviveAttackPet.Checked = config.AutoReviveAttackPet;
        checkUseAbnormalStatePotion.Checked = config.UseAbnormalStatePotion;

        // groupBackTown
        checkDead.Checked = config.CheckDead;
        numDeadTimeout.Value = config.DeadTimeoutSeconds;

        checkDurability.Checked = config.CheckDurability;
        if (_checkAutoRepairWeapon != null)
            _checkAutoRepairWeapon.Checked = config.AutoRepairWeaponWithHammer;

        checkInventory.Checked = config.CheckInventoryFull;
        checkNoArrows.Checked = config.CheckNoArrows;

        checkNoHPPotions.Checked = config.CheckNoHpPotions;
        numHPPotionsLeft.Value = config.MinHpPotionsLeft;

        checkNoMPPotions.Checked = config.CheckNoMpPotions;
        numMPPotionsLeft.Value = config.MinMpPotionsLeft;

        checkLevelUp.Checked = config.CheckLevelUp;
        checkFullPetInventory.Checked = config.ReturnOnFullPetInventory;
        checkStopBotOnReturnToTown.Checked = config.StopBotOnReturnToTown;

        checkShardFatigue.Checked = config.CheckShardFatigue;
        numShardFatigueMinToDC.Value = config.ShardFatigueMinToDc;

        // groupStatPoints
        checkIncBotStopped.Checked = config.IncreaseWhenBotStopped;
        checkIncStr.Checked = config.AutoIncreaseStr;
        checkIncInt.Checked = config.AutoIncreaseInt;

        numIncStr.Maximum = 3;
        numIncInt.Maximum = 3;
        numIncInt.Value = Math.Clamp(config.PointsToInt, (int)numIncInt.Minimum, 3);
        numIncStr.Value = Math.Clamp(config.PointsToStr, (int)numIncStr.Minimum, 3 - (int)numIncInt.Value);
        numIncStr.Maximum = 3 - numIncInt.Value;
        numIncInt.Maximum = 3 - numIncStr.Value;
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void ApplySettings()
    {
        var config = Configuration;

        // groupHPMP
        config.UseHpPotions = checkUseHPPotionsPlayer.Checked;
        config.MinHpPotionPercent = (int)numPlayerHPPotionMin.Value;

        config.UseMpPotions = checkUseMPPotionsPlayer.Checked;
        config.MinMpPotionPercent = (int)numPlayerMPPotionMin.Value;

        config.UseVigorHp = checkUseVigorHP.Checked;
        config.MinPlayerHpVigorPercent = (int)numPlayerHPVigorPotionMin.Value;

        config.UseVigorMp = checkUseVigorMP.Checked;
        config.MinPlayerMpVigorPercent = (int)numPlayerMPVigorPotionMin.Value;

        config.UseSkillHp = checkUseSkillHP.Checked;
        config.MinSkillHpPercent = (int)numPlayerSkillHPMin.Value;

        config.UseSkillMp = checkUseSkillMP.Checked;
        config.MinSkillMpPercent = (int)numPlayerSkillMPMin.Value;

        // groupBadStatus
        config.UseUniversalPills = checkUseUniversalPills.Checked;
        config.UseBadStatusSkill = checkUseBadStatusSkill.Checked;

        // groupPet
        config.UsePetHp = checkUsePetHP.Checked;
        config.MinPetHpPercent = (int)numPetMinHP.Value;

        config.UsePetHgp = checkUseHGP.Checked;
        config.MinPetHgpPercent = (int)numPetMinHGP.Value;

        config.AutoSummonAttackPet = checkAutoSummonAttackPet.Checked;
        config.AutoReviveAttackPet = checkReviveAttackPet.Checked;
        config.UseAbnormalStatePotion = checkUseAbnormalStatePotion.Checked;

        // groupBackTown
        config.CheckDead = checkDead.Checked;
        config.DeadTimeoutSeconds = (int)numDeadTimeout.Value;

        config.CheckDurability = checkDurability.Checked;
        if (_checkAutoRepairWeapon != null)
            config.AutoRepairWeaponWithHammer = _checkAutoRepairWeapon.Checked;

        config.CheckInventoryFull = checkInventory.Checked;
        config.CheckNoArrows = checkNoArrows.Checked;

        config.CheckNoHpPotions = checkNoHPPotions.Checked;
        config.MinHpPotionsLeft = (int)numHPPotionsLeft.Value;

        config.CheckNoMpPotions = checkNoMPPotions.Checked;
        config.MinMpPotionsLeft = (int)numMPPotionsLeft.Value;

        config.CheckLevelUp = checkLevelUp.Checked;
        config.ReturnOnFullPetInventory = checkFullPetInventory.Checked;
        config.StopBotOnReturnToTown = checkStopBotOnReturnToTown.Checked;

        config.CheckShardFatigue = checkShardFatigue.Checked;
        config.ShardFatigueMinToDc = (int)numShardFatigueMinToDC.Value;

        // groupStatPoints
        config.IncreaseWhenBotStopped = checkIncBotStopped.Checked;
        config.AutoIncreaseStr = checkIncStr.Checked;
        config.PointsToStr = (int)numIncStr.Value;
        config.AutoIncreaseInt = checkIncInt.Checked;
        config.PointsToInt = (int)numIncInt.Value;

        if (_skillSettingsLoaded)
        {
            config.HpSkillId = (comboSkillPlayerHP.SelectedItem as SkillInfo)?.Id ?? 0;
            config.MpSkillId = (comboSkillPlayerMP.SelectedItem as SkillInfo)?.Id ?? 0;
            config.BadStatusSkillId = (comboSkillBadStatus.SelectedItem as SkillInfo)?.Id ?? 0;
        }

        if (_configurationContext == null)
            PlayerConfig.Save();
    }

    private void InitializeRepairHammerGroup()
    {
        AutoScroll = true;
        AutoScrollMargin = new System.Drawing.Size(this.ScaleLogical(8), this.ScaleLogical(12));

        _groupRepairHammer = new SDUI.Controls.GroupBox
        {
            Name = "groupRepairHammer",
            Text = "Weapon Repair Hammer",
            Location = new System.Drawing.Point(groupHPMP.Left, groupPet.Bottom + this.ScaleLogical(12)),
            Size = new System.Drawing.Size(
                Math.Max(this.ScaleLogical(560), groupBackTown.Right - groupHPMP.Left),
                this.ScaleLogical(88)
            ),
        };

        _checkAutoRepairWeapon = new CheckBox
        {
            Name = "checkAutoRepairWeapon",
            Text = "Automatically use Repair Hammer when weapon durability is below 10%",
            AutoSize = false,
            BackColor = System.Drawing.Color.Transparent,
            Location = new System.Drawing.Point(this.ScaleLogical(14), this.ScaleLogical(24)),
            Ripple = true,
            UseVisualStyleBackColor = false,
        };
        _checkAutoRepairWeapon.CheckedChanged += checkAutoRepairWeapon_CheckedChanged;
        _checkAutoRepairWeapon.Enabled = _configurationContext == null;

        _lblWeaponDurability = new System.Windows.Forms.Label
        {
            Name = "lblWeaponDurability",
            Text = "Weapon Durability: N/A",
            AutoSize = false,
            AutoEllipsis = true,
            BackColor = System.Drawing.Color.Transparent,
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
        };

        _lblRepairHammerAvailability = new System.Windows.Forms.Label
        {
            Name = "lblRepairHammerAvailability",
            Text = "Repair Hammers: Unavailable",
            AutoSize = false,
            AutoEllipsis = true,
            BackColor = System.Drawing.Color.Transparent,
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
        };

        _lblRepairHammerStatus = new System.Windows.Forms.Label
        {
            Name = "lblRepairHammerStatus",
            Text = "Status: Disabled",
            AutoSize = false,
            AutoEllipsis = true,
            BackColor = System.Drawing.Color.Transparent,
            TextAlign = System.Drawing.ContentAlignment.MiddleLeft,
            Tag = "private",
        };

        _groupRepairHammer.Controls.Add(_checkAutoRepairWeapon);
        _groupRepairHammer.Controls.Add(_lblWeaponDurability);
        _groupRepairHammer.Controls.Add(_lblRepairHammerAvailability);
        _groupRepairHammer.Controls.Add(_lblRepairHammerStatus);
        Controls.Add(_groupRepairHammer);

        if (_configurationContext == null)
        {
            LayoutProtectionPanels();
            ApplyRepairHammerTheme(UiThemeManager.Current);
            RefreshRepairHammerLocalization();

            Load += (_, _) => LayoutProtectionPanels();
            Resize += (_, _) => LayoutProtectionPanels();
            DpiChangedAfterParent += (_, _) => LayoutProtectionPanels();

            UiThemeManager.ThemeChanged += OnRepairHammerThemeChanged;
            RepairHammerHandler.SnapshotChanged += OnRepairHammerSnapshotChanged;

            Disposed += (_, _) =>
            {
                UiThemeManager.ThemeChanged -= OnRepairHammerThemeChanged;
                RepairHammerHandler.SnapshotChanged -= OnRepairHammerSnapshotChanged;
            };
        }
        else
        {
            _groupRepairHammer.Visible = false;
            buttonRun.Enabled = false;
        }
    }

    private void LayoutProtectionPanels()
    {
        if (IsDisposed || _groupRepairHammer == null || _groupRepairHammer.IsDisposed)
            return;

        // Anchor both right-column groups Top|Left and place them strictly to the right of the left column
        // so AutoScroll scrollbars or narrow windows never shift them left over HP/MP, Bad status, or Pet.
        var colGap = this.ScaleLogical(6);
        var rightColX = Math.Max(groupHPMP.Right, Math.Max(groupBadStatus.Right, groupPet.Right)) + colGap;

        groupBackTown.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left;
        groupBackTown.Location = new System.Drawing.Point(rightColX, groupHPMP.Top);

        // Stack Stat points directly beneath Back to town (replaces Designer Bottom|Right anchor).
        groupStatPoints.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left;
        groupStatPoints.Location = new System.Drawing.Point(rightColX, groupBackTown.Bottom + this.ScaleLogical(12));

        // Prevent SDUI AutoSize clipping and two-line wrapping on recovery/status/pet checkboxes.
        var cbH = this.ScaleLogical(24);
        var hpMpRight = label1.Left - this.ScaleLogical(6);
        var hpMpChecks = new[]
        {
            checkUseHPPotionsPlayer,
            checkUseMPPotionsPlayer,
            checkUseVigorHP,
            checkUseVigorMP,
            checkUseSkillHP,
            checkUseSkillMP,
        };
        foreach (var cb in hpMpChecks)
        {
            cb.AutoSize = false;
            cb.Size = new System.Drawing.Size(Math.Max(this.ScaleLogical(160), hpMpRight - cb.Left), cbH);
        }

        var badStatusRight = comboSkillBadStatus.Left - this.ScaleLogical(8);
        checkUseUniversalPills.AutoSize = false;
        checkUseUniversalPills.Size = new System.Drawing.Size(
            Math.Max(this.ScaleLogical(160), badStatusRight - checkUseUniversalPills.Left),
            cbH
        );
        checkUseBadStatusSkill.AutoSize = false;
        checkUseBadStatusSkill.Size = new System.Drawing.Size(
            Math.Max(this.ScaleLogical(120), badStatusRight - checkUseBadStatusSkill.Left),
            cbH
        );

        var petValueRight = label16.Left - this.ScaleLogical(6);
        checkUsePetHP.AutoSize = false;
        checkUsePetHP.Size = new System.Drawing.Size(
            Math.Max(this.ScaleLogical(180), petValueRight - checkUsePetHP.Left),
            cbH
        );
        checkUseHGP.AutoSize = false;
        checkUseHGP.Size = new System.Drawing.Size(
            Math.Max(this.ScaleLogical(180), petValueRight - checkUseHGP.Left),
            cbH
        );

        var petFullRight = groupPet.ClientSize.Width - this.ScaleLogical(14);
        foreach (var cb in new[] { checkUseAbnormalStatePotion, checkReviveAttackPet, checkAutoSummonAttackPet })
        {
            cb.AutoSize = false;
            cb.Size = new System.Drawing.Size(Math.Max(this.ScaleLogical(220), petFullRight - cb.Left), cbH);
        }

        var statRight = numIncInt.Left - this.ScaleLogical(6);
        checkIncInt.AutoSize = false;
        checkIncInt.Size = new System.Drawing.Size(Math.Max(this.ScaleLogical(100), statRight - checkIncInt.Left), cbH);
        checkIncStr.AutoSize = false;
        checkIncStr.Size = new System.Drawing.Size(Math.Max(this.ScaleLogical(100), statRight - checkIncStr.Left), cbH);

        // Place footnote cleanly below Recovery - Pet instead of overlapping its bottom border.
        label22.AutoSize = false;
        label22.Bounds = new System.Drawing.Rectangle(
            groupHPMP.Left,
            groupPet.Bottom + this.ScaleLogical(4),
            groupPet.Width,
            this.ScaleLogical(20)
        );

        // Anchor Repair Hammer directly beneath the scaled groups with zero blank gap.
        var left = groupHPMP.Left;
        var right = Math.Max(groupBackTown.Right, groupStatPoints.Right);
        var top = Math.Max(label22.Bottom, groupStatPoints.Bottom) + this.ScaleLogical(8);
        var groupW = Math.Max(this.ScaleLogical(560), right - left);
        var groupH = this.ScaleLogical(86);
        _groupRepairHammer.Bounds = new System.Drawing.Rectangle(left, top, groupW, groupH);

        LayoutRepairHammerContents();
    }

    private void LayoutRepairHammerContents()
    {
        if (_groupRepairHammer == null || _groupRepairHammer.IsDisposed)
            return;

        var isRtl =
            RightToLeft == System.Windows.Forms.RightToLeft.Yes
            || string.Equals(Kernel.Language, "ar_AR", StringComparison.OrdinalIgnoreCase);

        var pad = this.ScaleLogical(14);
        var innerW = Math.Max(this.ScaleLogical(300), _groupRepairHammer.ClientSize.Width - pad * 2);
        var gap = this.ScaleLogical(10);
        var row1Y = this.ScaleLogical(24);
        var row2Y = this.ScaleLogical(54);
        var rowH = this.ScaleLogical(22);

        _checkAutoRepairWeapon.Bounds = new System.Drawing.Rectangle(pad, row1Y, innerW, this.ScaleLogical(24));

        var col1W = (int)Math.Floor((innerW - gap * 2) * 0.37);
        var col2W = (int)Math.Floor((innerW - gap * 2) * 0.29);
        var col3W = Math.Max(this.ScaleLogical(80), innerW - gap * 2 - col1W - col2W);

        if (isRtl)
        {
            _lblRepairHammerStatus.Bounds = new System.Drawing.Rectangle(pad, row2Y, col3W, rowH);
            _lblRepairHammerAvailability.Bounds = new System.Drawing.Rectangle(pad + col3W + gap, row2Y, col2W, rowH);
            _lblWeaponDurability.Bounds = new System.Drawing.Rectangle(
                pad + col3W + gap + col2W + gap,
                row2Y,
                col1W,
                rowH
            );
        }
        else
        {
            _lblWeaponDurability.Bounds = new System.Drawing.Rectangle(pad, row2Y, col1W, rowH);
            _lblRepairHammerAvailability.Bounds = new System.Drawing.Rectangle(pad + col1W + gap, row2Y, col2W, rowH);
            _lblRepairHammerStatus.Bounds = new System.Drawing.Rectangle(
                pad + col1W + gap + col2W + gap,
                row2Y,
                col3W,
                rowH
            );
        }
    }

    private void checkAutoRepairWeapon_CheckedChanged(object sender, EventArgs e)
    {
        if (!_settingsLoaded)
            return;

        ApplySettings();
        if (_configurationContext == null)
            RepairHammerHandler.OnSettingChanged();
    }

    internal void RefreshRepairHammerLocalization()
    {
        this.SafeUi(() =>
        {
            if (_groupRepairHammer == null || _groupRepairHammer.IsDisposed)
                return;

            var isRtl =
                RightToLeft == System.Windows.Forms.RightToLeft.Yes
                || string.Equals(Kernel.Language, "ar_AR", StringComparison.OrdinalIgnoreCase);

            _groupRepairHammer.RightToLeft = isRtl
                ? System.Windows.Forms.RightToLeft.Yes
                : System.Windows.Forms.RightToLeft.No;

            _groupRepairHammer.Text = RepairHammerHandler.Localize(
                "RSBot.Protection.Main.groupRepairHammer",
                "Weapon Repair Hammer"
            );
            _checkAutoRepairWeapon.Text = RepairHammerHandler.Localize(
                "RSBot.Protection.Main.GroupBox.checkAutoRepairWeapon",
                "Automatically use Repair Hammer when weapon durability is below 10%"
            );

            var tooltipText = RepairHammerHandler.Localize(
                "RepairHammerTooltip",
                "Uses one Repair Hammer from inventory when equipped weapon durability drops strictly below 10%."
            );
            toolTip1.SetToolTip(_checkAutoRepairWeapon, tooltipText);

            LayoutRepairHammerContents();

            ApplyRepairHammerSnapshot(RepairHammerHandler.CurrentSnapshot);
        });
    }

    private void OnRepairHammerThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => ApplyRepairHammerTheme(palette));
    }

    private void ApplyRepairHammerTheme(UiPalette palette)
    {
        if (_groupRepairHammer == null || _groupRepairHammer.IsDisposed || palette == null)
            return;

        UiThemeManager.ApplyToControlTree(_groupRepairHammer, palette);
        ApplyRepairHammerStatusColor(RepairHammerHandler.CurrentSnapshot.Status, palette);
    }

    private void OnRepairHammerSnapshotChanged(RepairHammerUiSnapshot snapshot)
    {
        this.SafeUi(() => ApplyRepairHammerSnapshot(snapshot));
    }

    private void ApplyRepairHammerSnapshot(RepairHammerUiSnapshot snapshot)
    {
        if (_groupRepairHammer == null || _groupRepairHammer.IsDisposed)
            return;

        if (snapshot.HasWeapon && snapshot.Durability.IsValid)
        {
            _lblWeaponDurability.Text = RepairHammerHandler.Localize(
                "RepairHammerWeaponDurabilityFormat",
                "Weapon Durability: {0:0.#}% ({1}/{2:0})",
                snapshot.Durability.DisplayPercentage,
                snapshot.Durability.Current,
                snapshot.Durability.Maximum
            );
        }
        else
        {
            _lblWeaponDurability.Text = RepairHammerHandler.Localize(
                "RepairHammerWeaponDurabilityUnavailable",
                "Weapon Durability: N/A"
            );
        }

        if (snapshot.HammerCount > 0)
        {
            _lblRepairHammerAvailability.Text = RepairHammerHandler.Localize(
                "RepairHammerAvailabilityFormat",
                "Repair Hammers: {0} available",
                snapshot.HammerCount
            );
        }
        else
        {
            _lblRepairHammerAvailability.Text = RepairHammerHandler.Localize(
                "RepairHammerAvailabilityNone",
                "Repair Hammers: Unavailable"
            );
        }

        _lblRepairHammerStatus.Text = RepairHammerHandler.Localize(
            "RepairHammerStatusLabelFormat",
            "Status: {0}",
            snapshot.StatusText
        );

        ApplyRepairHammerStatusColor(snapshot.Status, UiThemeManager.Current);
    }

    private void ApplyRepairHammerStatusColor(RepairHammerStatus status, UiPalette palette)
    {
        if (_lblRepairHammerStatus == null || _lblRepairHammerStatus.IsDisposed || palette == null)
            return;

        _lblRepairHammerStatus.ForeColor = status switch
        {
            RepairHammerStatus.Succeeded => palette.Success,
            RepairHammerStatus.BelowThreshold or RepairHammerStatus.HammerUnavailable => palette.Warning,
            RepairHammerStatus.Failed => palette.Danger,
            RepairHammerStatus.InProgress => palette.PrimaryAccent,
            _ => palette.TextPrimary,
        };
    }

    /// <summary>
    ///     Refreshes the skills.
    /// </summary>
    private void RefreshSkills()
    {
        if (InvokeRequired)
        {
            Invoke(RefreshSkills);
            return;
        }

        _skillSettingsLoaded = false;

        comboSkillBadStatus.Items.Clear();
        comboSkillPlayerHP.Items.Clear();
        comboSkillPlayerMP.Items.Clear();

        var config = Configuration;
        if (_configurationContext != null)
        {
            foreach (
                var info in _configurationContext.LiveData?.KnownSkills
                    ?? new System.Collections.Generic.List<IpcSkillInfo>()
            )
            {
                if (info == null || info.IsPassive)
                    continue;

                var skill = new SkillInfo(info.Id, true);
                if (skill.Record == null || (skill.Record.Target_Required && !skill.Record.TargetGroup_Self))
                    continue;

                AddProtectionSkill(comboSkillBadStatus, skill, config.BadStatusSkillId);
                AddProtectionSkill(comboSkillPlayerHP, skill, config.HpSkillId);
                AddProtectionSkill(comboSkillPlayerMP, skill, config.MpSkillId);
            }

            _skillSettingsLoaded = true;
            return;
        }

        if (Game.Player?.Skills?.KnownSkills == null)
        {
            _skillSettingsLoaded = true;
            return;
        }

        foreach (var skill in Game.Player.Skills.KnownSkills)
        {
            if (!skill.Enabled || skill.IsPassive)
                continue;

            if (skill.Record.Target_Required && !skill.Record.TargetGroup_Self)
                continue;

            var index = comboSkillBadStatus.Items.Add(skill);
            if (config.BadStatusSkillId == skill.Id)
                comboSkillBadStatus.SelectedIndex = index;

            index = comboSkillPlayerHP.Items.Add(skill);
            if (config.HpSkillId == skill.Id)
                comboSkillPlayerHP.SelectedIndex = index;

            index = comboSkillPlayerMP.Items.Add(skill);
            if (config.MpSkillId == skill.Id)
                comboSkillPlayerMP.SelectedIndex = index;
        }

        _skillSettingsLoaded = true;
    }

    private void AddProtectionSkill(ComboBox combo, SkillInfo skill, uint? selectedId)
    {
        var index = combo.Items.Add(skill);
        if (selectedId == skill.Id)
            combo.SelectedIndex = index;
    }

    public void UpdateCharacterConfigurationLiveData(IpcLiveGameDataPayload liveData)
    {
        if (_configurationContext == null)
            return;
        _configurationContext.UpdateLiveData(liveData);
        RefreshSkills();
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
    ///     Handles the SelectedIndexChanged event of the comboSkill control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboSkill_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_skillSettingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Call after skill learned
    /// </summary>
    /// <param name="skill">The learned skill.</param>
    private void OnSkillLearned(SkillInfo skill)
    {
        if (InvokeRequired)
        {
            Invoke(new Action<SkillInfo>(OnSkillLearned), skill);
            return;
        }

        RefreshSkills();
    }

    /// <summary>
    ///     Call after skill upgraded
    /// </summary>
    /// <param name="oldSkill">The old skill.</param>
    /// <param name="newSkill">The new skill.</param>
    private void OnSkillUpgraded(SkillInfo oldSkill, SkillInfo newSkill)
    {
        if (InvokeRequired)
        {
            Invoke(new Action<SkillInfo, SkillInfo>(OnSkillUpgraded), oldSkill, newSkill);
            return;
        }

        if (_configurationContext != null)
            return;

        var config = Configuration;
        var changed = false;

        if (config.HpSkillId == oldSkill.Id)
        {
            config.HpSkillId = newSkill.Id;
            changed = true;
        }

        if (config.MpSkillId == oldSkill.Id)
        {
            config.MpSkillId = newSkill.Id;
            changed = true;
        }

        if (config.BadStatusSkillId == oldSkill.Id)
        {
            config.BadStatusSkillId = newSkill.Id;
            changed = true;
        }

        if (changed)
            PlayerConfig.Save();

        RefreshSkills();
    }

    /// <summary>
    /// </summary>
    private void OnLoadCharacter()
    {
        if (InvokeRequired)
        {
            Invoke(OnLoadCharacter);
            return;
        }

        _settingsLoaded = false;
        LoadSettings();
        _settingsLoaded = true;

        RefreshSkills();
        if (_configurationContext == null)
            RepairHammerHandler.RefreshSnapshot();
    }

    /// <summary>
    ///     Re-calculates the max points of the Str numeric
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void numIncInt_ValueChanged(object sender, EventArgs e)
    {
        numIncStr.Maximum = 3 - numIncInt.Value;

        if (_settingsLoaded)
            ApplySettings();
    }

    /// <summary>
    ///     Re-calculates the max points of the Int numeric
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void numIncStr_ValueChanged(object sender, EventArgs e)
    {
        numIncInt.Maximum = 3 - numIncStr.Value;

        if (_settingsLoaded)
            ApplySettings();
    }

    private void OnIncreaseStat()
    {
        if (_configurationContext != null || Game.Player == null)
            return;

        if (Game.Player.StatPoints < numIncInt.Value + numIncStr.Value)
        {
            buttonRun.Text = "Run";

            _statIncreaseRunning = false;
        }
    }

    private void buttonRun_Click(object sender, EventArgs e)
    {
        if (_configurationContext != null)
            return;
        if (_statIncreaseRunning)
        {
            buttonRun.Text = "Run";

            _statIncreaseRunning = false;

            StatPointsHandler.CancellationRequested = true;

            return;
        }

        StatPointsHandler.CancellationRequested = false;
        var stepSize = numIncInt.Value + numIncStr.Value;

        if (stepSize == 0)
            return;
        //Only run if at least 3 stat points can be increased
        if (Game.Player.StatPoints < stepSize)
            return;

        var availableSteps = Math.Floor(Game.Player.StatPoints / stepSize);

        if (Game.Player.StatPoints == stepSize)
            availableSteps = 1;

        if (availableSteps == 0)
            return;

        Task.Run(() => StatPointsHandler.IncreaseStatPoints((int)availableSteps));

        _statIncreaseRunning = true;

        buttonRun.Text = "Cancel";
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        _settingsLoaded = false;
        LoadSettings();
        _settingsLoaded = true;
    }

    #region Fields

    private bool _settingsLoaded;
    private bool _skillSettingsLoaded;
    private bool _statIncreaseRunning;
    private SDUI.Controls.GroupBox _groupRepairHammer;
    private CheckBox _checkAutoRepairWeapon;
    private System.Windows.Forms.Label _lblWeaponDurability;
    private System.Windows.Forms.Label _lblRepairHammerAvailability;
    private System.Windows.Forms.Label _lblRepairHammerStatus;

    #endregion Fields
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI.Controls;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Button;
using CheckBox = SDUI.Controls.CheckBox;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Skills.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, IConfigurationReloadable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        SubscribeEvents();

        listAttackingSkills.SmallImageList = ListViewExtensions.StaticImageList;
        listBuffs.SmallImageList = ListViewExtensions.StaticImageList;
        listSkills.SmallImageList = ListViewExtensions.StaticImageList;
        listActiveBuffs.SmallImageList = ListViewExtensions.StaticImageList;

        _lock = new object();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);

        EventManager.SubscribeEvent("OnSkillLearned", new Action<SkillInfo>(OnSkillLearned));
        EventManager.SubscribeEvent("OnSkillUpgraded", new Action<SkillInfo, SkillInfo>(OnSkillUpgraded));
        EventManager.SubscribeEvent("OnWithdrawSkill", new Action<SkillInfo, SkillInfo>(OnWithdrawSkill));
        EventManager.SubscribeEvent("OnLearnSkillMastery", new Action<MasteryInfo>(OnLearnSkillMastery));

        EventManager.SubscribeEvent("OnAddBuff", new Action<SkillInfo>(OnAddBuff));
        EventManager.SubscribeEvent("OnRemoveBuff", new Action<SkillInfo>(OnRemoveBuff));
        EventManager.SubscribeEvent("OnAddItemPerk", new Action<uint, uint>(OnAddItemPerk));
        EventManager.SubscribeEvent("OnRemoveItemPerk", new Action<uint, ItemPerk>(OnRemoveItemPerk));
    }

    /// <summary>
    ///     Called when [remove item perk].
    /// </summary>
    /// <param name="targetId">The target identifier.</param>
    /// <param name="removedPerk">The removed perk.</param>
    private void OnRemoveItemPerk(uint targetId, ItemPerk removedPerk)
    {
        this.SafeUi(() =>
        {
            if (targetId != Game.Player?.UniqueId || removedPerk == null)
                return;

            for (var i = 0; i < listActiveBuffs.Items.Count; i++)
            {
                var listItem = listActiveBuffs.Items[i];

                if (listItem?.Tag is not ItemPerk perkInfo || perkInfo.Token != removedPerk.Token)
                    continue;

                listItem.Remove();
                return;
            }
        });
    }

    /// <summary>
    ///     Called when [add item perk].
    /// </summary>
    /// <param name="targetId">The target identifier.</param>
    /// <param name="token">The token.</param>
    private void OnAddItemPerk(uint targetId, uint token)
    {
        this.SafeUi(() =>
        {
            if (targetId != Game.Player?.UniqueId)
                return;

            if (!Game.Player.State.ActiveItemPerks.TryGetValue(token, out var perk))
                return;

            var item = new ListViewItem { Text = perk.Item?.GetRealName(), Tag = perk };
            listActiveBuffs.Items.Add(item);
            item.LoadSkillImage();
        });
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        foreach (var checkbox in panelPlayerSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkHideLowerLevelSkills":
                    checkbox.Checked = PlayerConfig.Profile.Skills.HideLowerLevelSkills;
                    break;
                case "checkShowAttacks":
                    checkbox.Checked = PlayerConfig.Profile.Skills.ShowAttacks;
                    break;
                case "checkShowBuffs":
                    checkbox.Checked = PlayerConfig.Profile.Skills.ShowBuffs;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAttackingSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseSkillsInOrder":
                    checkbox.Checked = PlayerConfig.Profile.Skills.UseSkillsInOrder;
                    break;
                case "checkBoxNoAttack":
                    checkbox.Checked = PlayerConfig.Profile.Skills.DoNotAttack;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAutomatedResurrection.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkAcceptResurrection":
                    checkbox.Checked = PlayerConfig.Profile.Skills.AcceptResurrection;
                    break;
                case "checkResurrectParty":
                    checkbox.Checked = PlayerConfig.Profile.Skills.ResurrectPartyMembers;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAdvancedBuff.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffsBetweenAttacks":
                    checkbox.Checked = PlayerConfig.Profile.Skills.CastBuffsBetweenAttacks;
                    break;
                case "checkCastBuffsDuringWalkBack":
                    checkbox.Checked = PlayerConfig.Profile.Skills.CastBuffsDuringWalkBack;
                    break;
                case "checkCastBuffsInTowns":
                    checkbox.Checked = PlayerConfig.Profile.Skills.CastBuffsInTowns;
                    break;
            }
        }

        foreach (var checkbox in grpMasteryUpdate.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkLearnMastery":
                    checkbox.Checked = PlayerConfig.Profile.Skills.AutoLearnMastery;
                    break;
                case "checkLearnMasteryBotStopped":
                    checkbox.Checked = PlayerConfig.Profile.Skills.LearnMasteryWhenBotStopped;
                    break;
            }
        }

        foreach (var num in grpMasteryUpdate.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numMasteryGap":
                    num.Value = (decimal)PlayerConfig.Profile.Skills.MasteryGap;
                    break;
            }
        }

        foreach (var num in groupBoxAutomatedResurrection.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numResRadius":
                    num.Value = PlayerConfig.Profile.Skills.ResRadius ?? SkillConfig.DefaultResRadius;
                    break;
                case "numResDelay":
                    num.Value = PlayerConfig.Profile.Skills.ResDelaySeconds ?? SkillConfig.DefaultResDelaySeconds;
                    break;
            }
        }

        foreach (var checkbox in groupAdvancedSetup.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseTeleportSkill":
                    checkbox.Checked = PlayerConfig.Profile.Skills.UseTeleportSkill;
                    break;
                case "checkWarlockMode":
                    checkbox.Checked = PlayerConfig.Profile.Skills.WarlockMode;
                    break;
                case "checkUseDefaultAttack":
                    checkbox.Checked = PlayerConfig.Profile.Skills.UseDefaultAttack;
                    break;
            }
        }
    }

    /// <summary>
    ///     Saves the settings.
    /// </summary>
    private void ApplySettings()
    {
        foreach (var checkbox in panelPlayerSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkHideLowerLevelSkills":
                    PlayerConfig.Profile.Skills.HideLowerLevelSkills = checkbox.Checked;
                    break;
                case "checkShowAttacks":
                    PlayerConfig.Profile.Skills.ShowAttacks = checkbox.Checked;
                    break;
                case "checkShowBuffs":
                    PlayerConfig.Profile.Skills.ShowBuffs = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAttackingSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseSkillsInOrder":
                    PlayerConfig.Profile.Skills.UseSkillsInOrder = checkbox.Checked;
                    break;
                case "checkBoxNoAttack":
                    PlayerConfig.Profile.Skills.DoNotAttack = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAutomatedResurrection.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkAcceptResurrection":
                    PlayerConfig.Profile.Skills.AcceptResurrection = checkbox.Checked;
                    break;
                case "checkResurrectParty":
                    PlayerConfig.Profile.Skills.ResurrectPartyMembers = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAdvancedBuff.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffsBetweenAttacks":
                    PlayerConfig.Profile.Skills.CastBuffsBetweenAttacks = checkbox.Checked;
                    break;
                case "checkCastBuffsDuringWalkBack":
                    PlayerConfig.Profile.Skills.CastBuffsDuringWalkBack = checkbox.Checked;
                    break;
                case "checkCastBuffsInTowns":
                    PlayerConfig.Profile.Skills.CastBuffsInTowns = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in grpMasteryUpdate.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkLearnMastery":
                    PlayerConfig.Profile.Skills.AutoLearnMastery = checkbox.Checked;
                    break;
                case "checkLearnMasteryBotStopped":
                    PlayerConfig.Profile.Skills.LearnMasteryWhenBotStopped = checkbox.Checked;
                    break;
            }
        }

        foreach (var num in grpMasteryUpdate.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numMasteryGap":
                    PlayerConfig.Profile.Skills.MasteryGap = (int)num.Value;
                    break;
            }
        }

        foreach (var num in groupBoxAutomatedResurrection.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numResRadius":
                    PlayerConfig.Profile.Skills.ResRadius = (ushort)num.Value;
                    break;
                case "numResDelay":
                    PlayerConfig.Profile.Skills.ResDelaySeconds = (ushort)num.Value;
                    break;
            }
        }

        foreach (var checkbox in groupAdvancedSetup.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseTeleportSkill":
                    PlayerConfig.Profile.Skills.UseTeleportSkill = checkbox.Checked;
                    break;
                case "checkWarlockMode":
                    PlayerConfig.Profile.Skills.WarlockMode = checkbox.Checked;
                    break;
                case "checkUseDefaultAttack":
                    PlayerConfig.Profile.Skills.UseDefaultAttack = checkbox.Checked;
                    break;
            }
        }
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
    ///     Loads the masteries.
    /// </summary>
    private void LoadMasteries()
    {
        var selectedMastery = PlayerConfig.Profile.Skills.SelectedMastery;
        comboLearnMastery.BeginUpdate();
        comboLearnMastery.Items.Clear();

        foreach (var mastery in Game.Player.Skills.Masteries)
            comboLearnMastery.Items.Add(new MasteryComboBoxItem { Level = mastery.Level, Record = mastery.Record });

        foreach (MasteryComboBoxItem item in comboLearnMastery.Items)
            if (item.Record.NameCode == selectedMastery)
                comboLearnMastery.SelectedItem = item;

        comboLearnMastery.EndUpdate();

        comboLearnMastery.Update();
    }

    /// <summary>
    ///     Loads the available teleport skills into the combo box
    /// </summary>
    private void LoadTeleportSkills()
    {
        comboTeleportSkill.BeginUpdate();
        comboTeleportSkill.Items.Clear();

        var selectedTeleportSkill = PlayerConfig.Profile.Skills.TeleportSkillId;
        foreach (
            var skill in Game.Player.Skills.KnownSkills.Where(s =>
                s.CanBeCasted && s.Record.Action_ActionDuration == 0 && s.Record.Params[2] == 500
            )
        )
        {
            var index = comboTeleportSkill.Items.Add(
                new TeleportSkillComboBoxItem { Level = skill.Record.Basic_Level, Record = skill.Record }
            );

            if (selectedTeleportSkill == skill.Record.ID)
            {
                comboTeleportSkill.SelectedIndex = index;
                if (!PlayerConfig.IsScopeActive)
                    SkillManager.TeleportSkill = skill;
            }
        }

        comboTeleportSkill.EndUpdate();
    }

    /// <summary>
    ///     Resolves a configured skill id for display when the owning character's skill book
    ///     is unavailable, using the live-data snapshot published by the Configure Character
    ///     dialog. Returns nulls when no snapshot data is available for the id.
    /// </summary>
    private static (string Name, string LevelText, string IconFile) GetLiveSkillDisplay(uint skillId)
    {
        var live = LiveDataHub.Current;
        if (live is not { HasLiveSession: true })
            return (null, null, null);

        var match = live.KnownSkills.Find(s => s.Id == skillId);
        if (match == null || string.IsNullOrEmpty(match.Name))
            return (null, null, null);

        return (match.Name, match.Level > 0 ? "lv. " + match.Level : string.Empty, match.IconFile ?? string.Empty);
    }

    /// <summary>
    ///     Loads the attacks.
    /// </summary>
    /// <param name="index">The index.</param>
    private void LoadAttacks(int index = 0)
    {
        lock (_lock)
        {
            listAttackingSkills.BeginUpdate();
            listAttackingSkills.Items.Clear();

            if (!PlayerConfig.Profile.Skills.AttackSkillsByRarity.TryGetValue(index, out var skillArray))
                skillArray = new List<uint>();

            foreach (var skillId in skillArray)
            {
                var skillInfo = Game.Player?.Skills?.GetSkillInfoById(skillId);
                if (skillInfo == null)
                {
                    // The configuration may belong to an offline character or to a different
                    // character than the logged-in one. Prefer local reference data (real name,
                    // level and icon), then the live-data snapshot published by the Configure
                    // Character dialog, before falling back to a raw id so the configured skill
                    // stays visible and re-saveable instead of being silently dropped.
                    if (Game.ReferenceManager.GetRefSkill(skillId) != null)
                        skillInfo = new SkillInfo(skillId, true);
                }

                if (skillInfo == null)
                {
                    var live = GetLiveSkillDisplay(skillId);
                    var unresolved = new ListViewItem(live.Name ?? "Skill #" + skillId) { Tag = skillId };
                    unresolved.SubItems.Add(live.LevelText ?? string.Empty);
                    listAttackingSkills.Items.Add(unresolved);
                    unresolved.LoadSkillIconFromMedia(live.IconFile);
                    continue;
                }

                var item = new ListViewItem(skillInfo.Record.GetRealName()) { Tag = skillInfo };
                item.SubItems.Add("lv. " + skillInfo.Record.Basic_Level);
                listAttackingSkills.Items.Add(item);
                item.LoadSkillImageAsync();
            }

            listAttackingSkills.EndUpdate();
        }
    }

    /// <summary>
    ///     Loads the buffs.
    /// </summary>
    private void LoadBuffs()
    {
        lock (_lock)
        {
            listBuffs.BeginUpdate();
            listBuffs.Items.Clear();

            List<SkillInfo> abilitySkills = new();
            if (Game.Player != null)
                Game.Player.TryGetAbilitySkills(out abilitySkills);

            var buffs = PlayerConfig.Profile.Skills.BuffSkills;
            foreach (var buffId in buffs)
            {
                var buffInfo = Game.Player?.Skills?.GetSkillInfoById(buffId);
                if (buffInfo == null)
                    buffInfo = abilitySkills.FirstOrDefault(p => p.Id == buffId);

                if (buffInfo == null)
                {
                    // See LoadAttacks: prefer reference data, then the dialog's live-data
                    // snapshot, before falling back to a raw id so the configured buff stays
                    // visible and re-saveable instead of being silently trimmed.
                    if (Game.ReferenceManager.GetRefSkill(buffId) != null)
                        buffInfo = new SkillInfo(buffId, true);
                }

                if (buffInfo == null)
                {
                    var live = GetLiveSkillDisplay(buffId);
                    var unresolvedBuff = new ListViewItem(live.Name ?? "Skill #" + buffId) { Tag = buffId };
                    unresolvedBuff.SubItems.Add(live.LevelText ?? string.Empty);
                    listBuffs.Items.Add(unresolvedBuff);
                    unresolvedBuff.LoadSkillIconFromMedia(live.IconFile);
                    continue;
                }

                var item = new ListViewItem(buffInfo.Record.GetRealName()) { Tag = buffInfo };

                item.SubItems.Add("lv. " + buffInfo.Record.Basic_Level);
                listBuffs.Items.Add(item);
                item.LoadSkillImageAsync();
            }

            listBuffs.EndUpdate();
        }
    }

    /// <summary>
    ///     Loads the imbues.
    /// </summary>
    private void LoadImbues()
    {
        lock (_lock)
        {
            comboImbue.Items.Clear();

            var selectedImbue = PlayerConfig.Profile.Skills.ImbueSkillId;

            comboImbue.SelectedIndex = comboImbue.Items.Add("None");

            foreach (var skill in Game.Player.Skills.KnownSkills.Where(s => s.IsImbue && s.Enabled))
            {
                /*
                if (skill.IsLowLevel())
                    continue;
                */
                var index = comboImbue.Items.Add(skill);

                if (selectedImbue == 0)
                    continue;

                if (selectedImbue == skill.Id)
                    comboImbue.SelectedIndex = index;
            }
        }
    }

    /// <summary>
    ///     Loads the resurrection skills.
    /// </summary>
    private void LoadResurrectionSkills()
    {
        lock (_lock)
        {
            comboResurrectionSkill.Items.Clear();
            comboResurrectionSkill.Items.Add("None");

            foreach (
                var skill in Game.Player.Skills.KnownSkills.Where(s =>
                    s.Record != null
                    && ((s.Record.TargetEtc_SelectDeadBody && !s.Record.TargetGroup_Enemy_M) || s.Record.GroupID == 659)
                )
            ) //group res
            {
                if (skill.IsLowLevel())
                    continue;

                var index = comboResurrectionSkill.Items.Add(skill);
                var resurrectionSkillId = PlayerConfig.Profile.Skills.ResurrectionSkillId;
                if (skill.Id == resurrectionSkillId)
                    comboResurrectionSkill.SelectedIndex = index;
            }

            if (comboResurrectionSkill.SelectedIndex <= 0)
                comboResurrectionSkill.SelectedIndex = 0;
        }
    }

    /// <summary>
    ///     Loads the skills.
    /// </summary>
    private void LoadSkills()
    {
        lock (_lock)
        {
            var player = Game.Player;
            if (player == null)
                return;

            LoadResurrectionSkills();
            LoadTeleportSkills();
            LoadImbues();
            LoadBuffs();
            LoadMasteries();
            LoadAttacks(comboMonsterType.SelectedIndex);

            listSkills.BeginUpdate();
            listSkills.Items.Clear();
            listSkills.Groups.Clear();

            if (Game.Player.TryGetAbilitySkills(out var abilitySkills))
            {
                var group = new ListViewGroup("Ability") { Tag = 0 };
                listSkills.Groups.Add(group);

                foreach (var skill in abilitySkills)
                {
                    if (skill.IsPassive)
                        continue;

                    var listViewItem = new ListViewItem(skill.Record.GetRealName()) { Tag = skill };
                    listViewItem.SubItems.Add("lv. " + skill.Record.Basic_Level);
                    listViewItem.Group = group;
                    listSkills.Items.Add(listViewItem);

                    listViewItem.LoadSkillImage();
                }
            }

            foreach (var mastery in player.Skills.Masteries)
            {
                var group = new ListViewGroup(
                    Game.ReferenceManager.GetTranslation(mastery.Record.NameCode) + " (lv. " + mastery.Level + ")"
                );
                group.Tag = mastery.Id;
                listSkills.Groups.Add(group);
            }

            foreach (
                var skill in player.Skills.KnownSkills.Where(s => s.Enabled && s.Record.ReqCommon_Mastery1 != 1000)
            )
            {
                if (skill.IsPassive)
                    continue;

                if (skill.IsImbue)
                    continue;

                if (checkHideLowerLevelSkills.Checked && skill.IsLowLevel())
                    continue;

                //if (!skill.IsAttack && skill.Record.Target_Required && !skill.Record.TargetGroup_Self)
                //continue;

                var name = skill.Record.GetRealName();

                var item = new ListViewItem(name) { Tag = skill };
                item.SubItems.Add("lv. " + skill.Record.Basic_Level);

                foreach (
                    var group in listSkills
                        .Groups.Cast<ListViewGroup>()
                        .Where(group => Convert.ToInt32(group.Tag) == skill.Record.ReqCommon_Mastery1)
                )
                    item.Group = group;

                if (skill.IsAttack && checkShowAttacks.Checked)
                    listSkills.Items.Add(item);
                else if (!skill.IsAttack && !skill.IsImbue && checkShowBuffs.Checked)
                    listSkills.Items.Add(item);

                item.LoadSkillImage();
            }

            listSkills.EndUpdate();
        }
    }

    /// <summary>
    ///     Saves the attacks.
    /// </summary>
    private void SaveAttacks()
    {
        var savedSkills = listAttackingSkills
            .Items.Cast<ListViewItem>()
            .Select(p => GetSkillIdFromTag(p.Tag))
            .Where(id => id.HasValue)
            .Select(id => id.Value)
            .ToArray();

        SkillsManager.SaveSkills("RSBot.Skills.Attacks_" + comboMonsterType.SelectedIndex, savedSkills);
        SkillsManager.ApplyAttackSkills();
    }

    /// <summary>
    ///     Saves the buffs.
    /// </summary>
    private void SaveBuffs()
    {
        var savedBuffs = listBuffs
            .Items.Cast<ListViewItem>()
            .Select(p => GetSkillIdFromTag(p.Tag))
            .Where(id => id.HasValue)
            .Select(id => id.Value)
            .ToArray();

        SkillsManager.SaveSkills("RSBot.Skills.Buffs", savedBuffs);
        SkillsManager.ApplyBuffSkills();
    }

    /// <summary>
    ///     Run the event after added the buff from the character
    /// </summary>
    /// <param name="buffInfo">The added <see cref="BuffInfo" /></param>
    private void OnAddBuff(SkillInfo buffInfo)
    {
        this.SafeUi(() =>
        {
            try
            {
                var item = new ListViewItem { Text = buffInfo.Record.GetRealName(), Tag = buffInfo };

                item.SubItems.Add("lv. " + buffInfo.Record.Basic_Level);

                listActiveBuffs.Items.Add(item);
                item.LoadSkillImageAsync();
            }
            catch { }
        });
    }

    /// <summary>
    ///     Run the event after removed the buff from the character
    /// </summary>
    /// <param name="buffInfo">The removed <see cref="BuffInfo" /></param>
    private void OnRemoveBuff(SkillInfo removingBuff)
    {
        this.SafeUi(() =>
        {
            try
            {
                for (var i = 0; i < listActiveBuffs.Items.Count; i++)
                {
                    var listItem = listActiveBuffs.Items[i];
                    if (listItem == null)
                        continue;

                    var itemBuffInfo = listItem.Tag as SkillInfo;
                    if (itemBuffInfo != null && itemBuffInfo.Token == removingBuff.Token)
                    {
                        listItem.Remove();
                        return;
                    }
                }
            }
            catch { }
        });
    }

    /// <summary>
    ///     Call after skill learned
    /// </summary>
    /// <param name="learnedSkill"></param>
    private void OnSkillLearned(SkillInfo learnedSkill)
    {
        this.SafeUi(() =>
        {
            Log.NotifyLang("SkillLearned", learnedSkill.Record.GetRealName());
            LoadSkills();
        });
    }

    /// <summary>
    ///     Call after learned skill upgraded
    /// </summary>
    /// <param name="skill">The old skill.</param>
    /// <param name="newSkill">The new skill.</param>
    private void OnSkillUpgraded(SkillInfo oldSkill, SkillInfo newSkill)
    {
        this.SafeUi(LoadSkills);
    }

    /// <summary>
    ///     Core_s the on withdraw skill.
    /// </summary>
    /// <param name="oldSkill">The old skill.</param>
    /// <param name="newSkill">The new skill.</param>
    private void OnWithdrawSkill(SkillInfo oldSkill, SkillInfo newSkill)
    {
        this.SafeUi(LoadSkills);
    }

    /// <summary>
    ///     Core_s the on learn skill mastery.
    /// </summary>
    /// <param name="info">The information.</param>
    private void OnLearnSkillMastery(MasteryInfo info)
    {
        this.SafeUi(() =>
        {
            Log.NotifyLang("MasteryUpgraded", info.Record.Name);
            LoadSkills();
        });
    }

    /// <summary>
    ///     Main_s the on load character.
    /// </summary>
    private void OnLoadCharacter()
    {
        this.SafeUi(() =>
        {
            comboMonsterType.SelectedIndex = 0;
            LoadSkills();
            listActiveBuffs.Items.Clear();
        });
    }

    /// <summary>
    ///     Re-reads the skill configuration into this view. Called by the Configure Character
    ///     dialog when it hosts this view inside an isolated configuration editing scope.
    /// </summary>
    public void ReloadFromConfiguration()
    {
        this.SafeUi(() =>
        {
            _settingsLoaded = false;
            LoadSettings();
            _settingsLoaded = true;

            comboMonsterType.SelectedIndex = 0;

            var live = LiveDataHub.Current;

            // The configured character's own snapshot wins over the manager process's session
            // (they may be different characters). The manager's session is only used when it
            // belongs to the character being edited.
            var useLiveData =
                PlayerConfig.IsScopeActive
                && !LiveDataHub.CanUseLocalSession
                && live is { HasLiveSession: true };

            if (useLiveData)
            {
                PopulateSkillsFromLiveData(live);
                LoadAttacks(comboMonsterType.SelectedIndex);
                LoadBuffs();
                ResetSkillSelectors();
                return;
            }

            if (!LiveDataHub.CanUseLocalSession || Game.Player == null)
            {
                // Honest offline state: no skill book of the edited character to resolve
                // names/images from (the local session belongs to another character, or
                // none exists). Configured attack/buff skills stay visible (resolved
                // through reference data or the dialog's snapshot, then raw IDs) so they
                // are never lost.
                listSkills.Items.Clear();
                listSkills.Groups.Clear();
                listActiveBuffs.Items.Clear();
                LoadAttacks(comboMonsterType.SelectedIndex);
                LoadBuffs();
                ResetSkillSelectors();
                return;
            }

            LoadSkills();
            listActiveBuffs.Items.Clear();
            SetSkillSelectorsEnabled(true);
        });
    }

    /// <summary>
    ///     Rebuilds the skill source list from the configured character's live-data snapshot.
    ///     Requires local skill reference data (a previous login in this process) to render
    ///     names, levels, groups and icons; without it the list stays empty rather than
    ///     showing entries that cannot be resolved or acted on.
    /// </summary>
    private void PopulateSkillsFromLiveData(IpcLiveGameDataPayload live)
    {
        listSkills.BeginUpdate();
        listSkills.Items.Clear();
        listSkills.Groups.Clear();

        try
        {
            // Group headers come straight from the payload (translated mastery name and the
            // character's mastery level on the instance), so no local skill database is needed
            // to render the configured character's skill book.
            foreach (var masteryGroup in live.KnownSkills.GroupBy(s => s.MasteryId))
            {
                var first = masteryGroup.First();
                string header;
                if (first.MasteryId == 1000)
                    header = "Ability";
                else
                {
                    var masteryName = ResolveMasteryName(first);
                    if (string.IsNullOrEmpty(masteryName))
                        header = "Mastery #" + first.MasteryId;
                    else if (first.MasteryLevel > 0)
                        header = masteryName + " (lv. " + first.MasteryLevel + ")";
                    else
                        header = masteryName;
                }

                listSkills.Groups.Add(new ListViewGroup(header) { Tag = masteryGroup.Key });
            }

            foreach (var known in live.KnownSkills)
            {
                if (known.IsPassive || known.IsImbue)
                    continue;

                if (checkHideLowerLevelSkills.Checked && known.IsLowLevel)
                    continue;

                var displayName = ResolveSkillName(known);
                if (string.IsNullOrEmpty(displayName))
                    continue;

                var item = new ListViewItem(displayName)
                {
                    Tag = new OfflineSkillReference
                    {
                        Id = known.Id,
                        IsAttack = known.IsAttack,
                        TargetsEnemy = known.TargetsEnemy,
                    },
                };
                item.SubItems.Add(known.Level > 0 ? "lv. " + known.Level : string.Empty);

                foreach (
                    var group in listSkills.Groups.Cast<ListViewGroup>().Where(g => (uint)g.Tag == known.MasteryId)
                )
                    item.Group = group;

                var isAbilitySkill = known.MasteryId == 1000;
                if (isAbilitySkill)
                    listSkills.Items.Add(item);
                else if (known.IsAttack && checkShowAttacks.Checked)
                    listSkills.Items.Add(item);
                else if (!known.IsAttack && checkShowBuffs.Checked)
                    listSkills.Items.Add(item);

                item.LoadSkillIconFromMedia(known.IconFile);
            }
        }
        finally
        {
            listSkills.EndUpdate();
        }
    }

    /// <summary>
    ///     Resolves a payload skill's display name, preferring this process's local
    ///     reference data: an instance may capture skill names before its text table is
    ///     ready, in which case the translation lookup returns the raw key instead of a
    ///     readable name.
    /// </summary>
    private static string ResolveSkillName(IpcSkillInfo known)
    {
        var record = Game.ReferenceManager?.GetRefSkill(known.Id);
        var localName = record?.GetRealName();
        if (!string.IsNullOrEmpty(localName) && localName != known.Id.ToString())
            return localName;

        return known.Name;
    }

    /// <summary>
    ///     Resolves a payload mastery group's display name from local reference data,
    ///     falling back to the snapshot's captured name.
    /// </summary>
    private static string ResolveMasteryName(IpcSkillInfo sample)
    {
        var record = Game.ReferenceManager?.GetRefSkillMastery(sample.MasteryId);
        var localName = record?.Name;
        if (!string.IsNullOrEmpty(localName))
            return localName;

        return sample.MasteryName;
    }

    /// <summary>
    ///     Lightweight skill reference for skill-book items built from the live-data payload.
    ///     Carries exactly what the add-to-attack/buff flows need, so payload items behave
    ///     like <see cref="SkillInfo" /> items without requiring local reference data.
    /// </summary>
    private sealed class OfflineSkillReference
    {
        public uint Id { get; init; }
        public bool IsAttack { get; init; }
        public bool TargetsEnemy { get; init; }
    }

    /// <summary>
    ///     Extracts the configured skill id from a skill-list item tag regardless of how the
    ///     item was built (live skill, reference data, payload, raw id).
    /// </summary>
    private static uint? GetSkillIdFromTag(object tag) =>
        tag switch
        {
            SkillInfo skill => skill.Id,
            OfflineSkillReference reference => reference.Id,
            uint id => id,
            _ => null,
        };

    /// <summary>
    ///     Extracts the reference-data overlap value from a tag (0 when not resolvable).
    /// </summary>
    private static int GetOverlapFromTag(object tag) => (tag as SkillInfo)?.Record?.Action_Overlap ?? 0;

    /// <summary>
    ///     Whether any item already configured in the target list carries the same non-zero
    ///     overlap as the candidate (skill overlap semantics from the original dialog).
    /// </summary>
    private static bool HasConflictingOverlap(SDUI.Controls.ListView targetList, int overlap)
    {
        if (overlap == 0)
            return false;

        foreach (ListViewItem existing in targetList.Items)
        {
            var existingOverlap = GetOverlapFromTag(existing.Tag);
            if (existingOverlap != 0 && existingOverlap == overlap)
                return true;
        }

        return false;
    }

    /// <summary>
    ///     Whether a source-list item qualifies as an attack addition.
    /// </summary>
    private static bool IsAttackAddition(object tag) =>
        tag switch
        {
            SkillInfo skill => skill.Record != null && (skill.Record.TargetGroup_Enemy_M || skill.IsAttack),
            OfflineSkillReference reference => reference.TargetsEnemy || reference.IsAttack,
            _ => false,
        };

    /// <summary>
    ///     Whether a source-list item qualifies as a buff addition.
    /// </summary>
    private static bool IsBuffAddition(object tag) =>
        tag switch
        {
            SkillInfo skill => skill.Record != null && !skill.IsAttack && !skill.Record.TargetGroup_Enemy_M,
            OfflineSkillReference reference => !reference.IsAttack && !reference.TargetsEnemy,
            _ => false,
        };

    /// <summary>
    ///     Resets the skill selector combos to their neutral state and disables them. They are
    ///     populated from the live skill book of the edited character; without it they cannot
    ///     be edited meaningfully, so no stale entries are left visible.
    /// </summary>
    private void ResetSkillSelectors()
    {
        comboImbue.Items.Clear();
        comboResurrectionSkill.Items.Clear();
        comboTeleportSkill.Items.Clear();
        comboLearnMastery.Items.Clear();
        SetSkillSelectorsEnabled(false);
    }

    private void SetSkillSelectorsEnabled(bool enabled)
    {
        comboImbue.Enabled = enabled;
        comboResurrectionSkill.Enabled = enabled;
        comboTeleportSkill.Enabled = enabled;
        comboLearnMastery.Enabled = enabled;
    }

    /// <summary>
    ///     Handles the Click event of the btnMoveAttackSkillDown control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnMoveAttackSkillDown_Click(object sender, EventArgs e)
    {
        listAttackingSkills.MoveSelectedItems(MoveDirection.Down);
        SaveAttacks();
    }

    /// <summary>
    ///     Handles the Click event of the btnMoveAttackSkillUp control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnMoveAttackSkillUp_Click(object sender, EventArgs e)
    {
        listAttackingSkills.MoveSelectedItems(MoveDirection.Up);
        SaveAttacks();
    }

    /// <summary>
    ///     Handles the Click event of the btnMoveBuffSkillDown control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnMoveBuffSkillDown_Click(object sender, EventArgs e)
    {
        listBuffs.MoveSelectedItems(MoveDirection.Down);
        SaveBuffs();
    }

    /// <summary>
    ///     Handles the Click event of the btnMoveBuffSkillUp control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnMoveBuffSkillUp_Click(object sender, EventArgs e)
    {
        listBuffs.MoveSelectedItems(MoveDirection.Up);
        SaveBuffs();
    }

    /// <summary>
    ///     Handles the Click event of the btnRemoveAttackSkill control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnRemoveAttackSkill_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listAttackingSkills.SelectedItems)
            item.Remove();

        SaveAttacks();
    }

    /// <summary>
    ///     Handles the Click event of the btnRemoveBuffSkill control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnRemoveBuffSkill_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listBuffs.SelectedItems)
            item.Remove();

        SaveBuffs();
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboImue control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboImbue_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboImbue.SelectedIndex < 0)
            return;

        SkillInfo imbue = null;

        if (comboImbue.SelectedIndex > 0)
            imbue = comboImbue.SelectedItem as SkillInfo;

        SkillsManager.SetImbueSkill(imbue);
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboMonsterType control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboMonsterType_SelectedIndexChanged(object sender, EventArgs e)
    {
        LoadAttacks(comboMonsterType.SelectedIndex);
    }

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboResurrectionSkill control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void comboResurrectionSkill_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboResurrectionSkill.SelectedIndex < 0)
            return;

        SkillInfo skill = null;

        if (comboResurrectionSkill.SelectedIndex > 0)
            skill = comboResurrectionSkill.SelectedItem as SkillInfo;
        SkillsManager.SetResurrectionSkill(skill);
    }

    /// <summary>
    ///     Handles the CheckedChanged event of the filters control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void Filter_CheckedChanged(object sender, EventArgs e)
    {
        if (_settingsLoaded)
            ApplySettings();

        LoadSkills();
    }

    /// <summary>
    ///     Handles the Click event of the menuAddAttack control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuAddAttack_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listSkills.SelectedItems)
        {
            // Overlap check only applies when both sides resolve to reference data; items
            // built from the live-data payload (no local records) skip it instead of throwing.
            if (HasConflictingOverlap(listAttackingSkills, GetOverlapFromTag(item.Tag)))
                continue;

            if (IsAttackAddition(item.Tag))
                listAttackingSkills.Items.Add((ListViewItem)item.Clone());
        }

        SaveAttacks();
    }

    /// <summary>
    ///     Handles the Click event of the menuAddBuff control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void menuAddBuff_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listSkills.SelectedItems)
        {
            // See menuAddAttack_Click: overlap check only for reference-resolvable items.
            if (HasConflictingOverlap(listBuffs, GetOverlapFromTag(item.Tag)))
                continue;

            if (IsBuffAddition(item.Tag))
                listBuffs.Items.Add((ListViewItem)item.Clone());
        }

        SaveBuffs();
    }

    private void comboLearnMastery_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboLearnMastery.SelectedIndex < 0)
            return;

        var selectedItem = (MasteryComboBoxItem)comboLearnMastery.SelectedItem;
        _selectedMastery = selectedItem;

        SkillsManager.SetMasteryToLearn(selectedItem.Record.NameCode);
    }

    private void listSkills_MouseDoubleClick(object sender, MouseEventArgs e)
    {
        if (listSkills.SelectedItems.Count <= 0)
            return;

        if (!Kernel.Debug)
            return;

        if (listSkills.SelectedItems[0].Tag is not SkillInfo skillInfo)
            return;

        var itemForm = new SkillProperties(skillInfo.Record);
        itemForm.Show();
    }

    private void useToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (!Game.Ready)
            return;

        if (listSkills.SelectedItems.Count <= 0)
            return;

        if (listSkills.SelectedItems[0].Tag is not SkillInfo skillInfo)
            return;

        if (skillInfo.IsAttack)
            return;

        skillInfo.Cast(buff: true);
    }

    private void skillContextMenu_Opening(object sender, CancelEventArgs e)
    {
        useToPartyMemberToolStripMenuItem.DropDownItems.Clear();

        // Game.Party is null until a character logs in (headless manager, offline dialog).
        if (Game.Party == null || !Game.Party.IsInParty)
            return;

        foreach (var member in Game.Party.Members)
        {
            if (member == null)
                return;

            useToPartyMemberToolStripMenuItem.DropDown.Items.Add(
                member.Name,
                null,
                (menuItemSender, _2) =>
                {
                    try
                    {
                        if (listSkills.SelectedItems.Count <= 0)
                            return;

                        if (listSkills.SelectedItems[0].Tag is not SkillInfo skillInfo)
                            return;

                        if (skillInfo.IsAttack)
                            return;

                        var menuItem = menuItemSender as ToolStripMenuItem;
                        if (menuItem == null)
                            return;

                        var member = Game.Party.GetMemberByName(menuItem.Text);
                        if (member == null)
                            return;

                        skillInfo.Cast(member.Player.UniqueId, true);
                    }
                    catch { }
                }
            );
        }
    }

    private void listActiveBuffs_MouseDoubleClick(object sender, MouseEventArgs e)
    {
        if (!Kernel.Debug)
            return;

        var propertiesWindow = listActiveBuffs.SelectedItems[0].Tag switch
        {
            SkillInfo skillInfo => new BuffProperties(skillInfo),
            ItemPerk itemPerk => new BuffProperties(itemPerk),
            _ => null,
        };

        propertiesWindow?.Show();
    }

    private void comboTeleportSkill_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (comboTeleportSkill.SelectedItem is not TeleportSkillComboBoxItem comboItem)
            return;

        SkillsManager.SetTeleportSkill(comboItem.Record.ID);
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

    private class MasteryComboBoxItem
    {
        public byte Level;
        public RefSkillMastery Record;

        public override string ToString()
        {
            return Record.Name + $" lv.{Level}";
        }
    }

    private class TeleportSkillComboBoxItem
    {
        public byte Level;
        public RefSkill Record;

        public override string ToString()
        {
            return Record.GetRealName() + $" lv.{Level}";
        }
    }

    #region Fields

    private readonly object _lock;
    private MasteryComboBoxItem _selectedMastery;
    private bool _settingsLoaded;

    #endregion Fields
}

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
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using SDUI.Controls;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Button;
using CheckBox = SDUI.Controls.CheckBox;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Skills.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, ICharacterConfigurationLiveDataConsumer
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    private readonly CharacterConfigurationContext _configurationContext;

    private PlayerConfig.PlayerConfigProfile ConfigurationProfile =>
        _configurationContext?.Profile ?? PlayerConfig.Profile;

    public Main()
        : this(null) { }

    public Main(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        InitializeComponent();

        if (_configurationContext == null)
            SubscribeEvents();

        listAttackingSkills.SmallImageList = ListViewExtensions.StaticImageList;
        listBuffs.SmallImageList = ListViewExtensions.StaticImageList;
        listSkills.SmallImageList = ListViewExtensions.StaticImageList;
        listActiveBuffs.SmallImageList = ListViewExtensions.StaticImageList;

        _lock = new object();
        if (_configurationContext != null)
        {
            useToolStripMenuItem.Visible = false;
            useToPartyMemberToolStripMenuItem.Visible = false;
            listActiveBuffs.Enabled = false;
        }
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
                    checkbox.Checked = ConfigurationProfile.Skills.HideLowerLevelSkills;
                    break;
                case "checkShowAttacks":
                    checkbox.Checked = ConfigurationProfile.Skills.ShowAttacks;
                    break;
                case "checkShowBuffs":
                    checkbox.Checked = ConfigurationProfile.Skills.ShowBuffs;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAttackingSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseSkillsInOrder":
                    checkbox.Checked = ConfigurationProfile.Skills.UseSkillsInOrder;
                    break;
                case "checkBoxNoAttack":
                    checkbox.Checked = ConfigurationProfile.Skills.DoNotAttack;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAutomatedResurrection.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkAcceptResurrection":
                    checkbox.Checked = ConfigurationProfile.Skills.AcceptResurrection;
                    break;
                case "checkResurrectParty":
                    checkbox.Checked = ConfigurationProfile.Skills.ResurrectPartyMembers;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAdvancedBuff.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffsBetweenAttacks":
                    checkbox.Checked = ConfigurationProfile.Skills.CastBuffsBetweenAttacks;
                    break;
                case "checkCastBuffsDuringWalkBack":
                    checkbox.Checked = ConfigurationProfile.Skills.CastBuffsDuringWalkBack;
                    break;
                case "checkCastBuffsInTowns":
                    checkbox.Checked = ConfigurationProfile.Skills.CastBuffsInTowns;
                    break;
            }
        }

        foreach (var checkbox in grpMasteryUpdate.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkLearnMastery":
                    checkbox.Checked = ConfigurationProfile.Skills.AutoLearnMastery;
                    break;
                case "checkLearnMasteryBotStopped":
                    checkbox.Checked = ConfigurationProfile.Skills.LearnMasteryWhenBotStopped;
                    break;
            }
        }

        foreach (var num in grpMasteryUpdate.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numMasteryGap":
                    num.Value = (decimal)ConfigurationProfile.Skills.MasteryGap;
                    break;
            }
        }

        foreach (var num in groupBoxAutomatedResurrection.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numResRadius":
                    num.Value = ConfigurationProfile.Skills.ResRadius ?? SkillConfig.DefaultResRadius;
                    break;
                case "numResDelay":
                    num.Value = ConfigurationProfile.Skills.ResDelaySeconds ?? SkillConfig.DefaultResDelaySeconds;
                    break;
            }
        }

        foreach (var checkbox in groupAdvancedSetup.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseTeleportSkill":
                    checkbox.Checked = ConfigurationProfile.Skills.UseTeleportSkill;
                    break;
                case "checkWarlockMode":
                    checkbox.Checked = ConfigurationProfile.Skills.WarlockMode;
                    break;
                case "checkUseDefaultAttack":
                    checkbox.Checked = ConfigurationProfile.Skills.UseDefaultAttack;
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
                    ConfigurationProfile.Skills.HideLowerLevelSkills = checkbox.Checked;
                    break;
                case "checkShowAttacks":
                    ConfigurationProfile.Skills.ShowAttacks = checkbox.Checked;
                    break;
                case "checkShowBuffs":
                    ConfigurationProfile.Skills.ShowBuffs = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAttackingSkills.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseSkillsInOrder":
                    ConfigurationProfile.Skills.UseSkillsInOrder = checkbox.Checked;
                    break;
                case "checkBoxNoAttack":
                    ConfigurationProfile.Skills.DoNotAttack = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAutomatedResurrection.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkAcceptResurrection":
                    ConfigurationProfile.Skills.AcceptResurrection = checkbox.Checked;
                    break;
                case "checkResurrectParty":
                    ConfigurationProfile.Skills.ResurrectPartyMembers = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in groupBoxAdvancedBuff.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkCastBuffsBetweenAttacks":
                    ConfigurationProfile.Skills.CastBuffsBetweenAttacks = checkbox.Checked;
                    break;
                case "checkCastBuffsDuringWalkBack":
                    ConfigurationProfile.Skills.CastBuffsDuringWalkBack = checkbox.Checked;
                    break;
                case "checkCastBuffsInTowns":
                    ConfigurationProfile.Skills.CastBuffsInTowns = checkbox.Checked;
                    break;
            }
        }

        foreach (var checkbox in grpMasteryUpdate.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkLearnMastery":
                    ConfigurationProfile.Skills.AutoLearnMastery = checkbox.Checked;
                    break;
                case "checkLearnMasteryBotStopped":
                    ConfigurationProfile.Skills.LearnMasteryWhenBotStopped = checkbox.Checked;
                    break;
            }
        }

        foreach (var num in grpMasteryUpdate.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numMasteryGap":
                    ConfigurationProfile.Skills.MasteryGap = (int)num.Value;
                    break;
            }
        }

        foreach (var num in groupBoxAutomatedResurrection.Controls.OfType<NumUpDown>())
        {
            switch (num.Name)
            {
                case "numResRadius":
                    ConfigurationProfile.Skills.ResRadius = (ushort)num.Value;
                    break;
                case "numResDelay":
                    ConfigurationProfile.Skills.ResDelaySeconds = (ushort)num.Value;
                    break;
            }
        }

        foreach (var checkbox in groupAdvancedSetup.Controls.OfType<CheckBox>())
        {
            switch (checkbox.Name)
            {
                case "checkUseTeleportSkill":
                    ConfigurationProfile.Skills.UseTeleportSkill = checkbox.Checked;
                    break;
                case "checkWarlockMode":
                    ConfigurationProfile.Skills.WarlockMode = checkbox.Checked;
                    break;
                case "checkUseDefaultAttack":
                    ConfigurationProfile.Skills.UseDefaultAttack = checkbox.Checked;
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

    private List<SkillInfo> GetConfigurationSkills()
    {
        if (_configurationContext?.LiveData?.HasLiveSession != true)
            return new List<SkillInfo>();

        return (_configurationContext.LiveData.KnownSkills ?? new List<IpcSkillInfo>())
            .Where(skill => skill != null)
            .Select(skill => new SkillInfo(skill.Id, true))
            .Where(skill => skill.Record != null)
            .ToList();
    }

    private SkillInfo ResolveSkill(uint id)
    {
        if (_configurationContext == null)
            return Game.Player?.Skills?.GetSkillInfoById(id);

        return new SkillInfo(id, true);
    }

    private string GetSkillLabel(SkillInfo skill)
    {
        var live = _configurationContext?.LiveData?.KnownSkills?.FirstOrDefault(item => item.Id == skill.Id);
        var name = live?.Name;
        if (string.IsNullOrWhiteSpace(name))
            name = skill.Record?.GetRealName();

        return string.IsNullOrWhiteSpace(name) ? $"Skill #{skill.Id}" : name;
    }

    private ListViewItem CreateSkillListItem(SkillInfo skill)
    {
        var item = new ListViewItem(GetSkillLabel(skill)) { Tag = skill };
        var live = _configurationContext?.LiveData?.KnownSkills?.FirstOrDefault(info => info.Id == skill.Id);
        var level = live?.Level ?? skill.Record?.Basic_Level ?? 0;
        item.SubItems.Add($"lv. {level}");
        if (skill.Record != null)
            item.LoadSkillImageAsync();
        return item;
    }

    /// <summary>
    ///     Loads the masteries.
    /// </summary>
    private void LoadMasteries()
    {
        var selectedMastery = ConfigurationProfile.Skills.SelectedMastery;
        comboLearnMastery.BeginUpdate();
        comboLearnMastery.Items.Clear();

        if (_configurationContext != null)
        {
            foreach (var mastery in _configurationContext.LiveData?.KnownMasteries ?? new List<IpcMasteryInfo>())
            {
                var record = Game.ReferenceManager.GetRefSkillMastery(mastery.Id);
                if (record != null)
                    comboLearnMastery.Items.Add(new MasteryComboBoxItem { Level = mastery.Level, Record = record });
            }
        }
        else
        {
            foreach (var mastery in Game.Player.Skills.Masteries)
                comboLearnMastery.Items.Add(new MasteryComboBoxItem { Level = mastery.Level, Record = mastery.Record });
        }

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

        var selectedTeleportSkill = ConfigurationProfile.Skills.TeleportSkillId;
        var skills = _configurationContext == null ? Game.Player?.Skills?.KnownSkills : GetConfigurationSkills();
        foreach (var skill in skills ?? Enumerable.Empty<SkillInfo>())
        {
            var record = skill.Record;
            if (
                record == null
                || record.Action_ActionDuration != 0
                || record.Params.Count <= 2
                || record.Params[2] != 500
            )
                continue;

            if (_configurationContext == null && !skill.CanBeCasted)
                continue;

            var index = comboTeleportSkill.Items.Add(
                new TeleportSkillComboBoxItem { Level = record.Basic_Level, Record = record }
            );

            if (selectedTeleportSkill == record.ID)
            {
                comboTeleportSkill.SelectedIndex = index;
                if (_configurationContext == null)
                    SkillManager.TeleportSkill = skill;
            }
        }

        comboTeleportSkill.EndUpdate();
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

            if (!ConfigurationProfile.Skills.AttackSkillsByRarity.TryGetValue(index, out var skillArray))
                skillArray = new List<uint>();

            foreach (var skillId in skillArray)
            {
                var skillInfo = ResolveSkill(skillId);
                if (skillInfo == null)
                    continue;

                var item = CreateSkillListItem(skillInfo);
                listAttackingSkills.Items.Add(item);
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

            var abilitySkills = new List<SkillInfo>();
            if (_configurationContext == null)
                Game.Player.TryGetAbilitySkills(out abilitySkills);

            var buffs = ConfigurationProfile.Skills.BuffSkills;
            foreach (var buffId in buffs)
            {
                var buffInfo = ResolveSkill(buffId);
                if (_configurationContext == null && buffInfo == null)
                    buffInfo = abilitySkills.FirstOrDefault(p => p.Id == buffId);
                if (buffInfo == null)
                    continue;

                listBuffs.Items.Add(CreateSkillListItem(buffInfo));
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

            var selectedImbue = ConfigurationProfile.Skills.ImbueSkillId;

            comboImbue.SelectedIndex = comboImbue.Items.Add("None");

            var knownSkills =
                _configurationContext == null ? Game.Player?.Skills?.KnownSkills : GetConfigurationSkills();
            foreach (
                var skill in (knownSkills ?? Enumerable.Empty<SkillInfo>()).Where(s =>
                    s.IsImbue && (_configurationContext != null || s.Enabled)
                )
            )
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

            var knownSkills =
                _configurationContext == null ? Game.Player?.Skills?.KnownSkills : GetConfigurationSkills();
            foreach (
                var skill in (knownSkills ?? Enumerable.Empty<SkillInfo>()).Where(s =>
                    s.Record != null
                    && ((s.Record.TargetEtc_SelectDeadBody && !s.Record.TargetGroup_Enemy_M) || s.Record.GroupID == 659)
                )
            ) //group res
            {
                if (_configurationContext == null && skill.IsLowLevel())
                    continue;
                if (
                    _configurationContext != null
                    && _configurationContext
                        .LiveData?.KnownSkills?.FirstOrDefault(info => info.Id == skill.Id)
                        ?.IsLowLevel == true
                )
                    continue;

                var index = comboResurrectionSkill.Items.Add(skill);
                var resurrectionSkillId = ConfigurationProfile.Skills.ResurrectionSkillId;
                if (skill.Id == resurrectionSkillId)
                    comboResurrectionSkill.SelectedIndex = index;
            }

            if (comboResurrectionSkill.SelectedIndex <= 0)
                comboResurrectionSkill.SelectedIndex = 0;
        }
    }

    public void UpdateCharacterConfigurationLiveData(IpcLiveGameDataPayload liveData)
    {
        if (_configurationContext == null)
            return;

        _configurationContext.UpdateLiveData(liveData);
        LoadSkills();
    }

    private void LoadConfigurationSkills()
    {
        LoadResurrectionSkills();
        LoadTeleportSkills();
        LoadImbues();
        LoadBuffs();
        LoadMasteries();
        LoadAttacks(comboMonsterType.SelectedIndex);

        listSkills.BeginUpdate();
        listSkills.Items.Clear();
        listSkills.Groups.Clear();
        listActiveBuffs.Items.Clear();

        var data = _configurationContext?.LiveData;
        if (data?.HasLiveSession == true)
        {
            var masteryGroups = new Dictionary<uint, ListViewGroup>();
            foreach (var mastery in data.KnownMasteries ?? new List<IpcMasteryInfo>())
            {
                var name = string.IsNullOrWhiteSpace(mastery.Name) ? mastery.NameCode : mastery.Name;
                var group = new ListViewGroup($"{name} (lv. {mastery.Level})") { Tag = mastery.Id };
                masteryGroups[mastery.Id] = group;
                listSkills.Groups.Add(group);
            }

            var abilities = (data.KnownSkills ?? new List<IpcSkillInfo>()).Where(skill => skill?.IsAbility == true);
            var abilityGroup = new ListViewGroup("Ability") { Tag = 0 };
            foreach (var info in abilities)
            {
                var skill = new SkillInfo(info.Id, true);
                if (skill.Record == null || info.IsPassive)
                    continue;

                var item = CreateSkillListItem(skill);
                item.Text = info.Name;
                item.SubItems[1].Text = $"lv. {info.Level}";
                item.Group = abilityGroup;
                listSkills.Items.Add(item);
            }
            if (listSkills.Items.Cast<ListViewItem>().Any(item => item.Group == abilityGroup))
                listSkills.Groups.Add(abilityGroup);

            foreach (
                var info in (data.KnownSkills ?? new List<IpcSkillInfo>()).Where(skill =>
                    skill != null && !skill.IsAbility
                )
            )
            {
                var skill = new SkillInfo(info.Id, true);
                if (skill.Record == null || info.IsPassive || skill.IsImbue)
                    continue;
                if (checkHideLowerLevelSkills.Checked && info.IsLowLevel)
                    continue;

                var item = CreateSkillListItem(skill);
                item.Text = info.Name;
                item.SubItems[1].Text = $"lv. {info.Level}";
                if (masteryGroups.TryGetValue(info.MasteryId, out var group))
                    item.Group = group;

                if (info.IsAttack && checkShowAttacks.Checked)
                    listSkills.Items.Add(item);
                else if (!info.IsAttack && checkShowBuffs.Checked)
                    listSkills.Items.Add(item);
            }

            foreach (var info in data.ActiveBuffs ?? new List<IpcSkillInfo>())
            {
                var skill = new SkillInfo(info.Id, true);
                var item = CreateSkillListItem(skill);
                item.Text = info.Name;
                item.SubItems[1].Text = $"lv. {info.Level}";
                listActiveBuffs.Items.Add(item);
            }
        }

        listSkills.EndUpdate();
    }

    /// <summary>
    ///     Loads the skills.
    /// </summary>
    private void LoadSkills()
    {
        lock (_lock)
        {
            if (_configurationContext != null)
            {
                LoadConfigurationSkills();
                return;
            }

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
        var savedSkills = listAttackingSkills.Items.Cast<ListViewItem>().Select(p => ((SkillInfo)p.Tag).Id).ToArray();

        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.AttackSkillsByRarity[comboMonsterType.SelectedIndex] = savedSkills.ToList();
            return;
        }

        SkillsManager.SaveSkills("RSBot.Skills.Attacks_" + comboMonsterType.SelectedIndex, savedSkills);
        SkillsManager.ApplyAttackSkills();
    }

    /// <summary>
    ///     Saves the buffs.
    /// </summary>
    private void SaveBuffs()
    {
        var savedBuffs = listBuffs.Items.Cast<ListViewItem>().Select(p => ((SkillInfo)p.Tag).Id).ToArray();

        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.BuffSkills = savedBuffs.ToList();
            return;
        }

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

        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.ImbueSkillId = imbue?.Id ?? 0;
            return;
        }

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
        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.ResurrectionSkillId = skill?.Id ?? 0;
            return;
        }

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
            var selectedRefSkill = item.Tag as SkillInfo;

            if (
                listAttackingSkills
                    .Items.Cast<ListViewItem>()
                    .Any(p =>
                        ((SkillInfo)p.Tag).Record.Action_Overlap != 0
                        && ((SkillInfo)p.Tag).Record.Action_Overlap == selectedRefSkill.Record.Action_Overlap
                    )
            )
                continue;

            //if (selectedRefSkill != null && selectedRefSkill.IsAttack)
            if (selectedRefSkill != null && (selectedRefSkill.Record.TargetGroup_Enemy_M || selectedRefSkill.IsAttack))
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
            var selectedRefSkill = item.Tag as SkillInfo;
            if (
                listBuffs
                    .Items.Cast<ListViewItem>()
                    .Any(p =>
                        ((SkillInfo)p.Tag).Record.Action_Overlap != 0
                        && ((SkillInfo)p.Tag).Record.Action_Overlap == selectedRefSkill.Record.Action_Overlap
                    )
            )
                continue;

            if (selectedRefSkill != null && !selectedRefSkill.IsAttack && !selectedRefSkill.Record.TargetGroup_Enemy_M)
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
        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.SelectedMastery = selectedItem.Record.NameCode;
            return;
        }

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
        if (_configurationContext != null)
        {
            e.Cancel = false;
            useToolStripMenuItem.Visible = false;
            useToPartyMemberToolStripMenuItem.Visible = false;
            return;
        }

        useToolStripMenuItem.Visible = true;
        useToPartyMemberToolStripMenuItem.Visible = true;
        useToPartyMemberToolStripMenuItem.DropDownItems.Clear();

        if (!Game.Party.IsInParty)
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

        if (_configurationContext != null)
        {
            ConfigurationProfile.Skills.TeleportSkillId = comboItem.Record.ID;
            return;
        }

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
        if (_configurationContext != null)
            LoadSkills();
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

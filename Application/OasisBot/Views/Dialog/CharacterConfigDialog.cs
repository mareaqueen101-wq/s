using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core.MultiChar;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

/// <summary>
/// Tabbed editor bound directly to a character's isolated <see cref="CharacterConfiguration" />
/// reusing OasisBot's existing PlayerConfigProfile models.
/// </summary>
public sealed class CharacterConfigDialog : UIWindowBase
{
    private readonly CharacterProfile _profile;
    private readonly CharacterConfiguration _config;
    private readonly System.Windows.Forms.TabControl _tabs = new();
    private readonly System.Windows.Forms.Button _btnSave = new();
    private readonly System.Windows.Forms.Button _btnCancel = new();
    private readonly System.Windows.Forms.Label _lblHeader = new();

    // Training controls
    private readonly System.Windows.Forms.TextBox _txtAreaName = new();
    private readonly System.Windows.Forms.NumericUpDown _numRegion = CreateNum(0, 65535);
    private readonly System.Windows.Forms.NumericUpDown _numAreaX = CreateDecimalNum(-50000, 50000);
    private readonly System.Windows.Forms.NumericUpDown _numAreaY = CreateDecimalNum(-50000, 50000);
    private readonly System.Windows.Forms.NumericUpDown _numAreaZ = CreateDecimalNum(-50000, 50000);
    private readonly System.Windows.Forms.NumericUpDown _numRadius = CreateNum(5, 300);
    private readonly System.Windows.Forms.TextBox _txtWalkbackFile = new();
    private readonly System.Windows.Forms.CheckBox _chkAttackWeakerFirst = new();
    private readonly System.Windows.Forms.CheckBox _chkDontFollowMobs = new();
    private readonly System.Windows.Forms.CheckBox _chkIgnorePillar = new();
    private readonly System.Windows.Forms.CheckBox _chkWalkAround = new();
    private readonly System.Windows.Forms.CheckBox _chkReturnToCenter = new();
    private readonly System.Windows.Forms.CheckBox _chkCastBuffs = new();
    private readonly System.Windows.Forms.CheckBox _chkUseMount = new();
    private readonly System.Windows.Forms.CheckBox _chkUseSpeedDrug = new();
    private readonly System.Windows.Forms.CheckBox _chkUseReverseScroll = new();
    private readonly System.Windows.Forms.CheckBox _chkBerserkFull = new();
    private readonly System.Windows.Forms.CheckBox _chkBerserkRarity = new();
    private readonly System.Windows.Forms.CheckBox _chkBerserkAmount = new();
    private readonly System.Windows.Forms.NumericUpDown _numBerserkMin = CreateNum(1, 50);
    private readonly System.Windows.Forms.CheckBox _chkBerserkAvoidance = new();
    private readonly System.Windows.Forms.CheckBox _chkAssistantMode = new();
    private readonly System.Windows.Forms.CheckBox _chkAssistantCombat = new();
    private readonly System.Windows.Forms.NumericUpDown _numFollowDist = CreateNum(1, 100);
    private readonly System.Windows.Forms.NumericUpDown _numCombatRadius = CreateNum(1, 150);

    // Skills controls
    private readonly System.Windows.Forms.NumericUpDown _numImbueId = CreateNum(0, int.MaxValue);
    private readonly System.Windows.Forms.NumericUpDown _numTeleportId = CreateNum(0, int.MaxValue);
    private readonly System.Windows.Forms.NumericUpDown _numResId = CreateNum(0, int.MaxValue);
    private readonly System.Windows.Forms.TextBox _txtBuffSkills = new();
    private readonly System.Windows.Forms.CheckBox _chkSkillsInOrder = new();
    private readonly System.Windows.Forms.CheckBox _chkDefaultAttack = new();
    private readonly System.Windows.Forms.CheckBox _chkBuffBetween = new();
    private readonly System.Windows.Forms.CheckBox _chkBuffWalkback = new();
    private readonly System.Windows.Forms.CheckBox _chkBuffTowns = new();
    private readonly System.Windows.Forms.CheckBox _chkUseTeleport = new();
    private readonly System.Windows.Forms.CheckBox _chkWarlockMode = new();
    private readonly System.Windows.Forms.CheckBox _chkDoNotAttack = new();
    private readonly System.Windows.Forms.CheckBox _chkAcceptRes = new();
    private readonly System.Windows.Forms.CheckBox _chkResParty = new();
    private readonly System.Windows.Forms.NumericUpDown _numResDelay = CreateNum(0, 65535);
    private readonly System.Windows.Forms.NumericUpDown _numResRadius = CreateNum(0, 65535);
    private readonly System.Windows.Forms.CheckBox _chkAutoMastery = new();
    private readonly System.Windows.Forms.CheckBox _chkMasteryStopped = new();
    private readonly System.Windows.Forms.NumericUpDown _numMasteryGap = CreateNum(0, 99);

    // Protection controls
    private readonly System.Windows.Forms.CheckBox _chkUseHpPot = new();
    private readonly System.Windows.Forms.NumericUpDown _numHpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.NumericUpDown _numHpLeft = CreateNum(0, 1000);
    private readonly System.Windows.Forms.CheckBox _chkUseMpPot = new();
    private readonly System.Windows.Forms.NumericUpDown _numMpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.NumericUpDown _numMpLeft = CreateNum(0, 1000);
    private readonly System.Windows.Forms.CheckBox _chkUseVigorHp = new();
    private readonly System.Windows.Forms.NumericUpDown _numVigorHpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.CheckBox _chkUseVigorMp = new();
    private readonly System.Windows.Forms.NumericUpDown _numVigorMpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.CheckBox _chkUniversalPills = new();
    private readonly System.Windows.Forms.CheckBox _chkAbnormalPot = new();
    private readonly System.Windows.Forms.CheckBox _chkAutoHammer = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckDead = new();
    private readonly System.Windows.Forms.NumericUpDown _numDeadTimeout = CreateNum(0, 3600);
    private readonly System.Windows.Forms.CheckBox _chkCheckDurability = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckInvFull = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckNoArrows = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckNoHp = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckNoMp = new();
    private readonly System.Windows.Forms.CheckBox _chkCheckLevelUp = new();
    private readonly System.Windows.Forms.CheckBox _chkStopOnTown = new();
    private readonly System.Windows.Forms.CheckBox _chkShardFatigue = new();
    private readonly System.Windows.Forms.NumericUpDown _numShardFatigueMin = CreateNum(0, 1000);
    private readonly System.Windows.Forms.CheckBox _chkAutoStr = new();
    private readonly System.Windows.Forms.NumericUpDown _numPtsStr = CreateNum(0, 999);
    private readonly System.Windows.Forms.CheckBox _chkAutoInt = new();
    private readonly System.Windows.Forms.NumericUpDown _numPtsInt = CreateNum(0, 999);
    private readonly System.Windows.Forms.CheckBox _chkUsePetHp = new();
    private readonly System.Windows.Forms.NumericUpDown _numPetHpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.CheckBox _chkUsePetHgp = new();
    private readonly System.Windows.Forms.NumericUpDown _numPetHgpPct = CreateNum(1, 100);
    private readonly System.Windows.Forms.CheckBox _chkAutoSummonPet = new();
    private readonly System.Windows.Forms.CheckBox _chkAutoRevivePet = new();
    private readonly System.Windows.Forms.CheckBox _chkPetInvFullTown = new();

    // Pickup controls
    private readonly System.Windows.Forms.CheckBox _chkPickupGold = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupRare = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupBlue = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupQuest = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupEquips = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupAll = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupBotting = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupAttacking = new();
    private readonly System.Windows.Forms.CheckBox _chkPickupBerserk = new();
    private readonly System.Windows.Forms.CheckBox _chkJustMyItems = new();
    private readonly System.Windows.Forms.CheckBox _chkUseAbilityPet = new();

    // Town & Party controls
    private readonly System.Windows.Forms.CheckBox _chkTownEnabled = new();
    private readonly System.Windows.Forms.CheckBox _chkRepairGear = new();
    private readonly System.Windows.Forms.CheckBox _chkSellPetItems = new();
    private readonly System.Windows.Forms.CheckBox _chkStorePetItems = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyAllowInv = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyAcceptAll = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyAcceptList = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyAcceptStopped = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyAcceptArea = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyInviteAll = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyInviteList = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyExpShare = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyItemShare = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyFollowMaster = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyLeaveNoMaster = new();
    private readonly System.Windows.Forms.TextBox _txtPartyMaster = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyListenMaster = new();
    private readonly System.Windows.Forms.CheckBox _chkPartyListenList = new();

    public CharacterConfiguration ResultConfiguration => _config.DeepClone();

    public CharacterConfigDialog(CharacterProfile profile, CharacterConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(configuration);

        _profile = profile.Clone();
        _config = configuration.DeepClone();
        _config.Settings ??= new();

        DwmMargin = 0;
        Text = $"Configure - {_profile.CharacterName} ({_profile.ServerName})";
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(760, 560);
        MinimumSize = new Size(700, 520);

        BuildLayout();
        LoadFromConfig();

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
        _lblHeader.Text =
            $"Isolated Profile: {_profile.CharacterName}  |  Server: {_profile.ServerName}  |  "
            + $"OasisBot Profile: {_profile.ProfileName}  |  ID: {_profile.Id}";
        _lblHeader.Font = UiDesignTokens.GetFont(UiFontRole.Secondary);
        _lblHeader.Bounds = new Rectangle(16, 12, ClientSize.Width - 32, 22);
        _lblHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        Controls.Add(_lblHeader);

        _tabs.Bounds = new Rectangle(16, 40, ClientSize.Width - 32, ClientSize.Height - 98);
        _tabs.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.SizeMode = TabSizeMode.Fixed;
        _tabs.ItemSize = new Size(124, 28);
        _tabs.DrawItem += OnDrawTabItem;

        _tabs.TabPages.Add(BuildTrainingTab());
        _tabs.TabPages.Add(BuildSkillsTab());
        _tabs.TabPages.Add(BuildProtectionTab());
        _tabs.TabPages.Add(BuildPickupTab());
        _tabs.TabPages.Add(BuildTownPartyTab());
        Controls.Add(_tabs);

        _btnSave.Text = "Save Character Config";
        _btnSave.Bounds = new Rectangle(ClientSize.Width - 270, ClientSize.Height - 46, 158, 32);
        _btnSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnSave.FlatStyle = FlatStyle.Flat;
        _btnSave.FlatAppearance.BorderSize = 0;
        _btnSave.Tag = "private";
        _btnSave.Click += OnSaveClick;

        _btnCancel.Text = "Cancel";
        _btnCancel.Bounds = new Rectangle(ClientSize.Width - 104, ClientSize.Height - 46, 88, 32);
        _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.FlatAppearance.BorderSize = 1;
        _btnCancel.DialogResult = DialogResult.Cancel;
        _btnCancel.Tag = "private";

        Controls.Add(_btnSave);
        Controls.Add(_btnCancel);
        CancelButton = _btnCancel;
    }

    private TabPage BuildTrainingTab()
    {
        var page = CreateTabPage("Training");
        var left = CreateColumnPanel(page, 14, 14, 340, 390);
        var right = CreateColumnPanel(page, 370, 14, 340, 390);

        AddSectionLabel(left, "Active Training Area", 0);
        AddField(left, "Area Name", _txtAreaName, 26);
        AddField(left, "Region ID", _numRegion, 58);
        AddField(left, "Position X", _numAreaX, 90);
        AddField(left, "Position Y", _numAreaY, 122);
        AddField(left, "Position Z", _numAreaZ, 154);
        AddField(left, "Radius", _numRadius, 186);
        AddField(left, "Walkback File", _txtWalkbackFile, 218);

        AddSectionLabel(left, "Assistant Mode", 262);
        AddCheck(left, _chkAssistantMode, "Enable Assistant Mode", 288);
        AddCheck(left, _chkAssistantCombat, "Enable Assistant Combat", 312);
        AddField(left, "Follow Distance", _numFollowDist, 338);
        AddField(left, "Combat Radius", _numCombatRadius, 366);

        AddSectionLabel(right, "Combat & Movement", 0);
        AddCheck(right, _chkAttackWeakerFirst, "Attack weaker monsters first", 26);
        AddCheck(right, _chkDontFollowMobs, "Do not follow mobs", 50);
        AddCheck(right, _chkIgnorePillar, "Ignore dimension pillar", 74);
        AddCheck(right, _chkWalkAround, "Walk around area", 98);
        AddCheck(right, _chkReturnToCenter, "Return to center", 122);
        AddCheck(right, _chkCastBuffs, "Cast buffs while training", 146);
        AddCheck(right, _chkUseMount, "Use mount for travel", 170);
        AddCheck(right, _chkUseSpeedDrug, "Use speed drug", 194);
        AddCheck(right, _chkUseReverseScroll, "Use reverse return scroll", 218);

        AddSectionLabel(right, "Berserk", 254);
        AddCheck(right, _chkBerserkFull, "Use berserk when full", 280);
        AddCheck(right, _chkBerserkRarity, "Berserk on monster rarity", 304);
        AddCheck(right, _chkBerserkAmount, "Berserk on monster count", 328);
        AddField(right, "Min Monsters", _numBerserkMin, 354);
        AddCheck(right, _chkBerserkAvoidance, "Berserk avoidance", 384);
        return page;
    }

    private TabPage BuildSkillsTab()
    {
        var page = CreateTabPage("Skills");
        var left = CreateColumnPanel(page, 14, 14, 340, 390);
        var right = CreateColumnPanel(page, 370, 14, 340, 390);

        AddSectionLabel(left, "Key Skill IDs", 0);
        AddField(left, "Imbue Skill ID", _numImbueId, 26);
        AddField(left, "Teleport Skill ID", _numTeleportId, 58);
        AddField(left, "Resurrection ID", _numResId, 90);
        AddSectionLabel(left, "Buff Skill IDs (comma-separated)", 132);
        _txtBuffSkills.Multiline = true;
        _txtBuffSkills.ScrollBars = ScrollBars.Vertical;
        _txtBuffSkills.Bounds = new Rectangle(0, 158, 330, 86);
        left.Controls.Add(_txtBuffSkills);

        AddSectionLabel(left, "Auto Mastery", 260);
        AddCheck(left, _chkAutoMastery, "Auto-learn mastery", 286);
        AddCheck(left, _chkMasteryStopped, "Only when bot stopped", 310);
        AddField(left, "Mastery Gap", _numMasteryGap, 338);

        AddSectionLabel(right, "Casting Rules", 0);
        AddCheck(right, _chkSkillsInOrder, "Use skills in order", 26);
        AddCheck(right, _chkDefaultAttack, "Use default attack", 50);
        AddCheck(right, _chkBuffBetween, "Cast buffs between attacks", 74);
        AddCheck(right, _chkBuffWalkback, "Cast buffs during walkback", 98);
        AddCheck(right, _chkBuffTowns, "Cast buffs in towns", 122);
        AddCheck(right, _chkUseTeleport, "Use teleport skill", 146);
        AddCheck(right, _chkWarlockMode, "Warlock mode", 170);
        AddCheck(right, _chkDoNotAttack, "Do not attack", 194);

        AddSectionLabel(right, "Resurrection", 232);
        AddCheck(right, _chkAcceptRes, "Accept resurrection", 258);
        AddCheck(right, _chkResParty, "Resurrect party members", 282);
        AddField(right, "Res Delay (s)", _numResDelay, 310);
        AddField(right, "Res Radius", _numResRadius, 342);
        return page;
    }

    private TabPage BuildProtectionTab()
    {
        var page = CreateTabPage("Protection");
        var left = CreateColumnPanel(page, 14, 14, 340, 396);
        var right = CreateColumnPanel(page, 370, 14, 340, 396);

        AddSectionLabel(left, "Potions & Recovery", 0);
        AddCheck(left, _chkUseHpPot, "Use HP potions", 24);
        AddField(left, "HP % / Min Left", _numHpPct, 48, 84);
        _numHpLeft.Bounds = new Rectangle(246, 48, 84, 24);
        left.Controls.Add(_numHpLeft);

        AddCheck(left, _chkUseMpPot, "Use MP potions", 80);
        AddField(left, "MP % / Min Left", _numMpPct, 104, 84);
        _numMpLeft.Bounds = new Rectangle(246, 104, 84, 24);
        left.Controls.Add(_numMpLeft);

        AddCheck(left, _chkUseVigorHp, "Use Vigor HP", 136);
        AddField(left, "Vigor HP %", _numVigorHpPct, 160);
        AddCheck(left, _chkUseVigorMp, "Use Vigor MP", 190);
        AddField(left, "Vigor MP %", _numVigorMpPct, 214);
        AddCheck(left, _chkUniversalPills, "Use universal pills", 244);
        AddCheck(left, _chkAbnormalPot, "Use abnormal state potion", 268);

        AddSectionLabel(left, "Pet Protection", 298);
        AddCheck(left, _chkUsePetHp, "Use Pet HP potion", 322);
        AddField(left, "Pet HP %", _numPetHpPct, 344);
        AddCheck(left, _chkUsePetHgp, "Use Pet HGP", 370);
        AddField(left, "Pet HGP %", _numPetHgpPct, 392);

        AddSectionLabel(right, "Return to Town & Safety", 0);
        AddCheck(right, _chkCheckDead, "Check dead", 24);
        AddField(right, "Dead Timeout (s)", _numDeadTimeout, 48);
        AddCheck(right, _chkCheckDurability, "Check durability", 76);
        AddCheck(right, _chkAutoHammer, "Auto repair weapon with hammer", 100);
        AddCheck(right, _chkCheckInvFull, "Return on full inventory", 124);
        AddCheck(right, _chkPetInvFullTown, "Return on full pet inventory", 148);
        AddCheck(right, _chkCheckNoArrows, "Return on no arrows", 172);
        AddCheck(right, _chkCheckNoHp, "Return on no HP potions", 196);
        AddCheck(right, _chkCheckNoMp, "Return on no MP potions", 220);
        AddCheck(right, _chkCheckLevelUp, "Return on level up", 244);
        AddCheck(right, _chkStopOnTown, "Stop bot on return to town", 268);
        AddCheck(right, _chkShardFatigue, "Check shard fatigue", 292);
        AddField(right, "Min to DC", _numShardFatigueMin, 314);
        AddCheck(right, _chkAutoSummonPet, "Auto summon attack pet", 342);
        AddCheck(right, _chkAutoRevivePet, "Auto revive attack pet", 364);
        AddCheck(right, _chkAutoStr, "Auto STR", 386, 100);
        _numPtsStr.Bounds = new Rectangle(110, 384, 58, 24);
        right.Controls.Add(_numPtsStr);
        AddCheckAt(right, _chkAutoInt, "INT", 176, 386, 54);
        _numPtsInt.Bounds = new Rectangle(232, 384, 58, 24);
        right.Controls.Add(_numPtsInt);
        return page;
    }

    private TabPage BuildPickupTab()
    {
        var page = CreateTabPage("Pickup");
        var left = CreateColumnPanel(page, 14, 14, 340, 360);
        var right = CreateColumnPanel(page, 370, 14, 340, 360);

        AddSectionLabel(left, "Item Filters", 0);
        AddCheck(left, _chkPickupGold, "Pickup Gold", 28);
        AddCheck(left, _chkPickupRare, "Pickup Rare items", 54);
        AddCheck(left, _chkPickupBlue, "Pickup Blue items", 80);
        AddCheck(left, _chkPickupQuest, "Pickup Quest items", 106);
        AddCheck(left, _chkPickupEquips, "Pickup any equipment", 132);
        AddCheck(left, _chkPickupAll, "Pickup everything", 158);

        AddSectionLabel(right, "Behavior", 0);
        AddCheck(right, _chkPickupBotting, "Pickup while botting", 28);
        AddCheck(right, _chkPickupAttacking, "Pickup while attacking", 54);
        AddCheck(right, _chkPickupBerserk, "Pickup in berserk", 80);
        AddCheck(right, _chkJustMyItems, "Only pick my items", 106);
        AddCheck(right, _chkUseAbilityPet, "Use ability pet", 132);
        return page;
    }

    private TabPage BuildTownPartyTab()
    {
        var page = CreateTabPage("Town & Party");
        var left = CreateColumnPanel(page, 14, 14, 340, 380);
        var right = CreateColumnPanel(page, 370, 14, 340, 380);

        AddSectionLabel(left, "Shopping / Town Loop", 0);
        AddCheck(left, _chkTownEnabled, "Enable town shopping loop", 28);
        AddCheck(left, _chkRepairGear, "Repair gear in town", 54);
        AddCheck(left, _chkSellPetItems, "Sell pet items", 80);
        AddCheck(left, _chkStorePetItems, "Store pet items", 106);

        AddSectionLabel(right, "Party Automation", 0);
        AddCheck(right, _chkPartyAllowInv, "Allow invitations", 26);
        AddCheck(right, _chkPartyAcceptAll, "Accept all", 50);
        AddCheck(right, _chkPartyAcceptList, "Accept from list only", 74);
        AddCheck(right, _chkPartyAcceptStopped, "Accept if bot stopped", 98);
        AddCheck(right, _chkPartyAcceptArea, "Accept only at training area", 122);
        AddCheck(right, _chkPartyInviteAll, "Invite all", 146);
        AddCheck(right, _chkPartyInviteList, "Invite from list only", 170);
        AddCheck(right, _chkPartyExpShare, "EXP auto-share", 194);
        AddCheck(right, _chkPartyItemShare, "Item auto-share", 218);
        AddCheck(right, _chkPartyFollowMaster, "Always follow party master", 242);
        AddCheck(right, _chkPartyLeaveNoMaster, "Leave if master absent", 266);
        AddField(right, "Master Name", _txtPartyMaster, 294);
        AddCheck(right, _chkPartyListenMaster, "Listen commands from master", 326);
        AddCheck(right, _chkPartyListenList, "Listen commands only from list", 350);
        return page;
    }

    private void LoadFromConfig()
    {
        var s = _config.Settings;
        var training = s.Training ??= new TrainingConfig();
        TrainingAreaConfig area = null;
        if (training.Areas?.Count > 0)
            area = training.Areas[Math.Clamp(training.Index, 0, training.Areas.Count - 1)];
        if (area != null)
        {
            _txtAreaName.Text = area.Name;
            _numRegion.Value = Clamp(_numRegion, area.Region);
            _numAreaX.Value = Clamp(_numAreaX, (decimal)area.X);
            _numAreaY.Value = Clamp(_numAreaY, (decimal)area.Y);
            _numAreaZ.Value = Clamp(_numAreaZ, (decimal)area.Z);
            _numRadius.Value = Clamp(_numRadius, area.Radius);
        }

        _txtWalkbackFile.Text = training.WalkbackFile;
        _chkAttackWeakerFirst.Checked = training.AttackWeakerFirst;
        _chkDontFollowMobs.Checked = training.DontFollowMobs;
        _chkIgnorePillar.Checked = training.IgnoreDimensionPillar;
        _chkWalkAround.Checked = training.WalkAround;
        _chkReturnToCenter.Checked = training.ReturnToCenter;
        _chkCastBuffs.Checked = training.CastBuffs;
        _chkUseMount.Checked = training.UseMount;
        _chkUseSpeedDrug.Checked = training.UseSpeedDrug;
        _chkUseReverseScroll.Checked = training.UseReverseScroll;
        _chkBerserkFull.Checked = training.BerserkWhenFull;
        _chkBerserkRarity.Checked = training.BerserkOnMonsterRarity;
        _chkBerserkAmount.Checked = training.BerserkOnMonsterAmount;
        _numBerserkMin.Value = Clamp(_numBerserkMin, training.MinBerserkMonsterAmount);
        _chkBerserkAvoidance.Checked = training.BerserkAvoidance;
        _chkAssistantMode.Checked = training.AssistantModeEnabled;
        _chkAssistantCombat.Checked = training.AssistantCombatEnabled;
        _numFollowDist.Value = Clamp(_numFollowDist, training.FollowDistance);
        _numCombatRadius.Value = Clamp(_numCombatRadius, training.CombatRadius);

        var skills = s.Skills ??= new SkillConfig();
        _numImbueId.Value = Clamp(_numImbueId, skills.ImbueSkillId);
        _numTeleportId.Value = Clamp(_numTeleportId, skills.TeleportSkillId);
        _numResId.Value = Clamp(_numResId, skills.ResurrectionSkillId);
        _txtBuffSkills.Text = string.Join(", ", skills.BuffSkills ?? new List<uint>());
        _chkSkillsInOrder.Checked = skills.UseSkillsInOrder;
        _chkDefaultAttack.Checked = skills.UseDefaultAttack;
        _chkBuffBetween.Checked = skills.CastBuffsBetweenAttacks;
        _chkBuffWalkback.Checked = skills.CastBuffsDuringWalkBack;
        _chkBuffTowns.Checked = skills.CastBuffsInTowns;
        _chkUseTeleport.Checked = skills.UseTeleportSkill;
        _chkWarlockMode.Checked = skills.WarlockMode;
        _chkDoNotAttack.Checked = skills.DoNotAttack;
        _chkAcceptRes.Checked = skills.AcceptResurrection;
        _chkResParty.Checked = skills.ResurrectPartyMembers;
        _numResDelay.Value = Clamp(_numResDelay, skills.ResDelaySeconds ?? SkillConfig.DefaultResDelaySeconds);
        _numResRadius.Value = Clamp(_numResRadius, skills.ResRadius ?? SkillConfig.DefaultResRadius);
        _chkAutoMastery.Checked = skills.AutoLearnMastery;
        _chkMasteryStopped.Checked = skills.LearnMasteryWhenBotStopped;
        _numMasteryGap.Value = Clamp(_numMasteryGap, skills.MasteryGap);

        var prot = s.Protection ??= new ProtectionConfig();
        _chkUseHpPot.Checked = prot.UseHpPotions;
        _numHpPct.Value = Clamp(_numHpPct, prot.MinHpPotionPercent);
        _numHpLeft.Value = Clamp(_numHpLeft, prot.MinHpPotionsLeft);
        _chkUseMpPot.Checked = prot.UseMpPotions;
        _numMpPct.Value = Clamp(_numMpPct, prot.MinMpPotionPercent);
        _numMpLeft.Value = Clamp(_numMpLeft, prot.MinMpPotionsLeft);
        _chkUseVigorHp.Checked = prot.UseVigorHp;
        _numVigorHpPct.Value = Clamp(_numVigorHpPct, prot.MinPlayerHpVigorPercent);
        _chkUseVigorMp.Checked = prot.UseVigorMp;
        _numVigorMpPct.Value = Clamp(_numVigorMpPct, prot.MinPlayerMpVigorPercent);
        _chkUniversalPills.Checked = prot.UseUniversalPills;
        _chkAbnormalPot.Checked = prot.UseAbnormalStatePotion;
        _chkAutoHammer.Checked = prot.AutoRepairWeaponWithHammer;
        _chkCheckDead.Checked = prot.CheckDead;
        _numDeadTimeout.Value = Clamp(_numDeadTimeout, prot.DeadTimeoutSeconds);
        _chkCheckDurability.Checked = prot.CheckDurability;
        _chkCheckInvFull.Checked = prot.CheckInventoryFull;
        _chkCheckNoArrows.Checked = prot.CheckNoArrows;
        _chkCheckNoHp.Checked = prot.CheckNoHpPotions;
        _chkCheckNoMp.Checked = prot.CheckNoMpPotions;
        _chkCheckLevelUp.Checked = prot.CheckLevelUp;
        _chkStopOnTown.Checked = prot.StopBotOnReturnToTown;
        _chkShardFatigue.Checked = prot.CheckShardFatigue;
        _numShardFatigueMin.Value = Clamp(_numShardFatigueMin, prot.ShardFatigueMinToDc);
        _chkAutoStr.Checked = prot.AutoIncreaseStr;
        _numPtsStr.Value = Clamp(_numPtsStr, prot.PointsToStr);
        _chkAutoInt.Checked = prot.AutoIncreaseInt;
        _numPtsInt.Value = Clamp(_numPtsInt, prot.PointsToInt);
        _chkUsePetHp.Checked = prot.UsePetHp;
        _numPetHpPct.Value = Clamp(_numPetHpPct, prot.MinPetHpPercent);
        _chkUsePetHgp.Checked = prot.UsePetHgp;
        _numPetHgpPct.Value = Clamp(_numPetHgpPct, prot.MinPetHgpPercent);
        _chkAutoSummonPet.Checked = prot.AutoSummonAttackPet;
        _chkAutoRevivePet.Checked = prot.AutoReviveAttackPet;
        _chkPetInvFullTown.Checked = prot.ReturnOnFullPetInventory;

        var pickup = s.Pickup ??= new PickupConfig();
        _chkPickupGold.Checked = pickup.PickupGold;
        _chkPickupRare.Checked = pickup.PickupRareItems;
        _chkPickupBlue.Checked = pickup.PickupBlueItems;
        _chkPickupQuest.Checked = pickup.PickupQuestItems;
        _chkPickupEquips.Checked = pickup.PickupAnyEquips;
        _chkPickupAll.Checked = pickup.PickupEverything;
        _chkPickupBotting.Checked = pickup.PickupWhileBotting;
        _chkPickupAttacking.Checked = pickup.PickupWhileAttacking;
        _chkPickupBerserk.Checked = pickup.PickupInBerzerk;
        _chkJustMyItems.Checked = pickup.JustPickMyItems;
        _chkUseAbilityPet.Checked = pickup.UseAbilityPet;

        var town = s.Shopping ??= new TownConfig();
        _chkTownEnabled.Checked = town.Enabled;
        _chkRepairGear.Checked = town.RepairGear;
        _chkSellPetItems.Checked = town.SellPetItems;
        _chkStorePetItems.Checked = town.StorePetItems;

        var party = s.Party ??= new PartyConfig();
        _chkPartyAllowInv.Checked = party.AllowInvitations;
        _chkPartyAcceptAll.Checked = party.AcceptAll;
        _chkPartyAcceptList.Checked = party.AcceptFromListOnly;
        _chkPartyAcceptStopped.Checked = party.AcceptIfBotStopped;
        _chkPartyAcceptArea.Checked = party.AcceptOnlyAtTrainingPlace;
        _chkPartyInviteAll.Checked = party.InviteAll;
        _chkPartyInviteList.Checked = party.InviteFromListOnly;
        _chkPartyExpShare.Checked = party.ExpAutoShare;
        _chkPartyItemShare.Checked = party.ItemAutoShare;
        _chkPartyFollowMaster.Checked = party.AlwaysFollowPartyMaster;
        _chkPartyLeaveNoMaster.Checked = party.LeaveIfMasterNotPresent;
        _txtPartyMaster.Text = party.MasterCharacterName;
        _chkPartyListenMaster.Checked = party.ListenCommandsFromMaster;
        _chkPartyListenList.Checked = party.ListenCommandsOnlyFromList;
    }

    private void OnSaveClick(object sender, EventArgs e)
    {
        if (!TryParseSkillIds(_txtBuffSkills.Text, out var buffIds, out var badToken))
        {
            MessageBox.Show(
                this,
                $"Invalid buff skill ID '{badToken}'. Enter comma-separated unsigned integers.",
                "Invalid Skill IDs",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        var s = _config.Settings;
        var training = s.Training ??= new TrainingConfig();
        training.Areas ??= new List<TrainingAreaConfig>();
        if (!string.IsNullOrWhiteSpace(_txtAreaName.Text) || training.Areas.Count > 0)
        {
            if (training.Areas.Count == 0)
                training.Areas.Add(new TrainingAreaConfig { IsActive = true });

            var idx = Math.Clamp(training.Index, 0, training.Areas.Count - 1);
            training.Index = idx;
            var area = training.Areas[idx];
            area.Name = _txtAreaName.Text.Trim();
            area.Region = (ushort)_numRegion.Value;
            area.X = (float)_numAreaX.Value;
            area.Y = (float)_numAreaY.Value;
            area.Z = (float)_numAreaZ.Value;
            area.Radius = (int)_numRadius.Value;
            area.IsActive = true;
        }

        training.WalkbackFile = _txtWalkbackFile.Text.Trim();
        training.AttackWeakerFirst = _chkAttackWeakerFirst.Checked;
        training.DontFollowMobs = _chkDontFollowMobs.Checked;
        training.IgnoreDimensionPillar = _chkIgnorePillar.Checked;
        training.WalkAround = _chkWalkAround.Checked;
        training.ReturnToCenter = _chkReturnToCenter.Checked;
        training.CastBuffs = _chkCastBuffs.Checked;
        training.UseMount = _chkUseMount.Checked;
        training.UseSpeedDrug = _chkUseSpeedDrug.Checked;
        training.UseReverseScroll = _chkUseReverseScroll.Checked;
        training.BerserkWhenFull = _chkBerserkFull.Checked;
        training.BerserkOnMonsterRarity = _chkBerserkRarity.Checked;
        training.BerserkOnMonsterAmount = _chkBerserkAmount.Checked;
        training.MinBerserkMonsterAmount = (byte)Math.Min(255, (int)_numBerserkMin.Value);
        training.BerserkAvoidance = _chkBerserkAvoidance.Checked;
        training.AssistantModeEnabled = _chkAssistantMode.Checked;
        training.AssistantCombatEnabled = _chkAssistantCombat.Checked;
        training.FollowDistance = (int)_numFollowDist.Value;
        training.CombatRadius = (int)_numCombatRadius.Value;

        var skills = s.Skills ??= new SkillConfig();
        skills.ImbueSkillId = (uint)_numImbueId.Value;
        skills.TeleportSkillId = (uint)_numTeleportId.Value;
        skills.ResurrectionSkillId = (uint)_numResId.Value;
        skills.BuffSkills = buffIds;
        skills.UseSkillsInOrder = _chkSkillsInOrder.Checked;
        skills.UseDefaultAttack = _chkDefaultAttack.Checked;
        skills.CastBuffsBetweenAttacks = _chkBuffBetween.Checked;
        skills.CastBuffsDuringWalkBack = _chkBuffWalkback.Checked;
        skills.CastBuffsInTowns = _chkBuffTowns.Checked;
        skills.UseTeleportSkill = _chkUseTeleport.Checked;
        skills.WarlockMode = _chkWarlockMode.Checked;
        skills.DoNotAttack = _chkDoNotAttack.Checked;
        skills.AcceptResurrection = _chkAcceptRes.Checked;
        skills.ResurrectPartyMembers = _chkResParty.Checked;
        skills.ResDelaySeconds = (ushort)_numResDelay.Value;
        skills.ResRadius = (ushort)_numResRadius.Value;
        skills.AutoLearnMastery = _chkAutoMastery.Checked;
        skills.LearnMasteryWhenBotStopped = _chkMasteryStopped.Checked;
        skills.MasteryGap = (int)_numMasteryGap.Value;

        var prot = s.Protection ??= new ProtectionConfig();
        prot.UseHpPotions = _chkUseHpPot.Checked;
        prot.MinHpPotionPercent = (int)_numHpPct.Value;
        prot.MinHpPotionsLeft = (int)_numHpLeft.Value;
        prot.UseMpPotions = _chkUseMpPot.Checked;
        prot.MinMpPotionPercent = (int)_numMpPct.Value;
        prot.MinMpPotionsLeft = (int)_numMpLeft.Value;
        prot.UseVigorHp = _chkUseVigorHp.Checked;
        prot.MinPlayerHpVigorPercent = (int)_numVigorHpPct.Value;
        prot.UseVigorMp = _chkUseVigorMp.Checked;
        prot.MinPlayerMpVigorPercent = (int)_numVigorMpPct.Value;
        prot.UseUniversalPills = _chkUniversalPills.Checked;
        prot.UseAbnormalStatePotion = _chkAbnormalPot.Checked;
        prot.AutoRepairWeaponWithHammer = _chkAutoHammer.Checked;
        prot.CheckDead = _chkCheckDead.Checked;
        prot.DeadTimeoutSeconds = (int)_numDeadTimeout.Value;
        prot.CheckDurability = _chkCheckDurability.Checked;
        prot.CheckInventoryFull = _chkCheckInvFull.Checked;
        prot.CheckNoArrows = _chkCheckNoArrows.Checked;
        prot.CheckNoHpPotions = _chkCheckNoHp.Checked;
        prot.CheckNoMpPotions = _chkCheckNoMp.Checked;
        prot.CheckLevelUp = _chkCheckLevelUp.Checked;
        prot.StopBotOnReturnToTown = _chkStopOnTown.Checked;
        prot.CheckShardFatigue = _chkShardFatigue.Checked;
        prot.ShardFatigueMinToDc = (int)_numShardFatigueMin.Value;
        prot.AutoIncreaseStr = _chkAutoStr.Checked;
        prot.PointsToStr = (int)_numPtsStr.Value;
        prot.AutoIncreaseInt = _chkAutoInt.Checked;
        prot.PointsToInt = (int)_numPtsInt.Value;
        prot.UsePetHp = _chkUsePetHp.Checked;
        prot.MinPetHpPercent = (int)_numPetHpPct.Value;
        prot.UsePetHgp = _chkUsePetHgp.Checked;
        prot.MinPetHgpPercent = (int)_numPetHgpPct.Value;
        prot.AutoSummonAttackPet = _chkAutoSummonPet.Checked;
        prot.AutoReviveAttackPet = _chkAutoRevivePet.Checked;
        prot.ReturnOnFullPetInventory = _chkPetInvFullTown.Checked;

        var pickup = s.Pickup ??= new PickupConfig();
        pickup.PickupGold = _chkPickupGold.Checked;
        pickup.PickupRareItems = _chkPickupRare.Checked;
        pickup.PickupBlueItems = _chkPickupBlue.Checked;
        pickup.PickupQuestItems = _chkPickupQuest.Checked;
        pickup.PickupAnyEquips = _chkPickupEquips.Checked;
        pickup.PickupEverything = _chkPickupAll.Checked;
        pickup.PickupWhileBotting = _chkPickupBotting.Checked;
        pickup.PickupWhileAttacking = _chkPickupAttacking.Checked;
        pickup.PickupInBerzerk = _chkPickupBerserk.Checked;
        pickup.JustPickMyItems = _chkJustMyItems.Checked;
        pickup.UseAbilityPet = _chkUseAbilityPet.Checked;

        var town = s.Shopping ??= new TownConfig();
        town.Enabled = _chkTownEnabled.Checked;
        town.RepairGear = _chkRepairGear.Checked;
        town.SellPetItems = _chkSellPetItems.Checked;
        town.StorePetItems = _chkStorePetItems.Checked;

        var party = s.Party ??= new PartyConfig();
        party.AllowInvitations = _chkPartyAllowInv.Checked;
        party.AcceptAll = _chkPartyAcceptAll.Checked;
        party.AcceptFromListOnly = _chkPartyAcceptList.Checked;
        party.AcceptIfBotStopped = _chkPartyAcceptStopped.Checked;
        party.AcceptOnlyAtTrainingPlace = _chkPartyAcceptArea.Checked;
        party.InviteAll = _chkPartyInviteAll.Checked;
        party.InviteFromListOnly = _chkPartyInviteList.Checked;
        party.ExpAutoShare = _chkPartyExpShare.Checked;
        party.ItemAutoShare = _chkPartyItemShare.Checked;
        party.AlwaysFollowPartyMaster = _chkPartyFollowMaster.Checked;
        party.LeaveIfMasterNotPresent = _chkPartyLeaveNoMaster.Checked;
        party.MasterCharacterName = _txtPartyMaster.Text.Trim();
        party.ListenCommandsFromMaster = _chkPartyListenMaster.Checked;
        party.ListenCommandsOnlyFromList = _chkPartyListenList.Checked;

        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnDrawTabItem(object sender, DrawItemEventArgs e)
    {
        var palette = UiThemeManager.Current;
        var selected = e.Index == _tabs.SelectedIndex;
        var bg = selected ? palette.PrimaryAccent : palette.Surface;
        var fg = selected ? Color.White : palette.TextPrimary;

        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.Bounds);
        TextRenderer.DrawText(
            e.Graphics,
            _tabs.TabPages[e.Index].Text,
            Font,
            e.Bounds,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
        );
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
        _lblHeader.BackColor = palette.AppBackground;
        _lblHeader.ForeColor = palette.TextSecondary;

        ApplyRecursive(this, palette);

        _btnSave.BackColor = palette.PrimaryAccent;
        _btnSave.ForeColor = Color.White;
        _btnCancel.BackColor = palette.Surface;
        _btnCancel.ForeColor = palette.TextPrimary;
        _btnCancel.FlatAppearance.BorderColor = palette.Border;

        _tabs.Invalidate();
        Invalidate(true);
    }

    private static void ApplyRecursive(Control parent, UiPalette palette)
    {
        foreach (Control c in parent.Controls)
        {
            if (Equals(c.Tag, "private"))
                continue;

            if (c is TabPage tp)
            {
                tp.BackColor = palette.ContentBackground;
                tp.ForeColor = palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.Panel panel)
            {
                panel.BackColor = palette.ContentBackground;
                panel.ForeColor = palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.TextBox tb)
            {
                tb.BackColor = palette.Surface;
                tb.ForeColor = palette.TextPrimary;
                tb.BorderStyle = BorderStyle.FixedSingle;
            }
            else if (c is System.Windows.Forms.NumericUpDown num)
            {
                num.BackColor = palette.Surface;
                num.ForeColor = palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.Label lbl)
            {
                lbl.BackColor = Color.Transparent;
                lbl.ForeColor = Equals(lbl.Tag, "heading") ? palette.PrimaryAccent : palette.TextPrimary;
            }
            else if (c is System.Windows.Forms.CheckBox chk)
            {
                chk.BackColor = Color.Transparent;
                chk.ForeColor = palette.TextPrimary;
            }

            if (c.HasChildren)
                ApplyRecursive(c, palette);
        }
    }

    private static TabPage CreateTabPage(string title) => new(title) { AutoScroll = true, Padding = new Padding(8) };

    private static System.Windows.Forms.Panel CreateColumnPanel(TabPage page, int x, int y, int width, int height)
    {
        var panel = new System.Windows.Forms.Panel { Bounds = new Rectangle(x, y, width, height) };
        page.Controls.Add(panel);
        return panel;
    }

    private static void AddSectionLabel(Control parent, string text, int y)
    {
        parent.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = text,
                Tag = "heading",
                Font = UiDesignTokens.GetFont(UiFontRole.BodyBold),
                Bounds = new Rectangle(0, y, parent.Width - 4, 20),
            }
        );
    }

    private static void AddField(Control parent, string label, Control input, int y, int inputWidth = 174)
    {
        parent.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = label,
                Bounds = new Rectangle(0, y + 2, 150, 20),
                TextAlign = ContentAlignment.MiddleLeft,
            }
        );
        input.Bounds = new Rectangle(156, y, inputWidth, 24);
        parent.Controls.Add(input);
    }

    private static void AddCheck(Control parent, System.Windows.Forms.CheckBox chk, string text, int y, int w = 320)
    {
        AddCheckAt(parent, chk, text, 0, y, w);
    }

    private static void AddCheckAt(
        Control parent,
        System.Windows.Forms.CheckBox chk,
        string text,
        int x,
        int y,
        int width
    )
    {
        chk.Text = text;
        chk.Bounds = new Rectangle(x, y, width, 22);
        parent.Controls.Add(chk);
    }

    private static System.Windows.Forms.NumericUpDown CreateNum(decimal min, decimal max)
    {
        var num = new System.Windows.Forms.NumericUpDown();
        num.Minimum = min;
        num.Maximum = max;
        num.DecimalPlaces = 0;
        return num;
    }

    private static System.Windows.Forms.NumericUpDown CreateDecimalNum(decimal min, decimal max)
    {
        var num = new System.Windows.Forms.NumericUpDown();
        num.Minimum = min;
        num.Maximum = max;
        num.DecimalPlaces = 2;
        num.Increment = 1m;
        return num;
    }

    private static decimal Clamp(System.Windows.Forms.NumericUpDown control, decimal value)
    {
        return Math.Min(control.Maximum, Math.Max(control.Minimum, value));
    }

    private static bool TryParseSkillIds(string text, out List<uint> ids, out string badToken)
    {
        ids = new List<uint>();
        badToken = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var tokens = text.Split(new[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            if (!uint.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            {
                badToken = token;
                return false;
            }

            if (!ids.Contains(id))
                ids.Add(id);
        }

        return true;
    }
}

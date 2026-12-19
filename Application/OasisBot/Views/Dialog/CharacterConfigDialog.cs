using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

/// <summary>
/// Tabbed editor bound directly to a character's isolated <see cref="CharacterConfiguration" />
/// reusing OasisBot's existing PlayerConfigProfile models.
/// </summary>
public sealed partial class CharacterConfigDialog : UIWindow
{
    private readonly CharacterProfile _profile;
    private readonly CharacterConfiguration _config;
    private readonly System.Windows.Forms.Panel _contentPanel = new() { Tag = "shell" };
    private readonly System.Windows.Forms.TabControl _tabs = new();
    private readonly System.Windows.Forms.Button _btnSave = new();
    private readonly System.Windows.Forms.Button _btnCancel = new();
    private readonly System.Windows.Forms.Label _lblHeader = new();

    // Training controls
    private readonly System.Windows.Forms.TextBox _txtAreaName = new();
    private readonly NumUpDown _numRegion = CreateNum(0, 65535);
    private readonly NumUpDown _numAreaX = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numAreaY = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numAreaZ = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numRadius = CreateNum(5, 300);
    private readonly System.Windows.Forms.TextBox _txtWalkbackFile = new();
    private readonly SDUI.Controls.CheckBox _chkAttackWeakerFirst = new();
    private readonly SDUI.Controls.CheckBox _chkDontFollowMobs = new();
    private readonly SDUI.Controls.CheckBox _chkIgnorePillar = new();
    private readonly SDUI.Controls.CheckBox _chkWalkAround = new();
    private readonly SDUI.Controls.CheckBox _chkReturnToCenter = new();
    private readonly SDUI.Controls.CheckBox _chkCastBuffs = new();
    private readonly SDUI.Controls.CheckBox _chkUseMount = new();
    private readonly SDUI.Controls.CheckBox _chkUseSpeedDrug = new();
    private readonly SDUI.Controls.CheckBox _chkUseReverseScroll = new();
    private readonly SDUI.Controls.CheckBox _chkBerserkFull = new();
    private readonly SDUI.Controls.CheckBox _chkBerserkRarity = new();
    private readonly SDUI.Controls.CheckBox _chkBerserkAmount = new();
    private readonly NumUpDown _numBerserkMin = CreateNum(1, 50);
    private readonly SDUI.Controls.CheckBox _chkBerserkAvoidance = new();
    private readonly SDUI.Controls.CheckBox _chkAssistantMode = new();
    private readonly SDUI.Controls.CheckBox _chkAssistantCombat = new();
    private readonly NumUpDown _numFollowDist = CreateNum(1, 100);
    private readonly NumUpDown _numCombatRadius = CreateNum(1, 150);

    // Skills controls
    private readonly NumUpDown _numImbueId = CreateNum(0, int.MaxValue);
    private readonly NumUpDown _numTeleportId = CreateNum(0, int.MaxValue);
    private readonly NumUpDown _numResId = CreateNum(0, int.MaxValue);
    private readonly System.Windows.Forms.TextBox _txtBuffSkills = new();
    private readonly SDUI.Controls.CheckBox _chkSkillsInOrder = new();
    private readonly SDUI.Controls.CheckBox _chkDefaultAttack = new();
    private readonly SDUI.Controls.CheckBox _chkBuffBetween = new();
    private readonly SDUI.Controls.CheckBox _chkBuffWalkback = new();
    private readonly SDUI.Controls.CheckBox _chkBuffTowns = new();
    private readonly SDUI.Controls.CheckBox _chkUseTeleport = new();
    private readonly SDUI.Controls.CheckBox _chkWarlockMode = new();
    private readonly SDUI.Controls.CheckBox _chkDoNotAttack = new();
    private readonly SDUI.Controls.CheckBox _chkAcceptRes = new();
    private readonly SDUI.Controls.CheckBox _chkResParty = new();
    private readonly NumUpDown _numResDelay = CreateNum(0, 65535);
    private readonly NumUpDown _numResRadius = CreateNum(0, 65535);
    private readonly SDUI.Controls.CheckBox _chkAutoMastery = new();
    private readonly SDUI.Controls.CheckBox _chkMasteryStopped = new();
    private readonly NumUpDown _numMasteryGap = CreateNum(0, 99);
    private readonly System.Windows.Forms.TextBox _txtSelectedMastery = new();
    private readonly SDUI.Controls.CheckBox _chkShowAttacks = new();
    private readonly SDUI.Controls.CheckBox _chkShowBuffs = new();
    private readonly SDUI.Controls.CheckBox _chkHideLowerLevelSkills = new();

    // Protection controls
    private readonly SDUI.Controls.CheckBox _chkUseHpPot = new();
    private readonly NumUpDown _numHpPct = CreateNum(1, 100);
    private readonly NumUpDown _numHpLeft = CreateNum(0, 1000);
    private readonly SDUI.Controls.CheckBox _chkUseMpPot = new();
    private readonly NumUpDown _numMpPct = CreateNum(1, 100);
    private readonly NumUpDown _numMpLeft = CreateNum(0, 1000);
    private readonly SDUI.Controls.CheckBox _chkUseVigorHp = new();
    private readonly NumUpDown _numVigorHpPct = CreateNum(1, 100);
    private readonly SDUI.Controls.CheckBox _chkUseVigorMp = new();
    private readonly NumUpDown _numVigorMpPct = CreateNum(1, 100);
    private readonly SDUI.Controls.CheckBox _chkUniversalPills = new();
    private readonly SDUI.Controls.CheckBox _chkAbnormalPot = new();
    private readonly SDUI.Controls.CheckBox _chkUseSkillHp = new();
    private readonly NumUpDown _numSkillHpPct = CreateNum(1, 100);
    private readonly NumUpDown _numHpSkillId = CreateNum(0, int.MaxValue);
    private readonly SDUI.Controls.CheckBox _chkUseSkillMp = new();
    private readonly NumUpDown _numSkillMpPct = CreateNum(1, 100);
    private readonly NumUpDown _numMpSkillId = CreateNum(0, int.MaxValue);
    private readonly SDUI.Controls.CheckBox _chkUseBadStatusSkill = new();
    private readonly NumUpDown _numBadStatusSkillId = CreateNum(0, int.MaxValue);
    private readonly SDUI.Controls.CheckBox _chkIncreaseWhenStopped = new();
    private readonly SDUI.Controls.CheckBox _chkAutoHammer = new();
    private readonly SDUI.Controls.CheckBox _chkCheckDead = new();
    private readonly NumUpDown _numDeadTimeout = CreateNum(0, 3600);
    private readonly SDUI.Controls.CheckBox _chkCheckDurability = new();
    private readonly SDUI.Controls.CheckBox _chkCheckInvFull = new();
    private readonly SDUI.Controls.CheckBox _chkCheckNoArrows = new();
    private readonly SDUI.Controls.CheckBox _chkCheckNoHp = new();
    private readonly SDUI.Controls.CheckBox _chkCheckNoMp = new();
    private readonly SDUI.Controls.CheckBox _chkCheckLevelUp = new();
    private readonly SDUI.Controls.CheckBox _chkStopOnTown = new();
    private readonly SDUI.Controls.CheckBox _chkShardFatigue = new();
    private readonly NumUpDown _numShardFatigueMin = CreateNum(0, 1000);
    private readonly SDUI.Controls.CheckBox _chkAutoStr = new();
    private readonly NumUpDown _numPtsStr = CreateNum(0, 999);
    private readonly SDUI.Controls.CheckBox _chkAutoInt = new();
    private readonly NumUpDown _numPtsInt = CreateNum(0, 999);
    private readonly SDUI.Controls.CheckBox _chkUsePetHp = new();
    private readonly NumUpDown _numPetHpPct = CreateNum(1, 100);
    private readonly SDUI.Controls.CheckBox _chkUsePetHgp = new();
    private readonly NumUpDown _numPetHgpPct = CreateNum(1, 100);
    private readonly SDUI.Controls.CheckBox _chkAutoSummonPet = new();
    private readonly SDUI.Controls.CheckBox _chkAutoRevivePet = new();
    private readonly SDUI.Controls.CheckBox _chkPetInvFullTown = new();

    // Pickup controls
    private readonly SDUI.Controls.CheckBox _chkPickupGold = new();
    private readonly SDUI.Controls.CheckBox _chkPickupRare = new();
    private readonly SDUI.Controls.CheckBox _chkPickupBlue = new();
    private readonly SDUI.Controls.CheckBox _chkPickupQuest = new();
    private readonly SDUI.Controls.CheckBox _chkPickupEquips = new();
    private readonly SDUI.Controls.CheckBox _chkPickupAll = new();
    private readonly SDUI.Controls.CheckBox _chkPickupBotting = new();
    private readonly SDUI.Controls.CheckBox _chkPickupAttacking = new();
    private readonly SDUI.Controls.CheckBox _chkPickupBerserk = new();
    private readonly SDUI.Controls.CheckBox _chkJustMyItems = new();
    private readonly SDUI.Controls.CheckBox _chkUseAbilityPet = new();

    // Town & Party controls
    private readonly SDUI.Controls.CheckBox _chkTownEnabled = new();
    private readonly SDUI.Controls.CheckBox _chkRepairGear = new();
    private readonly SDUI.Controls.CheckBox _chkSellPetItems = new();
    private readonly SDUI.Controls.CheckBox _chkStorePetItems = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAllowInv = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAcceptAll = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAcceptList = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAcceptStopped = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAcceptArea = new();
    private readonly SDUI.Controls.CheckBox _chkPartyInviteAll = new();
    private readonly SDUI.Controls.CheckBox _chkPartyInviteList = new();
    private readonly SDUI.Controls.CheckBox _chkPartyExpShare = new();
    private readonly SDUI.Controls.CheckBox _chkPartyItemShare = new();
    private readonly SDUI.Controls.CheckBox _chkPartyFollowMaster = new();
    private readonly SDUI.Controls.CheckBox _chkPartyLeaveNoMaster = new();
    private readonly System.Windows.Forms.TextBox _txtPartyMaster = new();
    private readonly SDUI.Controls.CheckBox _chkPartyListenMaster = new();
    private readonly SDUI.Controls.CheckBox _chkPartyListenList = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAutoJoinName = new();
    private readonly System.Windows.Forms.TextBox _txtPartyAutoJoinName = new();
    private readonly SDUI.Controls.CheckBox _chkPartyAutoJoinTitle = new();
    private readonly System.Windows.Forms.TextBox _txtPartyAutoJoinTitle = new();
    private readonly SDUI.Controls.ComboBox _comboMatchPurpose = new();
    private readonly System.Windows.Forms.TextBox _txtMatchTitle = new();
    private readonly SDUI.Controls.CheckBox _chkMatchAutoReform = new();
    private readonly SDUI.Controls.CheckBox _chkMatchAutoAccept = new();
    private readonly NumUpDown _numMatchLvlFrom = CreateNum(1, 140);
    private readonly NumUpDown _numMatchLvlTo = CreateNum(1, 140);
    private readonly System.Windows.Forms.TextBox _txtAutoPartyList = new();
    private readonly System.Windows.Forms.TextBox _txtCommandAllowedList = new();
    private readonly System.Windows.Forms.TextBox _txtSellList = new();
    private readonly System.Windows.Forms.TextBox _txtStoreList = new();
    private readonly System.Windows.Forms.TextBox _txtPickupList = new();

    // Lure & Trade controls
    private readonly System.Windows.Forms.TextBox _txtLureScriptPath = new();
    private readonly System.Windows.Forms.TextBox _txtLureWalkback = new();
    private readonly SDUI.Controls.CheckBox _chkLureUseScript = new();
    private readonly SDUI.Controls.CheckBox _chkLureWalkRandom = new();
    private readonly SDUI.Controls.CheckBox _chkLureStayCenter = new();
    private readonly SDUI.Controls.CheckBox _chkLureStayCenterN = new();
    private readonly NumUpDown _numLureStaySec = CreateNum(0, 3600);
    private readonly SDUI.Controls.CheckBox _chkLureSpeedDrug = new();
    private readonly SDUI.Controls.CheckBox _chkLureHowling = new();
    private readonly SDUI.Controls.CheckBox _chkLureNoHowlingCenter = new();
    private readonly SDUI.Controls.CheckBox _chkLureNormalAtk = new();
    private readonly SDUI.Controls.CheckBox _chkLureAtkSkills = new();
    private readonly SDUI.Controls.CheckBox _chkLureStopDead = new();
    private readonly NumUpDown _numLureDeadCount = CreateNum(1, 8);
    private readonly SDUI.Controls.CheckBox _chkLureStopParty = new();
    private readonly NumUpDown _numLurePartyCount = CreateNum(1, 8);
    private readonly SDUI.Controls.CheckBox _chkLureStopMonster = new();
    private readonly NumUpDown _numLureMonsterCount = CreateNum(1, 100);
    private readonly SDUI.Controls.ComboBox _comboLureMonsterType = new();
    private readonly SDUI.Controls.CheckBox _chkLureStopSpot = new();
    private readonly NumUpDown _numLureSpotCount = CreateNum(1, 8);
    private readonly System.Windows.Forms.TextBox _txtTradeTracePlayer = new();
    private readonly SDUI.Controls.CheckBox _chkTradeTrace = new();
    private readonly SDUI.Controls.CheckBox _chkTradeMount = new();
    private readonly SDUI.Controls.CheckBox _chkTradeUseRoutes = new();
    private readonly SDUI.Controls.CheckBox _chkTradeTownScript = new();
    private readonly SDUI.Controls.CheckBox _chkTradeWaitHunter = new();
    private readonly SDUI.Controls.CheckBox _chkTradeAtkThiefPlayers = new();
    private readonly SDUI.Controls.CheckBox _chkTradeAtkThiefNpcs = new();
    private readonly SDUI.Controls.CheckBox _chkTradeCastBuffs = new();
    private readonly SDUI.Controls.CheckBox _chkTradeCounterAtk = new();
    private readonly SDUI.Controls.CheckBox _chkTradeProtectTransport = new();
    private readonly SDUI.Controls.CheckBox _chkTradeBuyGoods = new();
    private readonly SDUI.Controls.CheckBox _chkTradeSellGoods = new();
    private readonly NumUpDown _numTradeBuyQty = CreateNum(0, 10000);
    private readonly NumUpDown _numTradeMaxDist = CreateNum(1, 500);
    private readonly System.Windows.Forms.TextBox _txtTradeRoutes = new();

    // Inventory, Avoidance, Commands, Quests & Misc controls
    private readonly SDUI.Controls.CheckBox _chkInvAutoSort = new();
    private readonly System.Windows.Forms.TextBox _txtInvTrainItems = new();
    private readonly System.Windows.Forms.TextBox _txtInvAutoUse = new();
    private readonly System.Windows.Forms.TextBox _txtAvoidMonsters = new();
    private readonly System.Windows.Forms.TextBox _txtPreferMonsters = new();
    private readonly System.Windows.Forms.TextBox _txtBerserkMonsters = new();
    private readonly System.Windows.Forms.TextBox _txtCmdYes = new();
    private readonly System.Windows.Forms.TextBox _txtCmdNo = new();
    private readonly System.Windows.Forms.TextBox _txtCmdRush = new();
    private readonly System.Windows.Forms.TextBox _txtCmdGreeting = new();
    private readonly System.Windows.Forms.TextBox _txtCmdSmile = new();
    private readonly System.Windows.Forms.TextBox _txtTrackedQuests = new();
    private readonly SDUI.Controls.CheckBox _chkAutoSelectUnique = new();
    private readonly SDUI.Controls.CheckBox _chkEnableCmdCenter = new();
    private readonly System.Windows.Forms.TextBox _txtLastWhisper = new();

    // Alarms & Statistics controls
    private readonly SDUI.Controls.CheckBox _chkAlarmUnique = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmUnique = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmTiger = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmTiger = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmCerb = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmCerb = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmIvy = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmIvy = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmUruchi = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmUruchi = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmIsy = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmIsy = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmYarkan = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmYarkan = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmShaitan = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmShaitan = new();
    private readonly SDUI.Controls.CheckBox _chkAlarmGeneral = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmGeneral = new();
    private readonly System.Windows.Forms.TextBox _txtAlarmRegex = new();

    private readonly SDUI.Controls.CheckBox _chkStatSpHour = new();
    private readonly SDUI.Controls.CheckBox _chkStatItemsHour = new();
    private readonly SDUI.Controls.CheckBox _chkStatKillsHour = new();
    private readonly SDUI.Controls.CheckBox _chkStatGoldHour = new();
    private readonly SDUI.Controls.CheckBox _chkStatExpHour = new();
    private readonly SDUI.Controls.CheckBox _chkStatSp = new();
    private readonly SDUI.Controls.CheckBox _chkStatItems = new();
    private readonly SDUI.Controls.CheckBox _chkStatLvl = new();
    private readonly SDUI.Controls.CheckBox _chkStatKills = new();
    private readonly SDUI.Controls.CheckBox _chkStatGold = new();
    private readonly SDUI.Controls.CheckBox _chkStatExp = new();
    private readonly SDUI.Controls.CheckBox _chkStatDeaths = new();
    private readonly SDUI.Controls.CheckBox _chkStatTime = new();

    public CharacterConfiguration ResultConfiguration => _config.DeepClone();

    private bool _isDirty;
    private bool _suppressDirty;
    private bool _trackingReady;
    private string _headerBaseText = string.Empty;

    public CharacterConfigDialog(
        CharacterProfile profile,
        CharacterConfiguration configuration,
        Func<Task<IpcLiveGameDataPayload>> liveDataProvider = null
    )
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(configuration);

        _profile = profile.Clone();
        _config = configuration.DeepClone();
        _config.Settings ??= new();
        _liveDataProvider = liveDataProvider;

        ControlBox = false;
        ShowTitle = true;
        Movable = true;
        MinimizeBox = true;
        MaximizeBox = true;
        DwmMargin = 0;
        Text = $"Configure - {_profile.CharacterName} ({_profile.ServerName})";
        StartPosition = FormStartPosition.CenterParent;
        var titleHeight = Padding.Top > 0 ? Padding.Top : 32;
        ClientSize = new Size(960, 660 + titleHeight);
        MinimumSize = new Size(860, 600 + titleHeight);

        BuildLayout();
        LoadFromConfig();
        HookDirtyTracking();

        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) => UiThemeManager.ThemeChanged -= OnThemeChanged;
    }

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        ApplyTheme();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // Anything other than an explicit Save (Cancel, Escape, Alt+F4) discards edits — ask first
        // so saved and unsaved states are never confused.
        if (!e.Cancel && DialogResult != DialogResult.OK && e.CloseReason == CloseReason.UserClosing && _isDirty)
        {
            var answer = MessageBox.Show(
                this,
                "Discard unsaved configuration changes?",
                "Unsaved Changes",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2
            );
            if (answer != DialogResult.Yes)
            {
                e.Cancel = true;
                DialogResult = DialogResult.None;
            }
        }

        base.OnFormClosing(e);
    }

    /// <summary>
    /// Subscribes change notifications on every input control so Cancel can distinguish a truly
    /// untouched form from one with edits. Hooked after LoadFromConfig so initial population is
    /// never reported as dirty.
    /// </summary>
    private void HookDirtyTracking()
    {
        HookDirtyTracking(_contentPanel);

        // View-selector combos (rarity, route list, live pickers) are intentionally not hooked;
        // only the two combos that store their selection in the configuration are.
        _comboMatchPurpose.SelectedIndexChanged += (_, _) => MarkDirty();
        _comboLureMonsterType.SelectedIndexChanged += (_, _) => MarkDirty();

        // Enables dirty reporting only after the initial population, so load-time selection
        // events (route list combo) never mark the form as edited.
        _trackingReady = true;
    }

    private void HookDirtyTracking(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            switch (control)
            {
                case System.Windows.Forms.TextBox textBox:
                    textBox.TextChanged += (_, _) => MarkDirty();
                    break;
                case SDUI.Controls.CheckBox checkBox:
                    checkBox.CheckedChanged += (_, _) => MarkDirty();
                    break;
                case NumUpDown numeric:
                    numeric.ValueChanged += (_, _) => MarkDirty();
                    break;
            }

            if (control.HasChildren)
                HookDirtyTracking(control);
        }
    }

    private void MarkDirty()
    {
        if (!_trackingReady || _suppressDirty || _isDirty)
            return;

        _isDirty = true;
        _lblHeader.Text = _headerBaseText + "  |  Unsaved changes";
    }

    private void SetSuppressed(System.Action action)
    {
        _suppressDirty = true;
        try
        {
            action();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void BuildLayout()
    {
        const int bodyWidth = 960;
        const int bodyHeight = 660;

        _contentPanel.Dock = DockStyle.Fill;
        Controls.Add(_contentPanel);

        _headerBaseText =
            $"Isolated Profile: {_profile.CharacterName}  |  Server: {_profile.ServerName}  |  "
            + $"OasisBot Profile: {_profile.ProfileName}  |  ID: {_profile.Id}";
        _lblHeader.Text = _headerBaseText;
        _lblHeader.Font = UiDesignTokens.GetFont(UiFontRole.Secondary);
        _lblHeader.Bounds = new Rectangle(16, 10, bodyWidth - 32, 20);
        _lblHeader.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _contentPanel.Controls.Add(_lblHeader);

        BuildLiveDataBar();

        _tabs.Bounds = new Rectangle(16, 68, bodyWidth - 32, bodyHeight - 126);
        _tabs.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
        _tabs.SizeMode = TabSizeMode.Fixed;
        _tabs.ItemSize = new Size(88, 28);
        _tabs.DrawItem += OnDrawTabItem;

        _tabs.TabPages.Add(BuildSelectedBotbaseTab());
        _tabs.TabPages.Add(CreateGroupedTab("Skills", BuildSkillsTab(), BuildSkillMatrixTab()));
        _tabs.TabPages.Add(BuildProtectionTab());
        _tabs.TabPages.Add(CreateGroupedTab("Party", BuildTownPartyTab(), BuildTownBuffsTab()));
        _tabs.TabPages.Add(BuildInventoryMiscTab());
        _tabs.TabPages.Add(BuildPickupTab());
        _tabs.TabPages.Add(BuildMapTab());
        _tabs.TabPages.Add(BuildAlarmsStatsTab());
        _tabs.TabPages.Add(BuildChatTab());
        _contentPanel.Controls.Add(_tabs);

        _btnSave.Text = "Save Character Config";
        _btnSave.Bounds = new Rectangle(bodyWidth - 270, bodyHeight - 46, 158, 32);
        _btnSave.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnSave.FlatStyle = FlatStyle.Flat;
        _btnSave.FlatAppearance.BorderSize = 0;
        _btnSave.Tag = "private";
        _btnSave.Click += OnSaveClick;

        _btnCancel.Text = "Cancel";
        _btnCancel.Bounds = new Rectangle(bodyWidth - 104, bodyHeight - 46, 88, 32);
        _btnCancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        _btnCancel.FlatStyle = FlatStyle.Flat;
        _btnCancel.FlatAppearance.BorderSize = 1;
        _btnCancel.DialogResult = DialogResult.Cancel;
        _btnCancel.Tag = "private";

        _contentPanel.Controls.Add(_btnSave);
        _contentPanel.Controls.Add(_btnCancel);
        CancelButton = _btnCancel;
    }

    private TabPage BuildSelectedBotbaseTab()
    {
        var botbaseName = (_profile.BotbaseName ?? string.Empty).Trim();
        if (IsBotbase(botbaseName, "RSBot.Training", "Training"))
            return CreateGroupedTab("Training", BuildTrainingTab(), BuildTrainingAreasTab());

        if (IsBotbase(botbaseName, "RSBot.Lure", "Lure"))
            return CreateGroupedTab("Lure", BuildLureSettingsTab(), BuildLureAreaTab());

        if (IsBotbase(botbaseName, "RSBot.Trade", "Trade"))
            return CreateGroupedTab("Trade", BuildTradeSettingsTab(), BuildTradeRoutesTab());

        if (IsBotbase(botbaseName, "RSBot.Alchemy", "Alchemy"))
            return BuildAlchemyTab();

        return BuildInfoTab(
            string.IsNullOrWhiteSpace(botbaseName) ? "Botbase" : botbaseName,
            $"No character configuration editor is available for botbase '{botbaseName}'."
        );
    }

    private static bool IsBotbase(string value, string fullName, string shortName) =>
        value.Equals(fullName, StringComparison.OrdinalIgnoreCase)
        || value.Equals(shortName, StringComparison.OrdinalIgnoreCase);

    private TabPage CreateGroupedTab(string title, params TabPage[] sections)
    {
        var page = CreateTabPage(title);
        var nestedTabs = new System.Windows.Forms.TabControl
        {
            Dock = DockStyle.Fill,
            DrawMode = TabDrawMode.OwnerDrawFixed,
            ItemSize = new Size(112, 28),
            Padding = new Point(8, 4),
            SizeMode = TabSizeMode.Fixed,
        };
        nestedTabs.DrawItem += OnDrawTabItem;
        foreach (var section in sections)
            nestedTabs.TabPages.Add(section);

        page.Controls.Add(nestedTabs);
        return page;
    }

    private TabPage BuildMapTab()
    {
        var page = CreateTabPage("Map");
        var panel = CreateColumnPanel(page, 14, 14, 470, 110);
        AddSectionLabel(panel, "Map Settings", 0);
        AddCheck(panel, _chkAutoSelectUnique, "Auto-select unique monsters on map", 28);
        return page;
    }

    private TabPage BuildChatTab()
    {
        var page = CreateTabPage("Chat");
        var panel = CreateColumnPanel(page, 14, 14, 470, 250);
        AddSectionLabel(panel, "Chat Commands", 0);
        AddField(panel, "Yes", _txtCmdYes, 28);
        AddField(panel, "No", _txtCmdNo, 58);
        AddField(panel, "Rush", _txtCmdRush, 88);
        AddField(panel, "Greeting", _txtCmdGreeting, 118);
        AddField(panel, "Smile", _txtCmdSmile, 148);
        AddCheck(panel, _chkEnableCmdCenter, "Enable command center", 184);
        AddField(panel, "Last Whisper", _txtLastWhisper, 214);
        return page;
    }

    private TabPage BuildAlchemyTab() =>
        BuildInfoTab(
            "Alchemy",
            "Alchemy uses live inventory selections and does not store these settings per character yet."
        );

    private static TabPage BuildInfoTab(string title, string message)
    {
        var page = CreateTabPage(title);
        page.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = message,
                AutoSize = false,
                Bounds = new Rectangle(18, 18, 720, 56),
                TextAlign = ContentAlignment.MiddleLeft,
            }
        );
        return page;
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
        var left = CreateColumnPanel(page, 14, 14, 420, 490);
        var right = CreateColumnPanel(page, 450, 14, 420, 490);

        AddSectionLabel(left, "Key Skill IDs", 0);
        AddField(left, "Imbue Skill ID", _numImbueId, 26);
        AddField(left, "Teleport Skill ID", _numTeleportId, 58);
        AddField(left, "Resurrection ID", _numResId, 90);
        AddSectionLabel(left, "Buff Skill IDs (comma-separated)", 132);
        _txtBuffSkills.Multiline = true;
        _txtBuffSkills.ScrollBars = ScrollBars.Vertical;
        _txtBuffSkills.Bounds = new Rectangle(0, 158, 410, 86);
        left.Controls.Add(_txtBuffSkills);

        AddSectionLabel(left, "Auto Mastery", 260);
        AddCheck(left, _chkAutoMastery, "Auto-learn mastery", 286);
        AddCheck(left, _chkMasteryStopped, "Only when bot stopped", 310);
        AddField(left, "Mastery Gap", _numMasteryGap, 338);
        AddField(left, "Selected Mastery Code", _txtSelectedMastery, 376, 250);

        AddSectionLabel(right, "Casting Rules", 0);
        AddCheck(right, _chkSkillsInOrder, "Use skills in order", 26);
        AddCheck(right, _chkDefaultAttack, "Use default attack", 50);
        AddCheck(right, _chkBuffBetween, "Cast buffs between attacks", 74);
        AddCheck(right, _chkBuffWalkback, "Cast buffs during walkback", 98);
        AddCheck(right, _chkBuffTowns, "Cast buffs in towns", 122);
        AddCheck(right, _chkUseTeleport, "Use teleport skill", 146);
        AddCheck(right, _chkWarlockMode, "Warlock mode", 170);
        AddCheck(right, _chkDoNotAttack, "Do not attack", 194);
        AddSectionLabel(right, "Skill List Filters", 232);
        AddCheck(right, _chkShowAttacks, "Show attacks", 258);
        AddCheck(right, _chkShowBuffs, "Show buffs", 282);
        AddCheck(right, _chkHideLowerLevelSkills, "Hide lower-level skills", 306);

        AddSectionLabel(right, "Resurrection", 342);
        AddCheck(right, _chkAcceptRes, "Accept resurrection", 368);
        AddCheck(right, _chkResParty, "Resurrect party members", 392);
        AddField(right, "Res Delay (s)", _numResDelay, 420);
        AddField(right, "Res Radius", _numResRadius, 452);
        return page;
    }

    private TabPage BuildProtectionTab()
    {
        var page = CreateTabPage("Protection");
        var left = CreateColumnPanel(page, 14, 14, 420, 700);
        var right = CreateColumnPanel(page, 450, 14, 420, 700);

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

        AddSectionLabel(left, "Skill-Based Recovery", 430);
        AddCheck(left, _chkUseSkillHp, "Use HP recovery skill", 456);
        AddField(left, "HP Skill %", _numSkillHpPct, 482);
        AddField(left, "HP Skill ID", _numHpSkillId, 512);
        AddCheck(left, _chkUseSkillMp, "Use MP recovery skill", 542);
        AddField(left, "MP Skill %", _numSkillMpPct, 568);
        AddField(left, "MP Skill ID", _numMpSkillId, 598);
        AddCheck(left, _chkUseBadStatusSkill, "Use bad-status skill", 628);
        AddField(left, "Bad-status Skill ID", _numBadStatusSkillId, 654);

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
        AddCheck(right, _chkAutoStr, "Auto STR", 386, 88);
        _numPtsStr.Bounds = new Rectangle(90, 384, 80, 25);
        right.Controls.Add(_numPtsStr);
        AddCheckAt(right, _chkAutoInt, "INT", 180, 386, 68);
        _numPtsInt.Bounds = new Rectangle(250, 384, 80, 25);
        right.Controls.Add(_numPtsInt);
        AddCheck(right, _chkIncreaseWhenStopped, "Increase stats when bot is stopped", 420);
        return page;
    }

    private TabPage BuildPickupTab()
    {
        var page = CreateTabPage("Items");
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
        var left = CreateColumnPanel(page, 14, 14, 370, 500);
        var right = CreateColumnPanel(page, 404, 14, 370, 500);

        AddSectionLabel(left, "Shopping / Town Loop", 0);
        AddCheck(left, _chkTownEnabled, "Enable town shopping loop", 26);
        AddCheck(left, _chkRepairGear, "Repair gear in town", 50);
        AddCheck(left, _chkSellPetItems, "Sell pet items", 74);
        AddCheck(left, _chkStorePetItems, "Store pet items", 98);
        AddSectionLabel(left, "Sell / Store / Pickup Lists (one per line)", 128);
        AddMultilineField(left, "Sell List", _txtSellList, 152, 54);
        AddMultilineField(left, "Store List", _txtStoreList, 212, 54);
        AddMultilineField(left, "Pickup List", _txtPickupList, 272, 54);

        AddSectionLabel(left, "Party Matching", 336);
        _comboMatchPurpose.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboMatchPurpose.Items.Clear();
        foreach (PartyPurpose p in Enum.GetValues(typeof(PartyPurpose)))
            _comboMatchPurpose.Items.Add(p);
        AddField(left, "Purpose", _comboMatchPurpose, 360, 190);
        AddField(left, "Match Title", _txtMatchTitle, 388, 190);
        AddCheckAt(left, _chkMatchAutoReform, "Auto-reform", 0, 418, 130);
        AddCheckAt(left, _chkMatchAutoAccept, "Auto-accept", 140, 418, 130);
        AddField(left, "Level From", _numMatchLvlFrom, 444, 80);
        AddField(left, "Level To", _numMatchLvlTo, 472, 80);

        AddSectionLabel(right, "Party Automation", 0);
        AddCheckAt(right, _chkPartyAllowInv, "Allow invitations", 0, 24, 170);
        AddCheckAt(right, _chkPartyAcceptAll, "Accept all", 180, 24, 170);
        AddCheckAt(right, _chkPartyAcceptList, "Accept list only", 0, 48, 170);
        AddCheckAt(right, _chkPartyAcceptStopped, "Accept stopped", 180, 48, 170);
        AddCheckAt(right, _chkPartyAcceptArea, "Accept at area", 0, 72, 170);
        AddCheckAt(right, _chkPartyInviteAll, "Invite all", 180, 72, 170);
        AddCheckAt(right, _chkPartyInviteList, "Invite list only", 0, 96, 170);
        AddCheckAt(right, _chkPartyExpShare, "EXP auto-share", 180, 96, 170);
        AddCheckAt(right, _chkPartyItemShare, "Item auto-share", 0, 120, 170);
        AddCheckAt(right, _chkPartyFollowMaster, "Follow master", 180, 120, 170);
        AddCheck(right, _chkPartyLeaveNoMaster, "Leave if master absent", 144);
        AddField(right, "Master Name", _txtPartyMaster, 172, 190);
        AddCheckAt(right, _chkPartyListenMaster, "Listen master", 0, 202, 170);
        AddCheckAt(right, _chkPartyListenList, "Listen list only", 180, 202, 170);
        AddCheck(right, _chkPartyAutoJoinName, "Auto-join by leader name", 228);
        AddField(right, "Join Name", _txtPartyAutoJoinName, 254, 190);
        AddCheck(right, _chkPartyAutoJoinTitle, "Auto-join by match title", 282);
        AddField(right, "Join Title", _txtPartyAutoJoinTitle, 308, 190);
        AddMultilineField(right, "Auto Party List", _txtAutoPartyList, 342, 62);
        AddMultilineField(right, "Cmd Allowed List", _txtCommandAllowedList, 412, 62);
        return page;
    }

    private TabPage BuildLureSettingsTab()
    {
        var page = CreateTabPage("Lure");
        var left = CreateColumnPanel(page, 14, 14, 370, 480);

        AddSectionLabel(left, "Lure Botbase", 0);
        AddField(left, "Script Path", _txtLureScriptPath, 26, 196);
        AddField(left, "Walkback Path", _txtLureWalkback, 56, 196);
        AddCheckAt(left, _chkLureUseScript, "Use script", 0, 86, 165);
        AddCheckAt(left, _chkLureWalkRandom, "Walk randomly", 175, 86, 165);
        AddCheckAt(left, _chkLureStayCenter, "Stay at center", 0, 110, 165);
        AddCheckAt(left, _chkLureStayCenterN, "Stay N sec", 175, 110, 165);
        AddField(left, "Stay Seconds", _numLureStaySec, 136, 90);
        AddCheckAt(left, _chkLureSpeedDrug, "Speed drug", 0, 166, 165);
        AddCheckAt(left, _chkLureHowling, "Howling shout", 175, 166, 165);
        AddCheckAt(left, _chkLureNoHowlingCenter, "No howl center", 0, 190, 165);
        AddCheckAt(left, _chkLureNormalAtk, "Normal attack", 175, 190, 165);
        AddCheck(left, _chkLureAtkSkills, "Use attacking skills", 214);
        AddCheck(left, _chkLureStopDead, "Stop if N party members dead", 242);
        AddField(left, "Dead Count", _numLureDeadCount, 266, 80);
        AddCheck(left, _chkLureStopParty, "Stop if party members <= N", 296);
        AddField(left, "Party Count", _numLurePartyCount, 320, 80);
        AddCheck(left, _chkLureStopMonster, "Stop if monster rarity count", 350);
        AddField(left, "Monster Count", _numLureMonsterCount, 374, 80);
        _comboLureMonsterType.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLureMonsterType.Items.Clear();
        foreach (MonsterRarity r in Enum.GetValues(typeof(MonsterRarity)))
            _comboLureMonsterType.Items.Add(r);
        AddField(left, "Monster Rarity", _comboLureMonsterType, 404, 150);
        AddCheck(left, _chkLureStopSpot, "Stop if members on spot", 434);
        AddField(left, "Spot Count", _numLureSpotCount, 456, 80);
        return page;
    }

    private TabPage BuildTradeSettingsTab()
    {
        var page = CreateTabPage("Trade");
        var right = CreateColumnPanel(page, 14, 14, 370, 480);

        AddSectionLabel(right, "Trade Botbase", 0);
        AddField(right, "Trace Player", _txtTradeTracePlayer, 26, 190);
        AddCheckAt(right, _chkTradeTrace, "Trace player", 0, 56, 170);
        AddCheckAt(right, _chkTradeMount, "Mount transport", 180, 56, 170);
        AddCheckAt(right, _chkTradeUseRoutes, "Use route scripts", 0, 80, 170);
        AddCheckAt(right, _chkTradeTownScript, "Run town script", 180, 80, 170);
        AddCheckAt(right, _chkTradeWaitHunter, "Wait for hunter", 0, 104, 170);
        AddCheckAt(right, _chkTradeAtkThiefPlayers, "Atk thief players", 180, 104, 170);
        AddCheckAt(right, _chkTradeAtkThiefNpcs, "Atk thief NPCs", 0, 128, 170);
        AddCheckAt(right, _chkTradeCastBuffs, "Cast buffs", 180, 128, 170);
        AddCheckAt(right, _chkTradeCounterAtk, "Counter attack", 0, 152, 170);
        AddCheckAt(right, _chkTradeProtectTransport, "Protect transport", 180, 152, 170);
        AddCheckAt(right, _chkTradeBuyGoods, "Buy goods", 0, 176, 170);
        AddCheckAt(right, _chkTradeSellGoods, "Sell goods", 180, 176, 170);
        AddField(right, "Buy Quantity", _numTradeBuyQty, 206, 100);
        AddField(right, "Max Transport Dist", _numTradeMaxDist, 236, 100);
        return page;
    }

    private TabPage BuildInventoryMiscTab()
    {
        var page = CreateTabPage("Inventory");
        var left = CreateColumnPanel(page, 14, 14, 370, 440);
        var right = CreateColumnPanel(page, 404, 14, 370, 440);

        AddSectionLabel(left, "Inventory", 0);
        AddCheck(left, _chkInvAutoSort, "Auto-sort inventory", 26);
        AddMultilineField(left, "Use at Trainplace", _txtInvTrainItems, 56, 86);
        AddMultilineField(left, "Auto-use Purpose", _txtInvAutoUse, 152, 86);

        AddSectionLabel(left, "Monster Avoidance (comma-separated rarities)", 256);
        AddField(left, "Avoid Rarities", _txtAvoidMonsters, 282, 196);
        AddField(left, "Prefer Rarities", _txtPreferMonsters, 314, 196);
        AddField(left, "Berserk Rarities", _txtBerserkMonsters, 346, 196);

        AddSectionLabel(right, "Quests", 0);
        AddMultilineField(right, "Tracked Quest IDs", _txtTrackedQuests, 26, 110);
        return page;
    }

    private TabPage BuildAlarmsStatsTab()
    {
        var page = CreateTabPage("Statistics");
        var left = CreateColumnPanel(page, 14, 14, 410, 440);
        var right = CreateColumnPanel(page, 442, 14, 330, 440);

        AddSectionLabel(left, "Alarms (checkbox + audio path)", 0);
        AddAlarmRow(left, _chkAlarmUnique, "Unique in range", _txtAlarmUnique, 26);
        AddAlarmRow(left, _chkAlarmTiger, "Tiger Girl", _txtAlarmTiger, 58);
        AddAlarmRow(left, _chkAlarmCerb, "Cerberus", _txtAlarmCerb, 90);
        AddAlarmRow(left, _chkAlarmIvy, "Captain Ivy", _txtAlarmIvy, 122);
        AddAlarmRow(left, _chkAlarmUruchi, "Uruchi", _txtAlarmUruchi, 154);
        AddAlarmRow(left, _chkAlarmIsy, "Isyutaru", _txtAlarmIsy, 186);
        AddAlarmRow(left, _chkAlarmYarkan, "Lord Yarkan", _txtAlarmYarkan, 218);
        AddAlarmRow(left, _chkAlarmShaitan, "Demon Shaitan", _txtAlarmShaitan, 250);
        AddAlarmRow(left, _chkAlarmGeneral, "General regex", _txtAlarmGeneral, 282);
        AddField(left, "General Regex", _txtAlarmRegex, 316, 236);

        AddSectionLabel(right, "Statistics Display Toggles", 0);
        AddCheck(right, _chkStatSpHour, "SP per hour", 26);
        AddCheck(right, _chkStatItemsHour, "Items per hour", 52);
        AddCheck(right, _chkStatKillsHour, "Kills per hour", 78);
        AddCheck(right, _chkStatGoldHour, "Gold per hour", 104);
        AddCheck(right, _chkStatExpHour, "EXP per hour", 130);
        AddCheck(right, _chkStatSp, "SP gained", 156);
        AddCheck(right, _chkStatItems, "Items picked", 182);
        AddCheck(right, _chkStatLvl, "Level ups", 208);
        AddCheck(right, _chkStatKills, "Kills", 234);
        AddCheck(right, _chkStatGold, "Gold gained", 260);
        AddCheck(right, _chkStatExp, "EXP gained", 286);
        AddCheck(right, _chkStatDeaths, "Deaths", 312);
        AddCheck(right, _chkStatTime, "Botting time", 338);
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
        _txtSelectedMastery.Text = skills.SelectedMastery;
        _chkShowAttacks.Checked = skills.ShowAttacks;
        _chkShowBuffs.Checked = skills.ShowBuffs;
        _chkHideLowerLevelSkills.Checked = skills.HideLowerLevelSkills;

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
        _chkUseSkillHp.Checked = prot.UseSkillHp;
        _numSkillHpPct.Value = Clamp(_numSkillHpPct, prot.MinSkillHpPercent);
        _numHpSkillId.Value = Clamp(_numHpSkillId, prot.HpSkillId ?? 0);
        _chkUseSkillMp.Checked = prot.UseSkillMp;
        _numSkillMpPct.Value = Clamp(_numSkillMpPct, prot.MinSkillMpPercent);
        _numMpSkillId.Value = Clamp(_numMpSkillId, prot.MpSkillId ?? 0);
        _chkUseBadStatusSkill.Checked = prot.UseBadStatusSkill;
        _numBadStatusSkillId.Value = Clamp(_numBadStatusSkillId, prot.BadStatusSkillId ?? 0);
        _chkIncreaseWhenStopped.Checked = prot.IncreaseWhenBotStopped;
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
        _txtSellList.Text = JoinLines(town.SellList);
        _txtStoreList.Text = JoinLines(town.StoreList);
        _txtPickupList.Text = JoinLines(town.PickupList);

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
        _chkPartyAutoJoinName.Checked = party.AutoJoinByName;
        _txtPartyAutoJoinName.Text = party.AutoJoinTargetName;
        _chkPartyAutoJoinTitle.Checked = party.AutoJoinByTitle;
        _txtPartyAutoJoinTitle.Text = party.AutoJoinTargetTitle;
        _txtAutoPartyList.Text = JoinLines(party.AutoPartyList);
        _txtCommandAllowedList.Text = JoinLines(party.CommandAllowedPlayers);

        var match = party.Matching ??= new PartyMatchingConfig();
        _comboMatchPurpose.SelectedItem = match.Purpose;
        _txtMatchTitle.Text = match.Title;
        _chkMatchAutoReform.Checked = match.AutoReform;
        _chkMatchAutoAccept.Checked = match.AutoAccept;
        _numMatchLvlFrom.Value = Clamp(_numMatchLvlFrom, match.LevelFrom);
        _numMatchLvlTo.Value = Clamp(_numMatchLvlTo, match.LevelTo);

        var lure = s.Lure ??= new LureConfig();
        _txtLureScriptPath.Text = lure.SelectedScriptPath;
        _txtLureWalkback.Text = lure.WalkbackPath;
        _chkLureUseScript.Checked = lure.UseScript;
        _chkLureWalkRandom.Checked = lure.WalkRandomly;
        _chkLureStayCenter.Checked = lure.StayAtCenter;
        _chkLureStayCenterN.Checked = lure.StayAtCenterForN;
        _numLureStaySec.Value = Clamp(_numLureStaySec, lure.StayAtCenterForSeconds);
        _chkLureSpeedDrug.Checked = lure.UseSpeedDrug;
        _chkLureHowling.Checked = lure.UseHowlingShout;
        _chkLureNoHowlingCenter.Checked = lure.NoHowlingAtCenter;
        _chkLureNormalAtk.Checked = lure.UseNormalAttack;
        _chkLureAtkSkills.Checked = lure.UseAttackingSkills;
        _chkLureStopDead.Checked = lure.StopIfNumPartyMemberDead;
        _numLureDeadCount.Value = Clamp(_numLureDeadCount, lure.NumPartyMemberDead);
        _chkLureStopParty.Checked = lure.StopIfNumPartyMember;
        _numLurePartyCount.Value = Clamp(_numLurePartyCount, lure.NumPartyMember);
        _chkLureStopMonster.Checked = lure.StopIfNumMonsterType;
        _numLureMonsterCount.Value = Clamp(_numLureMonsterCount, lure.NumMonsterType);
        _comboLureMonsterType.SelectedItem = lure.SelectedMonsterType;
        _chkLureStopSpot.Checked = lure.StopIfNumPartyMembersOnSpot;
        _numLureSpotCount.Value = Clamp(_numLureSpotCount, lure.NumPartyMembersOnSpot);

        var trade = s.Trade ??= new TradeConfig();
        _txtTradeTracePlayer.Text = trade.TracePlayerName;
        _chkTradeTrace.Checked = trade.TracePlayer;
        _chkTradeMount.Checked = trade.MountTransport;
        _chkTradeUseRoutes.Checked = trade.UseRouteScripts;
        _chkTradeTownScript.Checked = trade.RunTownScript;
        _chkTradeWaitHunter.Checked = trade.WaitForHunter;
        _chkTradeAtkThiefPlayers.Checked = trade.AttackThiefPlayers;
        _chkTradeAtkThiefNpcs.Checked = trade.AttackThiefNpcs;
        _chkTradeCastBuffs.Checked = trade.CastBuffs;
        _chkTradeCounterAtk.Checked = trade.CounterAttack;
        _chkTradeProtectTransport.Checked = trade.ProtectTransport;
        _chkTradeBuyGoods.Checked = trade.BuyGoods;
        _chkTradeSellGoods.Checked = trade.SellGoods;
        _numTradeBuyQty.Value = Clamp(_numTradeBuyQty, trade.BuyGoodsQuantity);
        _numTradeMaxDist.Value = Clamp(_numTradeMaxDist, trade.MaxTransportDistance);
        _txtTradeRoutes.Text = JoinLines(trade.RouteScriptList);

        var inv = s.Inventory ??= new InventoryConfig();
        _chkInvAutoSort.Checked = inv.AutoSort;
        _txtInvTrainItems.Text = JoinLines(inv.ItemsAtTrainplace);
        _txtInvAutoUse.Text = JoinLines(inv.AutoUseAccordingToPurpose);

        var avoid = s.Avoidance ??= new AvoidanceConfig();
        _txtAvoidMonsters.Text = string.Join(", ", avoid.AvoidMonsters ?? new List<MonsterRarity>());
        _txtPreferMonsters.Text = string.Join(", ", avoid.PreferMonsters ?? new List<MonsterRarity>());
        _txtBerserkMonsters.Text = string.Join(", ", avoid.BerserkMonsters ?? new List<MonsterRarity>());

        var cmds = s.Commands ??= new CommandsConfig();
        _txtCmdYes.Text = cmds.EmoticonYes;
        _txtCmdNo.Text = cmds.EmoticonNo;
        _txtCmdRush.Text = cmds.EmoticonRush;
        _txtCmdGreeting.Text = cmds.EmoticonGreeting;
        _txtCmdSmile.Text = cmds.EmoticonSmile;

        var quests = s.Quests ??= new QuestConfig();
        _txtTrackedQuests.Text = string.Join(", ", quests.TrackedQuests ?? new List<uint>());
        _chkAutoSelectUnique.Checked = s.AutoSelectUniqueOnMap;
        _chkEnableCmdCenter.Checked = s.EnableCommandCenter;
        _txtLastWhisper.Text = s.LastWhisper;

        var alarms = s.Alarms ??= new AlarmConfig();
        _chkAlarmUnique.Checked = alarms.PlayAlarmUniqueInRange;
        _txtAlarmUnique.Text = alarms.AlarmPathUniqueInRange;
        _chkAlarmTiger.Checked = alarms.PlayTigerGirl;
        _txtAlarmTiger.Text = alarms.AlarmPathTigerGirl;
        _chkAlarmCerb.Checked = alarms.PlayCerberus;
        _txtAlarmCerb.Text = alarms.AlarmPathCerberus;
        _chkAlarmIvy.Checked = alarms.PlayCaptainIvy;
        _txtAlarmIvy.Text = alarms.AlarmPathCaptainIvy;
        _chkAlarmUruchi.Checked = alarms.PlayUruchi;
        _txtAlarmUruchi.Text = alarms.AlarmPathUruchi;
        _chkAlarmIsy.Checked = alarms.PlayIsyutaru;
        _txtAlarmIsy.Text = alarms.AlarmPathIsyutaru;
        _chkAlarmYarkan.Checked = alarms.PlayLordYarkan;
        _txtAlarmYarkan.Text = alarms.AlarmPathLordYarkan;
        _chkAlarmShaitan.Checked = alarms.PlayDemonShaitan;
        _txtAlarmShaitan.Text = alarms.AlarmPathDemonShaitan;
        _chkAlarmGeneral.Checked = alarms.PlayGeneral;
        _txtAlarmGeneral.Text = alarms.AlarmPathGeneral;
        _txtAlarmRegex.Text = alarms.RegexGeneral;

        var stats = s.Statistics ??= new StatisticsConfig();
        _chkStatSpHour.Checked = stats.SPPerHour;
        _chkStatItemsHour.Checked = stats.ItemsPerHour;
        _chkStatKillsHour.Checked = stats.KillsPerHour;
        _chkStatGoldHour.Checked = stats.GoldPerHour;
        _chkStatExpHour.Checked = stats.EXPPerHour;
        _chkStatSp.Checked = stats.SPGained;
        _chkStatItems.Checked = stats.ItemsPicked;
        _chkStatLvl.Checked = stats.LevelUps;
        _chkStatKills.Checked = stats.Kills;
        _chkStatGold.Checked = stats.GoldGained;
        _chkStatExp.Checked = stats.EXPGained;
        _chkStatDeaths.Checked = stats.Deaths;
        _chkStatTime.Checked = stats.BottingTime;

        LoadAdvancedConfig(s);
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

        if (!TryParseSkillIds(_txtTrackedQuests.Text, out var questIds, out var badQuest))
        {
            MessageBox.Show(
                this,
                $"Invalid quest ID '{badQuest}'. Enter comma-separated unsigned integers.",
                "Invalid Quest IDs",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        if (
            !TryParseMonsterRarities(_txtAvoidMonsters.Text, out var avoidList, out var badRarity)
            || !TryParseMonsterRarities(_txtPreferMonsters.Text, out var preferList, out badRarity)
            || !TryParseMonsterRarities(_txtBerserkMonsters.Text, out var berserkList, out badRarity)
        )
        {
            MessageBox.Show(
                this,
                $"Invalid monster rarity '{badRarity}'. Valid values include: General, Champion, Giant, Unique, Elite.",
                "Invalid Monster Rarity",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning
            );
            return;
        }

        var s = _config.Settings;
        var training = s.Training ??= new TrainingConfig();

        // Training areas are persisted exclusively by SaveAdvancedConfig from the Areas editor
        // state (kept in sync with these primary-tab controls) to avoid two conflicting writers.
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
        skills.SelectedMastery = _txtSelectedMastery.Text.Trim();
        skills.ShowAttacks = _chkShowAttacks.Checked;
        skills.ShowBuffs = _chkShowBuffs.Checked;
        skills.HideLowerLevelSkills = _chkHideLowerLevelSkills.Checked;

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
        prot.UseSkillHp = _chkUseSkillHp.Checked;
        prot.MinSkillHpPercent = (int)_numSkillHpPct.Value;
        prot.HpSkillId = (uint)_numHpSkillId.Value;
        prot.UseSkillMp = _chkUseSkillMp.Checked;
        prot.MinSkillMpPercent = (int)_numSkillMpPct.Value;
        prot.MpSkillId = (uint)_numMpSkillId.Value;
        prot.UseBadStatusSkill = _chkUseBadStatusSkill.Checked;
        prot.BadStatusSkillId = (uint)_numBadStatusSkillId.Value;
        prot.IncreaseWhenBotStopped = _chkIncreaseWhenStopped.Checked;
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
        town.SellList = SplitLines(_txtSellList.Text);
        town.StoreList = SplitLines(_txtStoreList.Text);
        town.PickupList = SplitLines(_txtPickupList.Text);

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
        party.AutoJoinByName = _chkPartyAutoJoinName.Checked;
        party.AutoJoinTargetName = _txtPartyAutoJoinName.Text.Trim();
        party.AutoJoinByTitle = _chkPartyAutoJoinTitle.Checked;
        party.AutoJoinTargetTitle = _txtPartyAutoJoinTitle.Text.Trim();
        party.AutoPartyList = SplitLines(_txtAutoPartyList.Text);
        party.CommandAllowedPlayers = SplitLines(_txtCommandAllowedList.Text);

        var match = party.Matching ??= new PartyMatchingConfig();
        match.Purpose = _comboMatchPurpose.SelectedItem is PartyPurpose pp ? pp : PartyPurpose.Hunting;
        match.Title = _txtMatchTitle.Text.Trim();
        match.AutoReform = _chkMatchAutoReform.Checked;
        match.AutoAccept = _chkMatchAutoAccept.Checked;
        match.LevelFrom = (byte)_numMatchLvlFrom.Value;
        match.LevelTo = (byte)_numMatchLvlTo.Value;

        var lure = s.Lure ??= new LureConfig();
        lure.SelectedScriptPath = _txtLureScriptPath.Text.Trim();
        lure.WalkbackPath = _txtLureWalkback.Text.Trim();
        lure.UseScript = _chkLureUseScript.Checked;
        lure.WalkRandomly = _chkLureWalkRandom.Checked;
        lure.StayAtCenter = _chkLureStayCenter.Checked;
        lure.StayAtCenterForN = _chkLureStayCenterN.Checked;
        lure.StayAtCenterForSeconds = (int)_numLureStaySec.Value;
        lure.UseSpeedDrug = _chkLureSpeedDrug.Checked;
        lure.UseHowlingShout = _chkLureHowling.Checked;
        lure.NoHowlingAtCenter = _chkLureNoHowlingCenter.Checked;
        lure.UseNormalAttack = _chkLureNormalAtk.Checked;
        lure.UseAttackingSkills = _chkLureAtkSkills.Checked;
        lure.StopIfNumPartyMemberDead = _chkLureStopDead.Checked;
        lure.NumPartyMemberDead = (int)_numLureDeadCount.Value;
        lure.StopIfNumPartyMember = _chkLureStopParty.Checked;
        lure.NumPartyMember = (int)_numLurePartyCount.Value;
        lure.StopIfNumMonsterType = _chkLureStopMonster.Checked;
        lure.NumMonsterType = (int)_numLureMonsterCount.Value;
        lure.SelectedMonsterType = _comboLureMonsterType.SelectedItem is MonsterRarity mr ? mr : MonsterRarity.General;
        lure.StopIfNumPartyMembersOnSpot = _chkLureStopSpot.Checked;
        lure.NumPartyMembersOnSpot = (int)_numLureSpotCount.Value;

        var trade = s.Trade ??= new TradeConfig();
        trade.TracePlayerName = _txtTradeTracePlayer.Text.Trim();
        trade.TracePlayer = _chkTradeTrace.Checked;
        trade.MountTransport = _chkTradeMount.Checked;
        trade.UseRouteScripts = _chkTradeUseRoutes.Checked;
        trade.RunTownScript = _chkTradeTownScript.Checked;
        trade.WaitForHunter = _chkTradeWaitHunter.Checked;
        trade.AttackThiefPlayers = _chkTradeAtkThiefPlayers.Checked;
        trade.AttackThiefNpcs = _chkTradeAtkThiefNpcs.Checked;
        trade.CastBuffs = _chkTradeCastBuffs.Checked;
        trade.CounterAttack = _chkTradeCounterAtk.Checked;
        trade.ProtectTransport = _chkTradeProtectTransport.Checked;
        trade.BuyGoods = _chkTradeBuyGoods.Checked;
        trade.SellGoods = _chkTradeSellGoods.Checked;
        trade.BuyGoodsQuantity = (int)_numTradeBuyQty.Value;
        trade.MaxTransportDistance = (int)_numTradeMaxDist.Value;
        trade.RouteScriptList = SplitLines(_txtTradeRoutes.Text);

        var inv = s.Inventory ??= new InventoryConfig();
        inv.AutoSort = _chkInvAutoSort.Checked;
        inv.ItemsAtTrainplace = SplitLines(_txtInvTrainItems.Text);
        inv.AutoUseAccordingToPurpose = SplitLines(_txtInvAutoUse.Text);

        var avoid = s.Avoidance ??= new AvoidanceConfig();
        avoid.AvoidMonsters = avoidList;
        avoid.PreferMonsters = preferList;
        avoid.BerserkMonsters = berserkList;

        var cmds = s.Commands ??= new CommandsConfig();
        cmds.EmoticonYes = _txtCmdYes.Text.Trim();
        cmds.EmoticonNo = _txtCmdNo.Text.Trim();
        cmds.EmoticonRush = _txtCmdRush.Text.Trim();
        cmds.EmoticonGreeting = _txtCmdGreeting.Text.Trim();
        cmds.EmoticonSmile = _txtCmdSmile.Text.Trim();

        var quests = s.Quests ??= new QuestConfig();
        quests.TrackedQuests = questIds;
        s.AutoSelectUniqueOnMap = _chkAutoSelectUnique.Checked;
        s.EnableCommandCenter = _chkEnableCmdCenter.Checked;
        s.LastWhisper = _txtLastWhisper.Text.Trim();

        var alarms = s.Alarms ??= new AlarmConfig();
        alarms.PlayAlarmUniqueInRange = _chkAlarmUnique.Checked;
        alarms.AlarmPathUniqueInRange = _txtAlarmUnique.Text.Trim();
        alarms.PlayTigerGirl = _chkAlarmTiger.Checked;
        alarms.AlarmPathTigerGirl = _txtAlarmTiger.Text.Trim();
        alarms.PlayCerberus = _chkAlarmCerb.Checked;
        alarms.AlarmPathCerberus = _txtAlarmCerb.Text.Trim();
        alarms.PlayCaptainIvy = _chkAlarmIvy.Checked;
        alarms.AlarmPathCaptainIvy = _txtAlarmIvy.Text.Trim();
        alarms.PlayUruchi = _chkAlarmUruchi.Checked;
        alarms.AlarmPathUruchi = _txtAlarmUruchi.Text.Trim();
        alarms.PlayIsyutaru = _chkAlarmIsy.Checked;
        alarms.AlarmPathIsyutaru = _txtAlarmIsy.Text.Trim();
        alarms.PlayLordYarkan = _chkAlarmYarkan.Checked;
        alarms.AlarmPathLordYarkan = _txtAlarmYarkan.Text.Trim();
        alarms.PlayDemonShaitan = _chkAlarmShaitan.Checked;
        alarms.AlarmPathDemonShaitan = _txtAlarmShaitan.Text.Trim();
        alarms.PlayGeneral = _chkAlarmGeneral.Checked;
        alarms.AlarmPathGeneral = _txtAlarmGeneral.Text.Trim();
        alarms.RegexGeneral = _txtAlarmRegex.Text.Trim();

        var stats = s.Statistics ??= new StatisticsConfig();
        stats.SPPerHour = _chkStatSpHour.Checked;
        stats.ItemsPerHour = _chkStatItemsHour.Checked;
        stats.KillsPerHour = _chkStatKillsHour.Checked;
        stats.GoldPerHour = _chkStatGoldHour.Checked;
        stats.EXPPerHour = _chkStatExpHour.Checked;
        stats.SPGained = _chkStatSp.Checked;
        stats.ItemsPicked = _chkStatItems.Checked;
        stats.LevelUps = _chkStatLvl.Checked;
        stats.Kills = _chkStatKills.Checked;
        stats.GoldGained = _chkStatGold.Checked;
        stats.EXPGained = _chkStatExp.Checked;
        stats.Deaths = _chkStatDeaths.Checked;
        stats.BottingTime = _chkStatTime.Checked;

        if (!SaveAdvancedConfig(s))
            return;

        DialogResult = DialogResult.OK;
        Close();
    }

    private void OnDrawTabItem(object sender, DrawItemEventArgs e)
    {
        if (sender is not System.Windows.Forms.TabControl tabs || e.Index < 0 || e.Index >= tabs.TabPages.Count)
            return;

        var palette = UiThemeManager.Current;
        var selected = e.Index == tabs.SelectedIndex;
        var bg = selected ? palette.PrimaryAccent : palette.Surface;
        var fg = selected ? Color.White : palette.TextPrimary;

        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.Bounds);
        TextRenderer.DrawText(
            e.Graphics,
            tabs.TabPages[e.Index].Text,
            Font,
            e.Bounds,
            fg,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis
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
        ApplyAdvancedTheme(palette);

        _tabs.Invalidate();
        Invalidate(true);
    }

    private static void ApplyRecursive(Control parent, UiPalette palette)
    {
        foreach (Control c in parent.Controls)
        {
            if (Equals(c.Tag, "private"))
                continue;

            if (Equals(c.Tag, "shell"))
            {
                c.BackColor = palette.AppBackground;
                c.ForeColor = palette.TextPrimary;
            }
            else if (c is SDUI.Controls.ComboBox or NumUpDown or SDUI.Controls.CheckBox)
            {
                continue;
            }
            else if (c is System.Windows.Forms.TabControl tabControl)
            {
                tabControl.BackColor = palette.ContentBackground;
                tabControl.ForeColor = palette.TextPrimary;
            }
            else if (c is TabPage tp)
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
            else if (c is System.Windows.Forms.Label lbl)
            {
                lbl.BackColor = Color.Transparent;
                lbl.ForeColor = Equals(lbl.Tag, "heading") ? palette.PrimaryAccent : palette.TextPrimary;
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
        var label = new System.Windows.Forms.Label
        {
            Text = text,
            Tag = "heading",
            Font = UiDesignTokens.GetFont(UiFontRole.BodyBold),
            Bounds = new Rectangle(0, y, parent.Width - 4, 20),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
        };
        parent.Controls.Add(label);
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
        input.Bounds = new Rectangle(156, y, inputWidth, 25);
        parent.Controls.Add(input);
    }

    private static void AddCheck(Control parent, SDUI.Controls.CheckBox chk, string text, int y, int w = 320)
    {
        AddCheckAt(parent, chk, text, 0, y, w);
    }

    private static void AddCheckAt(Control parent, SDUI.Controls.CheckBox chk, string text, int x, int y, int width)
    {
        chk.Text = text;
        chk.AutoSize = false;
        chk.Ripple = false;
        chk.Bounds = new Rectangle(x, y, width, 22);
        parent.Controls.Add(chk);
    }

    private static NumUpDown CreateNum(decimal min, decimal max)
    {
        return new NumUpDown
        {
            Minimum = min,
            Maximum = max,
            MinimumSize = new Size(80, 25),
            Padding = new Padding(8, 0, 0, 0),
        };
    }

    private static NumUpDown CreateDecimalNum(decimal min, decimal max)
    {
        return new NumUpDown
        {
            Minimum = min,
            Maximum = max,
            MinimumSize = new Size(80, 25),
            Padding = new Padding(8, 0, 0, 0),
        };
    }

    private static decimal Clamp(NumUpDown control, decimal value)
    {
        return Math.Min(control.Maximum, Math.Max(control.Minimum, value));
    }

    private static void AddMultilineField(Control p, string lbl, System.Windows.Forms.TextBox tb, int y, int h)
    {
        p.Controls.Add(
            new System.Windows.Forms.Label
            {
                Text = lbl,
                Bounds = new Rectangle(0, y + 2, 120, 20),
                TextAlign = ContentAlignment.MiddleLeft,
            }
        );
        tb.Multiline = true;
        tb.ScrollBars = ScrollBars.Vertical;
        tb.Bounds = new Rectangle(124, y, p.Width - 132, h);
        p.Controls.Add(tb);
    }

    private static void AddAlarmRow(
        Control parent,
        SDUI.Controls.CheckBox chk,
        string label,
        System.Windows.Forms.TextBox pathBox,
        int y
    )
    {
        chk.Text = label;
        chk.AutoSize = false;
        chk.Ripple = false;
        chk.Bounds = new Rectangle(0, y + 1, 148, 22);
        parent.Controls.Add(chk);
        pathBox.Bounds = new Rectangle(156, y, parent.Width - 166, 24);
        parent.Controls.Add(pathBox);
    }

    private static string JoinLines(List<string> items) =>
        items == null || items.Count == 0 ? string.Empty : string.Join(Environment.NewLine, items);

    private static List<string> SplitLines(string text)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return result;

        var lines = text.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in lines)
        {
            var trimmed = raw.Trim();
            if (trimmed.Length > 0)
                result.Add(trimmed);
        }

        return result;
    }

    private static bool TryParseMonsterRarities(string text, out List<MonsterRarity> rarities, out string badToken)
    {
        rarities = new List<MonsterRarity>();
        badToken = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var tokens = text.Split(new[] { ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var raw in tokens)
        {
            var token = raw.Trim();
            if (token.Length == 0)
                continue;

            if (!Enum.TryParse<MonsterRarity>(token, ignoreCase: true, out var rarity))
            {
                badToken = token;
                return false;
            }

            if (!rarities.Contains(rarity))
                rarities.Add(rarity);
        }

        return true;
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

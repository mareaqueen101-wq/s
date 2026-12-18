using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views.Dialog;

public sealed partial class CharacterConfigDialog
{
    private static readonly string[] SkillRarityNames =
    {
        "General (Default)",
        "Champion",
        "Giant",
        "General (Party)",
        "Champion (Party)",
        "Giant (Party)",
        "Elite",
        "Strong",
        "Unique",
        "Event",
    };

    private readonly Func<Task<IpcLiveGameDataPayload>> _liveDataProvider;
    private readonly CharacterConfigurationContext _configurationContext;
    private Control _originalTrainingView;
    private Control _originalPartyView;
    private Control _originalInventoryView;
    private Control _originalItemsView;
    private Control _originalSkillsView;
    private Control _originalProtectionView;
    private readonly System.Windows.Forms.Button _btnQueryLive = new();
    private readonly System.Windows.Forms.Label _lblLiveStatus = new();
    private readonly System.Windows.Forms.Label _lblMapPosition = new();
    private readonly System.Windows.Forms.Label _lblInventoryStatus = new();
    private readonly System.Windows.Forms.Label _lblNavMeshPosition = new();
    private readonly SDUI.Controls.ComboBox _comboMastery = new();

    private IpcLiveGameDataPayload _lastLiveData;

    // Skill Matrix tab
    private readonly SDUI.Controls.ComboBox _comboMatrixRarity = new();
    private readonly System.Windows.Forms.ListBox _listMatrixSkills = new();
    private readonly NumUpDown _numMatrixSkillId = CreateNum(0, int.MaxValue);
    private readonly System.Windows.Forms.CheckedListBox _listAvoidMonsters = new() { CheckOnClick = true };
    private readonly System.Windows.Forms.CheckedListBox _listPreferMonsters = new() { CheckOnClick = true };
    private readonly System.Windows.Forms.CheckedListBox _listBerserkMonsters = new() { CheckOnClick = true };
    private readonly System.Windows.Forms.ListView _listPlayerSkills = new()
    {
        View = System.Windows.Forms.View.Details,
        FullRowSelect = true,
        HideSelection = false,
        MultiSelect = false,
        HeaderStyle = System.Windows.Forms.ColumnHeaderStyle.Nonclickable,
    };
    private readonly System.Windows.Forms.ListView _listLiveInventory = new()
    {
        View = System.Windows.Forms.View.Details,
        FullRowSelect = true,
        HideSelection = false,
    };
    private readonly System.Windows.Forms.ListView _listActiveBuffs = new()
    {
        View = System.Windows.Forms.View.Details,
        FullRowSelect = true,
        HideSelection = false,
        HeaderStyle = System.Windows.Forms.ColumnHeaderStyle.Nonclickable,
    };
    private readonly System.Windows.Forms.ListBox _listBuffSkills = new();
    private readonly System.Windows.Forms.ListView _listLiveParty = new()
    {
        View = System.Windows.Forms.View.Details,
        FullRowSelect = true,
        HideSelection = false,
    };
    private readonly NumUpDown _numBuffSkillId = CreateNum(0, int.MaxValue);
    private readonly List<uint> _buffSkillIds = new();
    private readonly Dictionary<int, List<uint>> _attackMatrix = new();
    private int _activeRarityIndex;

    // Town & Buffs tab
    private readonly System.Windows.Forms.TextBox _txtTownPotionGroup = new();
    private readonly System.Windows.Forms.TextBox _txtTownStableGroup = new();
    private readonly System.Windows.Forms.TextBox _txtTownProtectorGroup = new();
    private readonly System.Windows.Forms.TextBox _txtTownWeaponGroup = new();
    private readonly System.Windows.Forms.TextBox _txtTownAccessoryGroup = new();
    private readonly SDUI.Controls.ComboBox _comboLiveItems = new();
    private readonly SDUI.Controls.ComboBox _comboItemTarget = new();
    private readonly System.Windows.Forms.TextBox _txtBuffGroups = new();
    private readonly System.Windows.Forms.TextBox _txtBuffSelectedGroup = new();
    private readonly SDUI.Controls.CheckBox _chkBuffHideLower = new();
    private readonly System.Windows.Forms.ListBox _listBuffMembers = new();
    private readonly System.Windows.Forms.TextBox _txtBuffMemberName = new();
    private readonly System.Windows.Forms.TextBox _txtBuffMemberGroup = new();
    private readonly System.Windows.Forms.TextBox _txtBuffMemberIds = new();
    private readonly SDUI.Controls.ComboBox _comboLiveParty = new();
    private readonly List<BuffingPartyMember> _buffMembers = new();

    // Routes & Lure + Multi-Area tab
    private readonly System.Windows.Forms.ListBox _listTrainingAreas = new();
    private readonly System.Windows.Forms.TextBox _txtNewAreaName = new();
    private readonly NumUpDown _numLureRegion = CreateNum(0, 65535);
    private readonly NumUpDown _numLureX = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numLureY = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numLureZ = CreateDecimalNum(-50000, 50000);
    private readonly NumUpDown _numLureRadius = CreateNum(1, 300);
    private readonly SDUI.Controls.ComboBox _comboRouteListName = new();
    private readonly System.Windows.Forms.TextBox _txtNewRouteList = new();
    private readonly System.Windows.Forms.TextBox _txtRouteScripts = new();
    private readonly List<TrainingAreaConfig> _trainingAreas = new();
    private readonly Dictionary<string, List<string>> _routeScripts = new(StringComparer.OrdinalIgnoreCase);
    private int _activeAreaIndex;
    private string _activeRouteKey = string.Empty;

    private void BuildLiveDataBar()
    {
        _btnQueryLive.Text = "Query Live Data";
        _btnQueryLive.Bounds = new Rectangle(16, 36, 128, 25);
        _btnQueryLive.FlatStyle = FlatStyle.Flat;
        _btnQueryLive.FlatAppearance.BorderSize = 0;
        _btnQueryLive.Tag = "private";
        _btnQueryLive.Enabled = _liveDataProvider != null;
        _btnQueryLive.Click += async (_, _) => await QueryLiveDataAsync();

        if (_liveDataProvider != null)
            _lblLiveStatus.Text = "Offline — click 'Query Live Data' when logged in. Manual editing stays available.";
        else
            _lblLiveStatus.Text = "Offline preview — connect a live session for skills, party, items, and coords.";
        _lblLiveStatus.Font = UiDesignTokens.GetFont(UiFontRole.Caption);
        _lblLiveStatus.TextAlign = ContentAlignment.MiddleLeft;
        _lblLiveStatus.Bounds = new Rectangle(152, 36, 960 - 168, 25);
        _lblLiveStatus.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _contentPanel.Controls.Add(_btnQueryLive);
        _contentPanel.Controls.Add(_lblLiveStatus);
    }

    private TabPage BuildSkillMatrixTab()
    {
        var page = CreateTabPage("Attacking skills");
        var panel = CreateColumnPanel(page, 14, 14, 840, 470);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddSectionLabel(panel, "Attacking Skills — select monster type, then order the skills to use", 0);
        _comboMatrixRarity.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboMatrixRarity.Items.AddRange(SkillRarityNames);
        _comboMatrixRarity.SelectedIndex = 0;
        _comboMatrixRarity.Bounds = new Rectangle(0, 28, 300, 26);
        _comboMatrixRarity.SelectedIndexChanged += (_, _) => OnMatrixRarityChanged();
        panel.Controls.Add(_comboMatrixRarity);

        _listMatrixSkills.Bounds = new Rectangle(0, 64, panel.Width - 142, 270);
        _listMatrixSkills.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _listMatrixSkills.IntegralHeight = false;
        panel.Controls.Add(_listMatrixSkills);

        var buttonX = panel.Width - 130;
        AddSmallButton(panel, "Move Up", buttonX, 64, 120, (_, _) => MoveMatrixSkill(-1)).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(panel, "Move Down", buttonX, 96, 120, (_, _) => MoveMatrixSkill(1)).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(panel, "Remove", buttonX, 128, 120, (_, _) => RemoveSelectedMatrixSkill()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;

        AddSectionLabel(panel, "Add Skill ID (manual/offline editing)", 348);
        _numMatrixSkillId.Bounds = new Rectangle(0, 374, 180, 26);
        panel.Controls.Add(_numMatrixSkillId);
        AddSmallButton(panel, "Add Attack", 190, 372, 130, (_, _) => AddMatrixSkill((uint)_numMatrixSkillId.Value));

        var note = new System.Windows.Forms.Label
        {
            Text = "Attack order and per-monster-type lists are saved only to this character's profile.",
            Bounds = new Rectangle(0, 414, panel.Width - 10, 36),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        panel.Controls.Add(note);
        return page;
    }

    private TabPage BuildBuffSkillsTab()
    {
        var page = CreateTabPage("Buffing skills");
        var panel = CreateColumnPanel(page, 14, 14, 840, 470);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        AddSectionLabel(panel, "Buffing Skills — maintain the selected cast order", 0);

        _listBuffSkills.Bounds = new Rectangle(0, 28, panel.Width - 142, 292);
        _listBuffSkills.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _listBuffSkills.IntegralHeight = false;
        panel.Controls.Add(_listBuffSkills);

        var buttonX = panel.Width - 130;
        AddSmallButton(panel, "Move Up", buttonX, 28, 120, (_, _) => MoveBuffSkill(-1)).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(panel, "Move Down", buttonX, 60, 120, (_, _) => MoveBuffSkill(1)).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(panel, "Remove", buttonX, 92, 120, (_, _) => RemoveBuffSkill()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;

        AddSectionLabel(panel, "Add Skill ID (manual/offline editing)", 334);
        _numBuffSkillId.Bounds = new Rectangle(0, 360, 180, 26);
        panel.Controls.Add(_numBuffSkillId);
        AddSmallButton(panel, "Add Buff", 190, 358, 130, (_, _) => AddBuffSkill((uint)_numBuffSkillId.Value));
        return page;
    }

    private TabPage BuildPlayerSkillsTab()
    {
        var page = CreateTabPage("Player skills");
        var panel = CreateColumnPanel(page, 14, 14, 840, 470);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddCheckAt(panel, _chkShowAttacks, "Attacks", 0, 0, 96);
        AddCheckAt(panel, _chkShowBuffs, "Buffs", 102, 0, 86);
        AddCheckAt(panel, _chkHideLowerLevelSkills, "Hide lower-level skills", 194, 0, 200);
        _chkShowAttacks.CheckedChanged += (_, _) => RefreshLiveSkillLists();
        _chkShowBuffs.CheckedChanged += (_, _) => RefreshLiveSkillLists();
        _chkHideLowerLevelSkills.CheckedChanged += (_, _) => RefreshLiveSkillLists();

        _listPlayerSkills.Columns.Add("Name", 480);
        _listPlayerSkills.Columns.Add("Level", 80);
        _listPlayerSkills.Columns.Add("Type", 100);
        _listPlayerSkills.Bounds = new Rectangle(0, 32, panel.Width, 330);
        _listPlayerSkills.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        panel.Controls.Add(_listPlayerSkills);

        var btnY = 374;
        AddSmallButton(panel, "Add to Attacks", 0, btnY, 130, (_, _) => AddLiveSkillToMatrix());
        AddSmallButton(panel, "Add to Buffs", 138, btnY, 130, (_, _) => AddLiveSkillToBuffs());
        AddSmallButton(panel, "Set Imbue", 276, btnY, 108, (_, _) => SetLiveSkillId(_numImbueId, "Imbue"));
        AddSmallButton(panel, "Set Teleport", 392, btnY, 116, (_, _) => SetLiveSkillId(_numTeleportId, "Teleport"));
        AddSmallButton(panel, "Set Resurrection", 516, btnY, 140, (_, _) => SetLiveSkillId(_numResId, "Resurrection"));

        var hint = new System.Windows.Forms.Label
        {
            Text =
                "Known skills are supplied by the selected bot's live IPC snapshot. Offline, use the ID editors on the skills tabs.",
            Bounds = new Rectangle(0, 414, panel.Width - 10, 38),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        panel.Controls.Add(hint);
        return page;
    }

    private TabPage BuildActiveBuffsTab()
    {
        var page = CreateTabPage("Active buffs");
        var panel = CreateColumnPanel(page, 14, 14, 840, 470);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _listActiveBuffs.Columns.Add("Name", 560);
        _listActiveBuffs.Columns.Add("Level", 90);
        _listActiveBuffs.Bounds = new Rectangle(0, 0, panel.Width, 360);
        _listActiveBuffs.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        panel.Controls.Add(_listActiveBuffs);
        var hint = new System.Windows.Forms.Label
        {
            Text =
                "Active buffs are read-only live data. The list is empty while offline; it is never synthesized from configured skills.",
            Bounds = new Rectangle(0, 378, panel.Width - 10, 56),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        panel.Controls.Add(hint);
        return page;
    }

    private TabPage BuildPartyLiveTab()
    {
        var page = CreateTabPage("Party members");
        var panel = CreateColumnPanel(page, 14, 14, 840, 470);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        AddSectionLabel(panel, "Live party members (read-only)", 0);
        _listLiveParty.Columns.Add("Name", 220);
        _listLiveParty.Columns.Add("Level", 60);
        _listLiveParty.Columns.Add("Guild", 180);
        _listLiveParty.Columns.Add("Masteries", 140);
        _listLiveParty.Columns.Add("Location", 180);
        _listLiveParty.Bounds = new Rectangle(0, 28, panel.Width - 10, 320);
        _listLiveParty.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        panel.Controls.Add(_listLiveParty);
        var hint = new System.Windows.Forms.Label
        {
            Text =
                "Query Live Data to refresh. Party membership and game actions are not modified from this isolated editor.",
            Bounds = new Rectangle(0, 362, panel.Width - 10, 50),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        panel.Controls.Add(hint);
        return page;
    }

    private TabPage BuildTownBuffsTab()
    {
        var page = CreateTabPage("Party Buffing");
        var panel = CreateColumnPanel(page, 14, 14, 840, 510);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddSectionLabel(panel, "Party buff groups and member assignments", 0);
        AddField(panel, "Selected Group", _txtBuffSelectedGroup, 28, 250);
        AddCheck(panel, _chkBuffHideLower, "Hide lower-level duplicate skills", 58);
        AddMultilineField(panel, "Groups (one per line)", _txtBuffGroups, 88, 74);

        _listBuffMembers.Bounds = new Rectangle(0, 176, panel.Width - 146, 170);
        _listBuffMembers.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _listBuffMembers.SelectedIndexChanged += (_, _) => OnBuffMemberSelected();
        panel.Controls.Add(_listBuffMembers);
        AddSmallButton(panel, "Remove", panel.Width - 132, 176, 122, (_, _) => RemoveSelectedBuffMember()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;

        _comboLiveParty.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLiveParty.Bounds = new Rectangle(0, 358, 260, 26);
        panel.Controls.Add(_comboLiveParty);
        AddSmallButton(panel, "Use Live Party Member", 270, 358, 170, (_, _) => PickLivePartyMember());
        AddField(panel, "Member Name", _txtBuffMemberName, 390, 250);
        AddField(panel, "Member Group", _txtBuffMemberGroup, 420, 250);
        AddField(panel, "Buff Skill IDs", _txtBuffMemberIds, 450, 250);
        AddSmallButton(panel, "Add / Update", 530, 450, 130, (_, _) => UpsertBuffMember());
        return page;
    }

    private TabPage BuildTrainingAreasTab()
    {
        var page = CreateTabPage("Areas");
        var panel = CreateColumnPanel(page, 14, 14, 860, 460);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddSectionLabel(panel, "Multi-Area Training Spots", 0);
        _listTrainingAreas.Bounds = new Rectangle(0, 26, panel.Width - 146, 180);
        _listTrainingAreas.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _listTrainingAreas.SelectedIndexChanged += (_, _) => OnTrainingAreaSelected();
        panel.Controls.Add(_listTrainingAreas);

        var buttonX = panel.Width - 132;
        AddSmallButton(panel, "Set Active", buttonX, 26, 122, (_, _) => SetSelectedAreaActive()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(panel, "Remove", buttonX, 58, 122, (_, _) => RemoveSelectedArea()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddSmallButton(
            panel,
            "Record Live Position",
            buttonX,
            90,
            122,
            (_, _) => RecordLivePositionToTrainingArea()
        ).Anchor = AnchorStyles.Top | AnchorStyles.Right;

        _txtNewAreaName.PlaceholderText = "New training area name";
        _txtNewAreaName.Bounds = new Rectangle(0, 220, panel.Width - 172, 26);
        _txtNewAreaName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        panel.Controls.Add(_txtNewAreaName);
        AddSmallButton(panel, "Add Area", panel.Width - 160, 218, 150, (_, _) => AddTrainingArea()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        return page;
    }

    private TabPage BuildAvoidanceTab()
    {
        var page = CreateTabPage("Targeting & Avoidance");
        var left = CreateColumnPanel(page, 14, 14, 270, 420);
        var middle = CreateColumnPanel(page, 296, 14, 270, 420);
        var right = CreateColumnPanel(page, 578, 14, 270, 420);

        AddSectionLabel(left, "Avoid these rarities", 0);
        AddSectionLabel(middle, "Prefer these rarities", 0);
        AddSectionLabel(right, "Berserk on these rarities", 0);
        ConfigureRarityList(_listAvoidMonsters, left);
        ConfigureRarityList(_listPreferMonsters, middle);
        ConfigureRarityList(_listBerserkMonsters, right);
        return page;
    }

    private static void ConfigureRarityList(System.Windows.Forms.CheckedListBox list, Control parent)
    {
        list.Items.Clear();
        foreach (MonsterRarity rarity in Enum.GetValues(typeof(MonsterRarity)))
            list.Items.Add(rarity, false);
        list.Bounds = new Rectangle(0, 28, parent.Width - 8, 360);
        list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        parent.Controls.Add(list);
    }

    private static List<MonsterRarity> ReadCheckedRarities(System.Windows.Forms.CheckedListBox list) =>
        list.CheckedItems.Cast<MonsterRarity>().ToList();

    private static void SetCheckedRarities(System.Windows.Forms.CheckedListBox list, IEnumerable<MonsterRarity> values)
    {
        var selected = new HashSet<MonsterRarity>(values ?? Enumerable.Empty<MonsterRarity>());
        for (var i = 0; i < list.Items.Count; i++)
            list.SetItemChecked(i, list.Items[i] is MonsterRarity rarity && selected.Contains(rarity));
    }

    private TabPage BuildLureAreaTab()
    {
        var page = CreateTabPage("Area");
        var panel = CreateColumnPanel(page, 14, 14, 860, 460);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddSectionLabel(panel, "Lure Area Coordinates", 0);
        AddField(panel, "Lure Region ID", _numLureRegion, 28);
        AddField(panel, "Lure Pos X", _numLureX, 58);
        AddField(panel, "Lure Pos Y", _numLureY, 88);
        AddField(panel, "Lure Pos Z", _numLureZ, 118);
        AddField(panel, "Lure Radius", _numLureRadius, 148);
        AddSmallButton(panel, "Record Live Position", 0, 180, 180, (_, _) => RecordLivePositionToLureArea());
        return page;
    }

    private TabPage BuildTradeRoutesTab()
    {
        var page = CreateTabPage("Routes");
        var panel = CreateColumnPanel(page, 14, 14, 860, 460);
        panel.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;

        AddSectionLabel(panel, "Trade Route Scripts", 0);
        _comboRouteListName.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboRouteListName.Bounds = new Rectangle(0, 26, panel.Width - 118, 26);
        _comboRouteListName.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        _comboRouteListName.SelectedIndexChanged += (_, _) => OnRouteListSelectionChanged();
        panel.Controls.Add(_comboRouteListName);
        AddSmallButton(panel, "Remove List", panel.Width - 104, 26, 104, (_, _) => RemoveActiveRouteList()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;

        _txtNewRouteList.PlaceholderText = "New route list name";
        _txtNewRouteList.Bounds = new Rectangle(0, 60, panel.Width - 118, 26);
        _txtNewRouteList.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        panel.Controls.Add(_txtNewRouteList);
        AddSmallButton(panel, "Add Route List", panel.Width - 104, 60, 104, (_, _) => AddRouteList()).Anchor =
            AnchorStyles.Top | AnchorStyles.Right;
        AddMultilineField(panel, "Script Paths", _txtRouteScripts, 98, 260);
        _txtRouteScripts.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        var routeHint = new System.Windows.Forms.Label
        {
            Text = "Enter one route script file path per line. Changes sync with TradeConfig on Save.",
            Bounds = new Rectangle(0, 366, panel.Width - 10, 44),
            Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
        };
        panel.Controls.Add(routeHint);
        return page;
    }

    private void LoadAdvancedConfig(PlayerConfig.PlayerConfigProfile s)
    {
        _attackMatrix.Clear();
        var byRarity = s.Skills?.AttackSkillsByRarity ?? new Dictionary<int, List<uint>>();
        for (var i = 0; i < SkillRarityNames.Length; i++)
        {
            if (byRarity.TryGetValue(i, out var list) && list != null)
                _attackMatrix[i] = new List<uint>(list);
            else
                _attackMatrix[i] = new List<uint>();
        }
        _activeRarityIndex = 0;
        _comboMatrixRarity.SelectedIndex = 0;
        RefreshMatrixList();

        var town = s.Shopping ??= new TownConfig();
        _txtTownPotionGroup.Text = JoinLines(town.PotionGroup);
        _txtTownStableGroup.Text = JoinLines(town.StableGroup);
        _txtTownProtectorGroup.Text = JoinLines(town.ProtectorGroup);
        _txtTownWeaponGroup.Text = JoinLines(town.WeaponGroup);
        _txtTownAccessoryGroup.Text = JoinLines(town.AccessoryGroup);

        var buffing = s.Party?.Buffing ?? new PartyBuffingConfig();
        _txtBuffSelectedGroup.Text = buffing.SelectedGroup;
        _chkBuffHideLower.Checked = buffing.HideLowerSkills;
        _txtBuffGroups.Text = JoinLines(buffing.Groups);
        _buffMembers.Clear();
        if (!string.IsNullOrWhiteSpace(buffing.Members))
        {
            foreach (var raw in buffing.Members.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    _buffMembers.Add(new BuffingPartyMember(raw));
                }
                catch
                {
                    // Skip malformed entries without crashing the dialog.
                }
            }
        }
        RefreshBuffMembersList();

        _trainingAreas.Clear();
        var training = s.Training ??= new TrainingConfig();
        if (training.Areas != null)
        {
            foreach (var a in training.Areas)
            {
                if (a == null)
                    continue;

                _trainingAreas.Add(
                    new TrainingAreaConfig
                    {
                        Name = a.Name,
                        Region = a.Region,
                        X = a.X,
                        Y = a.Y,
                        Z = a.Z,
                        Radius = a.Radius,
                        IsActive = a.IsActive,
                    }
                );
            }
        }
        _activeAreaIndex = _trainingAreas.Count > 0 ? Math.Clamp(training.Index, 0, _trainingAreas.Count - 1) : 0;
        RefreshTrainingAreasList();

        var lureArea = s.Lure?.Area ?? new TrainingAreaConfig();
        _numLureRegion.Value = Clamp(_numLureRegion, lureArea.Region);
        _numLureX.Value = Clamp(_numLureX, (decimal)lureArea.X);
        _numLureY.Value = Clamp(_numLureY, (decimal)lureArea.Y);
        _numLureZ.Value = Clamp(_numLureZ, (decimal)lureArea.Z);
        _numLureRadius.Value = Clamp(_numLureRadius, Math.Max(1, lureArea.Radius));

        _routeScripts.Clear();
        var trade = s.Trade ??= new TradeConfig();
        if (trade.RouteScripts != null)
        {
            foreach (var kv in trade.RouteScripts)
            {
                if (!string.IsNullOrWhiteSpace(kv.Key))
                    _routeScripts[kv.Key] = kv.Value != null ? new List<string>(kv.Value) : new List<string>();
            }
        }
        if (trade.RouteScriptList != null)
        {
            foreach (var listName in trade.RouteScriptList)
            {
                if (!string.IsNullOrWhiteSpace(listName) && !_routeScripts.ContainsKey(listName))
                    _routeScripts[listName] = new List<string>();
            }
        }
        _activeRouteKey = string.Empty;
        RefreshRouteListCombo(trade.SelectedRouteListIndex);
    }

    private bool SaveAdvancedConfig(PlayerConfig.PlayerConfigProfile s)
    {
        CommitCurrentTrainingAreaEdits();
        CommitCurrentRouteScripts();

        var skills = s.Skills ??= new SkillConfig();
        skills.AttackSkillsByRarity = new Dictionary<int, List<uint>>();
        for (var i = 0; i < SkillRarityNames.Length; i++)
        {
            if (_attackMatrix.TryGetValue(i, out var list))
                skills.AttackSkillsByRarity[i] = new List<uint>(list);
        }

        var town = s.Shopping ??= new TownConfig();
        town.PotionGroup = SplitLines(_txtTownPotionGroup.Text);
        town.StableGroup = SplitLines(_txtTownStableGroup.Text);
        town.ProtectorGroup = SplitLines(_txtTownProtectorGroup.Text);
        town.WeaponGroup = SplitLines(_txtTownWeaponGroup.Text);
        town.AccessoryGroup = SplitLines(_txtTownAccessoryGroup.Text);

        var party = s.Party ??= new PartyConfig();
        var buffing = party.Buffing ??= new PartyBuffingConfig();
        if (string.IsNullOrWhiteSpace(_txtBuffSelectedGroup.Text))
            buffing.SelectedGroup = "Default";
        else
            buffing.SelectedGroup = _txtBuffSelectedGroup.Text.Trim();
        buffing.HideLowerSkills = _chkBuffHideLower.Checked;
        var groups = SplitLines(_txtBuffGroups.Text);
        buffing.Groups = groups.Count > 0 ? groups : new List<string> { "Default" };
        var sb = new StringBuilder();
        foreach (var member in _buffMembers)
            sb.Append(member.Serialize());
        buffing.Members = sb.ToString();

        var training = s.Training ??= new TrainingConfig();
        if (_trainingAreas.Count > 0)
        {
            var currentAreaIndex = Math.Clamp(_activeAreaIndex, 0, _trainingAreas.Count - 1);
            _trainingAreas[currentAreaIndex].Name = _txtAreaName.Text.Trim();
            _trainingAreas[currentAreaIndex].Region = (ushort)_numRegion.Value;
            _trainingAreas[currentAreaIndex].X = (float)_numAreaX.Value;
            _trainingAreas[currentAreaIndex].Y = (float)_numAreaY.Value;
            _trainingAreas[currentAreaIndex].Z = (float)_numAreaZ.Value;
            _trainingAreas[currentAreaIndex].Radius = (int)_numRadius.Value;

            var nextAreas = new List<TrainingAreaConfig>(_trainingAreas.Count);
            for (var idx = 0; idx < _trainingAreas.Count; idx++)
            {
                var a = _trainingAreas[idx];
                nextAreas.Add(
                    new TrainingAreaConfig
                    {
                        Name = a.Name,
                        Region = a.Region,
                        X = a.X,
                        Y = a.Y,
                        Z = a.Z,
                        Radius = a.Radius,
                        IsActive = idx == _activeAreaIndex,
                    }
                );
            }

            training.Areas = nextAreas;
            training.Index = Math.Clamp(_activeAreaIndex, 0, training.Areas.Count - 1);
        }

        var lure = s.Lure ??= new LureConfig();
        lure.Area ??= new TrainingAreaConfig();
        lure.Area.Region = (ushort)_numLureRegion.Value;
        lure.Area.X = (float)_numLureX.Value;
        lure.Area.Y = (float)_numLureY.Value;
        lure.Area.Z = (float)_numLureZ.Value;
        lure.Area.Radius = (int)_numLureRadius.Value;

        var trade = s.Trade ??= new TradeConfig();
        trade.RouteScripts = new Dictionary<string, List<string>>();
        trade.RouteScriptList = new List<string>();
        foreach (var kv in _routeScripts)
        {
            trade.RouteScripts[kv.Key] = new List<string>(kv.Value);
            trade.RouteScriptList.Add(kv.Key);
        }
        trade.SelectedRouteListIndex = Math.Max(0, _comboRouteListName.SelectedIndex);
        return true;
    }

    private async Task QueryLiveDataAsync()
    {
        if (_liveDataProvider == null)
            return;

        _btnQueryLive.Enabled = false;
        _lblLiveStatus.Text = "Querying live game session...";
        try
        {
            var data = await _liveDataProvider();
            if (IsDisposed || Disposing)
                return;

            _lastLiveData = data;
            _configurationContext.UpdateLiveData(data);
            if (_originalTrainingView is ICharacterConfigurationLiveDataConsumer trainingConsumer)
                trainingConsumer.UpdateCharacterConfigurationLiveData(data);
            if (_originalPartyView is ICharacterConfigurationLiveDataConsumer partyConsumer)
                partyConsumer.UpdateCharacterConfigurationLiveData(data);
            if (_originalInventoryView is ICharacterConfigurationLiveDataConsumer inventoryConsumer)
                inventoryConsumer.UpdateCharacterConfigurationLiveData(data);
            if (_originalSkillsView is ICharacterConfigurationLiveDataConsumer skillsConsumer)
                skillsConsumer.UpdateCharacterConfigurationLiveData(data);
            if (_originalProtectionView is ICharacterConfigurationLiveDataConsumer protectionConsumer)
                protectionConsumer.UpdateCharacterConfigurationLiveData(data);
            PopulateLivePickers(data);
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing)
                return;

            _lastLiveData = null;
            _configurationContext.UpdateLiveData(null);
            if (_originalTrainingView is ICharacterConfigurationLiveDataConsumer trainingConsumer)
                trainingConsumer.UpdateCharacterConfigurationLiveData(null);
            if (_originalPartyView is ICharacterConfigurationLiveDataConsumer partyConsumer)
                partyConsumer.UpdateCharacterConfigurationLiveData(null);
            if (_originalInventoryView is ICharacterConfigurationLiveDataConsumer inventoryConsumer)
                inventoryConsumer.UpdateCharacterConfigurationLiveData(null);
            if (_originalSkillsView is ICharacterConfigurationLiveDataConsumer skillsConsumer)
                skillsConsumer.UpdateCharacterConfigurationLiveData(null);
            if (_originalProtectionView is ICharacterConfigurationLiveDataConsumer protectionConsumer)
                protectionConsumer.UpdateCharacterConfigurationLiveData(null);
            PopulateLivePickers(null);
            _lblLiveStatus.Text = $"Live query failed: {ex.Message}";
        }
        finally
        {
            if (!IsDisposed && !Disposing)
                _btnQueryLive.Enabled = true;
        }
    }

    private void PopulateLivePickers(IpcLiveGameDataPayload data)
    {
        _listPlayerSkills.Items.Clear();
        _listActiveBuffs.Items.Clear();
        _listLiveParty.Items.Clear();
        _listLiveInventory.Items.Clear();
        _comboLiveItems.Items.Clear();
        _comboLiveParty.Items.Clear();

        if (data == null || !data.HasLiveSession)
        {
            var offlineMasteryCode = _comboMastery.SelectedItem is LiveMasteryChoice offlineMastery
                ? offlineMastery.Mastery.NameCode
                : _comboMastery.Text;
            _comboMastery.Items.Clear();
            _comboMastery.Text = offlineMasteryCode;
            RefreshLiveSkillLists();
            RefreshMatrixList();
            RefreshBuffSkillList();
            _lblLiveStatus.Text = data?.DataSourceMessage ?? "No active game session.";
            _lblInventoryStatus.Text = data?.DataSourceMessage ?? "Live inventory unavailable.";
            _lblMapPosition.Text = "Live map position unavailable — no active game session.";
            _lblNavMeshPosition.Text = _lblMapPosition.Text;
            return;
        }

        var selectedMasteryCode = _comboMastery.SelectedItem is LiveMasteryChoice selectedMastery
            ? selectedMastery.Mastery.NameCode
            : _comboMastery.Text;
        _comboMastery.BeginUpdate();
        try
        {
            _comboMastery.Items.Clear();
            foreach (
                var mastery in (data.KnownMasteries ?? new List<IpcMasteryInfo>())
                    .OrderByDescending(m => m.Level)
                    .ThenBy(m => m.Name)
            )
            {
                var choice = new LiveMasteryChoice(mastery);
                _comboMastery.Items.Add(choice);
                if (string.Equals(mastery.NameCode, selectedMasteryCode, StringComparison.OrdinalIgnoreCase))
                    _comboMastery.SelectedItem = choice;
            }
            if (_comboMastery.SelectedItem == null)
                _comboMastery.Text = selectedMasteryCode;
        }
        finally
        {
            _comboMastery.EndUpdate();
        }

        foreach (var buff in (data.ActiveBuffs ?? new List<IpcSkillInfo>()).OrderBy(sk => sk.Name))
        {
            var row = new System.Windows.Forms.ListViewItem(buff.Name ?? $"Skill #{buff.Id}") { Tag = buff };
            row.SubItems.Add($"Lv. {buff.Level}");
            _listActiveBuffs.Items.Add(row);
        }

        foreach (var member in data.PartyMembers ?? new List<string>())
            _comboLiveParty.Items.Add(member);

        if (data.LivePartyMembers?.Count > 0)
        {
            foreach (var member in data.LivePartyMembers)
            {
                var row = new System.Windows.Forms.ListViewItem(member.Name ?? string.Empty);
                row.SubItems.Add(member.Level.ToString());
                row.SubItems.Add(member.Guild ?? string.Empty);
                row.SubItems.Add($"{member.MasteryId1}, {member.MasteryId2}");
                row.SubItems.Add(member.Position ?? string.Empty);
                _listLiveParty.Items.Add(row);
            }
        }
        else
        {
            foreach (var member in data.PartyMembers ?? new List<string>())
                _listLiveParty.Items.Add(new System.Windows.Forms.ListViewItem(member));
        }
        if (_comboLiveParty.Items.Count > 0)
            _comboLiveParty.SelectedIndex = 0;

        foreach (var item in (data.InventoryItems ?? new List<IpcItemInfo>()).OrderBy(it => it.Slot))
        {
            _comboLiveItems.Items.Add(new LiveItemChoice(item));
            var row = new System.Windows.Forms.ListViewItem(item.Slot.ToString());
            row.SubItems.Add(item.Name ?? string.Empty);
            row.SubItems.Add(item.CodeName ?? string.Empty);
            row.SubItems.Add(item.Amount.ToString());
            _listLiveInventory.Items.Add(row);
        }
        if (_comboLiveItems.Items.Count > 0)
            _comboLiveItems.SelectedIndex = 0;
        _lblInventoryStatus.Text = data.InventoryTruncated
            ? $"Live: showing {data.InventoryItems?.Count ?? 0} of {data.TotalInventoryCount} items."
            : $"Live: {data.InventoryItems?.Count ?? 0} items for {data.CharacterName}.";

        RefreshLiveSkillLists();
        RefreshMatrixList();
        RefreshBuffSkillList();

        var pos = $"R{data.RegionId} ({data.PosX:F0},{data.PosY:F0},{data.PosZ:F0})";
        _lblMapPosition.Text = $"{data.CharacterName} — {data.CurrentAreaName} — {pos}";
        _lblNavMeshPosition.Text = _lblMapPosition.Text;
        var sk = data.KnownSkills?.Count ?? 0;
        var buffs = data.ActiveBuffs?.Count ?? 0;
        var pm = data.PartyMembers?.Count ?? 0;
        var it = data.InventoryItems?.Count ?? 0;
        var tags = new List<string>();
        if (data.IsStale())
        {
            var age = Math.Max(0, (int)(DateTime.UtcNow - data.CapturedAtUtc).TotalSeconds);
            tags.Add($"STALE {age}s");
        }
        if (data.IsDead)
            tags.Add("DEAD");
        if (data.IsTeleporting)
            tags.Add("TP");
        if (data.IsPartial)
            tags.Add("PARTIAL");
        if (data.InventoryTruncated)
            tags.Add($"INV {it}/{data.TotalInventoryCount}");

        var prefix = data.IsStale() ? "Stale" : "Live";
        var suffix = tags.Count > 0 ? $" [{string.Join(", ", tags)}]" : string.Empty;
        _lblLiveStatus.Text =
            $"{prefix}: {data.CharacterName} @ {data.ServerName} | {pos} | {sk}sk {buffs}buff {pm}pt {it}it{suffix}";
    }

    private void RefreshLiveSkillLists()
    {
        _listPlayerSkills.BeginUpdate();
        try
        {
            _listPlayerSkills.Items.Clear();
            if (_lastLiveData?.HasLiveSession != true)
                return;

            foreach (
                var skill in (_lastLiveData.KnownSkills ?? new List<IpcSkillInfo>())
                    .Where(skill => skill != null && !skill.IsPassive)
                    .OrderBy(skill => skill.MasteryId)
                    .ThenBy(skill => skill.Name)
            )
            {
                if (_chkHideLowerLevelSkills.Checked && skill.IsLowLevel)
                    continue;
                if (skill.IsAttack && !_chkShowAttacks.Checked)
                    continue;
                if (!skill.IsAttack && !_chkShowBuffs.Checked)
                    continue;

                var row = new System.Windows.Forms.ListViewItem(skill.Name ?? $"Skill #{skill.Id}") { Tag = skill };
                row.SubItems.Add($"Lv. {skill.Level}");
                row.SubItems.Add(
                    skill.IsAbility ? "Ability"
                    : skill.IsAttack ? "Attack"
                    : "Other"
                );
                _listPlayerSkills.Items.Add(row);
            }
        }
        finally
        {
            _listPlayerSkills.EndUpdate();
        }
    }

    private void OnMatrixRarityChanged()
    {
        _activeRarityIndex = Math.Clamp(_comboMatrixRarity.SelectedIndex, 0, SkillRarityNames.Length - 1);
        RefreshMatrixList();
    }

    private void RefreshMatrixList()
    {
        _listMatrixSkills.BeginUpdate();
        try
        {
            _listMatrixSkills.Items.Clear();
            if (!_attackMatrix.TryGetValue(_activeRarityIndex, out var list))
                return;

            foreach (var id in list)
            {
                var known = _lastLiveData?.KnownSkills?.FirstOrDefault(skill => skill.Id == id);
                _listMatrixSkills.Items.Add(
                    known != null ? $"{known.Name}  (Lv. {known.Level}, ID {id})" : $"Skill ID {id} (offline)"
                );
            }
        }
        finally
        {
            _listMatrixSkills.EndUpdate();
        }
    }

    private void RefreshBuffSkillList()
    {
        _listBuffSkills.BeginUpdate();
        try
        {
            _listBuffSkills.Items.Clear();
            foreach (var id in _buffSkillIds)
            {
                var known = _lastLiveData?.KnownSkills?.FirstOrDefault(skill => skill.Id == id);
                _listBuffSkills.Items.Add(
                    known != null ? $"{known.Name}  (Lv. {known.Level}, ID {id})" : $"Skill ID {id} (offline)"
                );
            }
        }
        finally
        {
            _listBuffSkills.EndUpdate();
        }
    }

    private void AddMatrixSkill(uint skillId)
    {
        if (skillId == 0)
            return;

        if (!_attackMatrix.TryGetValue(_activeRarityIndex, out var list))
            _attackMatrix[_activeRarityIndex] = list = new List<uint>();

        if (!list.Contains(skillId))
            list.Add(skillId);

        RefreshMatrixList();
    }

    private void MoveMatrixSkill(int delta)
    {
        var idx = _listMatrixSkills.SelectedIndex;
        if (idx < 0 || !_attackMatrix.TryGetValue(_activeRarityIndex, out var list))
            return;

        var target = idx + delta;
        if (target < 0 || target >= list.Count)
            return;

        (list[idx], list[target]) = (list[target], list[idx]);
        RefreshMatrixList();
        _listMatrixSkills.SelectedIndex = target;
    }

    private void RemoveSelectedMatrixSkill()
    {
        var idx = _listMatrixSkills.SelectedIndex;
        if (idx < 0 || !_attackMatrix.TryGetValue(_activeRarityIndex, out var list))
            return;

        list.RemoveAt(idx);
        RefreshMatrixList();
    }

    private void AddBuffSkill(uint skillId)
    {
        if (skillId == 0 || _buffSkillIds.Contains(skillId))
            return;

        _buffSkillIds.Add(skillId);
        RefreshBuffSkillList();
    }

    private void MoveBuffSkill(int delta)
    {
        var idx = _listBuffSkills.SelectedIndex;
        var target = idx + delta;
        if (idx < 0 || target < 0 || target >= _buffSkillIds.Count)
            return;

        (_buffSkillIds[idx], _buffSkillIds[target]) = (_buffSkillIds[target], _buffSkillIds[idx]);
        RefreshBuffSkillList();
        _listBuffSkills.SelectedIndex = target;
    }

    private void RemoveBuffSkill()
    {
        var idx = _listBuffSkills.SelectedIndex;
        if (idx < 0 || idx >= _buffSkillIds.Count)
            return;

        _buffSkillIds.RemoveAt(idx);
        RefreshBuffSkillList();
    }

    private IpcSkillInfo GetSelectedLiveSkill() =>
        _listPlayerSkills.SelectedItems.Count > 0 ? _listPlayerSkills.SelectedItems[0].Tag as IpcSkillInfo : null;

    private void AddLiveSkillToMatrix()
    {
        var skill = GetSelectedLiveSkill();
        if (skill == null)
        {
            MessageBox.Show(this, "Query a logged-in game session and select a learned skill first.", "Live Data");
            return;
        }

        if (!skill.IsAttack)
        {
            MessageBox.Show(this, "Select an attack skill to add it to the attack priority list.", "Skill Type");
            return;
        }

        AddMatrixSkill(skill.Id);
    }

    private void AddLiveSkillToBuffs()
    {
        var skill = GetSelectedLiveSkill();
        if (skill == null)
        {
            MessageBox.Show(this, "Query a logged-in game session and select a learned skill first.", "Live Data");
            return;
        }

        if (skill.IsAttack)
        {
            MessageBox.Show(this, "Select a non-attack skill to add it to the buff list.", "Skill Type");
            return;
        }

        AddBuffSkill(skill.Id);
    }

    private void SetProtectionSkillId(NumUpDown target, string label)
    {
        var skill = GetSelectedLiveSkill();
        if (skill == null)
        {
            MessageBox.Show(
                this,
                $"Query live data and select a skill on Skills > Player Skills to set the {label} skill.",
                "Live Data"
            );
            return;
        }

        if (skill.IsPassive)
        {
            MessageBox.Show(this, "Passive skills cannot be assigned to recovery automation.", "Skill Type");
            return;
        }

        target.Value = Clamp(target, skill.Id);
    }

    private void SetLiveSkillId(NumUpDown target, string label)
    {
        var skill = GetSelectedLiveSkill();
        if (skill == null)
        {
            MessageBox.Show(this, $"Query a logged-in game session and select a learned {label} skill.", "Live Data");
            return;
        }

        target.Value = Clamp(target, skill.Id);
    }

    private void AppendLiveItemToList()
    {
        if (_comboLiveItems.SelectedItem is not LiveItemChoice choice)
        {
            MessageBox.Show(this, "Query a logged-in game session first to load live inventory items.", "Live Data");
            return;
        }

        var token = !string.IsNullOrWhiteSpace(choice.Item.CodeName) ? choice.Item.CodeName : choice.Item.Name;
        var targetBox = _txtSellList;
        var selectedTarget = _comboItemTarget.SelectedItem as string;
        if (selectedTarget == "StoreList")
            targetBox = _txtStoreList;
        else if (selectedTarget == "PickupList")
            targetBox = _txtPickupList;
        else if (selectedTarget == "TrainplaceItems")
            targetBox = _txtInvTrainItems;
        else if (selectedTarget == "AutoUseItems")
            targetBox = _txtInvAutoUse;

        var lines = SplitLines(targetBox.Text);
        if (!lines.Contains(token, StringComparer.OrdinalIgnoreCase))
        {
            lines.Add(token);
            targetBox.Text = JoinLines(lines);
        }
    }

    private void RefreshBuffMembersList()
    {
        _listBuffMembers.BeginUpdate();
        try
        {
            _listBuffMembers.Items.Clear();
            foreach (var member in _buffMembers)
                _listBuffMembers.Items.Add($"{member.Name} [{member.Group}] : {string.Join(",", member.Buffs)}");
        }
        finally
        {
            _listBuffMembers.EndUpdate();
        }
    }

    private void OnBuffMemberSelected()
    {
        var idx = _listBuffMembers.SelectedIndex;
        if (idx < 0 || idx >= _buffMembers.Count)
            return;

        var member = _buffMembers[idx];
        _txtBuffMemberName.Text = member.Name;
        _txtBuffMemberGroup.Text = member.Group;
        _txtBuffMemberIds.Text = string.Join(", ", member.Buffs);
    }

    private void PickLivePartyMember()
    {
        if (_comboLiveParty.SelectedItem is string name && !string.IsNullOrWhiteSpace(name))
            _txtBuffMemberName.Text = name;
        else
            MessageBox.Show(this, "No live party members available. Query an active session in a party.", "Live Data");
    }

    private void UpsertBuffMember()
    {
        var name = _txtBuffMemberName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;

        if (!TryParseSkillIds(_txtBuffMemberIds.Text, out var buffIds, out var badToken))
        {
            MessageBox.Show(this, $"Invalid buff skill ID '{badToken}'.", "Invalid Skill IDs");
            return;
        }

        var group = string.IsNullOrWhiteSpace(_txtBuffMemberGroup.Text) ? "Default" : _txtBuffMemberGroup.Text.Trim();
        var existing = _buffMembers.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            existing.Group = group;
            existing.Buffs = buffIds;
        }
        else
        {
            _buffMembers.Add(
                new BuffingPartyMember
                {
                    Name = name,
                    Group = group,
                    Buffs = buffIds,
                }
            );
        }

        RefreshBuffMembersList();
    }

    private void RemoveSelectedBuffMember()
    {
        var idx = _listBuffMembers.SelectedIndex;
        if (idx < 0 || idx >= _buffMembers.Count)
            return;

        _buffMembers.RemoveAt(idx);
        RefreshBuffMembersList();
    }

    private void CommitCurrentTrainingAreaEdits()
    {
        if (_trainingAreas.Count == 0)
        {
            if (string.IsNullOrWhiteSpace(_txtAreaName.Text))
                return;

            _trainingAreas.Add(new TrainingAreaConfig { IsActive = true });
            _activeAreaIndex = 0;
        }

        var idx = Math.Clamp(_activeAreaIndex, 0, _trainingAreas.Count - 1);
        var area = _trainingAreas[idx];
        area.Name = _txtAreaName.Text.Trim();
        area.Region = (ushort)_numRegion.Value;
        area.X = (float)_numAreaX.Value;
        area.Y = (float)_numAreaY.Value;
        area.Z = (float)_numAreaZ.Value;
        area.Radius = (int)_numRadius.Value;
        area.IsActive = true;
    }

    private void RefreshTrainingAreasList()
    {
        _listTrainingAreas.BeginUpdate();
        try
        {
            _listTrainingAreas.Items.Clear();
            for (var i = 0; i < _trainingAreas.Count; i++)
            {
                var a = _trainingAreas[i];
                var tag = i == _activeAreaIndex ? " [Active]" : string.Empty;
                var label = string.IsNullOrWhiteSpace(a.Name) ? $"Area {i + 1}" : a.Name;
                _listTrainingAreas.Items.Add($"{label}{tag} — R{a.Region} ({a.X:F0},{a.Y:F0}) r={a.Radius}");
            }
        }
        finally
        {
            _listTrainingAreas.EndUpdate();
        }
    }

    private void OnTrainingAreaSelected()
    {
        var idx = _listTrainingAreas.SelectedIndex;
        if (idx < 0 || idx >= _trainingAreas.Count || idx == _activeAreaIndex)
            return;

        CommitCurrentTrainingAreaEdits();
        _activeAreaIndex = idx;
        var a = _trainingAreas[idx];
        _txtAreaName.Text = a.Name;
        _numRegion.Value = Clamp(_numRegion, a.Region);
        _numAreaX.Value = Clamp(_numAreaX, (decimal)a.X);
        _numAreaY.Value = Clamp(_numAreaY, (decimal)a.Y);
        _numAreaZ.Value = Clamp(_numAreaZ, (decimal)a.Z);
        _numRadius.Value = Clamp(_numRadius, a.Radius);
        RefreshTrainingAreasList();
    }

    private void SetSelectedAreaActive()
    {
        if (_listTrainingAreas.SelectedIndex < 0)
            return;

        OnTrainingAreaSelected();
    }

    private void AddTrainingArea()
    {
        CommitCurrentTrainingAreaEdits();
        var name = _txtNewAreaName.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = $"Area {_trainingAreas.Count + 1}";

        var next = new TrainingAreaConfig
        {
            Name = name,
            Region = (ushort)_numRegion.Value,
            X = (float)_numAreaX.Value,
            Y = (float)_numAreaY.Value,
            Z = (float)_numAreaZ.Value,
            Radius = (int)_numRadius.Value,
            IsActive = true,
        };
        _trainingAreas.Add(next);
        _activeAreaIndex = _trainingAreas.Count - 1;
        _txtAreaName.Text = next.Name;
        _txtNewAreaName.Text = string.Empty;
        RefreshTrainingAreasList();
    }

    private void RemoveSelectedArea()
    {
        var idx = _listTrainingAreas.SelectedIndex;
        if (idx < 0 || idx >= _trainingAreas.Count)
            return;

        _trainingAreas.RemoveAt(idx);
        _activeAreaIndex = _trainingAreas.Count > 0 ? Math.Clamp(_activeAreaIndex, 0, _trainingAreas.Count - 1) : 0;
        RefreshTrainingAreasList();
    }

    private void RecordLivePositionToTrainingArea()
    {
        if (_lastLiveData == null || !_lastLiveData.HasLiveSession)
        {
            MessageBox.Show(this, "Query a logged-in game session first to record real coordinates.", "Live Data");
            return;
        }

        _numRegion.Value = Clamp(_numRegion, _lastLiveData.RegionId);
        _numAreaX.Value = Clamp(_numAreaX, (decimal)_lastLiveData.PosX);
        _numAreaY.Value = Clamp(_numAreaY, (decimal)_lastLiveData.PosY);
        _numAreaZ.Value = Clamp(_numAreaZ, (decimal)_lastLiveData.PosZ);
        if (string.IsNullOrWhiteSpace(_txtAreaName.Text))
            _txtAreaName.Text = $"Spot R{_lastLiveData.RegionId}";

        CommitCurrentTrainingAreaEdits();
        RefreshTrainingAreasList();
    }

    private void RecordLivePositionToLureArea()
    {
        if (_lastLiveData == null || !_lastLiveData.HasLiveSession)
        {
            MessageBox.Show(this, "Query a logged-in game session first to record real coordinates.", "Live Data");
            return;
        }

        _numLureRegion.Value = Clamp(_numLureRegion, _lastLiveData.RegionId);
        _numLureX.Value = Clamp(_numLureX, (decimal)_lastLiveData.PosX);
        _numLureY.Value = Clamp(_numLureY, (decimal)_lastLiveData.PosY);
        _numLureZ.Value = Clamp(_numLureZ, (decimal)_lastLiveData.PosZ);
    }

    private void CommitCurrentRouteScripts()
    {
        if (!string.IsNullOrWhiteSpace(_activeRouteKey) && _routeScripts.ContainsKey(_activeRouteKey))
            _routeScripts[_activeRouteKey] = SplitLines(_txtRouteScripts.Text);
    }

    private void RefreshRouteListCombo(int preferredIndex)
    {
        _comboRouteListName.Items.Clear();
        foreach (var key in _routeScripts.Keys)
            _comboRouteListName.Items.Add(key);

        if (_comboRouteListName.Items.Count == 0)
        {
            _activeRouteKey = string.Empty;
            _txtRouteScripts.Text = string.Empty;
            return;
        }

        var idx = Math.Clamp(preferredIndex, 0, _comboRouteListName.Items.Count - 1);
        _comboRouteListName.SelectedIndex = idx;
    }

    private void OnRouteListSelectionChanged()
    {
        CommitCurrentRouteScripts();
        var nextKey = _comboRouteListName.SelectedItem as string ?? string.Empty;
        _activeRouteKey = nextKey;
        if (!string.IsNullOrWhiteSpace(nextKey) && _routeScripts.TryGetValue(nextKey, out var paths))
            _txtRouteScripts.Text = JoinLines(paths);
        else
            _txtRouteScripts.Text = string.Empty;
    }

    private void AddRouteList()
    {
        CommitCurrentRouteScripts();
        var name = _txtNewRouteList.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            return;

        if (!_routeScripts.ContainsKey(name))
            _routeScripts[name] = new List<string>();

        _txtNewRouteList.Text = string.Empty;
        RefreshRouteListCombo(_routeScripts.Keys.ToList().IndexOf(name));
    }

    private void RemoveActiveRouteList()
    {
        if (string.IsNullOrWhiteSpace(_activeRouteKey))
            return;

        _routeScripts.Remove(_activeRouteKey);
        _activeRouteKey = string.Empty;
        RefreshRouteListCombo(0);
    }

    private void ApplyAdvancedTheme(UiPalette palette)
    {
        _btnQueryLive.BackColor = _liveDataProvider != null ? palette.Info : palette.Surface;
        _btnQueryLive.ForeColor = _liveDataProvider != null ? Color.White : palette.TextSecondary;
        _lblLiveStatus.BackColor = palette.AppBackground;
        _lblLiveStatus.ForeColor = _lastLiveData?.HasLiveSession == true ? palette.Success : palette.TextSecondary;
    }

    private static System.Windows.Forms.Button AddSmallButton(
        Control parent,
        string text,
        int x,
        int y,
        int width,
        EventHandler onClick
    )
    {
        var btn = new System.Windows.Forms.Button
        {
            Text = text,
            Bounds = new Rectangle(x, y, width, 26),
            FlatStyle = FlatStyle.Flat,
        };
        btn.FlatAppearance.BorderSize = 1;
        btn.Click += onClick;
        parent.Controls.Add(btn);
        return btn;
    }

    private sealed class LiveMasteryChoice
    {
        public IpcMasteryInfo Mastery { get; }

        public LiveMasteryChoice(IpcMasteryInfo mastery) => Mastery = mastery;

        public override string ToString() => $"{Mastery.Name} (Lv. {Mastery.Level})";
    }

    private sealed class LiveItemChoice
    {
        public IpcItemInfo Item { get; }

        public LiveItemChoice(IpcItemInfo item) => Item = item;

        public override string ToString() => $"[{Item.Slot}] {Item.Name} x{Item.Amount} ({Item.CodeName})";
    }
}

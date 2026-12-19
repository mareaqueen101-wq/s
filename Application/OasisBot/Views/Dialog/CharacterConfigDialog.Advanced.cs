using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Config.PlayerConfigProfile;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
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
    private readonly System.Windows.Forms.Button _btnQueryLive = new();
    private readonly System.Windows.Forms.Label _lblLiveStatus = new();

    private IpcLiveGameDataPayload _lastLiveData;

    // Skill Matrix tab
    private readonly SDUI.Controls.ComboBox _comboMatrixRarity = new();
    private readonly System.Windows.Forms.ListBox _listMatrixSkills = new();
    private readonly NumUpDown _numMatrixSkillId = CreateNum(0, int.MaxValue);
    private readonly SDUI.Controls.ComboBox _comboLiveSkills = new();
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
        var page = CreateTabPage("Skill Matrix");
        var left = CreateColumnPanel(page, 14, 14, 420, 450);
        var right = CreateColumnPanel(page, 450, 14, 440, 450);

        AddSectionLabel(left, "Attack Skill Priority by Monster Rarity", 0);
        _comboMatrixRarity.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboMatrixRarity.Items.AddRange(SkillRarityNames);
        _comboMatrixRarity.SelectedIndex = 0;
        _comboMatrixRarity.Bounds = new Rectangle(0, 26, 260, 24);
        _comboMatrixRarity.SelectedIndexChanged += (_, _) => OnMatrixRarityChanged();
        left.Controls.Add(_comboMatrixRarity);

        _listMatrixSkills.Bounds = new Rectangle(0, 58, 300, 260);
        left.Controls.Add(_listMatrixSkills);

        AddSmallButton(left, "Move Up", 310, 58, 96, (_, _) => MoveMatrixSkill(-1));
        AddSmallButton(left, "Move Down", 310, 90, 96, (_, _) => MoveMatrixSkill(1));
        AddSmallButton(left, "Remove", 310, 122, 96, (_, _) => RemoveSelectedMatrixSkill());

        AddSectionLabel(left, "Add Skill ID Manually", 332);
        _numMatrixSkillId.Bounds = new Rectangle(0, 358, 170, 24);
        left.Controls.Add(_numMatrixSkillId);
        AddSmallButton(left, "Add to Rarity", 178, 356, 122, (_, _) => AddMatrixSkill((uint)_numMatrixSkillId.Value));

        AddSectionLabel(right, "Live Learned Skills (requires active game session)", 0);
        _comboLiveSkills.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLiveSkills.Bounds = new Rectangle(0, 26, 420, 24);
        right.Controls.Add(_comboLiveSkills);

        AddSmallButton(right, "Add Attack -> Rarity", 0, 60, 140, (_, _) => AddLiveSkillToMatrix());
        AddSmallButton(right, "Add to Buff List", 148, 60, 132, (_, _) => AddLiveSkillToBuffs());
        AddSmallButton(right, "Set Imbue", 288, 60, 132, (_, _) => SetLiveSkillId(_numImbueId, "Imbue"));
        AddSmallButton(right, "Set Teleport", 0, 92, 140, (_, _) => SetLiveSkillId(_numTeleportId, "Teleport"));
        AddSmallButton(right, "Set Resurrection", 148, 92, 132, (_, _) => SetLiveSkillId(_numResId, "Resurrection"));

        var note = new System.Windows.Forms.Label
        {
            Text =
                "Rarity indices match RSBot.Skills (0=General .. 9=Event).\r\n"
                + "No placeholder skills are generated when offline; enter IDs manually or query a logged-in session.",
            Bounds = new Rectangle(0, 138, 420, 56),
        };
        right.Controls.Add(note);

        return page;
    }

    private TabPage BuildTownBuffsTab()
    {
        var page = CreateTabPage("Town & Buffs");
        var left = CreateColumnPanel(page, 14, 14, 420, 460);
        var right = CreateColumnPanel(page, 450, 14, 440, 460);

        AddSectionLabel(left, "Town NPC & Inventory Category Groups (one per line)", 0);
        AddMultilineField(left, "Potion Group", _txtTownPotionGroup, 26, 48);
        AddMultilineField(left, "Stable Group", _txtTownStableGroup, 80, 48);
        AddMultilineField(left, "Protector Group", _txtTownProtectorGroup, 134, 48);
        AddMultilineField(left, "Weapon Group", _txtTownWeaponGroup, 188, 48);
        AddMultilineField(left, "Accessory Group", _txtTownAccessoryGroup, 242, 48);

        AddSectionLabel(left, "Add Live Inventory Item (requires active session)", 306);
        _comboLiveItems.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLiveItems.Bounds = new Rectangle(0, 332, 248, 24);
        left.Controls.Add(_comboLiveItems);
        _comboItemTarget.DropDownStyle = ComboBoxStyle.DropDownList;
        object[] itemTargets = { "SellList", "StoreList", "PickupList", "TrainplaceItems", "AutoUseItems" };
        _comboItemTarget.Items.AddRange(itemTargets);
        _comboItemTarget.SelectedIndex = 0;
        _comboItemTarget.Bounds = new Rectangle(254, 332, 152, 24);
        left.Controls.Add(_comboItemTarget);
        AddSmallButton(left, "Append Item CodeName", 0, 364, 174, (_, _) => AppendLiveItemToList());

        AddSectionLabel(right, "Party Buffing Groups & Member Matrix", 0);
        AddField(right, "Selected Group", _txtBuffSelectedGroup, 26);
        AddCheck(right, _chkBuffHideLower, "Hide lower-level duplicate skills", 56);
        AddMultilineField(right, "Groups", _txtBuffGroups, 82, 46);

        _listBuffMembers.Bounds = new Rectangle(0, 138, 326, 128);
        _listBuffMembers.SelectedIndexChanged += (_, _) => OnBuffMemberSelected();
        right.Controls.Add(_listBuffMembers);
        AddSmallButton(right, "Remove", 334, 138, 92, (_, _) => RemoveSelectedBuffMember());

        _comboLiveParty.DropDownStyle = ComboBoxStyle.DropDownList;
        _comboLiveParty.Bounds = new Rectangle(0, 274, 248, 24);
        right.Controls.Add(_comboLiveParty);
        AddSmallButton(right, "Use Party Member", 254, 272, 172, (_, _) => PickLivePartyMember());

        AddField(right, "Member Name", _txtBuffMemberName, 306);
        AddField(right, "Member Group", _txtBuffMemberGroup, 336);
        AddField(right, "Buff Skill IDs", _txtBuffMemberIds, 366);
        AddSmallButton(right, "Add / Update Member", 0, 398, 172, (_, _) => UpsertBuffMember());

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

        // Single writer for the areas list: the editor state always wins, including when the user
        // removed every area (which must clear the stored list instead of resurrecting it).
        var training = s.Training ??= new TrainingConfig();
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
        training.Index = nextAreas.Count > 0 ? Math.Clamp(_activeAreaIndex, 0, nextAreas.Count - 1) : 0;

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
            PopulateLivePickers(data);
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing)
                return;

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
        _comboLiveSkills.Items.Clear();
        _comboLiveItems.Items.Clear();
        _comboLiveParty.Items.Clear();

        if (data == null || !data.HasLiveSession)
        {
            _lblLiveStatus.Text = data?.DataSourceMessage ?? "No active game session.";
            return;
        }

        foreach (var skill in data.KnownSkills.Where(sk => !sk.IsPassive).OrderBy(sk => sk.Name))
            _comboLiveSkills.Items.Add(new LiveSkillChoice(skill));
        if (_comboLiveSkills.Items.Count > 0)
            _comboLiveSkills.SelectedIndex = 0;

        foreach (var item in data.InventoryItems.OrderBy(it => it.Slot))
            _comboLiveItems.Items.Add(new LiveItemChoice(item));
        if (_comboLiveItems.Items.Count > 0)
            _comboLiveItems.SelectedIndex = 0;

        foreach (var member in data.PartyMembers)
            _comboLiveParty.Items.Add(member);
        if (_comboLiveParty.Items.Count > 0)
            _comboLiveParty.SelectedIndex = 0;

        var pos = $"R{data.RegionId} ({data.PosX:F0},{data.PosY:F0})";
        var sk = data.KnownSkills.Count;
        var pm = data.PartyMembers.Count;
        var it = data.InventoryItems.Count;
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
            $"{prefix}: {data.CharacterName} @ {data.ServerName} | {pos} | {sk}sk {pm}pt {it}it{suffix}";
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
                var known = _lastLiveData?.KnownSkills.FirstOrDefault(s => s.Id == id);
                _listMatrixSkills.Items.Add(known != null ? $"{id} — {known.Name}" : id.ToString());
            }
        }
        finally
        {
            _listMatrixSkills.EndUpdate();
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
        MarkDirty();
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
        MarkDirty();
    }

    private void RemoveSelectedMatrixSkill()
    {
        var idx = _listMatrixSkills.SelectedIndex;
        if (idx < 0 || !_attackMatrix.TryGetValue(_activeRarityIndex, out var list))
            return;

        list.RemoveAt(idx);
        RefreshMatrixList();
        MarkDirty();
    }

    private void AddLiveSkillToMatrix()
    {
        if (_comboLiveSkills.SelectedItem is not LiveSkillChoice choice)
        {
            MessageBox.Show(this, "Query a logged-in game session first to load real learned skills.", "Live Data");
            return;
        }

        AddMatrixSkill(choice.Skill.Id);
    }

    private void AddLiveSkillToBuffs()
    {
        if (_comboLiveSkills.SelectedItem is not LiveSkillChoice choice)
        {
            MessageBox.Show(this, "Query a logged-in game session first to load real learned skills.", "Live Data");
            return;
        }

        if (TryParseSkillIds(_txtBuffSkills.Text, out var existing, out _) && !existing.Contains(choice.Skill.Id))
        {
            existing.Add(choice.Skill.Id);
            _txtBuffSkills.Text = string.Join(", ", existing);
        }
    }

    private void SetLiveSkillId(NumUpDown target, string label)
    {
        if (_comboLiveSkills.SelectedItem is not LiveSkillChoice choice)
        {
            MessageBox.Show(this, $"Query a logged-in game session first to pick a live {label} skill.", "Live Data");
            return;
        }

        target.Value = Clamp(target, choice.Skill.Id);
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

        // Browsing members fills the editor fields; that must not count as an edit.
        SetSuppressed(() =>
        {
            _txtBuffMemberName.Text = member.Name;
            _txtBuffMemberGroup.Text = member.Group;
            _txtBuffMemberIds.Text = string.Join(", ", member.Buffs);
        });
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
        MarkDirty();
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
        LoadAreaIntoEditor(_trainingAreas[idx]);
        RefreshTrainingAreasList();
        _listTrainingAreas.SelectedIndex = _activeAreaIndex;

        // Selecting a different area changes Training.Index/IsActive on save.
        MarkDirty();
    }

    private void LoadAreaIntoEditor(TrainingAreaConfig area)
    {
        _txtAreaName.Text = area.Name;
        _numRegion.Value = Clamp(_numRegion, area.Region);
        _numAreaX.Value = Clamp(_numAreaX, (decimal)area.X);
        _numAreaY.Value = Clamp(_numAreaY, (decimal)area.Y);
        _numAreaZ.Value = Clamp(_numAreaZ, (decimal)area.Z);
        _numRadius.Value = Clamp(_numRadius, area.Radius);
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
        _listTrainingAreas.SelectedIndex = _activeAreaIndex;
        MarkDirty();
    }

    private void RemoveSelectedArea()
    {
        var idx = _listTrainingAreas.SelectedIndex;
        if (idx < 0 || idx >= _trainingAreas.Count)
            return;

        _trainingAreas.RemoveAt(idx);
        _activeAreaIndex = _trainingAreas.Count > 0 ? Math.Clamp(_activeAreaIndex, 0, _trainingAreas.Count - 1) : 0;

        // Keep the primary-tab controls in sync with the surviving active area; otherwise the
        // removed area's values would be committed into another area on Save, and a removed last
        // area would resurrect itself from the stale name field.
        if (_trainingAreas.Count > 0)
            LoadAreaIntoEditor(_trainingAreas[_activeAreaIndex]);
        else
            ClearPrimaryAreaEditor();

        RefreshTrainingAreasList();
        if (_trainingAreas.Count > 0)
            _listTrainingAreas.SelectedIndex = _activeAreaIndex;

        MarkDirty();
    }

    private void ClearPrimaryAreaEditor()
    {
        _txtAreaName.Text = string.Empty;
        _numRegion.Value = Clamp(_numRegion, 0);
        _numAreaX.Value = Clamp(_numAreaX, 0);
        _numAreaY.Value = Clamp(_numAreaY, 0);
        _numAreaZ.Value = Clamp(_numAreaZ, 0);
        _numRadius.Value = Clamp(_numRadius, _numRadius.Minimum);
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

        // Switching the active route list persists SelectedRouteListIndex on save.
        MarkDirty();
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
        MarkDirty();
    }

    private void RemoveActiveRouteList()
    {
        if (string.IsNullOrWhiteSpace(_activeRouteKey))
            return;

        _routeScripts.Remove(_activeRouteKey);
        _activeRouteKey = string.Empty;
        RefreshRouteListCombo(0);
        MarkDirty();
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

    private sealed class LiveSkillChoice
    {
        public IpcSkillInfo Skill { get; }

        public LiveSkillChoice(IpcSkillInfo skill) => Skill = skill;

        public override string ToString() => $"{Skill.Name} (ID {Skill.Id}, Lv.{Skill.Level})";
    }

    private sealed class LiveItemChoice
    {
        public IpcItemInfo Item { get; }

        public LiveItemChoice(IpcItemInfo item) => Item = item;

        public override string ToString() => $"[{Item.Slot}] {Item.Name} x{Item.Amount} ({Item.CodeName})";
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using SDUI.Controls;
using CheckBox = SDUI.Controls.CheckBox;
using GroupBox = SDUI.Controls.GroupBox;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Items.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    private List<RefShopGroup> _accessoryTrader;
    private List<RefShopGroup> _potionTrader;
    private List<RefShopGroup> _protectorTrader;
    private List<RefShopGroup> _stableKeeper;
    private List<RefShopGroup> _weaponTrader;
    private bool _loadingSettings;
    private readonly CharacterConfigurationContext _configurationContext;
    private System.Action _onLoadGameData;
    private System.Action _onEnterGame;
    private List<string> _scopedSellFilter;
    private List<string> _scopedStoreFilter;
    private List<(string CodeName, bool PickOnlyChar)> _scopedPickupFilter;

    private PlayerConfig.PlayerConfigProfile ConfigurationProfile =>
        _configurationContext?.Profile ?? PlayerConfig.Profile;

    private void SaveConfigurationProfile()
    {
        if (_configurationContext == null)
            PlayerConfig.Save();
    }

    private List<string> SellFilter => _configurationContext == null ? ShoppingManager.SellFilter : _scopedSellFilter;

    private List<string> StoreFilter =>
        _configurationContext == null ? ShoppingManager.StoreFilter : _scopedStoreFilter;

    private List<(string CodeName, bool PickOnlyChar)> PickupFilter =>
        _configurationContext == null ? PickupManager.PickupFilter : _scopedPickupFilter;

    private void SaveFilters()
    {
        if (_configurationContext == null)
        {
            ShoppingManager.SaveFilters();
            return;
        }

        ConfigurationProfile.Shopping.SellList = new List<string>(_scopedSellFilter);
        ConfigurationProfile.Shopping.StoreList = new List<string>(_scopedStoreFilter);
    }

    private void SavePickupFilter()
    {
        if (_configurationContext == null)
        {
            PickupManager.SaveFilter();
            return;
        }

        ConfigurationProfile.Shopping.PickupList = _scopedPickupFilter
            .Select(item => $"{item.CodeName}|{item.PickOnlyChar}")
            .ToList();
    }

    private void AddPickupFilter(string codeName, bool pickOnlyCharacter = false)
    {
        if (_configurationContext == null)
        {
            PickupManager.RemoveFilter(codeName);
            PickupManager.AddFilter(codeName, pickOnlyCharacter);
            return;
        }

        _scopedPickupFilter.RemoveAll(item => item.CodeName == codeName);
        _scopedPickupFilter.Add((codeName, pickOnlyCharacter));
        SavePickupFilter();
    }

    private void RemovePickupFilter(string codeName)
    {
        if (_configurationContext == null)
        {
            PickupManager.RemoveFilter(codeName);
            return;
        }

        _scopedPickupFilter.RemoveAll(item => item.CodeName == codeName);
        SavePickupFilter();
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
        : this(null) { }

    public Main(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        InitializeComponent();
        if (_configurationContext == null)
            SubscribeEvents();
        Disposed += (_, _) => UnsubscribeEvents();

        listShoppingList.SmallImageList = ListViewExtensions.StaticItemsImageList;
        listAvailableProducts.SmallImageList = ListViewExtensions.StaticItemsImageList;

        tabPage1.Resize += (_, _) => LayoutPickupSettings();
        Load += (_, _) => LayoutPickupSettings();
        HandleCreated += (_, _) => LayoutPickupSettings();
        DpiChangedAfterParent += (_, _) => LayoutPickupSettings();
        LayoutPickupSettings();
        if (_configurationContext != null)
        {
            Load += (_, _) =>
            {
                TryLoadReferenceGroups();
                LoadSettings();
            };
        }
    }

    private void LayoutPickupSettings()
    {
        if (IsDisposed || tabPage1 == null || groupBoxGeneral == null || groupBoxOptions == null)
            return;

        var outerPad = this.ScaleLogical(8);
        var innerPad = this.ScaleLogical(16);
        var headerTop = this.ScaleLogical(30);
        var rowH = this.ScaleLogical(26);
        var rowGap = this.ScaleLogical(8);
        var bottomPad = this.ScaleLogical(14);
        var groupGap = this.ScaleLogical(12);
        var groupW = Math.Max(this.ScaleLogical(500), tabPage1.ClientSize.Width - outerPad * 2);
        var groupH = headerTop + rowH * 2 + rowGap + bottomPad;

        // General group: 2 balanced columns x 2 rows (removes Designer Top|Right drift and AutoSize wrapping/clipping).
        groupBoxGeneral.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        groupBoxGeneral.Bounds = new System.Drawing.Rectangle(outerPad, outerPad, groupW, groupH);

        var generalInnerW = Math.Max(this.ScaleLogical(380), groupBoxGeneral.ClientSize.Width - innerPad * 2);
        var generalColGap = this.ScaleLogical(16);
        var generalColW = Math.Max(this.ScaleLogical(180), (generalInnerW - generalColGap) / 2);
        var generalCol2X = innerPad + generalColW + generalColGap;
        var row2Y = headerTop + rowH + rowGap;

        PlacePickupCheck(checkEnableAbilityPet, innerPad, headerTop, generalColW, rowH);
        PlacePickupCheck(checkDontPickupInBerzerk, innerPad, row2Y, generalColW, rowH);
        PlacePickupCheck(cbJustpickmyitems, generalCol2X, headerTop, generalColW, rowH);
        PlacePickupCheck(cbDontPickupWhileBotting, generalCol2X, row2Y, generalColW, rowH);

        // Options group: 3 balanced columns x 2 rows directly beneath General.
        groupBoxOptions.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        groupBoxOptions.Bounds = new System.Drawing.Rectangle(
            outerPad,
            groupBoxGeneral.Bottom + groupGap,
            groupW,
            groupH
        );

        var optionsInnerW = Math.Max(this.ScaleLogical(380), groupBoxOptions.ClientSize.Width - innerPad * 2);
        var optionsColGap = this.ScaleLogical(12);
        var optionsColW = Math.Max(this.ScaleLogical(120), (optionsInnerW - optionsColGap * 2) / 3);
        var optionsCol2X = innerPad + optionsColW + optionsColGap;
        var optionsCol3X = optionsCol2X + optionsColW + optionsColGap;

        PlacePickupCheck(checkPickupGold, innerPad, headerTop, optionsColW, rowH);
        PlacePickupCheck(checkPickupRare, innerPad, row2Y, optionsColW, rowH);
        PlacePickupCheck(checkPickupBlue, optionsCol2X, headerTop, optionsColW, rowH);
        PlacePickupCheck(checkAllEquips, optionsCol2X, row2Y, optionsColW, rowH);
        PlacePickupCheck(checkQuestItems, optionsCol3X, headerTop, optionsColW, rowH);
        PlacePickupCheck(checkEverything, optionsCol3X, row2Y, optionsColW, rowH);
    }

    private static void PlacePickupCheck(CheckBox checkBox, int x, int y, int width, int height)
    {
        if (checkBox == null)
            return;

        checkBox.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        checkBox.AutoSize = false;
        checkBox.Bounds = new System.Drawing.Rectangle(x, y, width, height);
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        _onLoadGameData = OnLoadGameData;
        _onEnterGame = LoadSettings;
        EventManager.SubscribeEvent("OnLoadGameData", _onLoadGameData);
        EventManager.SubscribeEvent("OnEnterGame", _onEnterGame);
    }

    private void UnsubscribeEvents()
    {
        if (_configurationContext != null)
            return;

        if (_onLoadGameData != null)
            EventManager.UnsubscribeEvent("OnLoadGameData", _onLoadGameData);
        if (_onEnterGame != null)
            EventManager.UnsubscribeEvent("OnEnterGame", _onEnterGame);
    }

    private void TryLoadReferenceGroups()
    {
        try
        {
            if (Game.ReferenceManager?.ShopGroups != null)
                LoadGroups();
        }
        catch (Exception ex)
        {
            Log.Debug($"[Items] Reference item groups unavailable in configuration view: {ex.Message}");
        }
    }

    /// <summary>
    ///     Loads the npcs
    /// </summary>
    private void LoadGroups()
    {
        _accessoryTrader = new List<RefShopGroup>();
        _potionTrader = new List<RefShopGroup>();
        _protectorTrader = new List<RefShopGroup>();
        _weaponTrader = new List<RefShopGroup>();
        _stableKeeper = new List<RefShopGroup>();

        foreach (var group in Game.ReferenceManager.ShopGroups)
        {
            if (group.Value.CodeName.Contains("SMITH") && !group.Value.CodeName.Contains("MALL_"))
                _weaponTrader.Add(group.Value);

            if (group.Value.CodeName.Contains("POTION") && !group.Value.CodeName.Contains("MALL_"))
                _potionTrader.Add(group.Value);

            if (group.Value.CodeName.Contains("ARMOR") && !group.Value.CodeName.Contains("MALL_"))
                _protectorTrader.Add(group.Value);

            if (group.Value.CodeName.Contains("ACCESSORY") && !group.Value.CodeName.Contains("MALL_"))
                _accessoryTrader.Add(group.Value);

            if (group.Value.CodeName.Contains("STABLE") && !group.Value.CodeName.Contains("MALL_"))
                _stableKeeper.Add(group.Value);
        }
    }

    /// <summary>
    ///     Populates the product list.
    /// </summary>
    private void PopulateProductList(int index, string filter = "")
    {
        if (index < 0)
            return;

        listAvailableProducts.BeginUpdate();
        listAvailableProducts.Items.Clear();

        List<RefShopGroup> groups;
        switch (index)
        {
            case 0:
                groups = _potionTrader;
                break;

            case 1:
                groups = _stableKeeper;
                break;

            case 2:
                groups = _protectorTrader;
                break;

            case 3:
                groups = _weaponTrader;
                break;

            case 4:
                groups = _accessoryTrader;
                break;

            default:
                return;
        }

        foreach (var group in groups)
        {
            var goods = Game.ReferenceManager.GetRefShopGoods(group);

            if (goods == null)
                continue;

            foreach (var good in goods)
            {
                var tabName = Game.ReferenceManager.GetTranslation(
                    Game.ReferenceManager.GetTab(good.RefTabCodeName).StrID128_Tab
                );

                var lvGroup = new ListViewGroup(tabName) { Name = tabName };
                if (!listAvailableProducts.Groups.Contains(lvGroup))
                    listAvailableProducts.Groups.Add(lvGroup);

                var refPackageItem = Game.ReferenceManager.GetRefPackageItem(good.RefPackageItemCodeName);
                var item = Game.ReferenceManager.GetRefItem(refPackageItem.RefItemCodeName);

                if (item == null)
                    continue;

                if (!checkShowEquipment.Checked && item.TypeID2 == 1)
                    continue;

                var realItemName = item.GetRealName();

                //Apply filters
                if (refPackageItem.RefItemCodeName.Contains("_MALL_"))
                    continue;
                if (filter != "" && !realItemName.Contains(filter))
                    continue;

                var listItem = new ListViewItem(realItemName)
                {
                    Tag = good,
                    Name = item.CodeName,
                    Group = listAvailableProducts.Groups[tabName],
                };
                listItem.LoadItemImageAsync(good);

                if (!listAvailableProducts.Items.ContainsKey(item.CodeName))
                    listAvailableProducts.Items.Add(listItem);
            }
        }

        listAvailableProducts.EndUpdate();
    }

    /// <summary>
    ///     Loads the search result item image.
    /// </summary>
    private async void LoadSearchResultItemImagesAsync()
    {
        listFilter.BeginUpdate();

        foreach (ListViewItem item in listFilter.Items)
        {
            var refItem = (RefObjItem)item.Tag;

            if (!searchImageList.Images.ContainsKey(refItem.CodeName))
                searchImageList.Images.Add(refItem.CodeName, refItem.GetIcon());

            item.ImageKey = refItem.CodeName;
        }

        listFilter.EndUpdate();

        await Task.Yield();
    }

    /// <summary>
    ///     Saves the shopping list.
    /// </summary>
    private void SaveShoppingList()
    {
        if (_configurationContext == null)
        {
            ShoppingManager.ShoppingList.Clear();
            foreach (ListViewGroup group in listShoppingList.Groups)
            {
                var values = GetShoppingGroup(group.Name);
                foreach (ListViewItem item in group.Items)
                {
                    if (
                        item.Tag is not RefShopGood packageItem
                        || ShoppingManager.ShoppingList.ContainsKey(packageItem)
                    )
                        continue;

                    if (!int.TryParse(item.SubItems[1].Text.Substring(1), out var amount))
                        continue;

                    ShoppingManager.ShoppingList.Add(packageItem, amount);
                    values.Add(packageItem.RefPackageItemCodeName + "|" + amount);
                }
            }
            PlayerConfig.Save();
            return;
        }

        foreach (ListViewGroup group in listShoppingList.Groups)
            GetShoppingGroup(group.Name)?.Clear();

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (ListViewGroup grp in listShoppingList.Groups)
        {
            var values = GetShoppingGroup(grp.Name);
            if (values == null)
                continue;

            foreach (ListViewItem item in grp.Items)
            {
                var packageCodeName = item.Tag switch
                {
                    RefShopGood packageItem => packageItem.RefPackageItemCodeName,
                    string rawCodeName => rawCodeName,
                    _ => null,
                };
                if (string.IsNullOrWhiteSpace(packageCodeName) || !seen.Add(packageCodeName))
                    continue;

                if (!int.TryParse(item.SubItems[1].Text.TrimStart('x', 'X'), out var amount))
                    continue;

                if (_configurationContext == null && item.Tag is RefShopGood package)
                    ShoppingManager.ShoppingList.Add(package, amount);

                values.Add(packageCodeName + "|" + amount);
            }
        }
        SaveConfigurationProfile();
    }

    /// <summary>
    ///     Loads the shopping list.
    /// </summary>
    private void LoadShoppingList()
    {
        if (_configurationContext == null)
            ShoppingManager.ShoppingList.Clear();

        listShoppingList.BeginUpdate();
        try
        {
            listShoppingList.Items.Clear();
            foreach (ListViewGroup group in listShoppingList.Groups)
            {
                var values = GetShoppingGroup(group.Name);
                if (values == null)
                    continue;

                foreach (var value in values)
                {
                    var parts = value.Split('|', 2);
                    if (parts.Length != 2 || !int.TryParse(parts[1], out var amount))
                        continue;

                    var packageCodeName = parts[0];
                    var good = Game.ReferenceManager?.GetRefShopGood(packageCodeName);
                    var refPackageItem =
                        good == null ? null : Game.ReferenceManager.GetRefPackageItem(good.RefPackageItemCodeName);
                    var referenceItem =
                        refPackageItem == null
                            ? null
                            : Game.ReferenceManager.GetRefItem(refPackageItem.RefItemCodeName);
                    var displayName = referenceItem?.GetRealName() ?? packageCodeName;
                    var itemCodeName = referenceItem?.CodeName ?? packageCodeName;
                    var listItem = new ListViewItem(displayName)
                    {
                        Name = itemCodeName,
                        Tag = good ?? (object)packageCodeName,
                        Group = group,
                    };
                    listItem.SubItems.Add("x" + amount);
                    listShoppingList.Items.Add(listItem);

                    if (good != null && referenceItem != null)
                        listItem.LoadItemImageAsync(good);

                    if (
                        _configurationContext == null
                        && good != null
                        && !ShoppingManager.ShoppingList.ContainsKey(good)
                    )
                        ShoppingManager.ShoppingList.Add(good, amount);
                }
            }
        }
        finally
        {
            listShoppingList.EndUpdate();
        }
    }

    /// <summary>
    ///     Queries the sell items.
    /// </summary>
    private async Task QuerySellItemsAsync()
    {
        if (InvokeRequired)
        {
            this.SafeUi(() => _ = QuerySellItemsAsync());
            return;
        }

        listFilter.Visible = false;
        listFilter.BeginUpdate();
        listFilter.Items.Clear();
        listFilter.EndUpdate();

        var filters = new List<TypeIdFilter>();

        #region Weapons

        if (checkSword.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 2));

        if (checkBlade.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 3));

        if (checkSpear.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 4));

        if (checkGlave.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 5));

        if (checkBow.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 6));

        if (check1HSword.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 7));

        if (check2HSword.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 8));

        if (checkAxe.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 9));

        if (checkWRod.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 10));

        if (checkStaff.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 11));

        if (checkXBow.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 12));

        if (checkDagger.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 13));

        if (checkHarp.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 14));

        if (checkCRod.Checked)
            filters.Add(new TypeIdFilter(3, 1, 6, 15));

        #endregion Weapons

        #region Equipment

        var clothTypes = new byte[3, 2];

        if (checkClothes.Checked)
        {
            if (checkEuropean.Checked)
                clothTypes[0, 0] = 9;

            if (checkChinese.Checked)
                clothTypes[0, 1] = 1;
        }

        if (checkLight.Checked)
        {
            if (checkEuropean.Checked)
                clothTypes[1, 0] = 10;

            if (checkChinese.Checked)
                clothTypes[1, 1] = 2;
        }

        if (checkHeavy.Checked)
        {
            if (checkEuropean.Checked)
                clothTypes[2, 0] = 11;

            if (checkChinese.Checked)
                clothTypes[2, 1] = 3;
        }

        for (var x = 0; x < 3; x++)
        for (var z = 0; z < 2; z++)
        {
            var cloth = clothTypes[x, z];
            if (cloth == 0)
                continue;

            if (checkHead.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 1));

            if (checkShoulder.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 2));

            if (checkChest.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 3));

            if (checkLegs.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 4));

            if (checkHand.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 5));

            if (checkBoot.Checked)
                filters.Add(new TypeIdFilter(3, 1, cloth, 6));
        }

        #region Accessory

        if (checkRing.Checked && checkEuropean.Checked)
            filters.Add(new TypeIdFilter(3, 1, 12, 3));

        if (checkRing.Checked && checkChinese.Checked)
            filters.Add(new TypeIdFilter(3, 1, 5, 3));

        if (checkRing.Checked && !checkEuropean.Checked && !checkChinese.Checked)
        {
            filters.Add(new TypeIdFilter(3, 1, 5, 3));
            filters.Add(new TypeIdFilter(3, 1, 12, 3));
        }

        if (checkNecklace.Checked && checkEuropean.Checked)
            filters.Add(new TypeIdFilter(3, 1, 12, 2));

        if (checkNecklace.Checked && checkChinese.Checked)
            filters.Add(new TypeIdFilter(3, 1, 5, 2));

        if (checkNecklace.Checked && !checkEuropean.Checked && !checkChinese.Checked)
        {
            filters.Add(new TypeIdFilter(3, 1, 5, 2));
            filters.Add(new TypeIdFilter(3, 1, 12, 2));
        }

        if (checkEarring.Checked && checkEuropean.Checked)
            filters.Add(new TypeIdFilter(3, 1, 12, 1));

        if (checkEarring.Checked && checkChinese.Checked)
            filters.Add(new TypeIdFilter(3, 1, 5, 1));

        if (checkEarring.Checked && !checkEuropean.Checked && !checkChinese.Checked)
        {
            filters.Add(new TypeIdFilter(3, 1, 5, 1));
            filters.Add(new TypeIdFilter(3, 1, 12, 1));
        }

        #endregion Accessory

        #region Shields

        if (checkShield.Checked && checkChinese.Checked)
            filters.Add(new TypeIdFilter(3, 1, 4, 1));

        if (checkShield.Checked && checkEuropean.Checked)
            filters.Add(new TypeIdFilter(3, 1, 4, 2));

        if (checkShield.Checked && !checkEuropean.Checked && !checkChinese.Checked)
        {
            filters.Add(new TypeIdFilter(3, 1, 4, 1));
            filters.Add(new TypeIdFilter(3, 1, 4, 2));
        }

        #endregion Shields

        #endregion Equipment

        if (checkAlchemy.Checked)
            filters.AddRange(GetAlchemyFilters());

        if (checkQuest.Checked)
            filters.Add(new TypeIdFilter(p => (p as RefObjItem).IsQuest));

        if (checkAmmo.Checked)
        {
            filters.Add(new TypeIdFilter(3, 3, 4, 1));
            filters.Add(new TypeIdFilter(3, 3, 4, 2));
        }

        if (checkCoin.Checked)
            filters.Add(new TypeIdFilter(3, 3, 5, 1));

        if (checkOther.Checked)
            filters.Add(new TypeIdFilter { CompareByTypeID2 = true, TypeID2 = 3 });

        if (filters.Count == 0)
            filters.Add(new TypeIdFilter { CompareByTypeID1 = true, TypeID1 = 3 });

        var gender = ObjectGender.Neutral;

        if (checkMale.Checked && checkFemale.Checked)
        {
            /* nothing do anything, already neutral */
        }
        else if (checkMale.Checked)
        {
            gender = ObjectGender.Male;
        }
        else if (checkFemale.Checked)
        {
            gender = ObjectGender.Female;
        }

        var degreeFrom = Convert.ToByte(numDegreeFrom.Value);
        var degreeTo = Convert.ToByte(numDegreeTo.Value);
        var rareOnly = checkBoxRareItems.Checked;
        var searchText = txtSellSearch.Text;

        var items = await Task.Run(() =>
            Game.ReferenceManager.GetFilteredItems(filters, degreeFrom, degreeTo, gender, rareOnly, searchText)
        );
        if (IsDisposed || Disposing)
            return;

        if (items.Count == 0)
        {
            listFilter.Visible = true;
            MessageBox.Show(this, LanguageManager.GetLang("NoResultsFound"), "Warning");
            return;
        }

        PopulateSellList(items);
        labelResult.Text = $"{items.Count}";
    }

    /// <summary>
    ///     Populates the sell list.
    /// </summary>
    /// <param name="items">The items.</param>
    private void PopulateSellList(List<RefObjItem> items)
    {
        listFilter.BeginUpdate();
        try
        {
            string getSubItemString(RefObjItem item)
            {
                var filter = PickupFilter.Find(p => p.CodeName == item.CodeName);
                if (string.IsNullOrWhiteSpace(filter.CodeName))
                    return "•";

                if (filter.PickOnlyChar)
                    return "√ (C)";

                return "√";
            }

            var listViewItems = new ListViewItem[items.Count];
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];

                var listViewItem = new ListViewItem
                {
                    Text = item.GetRealName(true),
                    Tag = item.CodeName,
                    SubItems =
                    {
                        $"{item.ReqLevel1} (Dg.{item.Degree})",
                        ((ObjectGender)item.ReqGender).ToString(),
                        getSubItemString(item),
                        SellFilter.Contains(item.CodeName) ? "√" : "•",
                        StoreFilter.Contains(item.CodeName) ? "√" : "•",
                    },
                };

                listViewItems[i] = listViewItem;
            }

            listFilter.Items.AddRange(listViewItems);
        }
        finally
        {
            listFilter.EndUpdate();
        }

        listFilter.Visible = true;
    }

    /// <summary>
    ///     Gets the chinese gear filters.
    /// </summary>
    /// <returns></returns>
    private List<TypeIdFilter> GetAlchemyFilters()
    {
        var result = new List<TypeIdFilter>();

        for (byte i = 1; i <= 3; i++)
            result.Add(
                new TypeIdFilter
                {
                    TypeID1 = 3,
                    TypeID2 = 3,
                    TypeID3 = 10,
                    TypeID4 = i,
                }
            );

        for (byte i = 1; i <= 10; i++)
            result.Add(
                new TypeIdFilter
                {
                    TypeID1 = 3,
                    TypeID2 = 3,
                    TypeID3 = 11,
                    TypeID4 = i,
                }
            );

        return result;
    }

    /// <summary>
    ///     Fired when the core finished to load the game data
    /// </summary>
    private void OnLoadGameData()
    {
        LoadGroups();
    }

    /// <summary>
    ///     Loads the settings.
    /// </summary>
    private void LoadSettings()
    {
        this.SafeUi(() =>
        {
            _loadingSettings = true;
            try
            {
                checkEnable.Checked = ConfigurationProfile.Shopping.Enabled;
                checkRepairGear.Checked = ConfigurationProfile.Shopping.RepairGear;
                checkSellItemsFromPet.Checked = ConfigurationProfile.Shopping.SellPetItems;
                checkPickupGold.Checked = ConfigurationProfile.Pickup.PickupGold;
                checkPickupRare.Checked = ConfigurationProfile.Pickup.PickupRareItems;
                checkPickupBlue.Checked = ConfigurationProfile.Pickup.PickupBlueItems;
                checkEnableAbilityPet.Checked = ConfigurationProfile.Pickup.UseAbilityPet;
                checkStoreItemsFromPet.Checked = ConfigurationProfile.Shopping.StorePetItems;
                checkDontPickupInBerzerk.Checked = !ConfigurationProfile.Pickup.PickupInBerzerk;
                cbJustpickmyitems.Checked = ConfigurationProfile.Pickup.JustPickMyItems;
                cbDontPickupWhileBotting.Checked = !ConfigurationProfile.Pickup.PickupWhileBotting;

                checkQuestItems.Checked = ConfigurationProfile.Pickup.PickupQuestItems;
                checkAllEquips.Checked = ConfigurationProfile.Pickup.PickupAnyEquips;
                checkEverything.Checked = ConfigurationProfile.Pickup.PickupEverything;

                if (_configurationContext == null)
                {
                    ShoppingManager.Enabled = checkEnable.Checked;
                    ShoppingManager.RepairGear = checkRepairGear.Checked;
                    ShoppingManager.SellPetItems = checkSellItemsFromPet.Checked;
                    ShoppingManager.StorePetItems = checkStoreItemsFromPet.Checked;
                }

                LoadShoppingList();

                if (_configurationContext == null)
                {
                    ShoppingManager.LoadFilters();
                    PickupManager.LoadFilter();
                }
                else
                {
                    _scopedSellFilter = new List<string>(ConfigurationProfile.Shopping.SellList ?? new List<string>());
                    _scopedStoreFilter = new List<string>(
                        ConfigurationProfile.Shopping.StoreList ?? new List<string>()
                    );
                    _scopedPickupFilter = new List<(string CodeName, bool PickOnlyChar)>();
                    foreach (var value in ConfigurationProfile.Shopping.PickupList ?? new List<string>())
                    {
                        var split = value.Split('|');
                        if (split.Length == 2 && bool.TryParse(split[1], out var pickOnlyCharacter))
                            _scopedPickupFilter.Add((split[0], pickOnlyCharacter));
                    }
                }
            }
            finally
            {
                _loadingSettings = false;
            }
        });
    }

    private async void txtSellSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
            return;

        try
        {
            await QuerySellItemsAsync();
        }
        catch (Exception ex)
        {
            Log.Warn($"[Items] Error querying sell items: {ex.Message}");
        }
    }

    private void contextList_Opening(object sender, CancelEventArgs e)
    {
        if (listFilter.SelectedItems.Count != 1)
        {
            btnAddToSell.Checked = false;
            btnAddToStore.Checked = false;
            btnPickup.Checked = false;
            btnPickOnlyCharacter.Checked = false;
            return;
        }

        var item = listFilter.SelectedItems[0];
        var codeName = (string)item.Tag;

        btnAddToSell.Checked = SellFilter.Contains(codeName);
        btnAddToStore.Checked = StoreFilter.Contains(codeName);
        btnPickup.Checked = PickupFilter.Any(p => p.CodeName == codeName && !p.PickOnlyChar);
        btnPickOnlyCharacter.Checked = PickupFilter.Any(p => p.CodeName == codeName && p.PickOnlyChar);
    }

    #region Shopping manager

    /// <summary>
    ///     Handles the SelectedIndexChanged event of the comboStore control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void comboStore_SelectedIndexChanged(object sender, EventArgs e)
    {
        PopulateProductList(comboStore.SelectedIndex);
    }

    /// <summary>
    ///     Handles the Click event of the menuAddToShoppingList control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void menuAddToShoppingList_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem listItem in listAvailableProducts.SelectedItems)
        {
            var refItem = Game.ReferenceManager.GetRefItem(listItem.Name);
            var title = LanguageManager.GetLang("InputDialogTitle");
            var content = LanguageManager.GetLang("InputDialogContent");
            var itemNameTrans = LanguageManager.GetLang("InputDialogItemName", refItem.GetRealName(), refItem.MaxStack);
            var dialog = new InputDialog(title, itemNameTrans, content, InputDialog.InputType.Numeric);
            if (dialog.ShowDialog(this) == DialogResult.Cancel)
                return;

            if (listShoppingList.Items.ContainsKey(listItem.Name))
            {
                var item = listShoppingList.Items[listItem.Name];
                if (!int.TryParse(item.SubItems[1].Text.Substring(1), out var amount))
                    continue;

                item.SubItems[1].Text = $"x{Convert.ToInt32(dialog.Value) + amount}";
                continue;
            }

            //var newListItem = (ListViewItem)listItem.Clone();
            //newListItem.Group = listShoppingList.Groups[comboStore.SelectedIndex];
            var newListItem = new ListViewItem(listItem.Text) { Tag = listItem.Tag };
            newListItem.Group = listShoppingList.Groups[comboStore.SelectedIndex];
            newListItem.SubItems.Add("x" + dialog.Value);

            //newListItem.SubItems.Add("x" + dialog.Value);
            listShoppingList.Items.Add(newListItem);
        }

        SaveShoppingList();
    }

    /// <summary>
    ///     Handles the Click event of the menuRemoveItem control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void menuRemoveItem_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listShoppingList.SelectedItems)
            listShoppingList.Items.Remove(item);

        SaveShoppingList();
    }

    /// <summary>
    ///     Handles the Click event of the menuChangeAmount control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void menuChangeAmount_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listShoppingList.SelectedItems)
        {
            var defaultValue = int.Parse(item.SubItems[1].Text.Substring(1, item.SubItems[1].Text.Length - 1));

            var title = LanguageManager.GetLang("InputDialogTitle");
            var content = LanguageManager.GetLang("InputDialogContent");
            var dialog = new InputDialog(title, item.Text, content, InputDialog.InputType.Numeric);
            dialog.Numeric.Value = defaultValue;

            if (dialog.ShowDialog(this) == DialogResult.Cancel)
                return;

            item.SubItems[1].Text = "x" + dialog.Value;
        }

        SaveShoppingList();
    }

    private void checkShoppingSetting_CheckedChanged(object sender, EventArgs e)
    {
        if (_loadingSettings)
            return;

        ConfigurationProfile.Shopping.RepairGear = checkRepairGear.Checked;
        ConfigurationProfile.Shopping.Enabled = checkEnable.Checked;
        ConfigurationProfile.Shopping.StorePetItems = checkStoreItemsFromPet.Checked;
        ConfigurationProfile.Shopping.SellPetItems = checkSellItemsFromPet.Checked;

        if (_configurationContext == null)
        {
            ShoppingManager.RepairGear = checkRepairGear.Checked;
            ShoppingManager.Enabled = checkEnable.Checked;
            ShoppingManager.StorePetItems = checkStoreItemsFromPet.Checked;
            ShoppingManager.SellPetItems = checkSellItemsFromPet.Checked;
        }

        SaveConfigurationProfile();
    }

    /// <summary>
    ///     Handles the TextChanged event of the txtShopSearch control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void txtShopSearch_TextChanged(object sender, EventArgs e)
    {
        PopulateProductList(comboStore.SelectedIndex, txtShopSearch.Text);
    }

    /// <summary>
    /// Returns the shopping group based on the group name.
    /// <param name="groupName">The group name.</param>
    /// </summary>
    private List<string> GetShoppingGroup(string groupName) =>
        groupName switch
        {
            "groupPotion" => ConfigurationProfile.Shopping.PotionGroup,
            "groupStable" => ConfigurationProfile.Shopping.StableGroup,
            "groupProtector" => ConfigurationProfile.Shopping.ProtectorGroup,
            "groupWeapon" => ConfigurationProfile.Shopping.WeaponGroup,
            "groupAccessory" => ConfigurationProfile.Shopping.AccessoryGroup,
            _ => null,
        };

    #endregion Shopping manager

    #region SellFilter

    /// <summary>
    ///     Handles the Click event of the btnReload control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private async void btnApply_Click(object sender, EventArgs e)
    {
        await QuerySellItemsAsync();
    }

    /// <summary>
    ///     Handles the Click event of the btnAddToSell control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnAddToSell_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[4].Text = "√";

            SellFilter.Remove((string)item.Tag);
            SellFilter.Add((string)item.Tag);
        }

        SaveFilters();
    }

    /// <summary>
    ///     Handles the Click event of the btnPickup control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnPickup_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[3].Text = "√";

            AddPickupFilter((string)item.Tag);
        }
    }

    /// <summary>
    ///     Handles the Click event of the btnPickOnlyCharacter control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnPickOnlyCharacter_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[3].Text = "√ (C)";
            AddPickupFilter((string)item.Tag, true);
        }
    }

    /// <summary>
    ///     Handles the Click event of the btnAddToStore control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnAddToStore_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[5].Text = "√";

            StoreFilter.Remove((string)item.Tag);
            StoreFilter.Add((string)item.Tag);
        }

        SaveFilters();
    }

    /// <summary>
    ///     Handles the Click event of the btnDontSell control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnDontSell_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[4].Text = "•";
            SellFilter.Remove((string)item.Tag);
        }

        SaveFilters();
    }

    /// <summary>
    ///     Handles the Click event of the btnDontStore control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnDontStore_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[5].Text = "•";
            StoreFilter.Remove((string)item.Tag);
        }

        SaveFilters();
    }

    /// <summary>
    ///     Handles the Click event of the btnDontPickup control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnDontPickup_Click(object sender, EventArgs e)
    {
        foreach (ListViewItem item in listFilter.SelectedItems)
        {
            item.SubItems[3].Text = "•";
            RemovePickupFilter((string)item.Tag);
        }

        SaveFilters();
    }

    /// <summary>
    ///     Handles the Click event of the btnResetFilter control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void btnResetFilter_Click(object sender, EventArgs e)
    {
        foreach (var group in filterPanel.Controls.OfType<GroupBox>())
        foreach (var checkBox in group.Controls.OfType<CheckBox>())
            checkBox.Checked = false;

        listFilter.Items.Clear();
        numDegreeFrom.Value = 0;
        numDegreeTo.Value = 0;
        labelResult.Text = string.Empty;
    }

    #endregion SellFilter

    #region Pickup

    /// <summary>
    ///     Handles the CheckedChanged event of the checkShowEquipment control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="EventArgs" /> instance containing the event data.</param>
    private void checkShowEquipment_CheckedChanged(object sender, EventArgs e)
    {
        PopulateProductList(comboStore.SelectedIndex, txtShopSearch.Text);
    }

    private void checkPickupSettings_CheckedChanged(object sender, EventArgs e)
    {
        if (_loadingSettings)
            return;

        ConfigurationProfile.Pickup.PickupEverything = checkEverything.Checked;
        ConfigurationProfile.Pickup.PickupAnyEquips = checkAllEquips.Checked;
        ConfigurationProfile.Pickup.PickupQuestItems = checkQuestItems.Checked;
        ConfigurationProfile.Pickup.PickupWhileAttacking = !cbDontPickupWhileBotting.Checked;
        ConfigurationProfile.Pickup.PickupWhileBotting = !cbDontPickupWhileBotting.Checked;
        ConfigurationProfile.Pickup.JustPickMyItems = cbJustpickmyitems.Checked;
        ConfigurationProfile.Pickup.PickupInBerzerk = !checkDontPickupInBerzerk.Checked;
        ConfigurationProfile.Pickup.UseAbilityPet = checkEnableAbilityPet.Checked;
        ConfigurationProfile.Pickup.PickupBlueItems = checkPickupBlue.Checked;
        ConfigurationProfile.Pickup.PickupRareItems = checkPickupRare.Checked;
        ConfigurationProfile.Pickup.PickupGold = checkPickupGold.Checked;

        SaveConfigurationProfile();
    }
    #endregion Pickup
}

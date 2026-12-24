using System;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;
using Button = SDUI.Controls.Button;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Inventory.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, IConfigurationReloadable
{
    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private readonly object _lock = new object();

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private int _selectedIndex;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Main" /> class.
    /// </summary>
    public Main()
    {
        InitializeComponent();
        SubscribeEvents();

        listViewMain.SmallImageList = ListViewExtensions.StaticItemsImageList;

        var backColor = ColorScheme.BorderColor.Determine().Alpha(85);
        buttonInventory.ForeColor = backColor.Determine();
        buttonInventory.Color = backColor;
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnInventoryUpdate", UpdateInventoryList);
        EventManager.SubscribeEvent("OnUpdateInventoryItem", new Action<byte>(OnUpdateInventoryItem));
        EventManager.SubscribeEvent("OnUseItem", new Action<byte>(OnUpdateInventoryItem));
    }

    private void OnLoadCharacter()
    {
        UpdateInventoryList();
    }

    /// <summary>
    ///     Re-reads the inventory configuration into this view (Configure Character dialog).
    /// </summary>
    public void ReloadFromConfiguration()
    {
        Main_Load(this, EventArgs.Empty);
        UpdateInventoryList();
    }

    /// <summary>
    ///     Calling when update inventory item
    /// </summary>
    /// <param name="slot"></param>
    private void OnUpdateInventoryItem(byte slot)
    {
        this.SafeUi(() =>
        {
            // Live row updates belong to this process's own session; never push them into
            // a dialog that is editing a different character.
            if (PlayerConfig.IsScopeActive && !LiveDataHub.CanUseLocalSession)
                return;

            if (Game.Player?.Inventory == null)
                return;

            var key = slot.ToString();
            if (!listViewMain.Items.ContainsKey(key))
                return;

            lock (_lock)
            {
                var inventoryItem = Game.Player.Inventory.GetItemAt(slot);
                if (inventoryItem == null)
                    return;

                var listViewItem = listViewMain.Items[key];

                var name = inventoryItem.Record.GetRealName();
                if (inventoryItem.OptLevel > 0)
                    name += " (+" + inventoryItem.OptLevel + ")";

                listViewItem.SubItems[0].Text = name;
                listViewItem.SubItems[1].Text = inventoryItem.Amount.ToString();

                if (inventoryItem.Record.IsEquip)
                    listViewItem.SubItems[2].Text = inventoryItem.Record.GetRarityName();

                listViewItem.LoadItemImageAsync(inventoryItem.Record);
            }
        });
    }

    /// <summary>
    ///     Updates the inventory list.
    /// </summary>
    public void UpdateInventoryList()
    {
        this.SafeUi(() =>
        {
            if (!Visible)
                return;

            var live = LiveDataHub.Current;
            var snapshotMissing = live is not { HasLiveSession: true };
            var editedOtherCharacter = Game.Player != null && live != null && live.CharacterName != Game.Player.Name;
            var useLiveData = PlayerConfig.IsScopeActive && (snapshotMissing || editedOtherCharacter);

            if (useLiveData || Game.Player?.Inventory == null)
            {
                // Headless manager, or the dialog edits a different character than the one
                // logged into this process: fill the normal inventory tab from the edited
                // character's live-data snapshot when one is published, otherwise show an
                // honest empty state. Other categories have no IPC source.
                PopulateInventoryFromLiveData();
                return;
            }

            btnSort.Enabled = true;
            using var scope = UiDiagnostics.MeasureScope("Inventory.Refresh");
            lock (_lock)
            {
                listViewMain.BeginUpdate();
                try
                {
                    listViewMain.Items.Clear();

                    switch (_selectedIndex)
                    {
                        case 0:
                            var itemsPlayer = Game.Player.Inventory.GetNormalPartItems();
                            foreach (var item in itemsPlayer)
                                AddItem(item);

                            var playerInv = Game.Player.Inventory;
                            lblFreeSlots.Text = $"{playerInv.FreeSlots}/{playerInv.NormalPartSize}";
                            pbInventoryStatus.Value = playerInv.FreeSlots;
                            pbInventoryStatus.Maximum = playerInv.NormalPartSize;
                            break;

                        case 1:
                            var items = Game.Player.Inventory.GetEquippedPartItems();
                            foreach (var item in items)
                                AddItem(item);

                            var hasRelicSlots =
                                Game.ClientType == GameClientType.Global
                                || Game.ClientType == GameClientType.Korean
                                || Game.ClientType == GameClientType.VTC_Game
                                || Game.ClientType == GameClientType.RuSro
                                || Game.ClientType == GameClientType.Turkey
                                || Game.ClientType == GameClientType.Taiwan
                                || Game.ClientType == GameClientType.Japanese;
                            var maxSlots = hasRelicSlots ? 17 : 13;

                            lblFreeSlots.Text = (maxSlots - items.Count) + " / " + maxSlots;
                            pbInventoryStatus.Value = maxSlots - items.Count;
                            pbInventoryStatus.Maximum = maxSlots;
                            break;

                        case 2:
                            foreach (var item in Game.Player.Avatars)
                                AddItem(item);

                            lblFreeSlots.Text = Game.Player.Avatars.FreeSlots + " / " + Game.Player.Avatars.Capacity;
                            pbInventoryStatus.Value = Game.Player.Avatars.FreeSlots;
                            pbInventoryStatus.Maximum = Game.Player.Avatars.Capacity;
                            break;

                        case 3:
                            if (!Game.Player.HasActiveAbilityPet)
                                return;

                            foreach (var item in Game.Player.AbilityPet.Inventory)
                                AddItem(item);

                            var abilityInv = Game.Player.AbilityPet.Inventory;
                            lblFreeSlots.Text = $"{abilityInv.FreeSlots}/{abilityInv.Capacity}";
                            pbInventoryStatus.Value = abilityInv.FreeSlots;
                            pbInventoryStatus.Maximum = abilityInv.Capacity;
                            break;

                        case 4:
                            if (Game.Player.Storage == null)
                                return;

                            foreach (var item in Game.Player.Storage)
                                AddItem(item);

                            lblFreeSlots.Text = Game.Player.Storage.FreeSlots + "/" + Game.Player.Storage.Capacity;
                            pbInventoryStatus.Value = Game.Player.Storage.FreeSlots;
                            pbInventoryStatus.Maximum = Game.Player.Storage.Capacity;
                            break;

                        case 5:
                            if (Game.Player.GuildStorage == null)
                                return;

                            foreach (var item in Game.Player.GuildStorage)
                                AddItem(item);

                            var guildStorage = Game.Player.GuildStorage;
                            lblFreeSlots.Text = $"{guildStorage.FreeSlots}/{guildStorage.Capacity}";
                            pbInventoryStatus.Value = guildStorage.FreeSlots;
                            pbInventoryStatus.Maximum = guildStorage.Capacity;
                            break;

                        case 6:
                            if (Game.Player.JobTransport == null)
                                return;

                            foreach (var item in Game.Player.JobTransport.Inventory)
                                AddItem(item);

                            var transportInv = Game.Player.JobTransport.Inventory;
                            lblFreeSlots.Text = $"{transportInv.FreeSlots}/{transportInv.Capacity}";
                            pbInventoryStatus.Value = transportInv.FreeSlots;
                            pbInventoryStatus.Maximum = transportInv.Capacity;
                            break;

                        case 7:
                            if (Game.Player.Job2SpecialtyBag == null)
                                return;

                            foreach (var item in Game.Player.Job2SpecialtyBag)
                                AddItem(item);

                            var specialtyBag = Game.Player.Job2SpecialtyBag;
                            lblFreeSlots.Text = $"{specialtyBag.FreeSlots}/{specialtyBag.Capacity}";
                            pbInventoryStatus.Value = specialtyBag.FreeSlots;
                            pbInventoryStatus.Maximum = specialtyBag.Capacity;
                            break;

                        case 8:
                            if (Game.Player.Job2 == null)
                                return;

                            foreach (var item in Game.Player.Job2)
                                AddItem(item);

                            lblFreeSlots.Text = Game.Player.Job2.FreeSlots + "/" + Game.Player.Job2.Capacity;
                            pbInventoryStatus.Value = Game.Player.Job2.FreeSlots;
                            pbInventoryStatus.Maximum = Game.Player.Job2.Capacity;
                            break;

                        case 9:
                            if (!Game.Player.HasActiveFellowPet)
                                return;

                            foreach (var item in Game.Player.Fellow.Inventory)
                                AddItem(item);

                            var fellowInv = Game.Player.Fellow.Inventory;
                            lblFreeSlots.Text = $"{fellowInv.FreeSlots}/{fellowInv.Capacity}";
                            pbInventoryStatus.Value = fellowInv.FreeSlots;
                            pbInventoryStatus.Maximum = fellowInv.Capacity;
                            break;
                    }
                }
                finally
                {
                    listViewMain.EndUpdate();
                }
            }
        });
    }

    /// <summary>
    ///     Adds the item.
    /// </summary>
    /// <param name="item">The item.</param>
    private void AddItem(InventoryItem item)
    {
        if (item == null)
            return;

        var name = item.Record?.GetRealName() ?? "";
        if (item.OptLevel > 0)
            name += " (+" + item.OptLevel + ")";

        var lvItem = listViewMain.Items.Add(item.Slot.ToString(), name, 0);
        lvItem.Tag = item;
        lvItem.SubItems.Add(item.Amount.ToString());

        if (item.Record.IsEquip)
            lvItem.SubItems.Add(item.Record.GetRarityName());

        if (_selectedIndex == 0)
        {
            var useItemsAtTrainingPlace = PlayerConfig.Profile.Inventory.ItemsAtTrainplace;
            if (useItemsAtTrainingPlace.Contains(item.Record.CodeName))
                lvItem.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
        }

        lvItem.LoadItemImageAsync(item.Record);
    }

    /// <summary>
    ///     Fills the list from the edited character's live-data snapshot while this process
    ///     has no game session (headless manager). The normal inventory tab is served from
    ///     the payload; the other categories have no IPC source and stay honestly empty.
    /// </summary>
    private void PopulateInventoryFromLiveData()
    {
        var live = LiveDataHub.Current;
        var hasLive = PlayerConfig.IsScopeActive && live is { HasLiveSession: true };

        btnSort.Enabled = false;

        lock (_lock)
        {
            listViewMain.BeginUpdate();
            try
            {
                listViewMain.Items.Clear();

                if (_selectedIndex == 0 && hasLive)
                {
                    foreach (var info in live.InventoryItems)
                        AddPayloadItem(info);

                    var capacity = live.InventoryCapacity;
                    var total = live.TotalInventoryCount;
                    if (capacity > 0)
                    {
                        lblFreeSlots.Text = $"{Math.Max(capacity - total, 0)}/{capacity}";
                        pbInventoryStatus.Value = Math.Min(total, capacity);
                        pbInventoryStatus.Maximum = capacity;
                    }
                    else
                    {
                        lblFreeSlots.Text = total.ToString();
                        pbInventoryStatus.Value = 0;
                    }

                    if (live.InventoryTruncated)
                        lblFreeSlots.Text += " (partial)";
                }
                else
                {
                    lblFreeSlots.Text = hasLive ? "—" : "No live session";
                    pbInventoryStatus.Value = 0;
                }
            }
            finally
            {
                listViewMain.EndUpdate();
            }
        }
    }

    /// <summary>
    ///     Adds one inventory row from the live-data payload (tagged with the payload item so
    ///     runtime-only actions stay inert while configuration toggles keep working).
    /// </summary>
    private void AddPayloadItem(IpcItemInfo info)
    {
        // Prefer this process's own reference data (its translation index is configured) and
        // fall back to the payload name captured by the instance. Placeholder translations
        // from an instance that read the wrong language column ("0"/"1") are never shown.
        var localName = Game.ReferenceManager.GetRefObjCommon(info.ItemId)?.GetRealName();
        var name = FirstUsableName(localName, info.Name, $"Item #{info.ItemId}");
        if (info.OptLevel > 0)
            name += " (+" + info.OptLevel + ")";

        var lvItem = listViewMain.Items.Add(info.Slot.ToString(), name, 0);
        lvItem.Tag = info;
        lvItem.SubItems.Add(info.Amount.ToString());

        if (info.IsEquip)
            lvItem.SubItems.Add(info.RarityName);

        if (_selectedIndex == 0)
        {
            var useItemsAtTrainingPlace = PlayerConfig.Profile.Inventory.ItemsAtTrainplace;
            if (useItemsAtTrainingPlace.Contains(info.CodeName))
                lvItem.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
        }

        var imageKey = string.IsNullOrEmpty(info.CodeName) ? "item:" + info.ItemId : info.CodeName;
        lvItem.LoadItemImageFromMedia(info.IconFile, imageKey);
    }

    /// <summary>
    ///     Returns the first candidate that is a real display name, skipping empty values and
    ///     the placeholder translations ("0"/"1") produced by a wrong language column.
    /// </summary>
    private static string FirstUsableName(params string[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate) || candidate == "0" || candidate == "1")
                continue;

            return candidate;
        }

        return string.Empty;
    }

    /// <summary>
    ///     Resolves the configuration code name behind a list row regardless of whether it was
    ///     built from a live inventory item or from the live-data payload.
    /// </summary>
    private static string GetCodeNameFromTag(object tag) =>
        tag switch
        {
            InventoryItem item => item.Record?.CodeName,
            IpcItemInfo info => info.CodeName,
            _ => null,
        };

    /// <summary>
    ///     Handles the visible changed event of the parent.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void Main_VisibleChanged(object sender, EventArgs e)
    {
        if (!Visible)
            return;

        UpdateInventoryList();
    }

    /// <summary>
    ///     Handles the Click event of the btnReload control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void buttonUseItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        inventoryItem?.Use();
    }

    /// <summary>
    ///     Handles the mouse double click event of the listviewmain control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void listViewMain_MouseDoubleClick(object sender, MouseEventArgs e)
    {
        if (listViewMain.SelectedItems.Count <= 0)
            return;

        if (!Kernel.Debug)
            return;

        var itemForm = new ItemProperties(listViewMain.SelectedItems[0].Tag as InventoryItem);
        itemForm.Show();
    }

    /// <summary>
    ///     Handles the selected index changed event of the button's control.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The <see cref="System.EventArgs" /> instance containing the event data.</param>
    private void ButtonSwitcher(object sender, EventArgs e)
    {
        var button = sender as Button;
        if (_selectedIndex == button.TabIndex)
            return;

        _selectedIndex = button.TabIndex;

        //Only character inventory, storage and guild storage sorting is supported for now!
        btnSort.Visible = _selectedIndex == 0;
        checkAutoSort.Visible = _selectedIndex is 0 or 4 or 5;

        foreach (var control in topPanel.Controls.OfType<Button>())
        {
            if (control.TabIndex > 9)
                continue;

            control.Color = Color.Transparent;

            if (control == button)
            {
                var backColor = ColorScheme.BorderColor.Determine().Alpha(85);
                control.ForeColor = backColor.Determine();
                control.Color = backColor;
            }

            control.Invalidate();
        }

        UpdateInventoryList();
    }

    private void dropToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        if (inventoryItem == null)
            return;

        var cos = _selectedIndex == 3;
        inventoryItem?.Drop(cos, Game.Player.AbilityPet?.UniqueId);
    }

    private void contextMenuStrip_Opening(object sender, CancelEventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
        {
            e.Cancel = true;
            return;
        }

        var listViewItem = listViewMain.SelectedItems[0];
        if (listViewItem.Tag is not InventoryItem inventoryItem)
            return;

        if (_selectedIndex != 0)
        {
            useToolStripMenuItem.Visible = false;
            moveToLastDeathPositionToolStripMenuItem.Visible = false;
            moveToLastRecallPositionToolStripMenuItem.Visible = false;
            moveToPetToolStripMenuItem.Visible = false;
            moveToPlayerToolStripMenuItem.Visible = _selectedIndex == 3;
            selectMapLocationToolStripMenuItem.Visible = false;
            return;
        }

        var canUse = (inventoryItem.Record.CanUse & ObjectUseType.Yes) != 0;
        if (canUse)
        {
            var useItems = PlayerConfig.Profile.Inventory.ItemsAtTrainplace;
            useItemAtTrainingPlaceMenuItem.Checked = useItems.Contains(inventoryItem.Record.CodeName);
            useItemAtTrainingPlaceMenuItem.Enabled = true;

            var purposiveItems = PlayerConfig.Profile.Inventory.AutoUseAccordingToPurpose;
            autoUseAccordingToPurposeToolStripMenuItem.Checked = purposiveItems.Contains(inventoryItem.Record.CodeName);
            autoUseAccordingToPurposeToolStripMenuItem.Enabled = true;
        }
        else
        {
            useItemAtTrainingPlaceMenuItem.Checked = false;
            useItemAtTrainingPlaceMenuItem.Enabled = false;

            autoUseAccordingToPurposeToolStripMenuItem.Checked = false;
            autoUseAccordingToPurposeToolStripMenuItem.Enabled = false;
        }

        var isReverseScroll = inventoryItem.Equals(new TypeIdFilter(3, 3, 3, 3));
        useToolStripMenuItem.Visible = !isReverseScroll;
        useToolStripMenuItem.Enabled = inventoryItem.Record.CanUse != ObjectUseType.No;
        moveToLastDeathPositionToolStripMenuItem.Visible = isReverseScroll;
        moveToLastRecallPositionToolStripMenuItem.Visible = isReverseScroll;
        selectMapLocationToolStripMenuItem.Visible = isReverseScroll;
        dropToolStripMenuItem.Visible = inventoryItem.Record.CanDrop != ObjectDropType.No;

        moveToPetToolStripMenuItem.Visible = Game.Player.AbilityPet != null && _selectedIndex != 3;
        moveToPlayerToolStripMenuItem.Visible = _selectedIndex == 3;

        if (isReverseScroll)
        {
            var tagItem = selectMapLocationToolStripMenuItem.Tag as InventoryItem;
            if (tagItem != inventoryItem)
            {
                selectMapLocationToolStripMenuItem.Tag = inventoryItem;
                selectMapLocationToolStripMenuItem.DropDownItems.Clear();

                foreach (var item in Game.ReferenceManager.OptionalTeleports)
                {
                    var mapName = Game.ReferenceManager.GetTranslation(item.Value.Region.ToString());

                    var menuItem = new ToolStripMenuItem { Text = mapName };

                    menuItem.Click += (itemSender, itemEvent) =>
                    {
                        inventoryItem.UseTo(7, item.Value.ID);
                    };

                    selectMapLocationToolStripMenuItem.DropDownItems.Add(menuItem);
                }
            }
        }
    }

    private void moveToLastRecallPositionToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        if (inventoryItem == null)
            return;

        inventoryItem.UseTo(2);
    }

    private void moveToLastDeathPositionToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        if (inventoryItem == null)
            return;

        inventoryItem.UseTo(3);
    }

    private void moveToPetToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        if (inventoryItem == null)
            return;

        if (Game.Player.AbilityPet != null)
            return;

        var freeSlot = Game.Player.AbilityPet.Inventory.GetFreeSlot();
        if (freeSlot == 0xFF)
            return;

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_MOVE_ITEM_PC_PET);
        packet.WriteUInt(Game.Player.AbilityPet.UniqueId);
        packet.WriteByte(inventoryItem.Slot);
        packet.WriteByte(freeSlot);
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    private void moveToPlayerToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedIndices.Count != 1)
            return;

        var listViewItem = listViewMain.SelectedItems[0];
        var inventoryItem = listViewItem.Tag as InventoryItem;
        if (inventoryItem == null)
            return;

        if (Game.Player.AbilityPet == null)
            return;

        var freeSlot = Game.Player.Inventory.GetFreeSlot();
        if (freeSlot == 0xFF)
            return;

        var packet = new Packet(0x7034);
        packet.WriteByte(InventoryOperation.SP_MOVE_ITEM_PET_PC);
        packet.WriteUInt(Game.Player.AbilityPet.UniqueId);
        packet.WriteByte(inventoryItem.Slot);
        packet.WriteByte(freeSlot);
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    private void btnSort_Click(object sender, EventArgs e)
    {
        Task.Run(() => Game.Player?.Inventory?.Sort());
    }

    private void checkAutoSort_CheckedChanged(object sender, EventArgs e)
    {
        PlayerConfig.Profile.Inventory.AutoSort = checkAutoSort.Checked;
        PlayerConfig.Save();
    }

    private void useItemAtTrainingPlaceMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedItems.Count == 0)
            return;

        var lvItem = listViewMain.SelectedItems[0];
        var itemsToUse = PlayerConfig.Profile.Inventory.ItemsAtTrainplace;
        var codeName = GetCodeNameFromTag(lvItem.Tag);
        if (string.IsNullOrEmpty(codeName))
            return;

        var useSelectedItem = itemsToUse.Contains(codeName);

        if (useSelectedItem)
        {
            lvItem.Font = Font;
            itemsToUse.Remove(codeName);
        }
        else
        {
            lvItem.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
            itemsToUse.Add(codeName);
        }

        useItemAtTrainingPlaceMenuItem.Checked = !useItemAtTrainingPlaceMenuItem.Checked;
        PlayerConfig.Profile.Inventory.ItemsAtTrainplace = itemsToUse;
        PlayerConfig.Save();
    }

    private void autoUseAccordingToPurposeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedItems.Count == 0)
            return;

        var lvItem = listViewMain.SelectedItems[0];

        var itemsToUse = PlayerConfig.Profile.Inventory.AutoUseAccordingToPurpose;
        var codeName = GetCodeNameFromTag(lvItem.Tag);
        if (string.IsNullOrEmpty(codeName))
            return;

        var useSelectedItem = itemsToUse.Contains(codeName);

        if (useSelectedItem)
        {
            lvItem.Font = Font;
            itemsToUse.Remove(codeName);
        }
        else
        {
            lvItem.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
            itemsToUse.Add(codeName);
        }

        useItemAtTrainingPlaceMenuItem.Checked = !useItemAtTrainingPlaceMenuItem.Checked;
        PlayerConfig.Profile.Inventory.AutoUseAccordingToPurpose = itemsToUse;
        PlayerConfig.Save();
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        checkAutoSort.Checked = PlayerConfig.Profile.Inventory.AutoSort;
    }
}

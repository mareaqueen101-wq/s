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
using RSBot.Core.Network;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Inventory;
using RSBot.Core.MultiChar;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Plugins;
using RSBot.Core.UI;
using SDUI;
using SDUI.Controls;
using Button = SDUI.Controls.Button;
using ListViewExtensions = RSBot.Core.Extensions.ListViewExtensions;

namespace RSBot.Inventory.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl, ICharacterConfigurationLiveDataConsumer
{
    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private readonly object _lock = new object();

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    private int _selectedIndex;
    private readonly CharacterConfigurationContext _configurationContext;
    private Action<byte> _onUpdateInventoryItem;

    private PlayerConfig.PlayerConfigProfile ConfigurationProfile =>
        _configurationContext?.Profile ?? PlayerConfig.Profile;

    private bool HasUsableLiveData => _configurationContext?.HasFreshLiveData == true;

    private void SaveConfigurationProfile()
    {
        if (_configurationContext == null)
            PlayerConfig.Save();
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
        _onUpdateInventoryItem = OnUpdateInventoryItem;
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnInventoryUpdate", UpdateInventoryList);
        EventManager.SubscribeEvent("OnUpdateInventoryItem", _onUpdateInventoryItem);
        EventManager.SubscribeEvent("OnUseItem", _onUpdateInventoryItem);
    }

    private void UnsubscribeEvents()
    {
        if (_configurationContext != null)
            return;

        EventManager.UnsubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.UnsubscribeEvent("OnInventoryUpdate", UpdateInventoryList);
        if (_onUpdateInventoryItem != null)
        {
            EventManager.UnsubscribeEvent("OnUpdateInventoryItem", _onUpdateInventoryItem);
            EventManager.UnsubscribeEvent("OnUseItem", _onUpdateInventoryItem);
        }
    }

    private void OnLoadCharacter()
    {
        UpdateInventoryList();
    }

    /// <summary>
    ///     Calling when update inventory item
    /// </summary>
    /// <param name="slot"></param>
    private void OnUpdateInventoryItem(byte slot)
    {
        if (_configurationContext != null)
        {
            UpdateInventoryList();
            return;
        }

        this.SafeUi(() =>
        {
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
        if (_configurationContext != null)
        {
            this.SafeUi(PopulateScopedInventory);
            return;
        }

        this.SafeUi(() =>
        {
            if (!Visible || Game.Player?.Inventory == null)
                return;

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

    public void UpdateCharacterConfigurationLiveData(IpcLiveGameDataPayload liveData)
    {
        if (_configurationContext == null)
            return;

        _configurationContext.UpdateLiveData(liveData);
        UpdateInventoryList();
    }

    private void PopulateScopedInventory()
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
            return;

        listViewMain.BeginUpdate();
        try
        {
            listViewMain.Items.Clear();
            if (_selectedIndex != 0 || !HasUsableLiveData)
            {
                lblFreeSlots.Text = "Selected-character live inventory is unavailable.";
                pbInventoryStatus.Value = 0;
                pbInventoryStatus.Maximum = 1;
                return;
            }

            var liveData = _configurationContext.LiveData;
            var items = liveData.InventoryItems ?? new System.Collections.Generic.List<IpcItemInfo>();
            foreach (var item in items.OrderBy(item => item.Slot))
            {
                var name = string.IsNullOrWhiteSpace(item.Name) ? item.CodeName : item.Name;
                var row = listViewMain.Items.Add(item.Slot.ToString(), name, 0);
                row.Tag = item;
                row.SubItems.Add(item.Amount.ToString());
                var reference = Game.ReferenceManager?.GetRefItem(item.CodeName);
                if (reference != null)
                    row.LoadItemImageAsync(reference);
                var configured = ConfigurationProfile.Inventory.ItemsAtTrainplace.Contains(item.CodeName);
                if (configured)
                    row.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
            }

            var countText = liveData.InventoryTruncated
                ? $"{items.Count} / {liveData.TotalInventoryCount} (snapshot truncated)"
                : $"{items.Count} / {items.Count}"
                ;
            lblFreeSlots.Text = countText;
            pbInventoryStatus.Value = Math.Min(items.Count, 140);
            pbInventoryStatus.Maximum = 140;
        }
        finally
        {
            listViewMain.EndUpdate();
        }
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
            var useItemsAtTrainingPlace = ConfigurationProfile.Inventory.ItemsAtTrainplace;
            if (useItemsAtTrainingPlace.Contains(item.Record.CodeName))
                lvItem.Font = UiDesignTokens.GetFont(UiFontRole.BodyBold);
        }

        lvItem.LoadItemImageAsync(item.Record);
    }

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
        if (_configurationContext != null || listViewMain.SelectedIndices.Count != 1)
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
        if (_configurationContext != null)
            return;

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
        if (_configurationContext != null)
            return;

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
        if (_configurationContext != null)
        {
            if (listViewMain.SelectedItems.Count != 1 || listViewMain.SelectedItems[0].Tag is not IpcItemInfo scopedItem)
            {
                e.Cancel = true;
                return;
            }

            var configuredAtTraining = ConfigurationProfile.Inventory.ItemsAtTrainplace.Contains(scopedItem.CodeName);
            var configuredByPurpose = ConfigurationProfile.Inventory.AutoUseAccordingToPurpose.Contains(scopedItem.CodeName);
            useItemAtTrainingPlaceMenuItem.Visible = true;
            useItemAtTrainingPlaceMenuItem.Enabled = true;
            useItemAtTrainingPlaceMenuItem.Checked = configuredAtTraining;
            autoUseAccordingToPurposeToolStripMenuItem.Visible = true;
            autoUseAccordingToPurposeToolStripMenuItem.Enabled = true;
            autoUseAccordingToPurposeToolStripMenuItem.Checked = configuredByPurpose;
            useToolStripMenuItem.Visible = false;
            dropToolStripMenuItem.Visible = false;
            moveToLastDeathPositionToolStripMenuItem.Visible = false;
            moveToLastRecallPositionToolStripMenuItem.Visible = false;
            moveToPetToolStripMenuItem.Visible = false;
            moveToPlayerToolStripMenuItem.Visible = false;
            selectMapLocationToolStripMenuItem.Visible = false;
            return;
        }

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
            var useItems = ConfigurationProfile.Inventory.ItemsAtTrainplace;
            useItemAtTrainingPlaceMenuItem.Checked = useItems.Contains(inventoryItem.Record.CodeName);
            useItemAtTrainingPlaceMenuItem.Enabled = true;

            var purposiveItems = ConfigurationProfile.Inventory.AutoUseAccordingToPurpose;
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
        if (_configurationContext != null)
            return;

        Task.Run(() => Game.Player?.Inventory?.Sort());
    }

    private void checkAutoSort_CheckedChanged(object sender, EventArgs e)
    {
        ConfigurationProfile.Inventory.AutoSort = checkAutoSort.Checked;
        SaveConfigurationProfile();
    }

    private void useItemAtTrainingPlaceMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedItems.Count == 0)
            return;

        var lvItem = listViewMain.SelectedItems[0];
        var itemsToUse = ConfigurationProfile.Inventory.ItemsAtTrainplace;
        var codeName = lvItem.Tag is IpcItemInfo ipcItem
            ? ipcItem.CodeName
            : (lvItem.Tag as InventoryItem)?.Record?.CodeName;
        if (string.IsNullOrWhiteSpace(codeName))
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
        ConfigurationProfile.Inventory.ItemsAtTrainplace = itemsToUse;
        SaveConfigurationProfile();
    }

    private void autoUseAccordingToPurposeToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listViewMain.SelectedItems.Count == 0)
            return;

        var lvItem = listViewMain.SelectedItems[0];

        var itemsToUse = ConfigurationProfile.Inventory.AutoUseAccordingToPurpose;
        var codeName = lvItem.Tag is IpcItemInfo ipcItem
            ? ipcItem.CodeName
            : (lvItem.Tag as InventoryItem)?.Record?.CodeName;
        if (string.IsNullOrWhiteSpace(codeName))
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
        ConfigurationProfile.Inventory.AutoUseAccordingToPurpose = itemsToUse;
        SaveConfigurationProfile();
    }

    /// <summary>
    ///     Occurs before Main form is displayed.
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void Main_Load(object sender, EventArgs e)
    {
        checkAutoSort.Checked = ConfigurationProfile.Inventory.AutoSort;
        btnSort.Enabled = _configurationContext == null;
        buttonUseItem.Enabled = _configurationContext == null;
        if (_configurationContext != null)
            UpdateInventoryList();
    }
}

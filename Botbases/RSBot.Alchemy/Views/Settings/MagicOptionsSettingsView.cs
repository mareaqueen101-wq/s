using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using RSBot.Alchemy.Bot;
using RSBot.Alchemy.Bundle.Magic;
using RSBot.Alchemy.Client.ReferenceObjects;
using RSBot.Alchemy.Helper;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Event;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Item;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Alchemy.Views.Settings;

[ToolboxItem(false)]
public partial class MagicOptionsSettingsView : DoubleBufferedControl
{
    #region Members

    private bool _reloadConfig;
    private bool _eventsSubscribed;

    #endregion Members

    #region Constructor

    /// <summary>
    ///     Subscribes several events
    /// </summary>
    public MagicOptionsSettingsView()
    {
        InitializeComponent();

        EventManager.SubscribeEvent("OnEnterGame", SubscribeMainFormEvents);
    }

    #endregion Constructor

    private class MagicStoneListViewItemTag
    {
        public InventoryItem? Item { get; set; }
        public RefMagicOpt? MagicOption { get; set; }

        public MagicOptionInfo? MagicOptionInfo { get; set; }
    }

    #region Events

    /// <summary>
    ///     Subscribes to the ItemChanged event once.
    /// </summary>
    private void SubscribeMainFormEvents()
    {
        if (_eventsSubscribed || Globals.View == null)
            return;

        Globals.View.ItemChanged += View_ItemChanged;
        Globals.View.EngineChanged += View_EngineChanged;
        _eventsSubscribed = true;
    }

    private void View_EngineChanged(InventoryItem item, AlchemyEngine alchemyEngine)
    {
        PopulateListView();
    }

    /// <summary>
    ///     Will be triggered when the selected item changed
    /// </summary>
    /// <param name="item"></param>
    private void View_ItemChanged(InventoryItem item)
    {
        PopulateListView();
    }

    /// <summary>
    ///     Will be triggered when a list view item was selected
    /// </summary>
    /// <param name="sender"></param>
    /// <param name="e"></param>
    private void lvMagicOptions_ItemChecked(object sender, ItemCheckedEventArgs e)
    {
        var tag = e.Item.Tag as MagicStoneListViewItemTag;

        if (
            (tag.MagicOptionInfo != null && tag?.MagicOptionInfo?.Value >= tag?.MagicOptionInfo?.Record?.GetMaxValue())
            || tag.Item == null
        )
        {
            e.Item.Checked = false;

            return;
        }

        ReloadConfig();
    }

    #endregion Events

    #region Methods

    /// <summary>
    ///     Populate the list view of available magic options for the selected item
    /// </summary>
    public void PopulateListView()
    {
        this.SafeUi(() =>
        {
            var selectedItem = Globals.View?.SelectedItem;
            if (selectedItem == null)
                return;

            lvMagicOptions.BeginUpdate();
            try
            {
                lvMagicOptions.Items.Clear();
                _reloadConfig = false;

                var assignments = Game.ReferenceManager.GetAssignments(
                    selectedItem.Record.TypeID3,
                    selectedItem.Record.TypeID4
                );
                var palette = UiThemeManager.Current;
                var boldFont = UiDesignTokens.GetFont(UiFontRole.BodyBold);

                foreach (var assignment in assignments)
                {
                    if (assignment == null)
                        continue;

                    var matchingMagicStones = AlchemyItemHelper.GetStonesByGroup(selectedItem, assignment.Group);

                    MagicOptionInfo currentMagicOptionInfo = null;
                    if (selectedItem.MagicOptions != null)
                    {
                        foreach (var magicOption in selectedItem.MagicOptions)
                        {
                            if (magicOption.Record?.Group != assignment.Group)
                                continue;

                            if (magicOption.Record.Level != selectedItem.Record.Degree)
                            {
                                var actualMagicOption = Game.ReferenceManager.GetMagicOption(
                                    assignment.Group,
                                    (byte)selectedItem.Record.Degree
                                );

                                matchingMagicStones = AlchemyItemHelper.GetStonesByGroup(
                                    magicOption.Record.Level,
                                    assignment.Group
                                );

                                currentMagicOptionInfo = new MagicOptionInfo
                                {
                                    Id = actualMagicOption.Id,
                                    Value = magicOption.Value,
                                };
                            }
                            else
                            {
                                currentMagicOptionInfo = magicOption;
                            }

                            break;
                        }
                    }

                    var canBeIncreased = matchingMagicStones.Any();

                    if (
                        currentMagicOptionInfo != null
                        && currentMagicOptionInfo.Value >= currentMagicOptionInfo.Record.GetMaxValue()
                    )
                        canBeIncreased = false;

                    var refMagicOption = Game.ReferenceManager.GetMagicOption(
                        assignment.Group,
                        (byte)selectedItem.Record.Degree
                    );
                    if (refMagicOption == null)
                        continue;

                    var item = new ListViewItem(assignment.GetGroupTranslation())
                    {
                        Tag = new MagicStoneListViewItemTag
                        {
                            Item = matchingMagicStones.FirstOrDefault(),
                            MagicOption = assignment,
                            MagicOptionInfo = currentMagicOptionInfo,
                        },
                        ForeColor = canBeIncreased ? palette.Success : palette.Error,
                        Font = boldFont,
                    };

                    item.SubItems.Add(currentMagicOptionInfo == null ? "0" : currentMagicOptionInfo.Value.ToString());
                    item.SubItems.Add(refMagicOption.GetMaxValue().ToString());
                    var stoneText = !matchingMagicStones.Any() ? "x0" : $"x{matchingMagicStones.Sum(i => i.Amount)}";
                    item.SubItems.Add(stoneText);

                    var firstStoneId = matchingMagicStones.FirstOrDefault()?.ItemId;
                    var isConfigured =
                        Globals.Botbase.MagicBundleConfig != null
                        && Globals.Botbase.MagicBundleConfig.MagicStones.Keys.Any(i => i.Record.ID == firstStoneId);
                    item.Checked = isConfigured && canBeIncreased;

                    lvMagicOptions.Items.Add(item);
                }

                _reloadConfig = true;
                ReloadConfig();
            }
            catch (Exception ex)
            {
                Log.Debug($"[Alchemy] Unknown error while populating magic options settings list: {ex.Message}");
            }
            finally
            {
                lvMagicOptions.EndUpdate();
            }
        });
    }

    /// <summary>
    ///     Reloads the configuration with the new selection of magic options
    /// </summary>
    private void ReloadConfig()
    {
        if (!_reloadConfig)
            return;

        Globals.Botbase.MagicBundleConfig = new MagicBundleConfig
        {
            Item = Globals.View.SelectedItem,
            MagicStones = new Dictionary<InventoryItem, RefMagicOpt>(),
        };

        try
        {
            foreach (ListViewItem item in lvMagicOptions.CheckedItems)
            {
                var invItem = (MagicStoneListViewItemTag)item.Tag;

                if (invItem.Item != null)
                    Globals.Botbase.MagicBundleConfig.MagicStones.Add(invItem.Item, invItem.MagicOption);
            }
        }
        catch (Exception e)
        {
            Log.Warn($"[Alchemy] Unhandled exception while reloading magic options configuration: {e.Message}");
        }
    }

    #endregion Methods
}

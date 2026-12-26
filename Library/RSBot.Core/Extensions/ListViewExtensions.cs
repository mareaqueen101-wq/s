using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Skill;

namespace RSBot.Core.Extensions;

public static class ListViewExtensions
{
    /// <summary>
    ///     The cached image list for skills
    /// </summary>
    public static ImageList StaticImageList;

    /// <summary>
    ///     The cached image list for items
    /// </summary>
    public static ImageList StaticItemsImageList;

    /// <summary>
    ///     <inheritdoc />
    /// </summary>
    static ListViewExtensions()
    {
        StaticImageList = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(24, 24) };

        StaticItemsImageList = new ImageList { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(24, 24) };
    }

    /// <summary>
    ///     The sync object
    /// </summary>
    private static object _lock { get; } = new();

    /// <summary>
    ///     Load the skill image into the ImageList of the <seealso cref="ListViewItem" />
    /// </summary>
    public static Task LoadSkillImage(this ListViewItem listViewItem)
    {
        lock (_lock)
        {
            try
            {
                if (listViewItem.Tag is SkillInfo skill)
                {
                    var imageKey = "skill:" + skill.Id;
                    if (!StaticImageList.Images.ContainsKey(imageKey))
                        StaticImageList.Images.Add(imageKey, skill.Record.GetIcon());

                    //Renders the image
                    listViewItem.ImageKey = imageKey;
                }

                if (listViewItem.Tag is ItemPerk perk)
                {
                    var imageKey = "perk:" + perk.ItemId;
                    if (!StaticImageList.Images.ContainsKey(imageKey))
                        StaticImageList.Images.Add(imageKey, perk.Item?.GetIcon() ?? new Bitmap(0, 0));

                    listViewItem.ImageKey = imageKey;
                }
            }
            catch
            {
                Log.Debug("Error while loading skill image");
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Load the item image into the ListViewItem
    /// </summary>
    public static Task LoadItemImage(this ListViewItem listViewItem, RefObjItem item)
    {
        lock (_lock)
        {
            //No need to reload the image from the PK2
            if (!StaticItemsImageList.Images.ContainsKey(item.CodeName))
                StaticItemsImageList.Images.Add(item.CodeName, item.GetIcon());

            //Renders the image
            listViewItem.ImageKey = item.CodeName;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Loads a skill icon directly from the media PK2 by its reference icon file name,
    ///     without requiring the item/skill to be resolvable through local reference data.
    ///     Used for entries rendered from the live-data payload (Configure Character dialog).
    /// </summary>
    public static void LoadSkillIconFromMedia(this ListViewItem listViewItem, string iconFile)
    {
        if (string.IsNullOrWhiteSpace(iconFile))
            return;

        lock (_lock)
        {
            try
            {
                var imageKey = "media-skill:" + iconFile;
                if (!StaticImageList.Images.ContainsKey(imageKey))
                {
                    if (Game.MediaPk2 == null)
                        Game.InitializeArchiveFiles();

                    if (Game.MediaPk2 != null && Game.MediaPk2.TryGetFile("icon\\" + iconFile, out var file))
                        StaticImageList.Images.Add(imageKey, file.ToImage());
                }

                if (StaticImageList.Images.ContainsKey(imageKey))
                    listViewItem.ImageKey = imageKey;
            }
            catch (Exception ex)
            {
                Log.Debug($"Error while loading media skill icon '{iconFile}': {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Loads an item icon directly from the media PK2 by its reference icon file name,
    ///     without requiring the item to be resolvable through local reference data. Used for
    ///     inventory rows rendered from the live-data payload (Configure Character dialog).
    /// </summary>
    public static void LoadItemImageFromMedia(this ListViewItem listViewItem, string iconFile, string imageKey)
    {
        if (string.IsNullOrWhiteSpace(iconFile) || string.IsNullOrWhiteSpace(imageKey))
            return;

        lock (_lock)
        {
            try
            {
                if (!StaticItemsImageList.Images.ContainsKey(imageKey))
                {
                    if (Game.MediaPk2 == null)
                        Game.InitializeArchiveFiles();

                    if (Game.MediaPk2 != null && Game.MediaPk2.TryGetFile("icon\\" + iconFile, out var file))
                        StaticItemsImageList.Images.Add(imageKey, file.ToImage());
                }

                if (StaticItemsImageList.Images.ContainsKey(imageKey))
                    listViewItem.ImageKey = imageKey;
            }
            catch (Exception ex)
            {
                Log.Debug($"Error while loading media item icon '{iconFile}': {ex.Message}");
            }
        }
    }

    /// <summary>
    ///     Load the skill image into the ImageList of the <seealso cref="ListViewItem" /> with async
    /// </summary>
    public static async void LoadSkillImageAsync(this ListViewItem item)
    {
        await item.LoadSkillImage();
    }

    /// <summary>
    ///     Load the skill image into the ImageList of the <seealso cref="ListViewItem" /> with async
    /// </summary>
    public static async void LoadItemImageAsync(this ListViewItem listViewItem, RefObjItem item)
    {
        await listViewItem.LoadItemImage(item);
    }

    /// <summary>
    ///     Load the skill image into the ImageList of the <seealso cref="ListViewItem" /> with async
    /// </summary>
    public static async void LoadItemImageAsync(this ListViewItem listViewItem, RefShopGood good)
    {
        try
        {
            var refPackageItem = Game.ReferenceManager.GetRefPackageItem(good.RefPackageItemCodeName);
            var refItem = Game.ReferenceManager.GetRefItem(refPackageItem.RefItemCodeName);

            await listViewItem.LoadItemImage(refItem);
        }
        catch { }
    }

    /// <summary>
    ///     Loads the skill images into the ImageList of the <seealso cref="ListView" /> control.
    /// </summary>
    public static async void LoadSkillImagesAsync(this ListView listView)
    {
        listView.BeginUpdate();

        foreach (ListViewItem item in listView.Items)
            await item.LoadSkillImage();

        listView.EndUpdate();
    }
}

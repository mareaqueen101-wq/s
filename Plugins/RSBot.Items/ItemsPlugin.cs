using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Plugins;

namespace RSBot.Items
{
    public class ItemsPlugin : IPlugin
    {
        /// <inheritdoc />
        public string InternalName => "RSBot.Items";
        public static ItemsPlugin Instance { get; private set; }
        public ItemsManager Manager { get; private set; }

        /// <inheritdoc />
        public void Initialize()
        {
            Instance = this;
            Manager = new ItemsManager();
        }

        /// <inheritdoc />
        public void OnLoadCharacter()
        {
            // Profile -> runtime managers: covers login and the IPC reload_config path so a
            // saved configuration actually takes effect in this process (headless child).
            ShoppingManager.Enabled = PlayerConfig.Profile.Shopping.Enabled;
            ShoppingManager.RepairGear = PlayerConfig.Profile.Shopping.RepairGear;
            ShoppingManager.SellPetItems = PlayerConfig.Profile.Shopping.SellPetItems;
            ShoppingManager.StorePetItems = PlayerConfig.Profile.Shopping.StorePetItems;
            ShoppingManager.LoadFilters();
            PickupManager.LoadFilter();
        }
    }
}

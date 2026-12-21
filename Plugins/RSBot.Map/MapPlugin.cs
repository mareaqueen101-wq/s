using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.Plugins;

namespace RSBot.Map
{
    public class MapPlugin : IPlugin
    {
        public string InternalName => "RSBot.Map";
        public static MapPlugin Instance { get; private set; }
        public MapManager Manager { get; private set; }

        public void Initialize()
        {
            Instance = this;
            Manager = new MapManager();

            // Apply the per-character collision preference after the live configuration is
            // (re)loaded or applied. PlayerConfig.Save() is a no-op while the Configure
            // Character dialog holds its editing scope, so this never runs for another
            // character's in-dialog edits.
            EventManager.SubscribeEvent("OnSavePlayerConfig", ApplyCollisionPreference);
        }

        public void OnLoadCharacter()
        {
            Views.View.Instance?.InitUniqueObjects();
            ApplyCollisionPreference();
        }

        private static void ApplyCollisionPreference()
        {
            if (PlayerConfig.Profile.EnableCollisionDetection is bool enabled)
                Kernel.EnableCollisionDetection = enabled;
        }
    }
}

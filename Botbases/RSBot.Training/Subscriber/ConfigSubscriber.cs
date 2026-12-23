using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Training.Bundle;

namespace RSBot.Training.Subscriber;

internal class ConfigSubscriber
{
    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    public static void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnEnterGame", ReloadSettings);
        EventManager.SubscribeEvent("OnSavePlayerConfig", ReloadSettings);
    }

    /// <summary>
    ///     Configurations the subscriber on save player settings.
    /// </summary>
    private static void ReloadSettings()
    {
        if (Container.Lock == null || Container.Bot == null)
            return;

        // A Configure Character dialog saving another character must not reload this
        // process's live bot and bundles from that character's working copy.
        if (PlayerConfig.IsScopeActive && !LiveDataHub.CanUseLocalSession)
            return;

        lock (Container.Lock)
        {
            //Reload the botbase config
            Container.Bot.Reload();

            //Reload all bundles to apply the new configuration
            Bundles.Reload();
        }
    }
}

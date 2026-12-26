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
        // Before Register() there is no bot to reload. Container.Bot is the only readiness signal.
        if (Container.Bot == null)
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

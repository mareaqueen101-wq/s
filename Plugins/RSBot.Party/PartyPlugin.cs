using System;
using System.Collections.Generic;
using System.Linq;
using RSBot.Core;
using RSBot.Core.Client.ReferenceObjects;
using RSBot.Core.Event;
using RSBot.Core.Objects.Party;
using RSBot.Core.Plugins;
using RSBot.Party.Bundle.PartyMatching.Objects;
using RSBot.Party.Subscribers;

namespace RSBot.Party
{
    public class PartyPlugin : IPlugin
    {
        public string InternalName => "RSBot.Party";
        public static PartyPlugin Instance { get; private set; }
        public PartyManager Manager { get; private set; }

        public void Initialize()
        {
            PartySubscriber.SubscribeEvents();
            Instance = this;
            Manager = new PartyManager();

            // After the live configuration is (re)loaded/applied, rebuild the shared
            // runtime from the profile.
            EventManager.SubscribeEvent("OnSavePlayerConfig", () => Bundle.Container.Refresh());
        }

        public void OnLoadCharacter()
        {
            // Profile -> shared runtime: covers login and the IPC reload_config path so a
            // saved configuration actually takes effect in this process (headless child).
            Bundle.Container.Refresh();
        }

    }
}

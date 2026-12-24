using System.Linq;
using RSBot.Core.Components;

namespace RSBot.Core
{
    public class BotCL
    {
        public static void Initialize(string profile)
        {
            ProfileManager.SetSelectedProfile(profile);
            GlobalConfig.Load();
            Kernel.Initialize();
            Game.Initialize();
            Game.InitializeArchiveFiles();
            // Mirror the UI's translation selection: without this, RefText falls back to
            // language column 0 (the Service column) and every GetTranslation returns "1"
            // in headless instances, which then leaks into live-data payloads.
            Game.ReferenceManager.LanguageTab = GlobalConfig.Profile.TranslationIndex;
            Game.ReferenceManager.Load();
            Kernel.PluginManager.LoadAssemblies(true);
            Kernel.BotbaseManager.LoadAssemblies(true);

            var botName = GlobalConfig.Profile.Bot.BotbaseName;
            var selectedBotbase = Kernel.BotbaseManager.Bots.FirstOrDefault(bot => bot.Value.Name == botName);
            if (selectedBotbase.Value != null)
            {
                Kernel.Bot.SetBotbase(selectedBotbase.Value);
            }
            else
            {
                var fallback = Kernel.BotbaseManager.Bots.FirstOrDefault();
                if (fallback.Value != null)
                    Kernel.Bot.SetBotbase(fallback.Value);
            }

            LoadExtensions();
        }

        public static void LoadExtensions()
        {
            foreach (var plugin in Kernel.PluginManager.Extensions.Values)
                plugin.Initialize();
        }
    }
}

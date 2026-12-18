using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.Plugins;

namespace RSBot.Party
{
    public class PartyView : IPluginView, ICharacterConfigurationViewProvider
    {
        public string InternalName => "RSBot.Party";
        public string DisplayName => "Party";
        public bool DisplayAsTab => true;
        public int Index => 3;
        public bool RequireIngame => true;
        public Control View => Views.View.Instance;

        public Control CreateCharacterConfigurationView(CharacterConfigurationContext context) =>
            new Views.Main(context);

        public void Translate()
        {
            LanguageManager.Translate(View, Kernel.Language);
            LanguageManager.Translate(Views.View.PartyWindow, Kernel.Language);
        }
    }
}

using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.Plugins;

namespace RSBot.Protection
{
    public class ProtectionView : IPluginView, ICharacterConfigurationViewProvider
    {
        public string InternalName => "RSBot.Protection";
        public string DisplayName => "Protection";
        public bool DisplayAsTab => true;
        public int Index => 2;
        public bool RequireIngame => true;
        public Control View => Views.View.Instance;

        public Control CreateCharacterConfigurationView(CharacterConfigurationContext context) =>
            new Views.Main(context);

        public void Translate()
        {
            LanguageManager.Translate(View, Kernel.Language);
            (View as Views.Main)?.RefreshRepairHammerLocalization();
        }
    }
}

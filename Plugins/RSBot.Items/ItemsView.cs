using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.Plugins;

namespace RSBot.Items
{
    public class ItemsView : IPluginView, ICharacterConfigurationViewProvider
    {
        /// <inheritdoc />
        public string InternalName => "RSBot.Items";

        /// <inheritdoc />
        public string DisplayName => "Items";

        /// <inheritdoc />
        public bool DisplayAsTab => true;

        /// <inheritdoc />
        public int Index => 5;

        /// <inheritdoc />
        public bool RequireIngame => true;

        /// <inheritdoc />
        public Control View => Views.View.Instance;

        public Control CreateCharacterConfigurationView(CharacterConfigurationContext context) =>
            new Views.Main(context);

        /// <inheritdoc />
        public void Translate()
        {
            LanguageManager.Translate(View, Kernel.Language);
        }
    }
}

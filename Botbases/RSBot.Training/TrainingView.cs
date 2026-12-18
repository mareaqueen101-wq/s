using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.MultiChar;
using RSBot.Core.Plugins;

namespace RSBot.Training
{
    public class TrainingView : IBotbaseView, ICharacterConfigurationViewProvider
    {
        public string Name => "RSBot.Training";

        public string DisplayName => "Training";

        public string TabText => DisplayName;

        /// <summary>
        ///     Gets the view.
        /// </summary>
        /// <returns></returns>
        public Control View => Views.View.Instance;

        public Control CreateCharacterConfigurationView(CharacterConfigurationContext context) =>
            new Views.Main(context);

        /// <summary>
        ///     Translate the botbase plugin
        /// </summary>
        /// <param name="language">The language</param>
        public void Translate()
        {
            LanguageManager.Translate(View, Kernel.Language);
        }
    }
}

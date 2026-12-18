using System.Windows.Forms;
using RSBot.Core.MultiChar;

namespace RSBot.Core.Plugins;

/// <summary>
/// Optional contract for an original plugin view that can be hosted against a cloned,
/// character-scoped profile without saving global PlayerConfig or executing runtime actions.
/// </summary>
public interface ICharacterConfigurationViewProvider
{
    Control CreateCharacterConfigurationView(CharacterConfigurationContext context);
}

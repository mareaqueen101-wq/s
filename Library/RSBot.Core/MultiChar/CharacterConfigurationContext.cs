using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.PlayerConfigProfile;

namespace RSBot.Core.MultiChar;

/// <summary>
/// Explicit, non-persisting configuration scope passed to original plugin views when they are
/// hosted by Bot Manager. The profile is a dialog-owned clone; its owner persists it only on Save.
/// </summary>
public sealed class CharacterConfigurationContext
{
    public PlayerConfig.PlayerConfigProfile Profile { get; }
    public IpcLiveGameDataPayload LiveData { get; private set; }
    public bool HasFreshLiveData => LiveData?.IsUsableForCharacterConfiguration() == true;

    public CharacterConfigurationContext(
        PlayerConfig.PlayerConfigProfile profile,
        IpcLiveGameDataPayload liveData = null
    )
    {
        Profile = profile ?? throw new System.ArgumentNullException(nameof(profile));
        LiveData = liveData;
    }

    public void UpdateLiveData(IpcLiveGameDataPayload liveData) => LiveData = liveData;
}

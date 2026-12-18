using RSBot.Core.MultiChar.Ipc;

namespace RSBot.Core.Plugins;

/// <summary>Optional refresh hook for an original configuration view that displays live IPC data.</summary>
public interface ICharacterConfigurationLiveDataConsumer
{
    void UpdateCharacterConfigurationLiveData(IpcLiveGameDataPayload liveData);
}

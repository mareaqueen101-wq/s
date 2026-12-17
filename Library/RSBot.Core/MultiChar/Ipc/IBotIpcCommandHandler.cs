namespace RSBot.Core.MultiChar.Ipc;

/// <summary>
/// Child-process command execution surface invoked by <see cref="BotIpcClient" />.
/// </summary>
public interface IBotIpcCommandHandler
{
    IpcTelemetryPayload GetTelemetry();
    IpcAckPayload StartBot();
    IpcAckPayload StopBot();
    IpcAckPayload PauseBot();
    IpcAckPayload ResumeBot();
    IpcAckPayload ReloadConfig();
    IpcLiveGameDataPayload GetLiveGameData() =>
        new() { HasLiveSession = false, DataSourceMessage = "Live game data handler is not available." };
    void RequestShutdown();
}

using System;
using System.Threading;
using System.Threading.Tasks;
using RSBot.CommandCenter.Components;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Network;

namespace RSBot.CommandCenter.Network.Handler;

internal class EmoticonRequest : IPacketHandler
{
    private static long _lastWarnTick;

    public ushort Opcode => 0x3091;

    public PacketDestination Destination => PacketDestination.Server;

    public void Invoke(Packet packet)
    {
        if (packet == null || !PluginConfig.Enabled)
            return;

        EmoticonType type;
        try
        {
            type = (EmoticonType)packet.ReadByte();
        }
        catch (Exception ex)
        {
            LogThrottled($"[Command center] Could not read emoticon packet: {ex.Message}");
            return;
        }

        var emoticon = Emoticons.GetEmoticonItemByType(type);
        if (emoticon == null)
        {
            LogThrottled($"[Command center] Ignoring unrecognized emoticon type {(byte)type}.");
            return;
        }

        var assignedCommand = PluginConfig.GetAssignedEmoteCommand(emoticon.Name);
        if (
            string.IsNullOrWhiteSpace(assignedCommand)
            || string.Equals(assignedCommand, "none", StringComparison.OrdinalIgnoreCase)
        )
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var result = CommandManager.ExecuteCommand(assignedCommand);
                if (!result.Succeeded)
                {
                    Log.Warn(
                        $"[Command center] Command '{assignedCommand}' for '{emoticon.Name}' failed: {result.Message}"
                    );
                    Game.ShowNotification($"[RSBot] {result.Message}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn(
                    $"[Command center] Error for '{emoticon.Name}' command '{assignedCommand}': {ex.Message}"
                );
            }
        });
    }

    private static void LogThrottled(string message)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastWarnTick);
        if (now - last < 2000)
            return;

        if (Interlocked.CompareExchange(ref _lastWarnTick, now, last) == last)
            Log.Warn(message);
    }
}

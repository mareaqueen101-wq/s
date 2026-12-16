using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using RSBot.CommandCenter.Components;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Components.Command;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.Core.Objects;

namespace RSBot.CommandCenter.Network.Hook;

internal class ChatRequestHook : IPacketHook
{
    private static long _lastInvalidLogTick;

    public ushort Opcode => 0x7025;

    public PacketDestination Destination => PacketDestination.Server;

    public Packet ReplacePacket(Packet packet)
    {
        if (packet == null || !PluginConfig.Enabled)
            return packet;

        string message;
        try
        {
            var type = (ChatType)packet.ReadByte();
            if (type == ChatType.Private)
                return ResetAndReturn(packet);

            packet.ReadByte(); // chatIndex

            if (Game.ClientType > GameClientType.Vietnam)
                packet.ReadByte(); // has linking

            if (Game.ClientType >= GameClientType.Chinese_Old)
                packet.ReadByte();

            message = packet.ReadConditonalString();
        }
        catch (Exception ex)
        {
            LogThrottled($"[Command center] Could not parse outgoing chat packet: {ex.Message}");
            return ResetAndReturn(packet);
        }

        if (string.IsNullOrEmpty(message) || !message.StartsWith('\\') || message.StartsWith(@"\\"))
            return ResetAndReturn(packet);

        var parsed = CommandParser.Parse(message);
        if (!parsed.IsValid)
        {
            var error = parsed.ErrorMessage ?? "Invalid command syntax.";
            LogThrottled($"[Command center] {error}");
            Game.ShowNotification($"[RSBot] {error}");
            return null;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var result = CommandManager.ExecuteCommand(message);
                if (!result.Succeeded)
                {
                    LogThrottled($"[Command center] Command '{parsed.Name}' failed: {result.Message}");
                    Game.ShowNotification($"[RSBot] {result.Message}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn($"[Command center] Unhandled error executing '{parsed.Name}': {ex.Message}");
                Game.ShowNotification($"[RSBot] Error executing '{parsed.Name}': {ex.Message}");
            }
        });

        return null;
    }

    private static Packet ResetAndReturn(Packet packet)
    {
        packet?.SeekRead(0, SeekOrigin.Begin);
        return packet;
    }

    private static void LogThrottled(string message)
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastInvalidLogTick);
        if (now - last < 2000)
            return;

        if (Interlocked.CompareExchange(ref _lastInvalidLogTick, now, last) == last)
            Log.Warn(message);
    }
}

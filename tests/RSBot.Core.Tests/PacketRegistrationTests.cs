using System;
using RSBot.Core.Network;
using Xunit;

namespace RSBot.Core.Tests;

// DEF-06: registering a handler or hook while packets are dispatched must not break that dispatch.
public class PacketRegistrationTests
{
    private const ushort TestOpcode = 0xF7F1;

    [Fact]
    public void RegisterHandler_FromInsideDispatch_DoesNotThrow()
    {
        var late = new NoopHandler();
        var first = new RegisteringHandler(late);
        PacketManager.RegisterHandler(first);

        try
        {
            Action dispatch = () => PacketManager.CallHandler(LockedPacket(), PacketDestination.Client);
            var exception = Record.Exception(dispatch);

            Assert.Null(exception);
        }
        finally
        {
            PacketManager.RemoveHandler(first);
            PacketManager.RemoveHandler(late);
        }
    }

    [Fact]
    public void RegisterHook_FromInsideDispatch_DoesNotThrow()
    {
        var late = new NoopHook();
        var first = new RegisteringHook(late);
        PacketManager.RegisterHook(first);

        try
        {
            Action dispatch = () => PacketManager.CallHook(LockedPacket(), PacketDestination.Client);
            var exception = Record.Exception(dispatch);

            Assert.Null(exception);
        }
        finally
        {
            PacketManager.RemoveHook(first);
            PacketManager.RemoveHook(late);
        }
    }

    // Dispatch rewinds the packet after each handler, so the packet must be locked as real traffic is.
    private static Packet LockedPacket()
    {
        var packet = new Packet(TestOpcode);
        packet.Lock();
        return packet;
    }

    private sealed class NoopHandler : IPacketHandler
    {
        public ushort Opcode => TestOpcode;

        public PacketDestination Destination => PacketDestination.Client;

        public void Invoke(Packet packet) { }
    }

    private sealed class RegisteringHandler : IPacketHandler
    {
        private readonly IPacketHandler _late;
        private bool _done;

        public RegisteringHandler(IPacketHandler late)
        {
            _late = late;
        }

        public ushort Opcode => TestOpcode;

        public PacketDestination Destination => PacketDestination.Client;

        public void Invoke(Packet packet)
        {
            if (_done)
                return;

            _done = true;
            PacketManager.RegisterHandler(_late);
        }
    }

    private sealed class NoopHook : IPacketHook
    {
        public ushort Opcode => TestOpcode;

        public PacketDestination Destination => PacketDestination.Client;

        public Packet ReplacePacket(Packet packet) => packet;
    }

    private sealed class RegisteringHook : IPacketHook
    {
        private readonly IPacketHook _late;
        private bool _done;

        public RegisteringHook(IPacketHook late)
        {
            _late = late;
        }

        public ushort Opcode => TestOpcode;

        public PacketDestination Destination => PacketDestination.Client;

        public Packet ReplacePacket(Packet packet)
        {
            if (!_done)
            {
                _done = true;
                PacketManager.RegisterHook(_late);
            }

            return packet;
        }
    }
}

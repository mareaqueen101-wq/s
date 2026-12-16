using System;
using System.IO;
using System.Text;
using RSBot.Core.Network;
using RSBot.FileSystem.Local.IO;
using Xunit;

namespace RSBot.Core.Tests;

public class PacketAndFileReaderTests
{
    [Fact]
    public void Packet_RoundTripsUnicodeAndUtf8Strings()
    {
        using var packet = new Packet(0x1001);
        packet.WriteUnicode("OasisBot");
        packet.WriteUnicode(null);
        packet.WriteString("hello-utf8", 65001);
        packet.Lock();

        Assert.Equal("OasisBot", packet.ReadUnicode());
        Assert.Equal(string.Empty, packet.ReadUnicode());
        Assert.Equal("hello-utf8", packet.ReadString(65001));
    }

    [Fact]
    public void Packet_WriteUnicode_ThrowsWhenLengthExceedsUShortMaxValue()
    {
        using var packet = new Packet(0x1002);
        var tooLong = new string('x', ushort.MaxValue + 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => packet.WriteUnicode(tooLong));
    }

    [Fact]
    public void LocalFileReader_Read_SeeksToOffsetAndValidatesBounds()
    {
        var data = Encoding.ASCII.GetBytes("0123456789ABCDEF");
        using var stream = new MemoryStream(data);
        using var reader = new LocalFileReader(stream);

        var slice = reader.Read(4, 6);
        Assert.Equal("456789", Encoding.ASCII.GetString(slice));

        var allBytes = reader.ReadAllBytes();
        Assert.Equal(data, allBytes);

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(0, -1));
        Assert.Throws<IOException>(() => reader.Read(14, 4));
    }
}

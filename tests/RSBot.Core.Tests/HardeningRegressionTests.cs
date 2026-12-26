using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using RSBot.Core.Components;
using RSBot.Core.Extensions;
using RSBot.Core.Network;
using RSBot.FileSystem;
using RSBot.FileSystem.Local.IO;
using RSBot.FileSystem.PackFile.IO;
using Xunit;

namespace RSBot.Core.Tests;

public class HardeningRegressionTests
{
    [Fact]
    public void Packet_WriteObjectOverloads_HandleNullAndOverflow()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        using var packet = new Packet(0x1010);
        packet.WriteString((object)null);
        packet.WriteUnicode((object)null);
        packet.WriteString((object)"abc");
        packet.WriteUnicode((object)"xyz");
        packet.Lock();

        Assert.Equal(string.Empty, packet.ReadString());
        Assert.Equal(string.Empty, packet.ReadUnicode());
        Assert.Equal("abc", packet.ReadString());
        Assert.Equal("xyz", packet.ReadUnicode());

        using var overflowPacket = new Packet(0x1011);
        object tooLong = new string('x', ushort.MaxValue + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => overflowPacket.WriteUnicode(tooLong));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Default")]
    [InlineData("default")]
    public void ProfileManager_Remove_RejectsInvalidAndDefaultProfiles(string profileName)
    {
        Assert.False(ProfileManager.Remove(profileName));
    }

    [Fact]
    public void ProfileManager_SelectedProfile_IsAlwaysValid()
    {
        Assert.True(ProfileManager.IsValidProfileName(ProfileManager.SelectedProfile));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Config_Constructor_RejectsNullOrWhitespacePath(string path)
    {
        Assert.ThrowsAny<ArgumentException>(() => new Config<ConfigTests.SampleConfig>(path));
    }

    [Fact]
    public async Task GlobalConfig_Profile_ConcurrentReadsReturnSingleInstance()
    {
        var profiles = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => GlobalConfig.Profile)));
        var first = profiles[0];

        Assert.NotNull(first);
        Assert.All(profiles, profile => Assert.Same(first, profile));
    }

    [Fact]
    public void Log_NullArguments_DoNotThrow()
    {
        Log.Notify(null);
        Log.Debug(null);
        Log.Warn(null);
        Log.Error(null);
        Log.Status(null);
        Log.Fatal(null);
    }

    [Fact]
    public void ScriptManager_HandlesNullCommandsAndTruncatedMoveLines()
    {
        var previousCommands = ScriptManager.Commands;
        try
        {
            ScriptManager.Commands = null;
            Assert.Empty(ScriptManager.GetWalkScript());

            ScriptManager.Commands = new[] { null, "   ", "move 1 2", "move 1.0 2.0 3.0 100 120" };
            var positions = ScriptManager.GetWalkScript();

            Assert.Equal(2, positions.Count);
            Assert.Equal(default, positions[0]);
            Assert.Equal(1.0f, positions[1].XOffset);

            ScriptManager.Stop();
        }
        finally
        {
            ScriptManager.Commands = previousCommands;
        }
    }

    [Fact]
    public void LocalFileReader_ReadAllText_SeeksToStartAndLeavesStreamOpen()
    {
        var data = Encoding.UTF8.GetBytes("0123456789ABCDEF");
        using var stream = new MemoryStream(data);
        using var reader = new LocalFileReader(stream);

        var slice = reader.Read(4, 4);
        Assert.Equal("4567", Encoding.UTF8.GetString(slice));

        Assert.Equal("0123456789ABCDEF", reader.ReadAllText());
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void PackFileReader_Read_SeeksToOffsetValidatesBoundsAndLeavesStreamOpen()
    {
        var data = Encoding.ASCII.GetBytes("0123456789ABCDEF");
        using var stream = new MemoryStream(data);
        using var reader = new PackFileReader(stream);

        var slice = reader.Read(4, 6);
        Assert.Equal("456789", Encoding.ASCII.GetString(slice));
        Assert.Equal(data, reader.ReadAllBytes());
        Assert.Equal("0123456789ABCDEF", reader.ReadAllText());
        Assert.True(stream.CanRead);

        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(-1, 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => reader.Read(0, -1));
        Assert.Throws<IOException>(() => reader.Read(14, 4));
        Assert.Throws<IOException>(() => reader.Read(int.MaxValue, 10));
    }

    [Fact]
    public void LocalFileSystem_RejectsPathTraversal()
    {
        var tempParent = Path.Combine(Path.GetTempPath(), "OasisBotFsTests_" + Guid.NewGuid().ToString("N"));
        var rootDir = Path.Combine(tempParent, "root");
        var siblingFile = Path.Combine(tempParent, "secret.txt");

        Directory.CreateDirectory(rootDir);
        File.WriteAllText(siblingFile, "do-not-read");
        try
        {
            var fs = new LocalFileSystem(rootDir, readOnly: true);

            Assert.Throws<UnauthorizedAccessException>(() => fs.FileExists("..\\secret.txt"));
            Assert.Throws<UnauthorizedAccessException>(() => fs.FileExists("../secret.txt"));
            Assert.False(fs.FileExists("missing.txt"));
        }
        finally
        {
            if (Directory.Exists(tempParent))
                Directory.Delete(tempParent, recursive: true);
        }
    }

    [Fact]
    public void PackFileSystem_Constructor_RejectsCyclicBlockChain()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), "OasisBotCyclic_" + Guid.NewGuid().ToString("N") + ".pk2");
        try
        {
            // 256-byte unencrypted header + one 20-entry block (2560 bytes) whose entry 19 loops back to offset 256.
            var pk2 = new byte[256 + 20 * 128];
            var nextBlockOffset = 256 + 19 * 128 + 118;
            BitConverter.GetBytes(256L).CopyTo(pk2, nextBlockOffset);
            File.WriteAllBytes(tempFile, pk2);

            var ex = Assert.Throws<IOException>(() => new PackFileSystem(tempFile));
            Assert.Contains("Cyclic", ex.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Theory]
    [InlineData(0, 1080)]
    [InlineData(70000, 1080)]
    [InlineData(80, 0)]
    [InlineData(80, 65536)]
    public async Task SocketExtensions_ConnectViaProxy_RejectsInvalidPorts(int port, int proxyPort)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var config = new ProxyConfig
        {
            Ip = "127.0.0.1",
            Port = port,
            ProxyIp = "127.0.0.1",
            ProxyPort = proxyPort,
            Version = 5,
        };

        await Assert.ThrowsAsync<SocketProxyException>(() => socket.ConnectViaProxy(config, logConnection: false));
    }

    [Fact]
    public async Task SocketExtensions_ConnectViaProxy_RejectsOversizedSocks5Credentials()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var greeting = new byte[3];
            await stream.ReadExactlyAsync(greeting);
            await stream.WriteAsync(new byte[] { 5, 2 });
        });

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var config = new ProxyConfig
        {
            Ip = "127.0.0.1",
            Port = 15779,
            ProxyIp = "127.0.0.1",
            ProxyPort = port,
            Version = 5,
            UserName = new string('u', 256),
            Password = "pw",
        };

        await Assert.ThrowsAsync<SocketProxyException>(() => socket.ConnectViaProxy(config, logConnection: false));
        await serverTask;
    }

    [Fact]
    public async Task SocketExtensions_ConnectViaProxy_RejectsTruncatedSocks5Greeting()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            var greeting = new byte[3];
            await stream.ReadExactlyAsync(greeting);
            await stream.WriteAsync(new byte[] { 5 });
        });

        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var config = new ProxyConfig
        {
            Ip = "127.0.0.1",
            Port = 15779,
            ProxyIp = "127.0.0.1",
            ProxyPort = port,
            Version = 5,
        };

        await Assert.ThrowsAsync<SocketProxyException>(() => socket.ConnectViaProxy(config, logConnection: false));
        await serverTask;
    }
}

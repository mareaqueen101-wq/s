using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace RSBot.Core.Extensions;

public class SocketProxyException : Exception
{
    public SocketProxyException(string message)
        : base(message) { }
}

public struct ProxyConfig
{
    public string Ip;
    public int Port;
    public string ProxyIp;
    public int ProxyPort;
    public string UserName;
    public string Password;
    public byte Version;
    public int TimeOut;

    public static bool TryGetProxy(out ProxyConfig config)
    {
        return TryGetProxy(null, 0, out config);
    }

    public static bool TryGetProxy(string ip, int port, out ProxyConfig config)
    {
        config = new ProxyConfig
        {
            Ip = ip,
            Port = port,
            TimeOut = 5000,
        };

        var proxy = GlobalConfig.Profile.Bot.Proxy;
        if (proxy?.IsActive != true)
            return false;

        config.ProxyIp = proxy.Ip;
        config.ProxyPort = proxy.Port;
        config.Version = proxy.Version;
        config.UserName = string.IsNullOrWhiteSpace(proxy.Username) ? string.Empty : proxy.Username;
        config.Password = string.IsNullOrWhiteSpace(proxy.Password) ? string.Empty : proxy.Password;

        return true;
    }

    public readonly WebProxy CreateWebProxy()
    {
        string scheme = Version == 5 ? "socks5" : "socks4";
        var proxy = new WebProxy(new UriBuilder(scheme, ProxyIp, ProxyPort).Uri);

        if (!string.IsNullOrEmpty(UserName) || !string.IsNullOrEmpty(Password))
            proxy.Credentials = new NetworkCredential(UserName ?? string.Empty, Password ?? string.Empty);

        return proxy;
    }
}

public static class SocketExtensions
{
    /// <summary>
    ///     Connects the specified socket.
    /// </summary>
    /// <param name="socket">The socket.</param>
    /// <param name="endpoint">The IP endpoint.</param>
    /// <param name="timeout">The timeout.</param>
    public static void Connect(this Socket socket, string host, int port, int timeout)
    {
        var result = socket.BeginConnect(host, port, null, null);
        using (result.AsyncWaitHandle)
        {
            if (result.AsyncWaitHandle.WaitOne(timeout, true))
                socket.EndConnect(result);
            else
            {
                socket.Close();
                throw new SocketException(10060); // Connection timed out.
            }
        }
    }

    private static async Task ReceiveExactAsync(Socket socket, byte[] buffer)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var received = await socket.ReceiveAsync(
                new ArraySegment<byte>(buffer, offset, buffer.Length - offset),
                SocketFlags.None
            );
            if (received <= 0)
                throw new SocketProxyException("The proxy server closed the connection unexpectedly.");

            offset += received;
        }
    }

    public static async Task<bool> ConnectViaProxy(this Socket socket, ProxyConfig config, bool logConnection = true)
    {
        if (config.Port is < 1 or > 65535)
            throw new SocketProxyException($"Invalid destination port '{config.Port}'.");

        if (config.ProxyPort is < 1 or > 65535)
            throw new SocketProxyException($"Invalid proxy port '{config.ProxyPort}'.");

        if (logConnection)
        {
            Log.Notify(
                $"Trying to connect to proxy server [{config.ProxyIp}:{config.ProxyPort} / Version: {config.Version}]..."
            );
        }

        await socket.ConnectAsync(config.ProxyIp, config.ProxyPort);
        if (!socket.Connected)
            return false;

        if (logConnection)
            Log.Notify("Successfully connected to proxy server...");

        var portBuffer = new byte[2] { (byte)(config.Port >> 8), (byte)(config.Port & 0xFF) };

        var addressType = GetAddressType(config.Ip);
        var addressBytes = GetHostAddressBytes(addressType, config.Ip);

        var userName = config.UserName ?? string.Empty;
        var password = config.Password ?? string.Empty;

        if (config.Version == 5)
        {
            await socket.SendAsync(
                new byte[3]
                {
                    5,
                    1,
                    (byte)(string.IsNullOrEmpty(userName) && string.IsNullOrEmpty(password) ? 0 : 2),
                },
                SocketFlags.None
            );

            var response = new byte[2];
            await ReceiveExactAsync(socket, response);
            var acceptedAuthMethod = response[1];
            if (acceptedAuthMethod == 0xff)
            {
                socket.Close();
                throw new SocketProxyException(
                    "The proxy destination does not accept the supported proxy client authentication methods."
                );
            }

            if (acceptedAuthMethod == 0x02 && string.IsNullOrWhiteSpace(userName))
            {
                socket.Close();
                throw new SocketProxyException(
                    "The proxy destination requires a username and password for authentication."
                );
            }

            if (acceptedAuthMethod == 2)
            {
                var userBytes = Encoding.ASCII.GetBytes(userName);
                var passwordBytes = Encoding.ASCII.GetBytes(password);
                if (userBytes.Length > byte.MaxValue || passwordBytes.Length > byte.MaxValue)
                {
                    socket.Close();
                    throw new SocketProxyException(
                        "Proxy username and password must not exceed 255 bytes for SOCKS5 authentication."
                    );
                }

                var authBuffer = new byte[userBytes.Length + passwordBytes.Length + 3];
                authBuffer[0] = 1;
                authBuffer[1] = (byte)userBytes.Length;
                Array.Copy(userBytes, 0, authBuffer, 2, userBytes.Length);
                authBuffer[2 + userBytes.Length] = (byte)passwordBytes.Length;
                Array.Copy(passwordBytes, 0, authBuffer, userBytes.Length + 3, passwordBytes.Length);

                await socket.SendAsync(authBuffer, SocketFlags.None);

                response = new byte[2];
                await ReceiveExactAsync(socket, response);

                if (response[1] != 0)
                {
                    socket.Close();
                    throw new SocketProxyException("Proxy authentication failed.");
                }
            }

            // +----+-----+-------+------+----------+----------+
            // |VER | CMD |  RSV  | ATYP | DST.ADDR | DST.PORT |
            // +----+-----+-------+------+----------+----------+
            // | 1  |  1  | X'00' |  1   | Variable |    2     |
            // +----+-----+-------+------+----------+----------+

            var buffer = new byte[4 + addressBytes.Length + 2];
            buffer[0] = 5;
            buffer[1] = 1;
            buffer[2] = 0;
            buffer[3] = addressType;
            addressBytes.CopyTo(buffer, 4);
            portBuffer.CopyTo(buffer, 4 + addressBytes.Length);
            await socket.SendAsync(buffer, SocketFlags.None);

            response = new byte[10];
            await ReceiveExactAsync(socket, response);

            if (response[1] != 0)
            {
                HandleProxyCommandError(response, config.Ip, config.Port);
                return false;
            }

            return true;
        }

        // +----+----+----+----+----+----+----+----+----+----+....+----+
        // | VN | CD | DSTPORT |      DSTIP        | USERID       |NULL|
        // +----+----+----+----+----+----+----+----+----+----+....+----+
        //    1    1      2              4           variable       1

        if (addressType == 3)
        {
            var resolved = Dns.GetHostAddresses(config.Ip)
                .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork);
            if (resolved == null)
            {
                socket.Close();
                throw new SocketProxyException($"Could not resolve an IPv4 address for destination '{config.Ip}'.");
            }

            addressBytes = resolved.GetAddressBytes();
        }

        var userIdBytes = Encoding.ASCII.GetBytes(userName);

        var request = new byte[9 + userIdBytes.Length];
        request[0] = 4;
        request[1] = 1;
        portBuffer.CopyTo(request, 2);
        addressBytes.CopyTo(request, 4);
        userIdBytes.CopyTo(request, 8);
        request[8 + userIdBytes.Length] = 0x00;

        await socket.SendAsync(request, SocketFlags.None);

        var responseBuffer = new byte[8];
        await ReceiveExactAsync(socket, responseBuffer);
        return responseBuffer[1] == 0x5A;
    }

    private static void HandleProxyCommandError(byte[] response, string destinationHost, int destinationPort)
    {
        var replyCode = response[1];
        var proxyErrorText = replyCode switch
        {
            1 => "a general socks destination failure occurred",
            2 => "the connection is not allowed by proxy destination rule set",
            3 => "the network was unreachable",
            4 => "the host was unreachable",
            5 => "the connection was refused by the remote network",
            6 => "the time to live (TTL) has expired",
            7 => "the command issued by the proxy client is not supported by the proxy destination",
            8 => "the address type specified is not supported",
            _ => string.Format(
                CultureInfo.InvariantCulture,
                "an unknown SOCKS reply with the code value '{0}' was received",
                replyCode.ToString(CultureInfo.InvariantCulture)
            ),
        };
        var exceptionMsg = string.Format(
            CultureInfo.InvariantCulture,
            "proxy error: {0} for destination host {1} port number {2}.",
            proxyErrorText,
            destinationHost,
            destinationPort
        );

        throw new SocketProxyException(exceptionMsg);
    }

    private static byte GetAddressType(string host)
    {
        if (!IPAddress.TryParse(host, out var ipAddr))
            return 3;

        return ipAddr.AddressFamily switch
        {
            AddressFamily.InterNetwork => 1,
            AddressFamily.InterNetworkV6 => 4,
            _ => throw new SocketProxyException(
                string.Format(
                    "The host addess {0} of type '{1}' is not a supported address type.\n"
                        + "The supported types are InterNetwork and InterNetworkV6.",
                    host,
                    Enum.GetName(typeof(AddressFamily), ipAddr.AddressFamily)
                )
            ),
        };
    }

    private static byte[] GetHostAddressBytes(byte addressType, string host)
    {
        switch (addressType)
        {
            case 1:
            case 4:
                var hostAddress = Dns.GetHostAddresses(host);
                return hostAddress.First().GetAddressBytes();
            case 3:
                var hostBytes = Encoding.ASCII.GetBytes(host ?? string.Empty);
                if (hostBytes.Length is 0 or > byte.MaxValue)
                    throw new SocketProxyException($"Invalid destination host name '{host}'.");

                var bytes = new byte[hostBytes.Length + 1];
                bytes[0] = (byte)hostBytes.Length;
                hostBytes.CopyTo(bytes, 1);
                return bytes;
            default:
                return null;
        }
    }

    /// <summary>
    ///     Converts a string representing a host name or address to its <see cref="IPAddress" /> representation,
    ///     optionally opting to return a IpV6 address (defaults to IpV4)
    /// </summary>
    /// <param name="hostNameOrAddress">Host name or address to convert into an <see cref="IPAddress" /></param>
    /// <param name="favorIpV6">
    ///     When <code>true</code> will return an IpV6 address whenever available, otherwise
    ///     returns an IpV4 address instead.
    /// </param>
    /// <returns>
    ///     The <see cref="IPAddress" /> represented by <paramref name="hostNameOrAddress" /> in either IpV4 or
    ///     IpV6 (when available) format depending on <paramref name="favorIpV6" />
    /// </returns>
    public static IPAddress ToIPAddress(this string hostNameOrAddress, bool favorIpV6 = false)
    {
        var favoredFamily = favorIpV6 ? AddressFamily.InterNetworkV6 : AddressFamily.InterNetwork;
        var addrs = Dns.GetHostAddresses(hostNameOrAddress);
        return addrs.FirstOrDefault(addr => addr.AddressFamily == favoredFamily) ?? addrs.FirstOrDefault();
    }
}

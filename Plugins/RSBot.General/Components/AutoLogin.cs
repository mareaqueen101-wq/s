using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.Core.Network.Protocol;
using RSBot.General.Models;
using Server = RSBot.General.Models.Server;

namespace RSBot.General.Components;

internal static class AutoLogin
{
    /// <summary>
    ///     Is the auto login pending <c>true</c> otherwise; <c>false</c>
    /// </summary>
    public static bool Pending;

    private static CancellationTokenSource? _cts;
    public static CancellationTokenSource? Cts => Volatile.Read(ref _cts);

    /// <summary>
    ///     Is the auto login handling <c>1</c> otherwise; <c>0</c>
    /// </summary>
    private static int _busy;

    /// <summary>
    ///     Does the automatic login.
    /// </summary>
    public static async void Handle()
    {
        if (Pending)
            return;

        if (Interlocked.CompareExchange(ref _busy, 1, 0) != 0)
            return;

        try
        {
            Log.StatusLang("WaitingUser");

            if (!GlobalConfig.Profile.Bot.EnableAutomatedLogin)
            {
                Interlocked.Exchange(ref _busy, 0);

                await Task.Delay(5000);
                ClientlessManager.RequestServerList();
                return;
            }

            var selectedAccount = Accounts.SavedAccounts?.Find(p =>
                p.Username == GlobalConfig.Profile.Bot.AutoLoginAccountUsername
            );
            if (selectedAccount == null)
            {
                Interlocked.Exchange(ref _busy, 0);
                Log.WarnLang("NoHaveAccountForAutoLogin");
                await Task.Delay(5000);
                ClientlessManager.RequestServerList();
                return;
            }

            var server = Serverlist.GetServerByName(selectedAccount.Servername);
            if (server == null && Serverlist.Servers != null && Serverlist.Servers.Count > 0)
            {
                Log.NotifyLang("ServerNotFound", selectedAccount.Servername);

                server = Serverlist.Servers.First();

                Log.NotifyLang("SelectedFirstServer", server.Name);
            }

            if (server == null)
            {
                Interlocked.Exchange(ref _busy, 0);
                Log.WarnLang("ServerNotFound", selectedAccount.Servername);
                await Task.Delay(5000);
                ClientlessManager.RequestServerList();
                return;
            }

            Game.JoinedServer = server.Name;

            // is server check [Lazy :)]
            if (!server.Status)
            {
                Interlocked.Exchange(ref _busy, 0);

                Log.NotifyLang("ServerCheck");

                await Task.Delay(5000);
                ClientlessManager.RequestServerList();

                return;
            }

            //Wait for the configured delay before sending the login request
            //It is possible to cancel in case of manual login to the server
            if (GlobalConfig.Profile.Bot.EnableLoginDelay)
            {
                int delay = (int)GlobalConfig.Profile.Bot.LoginDelay * 1000;
                using var cts = new CancellationTokenSource();
                var previous = Interlocked.Exchange(ref _cts, cts);
                previous?.Cancel();

                try
                {
                    await Task.Delay(delay, cts.Token);
                }
                catch (TaskCanceledException)
                {
                    Interlocked.Exchange(ref _busy, 0);
                    Log.Debug("Manual login has been detected. AutoLogin is cancelled this time!");
                    return;
                }
                finally
                {
                    Interlocked.CompareExchange(ref _cts, null, cts);
                }
            }

            SendLoginRequest(selectedAccount, server);
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _busy, 0);
            Log.Error($"[AutoLogin] Unexpected error: {ex.Message}");
        }
    }

    /// <summary>
    ///     Sends the secondary password if have.
    /// </summary>
    internal static void SendSecondaryPassword()
    {
        if (Accounts.Joined == null)
            return;

        if (!GlobalConfig.Profile.Bot.EnableAutomatedLogin)
            return;

        var secondaryPassword = Accounts.Joined.SecondaryPassword;

        if (string.IsNullOrWhiteSpace(secondaryPassword))
            return;

        Blowfish blowfish = new();
        byte[] key = { 0x0F, 0x07, 0x3D, 0x20, 0x56, 0x62, 0xC9, 0xEB };

        if (Game.ClientType == GameClientType.Rigid)
            key = key.Reverse().ToArray();

        blowfish.Initialize(key);

        var encodedBuffer = blowfish.Encode(Encoding.ASCII.GetBytes(secondaryPassword));
        if (encodedBuffer == null || secondaryPassword.Length > ushort.MaxValue)
            return;

        var packet = new Packet(0x6117, true);
        packet.WriteByte(4);
        packet.WriteUShort(secondaryPassword.Length);
        packet.WriteBytes(encodedBuffer);
        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Sends the login request.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="server">The server.</param>
    private static void SendLoginRequest(Account account, Server server)
    {
        Log.NotifyLang("LoginCredentials", server.Name);

        ushort opcode = 0x6102;
        if (Game.ClientType >= GameClientType.Chinese)
            opcode = 0x610A;

        var loginPacket = new Packet(opcode, true);
        loginPacket.WriteByte(Game.ReferenceManager.DivisionInfo.Locale);
        if (Game.ClientType == GameClientType.RuSro)
        {
            loginPacket.WriteString(GlobalConfig.Profile.RuSro.Login);
            loginPacket.WriteString(GlobalConfig.Profile.RuSro.Password);
        }
        else if (Game.ClientType == GameClientType.Japanese)
        {
            loginPacket.WriteString(string.Empty);
            loginPacket.WriteString(GlobalConfig.Profile.Jsro.Token);
        }
        else
        {
            loginPacket.WriteString(account.Username);
            loginPacket.WriteString(account.Password);
        }

        Game.MacAddress = GenerateMacAddress();

        if (
            Game.ClientType == GameClientType.Turkey
            || Game.ClientType == GameClientType.VTC_Game
            || Game.ClientType == GameClientType.RuSro
            || Game.ClientType == GameClientType.Korean
            || Game.ClientType == GameClientType.Japanese
            || Game.ClientType == GameClientType.Taiwan
        )
            loginPacket.WriteBytes(Game.MacAddress);

        loginPacket.WriteUShort(server.Id);

        if (Game.ClientType == GameClientType.Chinese)
        {
            if (!ChineseGatewayLogin.TryWriteVerificationAndTicket(loginPacket, account.Username))
            {
                Interlocked.Exchange(ref _busy, 0);
                return;
            }
        }
        else if (opcode == 0x610A)
            loginPacket.WriteByte(account.Channel);

        PacketManager.SendPacket(loginPacket, PacketDestination.Server);

        Accounts.Joined = account;
        Serverlist.Joining = server;

        Interlocked.Exchange(ref _busy, 0);
    }

    /// <summary>
    ///     Generates valid MAC address.
    /// </summary>
    /// <returns></returns>
    private static byte[] GenerateMacAddress()
    {
        Random rand = new Random();
        byte firstByte = (byte)(rand.Next(0, 256) & 0xFE);

        byte[] macBytes = new byte[6];
        macBytes[0] = firstByte;
        for (int i = 1; i < 6; i++)
        {
            macBytes[i] = (byte)rand.Next(0, 256);
        }

        return macBytes;
    }

    /// <summary>
    ///     Sends the static captcha.
    /// </summary>
    public static void SendStaticCaptcha()
    {
        if (!GlobalConfig.Profile.Bot.EnableStaticCaptcha || !GlobalConfig.Profile.Bot.EnableAutomatedLogin)
            return;

        var captcha = GlobalConfig.Profile.Bot.StaticCaptcha;
        captcha ??= string.Empty;

        Log.NotifyLang("EnteringCaptcha", captcha);

        var packet = new Packet(0x6323);
        packet.WriteString(captcha);

        PacketManager.SendPacket(packet, PacketDestination.Server);
    }

    /// <summary>
    ///     Enters the game.
    /// </summary>
    /// <param name="character">The character.</param>
    public static bool EnterGame(string character, bool requireAutomatedLogin = true)
    {
        if (
            string.IsNullOrWhiteSpace(character)
            || (requireAutomatedLogin && !GlobalConfig.Profile.Bot.EnableAutomatedLogin)
        )
            return false;

        var packet = new Packet(0x7001);
        packet.WriteString(character);
        PacketManager.SendPacket(packet, PacketDestination.Server);

        PlayerConfig.Load(character);

        EventManager.FireEvent("OnEnterGame");
        return true;
    }
}

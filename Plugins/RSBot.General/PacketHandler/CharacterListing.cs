using System;
using System.Linq;
using System.Threading;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Network;
using RSBot.General.Components;

namespace RSBot.General.PacketHandler;

internal class CharacterListing : IPacketHandler
{
    private static string[] _currentCharacters = Array.Empty<string>();

    public static string[] CurrentCharacters => Volatile.Read(ref _currentCharacters);

    public static void ClearCurrentCharacters()
    {
        Volatile.Write(ref _currentCharacters, Array.Empty<string>());
        EventManager.FireEvent("OnBridgeCharacterList", (object)_currentCharacters);
    }

    public static bool TrySelectCharacter(string characterName)
    {
        var characters = CurrentCharacters;
        if (string.IsNullOrWhiteSpace(characterName) || !characters.Contains(characterName, StringComparer.Ordinal))
            return false;

        var account = Accounts.SavedAccounts?.Find(saved =>
            saved.Username == GlobalConfig.Profile.Bot.AutoLoginAccountUsername
        );
        if (account != null)
        {
            account.SelectedCharacter = characterName;
            Accounts.Save();
        }

        return AutoLogin.EnterGame(characterName, requireAutomatedLogin: false);
    }

    /// <summary>
    ///     Gets or sets the opcode.
    /// </summary>
    /// <value>
    ///     The opcode.
    /// </value>
    public ushort Opcode => 0xB007;

    /// <summary>
    ///     Gets or sets the destination.
    /// </summary>
    /// <value>
    ///     The destination.
    /// </value>
    public PacketDestination Destination => PacketDestination.Client;

    /// <summary>
    ///     Handles the packet.
    /// </summary>
    /// <param name="packet">The packet.</param>
    public void Invoke(Packet packet)
    {
        var type = packet.ReadByte();
        var result = packet.ReadByte();

        if (type != 2)
            return;

        if (result != 1)
            return;

        Log.StatusLang("WaitingUserForSelectCharacter");

        var charCount = packet.ReadByte();

        var lobbyCharacters = new (byte level, string name)[charCount];

        for (var i = 0; i < charCount; i++)
        {
            packet.ReadInt(); //Model

            var name = packet.ReadString();

            if (Game.ClientType >= GameClientType.Chinese)
                packet.ReadString(); // what is this?

            packet.ReadByte(); //Scale
            var level = packet.ReadByte();
            packet.ReadULong(); //EXP
            packet.ReadUShort(); //Strength
            packet.ReadUShort(); //Intelligence
            packet.ReadUShort(); //Stat point(s)

            if (Game.ClientType >= GameClientType.Chinese_Old)
                packet.ReadInt(); // skill point

            packet.ReadInt(); //Health
            packet.ReadInt(); //Mana

            if (Game.ClientType >= GameClientType.Chinese_Old)
                packet.ReadUShort(); // Region

            //Check if the character is being deleted
            var characterDeletionFlag = packet.ReadBool();
            if (characterDeletionFlag)
                packet.ReadInt(); //Time till deletion

            if (Game.ClientType >= GameClientType.Chinese)
                packet.ReadUInt(); // last logged out timestamp

            packet.ReadByte(); //Has guild?
            var grantNameFlag = packet.ReadByte();
            if (grantNameFlag == 0x01)
                packet.ReadString();

            packet.ReadByte(); //Academy

            //Read items
            var itemCount = packet.ReadByte();
            for (var iItem = 0; iItem < itemCount; iItem++)
            {
                packet.ReadInt(); //Item identifier
                packet.ReadByte(); //Item plus value (enhancement)
            }

            if (Game.ClientType >= GameClientType.Thailand)
            {
                //Read avatars
                var avatarCount = packet.ReadByte();
                for (var iAvatar = 0; iAvatar < avatarCount; iAvatar++)
                {
                    packet.ReadInt(); //Avatar identifier
                    packet.ReadByte(); //Avatar plus value (enhancement)
                }
            }

            if (!characterDeletionFlag)
                lobbyCharacters[i] = (level, name);

            Log.NotifyLang("PlayerDetected", name, level);
        }

        var availableCharacters = lobbyCharacters
            .Where(character => !string.IsNullOrWhiteSpace(character.name))
            .Select(character => character.name)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Volatile.Write(ref _currentCharacters, availableCharacters);
        EventManager.FireEvent("OnBridgeCharacterList", (object)availableCharacters);

        var username = GlobalConfig.Profile.Bot.AutoLoginAccountUsername;
        var selectedAccount = Accounts.SavedAccounts?.Find(p => p.Username == username);
        if (selectedAccount == null)
            return;

        selectedAccount.Characters = availableCharacters.ToList();

        EventManager.FireEvent("OnCharacterListReceived");

        if (
            !string.IsNullOrWhiteSpace(ProfileManager.SelectedCharacter)
            && lobbyCharacters.Any(p => p.name == ProfileManager.SelectedCharacter)
        )
        {
            selectedAccount.SelectedCharacter = ProfileManager.SelectedCharacter;
        }
        else if (
            string.IsNullOrWhiteSpace(selectedAccount.SelectedCharacter)
            || !lobbyCharacters.Any(p => p.name == selectedAccount.SelectedCharacter)
        )
        {
            if (charCount == 0)
            {
                Log.Warn("There are no characters on this account!");
                return;
            }

            if (GlobalConfig.Profile.Bot.CharacterAutoSelectFirst)
            {
                selectedAccount.SelectedCharacter = lobbyCharacters.FirstOrDefault().name;
            }
            else if (GlobalConfig.Profile.Bot.CharacterAutoSelectHigher)
            {
                selectedAccount.SelectedCharacter = lobbyCharacters.MaxBy(p => p.level).name;
            }
            else
            {
                Log.StatusLang("SelectYourCharacterManually");
                return;
            }
        }

        Accounts.Save();
        AutoLogin.EnterGame(selectedAccount.SelectedCharacter);
    }
}

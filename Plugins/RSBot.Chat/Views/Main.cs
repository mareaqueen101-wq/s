using System;
using System.ComponentModel;
using System.IO;
using System.Windows.Forms;
using RSBot.Core.Event;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Chat.Views;

[ToolboxItem(false)]
public partial class Main : DoubleBufferedControl
{
    public Main()
    {
        InitializeComponent();
        SubscribeEvents();
    }

    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnMessageReceived", AppendMessage);
    }

    /// <summary>
    ///     Sends the chat message.
    /// </summary>
    /// <param name="sender">The sender.</param>
    private void SendChatMessage(Control sender)
    {
        if (!Enum.TryParse<ChatType>(sender.Tag.ToString(), out var chatType))
            return;

        // Sending is a live-session operation of this process's own character; never send
        // from a dialog that is editing a different character.
        if (!LiveDataHub.CanUseLocalSession)
            return;

        ChatManager.Send(chatType, sender.Text, txtRecievePrivate.Text);
    }

    /// <summary>
    ///     Appends the message.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="sender">The sender.</param>
    /// <param name="type">The type.</param>
    public void AppendMessage(string message, string sender, ChatType type)
    {
        this.SafeUi(() =>
        {
            var formatted = $"({sender}): {message}";

            switch (type)
            {
                case ChatType.Academy:
                    txtAcademy.Write(formatted);
                    break;

                case ChatType.All:
                case ChatType.AllGM:
                case ChatType.Npc:
                    txtAll.Write(formatted);
                    break;

                case ChatType.Global:
                case ChatType.Notice:
                    txtGlobal.Write(formatted);
                    break;

                case ChatType.Guild:
                    txtGuild.Write(formatted);
                    break;

                case ChatType.Party:
                    txtParty.Write(formatted);
                    break;

                case ChatType.Private:
                    txtPrivate.Write(formatted);
                    break;

                case ChatType.Union:
                    txtUnion.Write(formatted);
                    break;

                case ChatType.Stall:
                    txtStall.Write(formatted);
                    break;
            }
        });
    }

    /// <summary>
    ///     Messages the preview key down.
    /// </summary>
    /// <param name="sender">The sender.</param>
    /// <param name="e">The <see cref="PreviewKeyDownEventArgs" /> instance containing the event data.</param>
    private void MessagePreviewKeyDown(object sender, PreviewKeyDownEventArgs e)
    {
        if (e.KeyCode != Keys.Enter)
            return;
        SendChatMessage((Control)sender);
        ((Control)sender).ResetText();
    }
}

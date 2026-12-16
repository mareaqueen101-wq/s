using System;
using System.ComponentModel;
using System.Windows.Forms;
using RSBot.CommandCenter.Components;
using RSBot.Core;
using RSBot.Core.Components;
using SDUI.Controls;

namespace RSBot.CommandCenter.Views.Controls;

[ToolboxItem(false)]
internal partial class EmoticonActionElement : DoubleBufferedControl
{
    private bool _isPopulating;

    public EmoticonActionElement(EmoticonItem item, string selectedActionName = null)
    {
        InitializeComponent();

        SelectedActionName = string.IsNullOrWhiteSpace(selectedActionName) ? "none" : selectedActionName;
        Emoticon = item;
        picIcon.Image = item.GetIconImage();
        lblName.Text = PluginConfig.IsConfigurableEmoticon(item.Type)
            ? item.Label
            : $"{item.Label} (not configurable)";

        PopulateActions();

        if (!PluginConfig.IsConfigurableEmoticon(item.Type))
            comboAction.Enabled = false;

        Disposed += OnElementDisposed;
    }

    public EmoticonItem Emoticon { get; }

    public string SelectedActionName { get; private set; }

    private void OnElementDisposed(object sender, EventArgs e)
    {
        Disposed -= OnElementDisposed;
        picIcon.Image?.Dispose();
        picIcon.Image = null;
    }

    private void PopulateActions()
    {
        _isPopulating = true;
        comboAction.BeginUpdate();
        try
        {
            comboAction.Items.Clear();

            var selectedIndex = -1;
            foreach (var command in CommandManager.GetCommandDescriptions())
            {
                var index = comboAction.Items.Add(new ActionComboBoxItem(command.Key, command.Value));

                if (string.Equals(SelectedActionName, command.Key, StringComparison.OrdinalIgnoreCase))
                    selectedIndex = index;
            }

            if (selectedIndex < 0 && comboAction.Items.Count > 0)
                selectedIndex = 0;

            comboAction.SelectedIndex = selectedIndex;
        }
        finally
        {
            comboAction.EndUpdate();
            _isPopulating = false;
        }
    }

    private void comboAction_SelectedIndexChanged(object sender, EventArgs e)
    {
        if (_isPopulating || comboAction.SelectedItem is not ActionComboBoxItem actionItem)
            return;

        if (!PluginConfig.IsConfigurableEmoticon(Emoticon.Type))
            return;

        var commands = PlayerConfig.Profile?.Commands;
        if (commands == null)
            return;

        SelectedActionName = actionItem.ActionName;

        switch (Emoticon.Type)
        {
            case EmoticonType.Yes:
                commands.EmoticonYes = actionItem.ActionName;
                break;
            case EmoticonType.No:
                commands.EmoticonNo = actionItem.ActionName;
                break;
            case EmoticonType.Rush:
                commands.EmoticonRush = actionItem.ActionName;
                break;
            case EmoticonType.Greeting:
                commands.EmoticonGreeting = actionItem.ActionName;
                break;
            case EmoticonType.Smile:
                commands.EmoticonSmile = actionItem.ActionName;
                break;
            default:
                return;
        }

        PlayerConfig.Save();
    }

    private record ActionComboBoxItem(string ActionName, string ActionDescription)
    {
        public override string ToString()
        {
            return ActionDescription;
        }
    }
}

using System.Collections.Generic;
using RSBot.Core;

namespace RSBot.CommandCenter.Components;

internal static class PluginConfig
{
    public static bool Enabled => PlayerConfig.Profile?.EnableCommandCenter ?? false;

    public static bool IsConfigurableEmoticon(EmoticonType type) =>
        type is EmoticonType.Yes or EmoticonType.No or EmoticonType.Rush or EmoticonType.Greeting or EmoticonType.Smile;

    public static Dictionary<string, string> GetEmoteToCommandMapping()
    {
        var result = new Dictionary<string, string>(16);
        var commands = PlayerConfig.Profile?.Commands;

        foreach (var emoticon in Emoticons.Items)
        {
            string actionName = emoticon.Type switch
            {
                EmoticonType.Yes => commands?.EmoticonYes,
                EmoticonType.No => commands?.EmoticonNo,
                EmoticonType.Rush => commands?.EmoticonRush,
                EmoticonType.Greeting => commands?.EmoticonGreeting,
                EmoticonType.Smile => commands?.EmoticonSmile,
                _ => "none",
            };

            result[emoticon.Name] = string.IsNullOrWhiteSpace(actionName)
                ? Emoticons.GetEmoticonDefaultCommand(emoticon.Name)
                : actionName.Trim().ToLowerInvariant();
        }

        return result;
    }

    public static string GetAssignedEmoteCommand(string emoteName)
    {
        if (string.IsNullOrWhiteSpace(emoteName))
            return "none";

        var mapping = GetEmoteToCommandMapping();
        return mapping.TryGetValue(emoteName, out var command)
            ? command
            : Emoticons.GetEmoticonDefaultCommand(emoteName);
    }
}

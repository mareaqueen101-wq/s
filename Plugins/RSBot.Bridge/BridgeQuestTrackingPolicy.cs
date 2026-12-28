using System.Collections.Generic;

namespace RSBot.Bridge;

internal static class BridgeQuestTrackingPolicy
{
    public static bool TrySet(
        IList<uint> trackedQuestIds,
        bool isActiveQuest,
        uint questId,
        bool tracked,
        out bool changed,
        out string error
    )
    {
        changed = false;
        error = null;
        if (questId == 0 || !isActiveQuest)
        {
            error = "Only an active quest can be tracked.";
            return false;
        }

        var alreadyTracked = trackedQuestIds.Contains(questId);
        if (alreadyTracked == tracked)
            return true;
        if (tracked && trackedQuestIds.Count >= 4)
        {
            error = "At most four quests can be tracked.";
            return false;
        }

        if (tracked)
            trackedQuestIds.Add(questId);
        else
            trackedQuestIds.Remove(questId);
        changed = true;
        return true;
    }
}

using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Quest.Views.Sidebar;

public partial class QuestSidebarElement : DoubleBufferedControl
{
    private readonly object _trackedLock = new();
    private List<uint> TrackedQuests = new(4);

    public QuestSidebarElement()
    {
        InitializeComponent();
        SubscribeEvents();
        Visible = false;

        UiThemeManager.ApplyToControlTree(this);
        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) => UiThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => UiThemeManager.ApplyToControlTree(this, palette));
    }

    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnUpdateQuests", RefreshQuests);
        EventManager.SubscribeEvent("OnLoadCharacter", RefreshQuests);
    }

    public void AddQuest(uint questId)
    {
        this.SafeUi(() =>
        {
            if (HasQuest(questId))
                return;

            lock (_trackedLock)
            {
                TrackedQuests = PlayerConfig.Profile.Quests.TrackedQuests;
                if (TrackedQuests.Count >= 4 && !TrackedQuests.Contains(questId))
                {
                    MessageBox.Show(
                        "You can only track a maximum of 4 quests at a time",
                        "Track quest",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information
                    );
                    return;
                }

                if (!TrackedQuests.Contains(questId))
                    TrackedQuests.Add(questId);

                PlayerConfig.Profile.Quests.TrackedQuests = TrackedQuests;
                PlayerConfig.Save();
            }

            if (pQuests.Controls.Find(questId.ToString(), false).Length == 0)
            {
                var questItem = new QuestItem(questId)
                {
                    Name = questId.ToString(),
                    Dock = DockStyle.Top,
                    Tag = questId,
                };
                UiThemeManager.ApplyToControlTree(questItem);
                pQuests.Controls.Add(questItem);
            }

            Refresh();
        });
    }

    public void RemoveQuest(uint questId)
    {
        this.SafeUi(() =>
        {
            lock (_trackedLock)
            {
                TrackedQuests = PlayerConfig.Profile.Quests.TrackedQuests;
                TrackedQuests.Remove(questId);
                PlayerConfig.Profile.Quests.TrackedQuests = TrackedQuests;
                PlayerConfig.Save();
            }

            var key = questId.ToString();
            foreach (Control existing in pQuests.Controls.Find(key, false))
            {
                pQuests.Controls.Remove(existing);
                existing.Dispose();
            }

            Refresh();
        });
    }

    public void RefreshQuests()
    {
        this.SafeUi(() =>
        {
            if (Game.Player?.QuestLog == null)
            {
                Visible = false;
                return;
            }

            var toRemove = new List<uint>();
            var toAdd = new List<uint>();
            var toRefresh = new List<QuestItem>();

            lock (_trackedLock)
            {
                TrackedQuests = PlayerConfig.Profile.Quests.TrackedQuests;

                foreach (var questId in TrackedQuests.ToList())
                {
                    if (!Game.Player.QuestLog.ActiveQuests.TryGetValue(questId, out _))
                    {
                        toRemove.Add(questId);
                        continue;
                    }

                    if (!TryGetQuestItem(questId, out var questItem))
                    {
                        toAdd.Add(questId);
                        continue;
                    }

                    toRefresh.Add(questItem!);
                }
            }

            foreach (var questItem in toRefresh)
                questItem.Refresh();

            foreach (var item in toRemove)
                RemoveQuest(item);

            foreach (var item in toAdd)
                AddQuest(item);

            Refresh();
        });
    }

    private bool TryGetQuestItem(uint questId, out QuestItem? questItem)
    {
        try
        {
            questItem = (QuestItem)pQuests.Controls.Find(questId.ToString(), false).FirstOrDefault();

            return questItem != null;
        }
        catch
        {
            questItem = null;

            return false;
        }
    }

    public bool HasQuest(uint questId)
    {
        if (InvokeRequired)
        {
            lock (_trackedLock)
                return TrackedQuests.Contains(questId);
        }

        return TryGetQuestItem(questId, out _);
    }

    public override void Refresh()
    {
        if (InvokeRequired)
        {
            this.SafeUi(Refresh);
            return;
        }

        base.Refresh();

        int count;
        lock (_trackedLock)
            count = TrackedQuests.Count;

        Visible = count > 0;
    }
}

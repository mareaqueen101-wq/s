using System;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.Extensions;
using RSBot.Core.Objects.Spawn;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views.Controls;

public partial class Entity : DoubleBufferedControl
{
    public Entity()
    {
        InitializeComponent();
        SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnSelectEntity", new Action<SpawnedBionic>(OnSelectEntity));
        EventManager.SubscribeEvent("OnDeselectEntity", OnDeselectEntity);
        EventManager.SubscribeEvent("OnUpdateEntityHp", new Action<SpawnedBionic>(OnUpdateEntityHp));
        EventManager.SubscribeEvent("OnKillSelectedEnemy", OnKillSelectedEnemy);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnInitialized", OnInitialized);
    }

    private void OnInitialized()
    {
        this.SafeUi(() => lblEntityName.Text = LanguageManager.GetLang("LabelEntityName"));
    }

    /// <summary>
    ///     Fired when an entity was selected
    /// </summary>
    private void OnSelectEntity(SpawnedBionic entity)
    {
        if (entity == null)
            return;

        this.SafeUi(() =>
        {
            using var scope = UiDiagnostics.MeasureScope("Entity.Select");
            lblType.Text = string.Empty;
            if (entity is SpawnedPlayer player)
                lblEntityName.Text = player.Name;
            else
                lblEntityName.Text = entity.Record?.GetRealName() ?? string.Empty;

            if (entity is SpawnedMonster monster)
            {
                progressHP.Maximum = Math.Max(1, monster.MaxHealth);
                progressHP.Value = monster.Health;

                lblType.Text = monster.Rarity.GetName();
            }
            else
            {
                progressHP.Maximum = 100;
                progressHP.Value = 100;

                if (Game.Player?.State?.DialogState is { IsInDialog: true })
                    lblType.Text = "<in conversation>";
            }
        });
    }

    /// <summary>
    ///     Updates selected entity HP.
    /// </summary>
    private void OnUpdateEntityHp(SpawnedBionic entity)
    {
        if (entity == null)
            return;

        this.SafeUi(() =>
        {
            if (Game.SelectedEntity?.UniqueId != entity.UniqueId)
                return;

            if (!entity.HasHealth)
            {
                progressHP.Maximum = 100;
                progressHP.Value = 100;
                return;
            }

            if (entity is SpawnedMonster monster)
            {
                progressHP.Maximum = Math.Max(1, monster.MaxHealth);
                progressHP.Value = monster.Health;
            }
        });
    }

    /// <summary>
    ///     Fired when an entity was deselected
    /// </summary>
    private void OnDeselectEntity()
    {
        this.SafeUi(Clear);
    }

    /// <summary>
    ///     Fired when the selected entity was killed
    /// </summary>
    private void OnKillSelectedEnemy()
    {
        this.SafeUi(Clear);
    }

    /// <summary>
    ///     Reset UI after character disconnect
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        this.SafeUi(Clear);
    }

    /// <summary>
    ///     Clear the control
    /// </summary>
    private void Clear()
    {
        lblEntityName.Text = LanguageManager.GetLang("LabelEntityName");
        progressHP.Value = 0;
        progressHP.Maximum = 100;
        lblType.Text = string.Empty;
    }
}

using System;
using System.ComponentModel;
using RSBot.Core;
using RSBot.Core.Event;
using RSBot.Core.UI;

namespace RSBot.Views.Controls.Cos;

[ToolboxItem(false)]
public partial class Transport : CosControlBase
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Transport" /> class.
    /// </summary>
    public Transport()
    {
        InitializeComponent();

        SubscribeEvents();
        MiniCosControl.Satiety.Visible = false;
        MiniCosControl.Hgp.Visible = false;
    }

    public override void Initialize()
    {
        base.Initialize();

        if (Game.Player?.Transport == null)
            return;

        progressHP.Maximum = Math.Max(1, Game.Player.Transport.MaxHealth);
        progressHP.Value = Game.Player.Transport.Health;

        MiniCosControl.Hp.Maximum = Math.Max(1, Game.Player.Transport.MaxHealth);
        MiniCosControl.Hp.Value = Game.Player.Transport.Health;

        var record = Game.Player.Transport.Record;
        if (record == null)
            return;

        lblPetName.Text = record.GetRealName();
        MiniCosControl.Level.Text = "Lv." + record.ReqLevel1;

        var icon = record.GetIcon();
        if (icon != null)
            MiniCosControl.Icon.BackgroundImage = icon;
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnUpdateTransportHealth", OnUpdateTransportHealth);
    }

    /// <summary>
    ///     Handles the update pet hp or mp
    /// </summary>
    private void OnUpdateTransportHealth()
    {
        this.SafeUi(() =>
        {
            var transport = Game.Player?.Transport;
            if (transport == null)
                return;

            progressHP.Maximum = Math.Max(1, transport.MaxHealth);
            progressHP.Value = transport.Health;

            MiniCosControl.Hp.Maximum = Math.Max(1, transport.MaxHealth);
            MiniCosControl.Hp.Value = transport.Health;
        });
    }
}

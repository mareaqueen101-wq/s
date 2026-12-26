using System;
using RSBot.Core;
using RSBot.Core.Components;
using RSBot.Core.Event;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Views.Controls;

public partial class Character : DoubleBufferedControl
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="Character" /> class.
    /// </summary>
    public Character()
    {
        InitializeComponent();

        SubscribeEvents();
    }

    /// <summary>
    ///     Subscribes the events.
    /// </summary>
    private void SubscribeEvents()
    {
        EventManager.SubscribeEvent("OnLoadCharacter", OnLoadCharacter);
        EventManager.SubscribeEvent("OnLoadCharacterStats", OnLoadCharacterStats);
        EventManager.SubscribeEvent("OnLevelUp", new Action<byte>(OnLevelUp));
        EventManager.SubscribeEvent("OnExpSpUpdate", OnExpUpdate);
        EventManager.SubscribeEvent("OnUpdateHPMP", OnLoadCharacterStats);
        EventManager.SubscribeEvent("OnUpdateGold", OnUpdateGold);
        EventManager.SubscribeEvent("OnUpdateSP", OnUpdateSP);
        EventManager.SubscribeEvent("OnAgentServerDisconnected", OnAgentServerDisconnected);
        EventManager.SubscribeEvent("OnInitialized", OnInitialized);
    }

    private void OnLevelUp(byte oldLevel)
    {
        this.SafeUi(() =>
        {
            if (Game.Player != null)
                lblLevel.Text = $"lv.{Game.Player.Level}";
        });
    }

    private void OnInitialized()
    {
        this.SafeUi(() => lblPlayerName.Text = LanguageManager.GetLang("LabelPlayerName"));
    }

    private void OnUpdateSP()
    {
        this.SafeUi(() =>
        {
            if (Game.Player != null)
                lblSP.Text = Game.Player.SkillPoints.ToString("#,#0");
        });
    }

    private void OnUpdateGold()
    {
        this.SafeUi(() =>
        {
            if (Game.Player != null)
                lblGold.Text = Game.Player.Gold.ToString("#,#0");
        });
    }

    /// <summary>
    ///     On Hp/MP update
    /// </summary>
    private void OnLoadCharacterStats()
    {
        this.SafeUi(() =>
        {
            if (Game.Player == null)
                return;

            using var scope = UiDiagnostics.MeasureScope("Character.UpdateStats");
            lblInt.Text = Game.Player.Intelligence.ToString();
            lblStr.Text = Game.Player.Strength.ToString();

            if (Game.Player.MaximumHealth > 0)
            {
                progressHP.Maximum = Game.Player.MaximumHealth;
                progressHP.Value = Game.Player.Health;
            }

            if (Game.Player.MaximumMana > 0)
            {
                progressMP.Maximum = Game.Player.MaximumMana;
                progressMP.Value = Game.Player.Mana;
            }
        });
    }

    /// <summary>
    ///     On Exp update
    /// </summary>
    private void OnExpUpdate()
    {
        this.SafeUi(() =>
        {
            if (Game.Player == null)
                return;

            var levelInfo = Game.ReferenceManager?.GetRefLevel(Game.Player.Level);
            if (levelInfo == null || levelInfo.Exp_C <= 0)
                return;

            progressEXP.Maximum = levelInfo.Exp_C;
            progressEXP.Value = Game.Player.Experience;
        });
    }

    /// <summary>
    ///     Handles character load updates.
    /// </summary>
    private void OnLoadCharacter()
    {
        this.SafeUi(() =>
        {
            if (Game.Player == null)
                return;

            lblPlayerName.Text = Game.Player.Name;
            lblLevel.Text = $"lv.{Game.Player.Level}";
            lblInt.Text = Game.Player.Intelligence.ToString();
            lblStr.Text = Game.Player.Strength.ToString();
            lblSP.Text = Game.Player.SkillPoints.ToString("#,#0");
            lblGold.Text = Game.Player.Gold.ToString("#,#0");

            if (Game.Player.MaximumHealth > 0)
            {
                progressHP.Maximum = Game.Player.MaximumHealth;
                progressHP.Value = Game.Player.Health;
            }

            if (Game.Player.MaximumMana > 0)
            {
                progressMP.Maximum = Game.Player.MaximumMana;
                progressMP.Value = Game.Player.Mana;
            }

            var levelInfo = Game.ReferenceManager?.GetRefLevel(Game.Player.Level);
            if (levelInfo != null && levelInfo.Exp_C > 0)
            {
                progressEXP.Maximum = levelInfo.Exp_C;
                progressEXP.Value = Game.Player.Experience;
            }
        });
    }

    /// <summary>
    ///     Reset UI after character disconnect
    /// </summary>
    private void OnAgentServerDisconnected()
    {
        this.SafeUi(() =>
        {
            lblPlayerName.Text = LanguageManager.GetLang("LabelPlayerName");
            lblLevel.Text = "0";
            lblStr.Text = "0";
            lblInt.Text = "0";
            lblGold.Text = "0";
            lblSP.Text = "0";
            progressHP.Value = 0;
            progressMP.Value = 0;
            progressEXP.Value = 0;
            progressHP.Maximum = 1;
            progressMP.Maximum = 1;
            progressEXP.Maximum = 1;
        });
    }
}

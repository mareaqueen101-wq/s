using System;
using System.Linq;
using RSBot.Core;
using RSBot.Core.MultiChar;
using RSBot.Core.Objects;
using RSBot.Core.Objects.Party;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Party.Views;

public partial class AutoFormParty : UIWindowBase
{
    private readonly CharacterConfigurationContext _configurationContext;
    private PartyMatchingConfig _scopedMatching = new();

    public AutoFormParty()
        : this(null) { }

    public AutoFormParty(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        if (_configurationContext != null)
            _scopedMatching = CloneMatching(_configurationContext.Profile.Party.Matching);

        InitializeComponent();
        UiThemeManager.ApplyToControlTree(this);
        UiThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) => UiThemeManager.ThemeChanged -= OnThemeChanged;
    }

    private static PartyMatchingConfig CloneMatching(PartyMatchingConfig source) =>
        new()
        {
            Purpose = source.Purpose,
            Title = source.Title,
            AutoReform = source.AutoReform,
            AutoAccept = source.AutoAccept,
            LevelFrom = source.LevelFrom,
            LevelTo = source.LevelTo,
        };

    private void OnThemeChanged(object sender, UiPalette palette)
    {
        this.SafeUi(() => UiThemeManager.ApplyToControlTree(this, palette));
    }

    private void AutoFormParty_Load(object sender, EventArgs e)
    {
        if (_configurationContext != null)
        {
            var scopedMatching = _scopedMatching;
            cb_AutoReform.Checked = scopedMatching.AutoReform;
            cb_AutoAccept.Checked = scopedMatching.AutoAccept;
            var selectedPurpose = gbObjective
                .Controls.OfType<Radio>()
                .FirstOrDefault(p => p.Name == "rbtn_" + scopedMatching.Purpose);
            if (selectedPurpose != null)
                selectedPurpose.Checked = true;
            label_partytype.Text = "Experience share: " + _configurationContext.Profile.Party.ExpAutoShare;
            label_partytype2.Text = "Item share: " + _configurationContext.Profile.Party.ItemAutoShare;
            min_level.Value = scopedMatching.LevelFrom;
            max_level.Value = scopedMatching.LevelTo;
            tb_Title.Text = scopedMatching.Title;
            return;
        }

        cb_AutoReform.Checked = Bundle.Container.PartyMatching.Config.AutoReform;
        cb_AutoAccept.Checked = Bundle.Container.PartyMatching.Config.AutoAccept;
        gbObjective
            .Controls.OfType<Radio>()
            .FirstOrDefault(p => p.Name == "rbtn_" + Bundle.Container.PartyMatching.Config.Purpose)
            .Checked = true;

        if (Game.Player.Inventory.GetItemAt(8) != null)
        {
            rbtn_Trade.Enabled =
                Game.Player.JobInformation.Type == JobType.Trade || Game.Player.JobInformation.Type == JobType.Hunter;
            rbtn_Trade.Checked = rbtn_Trade.Enabled;

            rbtn_Thief.Enabled = Game.Player.JobInformation.Type == JobType.Thief;
            rbtn_Thief.Checked = rbtn_Thief.Enabled;

            rbtn_Hunting.Enabled = false;
            rbtn_Quest.Enabled = false;
        }
        else if ((byte)Bundle.Container.PartyMatching.Config.Purpose > 1)
        {
            rbtn_Hunting.Checked = true;
        }

        var matching = Bundle.Container.PartyMatching;
        var settings = matching.GetEntrySettings(Game.Party);
        var settingStr = settings
            .ToString()
            .Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
        label_partytype.Text = settingStr[0];
        label_partytype2.Text = settingStr[1];

        min_level.Value = matching.Config.LevelFrom;
        max_level.Value = matching.Config.LevelTo;
        tb_Title.Text = matching.Config.Title;
    }

    private void btnAccept_Click(object sender, EventArgs e)
    {
        if (_configurationContext != null)
        {
            _scopedMatching.Title = tb_Title.Text;
            _scopedMatching.LevelFrom = (byte)min_level.Value;
            _scopedMatching.LevelTo = (byte)max_level.Value;
            _configurationContext.Profile.Party.Matching = CloneMatching(_scopedMatching);
            DialogResult = System.Windows.Forms.DialogResult.OK;
            return;
        }

        Bundle.Container.PartyMatching.Config.Title = tb_Title.Text;
        Bundle.Container.PartyMatching.Config.LevelFrom = (byte)min_level.Value;
        Bundle.Container.PartyMatching.Config.LevelTo = (byte)max_level.Value;
    }

    private void cb_AutoAccept_CheckedChanged(object sender, EventArgs e)
    {
        if (_configurationContext != null)
            _scopedMatching.AutoAccept = cb_AutoAccept.Checked;
        else
            Bundle.Container.PartyMatching.Config.AutoAccept = cb_AutoAccept.Checked;
    }

    private void cb_AutoReform_CheckedChanged(object sender, EventArgs e)
    {
        if (_configurationContext != null)
            _scopedMatching.AutoReform = cb_AutoReform.Checked;
        else
            Bundle.Container.PartyMatching.Config.AutoReform = cb_AutoReform.Checked;
    }

    private void radioCheckedChanged(object sender, EventArgs e)
    {
        var rbtn = sender as Radio;
        if (_configurationContext != null)
        {
            if (rbtn?.Checked != true)
                return;

            var purpose = (PartyPurpose)(Convert.ToByte(rbtn.Tag) - 1);
            if (purpose == _scopedMatching.Purpose)
                return;

            _scopedMatching.Purpose = purpose;
            var defaultTitle = Game.ReferenceManager?.GetTranslation("UIIT_MSG_PARTYMATCH_RECORD_DEFAULT" + rbtn.Tag);
            if (!string.IsNullOrWhiteSpace(defaultTitle))
                tb_Title.Text = _scopedMatching.Title = defaultTitle;
            return;
        }

        var partyPurpose = (PartyPurpose)(Convert.ToByte(rbtn?.Tag) - 1);

        if (partyPurpose == Bundle.Container.PartyMatching.Config.Purpose)
            return;

        Bundle.Container.PartyMatching.Config.Purpose = partyPurpose;

        var settings = Bundle.Container.PartyMatching.GetEntrySettings(Game.Party);
        if (!settings.ExperienceAutoShare && !settings.ItemAutoShare)
        {
            tb_Title.Text = "Auto LTP - OasisBot";
        }
        else
        {
            tb_Title.Text = Game.ReferenceManager.GetTranslation("UIIT_MSG_PARTYMATCH_RECORD_DEFAULT" + rbtn?.Tag);

            if (!string.IsNullOrWhiteSpace(tb_Title.Text))
                Bundle.Container.PartyMatching.Config.Title = tb_Title.Text;
        }
    }
}

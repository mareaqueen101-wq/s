using System;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.MultiChar;
using RSBot.Core.Objects;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Training.Views.Dialogs;

public partial class CreateTrainingAreaDialog : UIWindowBase
{
    private readonly CharacterConfigurationContext _configurationContext;

    public Position TrainingPosition { get; private set; }

    public CreateTrainingAreaDialog()
        : this(null) { }

    public CreateTrainingAreaDialog(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        InitializeComponent();
        UiThemeManager.ApplyToControlTree(this);
    }

    private void buttonAccept_Click(object sender, EventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TrainingName.Text))
            DialogResult = DialogResult.Retry;
    }

    private void CreateTrainingAreaDialog_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private void CreateTrainingAreaDialog_Load(object sender, EventArgs e)
    {
        if (_configurationContext != null)
        {
            var liveData = _configurationContext.LiveData;
            if (_configurationContext.HasFreshLiveData != true || liveData == null)
                return;

            TrainingPosition = new Position(liveData.PosX, liveData.PosY, new Region(liveData.RegionId))
            {
                ZOffset = liveData.PosZ,
            };
            labelPos.Text = $"X: {TrainingPosition.X:0.0}  Y:{TrainingPosition.Y:0.0}";
            labelArea.Text = Game.ReferenceManager.GetTranslation(TrainingPosition.Region.ToString());
            return;
        }

        if (Game.Player?.Movement == null)
            return;

        TrainingPosition = Game.Player.Movement.Source;
        labelPos.Text = $"X: {TrainingPosition.X:0.0}  Y:{TrainingPosition.Y:0.0}";
        labelArea.Text = Game.ReferenceManager.GetTranslation(TrainingPosition.Region.ToString());
    }
}

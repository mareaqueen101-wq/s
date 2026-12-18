using System;
using System.Linq;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.Objects;
using RSBot.Core.MultiChar;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Training.Views.Dialogs;

public partial class TrainingAreasDialog : UIWindowBase
{
    private const string DIALOG_AREA_NAME = "Enter area name";
    private const string DIALOG_AREA_DESC = "Example: For my custom party at jangan";
    private readonly CharacterConfigurationContext _configurationContext;
    private readonly System.Collections.Generic.List<TrainingAreaConfig> _scopedAreas;
    private int _scopedIndex;

    private System.Collections.Generic.List<TrainingAreaConfig> Areas =>
        _scopedAreas ?? PlayerConfig.Profile.Training.Areas;

    public TrainingAreasDialog()
        : this(null) { }

    public TrainingAreasDialog(CharacterConfigurationContext configurationContext)
    {
        _configurationContext = configurationContext;
        if (_configurationContext != null)
        {
            var training = _configurationContext.Profile.Training;
            training.Areas ??= new System.Collections.Generic.List<TrainingAreaConfig>();
            _scopedAreas = training.Areas.Select(CloneArea).ToList();
            _scopedIndex = training.Index;
        }

        InitializeComponent();
        UiThemeManager.ApplyToControlTree(this);
        if (_configurationContext != null)
            createToolStripMenuItem.Enabled = HasUsableLiveData();
    }

    private bool HasUsableLiveData() =>
        _configurationContext?.LiveData is { HasLiveSession: true } data && !data.IsStale();

    private static TrainingAreaConfig CloneArea(TrainingAreaConfig area) => new()
    {
        Name = area.Name,
        Radius = area.Radius,
        Region = area.Region,
        X = area.X,
        Y = area.Y,
        Z = area.Z,
        IsActive = area.IsActive,
    };

    private void SaveScopedAreas(int selectedIndex)
    {
        if (_configurationContext == null)
        {
            PlayerConfig.Profile.Training.Index = selectedIndex;
            PlayerConfig.Save();
            return;
        }

        _configurationContext.Profile.Training.Areas = _scopedAreas.Select(CloneArea).ToList();
        _configurationContext.Profile.Training.Index = selectedIndex;
    }

    private TrainingConfig GetTrainingConfig() =>
        _configurationContext == null
            ? PlayerConfig.Profile.Training
            : new TrainingConfig { Areas = _scopedAreas, Index = _scopedIndex };

    private void buttonAccept_Click(object sender, EventArgs e)
    {
        if (listView.SelectedIndices.Count <= 0)
        {
            MessageBox.Show("Please select a training area!", "Warning", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            DialogResult = DialogResult.Retry;
            return;
        }

        var selectedItem = listView.SelectedItems[0];

        if (selectedItem.Tag is not Area trainingArea)
        {
            DialogResult = DialogResult.Retry;
            return;
        }
        var trainingConfig = GetTrainingConfig();
        var index = selectedItem.Index;

        foreach (var area in trainingConfig.Areas)
            area.IsActive = false;

        if (index >= 0 && index < trainingConfig.Areas.Count)
        {
            trainingConfig.Index = index;
            var targetArea = trainingConfig.Areas[index];

            targetArea.Name = trainingArea.Name;
            targetArea.Region = trainingArea.Position.Region.Id;
            targetArea.X = trainingArea.Position.XOffset;
            targetArea.Y = trainingArea.Position.YOffset;
            targetArea.Z = trainingArea.Position.ZOffset;
            targetArea.Radius = trainingArea.Radius;
            targetArea.IsActive = true;
        }
        else
        {
            var newArea = new TrainingAreaConfig
            {
                Name = trainingArea.Name,
                Region = trainingArea.Position.Region.Id,
                X = trainingArea.Position.XOffset,
                Y = trainingArea.Position.YOffset,
                Z = trainingArea.Position.ZOffset,
                Radius = trainingArea.Radius,
                IsActive = true,
            };
            trainingConfig.Areas.Add(newArea);
            trainingConfig.Index = index;
        }

        if (_configurationContext != null)
            _scopedIndex = trainingConfig.Index;
        SaveScopedAreas(trainingConfig.Index);
    }

    private void UpdateList()
    {
        var selectedIndex = _configurationContext == null ? PlayerConfig.Profile.Training.Index : _scopedIndex;
        var trainingConfig = GetTrainingConfig();
        trainingConfig.Index = selectedIndex;

        selectedIndex = trainingConfig.Index;

        listView.BeginUpdate();
        listView.Items.Clear();

        var areas = trainingConfig.Areas;
        foreach (var area in areas)
        {
            var trainingArea = new Area
            {
                Name = area.Name,
                Position = new Position
                {
                    Region = area.Region,
                    XOffset = area.X,
                    YOffset = area.Y,
                    ZOffset = area.Z,
                },
                Radius = area.Radius,
            };

            var regionName = Game.ReferenceManager.GetTranslation(trainingArea.Position.Region.ToString());

            var listViewItem = listView.Items.Add(new ListViewItem { Tag = trainingArea });
            listViewItem.Text = (listViewItem.Index + 1).ToString();

            listViewItem.SubItems.AddRange(
                new[]
                {
                    trainingArea.Name,
                    regionName,
                    trainingArea.Position.X.ToString("0.0"),
                    trainingArea.Position.Y.ToString("0.0"),
                    trainingArea.Radius.ToString(),
                    listViewItem.Index == selectedIndex ? "Yes" : "No",
                }
            );

            if (listViewItem.Index == selectedIndex)
                listView.SetItemState(listViewItem.Index, 2, 2);
        }

        listView.EndUpdate();
    }

    private void TrainingAreas_Load(object sender, EventArgs e) => UpdateList();

    private void TrainingAreas_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private void createToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (_configurationContext != null && !HasUsableLiveData())
            return;

        using var dialog = new CreateTrainingAreaDialog(_configurationContext);

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var position = dialog.TrainingPosition;

            var trainingArea = new Area
            {
                Name = dialog.TrainingName.Text,
                Position = position,
                Radius = (int)dialog.Radius.Value,
            };

            var regionName = Game.ReferenceManager.GetTranslation(trainingArea.Position.Region.ToString());

            var listViewItem = listView.Items.Add(new ListViewItem { Tag = trainingArea });
            listViewItem.Text = (listViewItem.Index + 1).ToString();
            listViewItem.SubItems.AddRange(
                new[]
                {
                    trainingArea.Name,
                    regionName,
                    trainingArea.Position.X.ToString("0.0"),
                    trainingArea.Position.Y.ToString("0.0"),
                    trainingArea.Radius.ToString(),
                    "No",
                }
            );

            var areas = Areas;
            areas.Add(
                new TrainingAreaConfig
                {
                    Name = trainingArea.Name,
                    Region = trainingArea.Position.Region,
                    X = trainingArea.Position.XOffset,
                    Y = trainingArea.Position.YOffset,
                    Z = trainingArea.Position.ZOffset,
                    Radius = trainingArea.Radius,
                }
            );
            SaveScopedAreas(_configurationContext == null ? PlayerConfig.Profile.Training.Index : _scopedIndex);
            UpdateList();
        }
    }

    private void removeSelectedAreaToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listView.SelectedItems.Count <= 0)
            return;

        var selectedIndex = listView.SelectedIndices[0];
        var areas = Areas;
        if (selectedIndex < 0 || selectedIndex >= areas.Count)
            return;

        areas.RemoveAt(selectedIndex);
        var selectedTrainingIndex = _configurationContext == null
            ? PlayerConfig.Profile.Training.Index
            : _scopedIndex;
        if (areas.Count == 0)
            selectedTrainingIndex = 0;
        else if (selectedTrainingIndex >= areas.Count)
            selectedTrainingIndex = areas.Count - 1;

        if (_configurationContext != null)
            _scopedIndex = selectedTrainingIndex;
        SaveScopedAreas(selectedTrainingIndex);
        UpdateList();
    }
}

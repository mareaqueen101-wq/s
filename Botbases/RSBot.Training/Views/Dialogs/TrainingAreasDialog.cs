using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using RSBot.Core;
using RSBot.Core.MultiChar.Ipc;
using RSBot.Core.Objects;
using RSBot.Core.PlayerConfigProfile;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Training.Views.Dialogs;

public partial class TrainingAreasDialog : UIWindowBase
{
    private const string DIALOG_AREA_NAME = "Enter area name";
    private const string DIALOG_AREA_DESC = "Example: For my custom party at jangan";

    public TrainingAreasDialog()
    {
        InitializeComponent();
        UiThemeManager.ApplyToControlTree(this);
    }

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
        var trainingConfig = PlayerConfig.Profile.Training;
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

        PlayerConfig.Save();
    }

    private void TrainingAreas_Load(object sender, EventArgs e)
    {
        // Creating an area from the current position requires a real position: the configured
        // character's live session while hosted in Configure Character, otherwise the
        // locally logged-in character.
        createToolStripMenuItem.Enabled = PlayerConfig.IsScopeActive
            ? LiveDataHub.Current is { HasLiveSession: true }
            : Game.Player != null;

        var trainingConfig = PlayerConfig.Profile.Training;

        var selectedIndex = trainingConfig.Index;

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

    private void TrainingAreas_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (DialogResult == DialogResult.Retry)
            e.Cancel = true;
    }

    private async void createToolStripMenuItem_Click(object sender, EventArgs e)
    {
        var currentPosition = await ResolveCurrentPositionAsync();
        if (currentPosition == null)
        {
            Log.Warn("[Training areas] No live position available for this character.");
            return;
        }

        var position = currentPosition.Value;

        using var dialog = new CreateTrainingAreaDialog();

        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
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

            var areas = PlayerConfig.Profile.Training.Areas;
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
            PlayerConfig.Save();
        }
    }

    /// <summary>
    ///     Resolves the current position: the configured character's live snapshot (re-queried
    ///     on demand so it reflects where the character is now) while hosted in Configure
    ///     Character, otherwise the locally logged-in character. Null when no position source
    ///     is available.
    /// </summary>
    private static async Task<Position?> ResolveCurrentPositionAsync()
    {
        if (PlayerConfig.IsScopeActive)
        {
            var live = await LiveDataHub.RefreshSnapshotAsync();
            if (live is not { HasLiveSession: true })
                return null;

            return new Position
            {
                Region = new Region(live.RegionId),
                XOffset = live.PosXOffset,
                YOffset = live.PosYOffset,
                ZOffset = live.PosZ,
            };
        }

        if (Game.Player == null)
            return null;

        return Game.Player.Position;
    }

    private void removeSelectedAreaToolStripMenuItem_Click(object sender, EventArgs e)
    {
        if (listView.SelectedItems.Count <= 0)
            return;

        var selectedIndex = listView.SelectedIndices[0];
        var areas = PlayerConfig.Profile.Training.Areas;
        areas.RemoveAt(selectedIndex);

        listView.Items.RemoveAt(selectedIndex);

        PlayerConfig.Save();
    }
}

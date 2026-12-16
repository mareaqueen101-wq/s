using RSBot.Core.Objects.Spawn;
using RSBot.Core.UI;
using SDUI.Controls;

namespace RSBot.Map.Views.Dialog;

public partial class EntityDetailsDialog : UIWindowBase
{
    public EntityDetailsDialog(SpawnedEntity entity)
    {
        InitializeComponent();

        propEntity.SelectedObject = entity;
        UiThemeManager.ApplyToControlTree(this);
    }
}

public class EntityDebugInformation : SpawnedEntity { }

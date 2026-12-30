using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationSortHeader
{
    [Parameter, EditorRequired] public ColumnBase<IdentificationTitleRow> Column { get; set; } = null!;
    [Parameter] public EventCallback<ColumnBase<IdentificationTitleRow>> OnSort { get; set; }
}

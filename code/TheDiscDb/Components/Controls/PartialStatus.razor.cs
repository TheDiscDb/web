using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class PartialStatus
{
    [Parameter] public ReleasePartialDeclaration? ReleasePartial { get; set; }
    [Parameter] public DiscPartialDeclaration? DiscPartial { get; set; }
    [Parameter] public bool NeedsIdentification { get; set; }
}

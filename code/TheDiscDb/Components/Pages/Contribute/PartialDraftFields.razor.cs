namespace TheDiscDb.Components.Pages.Contribute;

using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public partial class PartialDraftFields
{
    [Parameter, EditorRequired] public PartialDraftInput Input { get; set; } = default!;
    [Parameter] public bool IsDisc { get; set; }

    private IReadOnlyDictionary<string, string> Reasons => IsDisc ? PartialReasonChoices.Disc : PartialReasonChoices.Release;
}

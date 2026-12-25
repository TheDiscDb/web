namespace TheDiscDb.Components.Pages.Contribute;

using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public sealed record PartialDraftInput
{
    public PartialStateAction Action { get; set; }
    public bool IsPartial
    {
        get => Action == PartialStateAction.Set;
        set => Action = value ? PartialStateAction.Set : PartialStateAction.Keep;
    }
    public string? Reason { get; set; }
    public string? Note { get; set; }

    public static PartialDraftInput From(UserContribution contribution) => new()
    {
        Action = contribution.PartialAction,
        Reason = contribution.PartialReason,
        Note = contribution.PartialNote
    };

    public static PartialDraftInput From(UserContributionDisc disc) => new()
    {
        Action = disc.PartialAction,
        Reason = PartialReasonChoices.EditableDiscReason(disc.PartialReason),
        Note = disc.PartialNote
    };
}

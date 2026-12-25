using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class PartialDraftSummary
{
    [Parameter] public PartialStateAction Action { get; set; }
    [Parameter] public string? Reason { get; set; }
    [Parameter] public string? Note { get; set; }
    [Parameter] public bool IsDisc { get; set; }
    [Parameter] public bool ShowLabel { get; set; } = true;
    [Parameter] public bool DetailsOnly { get; set; }

    private string ReasonDescription
    {
        get
        {
            if (IsDisc && Enum.TryParse<DiscPartialReason>(Reason, out var discReason) &&
                Enum.IsDefined(discReason) && discReason.ToString() == Reason)
            {
                return PartialPresentation.Reason(discReason);
            }
            if (!IsDisc && Enum.TryParse<ReleasePartialReason>(Reason, out var releaseReason) &&
                Enum.IsDefined(releaseReason) && releaseReason.ToString() == Reason)
            {
                return PartialPresentation.Reason(releaseReason);
            }
            return "Unrecognized partial reason. Resolve this before approval.";
        }
    }
}

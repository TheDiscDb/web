namespace TheDiscDb.Components.Controls;

using Microsoft.AspNetCore.Components;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Web.Data;

public partial class ExistingReleaseContributionSummary : ComponentBase
{
    [Parameter, EditorRequired] public UserContribution Contribution { get; set; } = default!;
    private string TargetUrl => ExistingReleaseContributionService.TargetUrl(Contribution);
}

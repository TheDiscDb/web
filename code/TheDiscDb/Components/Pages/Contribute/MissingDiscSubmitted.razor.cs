namespace TheDiscDb.Components.Pages.Contribute;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

[Authorize]
public partial class MissingDiscSubmitted : AuthenticatedComponentBase
{
    [Parameter] public string ContributionId { get; set; } = string.Empty;
    [Inject] private IDbContextFactory<SqlServerDataContext> Factory { get; set; } = default!;
    [Inject] private IdEncoder Encoder { get; set; } = default!;
    private UserContribution? contribution;
    private string TargetUrl => ExistingReleaseContributionService.TargetUrl(contribution!);

    protected override async Task OnParametersSetAsync()
    {
        await using var database = await Factory.CreateDbContextAsync();
        var userId = await GetCurrentUserIdAsync();
        var id = Encoder.Decode(ContributionId);
        var current = await database.UserContributions.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId);
        contribution = current?.IsSingleDiscAddition == true && current.Status is
            UserContributionStatus.ReadyForReview or UserContributionStatus.Approved or UserContributionStatus.Imported
            ? current : null;
    }
}

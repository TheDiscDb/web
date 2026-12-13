namespace TheDiscDb.GraphQL.Contribute.Mutations;

using HotChocolate.Authorization;
using Microsoft.AspNetCore.Identity;
using TheDiscDb.GraphQL.Contribute.Exceptions;
using TheDiscDb.Services;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Web.Data;

public partial class ContributionMutations
{
    [Authorize]
    [Error(typeof(AuthenticationException))]
    [Error(typeof(InvalidOperationException))]
    public async Task<UserContribution> CreateExistingReleaseContribution(
        string mediaType, string slug, string releaseSlug,
        ExistingReleaseContributionService service,
        IContributionHistoryService history,
        UserManager<TheDiscDbUser> userManager,
        CancellationToken cancellationToken)
    {
        var user = principal.Principal ?? throw new AuthenticationException("No user principal available.");
        var userId = userManager.GetUserId(user) ?? throw new AuthenticationException("UserId not found");
        var contribution = await service.CreateAsync(userId, mediaType, slug, releaseSlug, cancellationToken);
        await history.RecordCreatedAsync(contribution.Id, userId, cancellationToken);
        idEncoder.EncodeInPlace(contribution);
        return contribution;
    }
}

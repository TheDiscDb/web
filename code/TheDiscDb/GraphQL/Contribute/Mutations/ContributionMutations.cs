using Microsoft.AspNetCore.Identity;
using TheDiscDb.Client;
using TheDiscDb.Data.Import;
using TheDiscDb.GraphQL.Contribute.Exceptions;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.GraphQL.Contribute.Mutations;

public partial class ContributionMutations
{
    private readonly IdEncoder idEncoder;
    private readonly IPrincipalProvider principal;
    private readonly IStaticAssetStore assetStore;
    private readonly IStaticAssetStore imageStore;

    public ContributionMutations(IdEncoder idEncoder, IPrincipalProvider principal, IStaticAssetStore assetStore, [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore)
    {
        this.idEncoder = idEncoder ?? throw new ArgumentNullException(nameof(idEncoder));
        this.principal = principal ?? throw new ArgumentNullException(nameof(principal));
        this.assetStore = assetStore ?? throw new ArgumentNullException(nameof(assetStore));
        this.imageStore = imageStore ?? throw new ArgumentNullException(nameof(imageStore));
    }

    private async Task EnsureOwnership(UserManager<TheDiscDbUser> userManager, UserContribution? contribution, string contributionId, string? discId = null, string? itemId = null, CancellationToken cancellationToken = default, bool readOnly = false)
    {
        var user = principal.Principal ?? throw new AuthenticationException("No user principal available.");
        var userId = userManager.GetUserId(user);

        if (string.IsNullOrEmpty(userId))
        {
            throw new AuthenticationException("UserId not found");
        }

        var decodedContributionId = this.idEncoder.Decode(contributionId);
        if (decodedContributionId == 0)
        {
            throw new InvalidIdException(contributionId, "Contribution");
        }

        if (contribution == null)
        {
            throw new ContributionNotFoundException(contributionId);
        }

        if (contribution.UserId != userId)
        {
            throw new InvalidOwnershipException(contributionId, "Contribution");
        }

        if (contribution.IsExistingRelease && !readOnly && !contribution.Status.IsEditableByOwner())
        {
            throw new InvalidContributionStatusException(contribution.Status.ToString(), "modified");
        }

        if (!string.IsNullOrEmpty(discId) && contribution.Discs.Any())
        {
            int decodedDiscId = this.idEncoder.Decode(discId);
            if (decodedDiscId == 0)
            {
                throw new InvalidIdException(discId!, "Disc");
            }

            if (contribution.Discs.Any(d => d.Id == decodedDiscId) == false)
            {
                throw new InvalidOwnershipException(discId!, "Disc");
            }
        }

        if (!string.IsNullOrEmpty(itemId) && contribution.Discs.Any())
        {
            var decodedItemId = this.idEncoder.Decode(itemId);
            if (decodedItemId == 0)
            {
                throw new InvalidIdException(itemId!, "DiscItem");
            }

            var itemFound = contribution.Discs
                .SelectMany(d => d.Items)
                .Any(i => i.Id == decodedItemId);

            if (!itemFound)
            {
                throw new InvalidOwnershipException(itemId!, "DiscItem");
            }
        }

    }

}

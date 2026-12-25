namespace TheDiscDb.Validation.Contribution;

using FluentResults;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.Data.Import;
using TheDiscDb.InputModels;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

public sealed class PartialContributionValidation(
    IDbContextFactory<SqlServerDataContext> factory, IStaticAssetStore assets, IdEncoder encoder) : IContributionValidation
{
    public string DisplayName => "Partial status and disc evidence";

    public async Task<Result> Validate(UserContribution contribution, CancellationToken cancellationToken)
    {
        try
        {
            contribution.GetPartialDeclaration();
            if (contribution.PartialAction != PartialStateAction.Keep && contribution.IsExistingRelease)
                return Result.Fail("Change an existing release's partial status through Suggest Edits.");
            if (contribution.PartialAction == PartialStateAction.Clear)
                return Result.Fail("A new release has no published partial status to remove.");
            await using var database = await factory.CreateDbContextAsync(cancellationToken);
            foreach (var disc in contribution.Discs)
            {
                disc.GetPartialDeclaration();
                if (disc.PartialAction == PartialStateAction.Clear)
                    return Result.Fail("Request removal of a published disc's partial status through Suggest Edits.");
                if (!string.IsNullOrEmpty(disc.ExistingDiscPath))
                {
                    if (disc.PartialAction != PartialStateAction.Keep)
                        return Result.Fail("Reused discs share their existing identification. Change their partial status through Suggest Edits.");
                    continue;
                }
                var contributionKey = encoder.Encode(contribution.Id);
                var discKey = encoder.Encode(disc.Id);
                var hasEvidence = (disc.LogsUploaded && await assets.Exists(ContributionDiscAssets.LogsPath(contributionKey, discKey), cancellationToken))
                    || (disc.ManifestUploaded && await assets.Exists(ContributionDiscAssets.ManifestPath(contributionKey, discKey), cancellationToken));
                if (!hasEvidence) return Result.Fail($"Upload a scan or log for {disc.Name} before submitting.");
                var hasItems = await database.UserContributionDiscItems.AnyAsync(item => item.Disc.Id == disc.Id, cancellationToken);
                if (!hasItems && !disc.IsPartial)
                    return Result.Fail($"Identify at least one title on {disc.Name}, or mark the disc as partial.");
            }
            return Result.Ok();
        }
        catch (ArgumentException exception)
        {
            return Result.Fail(exception.Message);
        }
    }
}

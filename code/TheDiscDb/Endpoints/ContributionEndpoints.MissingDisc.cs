namespace TheDiscDb.Web;

using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.Core.DiscHash;
using TheDiscDb.Data.Import;
using TheDiscDb.Services;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Services.DiscLookup;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

public partial class ContributionEndpoints
{
    private static async Task<IResult> FindMissingDiscMatches(
        string mediaType, string slug, string releaseSlug, string hash,
        IConfiguration configuration, ExistingReleaseContributionService service, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Contributions:ExistingReleaseEnabled"))
            return TypedResults.BadRequest("Missing-disc contributions are not currently available.");
        if (mediaType is not ("movie" or "series") || !DiscLookupQuery.IsValidDiscHash(hash))
            return TypedResults.BadRequest("Select a movie or TV release and a valid disc scan.");
        try
        {
            return TypedResults.Ok(await service.FindMatchesAsync(mediaType, slug, releaseSlug, hash.ToUpperInvariant(), cancellationToken));
        }
        catch (InvalidOperationException exception)
        {
            return TypedResults.BadRequest(exception.Message);
        }
    }

    private async Task<IResult> BeginMissingDisc(
        MissingDiscIntakeRequest request, IConfiguration configuration, ExistingReleaseContributionService service,
        IDbContextFactory<SqlServerDataContext> dbContextFactory, IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager, HttpContext httpContext, IStaticAssetStore assetStore,
        IDiscScanComparisonService comparisonService, ILogger<ContributionEndpoints> logger,
        IWebHostEnvironment environment, IContributionHistoryService history, CancellationToken cancellationToken)
    {
        if (!configuration.GetValue<bool>("Contributions:ExistingReleaseEnabled"))
            return TypedResults.BadRequest("Missing-disc contributions are not currently available.");
        var userId = userManager.GetUserId(httpContext.User);
        if (string.IsNullOrEmpty(userId)) return TypedResults.Unauthorized();
        if (!DiscLookupQuery.IsValidDiscHash(request.DiscHash))
            return TypedResults.BadRequest("The disc hash is invalid.");
        var path = GetPreContributionDraftPath(userId, request.DiscHash.ToUpperInvariant());
        if (!await assetStore.Exists(path, cancellationToken))
            return TypedResults.BadRequest("The saved scan is unavailable. Select the disc folder again.");
        var scan = (await assetStore.Download(path, cancellationToken)).ToObjectFromJson<DiscScanDraft>();
        if (scan == null || scan.CreatedUtc < DateTimeOffset.UtcNow.AddDays(-30) ||
            !string.Equals(scan.DiscHash, request.DiscHash, StringComparison.OrdinalIgnoreCase))
            return TypedResults.BadRequest("The saved scan is invalid or has expired. Select the disc folder again.");
        try
        {
            var intake = await service.CreateScannedAsync(userId, request, scan, cancellationToken);
            var contribution = intake.Contribution;
            var disc = contribution.Discs.Single();
            var contributionId = idEncoder.Encode(contribution.Id);
            var discId = idEncoder.Encode(disc.Id);
            if (intake.Created)
                await history.RecordCreatedAsync(contribution.Id, userId, cancellationToken);
            if (string.IsNullOrEmpty(disc.ExistingDiscPath) && !disc.ManifestUploaded)
            {
                var attachment = await AttachPreContributionDiscScanDraft(contributionId, discId,
                    DiscScanDraft.EncodeHashForRoute(scan.DiscHash), dbContextFactory, idEncoder, userManager,
                    httpContext, assetStore, comparisonService, logger, environment, cancellationToken);
                if (attachment is not Microsoft.AspNetCore.Http.HttpResults.Ok)
                    return attachment;
            }
            return TypedResults.Ok(new MissingDiscIntakeResult(
                $"/contribution/{contributionId}/disc/{discId}/edit?returnUrl=/contribution/{contributionId}/addition"));
        }
        catch (InvalidOperationException exception)
        {
            return TypedResults.BadRequest(exception.Message);
        }
    }
}

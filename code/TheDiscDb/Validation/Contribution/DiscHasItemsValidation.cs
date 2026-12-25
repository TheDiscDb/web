namespace TheDiscDb.Validation.Contribution;

using FluentResults;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Validation.Boxset;
using TheDiscDb.Web.Data;

public sealed class DiscHasItemsValidation(IDbContextFactory<SqlServerDataContext> factory)
    : IContributionValidation, IBoxsetValidation
{
    public string DisplayName => "All Discs Have Items";

    public async Task<Result> Validate(UserContribution contribution, CancellationToken cancellationToken)
    {
        await using var database = await factory.CreateDbContextAsync(cancellationToken);
        var emptyDiscs = new List<string>();
        foreach (var disc in contribution.Discs)
        {
            if (disc.IsPartial && string.IsNullOrEmpty(disc.ExistingDiscPath))
                continue;
            if (!await HasItemsAsync(database, disc.Id, disc.ExistingDiscPath, cancellationToken))
                emptyDiscs.Add(disc.Name);
        }
        return CreateResult(emptyDiscs);
    }

    public async Task<Result> Validate(UserContributionBoxset boxset, CancellationToken cancellationToken)
    {
        await using var database = await factory.CreateDbContextAsync(cancellationToken);
        var emptyDiscs = new List<string>();
        foreach (var member in boxset.Members)
        {
            var sourcePath = string.IsNullOrEmpty(member.ExistingDiscPath)
                ? member.Disc?.ExistingDiscPath
                : member.ExistingDiscPath;
            if (!await HasItemsAsync(database, member.Disc?.Id, sourcePath, cancellationToken))
                emptyDiscs.Add(member.Disc?.Name ?? member.ExistingDiscName ?? "Unnamed disc");
        }
        return CreateResult(emptyDiscs);
    }

    private static async Task<bool> HasItemsAsync(SqlServerDataContext database, int? discId,
        string? sourcePath, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(sourcePath))
            return await database.UserContributionDiscItems.AnyAsync(item => item.Disc.Id == discId, cancellationToken);

        (string MediaType, string ExternalId, string ReleaseSlug, string DiscSlug) source;
        try
        {
            source = UserContributionDisc.ParseDiscPath(sourcePath);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var keyIsIndex = int.TryParse(source.DiscSlug, out var index);
        return await database.ReleaseDiscs.AnyAsync(disc =>
            disc.Release != null &&
            disc.Release.MediaItem != null &&
            disc.Release.MediaItem.Type == source.MediaType &&
            disc.Release.MediaItem.Externalids.Tmdb == source.ExternalId &&
            disc.Release.Slug == source.ReleaseSlug &&
            (disc.Slug == source.DiscSlug ||
                (keyIsIndex && (disc.Slug == null || disc.Slug == "") && disc.Index == index)) &&
            disc.Disc != null && disc.Disc.Titles.Any(title => title.Item != null),
            cancellationToken);
    }

    private static Result CreateResult(List<string> emptyDiscs) => emptyDiscs.Count == 0
        ? Result.Ok()
        : Result.Fail($"Identify at least one item on each disc before submitting. Discs without items: {string.Join(", ", emptyDiscs)}.");
}

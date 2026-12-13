namespace TheDiscDb.Services.Contributions;

using System.Text.Json;
using TheDiscDb.Core.DiscHash;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public sealed class ExistingReleaseContributionService(IDbContextFactory<SqlServerDataContext> contextFactory)
{
    public async Task<Release> ResolveAsync(string mediaType, string slug, string releaseSlug, CancellationToken cancellationToken = default)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var query = database.Releases.AsNoTracking()
            .Include(release => release.MediaItem!).ThenInclude(item => item.Externalids)
            .Include(release => release.Discs).ThenInclude(disc => disc.Disc);

        var release = mediaType switch
        {
            "movie" or "series" => await query.SingleOrDefaultAsync(release =>
                release.Slug == releaseSlug && release.MediaItem != null &&
                release.MediaItem.Slug == slug && release.MediaItem.Type != null &&
                release.MediaItem.Type.ToLower() == mediaType, cancellationToken),
            _ => throw new InvalidOperationException("Unsupported release type.")
        };
        return release ?? throw new InvalidOperationException("The target release no longer exists.");
    }

    public async Task<UserContribution> CreateAsync(string userId, string mediaType, string slug, string releaseSlug,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var release = await ResolveAsync(mediaType, slug, releaseSlug, cancellationToken);
        var contribution = CreateTarget(userId, mediaType, slug, releaseSlug, release);
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync(cancellationToken);
        return contribution;
    }

    private static UserContribution CreateTarget(string userId, string mediaType, string slug, string releaseSlug, Release release)
        => new()
        {
            UserId = userId,
            Created = DateTimeOffset.UtcNow,
            TargetMediaType = mediaType,
            TargetSlug = slug,
            TargetReleaseSlug = releaseSlug,
            TargetDiscSnapshot = JsonSerializer.Serialize(Snapshot(release)),
            MediaType = mediaType,
            ExternalProvider = "TMDB",
            ExternalId = release.MediaItem?.Externalids?.Tmdb ?? string.Empty,
            TitleSlug = slug,
            Title = release.MediaItem?.Title,
            Year = release.MediaItem?.Year.ToString() ?? release.Year.ToString(),
            ReleaseTitle = release.Title ?? string.Empty,
            ReleaseSlug = releaseSlug,
            ReleaseDate = release.ReleaseDate,
            RegionCode = release.RegionCode ?? string.Empty,
            Locale = release.Locale ?? string.Empty,
            Asin = release.Asin ?? string.Empty,
            Upc = release.Upc ?? string.Empty,
            FrontImageUrl = release.ImageUrl ?? string.Empty,
            BackImageUrl = release.BackImageUrl
        };

    public async Task<MissingDiscMatches> FindMatchesAsync(string mediaType, string slug, string releaseSlug,
        string hash, CancellationToken cancellationToken = default)
    {
        var target = await ResolveAsync(mediaType, slug, releaseSlug, cancellationToken);
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var sources = await database.ReleaseDiscs.AsNoTracking()
            .Include(disc => disc.Disc)
            .Include(disc => disc.Release!).ThenInclude(release => release.MediaItem!).ThenInclude(item => item.Externalids)
            .Where(disc => disc.Disc != null && disc.Disc.ContentHash == hash &&
                disc.Release != null && disc.Release.MediaItem != null)
            .ToListAsync(cancellationToken);
        return new MissingDiscMatches(
            target.Discs.Any(disc => string.Equals(disc.ContentHash, hash, StringComparison.OrdinalIgnoreCase)),
            sources.Select(disc =>
            {
                var release = disc.Release!;
                var media = release.MediaItem!;
                var key = string.IsNullOrEmpty(disc.Slug) ? disc.Index.ToString() : disc.Slug;
                return new MissingDiscMatch(release.FullTitle ?? release.Title ?? release.Slug!,
                    media.Title ?? string.Empty,
                    $"/{media.Type}/{media.Slug}/releases/{release.Slug}", disc.Name ?? string.Empty,
                    disc.Format ?? string.Empty,
                    UserContributionDisc.GenerateDiscPath(media.Type!, media.Externalids.Tmdb!, release.Slug!, key));
            }).ToArray());
    }

    public async Task<ScannedContribution> CreateScannedAsync(string userId, MissingDiscIntakeRequest request,
        DiscScanDraft scan, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (request.MediaType is not ("movie" or "series"))
            throw new InvalidOperationException("This flow supports movie and TV releases only.");
        var matches = await FindMatchesAsync(request.MediaType, request.Slug, request.ReleaseSlug, scan.DiscHash, cancellationToken);
        if (matches.AlreadyInRelease)
            throw new InvalidOperationException("This disc is already in this release.");
        var source = matches.Releases.SingleOrDefault(match => match.SourcePath == request.SourcePath);
        if (scan.IsExistingDiscReference && source == null)
            throw new InvalidOperationException("Select the existing disc to reuse.");
        if (request.SourcePath != null && source == null)
            throw new InvalidOperationException("The selected source no longer matches this disc.");

        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await database.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = await database.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, cancellationToken);
            // The serializable range read also makes a retried intake resume its existing draft.
            var existing = await database.UserContributions.Include(item => item.Discs)
                .FirstOrDefaultAsync(item => item.UserId == userId &&
                    item.TargetMediaType == request.MediaType && item.TargetSlug == request.Slug &&
                    item.TargetReleaseSlug == request.ReleaseSlug &&
                    (item.Status == UserContributionStatus.Pending || item.Status == UserContributionStatus.ChangesRequested ||
                     item.Status == UserContributionStatus.Rejected) &&
                    item.Discs.Any(disc => disc.ContentHash == scan.DiscHash), cancellationToken);
            if (existing != null)
            {
                await transaction.CommitAsync(cancellationToken);
                return new ScannedContribution(existing, false);
            }
            var release = await ResolveAsync(request.MediaType, request.Slug, request.ReleaseSlug, cancellationToken);
            if (release.Discs.Any(disc => string.Equals(disc.ContentHash, scan.DiscHash, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("This disc is already in this release.");
            var contribution = CreateTarget(userId, request.MediaType, request.Slug, request.ReleaseSlug, release);
            var sourceSlug = source?.SourcePath.Split('/').Last();
            var publishedSlugs = Snapshot(release).Select(disc => disc.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (sourceSlug != null && publishedSlugs.Contains(sourceSlug))
            {
                var nextIndex = release.Discs.Max(disc => disc.Index) + 1;
                do { sourceSlug = $"disc-{nextIndex++}"; }
                while (publishedSlugs.Contains(sourceSlug));
            }
            contribution.Discs.Add(new UserContributionDisc
            {
                ContentHash = scan.DiscHash,
                GlobalDiscId = scan.GlobalDiscId,
                Fingerprint = scan.Fingerprint,
                Format = scan.Format,
                Name = source?.DiscName ?? string.Empty,
                Slug = sourceSlug ?? string.Empty,
                Index = 1,
                ExistingDiscPath = source?.SourcePath ?? string.Empty,
            });
            foreach (var file in scan.HashFiles)
                contribution.HashItems.Add(new UserContributionDiscHashItem
                {
                    DiscHash = scan.DiscHash, Index = file.Index, Name = file.Name ?? string.Empty,
                    Size = file.Size, CreationTime = file.CreationTime,
                });
            database.UserContributions.Add(contribution);
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new ScannedContribution(contribution, true);
        });
    }

    public sealed record ScannedContribution(UserContribution Contribution, bool Created);

    public async Task ValidateAsync(UserContribution contribution, CancellationToken cancellationToken = default, bool requireComplete = false)
    {
        if (!contribution.IsExistingRelease)
        {
            return;
        }

        if (contribution.BoxsetId != null || string.IsNullOrEmpty(contribution.TargetSlug) ||
            string.IsNullOrEmpty(contribution.TargetReleaseSlug))
        {
            throw new InvalidOperationException("An existing-release contribution cannot be retargeted or added to a new boxset.");
        }

        var release = await ResolveAsync(contribution.TargetMediaType!, contribution.TargetSlug,
            contribution.TargetReleaseSlug, cancellationToken);
        var snapshot = ReadSnapshot(contribution);
        if (!snapshot.SequenceEqual(Snapshot(release)))
        {
            throw new InvalidOperationException("The release's discs changed. Start a new missing-disc contribution against the updated release.");
        }

        var slugs = snapshot.Select(disc => disc.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (contribution.Discs.Count > 1)
            throw new InvalidOperationException("Add one missing disc per contribution. The disc must be appended to the release.");
        if (requireComplete && contribution.Discs.Count == 0)
            throw new InvalidOperationException("Add at least one missing disc before submitting.");
        var hashes = snapshot.Where(disc => !string.IsNullOrEmpty(disc.ContentHash))
            .Select(disc => disc.ContentHash!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var disc in contribution.Discs)
        {
            if (string.IsNullOrWhiteSpace(disc.Slug) || !slugs.Add(disc.Slug))
            {
                throw new InvalidOperationException("Every new disc needs a unique slug that is not already on the release.");
            }
            if (string.IsNullOrWhiteSpace(disc.ContentHash) || !hashes.Add(disc.ContentHash))
            {
                throw new InvalidOperationException("This disc is already included in the release or contribution.");
            }
            if (requireComplete && string.IsNullOrEmpty(disc.ExistingDiscPath))
            {
                if (!disc.LogsUploaded && !disc.ManifestUploaded)
                    throw new InvalidOperationException($"Upload a scan or log for {disc.Name}.");
                await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
                if (!await database.UserContributionDiscItems.AnyAsync(item => item.Disc.Id == disc.Id, cancellationToken))
                    throw new InvalidOperationException($"Identify at least one title on {disc.Name} before submitting.");
            }
            else if (requireComplete && contribution.IsSingleDiscAddition)
            {
                var matches = await FindMatchesAsync(contribution.TargetMediaType!, contribution.TargetSlug,
                    contribution.TargetReleaseSlug, disc.ContentHash, cancellationToken);
                if (!matches.Releases.Any(source => source.SourcePath == disc.ExistingDiscPath))
                    throw new InvalidOperationException("The selected source disc no longer matches this scan. Start a new contribution against the current disc.");
            }
        }
    }

    public static ExistingReleaseDiscSnapshot[] Snapshot(Release release) => release.Discs
        .OrderBy(disc => disc.Index)
        .ThenBy(disc => disc.Slug, StringComparer.Ordinal)
        .Select(disc => new ExistingReleaseDiscSnapshot(string.IsNullOrEmpty(disc.Slug) ? disc.Index.ToString() : disc.Slug, disc.ContentHash, disc.Index))
        .ToArray();

    public static ExistingReleaseDiscSnapshot[] ReadSnapshot(UserContribution contribution)
    {
        try
        {
            var snapshot = JsonSerializer.Deserialize<ExistingReleaseDiscSnapshot[]>(contribution.TargetDiscSnapshot ?? "null")
                ?? throw new InvalidOperationException("The contribution has no release snapshot.");
            if (snapshot.Any(disc => disc is null || string.IsNullOrWhiteSpace(disc.Slug)) ||
                snapshot.Select(disc => disc.Slug).Distinct(StringComparer.OrdinalIgnoreCase).Count() != snapshot.Length)
                throw new InvalidOperationException("The contribution's release snapshot is invalid.");
            return snapshot;
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException("The contribution's release snapshot is invalid.", exception);
        }
    }

    public static string TargetUrl(UserContribution contribution) =>
        $"/{contribution.TargetMediaType}/{Uri.EscapeDataString(contribution.TargetSlug!)}/releases/{Uri.EscapeDataString(contribution.TargetReleaseSlug!)}";
}

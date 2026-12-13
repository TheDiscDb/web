namespace TheDiscDb.Data.Import.Pipeline
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using Microsoft.AspNetCore.Identity;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.DependencyInjection;
    using TheDiscDb.Core.DiscHash;
    using TheDiscDb.InputModels;
    using TheDiscDb.Web.Data;

    public class DatabaseImportMiddleware : IMiddleware, IAsyncDisposable
    {
        private readonly IDbContextFactory<SqlServerDataContext> dbFactory;
        private SqlServerDataContext dbContext;
        private readonly IItemHandler<MediaItem> mediaItemHandler;
        private readonly IItemHandler<Boxset> boxsetItemHandler;
        private readonly IItemHandler<Disc> discItemHandler;
        // UserManager<T> is scoped; this singleton resolves it per-use via a short-lived scope.
        private readonly IServiceScopeFactory scopeFactory;

        public DatabaseImportMiddleware(IDbContextFactory<SqlServerDataContext> dbFactory, IItemHandler<MediaItem> mediaItemHandler, IItemHandler<Boxset> boxsetItemHandler, IItemHandler<Disc> discItemHandler, IServiceScopeFactory scopeFactory)
        {
            this.dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
            this.mediaItemHandler = mediaItemHandler ?? throw new ArgumentNullException(nameof(mediaItemHandler));
            this.boxsetItemHandler = boxsetItemHandler ?? throw new ArgumentNullException(nameof(boxsetItemHandler));
            this.discItemHandler = discItemHandler ?? throw new ArgumentNullException(nameof(discItemHandler));
            this.scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        }

        public Func<ImportItem, CancellationToken, Task> Next { get; set; } = (_, _) => Task.CompletedTask;

        private SqlServerDataContext GetDbContext()
        {
            if (this.dbContext == null)
            {
                this.dbContext = this.dbFactory.CreateDbContext();
            }

            return this.dbContext;
        }

        public async ValueTask DisposeAsync()
        {
            this.dbContext?.Dispose();
        }

        public async Task Process(ImportItem item, CancellationToken cancellationToken)
        {
            // The middleware (and therefore this DbContext) is a singleton reused across
            // every pipeline Run/ProcessItem call. Without resetting the change tracker,
            // entities loaded for a previous item stay tracked and collide with entities
            // materialized for the next item (e.g. a shared MediaItemGroup throws an
            // identity conflict during DetectChanges).
            this.GetDbContext().ChangeTracker.Clear();

            if (item.ExistingReleaseAddition != null)
            {
                await this.ImportExistingReleaseAddition(item, item.ExistingReleaseAddition, cancellationToken);
                await this.Next(item, cancellationToken);
                return;
            }

            if (item.ReleaseScope != null)
            {
                await this.ImportNewRelease(item, item.ReleaseScope, cancellationToken);
                await this.Next(item, cancellationToken);
                return;
            }

            if (item.MediaItem != null)
            {
                var canonicalByHashAndFormat = new Dictionary<string, Disc>(StringComparer.OrdinalIgnoreCase);
                foreach (var release in item.MediaItem.Releases)
                {
                    await this.CanonicalizeReleaseDiscs(release.Discs, canonicalByHashAndFormat, cancellationToken);
                }

                var fromDatabase = await this.GetDbContext().MediaItems
                            .Include(i => i.Externalids)
                            .Include(i => i.MediaItemGroups)
                            .ThenInclude(i => i.Group)
                            .Include(i => i.Releases)
                            .ThenInclude(r => r.Discs)
                            .ThenInclude(d => d.Disc)
                            .ThenInclude(d => d.Titles)
                            .ThenInclude(t => t.Item)
                            .Include(i => i.Releases) // repeat the path for release => disc => title to also include tracks
                            .ThenInclude(r => r.Discs)
                            .ThenInclude(d => d.Disc)
                            .ThenInclude(d => d.Titles)
                            .ThenInclude(t => t.Tracks)
                            .Include(i => i.MediaItemGroups)
                            .ThenInclude(m => m.Group)
                            .Include(i => i.Releases)
                            .ThenInclude(r => r.Contributors)
                            .Include(i => i.Releases)
                            .ThenInclude(r => r.ReleaseGroups)
                            .ThenInclude(rg => rg.Group)
                            .AsSplitQuery()
                            .FirstOrDefaultAsync(s => s.Type == item.MediaItem.Type && s.Slug == item.MediaItem.Slug);

                if (fromDatabase != null)
                {
                    this.mediaItemHandler.TryUpdate(fromDatabase, item.MediaItem);
                    foreach (var release in fromDatabase.Releases)
                    {
                        await this.CanonicalizeReleaseDiscs(release.Discs, canonicalByHashAndFormat, cancellationToken);
                    }
                    await HandleContributorsOnUpdate(fromDatabase, item.MediaItem, cancellationToken);
                    item.MediaItem = fromDatabase; // allows changes made in other middleware to be tracked by the DB
                }
                else
                {
                    if (item.MediaItem.DateAdded == default)
                    {
                        item.MediaItem.DateAdded = DateTime.UtcNow;
                    }
                    await this.HandleContributorsOnAdd(item.MediaItem, cancellationToken);
                    this.GetDbContext().MediaItems.Add(item.MediaItem);
                }

                await this.NormalizeReleaseDiscGlobalIds(
                    item.MediaItem.Releases.SelectMany(release => release.Discs),
                    cancellationToken);
                await this.NormalizeReleaseDiscFingerprint(
                    item.MediaItem.Releases.SelectMany(release => release.Discs),
                    cancellationToken);
                await this.SaveChangesAsync();
            }
            else if (item.Boxset != null)
            {
                var canonicalByHashAndFormat = new Dictionary<string, Disc>(StringComparer.OrdinalIgnoreCase);
                if (item.Boxset.Release != null)
                {
                    await this.CanonicalizeReleaseDiscs(item.Boxset.Release.Discs, canonicalByHashAndFormat, cancellationToken);
                }

                var fromDatabase = await this.GetDbContext().BoxSets
                    .Include(i => i.Release)
                    .ThenInclude(r => r!.Discs)
                    .ThenInclude(d => d.Disc)
                    .ThenInclude(d => d.Titles)
                    .ThenInclude(t => t.Item)
                    .AsSplitQuery()
                    .FirstOrDefaultAsync(s => s.Slug == item.Boxset.Slug);

                if (fromDatabase != null)
                {
                    this.boxsetItemHandler.TryUpdate(fromDatabase, item.Boxset);
                    if (fromDatabase.Release != null)
                    {
                        await this.CanonicalizeReleaseDiscs(fromDatabase.Release.Discs, canonicalByHashAndFormat, cancellationToken);
                    }
                    item.Boxset = fromDatabase;
                }
                else
                {
                    if (item.Boxset.Release != null)
                    {
                        if (item.Boxset.Release.DateAdded == default)
                        {
                            item.Boxset.Release.DateAdded = DateTime.UtcNow;
                        }
                    }
                    this.GetDbContext().BoxSets.Add(item.Boxset);
                }

                if (item.Boxset.Release != null)
                {
                    await this.NormalizeReleaseDiscGlobalIds(
                        item.Boxset.Release.Discs,
                        cancellationToken);
                    await this.NormalizeReleaseDiscFingerprint(
                        item.Boxset.Release.Discs,
                        cancellationToken);
                }

                await this.SaveChangesAsync();
            }

            await this.Next(item, cancellationToken);
        }

        private async Task ImportExistingReleaseAddition(ImportItem item, ExistingReleaseAddition addition, CancellationToken cancellationToken)
        {
            if (addition.MediaType is not ("movie" or "series"))
            {
                throw new InvalidOperationException("Missing-disc imports support movie and TV releases only.");
            }
            var incoming = item.MediaItem?.Releases.Single()
                ?? throw new InvalidOperationException("An existing-release import requires exactly one release.");
            var database = this.GetDbContext();
            await database.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                database.ChangeTracker.Clear();
                await using var transaction = database.Database.IsRelational()
                    ? await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
                    : null;
                if (await database.EditSuggestionChanges.AnyAsync(change => change.AppliedAt != null && change.SyncedToFilesAt == null, cancellationToken))
                {
                    throw new InvalidOperationException("Sync approved edits to files before importing missing discs.");
                }
                var query = database.Releases
                    .Include(release => release.Contributors)
                    .Include(release => release.MediaItem).ThenInclude(parent => parent!.Externalids)
                    .Include(release => release.Discs).ThenInclude(disc => disc.Disc).ThenInclude(disc => disc!.Titles).ThenInclude(title => title.Item)
                    .Include(release => release.Discs).ThenInclude(disc => disc.Disc).ThenInclude(disc => disc!.Titles).ThenInclude(title => title.Tracks)
                    .AsSplitQuery();
                var stored = await query.SingleOrDefaultAsync(release => release.Slug == addition.ReleaseSlug
                        && release.MediaItem!.Slug == addition.ParentSlug
                        && release.MediaItem.Type.ToLower() == addition.MediaType, cancellationToken);
                if (stored == null || !string.Equals(incoming.Slug, addition.ReleaseSlug, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("The existing release no longer exists or changed identity.");
                }
                var expected = addition.OriginalSnapshot.OrderBy(disc => disc.Index).ToArray();
                var actual = Snapshot(stored.Discs);
                var final = Snapshot(incoming.Discs);
                UserContribution publication = null;
                string marker = $"Missing discs imported.<!-- missing-discs-publication:{addition.PublicationIdentity} -->";
                bool ownsPublication = false;
                if (addition.ContributionId.HasValue && !string.IsNullOrWhiteSpace(addition.PublicationIdentity))
                {
                    publication = await database.UserContributions.SingleAsync(value => value.Id == addition.ContributionId.Value, cancellationToken);
                    if (publication.TargetMediaType != addition.MediaType || publication.TargetSlug != addition.ParentSlug
                        || publication.TargetReleaseSlug != addition.ReleaseSlug)
                    {
                        throw new InvalidOperationException("The publication no longer matches its immutable contribution target.");
                    }
                    ownsPublication = await database.ContributionHistory.AnyAsync(value => value.ContributionId == publication.Id
                        && value.Type == ContributionHistoryType.AdminMessage && value.Description == marker, cancellationToken);
                    bool trusted = publication.Status == UserContributionStatus.ReadyForReview
                        && await database.Users.AnyAsync(user => user.Id == publication.UserId && user.ContributionRank == ContributionRank.Archivist, cancellationToken);
                    if ((publication.Status != UserContributionStatus.Approved && !trusted
                            && !(publication.Status == UserContributionStatus.Imported && ownsPublication))
                        || publication.BoxsetId != null
                        || await database.UserContributionBoxsetMembers.AnyAsync(member => member.Disc != null
                            && member.Disc.UserContribution.Id == publication.Id, cancellationToken))
                    {
                        throw new InvalidOperationException("The contribution is no longer eligible for standalone publication.");
                    }
                }
                if (addition.FinalSnapshot != null && !SameSnapshot(final, addition.FinalSnapshot))
                {
                    throw new InvalidOperationException("The generated files or a referenced source changed after publication preflight.");
                }
                var newDiscs = incoming.Discs.Where(disc => !expected.Any(old => string.Equals(old.Slug, DiscKey(disc), StringComparison.OrdinalIgnoreCase))).ToArray();
                if (expected.Select(disc => disc.Slug).Distinct(StringComparer.OrdinalIgnoreCase).Count() != expected.Length
                    || final.Select(disc => disc.Slug).Distinct(StringComparer.OrdinalIgnoreCase).Count() != final.Length
                    || !expected.Select(disc => disc.Slug).SequenceEqual(
                        final.Where(disc => expected.Any(old => string.Equals(old.Slug, disc.Slug, StringComparison.OrdinalIgnoreCase))).Select(disc => disc.Slug), StringComparer.OrdinalIgnoreCase)
                    || expected.Any(old => !final.Any(disc => string.Equals(old.Slug, disc.Slug, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(old.ContentHash, disc.ContentHash, StringComparison.OrdinalIgnoreCase))))
                {
                    throw new InvalidOperationException("An existing-release addition may not remove, reorder, or replace published discs.");
                }
                if (!SameSnapshot(actual, expected) && !(addition.AllowReplay && ownsPublication && SameSnapshot(actual, final)))
                {
                    throw new InvalidOperationException("Another import changed this release. Refresh the contribution before publishing.");
                }
                if (!SameSnapshot(actual, final))
                {
                    foreach (var old in stored.Discs)
                    {
                        string key = DiscKey(old);
                        var placement = final.Single(disc => string.Equals(disc.Slug, key, StringComparison.OrdinalIgnoreCase));
                        old.Slug = key;
                        old.Index = placement.Index;
                    }
                    foreach (var disc in newDiscs)
                    {
                        if (disc.Disc == null || string.IsNullOrWhiteSpace(disc.Slug)
                            || string.IsNullOrWhiteSpace(disc.ContentHash) || string.IsNullOrWhiteSpace(disc.Format)
                            || stored.Discs.Any(old => string.Equals(old.ContentHash, disc.ContentHash, StringComparison.OrdinalIgnoreCase)
                                && string.Equals(old.Format, disc.Format, StringComparison.OrdinalIgnoreCase)))
                        {
                            throw new InvalidOperationException("A new disc is invalid or duplicates existing release content.");
                        }
                        var canonical = await database.Discs.FirstOrDefaultAsync(value => value.ContentHash == disc.ContentHash && value.Format == disc.Format, cancellationToken);
                        if (canonical != null)
                        {
                            // Adding a link must never replay stale source files over shared canonical content.
                            disc.Disc = canonical;
                        }
                        stored.Discs.Add(disc);
                    }
                    foreach (var contributor in incoming.Contributors)
                    {
                        if (!stored.Contributors.Any(value => string.Equals(value.Name, contributor.Name, StringComparison.OrdinalIgnoreCase)
                            && string.Equals(value.Source, contributor.Source, StringComparison.OrdinalIgnoreCase)))
                        {
                            var existing = await database.Contributors.FirstOrDefaultAsync(value =>
                                value.Name == contributor.Name && value.Source == contributor.Source, cancellationToken);
                            stored.Contributors.Add(existing ?? contributor);
                        }
                    }
                    await this.NormalizeReleaseDiscGlobalIds(newDiscs, cancellationToken);
                    await this.NormalizeReleaseDiscFingerprint(newDiscs, cancellationToken);
                    if (publication != null && !ownsPublication)
                    {
                        database.ContributionHistory.Add(new ContributionHistory
                        {
                            ContributionId = publication.Id,
                            UserId = publication.UserId,
                            TimeStamp = DateTimeOffset.UtcNow,
                            Type = ContributionHistoryType.AdminMessage,
                            Description = marker
                        });
                    }
                    await database.SaveChangesAsync(cancellationToken);
                }
                if (transaction != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
                item.ReleaseScope = null;
                await database.Entry(stored.MediaItem!).Collection(parent => parent.Releases).Query()
                    .Include(release => release.Discs).ThenInclude(disc => disc.Disc).ThenInclude(disc => disc!.Titles).ThenInclude(title => title.Item)
                    .Include(release => release.Discs).ThenInclude(disc => disc.Disc).ThenInclude(disc => disc!.Titles).ThenInclude(title => title.Tracks)
                    .LoadAsync(cancellationToken);
                await database.Entry(stored.MediaItem!).Collection(parent => parent.MediaItemGroups).Query().Include(link => link.Group).LoadAsync(cancellationToken);
                item.MediaItem = stored.MediaItem!;
            });
        }

        private static string DiscKey(ReleaseDisc disc) => string.IsNullOrEmpty(disc.Slug)
            ? disc.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : disc.Slug;

        private static ExistingReleaseDiscSnapshot[] Snapshot(IEnumerable<ReleaseDisc> discs) => discs.OrderBy(disc => disc.Index)
            .Select(disc => new ExistingReleaseDiscSnapshot(DiscKey(disc), disc.ContentHash, disc.Index)).ToArray();

        private static bool SameSnapshot(IReadOnlyList<ExistingReleaseDiscSnapshot> left, IReadOnlyList<ExistingReleaseDiscSnapshot> right)
            => left.Count == right.Count && left.Zip(right).All(pair => pair.First.Index == pair.Second.Index
                && string.Equals(pair.First.Slug, pair.Second.Slug, StringComparison.OrdinalIgnoreCase)
                && string.Equals(pair.First.ContentHash, pair.Second.ContentHash, StringComparison.OrdinalIgnoreCase));

        private async Task ImportNewRelease(ImportItem item, ReleaseImportScope scope, CancellationToken cancellationToken)
        {
            var incoming = item.MediaItem ?? throw new InvalidOperationException("A scoped import requires a media item.");
            var release = incoming.Releases.Single();
            var database = this.GetDbContext();
            var parent = await database.MediaItems
                .Include(value => value.Externalids)
                .Include(value => value.MediaItemGroups).ThenInclude(link => link.Group)
                .AsSplitQuery()
                .SingleAsync(value => value.Id == scope.MediaItemId, cancellationToken);
            if (!string.Equals(parent.Slug, incoming.Slug, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(parent.Type, incoming.Type, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(release.Slug, scope.ReleaseSlug, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The scoped release no longer matches its parent identity.");
            }

            if (await database.Releases.AnyAsync(
                value => value.MediaItem!.Id == parent.Id && value.Slug == scope.ReleaseSlug, cancellationToken))
            {
                throw new InvalidOperationException($"Release '{scope.ReleaseSlug}' was imported concurrently. Run the import again to update it.");
            }

            var storedDates = await database.Releases
                .Where(value => value.MediaItem!.Id == parent.Id)
                .Select(value => value.ReleaseDate)
                .ToListAsync(cancellationToken);
            var latestStoredDate = storedDates.DefaultIfEmpty().Max();
            if (latestStoredDate > incoming.LatestReleaseDate)
            {
                incoming.LatestReleaseDate = latestStoredDate;
            }

            scope.OriginalParentGroups.UnionWith(parent.MediaItemGroups
                .Where(link => !string.IsNullOrWhiteSpace(link.Group?.Name))
                .Select(link => link.Group!.Name!));
            await this.CanonicalizeReleaseDiscs(
                release.Discs, new Dictionary<string, Disc>(StringComparer.OrdinalIgnoreCase), cancellationToken, scope);
            this.mediaItemHandler.TryUpdate(parent, incoming);
            await this.HandleContributorsOnUpdate(parent, incoming, cancellationToken);
            item.MediaItem = parent;
            await this.NormalizeReleaseDiscGlobalIds(release.Discs, cancellationToken);
            await this.NormalizeReleaseDiscFingerprint(release.Discs, cancellationToken);
            await this.SaveChangesAsync();
        }

        private async Task CanonicalizeReleaseDiscs(ICollection<ReleaseDisc> releaseDiscs, Dictionary<string, Disc> canonicalByHashAndFormat, CancellationToken cancellationToken, ReleaseImportScope? scope = null)
        {
            var seenSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenIndexes = new HashSet<int>();

            foreach (var releaseDisc in releaseDiscs)
            {
                if (releaseDisc?.Disc == null)
                {
                    continue;
                }

                if (releaseDisc.Index <= 0 || !seenIndexes.Add(releaseDisc.Index))
                {
                    var nextIndex = 1;
                    while (seenIndexes.Contains(nextIndex))
                    {
                        nextIndex++;
                    }

                    releaseDisc.Index = nextIndex;
                    seenIndexes.Add(nextIndex);
                }

                if (!string.IsNullOrWhiteSpace(releaseDisc.Slug))
                {
                    var normalizedSlug = releaseDisc.Slug.Trim();
                    if (!seenSlugs.Add(normalizedSlug))
                    {
                        // IX_ReleaseDiscs_ReleaseId_Slug is unique (filtered). Keep the first
                        // occurrence and null out duplicates so import can proceed.
                        releaseDisc.Slug = null;
                    }
                    else
                    {
                        releaseDisc.Slug = normalizedSlug;
                    }
                }

                var inputDisc = releaseDisc.Disc;
                var normalizedFormat = inputDisc.Format?.Trim();
                var normalizedContentHash = inputDisc.ContentHash?.Trim();
                if (string.IsNullOrWhiteSpace(normalizedFormat) || string.IsNullOrWhiteSpace(normalizedContentHash))
                {
                    continue;
                }

                inputDisc.Format = normalizedFormat;
                inputDisc.ContentHash = normalizedContentHash;
                var key = $"{normalizedFormat}|{normalizedContentHash}";

                if (canonicalByHashAndFormat.TryGetValue(key, out var canonicalFromBatch))
                {
                    releaseDisc.Disc = canonicalFromBatch;
                    continue;
                }

                var canonicalFromLocal = this.GetDbContext().Discs.Local.FirstOrDefault(d =>
                    !ReferenceEquals(d, inputDisc) &&
                    !string.IsNullOrWhiteSpace(d.Format) &&
                    !string.IsNullOrWhiteSpace(d.ContentHash) &&
                    string.Equals(d.Format, normalizedFormat, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(d.ContentHash, normalizedContentHash, StringComparison.OrdinalIgnoreCase));

                if (canonicalFromLocal != null)
                {
                    this.UpdateCanonicalDisc(canonicalFromLocal, inputDisc, scope);
                    releaseDisc.Disc = canonicalFromLocal;
                    canonicalByHashAndFormat[key] = canonicalFromLocal;
                    continue;
                }

                var canonicalFromDb = await this.GetDbContext().Discs
                    .Include(d => d.Titles)
                    .ThenInclude(t => t.Item)
                    .ThenInclude(i => i.Chapters)
                    .Include(d => d.Titles)
                    .ThenInclude(t => t.Tracks)
                    .Where(
                        d => d.Format != null &&
                             d.ContentHash != null &&
                             d.ContentHash == normalizedContentHash &&
                             d.Format == normalizedFormat)
                    .FirstOrDefaultAsync(cancellationToken);

                if (canonicalFromDb != null)
                {
                    this.UpdateCanonicalDisc(canonicalFromDb, inputDisc, scope);
                    releaseDisc.Disc = canonicalFromDb;
                    canonicalByHashAndFormat[key] = canonicalFromDb;
                    continue;
                }

                canonicalByHashAndFormat[key] = inputDisc;
            }
        }

        private void UpdateCanonicalDisc(Disc canonical, Disc incoming, ReleaseImportScope? scope)
        {
            var originalTitles = scope == null ? null : canonical.Titles
                .Where(title => title.Id != 0)
                .ToDictionary(title => title.Id, title => new TitleSearchState(title.Item?.Title, title.Item?.Type));
            this.discItemHandler.TryUpdate(canonical, incoming);
            if (originalTitles != null)
            {
                foreach (var original in originalTitles)
                {
                    var updated = canonical.Titles.FirstOrDefault(title => title.Id == original.Key);
                    if (original.Value != new TitleSearchState(updated?.Item?.Title, updated?.Item?.Type))
                    {
                        scope!.ChangedTitleIds.Add(original.Key);
                    }
                }
            }
        }

        private sealed record TitleSearchState(string? Title, string? Type);

        private async Task NormalizeReleaseDiscGlobalIds(
            IEnumerable<ReleaseDisc> releaseDiscs,
            CancellationToken cancellationToken)
        {
            var claimedIds = new Dictionary<string, ReleaseDisc>(StringComparer.OrdinalIgnoreCase);

            foreach (var releaseDisc in releaseDiscs)
            {
                if (releaseDisc.Disc == null || string.IsNullOrWhiteSpace(releaseDisc.GlobalDiscId))
                {
                    continue;
                }

                string globalDiscId = releaseDisc.GlobalDiscId.Trim();
                releaseDisc.GlobalDiscId = globalDiscId;

                if (claimedIds.TryGetValue(globalDiscId, out var claimed))
                {
                    ResolveDuplicateGlobalDiscId(releaseDisc, claimed, globalDiscId);
                    continue;
                }

                var existing = await this.GetDbContext().ReleaseDiscs
                    .AsNoTracking()
                    .Include(item => item.Disc)
                    .FirstOrDefaultAsync(
                        item => item.GlobalDiscId == globalDiscId &&
                            item.Id != releaseDisc.Id,
                        cancellationToken);
                if (existing != null)
                {
                    ResolveDuplicateGlobalDiscId(releaseDisc, existing, globalDiscId);
                    continue;
                }

                claimedIds.Add(globalDiscId, releaseDisc);
            }
        }

        private static void ResolveDuplicateGlobalDiscId(
            ReleaseDisc releaseDisc,
            ReleaseDisc existing,
            string globalDiscId)
        {
            if (!RepresentsSameCanonicalDisc(releaseDisc, existing))
            {
                throw new InvalidOperationException(
                    $"Global Disc ID '{globalDiscId}' is already assigned to a different canonical disc. " +
                    $"Incoming: {DescribeReleaseDisc(releaseDisc)}. Existing: {DescribeReleaseDisc(existing)}.");
            }

            // Multi-title physical discs create one release link per member title. Keep the
            // pressing ID on the first link; siblings resolve it through EffectiveGlobalDiscId.
            releaseDisc.GlobalDiscId = null;
        }

        private static string DescribeReleaseDisc(ReleaseDisc releaseDisc)
        {
            return $"release disc {releaseDisc.Index} ('{releaseDisc.Name ?? string.Empty}', slug '{releaseDisc.Slug ?? string.Empty}'), " +
                $"format '{releaseDisc.Disc?.Format ?? string.Empty}', content hash '{releaseDisc.Disc?.ContentHash ?? string.Empty}'";
        }

        private async Task NormalizeReleaseDiscFingerprint(
            IEnumerable<ReleaseDisc> releaseDiscs,
            CancellationToken cancellationToken)
        {
            var claimedValues = new Dictionary<string, ReleaseDisc>(StringComparer.Ordinal);

            foreach (var releaseDisc in releaseDiscs)
            {
                if (releaseDisc.Disc == null || string.IsNullOrWhiteSpace(releaseDisc.Fingerprint))
                {
                    continue;
                }

                string fingerprint = releaseDisc.Fingerprint.Trim().ToLowerInvariant();
                if (!DiscFingerprint.IsValidFingerprint(fingerprint))
                {
                    throw new InvalidOperationException(
                        $"Fingerprint '{releaseDisc.Fingerprint}' is not a valid Matrix256 v1 fingerprint.");
                }

                releaseDisc.Fingerprint = fingerprint;
                if (claimedValues.TryGetValue(fingerprint, out var claimed))
                {
                    ResolveDuplicateFingerprint(releaseDisc, claimed, fingerprint);
                    continue;
                }

                var existing = await this.GetDbContext().ReleaseDiscs
                    .AsNoTracking()
                    .Include(item => item.Disc)
                    .FirstOrDefaultAsync(
                        item => item.Fingerprint == fingerprint && item.Id != releaseDisc.Id,
                        cancellationToken);
                if (existing is not null)
                {
                    ResolveDuplicateFingerprint(releaseDisc, existing, fingerprint);
                    continue;
                }

                claimedValues.Add(fingerprint, releaseDisc);
            }
        }

        private static void ResolveDuplicateFingerprint(
            ReleaseDisc releaseDisc,
            ReleaseDisc existing,
            string fingerprint)
        {
            if (!RepresentsSameCanonicalDisc(releaseDisc, existing))
            {
                throw new InvalidOperationException(
                    $"Fingerprint '{fingerprint}' is already assigned to a different canonical disc.");
            }

            releaseDisc.Fingerprint = null;
        }

        private static bool RepresentsSameCanonicalDisc(ReleaseDisc left, ReleaseDisc right)
        {
            if (left.DiscId != 0 && right.DiscId != 0)
            {
                return left.DiscId == right.DiscId;
            }

            return left.Disc != null &&
                right.Disc != null &&
                string.Equals(left.Disc.Format?.Trim(), right.Disc.Format?.Trim(), StringComparison.OrdinalIgnoreCase) &&
                string.Equals(left.Disc.ContentHash?.Trim(), right.Disc.ContentHash?.Trim(), StringComparison.OrdinalIgnoreCase);
        }


        private async Task SaveChangesAsync()
        {
            try
            {
                await this.GetDbContext().SaveChangesAsync();
            }
            catch
            {
                // Detach pending entities so they don't pollute subsequent items.
                // After a failed SaveChanges, Added/Modified entities remain in the
                // change tracker. If the next item shares an entity (e.g. same
                // contributor), EF would try to insert duplicates.
                this.GetDbContext().ChangeTracker.Clear();
                throw;
            }
        }

        private async Task HandleContributorsOnUpdate(MediaItem fromDatabase, MediaItem newItem, CancellationToken cancellationToken)
        {
            // Track contributors seen across releases to avoid duplicate inserts
            // (handles both within-release and cross-release duplicates)
            var seenContributors = new Dictionary<string, Contributor>(StringComparer.OrdinalIgnoreCase);

            // this is called after the releases have been cleaned up for updates, so we can assume the releases match
            foreach (var fromDatabaseRelease in fromDatabase.Releases)
            {
                var newRelease = newItem.Releases.FirstOrDefault(r => r.Slug == fromDatabaseRelease.Slug);
                if (newRelease != null)
                {
                    var resolvedContributors = new List<Contributor>();
                    foreach (var contributor in newRelease.Contributors)
                    {
                        if (contributor.Name == null)
                        {
                            continue;
                        }

                        // Already resolved this contributor name — reuse the same entity
                        if (seenContributors.TryGetValue(contributor.Name, out var seen))
                        {
                            resolvedContributors.Add(seen);
                            continue;
                        }

                        var databaseContributor = fromDatabaseRelease.Contributors
                            .FirstOrDefault(c => c.Name == contributor.Name);

                        if (databaseContributor == null || databaseContributor.Id == 0)
                        {
                            // Not in this release or pending add — check globally
                            var existingContributor = await this.GetDbContext().Contributors
                                .FirstOrDefaultAsync(c => c.Name == contributor.Name, cancellationToken);
                            if (existingContributor != null)
                            {
                                seenContributors[contributor.Name] = existingContributor;
                                resolvedContributors.Add(existingContributor);
                            }
                            else
                            {
                                using var scope = this.scopeFactory.CreateScope();
                                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TheDiscDbUser>>();
                                var user = await userManager.FindByNameAsync(contributor.Name);
                                if (user != null)
                                {
                                    contributor.UserId = user.Id;
                                }
                                seenContributors[contributor.Name] = contributor;
                                resolvedContributors.Add(contributor);
                            }
                        }
                        else
                        {
                            // Tracked database contributor — reuse it
                            seenContributors[databaseContributor.Name] = databaseContributor;
                            resolvedContributors.Add(databaseContributor);
                        }
                    }

                    // Rebuild the collection on the database entity with resolved, deduplicated entities
                    fromDatabaseRelease.Contributors.Clear();
                    foreach (var contributor in resolvedContributors)
                    {
                        fromDatabaseRelease.Contributors.Add(contributor);
                    }
                }
            }
        }

        private async Task HandleContributorsOnAdd(MediaItem mediaItem, CancellationToken cancellationToken)
        {
            // Track contributors seen across releases to avoid duplicate inserts
            // (handles both within-release and cross-release duplicates)
            var seenContributors = new Dictionary<string, Contributor>(StringComparer.OrdinalIgnoreCase);

            foreach (var release in mediaItem.Releases)
            {
                var resolvedContributors = new List<Contributor>();
                foreach (var contributor in release.Contributors)
                {
                    if (contributor.Name == null)
                    {
                        continue;
                    }

                    // Already resolved this contributor name — reuse the same entity
                    if (seenContributors.TryGetValue(contributor.Name, out var seen))
                    {
                        resolvedContributors.Add(seen);
                        continue;
                    }

                    var existingContributor = await this.GetDbContext().Contributors
                        .FirstOrDefaultAsync(c => c.Name == contributor.Name, cancellationToken);
                    if (existingContributor != null)
                    {
                        seenContributors[contributor.Name] = existingContributor;
                        resolvedContributors.Add(existingContributor);
                    }
                    else
                    {
                        using var scope = this.scopeFactory.CreateScope();
                        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<TheDiscDbUser>>();
                        var user = await userManager.FindByNameAsync(contributor.Name);
                        if (user != null)
                        {
                            contributor.UserId = user.Id;
                        }
                        seenContributors[contributor.Name] = contributor;
                        resolvedContributors.Add(contributor);
                    }
                }

                // Rebuild the collection with resolved, deduplicated entities
                release.Contributors.Clear();
                foreach (var contributor in resolvedContributors)
                {
                    release.Contributors.Add(contributor);
                }
            }
        }
    }
}
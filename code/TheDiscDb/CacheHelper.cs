using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb;

public class CacheHelper : IDisposable, TheDiscDb.Services.EditSuggestions.IEditSuggestionCacheInvalidator
{
    public void ClearDetails() => this.detailCache.Clear();
    private const long DefaultDetailCacheSizeLimit = 128L * 1024 * 1024;
    private const int EstimatedEntityOverhead = 256;
    private const int GraphOverheadMultiplier = 2;
    private static readonly TimeSpan DetailCacheExpiration = TimeSpan.FromHours(12);

    private readonly IDbContextFactory<SqlServerDataContext> context;
    private readonly IMemoryCache cache;
    private readonly MemoryCache detailCache;
    private readonly long detailCacheSizeLimit;

    public CacheHelper(IDbContextFactory<SqlServerDataContext> context, IMemoryCache cache)
        : this(context, cache, DefaultDetailCacheSizeLimit)
    {
    }

    internal CacheHelper(IDbContextFactory<SqlServerDataContext> context, IMemoryCache cache, long detailCacheSizeLimit)
    {
        this.context = context ?? throw new ArgumentNullException(nameof(context));
        this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
        if (detailCacheSizeLimit <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(detailCacheSizeLimit));
        }

        this.detailCacheSizeLimit = detailCacheSizeLimit;
        this.detailCache = new MemoryCache(new MemoryCacheOptions { SizeLimit = detailCacheSizeLimit });
    }

    public async Task<Boxset?> GetBoxsetAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(slug))
        {
            return null;
        }

        string normalizedSlug = slug.ToLowerInvariant();
        string cacheKey = $"Boxset|{normalizedSlug}";
        return await this.GetOrCreateDetailAsync(cacheKey, cancellationToken, async context =>
        {
            return await context.BoxSets
            .Include("Release")
            .Include("Release.Discs")
            .Include("Release.Discs.Disc")
            .Include("Release.Discs.Disc.Titles")
            .Include("Release.Discs.Disc.Titles.Item")
            .Include("Release.Discs.Disc.Titles.Item.Chapters")
            .Include("Release.Discs.Disc.Titles.Tracks")
            .AsSplitQuery()
            .FirstOrDefaultAsync(i => i.Slug == slug, cancellationToken);
        });
    }

    public async Task<MediaItem?> GetMediaItemDetail(string type, string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(slug))
        {
            return null;
        }

        string normalizedType = type.ToLowerInvariant();
        string normalizedSlug = slug.ToLowerInvariant();
        string cacheKey = $"MediaItemDetail|{normalizedType}|{normalizedSlug}";

        return await this.GetOrCreateDetailAsync(cacheKey, cancellationToken, async context =>
        {
            return await context.MediaItems
                .Include(i => i.Releases.OrderBy(r => r.ReleaseDate))
                .Include("Releases.Discs")
                .Include("Releases.Discs.Disc")
                .Include("Releases.Discs.Disc.Titles")
                .Include("Releases.Discs.Disc.Titles.Item")
                .Include("Releases.Discs.Disc.Titles.Item.Chapters")
                .Include("Releases.Discs.Disc.Titles.Tracks")
                .Include("Releases.Contributors")
                .Include("Releases.ReleaseGroups")
                .Include("Releases.ReleaseGroups.Group")
                .Include("MediaItemGroups")
                .Include("MediaItemGroups.Group")
                .AsSplitQuery()
                .FirstOrDefaultAsync(i => i.Type == type && i.Slug == normalizedSlug, cancellationToken);
        });
    }

    private async Task<T?> GetOrCreateDetailAsync<T>(
        string cacheKey,
        CancellationToken cancellationToken,
        Func<SqlServerDataContext, Task<T?>> load)
        where T : class
    {
        if (this.detailCache.TryGetValue(cacheKey, out T? cached))
        {
            return cached;
        }

        await using var context = await this.context.CreateDbContextAsync(cancellationToken);
        var value = await load(context);
        if (value is null)
        {
            return null;
        }

        long estimatedSize = EstimateTrackedGraphSize(context);
        if (estimatedSize <= this.detailCacheSizeLimit)
        {
            this.detailCache.Set(
                cacheKey,
                value,
                new MemoryCacheEntryOptions()
                    .SetSize(estimatedSize)
                    .SetAbsoluteExpiration(DetailCacheExpiration));
        }

        return value;
    }

    private static long EstimateTrackedGraphSize(DbContext context)
    {
        long estimatedSize = 0;
        foreach (var entity in context.ChangeTracker.Entries())
        {
            estimatedSize += EstimatedEntityOverhead;
            foreach (var property in entity.Properties)
            {
                estimatedSize += property.CurrentValue switch
                {
                    string value => 24L + value.Length * sizeof(char),
                    byte[] value => 24L + value.LongLength,
                    _ => 16,
                };
            }
        }

        // Account for navigation collections and object-graph overhead not represented by scalar properties.
        return Math.Max(1024, estimatedSize * GraphOverheadMultiplier);
    }

    public void Dispose() => this.detailCache.Dispose();

    public async Task<IReadOnlyList<DateTimeOffset>> GetContributionDatesAsync(CancellationToken cancellationToken = default)
    {
        const string cacheKey = "ContributionStats|DateAdded";

        var dates = await this.cache.GetOrCreateAsync<List<DateTimeOffset>>(cacheKey, async entry =>
        {
            await using var context = await this.context.CreateDbContextAsync(cancellationToken);
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);

            return await context.Releases
                .AsNoTracking()
                .Select(release => release.DateAdded)
                .ToListAsync(cancellationToken);
        });

        return dates ?? [];
    }

    public async Task<Title?> GetDiscTitleAsync(int discId, string sourceFile, CancellationToken cancellationToken = default)
    {
        // Title pages and edit snapshots must reflect approved changes, not the
        // long-lived release cache.
        await using var database = await this.context.CreateDbContextAsync(cancellationToken);
        return await database.Set<Title>()
            .Include(t => t.Tracks)
            .Include(t => t.Item!).ThenInclude(i => i.Chapters)
            .AsSplitQuery()
            .FirstOrDefaultAsync(t => t.Disc != null && t.Disc.Id == discId
                && t.SourceFile != null && t.SourceFile.ToLower() == sourceFile.ToLower(), cancellationToken);
    }
}
namespace TheDiscDb.Web.Sitemap;

using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public class SitemapGenerator
{
    private readonly IDbContextFactory<SqlServerDataContext> dbFactory;

    public SitemapGenerator(IDbContextFactory<SqlServerDataContext> dbFactory)
    {
        this.dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
    }

    // Grouped by category (rather than one flat set) so SitemapMiddleware can emit one
    // child sitemap per category and keep each comfortably under Google's 50,000-URL
    // per-sitemap limit. Discs and titles are split into their own categories because,
    // combined, they already approach that limit for the larger media types.
    public async Task<IReadOnlyDictionary<string, IReadOnlyList<SitemapNode>>> BuildByCategory(string siteBase, CancellationToken cancellationToken = default)
    {
        var buckets = SitemapCategories.All.ToDictionary(c => c, c => new HashSet<SitemapNode>());

        await using (var dbContext = await this.dbFactory.CreateDbContextAsync(cancellationToken))
        {
            await this.GenerateMediaItemUrls(siteBase, dbContext, buckets, cancellationToken);
            await this.GenerateBoxsetUrls(siteBase, dbContext, buckets[SitemapCategories.Boxsets], cancellationToken);
            await this.GenerateLeaderboardUrls(siteBase, dbContext, buckets[SitemapCategories.Leaderboard], cancellationToken);
        }

        return buckets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<SitemapNode>)kv.Value.ToList());
    }

    public async Task<IEnumerable<SitemapNode>> BuildGroupsMap(string siteBase, CancellationToken cancellationToken = default)
    {
        var nodes = new HashSet<SitemapNode>();

        await using (var dbContext = await this.dbFactory.CreateDbContextAsync(cancellationToken))
        {
            await this.GenerateGroupUrls(siteBase, dbContext, nodes, cancellationToken);
        }

        return nodes;
    }

    private async Task GenerateLeaderboardUrls(string siteBase, SqlServerDataContext dbContext, ICollection<SitemapNode> results, CancellationToken cancellationToken)
    {
        results.Add(CreateSitemapNode(siteBase, "/leaderboard", SitemapFrequency.Weekly, priority: 0.7));

        var contributors = await dbContext.Contributors
            .AsNoTracking()
            .Where(c => c.Releases.Any())
            .Select(c => c.Name)
            .ToListAsync(cancellationToken);

        foreach (var name in contributors)
        {
            if (!string.IsNullOrEmpty(name))
            {
                string relativeUrl = $"/contributedBy/{Uri.EscapeDataString(name)}";
                results.Add(CreateSitemapNode(siteBase, relativeUrl, SitemapFrequency.Weekly, priority: 0.5));
            }
        }
    }

    private async Task GenerateGroupUrls(string siteBase, SqlServerDataContext dbContext, ICollection<SitemapNode> results, CancellationToken cancellationToken)
    {
        var groups = dbContext.Groups.AsNoTracking().Select(group => group.Slug).AsAsyncEnumerable();
        await foreach (var slug in groups.WithCancellation(cancellationToken))
        {
            string relativeUrl = $"/g/{slug}";
            results.Add(CreateSitemapNode(siteBase, relativeUrl));
        }
    }

    private async Task GenerateMediaItemUrls(string siteBase, SqlServerDataContext dbContext, IReadOnlyDictionary<string, HashSet<SitemapNode>> buckets, CancellationToken cancellationToken)
    {
        var mediaItems = dbContext.MediaItems
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => new { item.Type, item.Slug })
            .AsAsyncEnumerable();

        await foreach (var item in mediaItems.WithCancellation(cancellationToken))
        {
            var bucket = GetMediaBucket(buckets, item.Type, SitemapCategories.Movies, SitemapCategories.Series);
            bucket.Add(CreateSitemapNode(siteBase, $"/{item.Type}/{item.Slug}", priority: 1));
        }

        var releases = dbContext.Releases.AsNoTracking()
            .Where(release => release.MediaItem != null)
            .OrderBy(release => release.MediaItem!.Id).ThenBy(release => release.Id)
            .Select(release => new { release.MediaItem!.Type, MediaSlug = release.MediaItem.Slug, ReleaseSlug = release.Slug })
            .AsAsyncEnumerable();
        await foreach (var release in releases.WithCancellation(cancellationToken))
        {
            var bucket = GetMediaBucket(buckets, release.Type, SitemapCategories.MoviesReleases, SitemapCategories.SeriesReleases);
            bucket.Add(CreateSitemapNode(siteBase, $"/{release.Type}/{release.MediaSlug}/releases/{release.ReleaseSlug}"));
        }

        var mediaDiscs = dbContext.ReleaseDiscs.AsNoTracking()
            .Where(disc => disc.Release != null && disc.Release.MediaItem != null);
        var discs = mediaDiscs
            .OrderBy(disc => disc.Release!.MediaItem!.Id).ThenBy(disc => disc.ReleaseId).ThenBy(disc => disc.Id)
            .Select(disc => new { disc.Release!.MediaItem!.Type, MediaSlug = disc.Release.MediaItem.Slug, ReleaseSlug = disc.Release.Slug, disc.Slug, disc.Index })
            .AsAsyncEnumerable();
        await foreach (var disc in discs.WithCancellation(cancellationToken))
        {
            var bucket = GetMediaBucket(buckets, disc.Type, SitemapCategories.MoviesDiscs, SitemapCategories.SeriesDiscs);
            bucket.Add(CreateSitemapNode(siteBase, $"/{disc.Type}/{disc.MediaSlug}/releases/{disc.ReleaseSlug}/discs/{DiscExtensions.SlugOrIndex(disc.Slug, disc.Index)}"));
        }

        var titles = mediaDiscs.Where(disc => disc.Disc != null)
            .SelectMany(disc => disc.Disc!.Titles.Where(title => title.Item != null), (disc, title) => new
            {
                MediaId = disc.Release!.MediaItem!.Id,
                disc.ReleaseId,
                DiscId = disc.Id,
                TitleId = title.Id,
                disc.Release.MediaItem.Type,
                MediaSlug = disc.Release.MediaItem.Slug,
                ReleaseSlug = disc.Release.Slug,
                disc.Slug,
                disc.Index,
                title.SourceFile,
            })
            .OrderBy(title => title.MediaId).ThenBy(title => title.ReleaseId).ThenBy(title => title.DiscId).ThenBy(title => title.TitleId)
            .Select(title => new { title.Type, title.MediaSlug, title.ReleaseSlug, title.Slug, title.Index, title.SourceFile })
            .AsAsyncEnumerable();
        await foreach (var title in titles.WithCancellation(cancellationToken))
        {
            var bucket = GetMediaBucket(buckets, title.Type, SitemapCategories.MoviesTitles, SitemapCategories.SeriesTitles);
            bucket.Add(CreateSitemapNode(siteBase, $"/{title.Type}/{title.MediaSlug}/releases/{title.ReleaseSlug}/discs/{DiscExtensions.SlugOrIndex(title.Slug, title.Index)}/{GetTitleUrl(title.SourceFile)}"));
        }
    }

    private async Task GenerateBoxsetUrls(string siteBase, SqlServerDataContext dbContext, ICollection<SitemapNode> results, CancellationToken cancellationToken)
    {
        var boxsets = dbContext.BoxSets
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => item.Slug)
            .AsAsyncEnumerable();

        await foreach (var slug in boxsets.WithCancellation(cancellationToken))
        {
            results.Add(CreateSitemapNode(siteBase, $"/boxset/{slug}", priority: 1));
        }

        var boxsetDiscs = dbContext.BoxSets.AsNoTracking()
            .Where(item => item.Release != null)
            .SelectMany(item => item.Release!.Discs, (item, disc) => new { BoxsetId = item.Id, BoxsetSlug = item.Slug, ReleaseSlug = item.Release!.Slug, Disc = disc });
        var discs = boxsetDiscs.OrderBy(item => item.BoxsetId).ThenBy(item => item.Disc.Id)
            .Select(item => new { item.BoxsetSlug, item.ReleaseSlug, item.Disc.Slug, item.Disc.Index })
            .AsAsyncEnumerable();
        await foreach (var disc in discs.WithCancellation(cancellationToken))
        {
            results.Add(CreateSitemapNode(siteBase, $"/boxset/{disc.BoxsetSlug}/releases/{disc.ReleaseSlug}/discs/{DiscExtensions.SlugOrIndex(disc.Slug, disc.Index)}"));
        }

        var titles = boxsetDiscs.Where(item => item.Disc.Disc != null)
            .SelectMany(item => item.Disc.Disc!.Titles.Where(title => title.Item != null), (item, title) => new
            {
                item.BoxsetId,
                DiscId = item.Disc.Id,
                TitleId = title.Id,
                item.BoxsetSlug,
                item.ReleaseSlug,
                item.Disc.Slug,
                item.Disc.Index,
                title.SourceFile,
            })
            .OrderBy(title => title.BoxsetId).ThenBy(title => title.DiscId).ThenBy(title => title.TitleId)
            .Select(title => new { title.BoxsetSlug, title.ReleaseSlug, title.Slug, title.Index, title.SourceFile })
            .AsAsyncEnumerable();
        await foreach (var title in titles.WithCancellation(cancellationToken))
        {
            results.Add(CreateSitemapNode(siteBase, $"/boxset/{title.BoxsetSlug}/releases/{title.ReleaseSlug}/discs/{DiscExtensions.SlugOrIndex(title.Slug, title.Index)}/{GetTitleUrl(title.SourceFile)}"));
        }
    }

    private static HashSet<SitemapNode> GetMediaBucket(IReadOnlyDictionary<string, HashSet<SitemapNode>> buckets, string? type, string moviesCategory, string seriesCategory)
    {
        // Unknown media types retain the existing movie-category fallback.
        return buckets[string.Equals(type, "Series", StringComparison.OrdinalIgnoreCase) ? seriesCategory : moviesCategory];
    }

    private static string GetTitleUrl(string? sourceFile)
    {
        if (string.IsNullOrEmpty(sourceFile))
        {
            return "";
        }

        return sourceFile.Replace(".", "/").Replace("(", "[").Replace(")", "]");
    }

    private static SitemapNode CreateSitemapNode(string siteBase, string relativeUrl, SitemapFrequency? frequency = null, double? priority = null, DateTime? lastModified = null)
    {
        return new SitemapNode
        {
            Url = (siteBase + relativeUrl).ToLower(),
            Frequency = frequency,
            Priority = priority,
            LastModified = lastModified
        };
    }

}

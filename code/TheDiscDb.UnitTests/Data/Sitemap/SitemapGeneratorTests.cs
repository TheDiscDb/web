namespace TheDiscDb.UnitTests.Data.Sitemap;

using Microsoft.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;
using TheDiscDb.Web.Sitemap;

/// <summary>
/// Verifies that SitemapGenerator.BuildByCategory routes URLs into the expected
/// per-category buckets (movie vs. series, and disc pages vs. title/episode pages),
/// since the whole point of the category split is to keep each child sitemap file
/// well under Google's 50,000-URL limit.
/// </summary>
public class SitemapGeneratorTests
{
    private const string SiteBase = "https://example.com";

    private class TestDbContextFactory(string dbName) : IDbContextFactory<SqlServerDataContext>
    {
        public SqlServerDataContext CreateDbContext()
        {
            var options = new DbContextOptionsBuilder<SqlServerDataContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .Options;
            return new SqlServerDataContext(options);
        }
    }

    private static SitemapGenerator CreateGenerator(out SqlServerDataContext seedDb)
    {
        var dbName = Guid.NewGuid().ToString();
        var factory = new TestDbContextFactory(dbName);
        seedDb = factory.CreateDbContext();
        return new SitemapGenerator(factory);
    }

    private static MediaItem SeedMediaItem(SqlServerDataContext db, string type, string slug)
    {
        var itemRef = new DiscItemReference
        {
            Title = "Feature",
            Type = "movie",
        };

        var title = new Title
        {
            Index = 0,
            SourceFile = "00001.mpls",
            Item = itemRef,
        };

        var disc = new Disc
        {
            Slug = "disc-one",
            Index = 0,
            Name = "Disc One",
            Format = "Blu-ray",
        };
        disc.Titles.Add(title);

        var releaseDisc = new ReleaseDisc
        {
            Slug = "disc-one",
            Index = 0,
            Name = "Disc One",
            Disc = disc,
        };

        var mediaItem = new MediaItem
        {
            Slug = slug,
            Title = slug,
            Type = type,
            Year = 2020,
        };

        var release = new Release
        {
            Slug = "release-one",
            Title = "Release One",
            RegionCode = "US",
            Locale = "en-US",
            Year = 2020,
            MediaItem = mediaItem,
        };
        release.Discs.Add(releaseDisc);
        mediaItem.Releases.Add(release);

        db.Add(mediaItem);
        db.SaveChanges();

        return mediaItem;
    }

    [Test]
    public async Task BuildByCategory_MovieItem_RoutesToMovieBucketsOnly()
    {
        var generator = CreateGenerator(out var db);
        SeedMediaItem(db, "Movie", "the-movie");

        var categories = await generator.BuildByCategory(SiteBase);

        await Assert.That(categories[SitemapCategories.Movies].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.MoviesReleases].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.MoviesDiscs].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.MoviesTitles].Count).IsEqualTo(1);

        await Assert.That(categories[SitemapCategories.Series].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.SeriesReleases].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.SeriesDiscs].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.SeriesTitles].Count).IsEqualTo(0);

        await Assert.That(categories[SitemapCategories.Movies].Single().Url).Contains("/movie/the-movie");
    }

    [Test]
    public async Task BuildByCategory_SeriesItem_RoutesToSeriesBucketsOnly()
    {
        var generator = CreateGenerator(out var db);
        SeedMediaItem(db, "Series", "the-series");

        var categories = await generator.BuildByCategory(SiteBase);

        await Assert.That(categories[SitemapCategories.Series].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.SeriesReleases].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.SeriesDiscs].Count).IsEqualTo(1);
        await Assert.That(categories[SitemapCategories.SeriesTitles].Count).IsEqualTo(1);

        await Assert.That(categories[SitemapCategories.Movies].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.MoviesReleases].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.MoviesDiscs].Count).IsEqualTo(0);
        await Assert.That(categories[SitemapCategories.MoviesTitles].Count).IsEqualTo(0);

        await Assert.That(categories[SitemapCategories.Series].Single().Url).Contains("/series/the-series");
    }

    [Test]
    public async Task BuildByCategory_DiscAndTitleUrls_AreInSeparateBuckets()
    {
        var generator = CreateGenerator(out var db);
        SeedMediaItem(db, "Movie", "the-movie");

        var categories = await generator.BuildByCategory(SiteBase);

        var discUrl = categories[SitemapCategories.MoviesDiscs].Single().Url;
        var titleUrl = categories[SitemapCategories.MoviesTitles].Single().Url;

        await Assert.That(discUrl).Contains("/discs/disc-one");
        await Assert.That(titleUrl).Contains("/discs/disc-one/");
        await Assert.That(titleUrl.Length > discUrl.Length).IsTrue();
    }

    [Test]
    public async Task BuildByCategory_AllCategories_ArePresentEvenWhenEmpty()
    {
        var generator = CreateGenerator(out _);

        var categories = await generator.BuildByCategory(SiteBase);

        foreach (var category in SitemapCategories.All)
        {
            await Assert.That(categories.ContainsKey(category)).IsTrue();

            // "leaderboard" always includes the static /leaderboard page itself, even with
            // no contributors, so it's never empty.
            if (category == SitemapCategories.Leaderboard)
            {
                await Assert.That(categories[category].Count).IsEqualTo(1);
            }
            else
            {
                await Assert.That(categories[category]).IsEmpty();
            }
        }
    }

        [Test]
        public async Task BuildByCategory_ProjectsOnlyUrlFields_AndPreservesSharedDiscUrls()
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var recorder = new QueryRecorder();
            var options = new DbContextOptionsBuilder<SqlServerDataContext>()
                .UseSqlite(connection).AddInterceptors(recorder).Options;
            var factory = new RelationalDbContextFactory(options);
            await using (var db = factory.CreateDbContext())
            {
                // SQL Server-only types on unrelated tables need SQLite equivalents.
                await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript()
                    .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
                var movie = SeedMediaItem(db, "Movie", "The-Movie");
                var firstRelease = movie.Releases.Single();
                var firstDisc = firstRelease.Discs.Single();
                firstDisc.Slug = null;
                firstDisc.Index = 7;
                var canonical = firstDisc.Disc!;
                canonical.Titles.Add(new Title
                {
                    SourceFile = "00002(1).MPLS",
                    Item = new DiscItemReference { Title = "Extra" },
                });
                canonical.Titles.Add(new Title { Item = new DiscItemReference { Title = "Empty source" } });
                canonical.Titles.Add(new Title { SourceFile = "ignored.mpls", Comment = new string('x', 10_000) });
                movie.Releases.Add(new Release
                {
                    Slug = "Release-Two",
                    Discs = new List<ReleaseDisc> { new() { Slug = "Shared", Disc = canonical } },
                });
                db.BoxSets.Add(new Boxset
                {
                    Slug = "Box-Set",
                    Release = new Release
                    {
                        Slug = "Box-Release",
                        Discs = new List<ReleaseDisc> { new() { Index = 0, Slug = "", Disc = canonical } },
                    },
                });
                SeedMediaItem(db, "Series", "The-Series");
                db.MediaItems.Add(new MediaItem { Type = "Other", Slug = "Empty-Parent" });
                var contributor = new Contributor { Name = "Name & Space" };
                contributor.Releases.Add(firstRelease);
                db.Contributors.Add(contributor);
                await db.SaveChangesAsync();
            }
            recorder.Commands.Clear();
            recorder.MaximumTrackedEntities = 0;

            var generator = new SitemapGenerator(factory);
            var categories = await generator.BuildByCategory(SiteBase);
            var movieTitles = categories[SitemapCategories.MoviesTitles].Select(node => node.Url).ToArray();
            await Assert.That(movieTitles.Length).IsEqualTo(6);
            foreach (var discPath in new[] { "release-one/discs/7", "release-two/discs/shared" })
            {
                var prefix = $"{SiteBase}/movie/the-movie/releases/{discPath}/";
                await Assert.That(movieTitles).Contains(prefix + "00001/mpls");
                await Assert.That(movieTitles).Contains(prefix + "00002[1]/mpls");
                await Assert.That(movieTitles).Contains(prefix);
            }
            await Assert.That(categories[SitemapCategories.Movies].Count).IsEqualTo(2);
            await Assert.That(categories[SitemapCategories.SeriesTitles].Single().Url)
                .IsEqualTo($"{SiteBase}/series/the-series/releases/release-one/discs/disc-one/00001/mpls");
            var boxsetUrls = categories[SitemapCategories.Boxsets].Select(node => node.Url).ToArray();
            await Assert.That(boxsetUrls.Length).IsEqualTo(5);
            await Assert.That(boxsetUrls).Contains($"{SiteBase}/boxset/box-set");
            await Assert.That(boxsetUrls).Contains($"{SiteBase}/boxset/box-set/releases/box-release/discs/0/00002[1]/mpls");
            await Assert.That(categories[SitemapCategories.Leaderboard].Select(node => node.Url).ToArray())
                .Contains($"{SiteBase}/contributedby/name%20%26%20space");
            await Assert.That(recorder.Commands.Count).IsEqualTo(8);
            await Assert.That(recorder.MaximumTrackedEntities).IsEqualTo(0);
            var sql = string.Join("\n", recorder.Commands);
            await Assert.That(sql).DoesNotContain("\"Comment\"");
            await Assert.That(sql).DoesNotContain("\"Format\"");
            await Assert.That(sql).DoesNotContain("\"Duration\"");
            await Assert.That(sql).DoesNotContain("\"Chapters\"");
            await Assert.That(sql).DoesNotContain("\"Tracks\"");

            recorder.Commands.Clear();
            await generator.BuildGroupsMap(SiteBase);
            await Assert.That(recorder.Commands.Count).IsEqualTo(1);
            await Assert.That(recorder.Commands.Single()).Contains("\"Slug\"");
        }

        private sealed class RelationalDbContextFactory(DbContextOptions<SqlServerDataContext> options) : IDbContextFactory<SqlServerDataContext>
        {
            public SqlServerDataContext CreateDbContext() => new(options);
        }

        private sealed class QueryRecorder : DbCommandInterceptor
        {
            public List<string> Commands { get; } = new();
            public int MaximumTrackedEntities { get; set; }

            private void Record(DbCommand command, CommandEventData eventData)
            {
                Commands.Add(command.CommandText);
                MaximumTrackedEntities = Math.Max(MaximumTrackedEntities, eventData.Context!.ChangeTracker.Entries().Count());
            }

            public override InterceptionResult<DbDataReader> ReaderExecuting(
                DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
            {
                Record(command, eventData);
                return result;
            }

            public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
                DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
                CancellationToken cancellationToken = default)
            {
                Record(command, eventData);
                return ValueTask.FromResult(result);
            }
        }
}

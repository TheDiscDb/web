using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using HotChocolate;
using HotChocolate.Data;
using HotChocolate.Execution;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using TheDiscDb.Data.GraphQL;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.GraphQL;

public class ReleaseDiscProjectionTypeInterceptorTests
{
    [Test]
    public async Task MetadataOnly_BatchesSharedDiscsWithoutLoadingDetails_AndRefreshesBetweenRequests()
    {
        await using var fixture = await Fixture.CreateAsync();
        const string query = "{ discs(order: { index: ASC }) { index format contentHash } }";

        using var first = JsonDocument.Parse(await fixture.ExecuteAsync(query));
        var discs = first.RootElement.GetProperty("data").GetProperty("discs");
        await Assert.That(discs.GetArrayLength()).IsEqualTo(3);
        await Assert.That(discs[0].GetProperty("format").GetString()).IsEqualTo("Blu-ray");
        await Assert.That(discs[1].GetProperty("contentHash").GetString()).IsEqualTo("first-hash");
        await Assert.That(discs[2].GetProperty("contentHash").GetString()).IsEqualTo("second-hash");

        var commands = fixture.Commands.ToArray();
        await Assert.That(commands.Length).IsEqualTo(2);
        await Assert.That(commands.Count(c => c.Contains("FROM \"Discs\""))).IsEqualTo(1);
        await Assert.That(string.Join("\n", commands)).DoesNotContain("\"Titles\"");
        await Assert.That(string.Join("\n", commands)).DoesNotContain("\"Chapters\"");
        await Assert.That(string.Join("\n", commands)).DoesNotContain("\"Tracks\"");

        await using (var db = fixture.Provider.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContext())
        {
            var disc = await db.Discs.SingleAsync(d => d.ContentHash == "first-hash");
            disc.Format = "DVD";
            await db.SaveChangesAsync();
        }
        fixture.Commands.Clear();

        using var second = JsonDocument.Parse(await fixture.ExecuteAsync(query));
        var updated = second.RootElement.GetProperty("data").GetProperty("discs");
        await Assert.That(updated[0].GetProperty("format").GetString()).IsEqualTo("DVD");
        await Assert.That(updated[1].GetProperty("format").GetString()).IsEqualTo("DVD");
        await Assert.That(fixture.Commands.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Details_BatchAcrossSharedDiscsAndAliases_PreserveFilteringSortingAndNestedFields()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var result = JsonDocument.Parse(await fixture.ExecuteAsync("""
            {
              discs(order: { index: ASC }) {
                format
                contentHash
                feature: titles(where: { index: { eq: 1 } }, order: { index: DESC }) {
                  index
                  sourceFile
                  item {
                    title
                    chapters(order: { index: ASC }) { index title startSeconds }
                  }
                  tracks(order: { index: ASC }) { index type }
                  disc { titles(where: { index: { eq: 2 } }) { index } }
                }
                allTitles: titles(order: { index: DESC }) { index }
              }
            }
            """));

        var discs = result.RootElement.GetProperty("data").GetProperty("discs");
        foreach (var disc in discs.EnumerateArray())
        {
            await Assert.That(disc.GetProperty("format").GetString()).IsEqualTo("Blu-ray");
            var feature = disc.GetProperty("feature");
            await Assert.That(feature.GetArrayLength()).IsEqualTo(1);
            await Assert.That(feature[0].GetProperty("index").GetInt32()).IsEqualTo(1);
            var chapters = feature[0].GetProperty("item").GetProperty("chapters");
            await Assert.That(chapters.GetArrayLength()).IsEqualTo(2);
            await Assert.That(chapters[0].GetProperty("index").GetInt32()).IsEqualTo(1);
            await Assert.That(chapters[1].GetProperty("startSeconds").GetDouble()).IsEqualTo(10);
            var tracks = feature[0].GetProperty("tracks");
            await Assert.That(tracks.GetArrayLength()).IsEqualTo(2);
            await Assert.That(tracks[0].GetProperty("index").GetInt32()).IsEqualTo(0);
            await Assert.That(tracks[1].GetProperty("index").GetInt32()).IsEqualTo(1);
            var nestedTitles = feature[0].GetProperty("disc").GetProperty("titles");
            await Assert.That(nestedTitles.GetArrayLength()).IsEqualTo(1);
            await Assert.That(nestedTitles[0].GetProperty("index").GetInt32()).IsEqualTo(2);
            var allTitles = disc.GetProperty("allTitles");
            await Assert.That(allTitles.GetArrayLength()).IsEqualTo(2);
            await Assert.That(allTitles[0].GetProperty("index").GetInt32()).IsEqualTo(2);
            await Assert.That(allTitles[1].GetProperty("index").GetInt32()).IsEqualTo(1);
        }
        await Assert.That(discs[0].GetProperty("feature")[0].GetProperty("sourceFile").GetString())
            .IsEqualTo("first-hash.mkv");
        await Assert.That(discs[1].GetProperty("feature")[0].GetProperty("sourceFile").GetString())
            .IsEqualTo("first-hash.mkv");
        await Assert.That(discs[2].GetProperty("feature")[0].GetProperty("sourceFile").GetString())
            .IsEqualTo("second-hash.mkv");

        var commands = fixture.Commands.ToArray();
        await Assert.That(commands.Length).IsEqualTo(6);
        await Assert.That(commands.Count(c => c.Contains("\"Chapters\""))).IsEqualTo(1);
        await Assert.That(commands.Count(c => c.Contains("\"Tracks\""))).IsEqualTo(1);
        await Assert.That(commands.Any(c => c.Contains("\"Chapters\"") && c.Contains("\"Tracks\""))).IsFalse();
    }

    [Test]
    public async Task MissingCanonicalDisc_PreservesNullMetadataAndEmptyTitles()
    {
        await using var fixture = await Fixture.CreateAsync();
        using var result = JsonDocument.Parse(await fixture.ExecuteAsync("""
            {
              missingDisc { format contentHash titles { index } }
              unlinkedDisc { format contentHash titles { index } }
            }
            """));

        var data = result.RootElement.GetProperty("data");
        foreach (var field in new[] { "missingDisc", "unlinkedDisc" })
        {
            var disc = data.GetProperty(field);
            await Assert.That(disc.GetProperty("format").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(disc.GetProperty("contentHash").ValueKind).IsEqualTo(JsonValueKind.Null);
            await Assert.That(disc.GetProperty("titles").GetArrayLength()).IsEqualTo(0);
        }
    }

    public class ProjectionQuery
    {
        [UseProjection]
        [UseSorting]
        public IQueryable<ReleaseDisc> GetDiscs(SqlServerDataContext db) => db.ReleaseDiscs;

        public ReleaseDisc GetMissingDisc() => new() { DiscId = int.MaxValue };
        public ReleaseDisc GetUnlinkedDisc() => new();
    }

    private sealed class CommandRecorder : DbCommandInterceptor
    {
        public ConcurrentQueue<string> Commands { get; } = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Enqueue(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    private sealed record Fixture(
        SqliteConnection Connection,
        ServiceProvider Provider,
        IRequestExecutor Executor,
        ConcurrentQueue<string> Commands) : IAsyncDisposable
    {
        public static async Task<Fixture> CreateAsync()
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var recorder = new CommandRecorder();
            var services = new ServiceCollection();
            services.AddDbContextFactory<SqlServerDataContext>(options =>
                options.UseSqlite(connection).AddInterceptors(recorder));
            services.AddGraphQLServer()
                .ModifyCostOptions(o => o.EnforceCostLimits = false)
                .AddFiltering()
                .AddSorting()
                .AddProjections()
                .RegisterDbContextFactory<SqlServerDataContext>()
                .TryAddTypeInterceptor<ReleaseDiscProjectionTypeInterceptor>()
                .AddDataLoader<ReleaseDiscMetadataDataLoader>()
                .AddDataLoader<ReleaseDiscDetailsDataLoader>()
                .AddQueryType<ProjectionQuery>();
            var provider = services.BuildServiceProvider();
            await using (var db = provider.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContext())
            {
                // The production model has SQL Server-only column types on unrelated tables.
                var schema = db.Database.GenerateCreateScript()
                    .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal);
                await db.Database.ExecuteSqlRawAsync(schema);
                var first = CreateDisc("first-hash");
                var second = CreateDisc("second-hash");
                var media = new MediaItem { Title = "Example", Type = "Movie", Slug = "example" };
                var release = new Release { Title = "Example release", Slug = "example-release", MediaItem = media };
                release.Discs.Add(new ReleaseDisc { Index = 1, Disc = first });
                release.Discs.Add(new ReleaseDisc { Index = 2, Disc = first });
                release.Discs.Add(new ReleaseDisc { Index = 3, Disc = second });
                db.Releases.Add(release);
                await db.SaveChangesAsync();
            }
            var executor = await provider.GetRequiredService<IRequestExecutorResolver>().GetRequestExecutorAsync();
            recorder.Commands.Clear();
            return new Fixture(connection, provider, executor, recorder.Commands);
        }

        private static Disc CreateDisc(string hash)
        {
            var disc = new Disc { Format = "Blu-ray", ContentHash = hash };
            var item = new DiscItemReference { Title = "Feature", Type = "MainMovie" };
            item.Chapters.Add(new Chapter { Index = 2, Title = "Second chapter", StartSeconds = 10 });
            item.Chapters.Add(new Chapter { Index = 1, Title = "First chapter", StartSeconds = 0 });
            disc.Titles.Add(new Title
            {
                Index = 1,
                SourceFile = $"{hash}.mkv",
                Item = item,
                Tracks = new List<Track>
                {
                    new() { Index = 1, Type = "Audio" },
                    new() { Index = 0, Type = "Video" },
                },
            });
            disc.Titles.Add(new Title { Index = 2, SourceFile = $"{hash}-extra.mkv" });
            return disc;
        }

        public async Task<string> ExecuteAsync(string query)
        {
            var result = await Executor.ExecuteAsync(query);
            var json = result.ToJson();
            await Assert.That(json).DoesNotContain("\"errors\"");
            return json;
        }

        public async ValueTask DisposeAsync()
        {
            await Provider.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }
}

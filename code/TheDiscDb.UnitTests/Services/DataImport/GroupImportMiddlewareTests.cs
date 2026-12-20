namespace TheDiscDb.UnitTests.Services.DataImport;

using Fantastic.FileSystem;
using StarShort = IMDbApiLib.Models.StarShort;
using TitleData = IMDbApiLib.Models.TitleData;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TheDiscDb.Data.Import;
using TheDiscDb.Data.Import.Pipeline;
using TheDiscDb.ImportModels;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public class GroupImportMiddlewareTests
{
    private const string GroupName = "Criterion Collection";

    [Test]
    public async Task Process_ExistingGroupWithDifferentPunctuation_ReusesSlug()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);
        await using (var seed = factory.CreateDbContext())
        {
            seed.Groups.Add(new Group { Name = "Arthur Rankin Jr.", Slug = "arthur-rankin-jr" });
            await seed.SaveChangesAsync();
        }

        var item = CreateItem(mediaItemId);
        item.Metadata.Groups = [];
        item.TmdbData = new TmdbMetadata { DirectorList = ["Arthur Rankin, Jr."] };
        await CreateMiddleware(factory).Process(item, default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Groups.CountAsync()).IsEqualTo(1);
        var link = await database.MediaItemGroup.Include(mig => mig.Group).SingleAsync();
        await Assert.That(link.Group!.Name).IsEqualTo("Arthur Rankin Jr.");
        await Assert.That(link.Role).IsEqualTo(Roles.Director);
    }

    [Test]
    public async Task Process_PendingGroupWithNameVariants_PreservesRolesWithoutDuplicateLinks()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);
        var item = CreateItem(mediaItemId);
        item.Metadata.Groups = [];
        item.TmdbData = new TmdbMetadata
        {
            DirectorList = ["Arthur Rankin Jr.", "Arthur Rankin, Jr."],
            WriterList = ["Arthur Rankin, Jr."]
        };

        await CreateMiddleware(factory).Process(item, default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Groups.CountAsync()).IsEqualTo(1);
        var links = await database.MediaItemGroup.ToListAsync();
        await Assert.That(links.Count).IsEqualTo(2);
        await Assert.That(links.Count(link => link.Role == Roles.Director && link.IsFeatured)).IsEqualTo(1);
        await Assert.That(links.Count(link => link.Role == Roles.Writer)).IsEqualTo(1);
        await Assert.That(links.Select(link => link.GroupId).Distinct().Count()).IsEqualTo(1);
    }

    [Test]
    public async Task Process_CustomGroupNameVariants_ReimportDoesNotDuplicateLinks()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);
        var item = CreateItem(mediaItemId);
        item.Metadata.Groups = ["Arthur Rankin Jr.", "Arthur Rankin, Jr."];
        await CreateMiddleware(factory).Process(item, default);

        var reimport = CreateItem(mediaItemId);
        reimport.Metadata.Groups = ["Arthur Rankin, Jr."];
        await CreateMiddleware(factory).Process(reimport, default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Groups.CountAsync()).IsEqualTo(1);
        var link = await database.MediaItemGroup.SingleAsync();
        await Assert.That(link.Role).IsEqualTo(Roles.CustomGroup);
    }

    [Test]
    public async Task Process_DifferentImdbIdsWithSameSlug_CreatesDisambiguatedGroup()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);
        await using (var seed = factory.CreateDbContext())
        {
            seed.Groups.Add(new Group { Name = "Arthur Rankin Jr.", Slug = "arthur-rankin-jr", ImdbId = "nm0000001" });
            await seed.SaveChangesAsync();
        }

        var item = CreateItem(mediaItemId);
        item.Metadata.Groups = [];
        item.ImdbData = new TitleData
        {
            ActorList = [],
            Stars = "",
            GenreList = [],
            CompanyList = [],
            WriterList = [],
            DirectorList = [new StarShort { Name = "Arthur Rankin, Jr.", Id = "nm0000002" }]
        };
        var middleware = CreateMiddleware(factory);
        await middleware.Process(item, default);
        await middleware.Process(item, default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Groups.CountAsync()).IsEqualTo(2);
        var link = await database.MediaItemGroup.Include(mig => mig.Group).SingleAsync();
        await Assert.That(link.Group!.ImdbId).IsEqualTo("nm0000002");
        await Assert.That(link.Group.Slug).IsEqualTo("arthur-rankin-jr-nm0000002");
    }

    [Test]
    public async Task Process_ReimportedCustomGroup_AddsSingleCustomGroupLink()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);

        // Separate middleware instances mimic separate import runs with empty in-memory caches.
        await CreateMiddleware(factory).Process(CreateItem(mediaItemId), default);
        await CreateMiddleware(factory).Process(CreateItem(mediaItemId), default);

        await using var database = factory.CreateDbContext();
        var links = await database.MediaItemGroup.Include(mig => mig.Group).ToListAsync();
        await Assert.That(links.Count).IsEqualTo(1);
        await Assert.That(links[0].Role).IsEqualTo(Roles.CustomGroup);
        await Assert.That(links[0].Group!.Name).IsEqualTo(GroupName);
    }

    [Test]
    public async Task Process_CustomGroupWithLegacyGenreLink_DoesNotAddDuplicate()
    {
        using var factory = new SqliteContextFactory();
        int mediaItemId = await SeedMediaItem(factory);
        await using (var seed = factory.CreateDbContext())
        {
            var group = new Group { Name = GroupName, Slug = GroupName.Slugify() };
            seed.Groups.Add(group);
            seed.MediaItemGroup.Add(new MediaItemGroup { Group = group, MediaItemId = mediaItemId, Role = Roles.Genre });
            await seed.SaveChangesAsync();
        }

        await CreateMiddleware(factory).Process(CreateItem(mediaItemId), default);

        await using var database = factory.CreateDbContext();
        var links = await database.MediaItemGroup.ToListAsync();
        await Assert.That(links.Count).IsEqualTo(1);
        await Assert.That(links[0].Role).IsEqualTo(Roles.Genre);
    }

    private static async Task<int> SeedMediaItem(IDbContextFactory<SqlServerDataContext> factory)
    {
        await using var database = factory.CreateDbContext();
        var mediaItem = new MediaItem { Slug = "test-movie", Title = "Test Movie", Type = "Movie", Year = 2026 };
        database.MediaItems.Add(mediaItem);
        await database.SaveChangesAsync();
        return mediaItem.Id;
    }

    private static ImportItem CreateItem(int mediaItemId) => new()
    {
        MediaItem = new MediaItem { Id = mediaItemId, Slug = "test-movie", Title = "Test Movie", Type = "Movie", Year = 2026 },
        Metadata = new MetadataFile { Groups = [GroupName] },
    };

    private static GroupImportMiddleware CreateMiddleware(IDbContextFactory<SqlServerDataContext> factory) =>
        new(factory, new HttpClient(), Options.Create(new DataImporterOptions()), new NullStaticAssetStore(), new PhysicalFileSystem());

    private sealed class SqliteContextFactory : IDbContextFactory<SqlServerDataContext>, IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        private readonly DbContextOptions<SqlServerDataContext> options;

        public SqliteContextFactory()
        {
            this.connection.Open();
            this.options = new DbContextOptionsBuilder<SqlServerDataContext>()
                .UseSqlite(this.connection).Options;
            using var database = CreateDbContext();
            // Unrelated SQL Server-only column types need SQLite equivalents.
            database.Database.ExecuteSqlRaw(database.Database.GenerateCreateScript()
                .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
        }

        public SqlServerDataContext CreateDbContext() => new(this.options);

        public void Dispose() => this.connection.Dispose();
    }
}

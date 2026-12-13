namespace TheDiscDb.UnitTests.Services.DataImport;

using Fantastic.FileSystem;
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
    public async Task Process_ReimportedCustomGroup_AddsSingleCustomGroupLink()
    {
        var factory = new InMemoryContextFactory();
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
        var factory = new InMemoryContextFactory();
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

    private static async Task<int> SeedMediaItem(InMemoryContextFactory factory)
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

    private sealed class InMemoryContextFactory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options =
            new DbContextOptionsBuilder<SqlServerDataContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .Options;

        public SqlServerDataContext CreateDbContext() => new(this.options);
    }
}

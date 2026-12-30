namespace TheDiscDb.UnitTests.Services.DataImport;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.Data.Import.Pipeline;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public class DatabaseImportMiddlewareTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Process_NewRelease_ReusesExistingContributorWithoutPendingDuplicate(bool scoped)
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateSeriesItem(1), default);
        int parentId;
        int contributorId;
        await using (var seed = factory.CreateDbContext())
        {
            var contributor = new Contributor { Name = "PumpKnot" };
            seed.Contributors.Add(contributor);
            await seed.SaveChangesAsync();
            contributorId = contributor.Id;
            parentId = (await seed.MediaItems.SingleAsync()).Id;
        }

        var incoming = CreateSeriesItem(2);
        incoming.MediaItem.Releases.Single().Contributors.Add(new Contributor { Name = "PumpKnot" });
        if (scoped)
        {
            incoming.ReleaseScope = new ReleaseImportScope(
                string.Empty, incoming.MediaItem.Releases.Single().Slug!, parentId);
        }

        await middleware.Process(incoming, default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Contributors.CountAsync()).IsEqualTo(1);
        var release = await database.Releases.Include(value => value.Contributors)
            .SingleAsync(value => value.Slug == "2001-dvd-disc-002");
        await Assert.That(release.Contributors.Single().Id).IsEqualTo(contributorId);
        await Assert.That(await database.Releases.CountAsync()).IsEqualTo(2);
    }

    [Test]
    public async Task Process_ExistingRelease_ReplacesAndClearsContributorLinks()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await using (var seed = factory.CreateDbContext())
        {
            seed.Contributors.AddRange(
                new Contributor { Name = "Original" },
                new Contributor { Name = "PumpKnot" });
            await seed.SaveChangesAsync();
        }
        var original = CreateSeriesItem(1);
        original.MediaItem.Releases.Single().Contributors.Add(new Contributor { Name = "Original" });
        await middleware.Process(original, default);
        var update = CreateSeriesItem(1);
        update.MediaItem.Releases.Single().Contributors.Add(new Contributor { Name = "PumpKnot" });

        await middleware.Process(update, default);

        await using (var database = factory.CreateDbContext())
        {
            var release = await database.Releases.Include(value => value.Contributors).SingleAsync();
            await Assert.That(release.Contributors.Single().Name).IsEqualTo("PumpKnot");
            await Assert.That(await database.Contributors.CountAsync()).IsEqualTo(2);
        }

        await middleware.Process(CreateSeriesItem(1), default);

        await using var check = factory.CreateDbContext();
        var cleared = await check.Releases.Include(value => value.Contributors).SingleAsync();
        await Assert.That(cleared.Contributors.Count).IsEqualTo(0);
        await Assert.That(await check.Contributors.CountAsync()).IsEqualTo(2);
    }

    [Test]
    public async Task Process_PartialDeclarationsRoundTripAndClearWithoutDeletingSharedDisc()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        var original = CreateItem("first-movie", "disc-id", "hash");
        original.MediaItem.Releases.Single().Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing");
        original.MediaItem.Releases.Single().Discs.Single().Disc!.Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified");
        await middleware.Process(original, default);
        var other = CreateItem("second-movie", "disc-id", "hash");
        other.MediaItem.Releases.Single().Discs.Single().Disc!.Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified");
        await middleware.Process(other, default);
        await middleware.Process(CreateItem("first-movie", "disc-id", "hash"), default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.Discs.CountAsync()).IsEqualTo(1);
        await Assert.That((await database.Discs.SingleAsync()).Partial).IsNull();
        await Assert.That((await database.Releases.SingleAsync(release => release.MediaItem!.Slug == "first-movie")).Partial).IsNull();
        await Assert.That(await database.ReleaseDiscs.CountAsync()).IsEqualTo(2);
    }

    [Test]
    public async Task Process_OldFilePreservesApprovedUnpublishedCanonicalDeclaration()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateItem("first-movie", "disc-id", "hash"), default);
        var marker = new DiscPartialDeclaration(DiscPartialReason.LogsOnlyForOthersToComplete, "The uploaded logs still need identification.");
        await using (var database = factory.CreateDbContext())
        {
            (await database.Discs.SingleAsync()).Partial = marker;
            var original = new DiscPartialUpdateDetails("first-movie", null, "shared-release", "disc-1", 1, PartialStateAction.Keep, null, "Blu-ray", "hash");
            database.EditSuggestionChanges.Add(new EditSuggestionChange
            {
                Type = DiscPartialUpdate.Key,
                Status = EditSuggestionChangeStatus.Applied,
                AppliedAt = DateTimeOffset.UtcNow,
                OriginalSnapshotJson = JsonSerializer.Serialize(original, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
                ProposedJson = JsonSerializer.Serialize(original with { Action = PartialStateAction.Set, Partial = marker }, new JsonSerializerOptions(JsonSerializerDefaults.Web))
            });
            await database.SaveChangesAsync();
        }

        await middleware.Process(CreateItem("second-movie", "disc-id", "hash"), default);
        await using var check = factory.CreateDbContext();
        await Assert.That((await check.Discs.SingleAsync()).Partial).IsEqualTo(marker);
        await Assert.That(await check.ReleaseDiscs.CountAsync()).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Process_NormalizedCanonicalIdentityReplaysOneOrderedChainAcrossReferences(bool samePath)
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateItem("first-movie", "disc-id", "hash"), default);
        var first = new DiscPartialDeclaration(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified");
        var final = new DiscPartialDeclaration(DiscPartialReason.Other, "Identify remaining extras");
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var original = new DiscPartialUpdateDetails("first-movie", null, "shared-release", "disc-1", 1,
            PartialStateAction.Keep, null, " BLU-RAY ", " HASH ");
        await using (var database = factory.CreateDbContext())
        {
            (await database.Discs.SingleAsync()).Partial = final;
            database.EditSuggestionChanges.AddRange(
                new EditSuggestionChange
                {
                    Type = DiscPartialUpdate.Key, Status = EditSuggestionChangeStatus.Applied, AppliedAt = DateTimeOffset.UtcNow,
                    OriginalSnapshotJson = JsonSerializer.Serialize(original, json),
                    ProposedJson = JsonSerializer.Serialize(original with { Action = PartialStateAction.Set, Partial = first }, json)
                },
                new EditSuggestionChange
                {
                    Type = DiscPartialUpdate.Key, Status = EditSuggestionChangeStatus.Applied, AppliedAt = DateTimeOffset.UtcNow.AddSeconds(1),
                    OriginalSnapshotJson = JsonSerializer.Serialize(original with { Partial = first, Format = "blu-ray", ContentHash = "hash" }, json),
                    ProposedJson = JsonSerializer.Serialize(original with { Action = PartialStateAction.Set, Partial = final, Format = "blu-ray", ContentHash = "hash" }, json)
                });
            await database.SaveChangesAsync();
        }
        var incoming = CreateItem(samePath ? "first-movie" : "second-movie", "disc-id", " HaSh ");
        incoming.MediaItem.Releases.Single().Discs.Single().Disc!.Format = " bLu-RaY ";

        await middleware.Process(incoming, default);

        await using var verify = factory.CreateDbContext();
        await Assert.That((await verify.Discs.SingleAsync()).Partial).IsEqualTo(final);
        await Assert.That(await verify.ReleaseDiscs.CountAsync()).IsEqualTo(samePath ? 1 : 2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Process_ExistingCanonicalDisc_ImportsChapterStarts(bool hasChapters)
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        var original = CreateItem("test-movie", "disc-id", "disc-hash");
        original.MediaItem.Releases.Single().Discs.Single().Disc!.Titles.Add(new Title
        {
            Index = 0,
            SourceFile = "00001.mpls",
            Duration = "0:20:00",
            SegmentMap = "1",
            Item = new DiscItemReference
            {
                Chapters = hasChapters ? [
                    new Chapter { Index = 1, Title = "Opening" },
                    new Chapter { Index = 2, Title = "Ending" }
                ] : []
            }
        });
        await middleware.Process(original, default);
        var update = CreateItem("test-movie", "disc-id", "disc-hash");
        update.MediaItem.Releases.Single().Discs.Single().Disc!.Titles.Add(new Title
        {
            Index = 0,
            SourceFile = "00001.mpls",
            Duration = "0:20:00",
            SegmentMap = "1",
            Item = new DiscItemReference
            {
                Chapters = [
                    new Chapter { Index = 1, Title = "Opening", StartSeconds = 0 },
                    new Chapter { Index = 2, Title = "Ending", StartSeconds = 450.123456789 }
                ]
            }
        });

        await middleware.Process(update, default);

        await using var database = factory.CreateDbContext();
        var chapters = await database.Chapters.OrderBy(c => c.Index).ToListAsync();
        await Assert.That(chapters.Count).IsEqualTo(2);
        await Assert.That(chapters[0].StartSeconds).IsEqualTo(0d);
        await Assert.That(chapters[1].StartSeconds).IsEqualTo(450.123456789d);
        await Assert.That(chapters[1].Title).IsEqualTo("Ending");
    }

    [Test]
    public async Task Process_SingleReleaseImports_PreservesAllNineReleases()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);

        for (int index = 1; index <= 9; index++)
        {
            await middleware.Process(CreateSeriesItem(index), default);
        }

        var update = CreateSeriesItem(5);
        update.MediaItem.Releases.Single().Title = "Updated Disc 005";
        await middleware.Process(update, default);

        await using var database = factory.CreateDbContext();
        var series = await database.MediaItems
            .Include(item => item.Releases)
                .ThenInclude(release => release.Discs)
                    .ThenInclude(link => link.Disc)
            .SingleAsync();

        await Assert.That(series.Releases.Count).IsEqualTo(9);
        for (int index = 1; index <= 9; index++)
        {
            var release = series.Releases.Single(item => item.Slug == $"2001-dvd-disc-{index:000}");
            await Assert.That(release.Title).IsEqualTo(index == 5 ? "Updated Disc 005" : $"Disc {index:000}");
            await Assert.That(release.Discs.Single().Disc!.ContentHash).IsEqualTo($"disc-hash-{index}");
        }
    }

    [Test]
    public async Task Process_ReorderedReleases_UpdatesBySlug()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        var original = CreateSeriesItem(1);
        original.MediaItem.Releases.Add(CreateSeriesItem(2).MediaItem.Releases.Single());
        await middleware.Process(original, default);

        var update = CreateSeriesItem(2);
        update.MediaItem.Releases.Single().Title = "Updated Disc 002";
        update.MediaItem.Releases.Add(CreateSeriesItem(1).MediaItem.Releases.Single());
        await middleware.Process(update, default);

        await using var database = factory.CreateDbContext();
        var releases = await database.Releases
            .Include(release => release.Discs)
                .ThenInclude(link => link.Disc)
            .ToListAsync();

        await Assert.That(releases.Count).IsEqualTo(2);
        var first = releases.Single(release => release.Slug == "2001-dvd-disc-001");
        var second = releases.Single(release => release.Slug == "2001-dvd-disc-002");
        await Assert.That(first.Title).IsEqualTo("Disc 001");
        await Assert.That(first.Discs.Single().Disc!.ContentHash).IsEqualTo("disc-hash-1");
        await Assert.That(second.Title).IsEqualTo("Updated Disc 002");
        await Assert.That(second.Discs.Single().Disc!.ContentHash).IsEqualTo("disc-hash-2");
    }

    [Test]
    public async Task Process_EmptyReleaseImport_PreservesExistingReleases()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateSeriesItem(1), default);

        var update = CreateSeriesItem(1);
        update.MediaItem.Releases.Clear();
        await middleware.Process(update, default);

        await using var database = factory.CreateDbContext();
        var series = await database.MediaItems.Include(item => item.Releases).SingleAsync();
        await Assert.That(series.Releases.Count).IsEqualTo(1);
    }

    [Test]
    public async Task Process_MultiTitleDisc_KeepsOneGlobalDiscId()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);

        await middleware.Process(CreateItem("first-movie", "shared-disc-id", "shared-hash"), default);
        await middleware.Process(CreateItem("second-movie", "shared-disc-id", "shared-hash"), default);

        await using var database = factory.CreateDbContext();
        var links = await database.ReleaseDiscs
            .Include(link => link.Disc)
                .ThenInclude(disc => disc!.ReleaseDiscs)
            .OrderBy(link => link.Id)
            .ToListAsync();

        await Assert.That(links.Count).IsEqualTo(2);
        await Assert.That(links.Select(link => link.DiscId).Distinct().Count()).IsEqualTo(1);
        await Assert.That(links.Count(link => link.GlobalDiscId == "shared-disc-id")).IsEqualTo(1);
        await Assert.That(links.Count(link => link.GlobalDiscId == null)).IsEqualTo(1);
        await Assert.That(links.All(link => link.EffectiveGlobalDiscId() == "shared-disc-id")).IsTrue();
    }

    [Test]
    public async Task Process_GlobalDiscIdOnDifferentCanonicalDisc_Throws()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateItem("first-movie", "conflicting-disc-id", "first-hash"), default);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => middleware.Process(
                CreateItem("second-movie", "conflicting-disc-id", "second-hash"),
                default));

        await Assert.That(exception!.Message).Contains("different canonical disc");
    }

    [Test]
    public async Task Process_AfterDisposeAsync_CreatesNewContext()
    {
        var factory = new InMemoryContextFactory();
        await using var middleware = CreateMiddleware(factory);
        await middleware.Process(CreateItem("first-movie", "first-disc-id", "first-hash"), default);

        await middleware.DisposeAsync();
        await middleware.Process(CreateItem("second-movie", "second-disc-id", "second-hash"), default);

        await using var database = factory.CreateDbContext();
        await Assert.That(await database.MediaItems.CountAsync()).IsEqualTo(2);
    }

    private static DatabaseImportMiddleware CreateMiddleware(IDbContextFactory<SqlServerDataContext> factory)
    {
        var titleHandler = new TitleItemHandler(new TrackItemHandler(), new DiscItemReferenceItemHandler());
        var discHandler = new DiscItemHandler(titleHandler);
        var releaseHandler = new ReleaseItemHandler(new ReleaseDiscItemHandler(discHandler));
        return new DatabaseImportMiddleware(
            factory,
            new MediaItemHandler(releaseHandler),
            new BoxsetItemHandler(releaseHandler),
            discHandler,
            new ThrowingScopeFactory());
    }

    private static ImportItem CreateItem(string slug, string globalDiscId, string contentHash)
    {
        var disc = new Disc
        {
            Format = "Blu-ray",
            ContentHash = contentHash,
        };
        var releaseDisc = new ReleaseDisc
        {
            Index = 1,
            Slug = "disc-1",
            Name = "Disc 1",
            GlobalDiscId = globalDiscId,
            Disc = disc,
        };
        var release = new Release
        {
            Slug = "shared-release",
            Title = "Shared Release",
            Year = 2026,
            Discs = [releaseDisc],
        };
        return new ImportItem
        {
            MediaItem = new MediaItem
            {
                Slug = slug,
                Title = slug,
                Type = "Movie",
                Year = 2026,
                Releases = [release],
            },
        };
    }

    private static ImportItem CreateSeriesItem(int index)
    {
        var item = CreateItem("super-dimension-fortress-macross-1982", $"disc-id-{index}", $"disc-hash-{index}");
        item.MediaItem.Type = "Series";
        item.MediaItem.Year = 1982;
        var release = item.MediaItem.Releases.Single();
        release.Slug = $"2001-dvd-disc-{index:000}";
        release.Title = $"Disc {index:000}";
        release.Year = 2001;
        release.Discs.Single().Disc!.Format = "DVD";
        return item;
    }

    private sealed class InMemoryContextFactory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options =
            new DbContextOptionsBuilder<SqlServerDataContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                .Options;

        public SqlServerDataContext CreateDbContext() => new(this.options);
    }

    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope() =>
            throw new InvalidOperationException("No contributor lookup was expected.");
    }
}

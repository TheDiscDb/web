namespace TheDiscDb.UnitTests.Services.Contributions;

using System.Text.Json;
using HotChocolate;
using HotChocolate.Execution;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TheDiscDb.InputModels;
using TheDiscDb.Data.Import;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Web.Data;
using TheDiscDb.Services.Server;
using Sqids;
using TheDiscDb.Core.DiscHash;

public class ExistingReleaseContributionTests
{
    private sealed class Factory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options = new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        public SqlServerDataContext CreateDbContext() => new(options);
        public Task<SqlServerDataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CreateDbContext());
    }

    private static async Task<Factory> SeedAsync(string type = "movie")
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var release = new Release
        {
            Slug = "anniversary",
            Title = "Anniversary Blu-ray",
            Year = 2026,
            ImageUrl = "existing/front.jpg"
        };
        release.Discs.Add(new ReleaseDisc
        {
            Slug = "feature", Name = "Feature", Index = 1,
            Disc = new Disc { ContentHash = "existing-hash", Format = "Blu-ray" }
        });
        var item = new MediaItem { Slug = "example", Title = "Example", FullTitle = "Example", Type = type };
        item.Releases.Add(release);
        database.MediaItems.Add(item);
        await database.SaveChangesAsync();
        return factory;
    }

    [Test]
    [Arguments("movie")]
    [Arguments("series")]
    public async Task CreateAsync_TargetsPublishedReleaseWithoutCloningDiscs(string type)
    {
        var factory = await SeedAsync(type);
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("contributor", type, "example", "anniversary");
        await Assert.That(draft.IsExistingRelease).IsTrue();
        await Assert.That(draft.Discs.Count).IsEqualTo(0);
        await Assert.That(draft.FrontImageUrl).IsEqualTo("existing/front.jpg");
        await using var database = factory.CreateDbContext();
        var stored = await database.UserContributions.AsNoTracking().SingleAsync();
        await Assert.That(stored.Target!.UserContributionId).IsEqualTo(draft.Id);
        await Assert.That(stored.Target.MediaType).IsEqualTo(type);
        await Assert.That(stored.Target.MediaSlug).IsEqualTo("example");
        await Assert.That(stored.Target.ReleaseSlug).IsEqualTo("anniversary");
        await Assert.That(await TheDiscDb.GraphQL.Contribute.ContributionTypeExtension.GetIsExistingRelease(
            new UserContribution { Id = draft.Id }, database, CancellationToken.None)).IsTrue();
        await service.ValidateAsync(draft);
    }

    [Test]
    public async Task BoxsetTargets_AreRejectedWithoutCreatingContribution()
    {
        var factory = await SeedAsync();
        await using var database = factory.CreateDbContext();
        database.BoxSets.Add(new Boxset
        {
            Slug = "example",
            Release = new Release { Slug = "anniversary" }
        });
        await database.SaveChangesAsync();
        var service = new ExistingReleaseContributionService(factory);

        await Assert.That(async () => await service.ResolveAsync("boxset", "example", "anniversary"))
            .Throws<InvalidOperationException>();
        await Assert.That(async () => await service.CreateAsync("owner", "boxset", "example", "anniversary"))
            .Throws<InvalidOperationException>();
        await Assert.That(await database.UserContributions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task ValidateAsync_RejectsDuplicatePublishedContent()
    {
        var service = new ExistingReleaseContributionService(await SeedAsync());
        var draft = await service.CreateAsync("contributor", "movie", "example", "anniversary");
        var disc = new UserContributionDisc
        {
            Slug = "bonus", ContentHash = "bonus-hash"
        };
        draft.Discs.Add(disc);
        await service.ValidateAsync(draft);
        disc.ContentHash = "EXISTING-HASH";
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("addition")]
    [Arguments("replacement")]
    [Arguments("removal")]
    public async Task ValidateAsync_AcceptsChangesToOtherPublishedDiscs(string change)
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("contributor", "movie", "example", "anniversary");
        draft.Discs.Add(new UserContributionDisc { Slug = "bonus", ContentHash = "bonus" });
        await using var database = factory.CreateDbContext();
        var release = await database.Releases.Include(item => item.Discs).ThenInclude(disc => disc.Disc).SingleAsync();
        if (change == "addition")
            release.Discs.Add(new ReleaseDisc { Slug = "other", Index = 5, Disc = new Disc { ContentHash = "other" } });
        else if (change == "replacement")
        {
            release.Discs.Single().Disc!.ContentHash = "replacement";
            release.Discs.Single().Index = 5;
        }
        else
            database.ReleaseDiscs.Remove(release.Discs.Single());
        await database.SaveChangesAsync();
        await service.ValidateAsync(draft);
    }

    [Test]
    public async Task ValidateAsync_DoesNotConfuseMovieAndSeriesSlugs()
    {
        var service = new ExistingReleaseContributionService(await SeedAsync("series"));
        await Assert.That(async () => await service.CreateAsync("contributor", "movie", "example", "anniversary"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ValidateAsync_RejectsNewBoxsetMembershipAndMissingTarget()
    {
        var service = new ExistingReleaseContributionService(await SeedAsync());
        var draft = await service.CreateAsync("contributor", "movie", "example", "anniversary");
        draft.BoxsetId = 12;
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
        draft.BoxsetId = null;
        draft.Target!.ReleaseSlug = "missing";
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(null, UserContributionStatus.Pending)]
    [Arguments("someone-else", UserContributionStatus.Pending)]
    [Arguments("owner", UserContributionStatus.Approved)]
    public async Task TargetUpload_RequiresOwnerAndEditableStatus(string? actor, UserContributionStatus status)
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        await using var database = factory.CreateDbContext();
        var contribution = await database.UserContributions.SingleAsync();
        contribution.Status = status;
        var disc = new UserContributionDisc { Name = "Bonus", Slug = "bonus", ContentHash = "bonus" };
        contribution.Discs.Add(disc);
        await database.SaveChangesAsync();
        var encoder = new IdEncoder(new SqidsEncoder<int>());
        var endpoint = new TheDiscDb.Web.ContributionEndpoints();
        var logs = await endpoint.SaveDiscLogsInternal(factory, encoder, new UnexpectedAssetStore(),
            encoder.Encode(draft.Id), encoder.Encode(disc.Id), "not-read", CancellationToken.None,
            authenticatedUserId: actor);
        var manifest = await endpoint.SaveDiscManifestInternal(factory, encoder, new UnexpectedAssetStore(),
            encoder.Encode(draft.Id), encoder.Encode(disc.Id), "not-read", CancellationToken.None,
            authenticatedUserId: actor);
        await Assert.That(logs.IsFailed).IsTrue();
        await Assert.That(manifest.IsFailed).IsTrue();
    }

    [Test]
    [Arguments("bonus", "other-hash")]
    [Arguments("other-slug", "BONUS-HASH")]
    public async Task ValidateAsync_RejectsContentOrSlugAddedWhileDraftWasOpen(string slug, string hash)
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        draft.Discs.Add(new UserContributionDisc { Slug = "bonus", ContentHash = "bonus-hash" });
        await using var database = factory.CreateDbContext();
        var release = await database.Releases.SingleAsync();
        release.Discs.Add(new ReleaseDisc { Slug = slug, Index = 2, Disc = new Disc { ContentHash = hash } });
        await database.SaveChangesAsync();
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task Target_SurvivesReleaseRebuildAndIsDeletedWithContribution()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        await using var database = factory.CreateDbContext();
        var media = await database.MediaItems.Include(item => item.Releases).SingleAsync();
        int originalId = media.Releases.Single().Id;
        database.Releases.Remove(media.Releases.Single());
        await database.SaveChangesAsync();
        var rebuilt = new Release { Slug = "anniversary" };
        media.Releases.Add(rebuilt);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        var contribution = await database.UserContributions.SingleAsync();
        await Assert.That(contribution.IsExistingRelease).IsTrue();
        await Assert.That((await service.ResolveAsync("movie", "example", "anniversary")).Id).IsNotEqualTo(originalId);
        await service.ValidateAsync(contribution);
        database.UserContributions.Remove(contribution);
        await database.SaveChangesAsync();
        await Assert.That(await database.Set<UserContributionTarget>().CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task GraphQL_ProjectedContributionsKeepAdditionFlagWithoutExposingTargetStorage()
    {
        var factory = await SeedAsync();
        await new ExistingReleaseContributionService(factory).CreateAsync("owner", "movie", "example", "anniversary");
        await using (var database = factory.CreateDbContext())
        {
            database.UserContributions.Add(new UserContribution { UserId = "owner" });
            await database.SaveChangesAsync();
        }
        var services = new ServiceCollection();
        services.AddSingleton<IDbContextFactory<SqlServerDataContext>>(factory);
        services.AddSingleton(new IdEncoder(new SqidsEncoder<int>()));
        services.AddGraphQLServer()
            .AddProjections().AddFiltering().AddSorting()
            .RegisterDbContextFactory<SqlServerDataContext>()
            .AddTypeExtension<TheDiscDb.GraphQL.Contribute.ContributionTypeExtension>()
            .AddQueryType<ContributionTargetQuery>();
        await using var provider = services.BuildServiceProvider();
        var executor = await provider.GetRequiredService<IRequestExecutorResolver>().GetRequestExecutorAsync();
        var result = await executor.ExecuteAsync("{ contributions { isExistingRelease } }");
        var json = result.ToJson();
        await Assert.That(json).DoesNotContain("\"errors\"");
        using var document = JsonDocument.Parse(json);
        var flags = document.RootElement.GetProperty("data").GetProperty("contributions")
            .EnumerateArray().Select(value => value.GetProperty("isExistingRelease").GetBoolean()).ToArray();
        await Assert.That(flags.Count(value => value)).IsEqualTo(1);
        await Assert.That(flags.Count(value => !value)).IsEqualTo(1);
        var fields = executor.Schema.GetType<HotChocolate.Types.ObjectType>(nameof(UserContribution)).Fields;
        await Assert.That(fields.ContainsField("target")).IsFalse();
        await Assert.That(fields.ContainsField("targetDiscSnapshot")).IsFalse();
    }

    public sealed class ContributionTargetQuery
    {
        [HotChocolate.Data.UseProjection]
        public IQueryable<UserContribution> GetContributions(SqlServerDataContext database) =>
            database.UserContributions.OrderBy(contribution => contribution.Id);
    }

    [Test]
    public async Task ValidateSubmission_AcceptsPersistedIdentifiedDisc()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        await using var database = factory.CreateDbContext();
        var current = await database.UserContributions.SingleAsync();
        var disc = new UserContributionDisc
        {
            Slug = "bonus", Name = "Bonus", ContentHash = "bonus", ManifestUploaded = true
        };
        disc.Items.Add(new UserContributionDiscItem { Name = "Featurette" });
        current.Discs.Add(disc);
        await database.SaveChangesAsync();
        await service.ValidateAsync(current, requireComplete: true);
    }

    [Test]
    public async Task ValidateSubmission_RequiresUploadedSourceAndIdentifiedItems()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        var disc = new UserContributionDisc { Slug = "bonus", Name = "Bonus", ContentHash = "bonus" };
        draft.Discs.Add(disc);
        await Assert.That(async () => await service.ValidateAsync(draft, requireComplete: true)).Throws<InvalidOperationException>();
        disc.ManifestUploaded = true;
        await Assert.That(async () => await service.ValidateAsync(draft, requireComplete: true)).Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments("movie")]
    [Arguments("series")]
    public async Task ValidateAsync_MovieAndTvAllowOneAppendedDiscOnly(string type)
    {
        var service = new ExistingReleaseContributionService(await SeedAsync(type));
        var contribution = await service.CreateAsync("owner", type, "example", "anniversary");
        var disc = new UserContributionDisc { Name = "Bonus", Slug = "bonus", ContentHash = "new" };
        contribution.Discs.Add(disc);
        await service.ValidateAsync(contribution);
        contribution.Discs.Add(new UserContributionDisc { Slug = "other", ContentHash = "other" });
        await Assert.That(async () => await service.ValidateAsync(contribution)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task CreateScannedAsync_RetryResumesOneDraftAndKeepsScanIdentifiers()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var scan = new DiscScanDraft { DiscHash = "new-hash", Format = "Blu-ray", Fingerprint = new string('a', 64) };
        var request = new MissingDiscIntakeRequest("movie", "example", "anniversary", scan.DiscHash, null);
        var first = await service.CreateScannedAsync("owner", request, scan);
        var second = await service.CreateScannedAsync("owner", request, scan);
        await Assert.That(first.Created).IsTrue();
        await Assert.That(second.Created).IsFalse();
        await Assert.That(second.Contribution.Id).IsEqualTo(first.Contribution.Id);
        await Assert.That(second.Contribution.Discs.Single().Fingerprint).IsEqualTo(scan.Fingerprint);
        await using var database = factory.CreateDbContext();
        await Assert.That(await database.UserContributions.CountAsync()).IsEqualTo(1);
    }

    [Test]
    public async Task CreateScannedAsync_AlreadyInTargetCreatesNoContribution()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var scan = new DiscScanDraft { DiscHash = "existing-hash", IsExistingDiscReference = true };
        var request = new MissingDiscIntakeRequest("movie", "example", "anniversary", scan.DiscHash, null);
        var matches = await service.FindMatchesAsync("movie", "example", "anniversary", scan.DiscHash);
        await Assert.That(matches.AlreadyInRelease).IsTrue();
        await Assert.That(async () => await service.CreateScannedAsync("owner", request, scan)).Throws<InvalidOperationException>();
        await using var database = factory.CreateDbContext();
        await Assert.That(await database.UserContributions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task CreateScannedAsync_ReusesSelectedSourceAndRejectsStaleReference()
    {
        var factory = await SeedAsync();
        await using var database = factory.CreateDbContext();
        var media = await database.MediaItems.Include(item => item.Releases).Include(item => item.Externalids).SingleAsync();
        media.Externalids.Tmdb = "123";
        var sourceDisc = new Disc { ContentHash = "known-hash", Format = "Blu-ray" };
        var source = new Release { Slug = "other-edition", Title = "Other edition" };
        source.Discs.Add(new ReleaseDisc { Slug = "bonus", Name = "Bonus Features", Index = 1, Disc = sourceDisc });
        media.Releases.Add(source);
        await database.SaveChangesAsync();
        var service = new ExistingReleaseContributionService(factory);
        var matches = await service.FindMatchesAsync("movie", "example", "anniversary", "known-hash");
        await Assert.That(matches.AlreadyInRelease).IsFalse();
        await Assert.That(matches.Releases.Count).IsEqualTo(1);
        var scan = new DiscScanDraft { DiscHash = "known-hash", Format = "Blu-ray", IsExistingDiscReference = true };
        var request = new MissingDiscIntakeRequest("movie", "example", "anniversary", scan.DiscHash, matches.Releases.Single().SourcePath);
        var result = await service.CreateScannedAsync("owner", request, scan);
        var added = result.Contribution.Discs.Single();
        await Assert.That(added.Name).IsEqualTo("Bonus Features");
        await Assert.That(added.ExistingDiscPath).IsEqualTo("movie/123/other-edition/bonus");
        await Assert.That(source.Discs.Single().Name).IsEqualTo("Bonus Features");
        await Assert.That((await service.ResolveAsync("movie", "example", "anniversary")).Discs.Count).IsEqualTo(1);
        await service.ValidateAsync(result.Contribution, requireComplete: true);
        sourceDisc.ContentHash = "changed-hash";
        await database.SaveChangesAsync();
        await Assert.That(async () => await service.ValidateAsync(result.Contribution, requireComplete: true))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task CreateScannedAsync_SourceSlugCollisionChoosesUnusedDestinationSlug()
    {
        var factory = await SeedAsync();
        await using var database = factory.CreateDbContext();
        var media = await database.MediaItems.Include(item => item.Releases).Include(item => item.Externalids).SingleAsync();
        media.Externalids.Tmdb = "123";
        media.Releases.Single().Discs.Add(new ReleaseDisc
        {
            Slug = "disc-3", Index = 2, Disc = new Disc { ContentHash = "another-disc" }
        });
        var source = new Release { Slug = "other-edition", Title = "Other edition" };
        source.Discs.Add(new ReleaseDisc
        {
            Slug = "feature", Name = "Feature", Index = 1,
            Disc = new Disc { ContentHash = "known-hash", Format = "Blu-ray" }
        });
        media.Releases.Add(source);
        await database.SaveChangesAsync();
        var service = new ExistingReleaseContributionService(factory);
        var scan = new DiscScanDraft { DiscHash = "known-hash", Format = "Blu-ray", IsExistingDiscReference = true };
        var request = new MissingDiscIntakeRequest("movie", "example", "anniversary", scan.DiscHash,
            "movie/123/other-edition/feature");
        var result = await service.CreateScannedAsync("owner", request, scan);
        await Assert.That(result.Contribution.Discs.Single().Slug).IsEqualTo("disc-4");
        await service.ValidateAsync(result.Contribution, requireComplete: true);
    }

    private sealed class UnexpectedAssetStore : IStaticAssetStore
    {
        public string ContainerName { get; set; } = "unused";
        public Task<string> Save(Stream stream, string remotePath, string contentType, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unauthorized upload accessed storage.");
        public Task<string> Save(string filePath, string remotePath, string contentType, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unauthorized upload accessed storage.");
        public Task<bool> Exists(string remotePath, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unauthorized upload accessed storage.");
        public Task<BinaryData> Download(string remotePath, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unauthorized upload accessed storage.");
        public Task Delete(string remotePath, CancellationToken cancellationToken = default)
            => throw new InvalidOperationException("Unauthorized upload accessed storage.");
    }
}

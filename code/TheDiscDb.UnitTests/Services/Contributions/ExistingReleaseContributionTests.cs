namespace TheDiscDb.UnitTests.Services.Contributions;

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
        await Assert.That(ExistingReleaseContributionService.ReadSnapshot(draft).Single().Slug).IsEqualTo("feature");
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
    public async Task ValidateAsync_DetectsPublishedMembershipDrift()
    {
        var factory = await SeedAsync();
        var service = new ExistingReleaseContributionService(factory);
        var draft = await service.CreateAsync("contributor", "movie", "example", "anniversary");
        await using var database = factory.CreateDbContext();
        var release = await database.Releases.Include(item => item.Discs).SingleAsync();
        release.Discs.Add(new ReleaseDisc { Slug = "other", Index = 2, Disc = new Disc { ContentHash = "other" } });
        await database.SaveChangesAsync();
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ValidateAsync_DoesNotConfuseMovieAndSeriesSlugs()
    {
        var service = new ExistingReleaseContributionService(await SeedAsync("series"));
        await Assert.That(async () => await service.CreateAsync("contributor", "movie", "example", "anniversary"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task ValidateAsync_RejectsMissingSnapshotAndNewBoxsetMembership()
    {
        var service = new ExistingReleaseContributionService(await SeedAsync());
        var draft = await service.CreateAsync("contributor", "movie", "example", "anniversary");
        draft.BoxsetId = 12;
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
        draft.BoxsetId = null;
        draft.TargetDiscSnapshot = JsonSerializer.Serialize<object?>(null);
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
    [Arguments("[null]")]
    [Arguments("[{\"Slug\":\"\",\"Index\":1}]")]
    [Arguments("[{\"Slug\":\"same\",\"Index\":1},{\"Slug\":\"SAME\",\"Index\":2}]")]
    public async Task ValidateAsync_RejectsMalformedSnapshotEntries(string json)
    {
        var service = new ExistingReleaseContributionService(await SeedAsync());
        var draft = await service.CreateAsync("owner", "movie", "example", "anniversary");
        draft.TargetDiscSnapshot = json;
        await Assert.That(async () => await service.ValidateAsync(draft)).Throws<InvalidOperationException>();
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

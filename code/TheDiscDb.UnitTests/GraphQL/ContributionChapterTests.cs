using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Sqids;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.Data.Import;
using TheDiscDb.GraphQL.Contribute.Mutations;
using TheDiscDb.Services.Server;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.UnitTests.OpticalDiscManifests;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.GraphQL;

public class ContributionChapterTests
{
    [Test]
    [Arguments("matched")]
    [Arguments("no-manifest")]
    [Arguments("count-mismatch")]
    [Arguments("invalid-manifest")]
    public async Task AddChapterToItem_DerivesTimingFromOdmAndKeepsNameEdits(string scenario)
    {
        using var database = ChangeTestSeed.CreateDbContext();
        var source = OpticalDiscManifestMapper.ToDiscInfo(OpticalDiscManifestChapterTimingTests.CreateManifest()).Titles.Single();
        var item = new UserContributionDiscItem
        {
            Source = source.Playlist!,
            Duration = source.Length!,
            SegmentMap = source.SegmentMap!,
            ChapterCount = scenario == "count-mismatch" ? 3 : 2
        };
        var disc = new UserContributionDisc
        {
            ContentHash = "57B059114B517DF43BE4D05FCA0869FA",
            Format = "Blu-ray",
            Name = "Main Disc",
            Slug = "main",
            Items = [item]
        };
        var contribution = new UserContribution
        {
            UserId = "owner",
            Discs = [disc]
        };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var encoder = new IdEncoder(new SqidsEncoder<int>());
        string contributionId = encoder.Encode(contribution.Id);
        string discId = encoder.Encode(disc.Id);
        string itemId = encoder.Encode(item.Id);
        var store = new ManifestStore(
            ContributionDiscAssets.ManifestPath(contributionId, discId),
            scenario switch
            {
                "no-manifest" => null,
                "invalid-manifest" => "{}",
                _ => OpticalDiscManifestChapterTimingTests.Manifest
            });
        var mutation = new ContributionMutations(encoder, new OwnerPrincipal(), store, store);
        using var userManager = new UserManager<TheDiscDbUser>(
            new UserStore<TheDiscDbUser, IdentityRole, SqlServerDataContext>(database),
            null!, null!, null!, null!, null!, null!, null!, null!);
        var logger = new RecordingLogger();

        await mutation.AddChapterToItem(contributionId, discId, itemId, 1, "Opening", database, userManager, logger, CancellationToken.None);
        await mutation.AddChapterToItem(contributionId, discId, itemId, 2, "Old ending", database, userManager, logger, CancellationToken.None);
        await mutation.AddChapterToItem(contributionId, discId, itemId, 2, "Corrected ending", database, userManager, logger, CancellationToken.None);
        database.ChangeTracker.Clear();

        var chapters = await database.UserContributionChapters.OrderBy(c => c.Index).ToListAsync();
        await Assert.That(chapters.Count).IsEqualTo(2);
        await Assert.That(chapters[1].Title).IsEqualTo("Corrected ending");
        if (scenario == "matched")
        {
            await Assert.That(chapters[0].StartSeconds).IsEqualTo(0d);
            await Assert.That(chapters[1].StartSeconds).IsEqualTo(450.123456789d);
            await Assert.That(logger.Warnings.Count).IsEqualTo(0);
        }
        else
        {
            await Assert.That(chapters.All(c => c.StartSeconds is null)).IsTrue();
            if (scenario == "count-mismatch")
            {
                await Assert.That(logger.Warnings.All(warning => warning.Contains("chapter count"))).IsTrue();
                await Assert.That(logger.Warnings.Count).IsEqualTo(3);
            }
            else if (scenario == "invalid-manifest")
            {
                await Assert.That(logger.Warnings.All(warning => warning.Contains("ODM is invalid"))).IsTrue();
                await Assert.That(logger.Warnings.Count).IsEqualTo(3);
            }
        }
    }

    private sealed class RecordingLogger : ILogger<ContributionMutations>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class OwnerPrincipal : IPrincipalProvider
    {
        public ClaimsPrincipal Principal { get; } = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "owner")], "test"));
    }

    private sealed class ManifestStore(string manifestPath, string? manifest) : IStaticAssetStore
    {
        public string ContainerName { get; set; } = "contributions";
        public Task<bool> Exists(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(path == manifestPath && manifest is not null);
        public Task<BinaryData> Download(string path, CancellationToken cancellationToken = default)
            => Task.FromResult(new BinaryData(manifest ?? throw new InvalidOperationException("No manifest.")));
        public Task<string> Save(Stream stream, string path, string contentType, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task<string> Save(string file, string path, string contentType, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
        public Task Delete(string path, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}

namespace TheDiscDb.UnitTests.Server.Validation;

using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

public class DiscHasItemsValidationTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Validate_OneEmptyDiscAmongPopulatedDiscs_FailsAndNamesEmptyDisc(bool boxset)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution { UserId = "owner" };
        var populated = new UserContributionDisc { Name = "Feature" };
        populated.Items.Add(new UserContributionDiscItem { Name = "Movie" });
        var empty = new UserContributionDisc { Name = "Bonus", LogsUploaded = true, ManifestUploaded = true };
        contribution.Discs.Add(populated);
        contribution.Discs.Add(empty);
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var validator = new DiscHasItemsValidation(factory);

        var result = boxset
            ? await validator.Validate(new UserContributionBoxset
            {
                Members = [new() { Disc = populated }, new() { Disc = empty }]
            }, CancellationToken.None)
            : await validator.Validate(contribution, CancellationToken.None);

        await Assert.That(result.IsFailed).IsTrue();
        await Assert.That(result.Errors.Single().Message).Contains("Bonus");
        await Assert.That(result.Errors.Single().Message.Contains("Feature")).IsFalse();
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, false)]
    [Arguments(false, false, true)]
    public async Task Validate_CopiedDisc_RequiresAnIdentifiedSourceItem(bool hasTitles, bool hasItem, bool partial)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var source = new Disc { ContentHash = "source" };
        if (hasTitles)
            source.Titles.Add(new Title { Item = hasItem ? new DiscItemReference { Title = "Movie" } : null });
        database.MediaItems.Add(new MediaItem
        {
            Type = "movie", Slug = "example", Title = "Example", FullTitle = "Example",
            Externalids = new ExternalIds { Tmdb = "123" },
            Releases = [new Release
            {
                Slug = "release",
                Discs = [new ReleaseDisc { Slug = "feature", Name = "Feature", Disc = source }]
            }]
        });
        await database.SaveChangesAsync();
        var copied = new UserContributionDisc
        {
            Name = "Copied feature", ExistingDiscPath = "movie/123/release/feature", IsPartial = partial
        };
        var validator = new DiscHasItemsValidation(factory);

        var result = await validator.Validate(new UserContribution { Discs = [copied] }, CancellationToken.None);
        var boxsetResult = await validator.Validate(new UserContributionBoxset
        {
            Members = [new() { ExistingDiscPath = copied.ExistingDiscPath, ExistingDiscName = copied.Name }]
        }, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsEqualTo(hasItem);
        await Assert.That(boxsetResult.IsSuccess).IsEqualTo(hasItem);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Validate_NewPartialDiscWithoutItems_IsAllowedOnlyForStandaloneRelease(bool boxset)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var disc = new UserContributionDisc
        {
            Name = "Bonus", IsPartial = true, PartialReason = "ExtrasOutOfScope",
            PartialNote = "The interviews still need identification.", LogsUploaded = true
        };
        var contribution = new UserContribution { UserId = "owner", Discs = [disc] };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var validator = new DiscHasItemsValidation(factory);

        var result = boxset
            ? await validator.Validate(new UserContributionBoxset { Members = [new() { Disc = disc }] },
                CancellationToken.None)
            : await validator.Validate(contribution, CancellationToken.None);

        await Assert.That(result.IsSuccess).IsEqualTo(!boxset);
    }

    [Test]
    public async Task Validate_MalformedCopiedDiscPath_Fails()
    {
        var validator = new DiscHasItemsValidation(new Factory());
        var result = await validator.Validate(new UserContribution
        {
            Discs = [new UserContributionDisc { Name = "Feature", ExistingDiscPath = "invalid" }]
        }, CancellationToken.None);

        await Assert.That(result.IsFailed).IsTrue();
        await Assert.That(result.Errors.Single().Message).Contains("Feature");
    }

    private sealed class Factory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options = new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;

        public SqlServerDataContext CreateDbContext() => new(options);
        public Task<SqlServerDataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CreateDbContext());
    }
}

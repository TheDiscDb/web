using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TheDiscDb.Data.Changes.Chapter;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.Data.Changes.DiscItemFields;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Services.EditSuggestions;

public class DiscPendingSuggestionServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Test]
    public async Task MatchesEachChangeAcrossSharedReleases_AndOnlyOwnOutstandingChanges()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<SqlServerDataContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var seed = ChangeTestSeed.Seed(db);
        var otherRelease = new Release { Slug = "other", MediaItem = seed.MediaItem };
        otherRelease.Discs.Add(new ReleaseDisc { Disc = seed.Disc, Slug = null, Index = 2 });
        db.Releases.Add(otherRelease);
        var target = new ChapterDetails(ChangeTestSeed.MediaItemSlug, null, "other", "2", 1, 3, "New chapter");
        var match = new EditSuggestion
        {
            UserId = "me",
            Status = EditSuggestionStatus.PartiallyApproved,
            TargetEntityKey = "unrelated/first/target",
            Changes =
            [
                new() { Type = "release.fields.update", ProposedJson = "{}", Status = EditSuggestionChangeStatus.Applied },
                Change(target)
            ]
        };
        db.EditSuggestions.Add(match);
        foreach (var status in new[] { EditSuggestionStatus.Withdrawn, EditSuggestionStatus.Rejected, EditSuggestionStatus.Approved })
        {
            db.EditSuggestions.Add(new() { UserId = "me", Status = status, Changes = [Change(target)] });
        }
        db.EditSuggestions.Add(new() { UserId = "another-user", Changes = [Change(target)] });
        db.EditSuggestions.Add(new()
        {
            UserId = "me",
            Changes = [Change(target, EditSuggestionChangeStatus.Rejected)]
        });
        await db.SaveChangesAsync();

        var matches = await new DiscPendingSuggestionService(factory).GetAsync("me", seed.Disc.Id);

        await Assert.That(matches.Count).IsEqualTo(1);
        await Assert.That(matches[0].SuggestionId).IsEqualTo(match.Id);
        await Assert.That(matches[0].TitleIndex).IsEqualTo(1);
    }

    [Test]
    public async Task SluglessDiscMetadata_AndNumericNamedDiscsUseTheirActualIdentities()
    {
        var services = new ServiceCollection();
        services.AddDbContextFactory<SqlServerDataContext>(o => o.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var seed = ChangeTestSeed.Seed(db);
        seed.ReleaseDisc.Slug = null;
        var details = DiscFieldsUpdate.SnapshotFrom(seed.ReleaseDisc, ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug);
        db.EditSuggestions.Add(new()
        {
            UserId = "me",
            Changes = [new() { Type = DiscFieldsUpdate.Key, ProposedJson = JsonSerializer.Serialize(details, JsonOptions) }]
        });
        await db.SaveChangesAsync();
        var service = new DiscPendingSuggestionService(factory);
        await Assert.That((await service.GetAsync("me", seed.Disc.Id)).Count).IsEqualTo(1);

        seed.ReleaseDisc.Slug = "2018";
        var item = DiscItemFieldsUpdate.SnapshotFrom(seed.Title, ChangeTestSeed.MediaItemSlug, null,
            ChangeTestSeed.ReleaseSlug, "2018");
        db.EditSuggestions.Add(new()
        {
            UserId = "me",
            Changes = [new() { Type = DiscItemFieldsUpdate.Key, ProposedJson = JsonSerializer.Serialize(item, JsonOptions) }]
        });
        await db.SaveChangesAsync();
        await Assert.That((await service.GetAsync("me", seed.Disc.Id)).Count).IsEqualTo(1);
    }

    private static EditSuggestionChange Change(ChapterDetails details, EditSuggestionChangeStatus status = EditSuggestionChangeStatus.Pending) => new()
    {
        Type = ChapterUpdate.Key,
        ProposedJson = JsonSerializer.Serialize(details, JsonOptions),
        Status = status
    };
}

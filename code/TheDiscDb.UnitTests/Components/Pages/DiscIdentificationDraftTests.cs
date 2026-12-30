using System.Text.Json;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.Chapter;
using TheDiscDb.Data.Changes.DiscItemFields;
using TheDiscDb.Data.Changes.Track;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class DiscIdentificationDraftTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Test]
    public async Task MixedEdits_ProduceIndependentChangesWithoutMutatingPublishedData()
    {
        await using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.Titles.Add(new Title { Index = 4, SourceFile = "00004.mpls" });
        var draft = CreateDraft(seed.ReleaseDisc);
        var title = draft.Titles.First();
        title.Proposed = title.Proposed with { ItemTitle = "New name", Comment = "Must not change", ItemDescription = null };
        title.Chapters.Single().Title = "New chapter";
        title.Tracks.Single().Description = "New commentary";
        draft.Titles.Last().Proposed = draft.Titles.Last().Proposed with { ItemTitle = "An extra", ItemType = "Extra" };

        var changes = draft.BuildChanges();

        await Assert.That(changes.Count).IsEqualTo(4);
        var item = JsonSerializer.Deserialize<DiscItemFieldsDetails>(changes[0].Input.ProposedJson, JsonOptions)!;
        await Assert.That(item.Comment).IsEqualTo(seed.Title.Comment);
        await Assert.That(item.ItemDescription).IsEqualTo("");
        await Assert.That(seed.Title.Item!.Title).IsEqualTo("Original Item Title");
        await Assert.That(seed.Chapter.Title).IsEqualTo("Original Chapter Title");
        await Assert.That(seed.Track.Description).IsEqualTo("Original track desc");
        var chapter = JsonSerializer.Deserialize<ChapterDetails>(changes[1].Input.ProposedJson, JsonOptions)!;
        var track = JsonSerializer.Deserialize<TrackFieldsDetails>(changes[2].Input.ProposedJson, JsonOptions)!;
        await Assert.That(chapter.ChapterIndex).IsEqualTo(ChangeTestSeed.ChapterIndex);
        await Assert.That(track.TrackIndex).IsEqualTo(ChangeTestSeed.TrackIndex);
        await Assert.That(track.Name).IsEqualTo("Original Track Name");
    }

    [Test]
    public async Task UnchangedAndRevertedEdits_AreNotSubmitted()
    {
        await using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Title.Item!.Description = null;
        var draft = CreateDraft(seed.ReleaseDisc);
        var title = draft.Titles.Single();
        title.Proposed = title.Proposed with { ItemTitle = "Temporary name", ItemDescription = "" };
        title.Chapters.Single().Title = "Temporary chapter";
        title.Tracks.Single().Description = "";
        title.Proposed = title.Proposed with { ItemTitle = title.Original.ItemTitle };
        title.Chapters.Single().Title = title.Chapters.Single().Original.Title;
        title.Tracks.Single().Description = title.Tracks.Single().Original.Description;

        await Assert.That(draft.BuildChanges().Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task IdentifyingExistingTitle_PreservesNaturalIdentity(bool boxset, bool slugless)
    {
        var disc = new ReleaseDisc { Slug = slugless ? null : "2018", Index = 4, Disc = new Disc() };
        disc.Titles.Add(new Title { Index = 7, SourceFile = null, Duration = "0:01:00" });
        var draft = new DiscIdentificationDraft(disc, boxset ? null : "movie", boxset ? "box" : null, "release");
        var title = draft.Titles.Single();
        title.Proposed = title.Proposed with { ItemTitle = "A title", ItemType = "Extra" };

        var input = draft.BuildChanges().Single().Input;
        var proposed = JsonSerializer.Deserialize<DiscItemFieldsDetails>(input.ProposedJson, JsonOptions)!;

        await Assert.That(input.TypeKey).IsEqualTo(DiscItemFieldsUpdate.Key);
        await Assert.That(proposed.HasItem).IsTrue();
        await Assert.That(proposed.DiscSlug).IsEqualTo(slugless ? "4" : "2018");
        await Assert.That(proposed.TitleIndex).IsEqualTo(7);
        await Assert.That(proposed.BoxsetSlug).IsEqualTo(boxset ? "box" : null);
        await Assert.That(title.Original.HasItem).IsFalse();
        await Assert.That(disc.Titles.Single().Item).IsNull();
    }

    [Test]
    public async Task MixedBundle_CanApplyAndRejectIndividualChanges()
    {
        await using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        var draft = CreateDraft(seed.ReleaseDisc);
        var title = draft.Titles.Single();
        title.Proposed = title.Proposed with { ItemTitle = "Accepted title" };
        title.Chapters.Single().Title = "Rejected chapter";
        title.Tracks.Single().Description = "";
        var factory = new ChangeFactory([
            new ChangeBuilder<DiscItemFieldsDetails>(DiscItemFieldsUpdate.Key, (d, o) => new DiscItemFieldsUpdate(d, o)),
            new ChangeBuilder<ChapterDetails>(ChapterUpdate.Key, (d, o) => new ChapterUpdate(d, o)),
            new ChangeBuilder<TrackFieldsDetails>(TrackFieldsUpdate.Key, (d, o) => new TrackFieldsUpdate(d, o))
        ]);
        var history = new EditSuggestionHistoryService(db);
        var service = new EditSuggestionService(db, factory, history);
        var suggestion = await service.SubmitAsync("editor", EditSuggestionSource.Web, "Disc batch",
            draft.BuildChanges().Select(c => c.Input).ToList(), CancellationToken.None);
        var review = new EditSuggestionReviewService(db, factory, history);
        foreach (var change in suggestion.Changes.OrderBy(c => c.Ordinal).ToList())
        {
            if (change.Type == ChapterUpdate.Key)
            {
                await review.RejectChangeAsync(suggestion.Id, change.Id, "admin", "Keep current", CancellationToken.None);
            }
            else
            {
                await review.ApproveChangeAsync(suggestion.Id, change.Id, "admin", null, CancellationToken.None);
            }
        }

        await Assert.That(suggestion.Changes.Count).IsEqualTo(3);
        await Assert.That(seed.Title.Item!.Title).IsEqualTo("Accepted title");
        await Assert.That(seed.Chapter.Title).IsEqualTo("Original Chapter Title");
        await Assert.That(seed.Track.Description).IsEqualTo("");
        await Assert.That(seed.Track.Name).IsEqualTo("Original Track Name");
        await Assert.That(seed.Title.Comment).IsEqualTo("Original comment");
    }

    private static DiscIdentificationDraft CreateDraft(ReleaseDisc disc) =>
        new(disc, ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug);
}

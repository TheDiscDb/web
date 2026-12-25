namespace TheDiscDb.UnitTests.Services.EditSuggestions;

using System.Text.Json;
using System.Threading;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.ReleaseFields;
using TheDiscDb.InputModels;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Web.Data;

public class EditSuggestionReviewServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly CancellationToken CT = CancellationToken.None;

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscPartialReview_CannotRebaseOntoReplacementCanonicalDisc(bool replaceReference)
    {
        await using var db = CreateDb();
        SeedRelease(db);
        var release = await db.Releases.SingleAsync();
        var canonical = new Disc { Format = "Blu-ray", ContentHash = "original" };
        var link = new ReleaseDisc { Slug = "disc", Index = 1, Disc = canonical };
        release.Discs.Add(link);
        await db.SaveChangesAsync();
        var factory = new ChangeFactory([
            new ChangeBuilder<DiscPartialUpdateDetails>(DiscPartialUpdate.Key, (details, options) => new DiscPartialUpdate(details, options))
        ]);
        var history = new EditSuggestionHistoryService(db);
        var service = new EditSuggestionService(db, factory, history);
        var review = new EditSuggestionReviewService(db, factory, history);
        var original = new DiscPartialUpdateDetails("the-movie", null, "the-release", "disc", 1,
            PartialStateAction.Keep, null, "Blu-ray", "original");
        var proposed = original with { Action = PartialStateAction.Set, Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified") };
        var suggestion = await service.SubmitAsync("owner", EditSuggestionSource.Web, null,
            [new(DiscPartialUpdate.Key, JsonSerializer.Serialize(proposed, JsonOptions), JsonSerializer.Serialize(original, JsonOptions))], CT);
        if (replaceReference)
            link.Disc = new Disc { Format = "Blu-ray", ContentHash = "replacement" };
        else
            canonical.ContentHash = "replacement";
        await db.SaveChangesAsync();
        var change = suggestion.Changes.Single();

        var approved = await review.ApproveChangeAsync(suggestion.Id, change.Id, "admin", null, CT);
        await Assert.That(approved!.Status).IsEqualTo(EditSuggestionChangeStatus.Conflicted);
        var resolved = await review.ResolveConflictAsync(suggestion.Id, change.Id, "admin", "Reviewed the conflict", CT);

        await Assert.That(resolved!.Status).IsEqualTo(EditSuggestionChangeStatus.Conflicted);
        await Assert.That(link.Disc!.Partial).IsNull();
        await Assert.That(canonical.Partial).IsNull();
        await Assert.That(resolved.OriginalSnapshotJson).IsEqualTo(JsonSerializer.Serialize(original, JsonOptions));
    }

    private static SqlServerDataContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        return new SqlServerDataContext(options);
    }

    private static IChangeFactory CreateFactory()
    {
        var builders = new IChangeBuilder[]
        {
            new ChangeBuilder<ReleaseFieldsDetails>(
                ReleaseFieldsUpdate.Key,
                (d, opts) => new ReleaseFieldsUpdate(d, opts)),
        };
        return new ChangeFactory(builders);
    }

    private static void SeedRelease(SqlServerDataContext db)
    {
        var mediaItem = new MediaItem
        {
            Slug = "the-movie",
            Title = "The Movie",
            FullTitle = "The Movie (2020)",
            Year = 2020,
            Type = "movie",
        };

        var release = new Release
        {
            Slug = "the-release",
            Title = "Original Title",
            RegionCode = "US",
            Locale = "en-US",
            Year = 2020,
            ReleaseDate = new DateTimeOffset(2020, 5, 15, 0, 0, 0, TimeSpan.Zero),
            MediaItem = mediaItem,
        };
        mediaItem.Releases.Add(release);

        db.Add(mediaItem);
        db.SaveChanges();
    }

    private static ReleaseFieldsDetails MakeProposed(string title = "Updated Title") => new(
        MediaItemSlug: "the-movie",
        BoxsetSlug: null,
        ReleaseSlug: "the-release",
        Title: title,
        RegionCode: "US",
        Locale: "en-US",
        Year: 2020,
        Upc: null,
        Isbn: null,
        Asin: null,
        ReleaseDate: new DateTimeOffset(2020, 5, 15, 0, 0, 0, TimeSpan.Zero));

    private static ReleaseFieldsDetails MakeSnapshot() => new(
        MediaItemSlug: "the-movie",
        BoxsetSlug: null,
        ReleaseSlug: "the-release",
        Title: "Original Title",
        RegionCode: "US",
        Locale: "en-US",
        Year: 2020,
        Upc: null,
        Isbn: null,
        Asin: null,
        ReleaseDate: new DateTimeOffset(2020, 5, 15, 0, 0, 0, TimeSpan.Zero));

    private async Task<(SqlServerDataContext Db, EditSuggestionReviewService ReviewService, EditSuggestion Suggestion)> SetupAsync()
    {
        var db = CreateDb();
        SeedRelease(db);
        var factory = CreateFactory();
        var history = new EditSuggestionHistoryService(db);
        var submitService = new EditSuggestionService(db, factory, history);
        var reviewService = new EditSuggestionReviewService(db, factory, history);

        var proposed = JsonSerializer.Serialize(MakeProposed(), JsonOptions);
        var snapshot = JsonSerializer.Serialize(MakeSnapshot(), JsonOptions);
        var suggestion = await submitService.SubmitAsync("user-1", EditSuggestionSource.Web, null,
            new List<SubmitChangeInput> { new(ReleaseFieldsUpdate.Key, proposed, snapshot) }, CT);

        return (db, reviewService, suggestion);
    }

    [Test]
    public async Task ApproveChangeAsync_AppliesMutationAndUpdatesStatus()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        var result = await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", "Looks good", CT);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
        await Assert.That(result.AppliedByUserId).IsEqualTo("admin-1");
        await Assert.That(result.AdminNote).IsEqualTo("Looks good");

        // Verify the DB was actually mutated.
        var release = await db.Releases.FirstAsync(r => r.Slug == "the-release");
        await Assert.That(release.Title).IsEqualTo("Updated Title");

        // Bundle should be fully approved.
        var reloaded = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        await Assert.That(reloaded.Status).IsEqualTo(EditSuggestionStatus.Approved);
    }

    [Test]
    public async Task ApproveChangeAsync_MarksConflictedWhenSnapshotDrifts()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        // Simulate someone else changing the release title (drift from snapshot).
        var release = await db.Releases.FirstAsync(r => r.Slug == "the-release");
        release.Title = "Someone Else Changed This";
        await db.SaveChangesAsync();

        var result = await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Status).IsEqualTo(EditSuggestionChangeStatus.Conflicted);
        await Assert.That(result.ConflictReason).IsNotNull();

        // Bundle should be marked conflicted.
        var reloaded = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        await Assert.That(reloaded.Status).IsEqualTo(EditSuggestionStatus.Conflicted);
    }

    [Test]
    public async Task RejectChangeAsync_TransitionsToPendingRejected()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        var result = await reviewService.RejectChangeAsync(suggestion.Id, change.Id, "admin-1", "Not accurate", CT);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Status).IsEqualTo(EditSuggestionChangeStatus.Rejected);
        await Assert.That(result.AdminNote).IsEqualTo("Not accurate");

        // Bundle should be rejected (all changes rejected).
        var reloaded = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        await Assert.That(reloaded.Status).IsEqualTo(EditSuggestionStatus.Rejected);
    }

    [Test]
    public async Task RejectChangeAsync_TransitionsAppliedToRejectedWithoutUndoingMutation()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);
        var result = await reviewService.RejectChangeAsync(
            suggestion.Id, change.Id, "admin-2", "Approved in error", CT);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Status).IsEqualTo(EditSuggestionChangeStatus.Rejected);
        await Assert.That(result.AdminNote).IsEqualTo("Approved in error");
        await Assert.That(result.AppliedAt).IsNotNull();
        await Assert.That(result.AppliedByUserId).IsEqualTo("admin-1");

        var release = await db.Releases.FirstAsync(r => r.Slug == "the-release");
        await Assert.That(release.Title).IsEqualTo("Updated Title");

        var reloaded = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        await Assert.That(reloaded.Status).IsEqualTo(EditSuggestionStatus.Rejected);
        await Assert.That(reloaded.ReviewedByUserId).IsEqualTo("admin-2");
    }

    [Test]
    public async Task RejectAllChangesAsync_TransitionsAppliedBundleToRejectedWithoutUndoingMutation()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);
        var result = await reviewService.RejectAllChangesAsync(
            suggestion.Id, "admin-2", "Suggestion approved in error", CT);

        await Assert.That(result).IsNotNull();
        await Assert.That(result!.Status).IsEqualTo(EditSuggestionStatus.Rejected);
        await Assert.That(result.Changes.All(c => c.Status == EditSuggestionChangeStatus.Rejected)).IsTrue();

        var release = await db.Releases.FirstAsync(r => r.Slug == "the-release");
        await Assert.That(release.Title).IsEqualTo("Updated Title");
    }

    [Test]
    public async Task BundleStatusRollup_PartiallyApproved_WhenMixed()
    {
        var db = CreateDb();
        SeedRelease(db);
        var factory = CreateFactory();
        var history = new EditSuggestionHistoryService(db);
        var submitService = new EditSuggestionService(db, factory, history);
        var reviewService = new EditSuggestionReviewService(db, factory, history);

        var proposed1 = JsonSerializer.Serialize(MakeProposed("Title A"), JsonOptions);
        var proposed2 = JsonSerializer.Serialize(MakeProposed("Title B"), JsonOptions);
        var snapshot = JsonSerializer.Serialize(MakeSnapshot(), JsonOptions);
        var suggestion = await submitService.SubmitAsync("user-1", EditSuggestionSource.Web, null,
            new List<SubmitChangeInput>
            {
                new(ReleaseFieldsUpdate.Key, proposed1, snapshot),
                new(ReleaseFieldsUpdate.Key, proposed2, snapshot),
            }, CT);

        var changes = suggestion.Changes.OrderBy(c => c.Ordinal).ToList();

        // Approve first, reject second.
        await reviewService.ApproveChangeAsync(suggestion.Id, changes[0].Id, "admin-1", null, CT);
        await reviewService.RejectChangeAsync(suggestion.Id, changes[1].Id, "admin-1", null, CT);

        var reloaded = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        await Assert.That(reloaded.Status).IsEqualTo(EditSuggestionStatus.PartiallyApproved);
    }

    [Test]
    public async Task ApproveChangeAsync_ReturnsNull_WhenAlreadyApplied()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);
        var result = await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);

        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task ApproveChangeAsync_ReturnsNull_WhenSuggestionWithdrawn()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        // User withdrew the suggestion; its change is still Pending.
        var entity = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        entity.Status = EditSuggestionStatus.Withdrawn;
        await db.SaveChangesAsync();

        var result = await reviewService.ApproveChangeAsync(suggestion.Id, change.Id, "admin-1", null, CT);

        await Assert.That(result).IsNull();

        // Change must remain Pending and the release untouched.
        var reloadedChange = await db.Set<EditSuggestionChange>().FirstAsync(c => c.Id == change.Id);
        await Assert.That(reloadedChange.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
        var release = await db.Releases.FirstAsync(r => r.Slug == "the-release");
        await Assert.That(release.Title).IsEqualTo("Original Title");
    }

    [Test]
    public async Task RejectChangeAsync_ReturnsNull_WhenSuggestionWithdrawn()
    {
        var (db, reviewService, suggestion) = await SetupAsync();
        var change = suggestion.Changes.First();

        var entity = await db.EditSuggestions.FirstAsync(s => s.Id == suggestion.Id);
        entity.Status = EditSuggestionStatus.Withdrawn;
        await db.SaveChangesAsync();

        var result = await reviewService.RejectChangeAsync(suggestion.Id, change.Id, "admin-1", "no", CT);

        await Assert.That(result).IsNull();

        var reloadedChange = await db.Set<EditSuggestionChange>().FirstAsync(c => c.Id == change.Id);
        await Assert.That(reloadedChange.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
    }
}

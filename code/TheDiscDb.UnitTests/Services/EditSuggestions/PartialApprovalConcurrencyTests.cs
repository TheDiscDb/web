namespace TheDiscDb.UnitTests.Services.EditSuggestions;

using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Web.Data;

public class PartialApprovalConcurrencyTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task CompetingApprovals_ApplyOnlyOneSuccessorAtomically(bool disc, bool initiallyPartial)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqlServerDataContext>().UseSqlite(connection).Options;
        await using var first = new SqlServerDataContext(options);
        await first.Database.ExecuteSqlRawAsync(first.Database.GenerateCreateScript()
            .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
        var release = new Release
        {
            Slug = "release", MediaItem = new MediaItem { Slug = "movie", Type = "movie" },
            Partial = initiallyPartial ? new(ReleasePartialReason.MissingDisc, "Original") : null,
            Discs = [new ReleaseDisc
            {
                Slug = "disc", Index = 1, Disc = new Disc
                {
                    Format = "Blu-ray", ContentHash = "hash",
                    Partial = initiallyPartial ? new(DiscPartialReason.ExtrasOutOfScope, "Original") : null
                }
            }]
        };
        first.Add(release);
        await first.SaveChangesAsync();
        var factory = new ChangeFactory([
            new ChangeBuilder<ReleasePartialUpdateDetails>(ReleasePartialUpdate.Key, (details, json) => new ReleasePartialUpdate(details, json)),
            new ChangeBuilder<DiscPartialUpdateDetails>(DiscPartialUpdate.Key, (details, json) => new DiscPartialUpdate(details, json))
        ]);
        var history = new EditSuggestionHistoryService(first);
        var submissions = new EditSuggestionService(first, factory, history);
        var type = disc ? DiscPartialUpdate.Key : ReleasePartialUpdate.Key;
        IChange MakeChange(string note) => disc
            ? new DiscPartialUpdate(new("movie", null, "release", "disc", 1, PartialStateAction.Set,
                new(DiscPartialReason.Other, note), "Blu-ray", "hash"))
            : new ReleasePartialUpdate(new("movie", null, "release", PartialStateAction.Set,
                new(ReleasePartialReason.Other, note)));
        object Payload(string note) => disc
            ? new DiscPartialUpdateDetails("movie", null, "release", "disc", 1, PartialStateAction.Set,
                new(DiscPartialReason.Other, note), "Blu-ray", "hash")
            : new ReleasePartialUpdateDetails("movie", null, "release", PartialStateAction.Set,
                new(ReleasePartialReason.Other, note));
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var baseline = await MakeChange("First").GetCurrentSnapshotJsonAsync(first, default);
        var a = await submissions.SubmitAsync("owner", EditSuggestionSource.Web, null,
            [new(type, JsonSerializer.Serialize(Payload("First"), json), baseline)], default);
        var b = await submissions.SubmitAsync("owner", EditSuggestionSource.Web, null,
            [new(type, JsonSerializer.Serialize(Payload("Second"), json), baseline)], default);
        await using var second = new SqlServerDataContext(
            new DbContextOptionsBuilder<SqlServerDataContext>().UseSqlite(connection).Options);
        var secondReview = new EditSuggestionReviewService(second, factory, new EditSuggestionHistoryService(second));
        await secondReview.ApproveChangeAsync(b.Id, b.Changes.Single().Id, "admin-b", null, default);

        var result = await new EditSuggestionReviewService(first, factory, history)
            .ApproveChangeAsync(a.Id, a.Changes.Single().Id, "admin-a", null, default);

        await Assert.That(result!.Status).IsEqualTo(EditSuggestionChangeStatus.Conflicted);
        first.ChangeTracker.Clear();
        var persisted = await first.Releases.Include(item => item.Discs).ThenInclude(item => item.Disc).SingleAsync();
        await Assert.That(disc ? persisted.Discs.Single().Disc!.Partial!.Note : persisted.Partial!.Note).IsEqualTo("Second");
        await Assert.That(await first.EditSuggestionChanges.CountAsync(change => change.Status == EditSuggestionChangeStatus.Applied))
            .IsEqualTo(1);
        await Assert.That((await first.EditSuggestionChanges.SingleAsync(change => change.Id == a.Changes.Single().Id)).AppliedAt).IsNull();
    }
}

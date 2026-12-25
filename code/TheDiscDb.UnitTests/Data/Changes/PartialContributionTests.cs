namespace TheDiscDb.UnitTests.Data.Changes;

using System.Text.Json;
using Sqids;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.Data.Import;
using TheDiscDb.Data.Import.Pipeline;
using TheDiscDb.ImportModels;
using TheDiscDb.InputModels;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

public class PartialContributionTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, true, false)]
    [Arguments(true, false, false)]
    [Arguments(true, true, true)]
    public async Task LogsOnlyDraft_RequiresDeclarationAndRetainedEvidence(bool evidenceExists, bool declared, bool succeeds)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var draft = new UserContribution { UserId = "owner" };
        draft.Discs.Add(new UserContributionDisc
        {
            Name = "Bonus disc", LogsUploaded = true,
            PartialAction = declared ? PartialStateAction.Set : PartialStateAction.Keep,
            PartialReason = declared ? nameof(DiscPartialReason.LogsOnlyForOthersToComplete) : null,
            PartialNote = declared ? "The uploaded logs still need identification." : null
        });
        database.Add(draft);
        await database.SaveChangesAsync();
        var validator = new PartialContributionValidation(factory, new EvidenceAssets(evidenceExists), new IdEncoder(new SqidsEncoder<int>()));

        var result = await validator.Validate(draft, default);
        await Assert.That(result.IsSuccess).IsEqualTo(succeeds);
    }

    [Test]
    public async Task FileContract_RoundTripsDeclarationAndOmitsClear()
    {
        var release = new ReleaseFile { Slug = "release", Partial = new(ReleasePartialReason.MissingDisc, "  Missing UHD  ") };
        var json = JsonSerializer.Serialize(release, ImportJson.Options);
        await Assert.That(json).Contains("\"partial\"");
        await Assert.That(json).Contains("\"MissingDisc\"");
        await Assert.That(JsonSerializer.Deserialize<ReleaseFile>(json, ImportJson.Options)!.Partial!.Note).IsEqualTo("Missing UHD");
        release.Partial = null;
        await Assert.That(JsonSerializer.Serialize(release, ImportJson.Options)).DoesNotContain("\"partial\"");
        await Assert.That(JsonSerializer.Deserialize<ReleaseFile>("{}", ImportJson.Options)!.Partial).IsNull();
    }

    [Test]
    [Arguments("{\"partial\":{\"reason\":\"Unknown\"}}")]
    [Arguments("{\"partial\":{\"reason\":2}}")]
    [Arguments("{\"partial\":{}}")]
    public async Task FileContract_RejectsMalformedReason(string json)
    {
        await Assert.ThrowsAsync<JsonException>(() => Task.FromResult(JsonSerializer.Deserialize<Disc>(json, ImportJson.Options)));
    }

    [Test]
    public async Task Declaration_RequiresOtherNoteAndRejectsOversizeNote()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(PartialDeclarations.Normalize(new DiscPartialDeclaration(DiscPartialReason.Other, null))));
        await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(PartialDeclarations.Normalize(new ReleasePartialDeclaration(ReleasePartialReason.MissingDisc, new string('x', 1001)))));
    }

    [Test]
    [Arguments(true, "OnlyOwnThisFormat")]
    [Arguments(true, "MissingDisc")]
    [Arguments(true, "DiscDamagedOrUnreadable")]
    [Arguments(true, "Other")]
    [Arguments(false, "OnlyIdentifyingMainFeature")]
    [Arguments(false, "ExtrasOutOfScope")]
    [Arguments(false, "Other")]
    public async Task DraftsAndSuggestedChanges_RequireNoteForEveryReason(bool release, string reason)
    {
        foreach (var note in new string?[] { null, "", " \t " })
        {
            if (release)
            {
                var declaration = new ReleasePartialDeclaration(Enum.Parse<ReleasePartialReason>(reason), note);
                await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(PartialDeclarations.ReleaseDraft(PartialStateAction.Set, reason, note)));
                await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(new ReleasePartialUpdate(
                    new("movie", null, "release", PartialStateAction.Set, declaration))));
            }
            else
            {
                var declaration = new DiscPartialDeclaration(Enum.Parse<DiscPartialReason>(reason), note);
                await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(PartialDeclarations.DiscDraft(PartialStateAction.Set, reason, note)));
                await Assert.ThrowsAsync<ArgumentException>(() => Task.FromResult(new DiscPartialUpdate(
                    new("movie", null, "release", "disc", 1, PartialStateAction.Set, declaration))));
            }
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Declarations_TrimNotesAndRejectMissingSerializedNotes(bool release)
    {
        if (release)
        {
            var draft = new UserContribution();
            draft.UpdatePartialState(PartialStateAction.Set, "MissingDisc", "  Bonus disc missing  ");
            await Assert.That(draft.GetPartialDeclaration()?.Note).IsEqualTo("Bonus disc missing");
            await Assert.ThrowsAsync<JsonException>(() => Task.FromResult(JsonSerializer.Deserialize<ReleaseFile>("{\"partial\":{\"reason\":\"MissingDisc\"}}", ImportJson.Options)));
        }
        else
        {
            var draft = new UserContributionDisc();
            draft.UpdatePartialState(PartialStateAction.Set, "ExtrasOutOfScope", "  Bonus titles remain  ");
            await Assert.That(draft.GetPartialDeclaration()?.Note).IsEqualTo("Bonus titles remain");
            await Assert.ThrowsAsync<JsonException>(() => Task.FromResult(JsonSerializer.Deserialize<Disc>("{\"partial\":{\"reason\":\"ExtrasOutOfScope\"}}", ImportJson.Options)));
        }
    }

    [Test]
    [Arguments(false, null)]
    [Arguments(false, "")]
    [Arguments(false, " \t ")]
    [Arguments(true, null)]
    [Arguments(true, "")]
    [Arguments(true, " \t ")]
    public async Task Submission_RejectsMarkedDraftWithoutNote(bool release, string? note)
    {
        var draft = new UserContribution();
        if (release)
        {
            draft.PartialAction = PartialStateAction.Set;
            draft.PartialReason = "MissingDisc";
            draft.PartialNote = note;
        }
        else
        {
            draft.Discs.Add(new UserContributionDisc
            {
                PartialAction = PartialStateAction.Set, PartialReason = "ExtrasOutOfScope", PartialNote = note
            });
        }
        var validator = new PartialContributionValidation(new Factory(), new EvidenceAssets(true), new IdEncoder(new SqidsEncoder<int>()));

        var result = await validator.Validate(draft, default);

        await Assert.That(result.IsFailed).IsTrue();
        await Assert.That(result.Errors.Single().Message).Contains("note");
    }

    [Test]
    public async Task ReviewedClear_DoesNotEraseNewerDeclaration()
    {
        await using var database = CreateDatabase();
        var original = new ReleasePartialDeclaration(ReleasePartialReason.MissingDisc, "UHD and bonus disc");
        var release = Seed(database, original);
        var baseline = new ReleasePartialUpdateDetails("movie", null, "release", PartialStateAction.Keep, original);
        var change = new ReleasePartialUpdate(baseline with { Action = PartialStateAction.Clear, Partial = null });
        var snapshot = JsonSerializer.Serialize(baseline, Options);
        release.Partial = original with { Note = "Bonus disc still missing" };
        await database.SaveChangesAsync();

        var validation = await change.ValidateAsync(database, snapshot, default);
        await Assert.That(validation.IsConflict).IsTrue();
        await Assert.ThrowsAsync<ChangeApplyConflictException>(() => change.ApplyAsync(database, new ApplyContext(snapshot), default));
        await Assert.That(release.Partial.Note).IsEqualTo("Bonus disc still missing");
    }

    [Test]
    public async Task ReviewedDiscDeclaration_IsSharedAndPersistsAcrossReload()
    {
        await using var database = CreateDatabase();
        var release = Seed(database, null);
        var canonical = new Disc { ContentHash = "hash", Format = "Blu-ray" };
        release.Discs.Add(new ReleaseDisc { Slug = "disc", Index = 1, Disc = canonical });
        release.Discs.Add(new ReleaseDisc { Slug = "shared", Index = 2, Disc = canonical });
        await database.SaveChangesAsync();
        var baseline = new DiscPartialUpdateDetails("movie", null, "release", "disc", 1, PartialStateAction.Keep, null, "Blu-ray", "hash");
        var marker = new DiscPartialDeclaration(DiscPartialReason.LogsOnlyForOthersToComplete, "The uploaded logs still need identification.");
        var change = new DiscPartialUpdate(baseline with { Action = PartialStateAction.Set, Partial = marker });

        await change.ApplyAsync(database, new ApplyContext(JsonSerializer.Serialize(baseline, Options)), default);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        var links = await database.ReleaseDiscs.Include(d => d.Disc).ToListAsync();
        await Assert.That(links.Count).IsEqualTo(2);
        await Assert.That(links.All(d => d.Disc!.Partial == marker)).IsTrue();
    }

    [Test]
    public async Task PendingReconciliation_ReplaysOrderedSetAndClearWithoutLosingState()
    {
        var first = new ReleasePartialDeclaration(ReleasePartialReason.MissingDisc, "UHD");
        var second = first with { Note = "Bonus disc" };
        DeclarationTransition<ReleasePartialDeclaration>[] transitions = [new(null, first), new(first, second), new(second, null)];
        await Assert.That(PendingPartialChanges.Reconcile(first, transitions)).IsNull();
        await Assert.That(PendingPartialChanges.Reconcile(null, transitions)).IsNull();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.FromResult(PendingPartialChanges.Reconcile(first with { Note = "External change" }, transitions)));
    }

    [Test]
    public async Task PendingReconciliation_RejectsBrokenSnapshotChain()
    {
        var marker = new DiscPartialDeclaration(DiscPartialReason.LogsOnlyForOthersToComplete, "The uploaded logs still need identification.");
        DeclarationTransition<DiscPartialDeclaration>[] transitions = [new(null, marker), new(null, marker)];
        await Assert.ThrowsAsync<InvalidOperationException>(() => Task.FromResult(PendingPartialChanges.Reconcile<DiscPartialDeclaration>(null, transitions)));
    }

    private static SqlServerDataContext CreateDatabase() =>
        new(new DbContextOptionsBuilder<SqlServerDataContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Release Seed(SqlServerDataContext database, ReleasePartialDeclaration? declaration)
    {
        var media = new MediaItem { Slug = "movie", Title = "Movie", Type = "movie" };
        var release = new Release { Slug = "release", MediaItem = media, Partial = declaration };
        media.Releases.Add(release);
        database.Add(media);
        database.SaveChanges();
        return release;
    }

    private sealed record ApplyContext(string? OriginalSnapshotJson) : IChangeApplyContext
    {
        public string ApprovingUserId => "reviewer";
        public int SuggestionId => 1;
        public int ChangeId => 1;
    }

    private sealed class Factory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options =
            new DbContextOptionsBuilder<SqlServerDataContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        public SqlServerDataContext CreateDbContext() => new(options);
    }

    private sealed class EvidenceAssets(bool exists) : IStaticAssetStore
    {
        public string ContainerName { get; set; } = "contributions";
        public Task<bool> Exists(string remotePath, CancellationToken cancellationToken = default) => Task.FromResult(exists);
        public Task Delete(string remotePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<BinaryData> Download(string remotePath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> Save(string filePath, string remotePath, string contentType, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> Save(Stream stream, string remotePath, string contentType, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

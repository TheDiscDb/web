namespace TheDiscDb.UnitTests.Services.DiscId;

using System.Linq;
using System.Text.Json;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.InputModels;
using TheDiscDb.Services.DiscId;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

public class DiscIdBackfillServiceTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private const string ContentHash = "AAAA1111BBBB2222CCCC3333DDDD4444";
    private const string DiscId = "A734E4BEE726B8943F2E8817E3956EFC5F786C8B";
    private const string OtherDiscId = "91C2EB717C4323D8807C01BA79011A6B";
    private const string Fingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string OtherFingerprint = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscSearch_BackfillIsAppliedAndAttributedToSignedInOrDefaultUser(bool signedIn)
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();
        var context = new DefaultHttpContext();
        if (signedIn)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, "signed-in-user")], "test"));
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["EditSuggestions:AnonymousDiscSearchUserId"] = "scan-submitter" }).Build();

        await TheDiscDb.Web.DiscLookupEndpoints.SuggestIdentifiers(
            new(ContentHash, DiscId.ToLowerInvariant(), Fingerprint), context, config,
            CreateService(db), CancellationToken.None);

        var suggestion = await db.EditSuggestions.Include(s => s.Changes).SingleAsync();
        await Assert.That(suggestion.UserId).IsEqualTo(signedIn ? "signed-in-user" : "scan-submitter");
        await Assert.That(suggestion.Status).IsEqualTo(EditSuggestionStatus.Approved);
        var change = suggestion.Changes.Single();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
        await Assert.That(change.AppliedByUserId).IsEqualTo(suggestion.UserId);
        await Assert.That(change.AppliedAt).IsNotNull();
        var proposed = JsonSerializer.Deserialize<DiscFieldsDetails>(change.ProposedJson, JsonOptions)!;
        await Assert.That(proposed.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(proposed.Fingerprint).IsEqualTo(Fingerprint);
        await Assert.That(proposed.ContentHash).IsEqualTo(ContentHash);
        await Assert.That(proposed.Name).IsEqualTo(seed.ReleaseDisc.Name);
        await Assert.That(proposed.Format).IsEqualTo(seed.ReleaseDisc.Format);
        await Assert.That(proposed.TargetEntityKey).IsEqualTo(
            $"{ChangeTestSeed.MediaItemSlug}/{ChangeTestSeed.ReleaseSlug}/{ChangeTestSeed.DiscSlug}");
        db.ChangeTracker.Clear();
        var persisted = await db.ReleaseDiscs.Include(rd => rd.Disc).SingleAsync();
        await Assert.That(persisted.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(persisted.Fingerprint).IsEqualTo(Fingerprint);
        await Assert.That(persisted.Name).IsEqualTo(seed.ReleaseDisc.Name);
        await Assert.That(persisted.Format).IsEqualTo(seed.ReleaseDisc.Format);
        await Assert.That(await db.EditSuggestionHistory.AnyAsync(h =>
            h.SuggestionId == suggestion.Id && h.ChangeId == change.Id
            && h.Type == EditSuggestionHistoryType.ChangeStatusChanged
            && h.UserId == suggestion.UserId)).IsTrue();
    }

    [Test]
    public async Task DiscSearch_RepeatedScansDeduplicateMissingFieldsAcrossUsers()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();
        var service = CreateService(db);

        await Assert.That(await service.SuggestMissingIdentifiersAsync("anonymous-disc-search", ContentHash, null, Fingerprint)).IsTrue();
        await Assert.That(await service.SuggestMissingIdentifiersAsync("user", ContentHash, DiscId, Fingerprint)).IsTrue();
        await Assert.That(await service.SuggestMissingIdentifiersAsync("other-user", ContentHash, DiscId, Fingerprint)).IsFalse();

        var changes = await db.EditSuggestionChanges.OrderBy(c => c.Id).ToListAsync();
        await Assert.That(changes.Count).IsEqualTo(2);
        var second = JsonSerializer.Deserialize<DiscFieldsDetails>(changes[1].ProposedJson, JsonOptions)!;
        await Assert.That(second.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(second.Fingerprint).IsEqualTo(Fingerprint);
        await Assert.That(changes.All(c => c.Status == EditSuggestionChangeStatus.Applied)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscSearch_PreservesExistingIdentifiersIncludingSiblingValues(bool complete)
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        var sibling = AddMediaRelease(seed.MediaItem, seed.Disc, "other-release", "Other", 2020,
            "other-disc", 1, "Other", OtherDiscId);
        sibling.Fingerprint = complete ? OtherFingerprint : null;
        await db.SaveChangesAsync();

        bool created = await CreateService(db).SuggestMissingIdentifiersAsync("user", ContentHash, DiscId, Fingerprint);

        await Assert.That(created).IsEqualTo(!complete);
        await Assert.That(sibling.GlobalDiscId).IsEqualTo(OtherDiscId);
        await Assert.That(seed.ReleaseDisc.GlobalDiscId).IsNull();
        if (!complete)
        {
            var change = await db.EditSuggestionChanges.SingleAsync();
            var proposed = JsonSerializer.Deserialize<DiscFieldsDetails>(change.ProposedJson, JsonOptions)!;
            await Assert.That(proposed.GlobalDiscId).IsNull();
            await Assert.That(proposed.Fingerprint).IsEqualTo(Fingerprint);
            await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
            await Assert.That(seed.ReleaseDisc.Fingerprint).IsEqualTo(Fingerprint);
        }
        else
        {
            await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(0);
        }
    }

    [Test]
    public async Task DiscSearch_NoMatchOrInvalidIdentifiersCannotCreateSuggestions()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        ChangeTestSeed.Seed(db);
        await Assert.That(await CreateService(db).SuggestMissingIdentifiersAsync("user", ContentHash, DiscId, Fingerprint)).IsFalse();
        var response = await TheDiscDb.Web.DiscLookupEndpoints.SuggestIdentifiers(
            new(ContentHash, "invalid", Fingerprint), new DefaultHttpContext(),
            new ConfigurationBuilder().Build(), CreateService(db), CancellationToken.None);
        await Assert.That(((IStatusCodeHttpResult)response).StatusCode).IsEqualTo(400);
        await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task DiscSearch_BoxsetSuggestionIsAutomaticallyApplied()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        seed.Release.MediaItem = null;
        seed.Release.Boxset = new Boxset { Slug = "collection", Title = "Collection", Release = seed.Release };
        seed.MediaItem.Releases.Remove(seed.Release);
        await db.SaveChangesAsync();
        await CreateService(db).SuggestMissingIdentifiersAsync("user", ContentHash, DiscId, Fingerprint);
        var suggestion = await db.EditSuggestions.Include(s => s.Changes).SingleAsync();
        var change = suggestion.Changes.Single();
        var proposed = JsonSerializer.Deserialize<DiscFieldsDetails>(change.ProposedJson, JsonOptions)!;
        await Assert.That(proposed.BoxsetSlug).IsEqualTo("collection");
        await Assert.That(proposed.MediaItemSlug).IsNull();
        await Assert.That(suggestion.Status).IsEqualTo(EditSuggestionStatus.Approved);
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
        await Assert.That(seed.ReleaseDisc.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsEqualTo(Fingerprint);
        await Assert.That(seed.ReleaseDisc.Name).IsEqualTo("Original Disc Name");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscSearch_IdentifierOwnedByDifferentDiscRemainsConflicted(bool discIdConflict)
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        var other = AddMediaRelease(seed.MediaItem,
            new Disc { ContentHash = "OTHER-HASH", Format = "Blu-ray" },
            "other-release", "Other", 2020, "other-disc", 1, "Other",
            discIdConflict ? DiscId : null);
        other.Fingerprint = discIdConflict ? null : Fingerprint;
        await db.SaveChangesAsync();

        await Assert.That(await CreateService(db).SuggestMissingIdentifiersAsync(
            "user", ContentHash, DiscId, Fingerprint)).IsTrue();

        var change = await db.EditSuggestionChanges.SingleAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Conflicted);
        await Assert.That(change.ConflictReason).IsNotNull();
        await Assert.That(seed.ReleaseDisc.GlobalDiscId).IsNull();
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsNull();
        await Assert.That(other.GlobalDiscId).IsEqualTo(discIdConflict ? DiscId : null);
        await Assert.That(other.Fingerprint).IsEqualTo(discIdConflict ? null : Fingerprint);
    }

    private static DiscIdBackfillService CreateService(SqlServerDataContext db)
    {
        var factory = new ChangeFactory(new IChangeBuilder[]
        {
            new ChangeBuilder<DiscFieldsDetails>(DiscFieldsUpdate.Key, (d, opts) => new DiscFieldsUpdate(d, opts)),
        });
        var history = new EditSuggestionHistoryService(db);
        var editService = new EditSuggestionService(db, factory, history);
        var review = new EditSuggestionReviewService(db, factory, history);
        return new DiscIdBackfillService(db, editService, review);
    }

    private static async Task<string?> ReloadDiscIdAsync(SqlServerDataContext db)
    {
        var rd = await db.Set<ReleaseDisc>().FirstAsync(x => x.Slug == ChangeTestSeed.DiscSlug);
        return rd.GlobalDiscId;
    }

    private static ReleaseDisc AddMediaRelease(
        MediaItem mediaItem,
        Disc disc,
        string releaseSlug,
        string releaseTitle,
        int releaseYear,
        string discSlug,
        int discIndex,
        string discName,
        string? globalDiscId = null)
    {
        var release = new Release
        {
            Slug = releaseSlug,
            Title = releaseTitle,
            Year = releaseYear,
            MediaItem = mediaItem,
        };
        var releaseDisc = new ReleaseDisc
        {
            Slug = discSlug,
            Index = discIndex,
            Name = discName,
            Disc = disc,
            GlobalDiscId = globalDiscId,
        };
        release.Discs.Add(releaseDisc);
        mediaItem.Releases.Add(release);
        return releaseDisc;
    }

    [Test]
    public async Task GetTargetsByContentHashAsync_ReturnsAllMatchingItemReleaseDiscs()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        AddMediaRelease(
            seed.MediaItem,
            seed.Disc,
            "second-release",
            "Second Release",
            2021,
            "disc-two",
            1,
            "Disc Two",
            OtherDiscId);
        await db.SaveChangesAsync();

        var targets = await CreateService(db).GetTargetsByContentHashAsync(ContentHash);

        await Assert.That(targets.Count).IsEqualTo(2);
        await Assert.That(targets.Any(t => t.ReleaseSlug == ChangeTestSeed.ReleaseSlug)).IsTrue();
        var second = targets.Single(t => t.ReleaseSlug == "second-release");
        await Assert.That(second.Target).IsEqualTo(
            new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, "second-release", "disc-two", 1));
        await Assert.That(second.MediaTitle).IsEqualTo("The Movie");
        await Assert.That(second.MediaItemSlug).IsEqualTo(ChangeTestSeed.MediaItemSlug);
        await Assert.That(second.ReleaseTitle).IsEqualTo("Second Release");
        await Assert.That(second.DiscName).IsEqualTo("Disc Two");
        await Assert.That(second.CurrentGlobalDiscId).IsEqualTo(OtherDiscId);
    }

    [Test]
    public async Task GetTargetsByContentHashAsync_ExcludesBoxsetReleaseDisc()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;

        var boxset = new Boxset { Slug = "the-boxset", Title = "The Boxset" };
        var boxsetRelease = new Release
        {
            Slug = "boxset-release",
            Title = "Boxset Release",
            Year = 2022,
            Boxset = boxset,
        };
        boxset.Release = boxsetRelease;
        boxsetRelease.Discs.Add(new ReleaseDisc
        {
            Slug = "boxset-disc",
            Index = 0,
            Name = "Boxset Disc",
            Disc = seed.Disc,
        });
        db.Add(boxset);
        await db.SaveChangesAsync();

        var targets = await CreateService(db).GetTargetsByContentHashAsync(ContentHash);

        await Assert.That(targets.Count).IsEqualTo(1);
        await Assert.That(targets[0].ReleaseSlug).IsEqualTo(ChangeTestSeed.ReleaseSlug);
        await Assert.That(targets.Any(t => t.ReleaseSlug == "boxset-release")).IsFalse();
    }

    [Test]
    public async Task GetTargetsByContentHashAsync_ReturnsDeterministicUserFriendlyOrder()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var disc = new Disc { Format = "Blu-ray", ContentHash = ContentHash };
        var beta = new MediaItem { Slug = "beta", Title = "Beta Movie", Type = "movie" };
        var alpha = new MediaItem { Slug = "alpha", Title = "Alpha Movie", Type = "movie" };

        AddMediaRelease(beta, disc, "beta-release", "Standard Edition", 2020, "disc-1", 0, "Disc 1");
        AddMediaRelease(alpha, disc, "standard", "Standard Edition", 2019, "disc-1", 0, "Disc 1");
        AddMediaRelease(alpha, disc, "collectors", "Collectors Edition", 2021, "disc-2", 1, "Disc 2");
        alpha.Releases.Single(r => r.Slug == "collectors").Discs.Add(new ReleaseDisc
        {
            Slug = "disc-1",
            Index = 0,
            Name = "Disc 1",
            Disc = disc,
        });
        db.AddRange(beta, alpha);
        await db.SaveChangesAsync();

        var targets = await CreateService(db).GetTargetsByContentHashAsync(ContentHash);

        await Assert.That(targets.Count).IsEqualTo(4);
        await Assert.That((targets[0].MediaItemSlug, targets[0].ReleaseSlug, targets[0].DiscIndex))
            .IsEqualTo(("alpha", "collectors", 0));
        await Assert.That((targets[1].MediaItemSlug, targets[1].ReleaseSlug, targets[1].DiscIndex))
            .IsEqualTo(("alpha", "collectors", 1));
        await Assert.That((targets[2].MediaItemSlug, targets[2].ReleaseSlug, targets[2].DiscIndex))
            .IsEqualTo(("alpha", "standard", 0));
        await Assert.That((targets[3].MediaItemSlug, targets[3].ReleaseSlug, targets[3].DiscIndex))
            .IsEqualTo(("beta", "beta-release", 0));
    }

    [Test]
    public async Task AttachAsync_ExplicitTarget_AppliesCleanIdOnlyToChosenSibling()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        var selected = AddMediaRelease(
            seed.MediaItem,
            seed.Disc,
            "selected-release",
            "Selected Release",
            2021,
            ChangeTestSeed.DiscSlug,
            ChangeTestSeed.DiscIndex,
            "Selected Disc");
        await db.SaveChangesAsync();

        var target = new DiscTargetIdentity(
            ChangeTestSeed.MediaItemSlug,
            null,
            "selected-release",
            ChangeTestSeed.DiscSlug,
            ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(selected.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(seed.ReleaseDisc.GlobalDiscId).IsNull();
    }

    [Test]
    public async Task AttachAsync_ExplicitTargetWithDifferentEffectiveId_FilesConflictForSelectedRelease()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        seed.ReleaseDisc.GlobalDiscId = OtherDiscId;
        var selected = AddMediaRelease(
            seed.MediaItem,
            seed.Disc,
            "selected-release",
            "Selected Release",
            2021,
            ChangeTestSeed.DiscSlug,
            ChangeTestSeed.DiscIndex,
            "Selected Disc");
        await db.SaveChangesAsync();

        var target = new DiscTargetIdentity(
            ChangeTestSeed.MediaItemSlug,
            null,
            "selected-release",
            ChangeTestSeed.DiscSlug,
            ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Conflict);
        await Assert.That(result.ExistingGlobalDiscId).IsEqualTo(OtherDiscId);
        await Assert.That(selected.GlobalDiscId).IsNull();
        await Assert.That(seed.ReleaseDisc.GlobalDiscId).IsEqualTo(OtherDiscId);

        var change = await db.Set<EditSuggestionChange>().SingleAsync();
        var proposed = JsonSerializer.Deserialize<DiscFieldsDetails>(change.ProposedJson, JsonOptions);
        await Assert.That(proposed).IsNotNull();
        await Assert.That(proposed!.MediaItemSlug).IsEqualTo(ChangeTestSeed.MediaItemSlug);
        await Assert.That(proposed.BoxsetSlug).IsNull();
        await Assert.That(proposed.ReleaseSlug).IsEqualTo("selected-release");
        await Assert.That(proposed.DiscSlug).IsEqualTo(ChangeTestSeed.DiscSlug);
        await Assert.That(proposed.DiscIndex).IsEqualTo(ChangeTestSeed.DiscIndex);
        await Assert.That(proposed.GlobalDiscId).IsEqualTo(DiscId);
    }

    [Test]
    public async Task AttachAsync_CleanDisc_WritesDiscId_AndRecordsAppliedSyncEligibleChange()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(await ReloadDiscIdAsync(db)).IsEqualTo(DiscId);

        // The change must be Applied and unsynced so the /data batch sync picks it up.
        var change = await db.Set<EditSuggestionChange>().FirstAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
        await Assert.That(change.SyncedToFilesAt).IsNull();
    }

    [Test]
    public async Task AttachAsync_SameDiscId_IsIdempotentNoOp()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        seed.ReleaseDisc.GlobalDiscId = DiscId;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.AlreadyRecorded);
        await Assert.That(await db.Set<EditSuggestionChange>().AnyAsync()).IsFalse();
    }

    [Test]
    public async Task AttachAsync_DifferentIdOnSameDisc_Conflicts()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        seed.ReleaseDisc.GlobalDiscId = OtherDiscId;
        await db.SaveChangesAsync();

        // This release-disc already has an id; a different one needs review (re-press or mis-scan),
        // not a silent overwrite.
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Conflict);

        // DB untouched (still the original id).
        await Assert.That(await ReloadDiscIdAsync(db)).IsEqualTo(OtherDiscId);

        var change = await db.Set<EditSuggestionChange>().FirstAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
        await Assert.That(change.ConflictReason).IsNotNull();
    }

    [Test]
    public async Task AttachAsync_IdOwnedByDifferentReleaseDisc_ConflictsWithoutTouchingDb()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;

        // A different release-disc already owns DiscId.
        const string otherHash = "9999888877776666555544443333EEEE";
        var otherDisc = new Disc { Slug = "disc-two", Index = 1, Name = "Disc Two", Format = "Blu-ray", ContentHash = otherHash };
        seed.Release.Discs.Add(new ReleaseDisc { Slug = "disc-two", Index = 1, Name = "Disc Two", GlobalDiscId = DiscId, Disc = otherDisc });
        await db.SaveChangesAsync();

        // Submitting DiscId for the first disc (matched by its content hash) collides across pressings.
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Conflict);

        // First disc untouched (still has no id).
        await Assert.That(await ReloadDiscIdAsync(db)).IsNull();

        // A pending change with a conflict note is filed for review (not applied).
        var change = await db.Set<EditSuggestionChange>().FirstAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
        await Assert.That(change.ConflictReason).IsNotNull();
    }

    [Test]
    public async Task AttachAsync_NoContentHashMatch_ReturnsNotFound()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachAsync("user-1", "FFFF0000FFFF0000FFFF0000FFFF0000", DiscId, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.NotFound);
        await Assert.That(await ReloadDiscIdAsync(db)).IsNull();
    }

    [Test]
    public async Task AttachAsync_CtaTargetWithMismatchedContentHash_ReturnsMismatch()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        // Correct identity, but the inserted disc's content-hash does not match -> Mismatch (wrong disc).
        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, ChangeTestSeed.DiscSlug, ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", "0000FFFF0000FFFF0000FFFF0000FFFF", DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Mismatch);
        await Assert.That(await ReloadDiscIdAsync(db)).IsNull();
        await Assert.That(await db.Set<EditSuggestionChange>().AnyAsync()).IsFalse();
    }

    [Test]
    public async Task AttachAsync_CtaTargetIdentityNotFound_ReturnsNotFound()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        // Identity points at a disc that doesn't exist -> NotFound (not Mismatch).
        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, "no-such-disc", 99);
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.NotFound);
        await Assert.That(await ReloadDiscIdAsync(db)).IsNull();
    }

    [Test]
    public async Task AttachAsync_CtaTargetWithMatchingContentHash_Applies()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, ChangeTestSeed.DiscSlug, ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(await ReloadDiscIdAsync(db)).IsEqualTo(DiscId);
    }

    [Test]
    public async Task AttachAsync_CtaTargetWithNoExistingContentHash_Applies()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        // Target disc has never had a content-hash recorded (the "backfill when none exist" case) —
        // there's nothing to compare against, so the target should be treated as a match, not a mismatch.
        seed.Disc.ContentHash = null;
        await db.SaveChangesAsync();

        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, ChangeTestSeed.DiscSlug, ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", ContentHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(result.MatchedDifferentDisc).IsFalse();
        await Assert.That(await ReloadDiscIdAsync(db)).IsEqualTo(DiscId);
    }

    [Test]
    public async Task AttachAsync_CtaTargetMismatch_ButInsertedDiscMatchesAnother_AppliesToThatDisc()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;

        // A second disc in the same release that the inserted disc actually matches (and still needs an id).
        const string otherHash = "9999888877776666555544443333EEEE";
        var otherDisc = new Disc { Slug = "disc-two", Index = 1, Name = "Disc Two", Format = "Blu-ray", ContentHash = otherHash };
        seed.Release.Discs.Add(new ReleaseDisc { Slug = "disc-two", Index = 1, Name = "Disc Two", Disc = otherDisc });
        await db.SaveChangesAsync();

        // Target is disc-one (the CTA), but the inserted disc's hash matches disc-two.
        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, ChangeTestSeed.DiscSlug, ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachAsync("user-1", otherHash, DiscId, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(result.MatchedDifferentDisc).IsTrue();
        await Assert.That(result.DiscSlug).IsEqualTo("disc-two");

        // disc-two received the id; the CTA target disc-one is untouched.
        var applied = await db.Set<ReleaseDisc>().FirstAsync(x => x.Slug == "disc-two");
        await Assert.That(applied.GlobalDiscId).IsEqualTo(DiscId);
        await Assert.That(await ReloadDiscIdAsync(db)).IsNull();
    }

    [Test]
    public async Task AttachFingerprintAsync_CleanDisc_AppliesWithoutDiscId()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachFingerprintAsync(
            "user-1", ContentHash, Fingerprint, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsEqualTo(Fingerprint);
        var change = await db.Set<EditSuggestionChange>().SingleAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Applied);
        await Assert.That(change.SyncedToFilesAt).IsNull();
    }

    [Test]
    public async Task AttachFingerprintAsync_CtaTargetWithNoExistingContentHash_Applies()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        // Target disc has never had a content-hash recorded — nothing to compare against, so the
        // target should be treated as a match, not a mismatch.
        seed.Disc.ContentHash = null;
        await db.SaveChangesAsync();

        var target = new DiscTargetIdentity(ChangeTestSeed.MediaItemSlug, null, ChangeTestSeed.ReleaseSlug, ChangeTestSeed.DiscSlug, ChangeTestSeed.DiscIndex);
        var result = await CreateService(db).AttachFingerprintAsync("user-1", ContentHash, Fingerprint, target);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Applied);
        await Assert.That(result.MatchedDifferentDisc).IsFalse();
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsEqualTo(Fingerprint);
    }

    [Test]
    public async Task AttachFingerprintAsync_CanonicalSiblingCarriesValue_IsIdempotent()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        AddMediaRelease(
            seed.MediaItem,
            seed.Disc,
            "sibling-release",
            "Sibling Release",
            2022,
            "sibling-disc",
            0,
            "Sibling Disc",
            globalDiscId: null).Fingerprint = Fingerprint;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachFingerprintAsync(
            "user-1", ContentHash, Fingerprint, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.AlreadyRecorded);
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsNull();
        await Assert.That(await db.Set<EditSuggestionChange>().AnyAsync()).IsFalse();
    }

    [Test]
    public async Task AttachFingerprintAsync_DifferentValueOnCanonicalSibling_FilesConflict()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        seed.ReleaseDisc.Fingerprint = OtherFingerprint;
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachFingerprintAsync(
            "user-1", ContentHash, Fingerprint, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Conflict);
        await Assert.That(result.ExistingFingerprint).IsEqualTo(OtherFingerprint);
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsEqualTo(OtherFingerprint);
        var change = await db.Set<EditSuggestionChange>().SingleAsync();
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
    }

    [Test]
    public async Task AttachFingerprintAsync_ValueOwnedByDifferentCanonicalDisc_FilesConflict()
    {
        using var db = ChangeTestSeed.CreateDbContext();
        var seed = ChangeTestSeed.Seed(db);
        seed.Disc.ContentHash = ContentHash;
        var otherDisc = new Disc
        {
            Slug = "other-disc",
            Index = 1,
            Name = "Other Disc",
            Format = "Blu-ray",
            ContentHash = "9999888877776666555544443333EEEE",
        };
        seed.Release.Discs.Add(new ReleaseDisc
        {
            Slug = "other-disc",
            Index = 1,
            Name = "Other Disc",
            Disc = otherDisc,
            Fingerprint = Fingerprint,
        });
        await db.SaveChangesAsync();

        var result = await CreateService(db).AttachFingerprintAsync(
            "user-1", ContentHash, Fingerprint, target: null);

        await Assert.That(result.Outcome).IsEqualTo(AttachDiscIdOutcome.Conflict);
        await Assert.That(seed.ReleaseDisc.Fingerprint).IsNull();
    }
}

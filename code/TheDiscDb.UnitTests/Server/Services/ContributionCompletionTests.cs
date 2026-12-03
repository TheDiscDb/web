using System.Security.Claims;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Sqids;
using TheDiscDb.Client.Services;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Server.Services;

public class ContributionCompletionTests
{
    [Test]
    public async Task Queue_DismissalVersionTracksAllMembershipAndRevisionStatusNotEditsOrAge()
    {
        await using var f = await Fixture.Create();
        await using (var db = f.Factory.CreateDbContext())
        {
            for (var i = 0; i < 25; i++)
                db.UserContributions.Add(Release($"draft {i}", age: i));
            db.UserContributions.Add(Release("revision", status: UserContributionStatus.ChangesRequested));
            await db.SaveChangesAsync();
        }
        var first = await f.Queue.GetAsync(User("owner"));
        var second = await f.Queue.GetAsync(User("owner"), 1);
        await Assert.That(second.WorkVersion).IsEqualTo(first.WorkVersion);
        await using (var db = f.Factory.CreateDbContext())
        {
            var draft = await db.UserContributions.SingleAsync(c => c.Title == "draft 24");
            draft.Title = "renamed";
            draft.Discs.Add(new() { Name = "added disc", ContentHash = "new-disc" });
            db.UserContributions.Add(Release("someone else's draft", owner: "other"));
            await db.SaveChangesAsync();
        }
        var later = new ContributionProgressQuery(f.Factory, new IdEncoder(new SqidsEncoder<int>()),
            new FixedTime(DateTimeOffset.UtcNow.AddYears(1)));
        await Assert.That((await later.GetAsync(User("owner"))).WorkVersion).IsEqualTo(first.WorkVersion);
        await using (var db = f.Factory.CreateDbContext())
        {
            (await db.UserContributions.SingleAsync(c => c.Title == "revision")).Status = UserContributionStatus.Pending;
            (await db.UserContributions.SingleAsync(c => c.Title == "renamed")).Status = UserContributionStatus.ChangesRequested;
            await db.SaveChangesAsync();
        }
        var swapped = await f.Queue.GetAsync(User("owner"));
        await Assert.That(swapped.Pending).IsEqualTo(first.Pending);
        await Assert.That(swapped.Revisions).IsEqualTo(first.Revisions);
        await Assert.That(swapped.WorkVersion).IsNotEqualTo(first.WorkVersion);
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserContributions.Remove(await db.UserContributions.SingleAsync(c => c.Title == "draft 23"));
            db.UserContributions.Add(Release("replacement"));
            await db.SaveChangesAsync();
        }
        var replaced = await f.Queue.GetAsync(User("owner"));
        await Assert.That(replaced.Pending).IsEqualTo(swapped.Pending);
        await Assert.That(replaced.WorkVersion).IsNotEqualTo(swapped.WorkVersion);
    }

    [Test]
    public async Task Queue_DismissalSeparatesAccountsAndIncludesBoxsets()
    {
        await using var f = await Fixture.Create();
        var first = await f.Queue.GetAsync(User("owner"));
        var other = await f.Queue.GetAsync(User("other"));
        await Assert.That(first.DismissalScope).IsNotEqualTo(other.DismissalScope);
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserContributionBoxsets.Add(new() { UserId = "owner", Title = "draft set" });
            await db.SaveChangesAsync();
        }
        var added = await f.Queue.GetAsync(User("owner"));
        await Assert.That(added.DismissalScope).IsEqualTo(first.DismissalScope);
        await Assert.That(added.WorkVersion).IsNotEqualTo(first.WorkVersion);
        await using (var db = f.Factory.CreateDbContext())
        {
            (await db.UserContributionBoxsets.SingleAsync()).Status = UserContributionStatus.ChangesRequested;
            await db.SaveChangesAsync();
        }
        await Assert.That((await f.Queue.GetAsync(User("owner"))).WorkVersion).IsNotEqualTo(added.WorkVersion);
        await Assert.That((await f.Queue.GetAsync(new ClaimsPrincipal())).DismissalScope).IsEqualTo("");
    }

    [Test]
    public async Task Queue_PrioritizesRevisionThenSavedDiscsThenRecentThenOld()
    {
        await using var f = await Fixture.Create();
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserContributions.AddRange(
                Release("older empty", age: 50),
                Release("recent empty", age: 1),
                Release("older with disc", age: 100, disc: true),
                Release("revision", age: 200, status: UserContributionStatus.ChangesRequested),
                Release("private", owner: "other", status: UserContributionStatus.ChangesRequested),
                Release("already submitted", status: UserContributionStatus.ReadyForReview));
            await db.SaveChangesAsync();
        }
        var result = await f.Queue.GetAsync(User("owner"));
        await Assert.That(string.Join("|", result.Items.Select(i => i.Name))).IsEqualTo("revision|older with disc|recent empty|older empty");
        await Assert.That(result.Revisions).IsEqualTo(1);
        await Assert.That(result.Pending).IsEqualTo(3);
        await Assert.That(string.Join(",", result.Items.Select(i => i.Priority))).IsEqualTo("0,1,2,3");
        await Assert.That((await f.Queue.GetAsync(new ClaimsPrincipal())).Items.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Queue_PagesAllWorkAndPreservesTypedIdentity()
    {
        await using var f = await Fixture.Create();
        await using (var db = f.Factory.CreateDbContext())
        {
            for (var i = 0; i < 31; i++)
                db.UserContributions.Add(Release($"draft {i}", age: i));
            db.UserContributionBoxsets.Add(new() { UserId = "owner", Title = "boxset revision", Created = DateTimeOffset.UtcNow, Status = UserContributionStatus.ChangesRequested });
            await db.SaveChangesAsync();
        }
        var first = await f.Queue.GetAsync(User("owner"));
        var second = await f.Queue.GetAsync(User("owner"), 1);
        await Assert.That(first.Items[0].IsBoxset).IsTrue();
        await Assert.That(first.Items[0].Priority).IsEqualTo(0);
        await Assert.That(first.Pending).IsEqualTo(31);
        await Assert.That(first.HasMore).IsTrue();
        await Assert.That(second.HasMore).IsFalse();
        await Assert.That(first.Items.Concat(second.Items).DistinctBy(i => (i.IsBoxset, i.EncodedId)).Count()).IsEqualTo(32);
    }

    [Test]
    public async Task Policy_FifthImportLatchesAndOverrideAndTrustStayIndependent()
    {
        await using var f = await Fixture.Create();
        await using (var db = f.Factory.CreateDbContext())
        {
            for (var i = 0; i < 4; i++)
                db.UserContributions.Add(Release($"import {i}", status: UserContributionStatus.Imported));
            db.UserContributionBoxsets.Add(new() { UserId = "owner", Title = "container not counted", Status = UserContributionStatus.Imported });
            await db.SaveChangesAsync();
        }
        await Assert.That(await f.Policy.IsBeginnerAsync("owner")).IsTrue();
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserContributions.Add(Release("fifth", status: UserContributionStatus.Imported));
            await db.SaveChangesAsync();
        }
        await Assert.That(await f.Policy.IsBeginnerAsync("owner")).IsFalse();
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserContributions.RemoveRange(db.UserContributions);
            await db.SaveChangesAsync();
        }
        await Assert.That(await f.Policy.IsBeginnerAsync("owner")).IsFalse();
        await f.Policy.UpdateAsync(User("admin", true), "owner", ContributorExperienceOverride.Beginner, true);
        await Assert.That(await f.Policy.IsBeginnerAsync("owner")).IsTrue();
        await f.Policy.UpdateAsync(User("admin", true), "owner", ContributorExperienceOverride.Automatic, false);
        await Assert.That(await f.Policy.IsBeginnerAsync("owner")).IsFalse();
        await using var verify = f.Factory.CreateDbContext();
        await Assert.That(await verify.ContributorPolicyAudits.CountAsync()).IsEqualTo(2);
    }

    [Test]
    public async Task Policy_RejectsNonAdministratorUpdates()
    {
        await using var f = await Fixture.Create();
        await Assert.That(async () => await f.Policy.UpdateAsync(User("owner"), "owner", ContributorExperienceOverride.Established, true))
            .Throws<UnauthorizedAccessException>();
    }

    [Test]
    public async Task Submission_RequiresHonestAnswersAndPersistsExceptionsOnlyOnce()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease();
        var service = f.Submission;
        var signature = ContributionSubmissionService.Signature(c);
        await Assert.That(async () => await service.SubmitAsync(c.Id, User("owner"), new(), signature)).Throws<InvalidOperationException>();
        await Assert.That(async () => await service.SubmitAsync(c.Id, User("owner"),
            new() { IdentityConfirmed = true, AllDiscsIncluded = false, ExtrasReviewed = true }, signature)).Throws<InvalidOperationException>();
        var answers = new SubmissionChecklist
        {
            IdentityConfirmed = true,
            AllDiscsIncluded = false,
            ExtrasReviewed = false,
            DiscExplanation = "I no longer have the combo DVD.",
            ExtrasExplanation = "I checked the menu and found no extras."
        };
        await service.SubmitAsync(c.Id, User("owner"), answers, signature);
        await service.SubmitAsync(c.Id, User("owner"), answers, signature);
        await using var db = f.Factory.CreateDbContext();
        await Assert.That(await db.ContributionSubmissionReviews.CountAsync()).IsEqualTo(1);
        await Assert.That((await db.ContributionSubmissionReviews.SingleAsync()).DiscExplanation).IsEqualTo(answers.DiscExplanation);
        await Assert.That(await db.ContributionHistory.CountAsync()).IsEqualTo(2);
        await Assert.That(f.Notifications.Calls).IsEqualTo(1);
        await Assert.That((await f.Queue.GetAsync(User("owner"))).Items.Count).IsEqualTo(0);
    }

    [Test]
    public async Task Submission_RejectsWrongOwnerAndChangedContentAndTechnicalFailures()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease();
        var signature = ContributionSubmissionService.Signature(c);
        await Assert.That(async () => await f.Submission.SubmitAsync(c.Id, User("other"), Answers(), signature)).Throws<UnauthorizedAccessException>();
        await Assert.That(async () => await f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), "stale")).Throws<InvalidOperationException>();
        await using (var db = f.Factory.CreateDbContext())
        {
            var stored = await db.UserContributions.Include(x => x.Discs).SingleAsync();
            db.UserContributionDiscs.RemoveRange(stored.Discs);
            await db.SaveChangesAsync();
        }
        await using var check = f.Factory.CreateDbContext();
        var empty = await check.UserContributions.Include(x => x.Discs).SingleAsync();
        await Assert.That(async () => await f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), ContributionSubmissionService.Signature(empty)))
            .Throws<InvalidOperationException>();
        await Assert.That(await check.ContributionSubmissionReviews.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task Submission_EstablishedAndSeriesDoNotRequireMovieChecklist()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease();
        await f.Policy.UpdateAsync(User("admin", true), "owner", ContributorExperienceOverride.Established, false);
        await f.Submission.SubmitAsync(c.Id, User("owner"), new(), ContributionSubmissionService.Signature(c));
        await using var db = f.Factory.CreateDbContext();
        await Assert.That(await db.ContributionSubmissionReviews.CountAsync()).IsEqualTo(0);
        await Assert.That(ContributionSubmissionService.NeedsChecklist(new() { MediaType = "Series" }, true)).IsFalse();
    }

    [Test]
    public async Task Revision_RemainsAfterReadingMessagesUntilResubmission()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease(UserContributionStatus.ChangesRequested);
        await using (var db = f.Factory.CreateDbContext())
        {
            db.UserMessages.Add(new() { ContributionId = c.Id, Type = UserMessageType.AdminMessage, FromUserId = "admin", ToUserId = "owner", Message = "Please identify extras", IsRead = true });
            await db.SaveChangesAsync();
        }
        await Assert.That((await f.Queue.GetAsync(User("owner"))).Revisions).IsEqualTo(1);
        await f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), ContributionSubmissionService.Signature(c));
        await Assert.That((await f.Queue.GetAsync(User("owner"))).Revisions).IsEqualTo(0);
    }

    [Test]
    public async Task Boxset_RequiresCurrentMemberChecksWithoutChangingReleaseIdentity()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease();
        int boxsetId;
        await using (var db = f.Factory.CreateDbContext())
        {
            var b = new UserContributionBoxset { Title = "set", Slug = c.ReleaseSlug!, UserId = "owner" };
            b.Members.Add(new() { Disc = await db.UserContributionDiscs.SingleAsync(), SortOrder = 0 });
            db.UserContributionBoxsets.Add(b);
            await db.SaveChangesAsync();
            boxsetId = b.Id;
            (await db.UserContributions.SingleAsync()).BoxsetId = b.Id;
            await db.SaveChangesAsync();
        }
        await Assert.That(async () => await f.Submission.SubmitBoxsetAsync(boxsetId, User("owner"))).Throws<InvalidOperationException>();
        await f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), ContributionSubmissionService.Signature(c), true);
        await f.Submission.SubmitBoxsetAsync(boxsetId, User("owner"));
        await using var verify = f.Factory.CreateDbContext();
        await Assert.That((await verify.UserContributionBoxsets.SingleAsync()).Status).IsEqualTo(UserContributionStatus.ReadyForReview);
        await Assert.That((await verify.UserContributions.SingleAsync()).Status).IsEqualTo(UserContributionStatus.ReadyForReview);
        await Assert.That(f.Notifications.Calls).IsEqualTo(0);
        await Assert.That((await verify.ContributionSubmissionReviews.SingleAsync()).SubmittedAt.HasValue).IsTrue();
        (await verify.UserContributionBoxsets.SingleAsync()).Status = UserContributionStatus.ChangesRequested;
        (await verify.UserContributions.SingleAsync()).Status = UserContributionStatus.ChangesRequested;
        await verify.SaveChangesAsync();
        await Assert.That(async () => await f.Submission.SubmitBoxsetAsync(boxsetId, User("owner"))).Throws<InvalidOperationException>();
        await f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), ContributionSubmissionService.Signature(c), true);
        await f.Submission.SubmitBoxsetAsync(boxsetId, User("owner"));
        await using var recheck = f.Factory.CreateDbContext();
        await Assert.That(await recheck.ContributionSubmissionReviews.CountAsync(r => r.SubmittedAt != null)).IsEqualTo(2);
    }

    [Test]
    public async Task Queue_UsesExactUtcBoundaryAndIncludesWorkBeyondOldClientCap()
    {
        await using var f = await Fixture.Create();
        var now = new DateTimeOffset(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);
        await using (var db = f.Factory.CreateDbContext())
        {
            var boundary = Release("boundary");
            boundary.Created = now.AddDays(-30);
            var older = Release("older");
            older.Created = boundary.Created.AddTicks(-1);
            db.UserContributions.AddRange(boundary, older);
            for (var i = 0; i < 505; i++)
                db.UserContributions.Add(Release($"disc draft {i}", age: 100, disc: true));
            var reference = new UserContributionBoxset { Title = "reference disc", UserId = "owner", Created = now.AddYears(-1) };
            reference.Members.Add(new() { ExistingDiscPath = "movie/release/disc" });
            db.UserContributionBoxsets.Add(reference);
            await db.SaveChangesAsync();
        }
        var queue = new ContributionProgressQuery(f.Factory, new IdEncoder(new SqidsEncoder<int>()), new FixedTime(now));
        var first = await queue.GetAsync(User("owner"));
        var last = await queue.GetAsync(User("owner"), 25);
        await Assert.That(first.Pending).IsEqualTo(508);
        await Assert.That(first.Items.All(i => i.Priority == 1)).IsTrue();
        await Assert.That(string.Join(",", last.Items.TakeLast(2).Select(i => i.Priority))).IsEqualTo("2,3");
        await Assert.That(last.HasMore).IsFalse();
    }

    [Test]
    public async Task Submission_ConcurrentRetriesDoNotDuplicateTransitionOrNotification()
    {
        await using var f = await Fixture.Create();
        var c = await f.AddRelease();
        await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => f.Submission.SubmitAsync(c.Id, User("owner"), Answers(), ContributionSubmissionService.Signature(c))));
        await using var db = f.Factory.CreateDbContext();
        await Assert.That(await db.ContributionSubmissionReviews.CountAsync()).IsEqualTo(1);
        await Assert.That(await db.ContributionHistory.CountAsync()).IsEqualTo(2);
        await Assert.That(f.Notifications.Calls).IsEqualTo(1);
    }

    [Test]
    public async Task Migration_GrandfathersOnlyExistingImportedOwnersAndCanRunTwice()
    {
        var factory = new Factory();
        await using var db = factory.CreateDbContext();
        if (!db.Database.IsSqlServer())
            return;
        try
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("20261002151530_AddDiscManifestComparisons");
            await db.Database.ExecuteSqlRawAsync("""
                INSERT AspNetUsers (Id, EmailConfirmed, PhoneNumberConfirmed, TwoFactorEnabled, LockoutEnabled, AccessFailedCount)
                VALUES ('imported-owner', 0, 0, 0, 0, 0), ('pending-owner', 0, 0, 0, 0, 0), ('empty-owner', 0, 0, 0, 0, 0);
                INSERT UserContributions
                  (UserId, Created, Status, MediaType, ExternalId, ExternalProvider, ReleaseDate, Asin, Upc, FrontImageUrl, ReleaseTitle, Locale, RegionCode, TitleSlug)
                SELECT owner, SYSDATETIMEOFFSET(), status, 'movie', '', '', SYSDATETIMEOFFSET(), '', '', '', '', '', '', ''
                FROM (VALUES ('imported-owner', 'Imported'), ('pending-owner', 'Pending')) v(owner, status);
                """);
            await migrator.MigrateAsync();
            var established = await db.Users.Where(u => u.EstablishedAt != null).Select(u => u.Id).ToArrayAsync();
            await Assert.That(string.Join(",", established)).IsEqualTo("imported-owner");
            var timestamp = (await db.Users.AsNoTracking().SingleAsync(u => u.Id == "imported-owner")).EstablishedAt;
            await migrator.MigrateAsync();
            await Assert.That((await db.Users.AsNoTracking().SingleAsync(u => u.Id == "imported-owner")).EstablishedAt).IsEqualTo(timestamp);
            await Assert.That(await db.Users.AnyAsync(u => u.IsTrustedContributor)).IsFalse();
            await Assert.That((await db.Database.GetPendingMigrationsAsync()).Any()).IsFalse();
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static SubmissionChecklist Answers() => new() { IdentityConfirmed = true, AllDiscsIncluded = true, ExtrasReviewed = true };
    private static ClaimsPrincipal User(string id, bool admin = false) => new(new ClaimsIdentity(
        new[] { new Claim(ClaimTypes.NameIdentifier, id) }.Concat(admin ? [new Claim(ClaimTypes.Role, DefaultRoles.Administrator)] : []), "test"));
    private static UserContribution Release(string title, string owner = "owner", int age = 0, bool disc = false, UserContributionStatus status = UserContributionStatus.Pending)
    {
        var c = new UserContribution { UserId = owner, Title = title, ReleaseTitle = title, MediaType = "movie", ReleaseSlug = "2026-blu-ray", Created = DateTimeOffset.UtcNow.AddDays(-age), Status = status };
        if (disc)
            c.Discs.Add(new() { Name = "Blu-ray", Format = "Blu-ray", Slug = "blu-ray", ContentHash = Guid.NewGuid().ToString() });
        return c;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public Factory Factory { get; } = new();
        public Notifications Notifications { get; } = new();
        public ContributorPolicyService Policy => new(this.Factory, Options.Create(new ContributorPolicyOptions()));
        public ContributionProgressQuery Queue => new(this.Factory, new IdEncoder(new SqidsEncoder<int>()));
        public ContributionSubmissionService Submission => new(this.Factory, this.Policy, [new ReleaseHasDiscsValidation()], [], this.Notifications, NullLogger<ContributionSubmissionService>.Instance);
        public static async Task<Fixture> Create()
        {
            var f = new Fixture();
            await using var db = f.Factory.CreateDbContext();
            await db.Database.EnsureCreatedAsync();
            db.Users.AddRange(new TheDiscDbUser { Id = "owner", UserName = "owner" }, new TheDiscDbUser { Id = "other", UserName = "other" });
            await db.SaveChangesAsync();
            return f;
        }
        public async Task<UserContribution> AddRelease(UserContributionStatus status = UserContributionStatus.Pending)
        {
            await using var db = this.Factory.CreateDbContext();
            var c = Release("test release", disc: true, status: status);
            db.UserContributions.Add(c);
            await db.SaveChangesAsync();
            return c;
        }
        public async ValueTask DisposeAsync()
        {
            await using var db = this.Factory.CreateDbContext();
            await db.Database.EnsureDeletedAsync();
        }
    }
    private sealed class Factory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options;
        public Factory()
        {
            var builder = new DbContextOptionsBuilder<SqlServerDataContext>();
            var sql = Environment.GetEnvironmentVariable("THEDISCDB_COMPLETION_TEST_SQL");
            if (string.IsNullOrEmpty(sql))
                builder.UseInMemoryDatabase(Guid.NewGuid().ToString());
            else
            {
                var connection = new SqlConnectionStringBuilder(sql);
                if (!connection.DataSource.StartsWith("tcp:127.0.0.1,", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Completion tests require explicit loopback SQL.");
                connection.InitialCatalog = $"completion_test_{Guid.NewGuid():N}";
                builder.UseSqlServer(connection.ConnectionString, sql => sql
                    .MigrationsAssembly(typeof(TheDiscDb.Web.Migrations.ContributionCompletion).Assembly.GetName().Name)
                    .EnableRetryOnFailure());
            }
            this.options = builder.Options;
        }
        public SqlServerDataContext CreateDbContext() => new(this.options);
    }
    private sealed class Notifications : IContributionNotificationService
    {
        public int Calls { get; private set; }
        public Task NotifyContributionCreatedAsync(UserContribution c, string? email, string? name, CancellationToken token = default) { this.Calls++; return Task.CompletedTask; }
        public Task NotifyContributionImportedAsync(UserContribution c, string? email, CancellationToken token = default) => Task.CompletedTask;
        public Task NotifyMessageFromUserAsync(UserContribution c, string message, string? name, string? email, CancellationToken token = default) => Task.CompletedTask;
        public Task NotifyMessageFromAdminAsync(UserContribution c, string message, string? email, CancellationToken token = default) => Task.CompletedTask;
    }
}
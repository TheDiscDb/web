using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Sqids;
using TheDiscDb.Data.Import;
using TheDiscDb.GraphQL.Contribute.Mutations;
using TheDiscDb.InputModels;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.GraphQL;

public class ContributionPartialStateTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PartialCheckbox_RetainsReasonAndNoteAcrossUncheckReloadAndRecheck(bool release)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqlServerDataContext>().UseSqlite(connection).Options;
        await using var database = new SqlServerDataContext(options);
        await database.Database.ExecuteSqlRawAsync(database.Database.GenerateCreateScript()
            .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
        var draft = new UserContribution { UserId = "owner", Discs = [new UserContributionDisc()] };
        var disc = draft.Discs.Single();
        if (release) draft.UpdatePartialState(PartialStateAction.Set, "Other", "Missing bonus disc");
        else disc.UpdatePartialState(PartialStateAction.Set, "Other", "Extras remain");
        database.Add(draft);
        await database.SaveChangesAsync();
        if (release) draft.IsPartial = false;
        else disc.IsPartial = false;
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        draft = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        disc = draft.Discs.Single();
        await Assert.That(release ? draft.IsPartial : disc.IsPartial).IsFalse();
        await Assert.That(release ? draft.PartialReason : disc.PartialReason).IsEqualTo("Other");
        await Assert.That(release ? draft.PartialNote : disc.PartialNote).IsEqualTo(release ? "Missing bonus disc" : "Extras remain");
        if (release)
        {
            await Assert.That(draft.GetPartialDeclaration()).IsNull();
            draft.IsPartial = true;
        }
        else
        {
            await Assert.That(disc.GetPartialDeclaration()).IsNull();
            disc.IsPartial = true;
        }
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        draft = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(release ? draft.IsPartial : draft.Discs.Single().IsPartial).IsTrue();
        await Assert.That(release ? draft.GetPartialDeclaration()?.Note : draft.Discs.Single().GetPartialDeclaration()?.Note)
            .IsEqualTo(release ? "Missing bonus disc" : "Extras remain");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task SaveAndClearPending_UseSqlServerRetryStrategyAndReloadAfterRollback(bool retryAfterSave, bool release)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var interceptor = new RetryAfterSaveInterceptor { RetryAfterSave = retryAfterSave };
        var options = new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseSqlite(connection)
            .ReplaceService<IExecutionStrategyFactory, SqlServerRetryingStrategyFactory>()
            .AddInterceptors(interceptor)
            .Options;
        await using var database = new SqlServerDataContext(options);
        await database.Database.ExecuteSqlRawAsync(database.Database.GenerateCreateScript()
            .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
        var contribution = new UserContribution
        {
            UserId = "owner",
            Discs = [new UserContributionDisc { Name = "Feature disc", Format = "Blu-ray" }],
        };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var encoder = new IdEncoder(new SqidsEncoder<int>());
        var contributionId = encoder.Encode(contribution.Id);
        var discId = encoder.Encode(contribution.Discs.Single().Id);
        var assets = new NullStaticAssetStore();
        var mutation = new ContributionMutations(encoder, new OwnerPrincipal(), assets, assets);
        using var users = new UserManager<TheDiscDbUser>(
            new UserStore<TheDiscDbUser, IdentityRole, SqlServerDataContext>(database),
            null!, null!, null!, null!, null!, null!, null!, null!);
        interceptor.Armed = true;

        var target = release ? null : discId;
        var reason = release ? "MissingDisc" : "ExtrasOutOfScope";
        await mutation.UpdateContributionPartialState(database, users, contributionId,
            PartialStateAction.Set, reason, "  Work remains.  ", target, CancellationToken.None);

        database.ChangeTracker.Clear();
        var saved = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(release ? saved.PartialAction : saved.Discs.Single().PartialAction).IsEqualTo(PartialStateAction.Set);
        await Assert.That(release ? saved.PartialReason : saved.Discs.Single().PartialReason).IsEqualTo(reason);
        await Assert.That(release ? saved.PartialNote : saved.Discs.Single().PartialNote).IsEqualTo("Work remains.");
        await Assert.That(interceptor.SaveAttempts).IsEqualTo(retryAfterSave ? 2 : 1);

        interceptor.ResetAttempts();
        await mutation.UpdateContributionPartialState(database, users, contributionId,
            PartialStateAction.Keep, null, null, target, CancellationToken.None);

        database.ChangeTracker.Clear();
        var cleared = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(release ? cleared.PartialAction : cleared.Discs.Single().PartialAction).IsEqualTo(PartialStateAction.Keep);
        await Assert.That(release ? cleared.IsPartial : cleared.Discs.Single().IsPartial).IsFalse();
        await Assert.That(interceptor.SaveAttempts).IsEqualTo(retryAfterSave ? 2 : 1);
        var disc = cleared.Discs.Single();
        await Assert.That(release ? cleared.PartialReason : disc.PartialReason).IsEqualTo(reason);
        await Assert.That(release ? cleared.PartialNote : disc.PartialNote).IsEqualTo("Work remains.");
        if (release)
            await Assert.That(cleared.GetPartialDeclaration()).IsNull();
        else
            await Assert.That(disc.GetPartialDeclaration()).IsNull();

        await mutation.UpdateContributionPartialState(database, users, contributionId,
            PartialStateAction.Keep, null, null, target, CancellationToken.None);
        database.ChangeTracker.Clear();
        var remembered = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(release ? remembered.PartialNote : remembered.Discs.Single().PartialNote).IsEqualTo("Work remains.");

        await mutation.UpdateContributionPartialState(database, users, contributionId,
            PartialStateAction.Set, "Other", "New explanation", target, CancellationToken.None);
        await mutation.UpdateContributionPartialState(database, users, contributionId,
            PartialStateAction.Keep, null, null, target, CancellationToken.None);
        database.ChangeTracker.Clear();
        remembered = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        var rememberedDisc = remembered.Discs.Single();
        await Assert.That(release ? remembered.PartialAction : rememberedDisc.PartialAction).IsEqualTo(PartialStateAction.Keep);
        await Assert.That(release ? remembered.IsPartial : rememberedDisc.IsPartial).IsFalse();
        await Assert.That(release ? remembered.PartialReason : rememberedDisc.PartialReason).IsEqualTo("Other");
        await Assert.That(release ? remembered.PartialNote : rememberedDisc.PartialNote).IsEqualTo("New explanation");
    }

    private sealed class SqlServerRetryingStrategyFactory(ExecutionStrategyDependencies dependencies) : IExecutionStrategyFactory
    {
        public IExecutionStrategy Create() => new SqlServerRetryingExecutionStrategy(dependencies);
    }

    private sealed class RetryAfterSaveInterceptor : SaveChangesInterceptor
    {
        public bool Armed { get; set; }
        public bool RetryAfterSave { get; init; }
        public int SaveAttempts { get; private set; }

        public void ResetAttempts() => SaveAttempts = 0;

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default)
        {
            if (Armed && ++SaveAttempts == 1 && RetryAfterSave)
                throw new TimeoutException("Simulated transient failure before transaction commit.");
            return ValueTask.FromResult(result);
        }
    }

    private sealed class OwnerPrincipal : IPrincipalProvider
    {
        public ClaimsPrincipal Principal { get; } = new(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, "owner")], "test"));
    }
}

namespace TheDiscDb.UnitTests.Server.Services;

using FluentResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

public class ContributionSubmissionServiceTests
{
    [Test]
    [Arguments(UserContributionStatus.Pending)]
    [Arguments(UserContributionStatus.ChangesRequested)]
    [Arguments(UserContributionStatus.Rejected)]
    public async Task SubmitAsync_RetrySubmitsOnceWithoutRepeatingHistoryOrNotifications(UserContributionStatus status)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution { UserId = "owner", Status = status };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var notifications = new Notifications();
        var service = CreateService(factory, database, notifications);

        var first = await service.SubmitAsync(contribution.Id, "owner", CancellationToken.None);
        var retry = await service.SubmitAsync(contribution.Id, "owner", CancellationToken.None);

        await Assert.That(first.Succeeded).IsTrue();
        await Assert.That(retry.Succeeded).IsTrue();
        await Assert.That(retry.Contribution!.Status).IsEqualTo(UserContributionStatus.ReadyForReview);
        await Assert.That(notifications.Created).IsEqualTo(1);
        await Assert.That(await database.ContributionHistory.CountAsync()).IsEqualTo(1);
        await using var fresh = factory.CreateDbContext();
        await Assert.That((await fresh.UserContributions.SingleAsync()).Status).IsEqualTo(UserContributionStatus.ReadyForReview);
    }

    [Test]
    public async Task SubmitAsync_RejectsOtherOwnerWithoutChangingStatus()
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution { UserId = "owner" };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var notifications = new Notifications();
        var result = await CreateService(factory, database, notifications)
            .SubmitAsync(contribution.Id, "someone-else", CancellationToken.None);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(notifications.Created).IsEqualTo(0);
        await Assert.That(await database.ContributionHistory.CountAsync()).IsEqualTo(0);
        await using var fresh = factory.CreateDbContext();
        await Assert.That((await fresh.UserContributions.SingleAsync()).Status).IsEqualTo(UserContributionStatus.Pending);
    }

    [Test]
    public async Task SubmitAsync_RevalidatesPersistedDiscDetailsAndPreservesInvalidDraft()
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution { UserId = "owner" };
        contribution.Discs.Add(new UserContributionDisc { Name = "Before editing" });
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        await using (var other = factory.CreateDbContext())
        {
            (await other.UserContributionDiscs.SingleAsync()).Name = "Changed after review";
            await other.SaveChangesAsync();
        }
        var notifications = new Notifications();
        var service = CreateService(factory, database, notifications, new CurrentDiscValidation());
        var result = await service.SubmitAsync(contribution.Id, "owner", CancellationToken.None);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Errors.Single()).IsEqualTo("Changed after review");
        await Assert.That(notifications.Created).IsEqualTo(0);
        await Assert.That(await database.ContributionHistory.CountAsync()).IsEqualTo(0);
        await using var fresh = factory.CreateDbContext();
        await Assert.That((await fresh.UserContributions.SingleAsync()).Status).IsEqualTo(UserContributionStatus.Pending);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task SubmitAsync_RequiresPersistedItemsOnDisc(bool hasItems)
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution { UserId = "owner" };
        var disc = new UserContributionDisc { Name = "Feature", ManifestUploaded = true };
        if (hasItems)
            disc.Items.Add(new UserContributionDiscItem { Name = "Movie" });
        contribution.Discs.Add(disc);
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var notifications = new Notifications();
        var service = CreateService(factory, database, notifications, new DiscHasItemsValidation(factory));

        var result = await service.SubmitAsync(contribution.Id, "owner", CancellationToken.None);

        await Assert.That(result.Succeeded).IsEqualTo(hasItems);
        await Assert.That(notifications.Created).IsEqualTo(hasItems ? 1 : 0);
        await using var fresh = factory.CreateDbContext();
        await Assert.That((await fresh.UserContributions.SingleAsync()).Status)
            .IsEqualTo(hasItems ? UserContributionStatus.ReadyForReview : UserContributionStatus.Pending);
        if (!hasItems)
            await Assert.That(result.Errors.Single()).Contains("Feature");
    }

    [Test]
    public async Task SubmitAsync_ItemsRemovedAfterReview_BlocksSubmission()
    {
        var factory = new Factory();
        await using var database = factory.CreateDbContext();
        var contribution = new UserContribution
        {
            UserId = "owner",
            Discs = [new UserContributionDisc
            {
                Name = "Feature",
                Items = [new UserContributionDiscItem { Name = "Movie" }]
            }]
        };
        database.UserContributions.Add(contribution);
        await database.SaveChangesAsync();
        var validator = new DiscHasItemsValidation(factory);
        await Assert.That((await validator.Validate(contribution, CancellationToken.None)).IsSuccess).IsTrue();
        await using (var other = factory.CreateDbContext())
        {
            other.UserContributionDiscItems.RemoveRange(other.UserContributionDiscItems);
            await other.SaveChangesAsync();
        }

        var result = await CreateService(factory, database, new Notifications(), validator)
            .SubmitAsync(contribution.Id, "owner", CancellationToken.None);

        await Assert.That(result.Succeeded).IsFalse();
        await Assert.That(result.Errors.Single()).Contains("Feature");
    }

    private static ContributionSubmissionService CreateService(Factory factory, SqlServerDataContext database,
        Notifications notifications, params IContributionValidation[] validators)
        => new(factory, validators, new ContributionHistoryService(database), notifications,
            new UserManager<TheDiscDbUser>(new UserStore(), null!, null!, null!, null!, null!, null!, null!, null!),
            NullLogger<ContributionSubmissionService>.Instance);

    private sealed class CurrentDiscValidation : IContributionValidation
    {
        public string DisplayName => "Current disc";
        public Task<Result> Validate(UserContribution contribution, CancellationToken cancellationToken)
            => Task.FromResult(Result.Fail(contribution.Discs.Single().Name));
    }

    private sealed class Factory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly DbContextOptions<SqlServerDataContext> options = new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        public SqlServerDataContext CreateDbContext() => new(options);
        public Task<SqlServerDataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(CreateDbContext());
    }

    private sealed class Notifications : IContributionNotificationService
    {
        public int Created { get; private set; }
        public Task NotifyContributionCreatedAsync(UserContribution contribution, string? userEmail, string? userName, CancellationToken cancellationToken = default)
        {
            Created++;
            return Task.CompletedTask;
        }
        public Task NotifyContributionImportedAsync(UserContribution contribution, string? userEmail, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMessageFromUserAsync(UserContribution contribution, string message, string? userName, string? userEmail, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task NotifyMessageFromAdminAsync(UserContribution contribution, string message, string? userEmail, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class UserStore : IUserStore<TheDiscDbUser>
    {
        public Task<string> GetUserIdAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id);
        public Task<string?> GetUserNameAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);
        public Task SetUserNameAsync(TheDiscDbUser user, string? userName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<string?> GetNormalizedUserNameAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);
        public Task SetNormalizedUserNameAsync(TheDiscDbUser user, string? normalizedName, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<IdentityResult> CreateAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> UpdateAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<IdentityResult> DeleteAsync(TheDiscDbUser user, CancellationToken cancellationToken) => Task.FromResult(IdentityResult.Success);
        public Task<TheDiscDbUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => Task.FromResult<TheDiscDbUser?>(null);
        public Task<TheDiscDbUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => Task.FromResult<TheDiscDbUser?>(null);
        public void Dispose() { }
    }
}

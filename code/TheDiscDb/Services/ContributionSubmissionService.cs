namespace TheDiscDb.Services;

using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

public sealed record ContributionSubmissionResult(UserContribution? Contribution, IReadOnlyList<string> Errors)
{
    public bool Succeeded => Contribution != null && Errors.Count == 0;
}

public sealed class ContributionSubmissionService(
    IDbContextFactory<SqlServerDataContext> factory,
    IEnumerable<IContributionValidation> validators,
    IContributionHistoryService history,
    IContributionNotificationService notifications,
    UserManager<TheDiscDbUser> users,
    ILogger<ContributionSubmissionService> logger)
{
    public async Task<IReadOnlyList<string>> ValidateAsync(UserContribution contribution, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        foreach (var validator in validators)
        {
            var result = await validator.Validate(contribution, cancellationToken);
            errors.AddRange(result.Errors.Select(error => error.Message));
        }
        return errors.Distinct(StringComparer.Ordinal).ToArray();
    }

    public async Task<ContributionSubmissionResult> SubmitAsync(int id, string userId, CancellationToken cancellationToken)
    {
        await using var database = await factory.CreateDbContextAsync(cancellationToken);
        var previousStatus = UserContributionStatus.Pending;
        var changed = false;
        var result = await database.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            database.ChangeTracker.Clear();
            changed = false;
            await using var transaction = await database.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, cancellationToken);
            var contribution = await database.UserContributions
                .Include(item => item.Discs).Include(item => item.Boxset)
                .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId, cancellationToken);
            if (contribution == null)
                return new ContributionSubmissionResult(null, ["Contribution not found."]);
            if (contribution.Status is UserContributionStatus.ReadyForReview or UserContributionStatus.Approved or UserContributionStatus.Imported)
                return new ContributionSubmissionResult(contribution, []);
            if (!contribution.Status.IsEditableByOwner())
                return new ContributionSubmissionResult(null, ["This contribution can no longer be submitted."]);
            var errors = await ValidateAsync(contribution, cancellationToken);
            if (errors.Count != 0)
                return new ContributionSubmissionResult(contribution, errors);
            previousStatus = contribution.Status;
            contribution.Status = UserContributionStatus.ReadyForReview;
            await database.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            changed = true;
            return new ContributionSubmissionResult(contribution, []);
        });
        if (result.Succeeded && changed)
        {
            var contribution = result.Contribution!;
            await history.RecordStatusChangedAsync(id, userId, previousStatus, UserContributionStatus.ReadyForReview, cancellationToken);
            var user = await users.FindByIdAsync(userId);
            try
            {
                await notifications.NotifyContributionCreatedAsync(contribution, user?.Email, user?.UserName, cancellationToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Failed to send submission notification for contribution {Id}", id);
            }
        }
        return result;
    }
}

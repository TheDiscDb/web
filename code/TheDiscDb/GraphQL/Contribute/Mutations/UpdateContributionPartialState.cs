namespace TheDiscDb.GraphQL.Contribute.Mutations;

using System.Data;
using HotChocolate.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public partial class ContributionMutations
{
    [Authorize]
    [Error(typeof(ArgumentException))]
    [Error(typeof(InvalidOperationException))]
    public async Task<UserContribution> UpdateContributionPartialState(
        [Service] SqlServerDataContext database, UserManager<TheDiscDbUser> userManager,
        string contributionId, PartialStateAction action, string? reason, string? note, string? discId,
        CancellationToken cancellationToken)
    {
        var saved = await database.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            database.ChangeTracker.Clear();
            await using var transaction = database.Database.IsRelational()
                ? await database.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken) : null;
            var id = this.idEncoder.Decode(contributionId);
            var contribution = await database.UserContributions.Include(item => item.Discs)
                .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
            await EnsureOwnership(userManager, contribution, contributionId, cancellationToken: cancellationToken);
            if (contribution == null || !contribution.Status.IsEditableByOwner())
                throw new InvalidOperationException("This contribution can no longer be edited.");
            if (discId == null)
            {
                if (contribution.IsExistingRelease || contribution.BoxsetId != null || action == PartialStateAction.Clear)
                    throw new InvalidOperationException("Change an existing release's partial status through Suggest Edits.");
                contribution.UpdatePartialState(action, reason, note);
            }
            else
            {
                var discKey = this.idEncoder.Decode(discId);
                var disc = contribution.Discs.SingleOrDefault(item => item.Id == discKey)
                    ?? throw new InvalidOperationException("Disc not found.");
                if (!string.IsNullOrEmpty(disc.ExistingDiscPath) || action == PartialStateAction.Clear)
                    throw new InvalidOperationException("Change the shared disc's partial status through Suggest Edits.");
                disc.UpdatePartialState(action, reason, note);
            }
            await database.SaveChangesAsync(cancellationToken);
            if (transaction != null) await transaction.CommitAsync(cancellationToken);
            return contribution;
        });
        this.idEncoder.EncodeInPlace(saved);
        return saved;
    }
}

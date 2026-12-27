using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services.Admin;

public sealed record ContributionReviewMetadata(DateTimeOffset? SubmittedAt, bool HasUnreadMessages)
{
    public static async Task<IReadOnlyDictionary<int, ContributionReviewMetadata>> LoadAsync(
        SqlServerDataContext db, IEnumerable<int> contributionIds, ClaimsPrincipal principal)
    {
        var ids = contributionIds.Distinct().ToArray();
        var submitted = await db.ContributionHistory.AsNoTracking()
            .Where(history => ids.Contains(history.ContributionId) &&
                history.Type == ContributionHistoryType.StatusChanged &&
                history.Description.EndsWith(" to **ReadyForReview**"))
            .GroupBy(history => history.ContributionId)
            .Select(group => new { Id = group.Key, SubmittedAt = group.Max(history => history.TimeStamp) })
            .ToDictionaryAsync(item => item.Id, item => item.SubmittedAt);
        var unread = await MessageAccess.Inbox(db.UserMessages, principal)
            .Where(entry => entry.IsUnread && entry.Message.ContributionId != null &&
                ids.Contains(entry.Message.ContributionId.Value))
            .Select(entry => entry.Message.ContributionId!.Value).Distinct().ToListAsync();
        var unreadIds = unread.ToHashSet();
        return ids.ToDictionary(id => id, id => new ContributionReviewMetadata(
            submitted.TryGetValue(id, out var timestamp) ? timestamp : null, unreadIds.Contains(id)));
    }
}

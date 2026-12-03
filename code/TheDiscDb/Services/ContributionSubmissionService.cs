using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client.Services;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services;

public class ContributionSubmissionService(
    IDbContextFactory<SqlServerDataContext> factory,
    ContributorPolicyService policy,
    IEnumerable<IContributionValidation> validators,
    IEnumerable<TheDiscDb.Validation.Boxset.IBoxsetValidation> boxsetValidators,
    IContributionNotificationService notifications,
    ILogger<ContributionSubmissionService> logger)
{
    public static string Signature(UserContribution c) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
    {
        c.MediaType,
        c.Title,
        c.Year,
        c.ExternalId,
        c.ExternalProvider,
        c.ReleaseTitle,
        c.ReleaseSlug,
        c.ReleaseDate,
        c.Upc,
        c.Asin,
        c.FrontImageUrl,
        c.BackImageUrl,
        c.Locale,
        c.RegionCode,
        Discs = c.Discs.OrderBy(d => d.Id).Select(d => new
        {
            d.Id,
            d.Name,
            d.Slug,
            d.Format,
            d.ContentHash,
            d.ExistingDiscPath,
            d.LogsUploaded,
            d.ManifestUploaded,
            Items = d.Items.OrderBy(i => i.Id).Select(i => new { i.Id, i.Name, i.Type, i.Source, i.Season, i.Episode })
        })
    }))));

    public static bool NeedsChecklist(UserContribution contribution, bool beginner) =>
        beginner && contribution.MediaType.Equals("movie", StringComparison.OrdinalIgnoreCase);

    public static void ValidateChecklist(SubmissionChecklist? answers)
    {
        if (answers?.IdentityConfirmed != true)
            throw new InvalidOperationException("Confirm the release identity before submitting.");
        if (answers.AllDiscsIncluded == null || answers.ExtrasReviewed == null)
            throw new InvalidOperationException("Answer both disc and bonus-content questions.");
        if (answers.AllDiscsIncluded == false && string.IsNullOrWhiteSpace(answers.DiscExplanation))
            throw new InvalidOperationException("Explain which discs are missing and why.");
        if (answers.ExtrasReviewed == false && string.IsNullOrWhiteSpace(answers.ExtrasExplanation))
            throw new InvalidOperationException("Explain any unfinished bonus identification, or that no extras were found.");
        if (answers.DiscExplanation.Length > 2000 || answers.ExtrasExplanation.Length > 2000)
            throw new InvalidOperationException("Keep each explanation within 2,000 characters.");
    }

    private static string Actor(ClaimsPrincipal actor) =>
        actor.Identity?.IsAuthenticated == true && actor.FindFirstValue(ClaimTypes.NameIdentifier) is { Length: > 0 } id
            ? id : throw new UnauthorizedAccessException();

    public async Task SubmitAsync(int id, ClaimsPrincipal actor, SubmissionChecklist answers, string signature, bool prepareForBoxset = false, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(() => this.SubmitCoreAsync(id, actor, answers, signature, prepareForBoxset, token));
    }

    private async Task SubmitCoreAsync(int id, ClaimsPrincipal actor, SubmissionChecklist answers, string signature, bool prepareForBoxset, CancellationToken token)
    {
        var owner = Actor(actor);
        var beginner = await policy.IsBeginnerAsync(owner, token);
        await using var db = await factory.CreateDbContextAsync(token);
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token) : null;
        var query = db.Database.IsSqlServer()
            ? db.UserContributions.FromSqlInterpolated($"SELECT * FROM [UserContributions] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id} AND [UserId] = {owner}")
            : db.UserContributions;
        var contribution = await query.Include(c => c.Discs).ThenInclude(d => d.Items)
            .SingleOrDefaultAsync(c => c.Id == id && c.UserId == owner, token) ?? throw new UnauthorizedAccessException();
        if (contribution.Status == UserContributionStatus.ReadyForReview)
            return;
        if (!contribution.Status.IsEditableByOwner())
            throw new InvalidOperationException("This contribution cannot currently be submitted.");
        if (Signature(contribution) != signature)
            throw new InvalidOperationException("The contribution changed. Reload this review and check the current contents.");
        await this.ValidateAsync(contribution, token);
        if (NeedsChecklist(contribution, beginner))
        {
            ValidateChecklist(answers);
            var review = new ContributionSubmissionReview
            {
                ContributionId = id,
                UserId = owner,
                Created = DateTimeOffset.UtcNow,
                SubmittedAt = prepareForBoxset ? null : DateTimeOffset.UtcNow,
                IdentityConfirmed = true,
                AllDiscsIncluded = answers.AllDiscsIncluded!.Value,
                ExtrasReviewed = answers.ExtrasReviewed!.Value,
                DiscExplanation = answers.AllDiscsIncluded == false ? answers.DiscExplanation.Trim() : "",
                ExtrasExplanation = answers.ExtrasReviewed == false ? answers.ExtrasExplanation.Trim() : "",
                ContentSignature = signature
            };
            db.ContributionSubmissionReviews.Add(review);
            if (!prepareForBoxset)
                AddReviewHistory(db, review, owner);
        }
        if (prepareForBoxset && contribution.BoxsetId == null)
            throw new InvalidOperationException("This contribution is not part of a boxset.");
        if (!prepareForBoxset)
            SetSubmitted(db, contribution, owner);
        await db.SaveChangesAsync(token);
        if (transaction != null)
            await transaction.CommitAsync(token);
        if (!prepareForBoxset)
            await this.NotifyAsync(db, contribution, token);
    }

    public async Task SubmitBoxsetAsync(int id, ClaimsPrincipal actor, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        await db.Database.CreateExecutionStrategy().ExecuteAsync(() => this.SubmitBoxsetCoreAsync(id, actor, token));
    }

    private async Task SubmitBoxsetCoreAsync(int id, ClaimsPrincipal actor, CancellationToken token)
    {
        var owner = Actor(actor);
        var beginner = await policy.IsBeginnerAsync(owner, token);
        await using var db = await factory.CreateDbContextAsync(token);
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, token) : null;
        var query = db.Database.IsSqlServer()
            ? db.UserContributionBoxsets.FromSqlInterpolated($"SELECT * FROM [UserContributionBoxsets] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id} AND [UserId] = {owner}")
            : db.UserContributionBoxsets;
        var boxset = await query.Include(b => b.Members).ThenInclude(m => m.Disc!)
            .ThenInclude(d => d.UserContribution).ThenInclude(c => c.Discs).ThenInclude(d => d.Items)
            .SingleOrDefaultAsync(b => b.Id == id && b.UserId == owner, token) ?? throw new UnauthorizedAccessException();
        if (boxset.Status == UserContributionStatus.ReadyForReview)
            return;
        if (!boxset.Status.IsEditableByOwner())
            throw new InvalidOperationException("This boxset cannot currently be submitted.");
        foreach (var validator in boxsetValidators)
        {
            var result = await validator.Validate(boxset, token);
            if (result.IsFailed)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Message)));
        }
        var members = boxset.Members.Where(m => m.Disc != null).Select(m => m.Disc!.UserContribution).DistinctBy(c => c.Id).ToArray();
        foreach (var member in members)
        {
            if (member.UserId != owner || (!member.Status.IsEditableByOwner() && member.Status != UserContributionStatus.ReadyForReview))
                throw new InvalidOperationException("Each new member contribution must be yours and editable before submitting the boxset.");
            // Matching is required by import. Never mutate the release identity after its checks were confirmed.
            if (member.ReleaseSlug != boxset.Slug)
                throw new InvalidOperationException("A member release slug does not match the boxset. Edit the member release before reviewing it.");
            await this.ValidateAsync(member, token);
            if (member.Status != UserContributionStatus.ReadyForReview && NeedsChecklist(member, beginner))
            {
                var latest = await db.ContributionSubmissionReviews.Where(r => r.ContributionId == member.Id)
                    .OrderByDescending(r => r.Id).FirstOrDefaultAsync(token);
                if (latest == null || latest.SubmittedAt != null || latest.ContentSignature != Signature(member))
                    throw new InvalidOperationException("Review the current checks for each movie contribution before submitting this boxset.");
                latest.SubmittedAt = DateTimeOffset.UtcNow;
                AddReviewHistory(db, latest, owner);
            }
        }
        boxset.Status = UserContributionStatus.ReadyForReview;
        foreach (var member in members.Where(m => m.Status != UserContributionStatus.ReadyForReview))
            SetSubmitted(db, member, owner);
        await db.SaveChangesAsync(token);
        if (transaction != null)
            await transaction.CommitAsync(token);
    }

    private static void AddReviewHistory(SqlServerDataContext db, ContributionSubmissionReview review, string owner) =>
        db.ContributionHistory.Add(new()
        {
            ContributionId = review.ContributionId,
            UserId = owner,
            TimeStamp = review.SubmittedAt!.Value,
            Type = ContributionHistoryType.SubmissionReview,
            Description = $"Submission review (checklist v{review.Version}). Release identity confirmed.\n\n" +
                $"All package discs included: {review.AllDiscsIncluded}.\n{System.Net.WebUtility.HtmlEncode(review.DiscExplanation)}\n\n" +
                $"Bonus content reviewed: {review.ExtrasReviewed}.\n{System.Net.WebUtility.HtmlEncode(review.ExtrasExplanation)}"
        });

    private async Task ValidateAsync(UserContribution contribution, CancellationToken token)
    {
        foreach (var validator in validators)
        {
            var result = await validator.Validate(contribution, token);
            if (result.IsFailed)
                throw new InvalidOperationException(string.Join(" ", result.Errors.Select(e => e.Message)));
        }
    }

    private static void SetSubmitted(SqlServerDataContext db, UserContribution contribution, string owner)
    {
        var old = contribution.Status;
        contribution.Status = UserContributionStatus.ReadyForReview;
        db.ContributionHistory.Add(new()
        {
            ContributionId = contribution.Id,
            UserId = owner,
            TimeStamp = DateTimeOffset.UtcNow,
            Type = ContributionHistoryType.StatusChanged,
            Description = $"Status changed from **{old}** to **ReadyForReview**"
        });
    }

    private async Task NotifyAsync(SqlServerDataContext db, UserContribution contribution, CancellationToken token)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == contribution.UserId, token);
        try { await notifications.NotifyContributionCreatedAsync(contribution, user?.Email, user?.UserName, token); }
        catch (Exception ex) { logger.LogError(ex, "Failed to send submission notification for contribution {Id}", contribution.Id); }
    }
}
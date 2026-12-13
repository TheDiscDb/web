using Microsoft.EntityFrameworkCore;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Web;

public sealed record AccessGranted<T>(T Entity) where T : class;
public sealed record AccessInvalidId;
public sealed record AccessNotFound;
public sealed record AccessForbidden;
public sealed record AccessReadOnly(string Reason);

/// <summary>
/// Outcome of checking whether the signed-in user may edit a contribution or boxset.
/// </summary>
public union OwnerAccess<T>(AccessGranted<T>, AccessInvalidId, AccessNotFound, AccessForbidden, AccessReadOnly)
    where T : class;

/// <summary>
/// Ownership and editability checks shared by the contribution and boxset image endpoints.
/// </summary>
public static class ContributionAccess
{
    public static async Task<OwnerAccess<UserContribution>> LoadContributionForImageEdit(
        SqlServerDataContext db,
        IdEncoder idEncoder,
        string contributionId,
        string? userId,
        CancellationToken cancellationToken)
    {
        int decodedId = idEncoder.Decode(contributionId);
        if (decodedId == 0)
            return new AccessInvalidId();

        var contribution = await db.UserContributions
            .FirstOrDefaultAsync(c => c.Id == decodedId, cancellationToken);

        return CheckImageEdit(contribution, userId);
    }

    public static async Task<OwnerAccess<UserContributionBoxset>> LoadBoxsetForImageEdit(
        SqlServerDataContext db,
        IdEncoder idEncoder,
        string boxsetId,
        string? userId,
        CancellationToken cancellationToken)
    {
        int decodedId = idEncoder.Decode(boxsetId);
        if (decodedId == 0)
            return new AccessInvalidId();

        var boxset = await db.UserContributionBoxsets
            .FirstOrDefaultAsync(b => b.Id == decodedId, cancellationToken);

        return CheckImageEdit(boxset, userId);
    }

    public static OwnerAccess<UserContribution> CheckImageEdit(UserContribution? contribution, string? userId)
    {
        if (contribution == null)
            return new AccessNotFound();

        if (string.IsNullOrEmpty(userId) || contribution.UserId != userId)
            return new AccessForbidden();

        if (contribution.IsExistingRelease)
            return new AccessReadOnly("Release images are read-only when adding missing discs.");

        if (!contribution.Status.IsEditableByOwner())
            return new AccessReadOnly($"Cannot edit images for a contribution with status '{contribution.Status}'.");

        return new AccessGranted<UserContribution>(contribution);
    }

    public static OwnerAccess<UserContributionBoxset> CheckImageEdit(UserContributionBoxset? boxset, string? userId)
    {
        if (boxset == null)
            return new AccessNotFound();

        if (string.IsNullOrEmpty(userId) || boxset.UserId != userId)
            return new AccessForbidden();

        if (!boxset.Status.IsEditableByOwner())
            return new AccessReadOnly($"Cannot edit images for a boxset with status '{boxset.Status}'.");

        return new AccessGranted<UserContributionBoxset>(boxset);
    }

    /// <summary>
    /// Maps a denied outcome to its HTTP result. <paramref name="entityName"/> is the
    /// capitalized noun used in messages ("Contribution" or "Boxset").
    /// </summary>
    public static IResult ToDeniedResult<T>(OwnerAccess<T> access, string entityName) where T : class => access switch
    {
        AccessInvalidId => TypedResults.BadRequest($"Invalid {entityName.ToLowerInvariant()} ID."),
        AccessNotFound => TypedResults.NotFound($"{entityName} not found."),
        AccessForbidden => TypedResults.Forbid(),
        AccessReadOnly(var reason) => TypedResults.BadRequest(reason),
        AccessGranted<T> => throw new InvalidOperationException("Access was granted; there is no denied result."),
        null => throw new InvalidOperationException("Access outcome has no value."),
    };
}

using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services;

public class ContributorPolicyOptions
{
    public int EstablishedImportThreshold { get; set; } = 5;
}

public class ContributorPolicyService(IDbContextFactory<SqlServerDataContext> factory, IOptions<ContributorPolicyOptions> options)
{
    public async Task<bool> IsBeginnerAsync(string userId, CancellationToken token = default)
    {
        await using var db = await factory.CreateDbContextAsync(token);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, token);
        if (user == null)
            return true;
        if (user.EstablishedAt == null &&
            await db.UserContributions.CountAsync(c => c.UserId == userId && c.Status == UserContributionStatus.Imported, token) >= options.Value.EstablishedImportThreshold)
        {
            user.EstablishedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(token);
        }
        return user.ExperienceOverride switch
        {
            ContributorExperienceOverride.Beginner => true,
            ContributorExperienceOverride.Established => false,
            _ => user.EstablishedAt == null
        };
    }

    public async Task UpdateAsync(ClaimsPrincipal actor, string userId, ContributorExperienceOverride experience, bool trusted, CancellationToken token = default)
    {
        var actorId = actor.FindFirstValue(ClaimTypes.NameIdentifier);
        if (actor.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(actorId) || !actor.IsInRole(DefaultRoles.Administrator))
            throw new UnauthorizedAccessException();
        if (!Enum.IsDefined(experience))
            throw new ArgumentOutOfRangeException(nameof(experience));
        await using var db = await factory.CreateDbContextAsync(token);
        var user = await db.Users.SingleAsync(u => u.Id == userId, token);
        if (user.ExperienceOverride == experience && user.IsTrustedContributor == trusted)
            return;
        db.ContributorPolicyAudits.Add(new()
        {
            UserId = userId,
            ActorId = actorId,
            Created = DateTimeOffset.UtcNow,
            Description = $"Experience override: {user.ExperienceOverride} -> {experience}; trusted: {user.IsTrustedContributor} -> {trusted}. Trust does not bypass review."
        });
        user.ExperienceOverride = experience;
        user.IsTrustedContributor = trusted;
        await db.SaveChangesAsync(token);
    }
}
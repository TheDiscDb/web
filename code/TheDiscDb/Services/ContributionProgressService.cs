using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services;

public class ContributionProgressQuery(IDbContextFactory<SqlServerDataContext> factory, IdEncoder encoder, TimeProvider? clock = null)
{
    public const int PageSize = 20;

    private static string? Owner(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier) : null;

    public async Task<ContributionProgress> GetAsync(ClaimsPrincipal user, int page = 0, CancellationToken token = default)
    {
        var owner = Owner(user);
        if (string.IsNullOrEmpty(owner))
            return ContributionProgress.Empty;
        page = Math.Clamp(page, 0, 100000);
        await using var db = await factory.CreateDbContextAsync(token);
        var recent = (clock ?? TimeProvider.System).GetUtcNow().AddDays(-30);
        var contributions = db.UserContributions.Where(c => c.UserId == owner &&
            (c.Status == UserContributionStatus.ChangesRequested || c.Status == UserContributionStatus.Pending))
            .Select(c => new QueueRow
            {
                Id = c.Id,
                IsBoxset = false,
                Name = c.Title != null && c.Title != "" && c.ReleaseTitle != null && c.ReleaseTitle != "" && c.Title != c.ReleaseTitle
                    ? c.Title + " - " + c.ReleaseTitle : c.ReleaseTitle != null && c.ReleaseTitle != "" ? c.ReleaseTitle : c.Title ?? "Untitled release",
                Created = c.Created,
                Priority = c.Status == UserContributionStatus.ChangesRequested ? 0 : c.Discs.Any() ? 1 : c.Created >= recent ? 2 : 3
            });
        var boxsets = db.UserContributionBoxsets.Where(b => b.UserId == owner &&
            (b.Status == UserContributionStatus.ChangesRequested || b.Status == UserContributionStatus.Pending))
            .Select(b => new QueueRow
            {
                Id = b.Id,
                IsBoxset = true,
                Name = b.Title,
                Created = b.Created,
                Priority = b.Status == UserContributionStatus.ChangesRequested ? 0 :
                    b.Members.Any(m => m.Disc != null || m.ExistingDiscPath != null) ? 1 : b.Created >= recent ? 2 : 3
            });
        var queue = contributions.Concat(boxsets);
        var state = await queue.Select(r => new { r.Id, r.IsBoxset, NeedsRevision = r.Priority == 0 }).ToListAsync(token);
        var revisions = state.Count(r => r.NeedsRevision);
        var pending = state.Count - revisions;
        // Membership and revision status matter; draft edits and age-based priority changes do not.
        var version = string.Join("|", state.OrderBy(r => r.IsBoxset).ThenBy(r => r.Id)
            .Select(r => FormattableString.Invariant($"{r.IsBoxset}:{r.Id}:{r.NeedsRevision}")));
        var rows = await queue.OrderBy(r => r.Priority).ThenByDescending(r => r.Created)
            .ThenBy(r => r.IsBoxset).ThenBy(r => r.Id).Skip(page * PageSize).Take(PageSize + 1).ToListAsync(token);
        return new(revisions, pending, rows.Take(PageSize).Select(r =>
            new ContributionWorkItem(encoder.Encode(r.Id), r.IsBoxset, r.Name, r.Priority, r.Created)).ToArray(), rows.Count > PageSize)
        {
            DismissalScope = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner))),
            WorkVersion = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(version)))
        };
    }

    public async Task<bool> NeedsRevisionAsync(ClaimsPrincipal user, string id, bool isBoxset, CancellationToken token = default)
    {
        var owner = Owner(user);
        if (string.IsNullOrEmpty(owner))
            return false;
        int decoded;
        try { decoded = encoder.Decode(id); }
        catch (InvalidOperationException) { return false; }
        await using var db = await factory.CreateDbContextAsync(token);
        return isBoxset
            ? await db.UserContributionBoxsets.AnyAsync(b => b.Id == decoded && b.UserId == owner && b.Status == UserContributionStatus.ChangesRequested, token)
            : await db.UserContributions.AnyAsync(c => c.Id == decoded && c.UserId == owner && c.Status == UserContributionStatus.ChangesRequested, token);
    }

    private class QueueRow
    {
        public int Id { get; set; }
        public bool IsBoxset { get; set; }
        public string Name { get; set; } = "";
        public DateTimeOffset Created { get; set; }
        public int Priority { get; set; }
    }
}

public class ServerContributionProgressService(
    AuthenticationStateProvider authentication, ContributionProgressQuery query, ContributorPolicyService policy) : IContributionProgressService
{
    public async Task<ContributionProgress> GetAsync(int page = 0, CancellationToken cancellationToken = default) =>
        await query.GetAsync((await authentication.GetAuthenticationStateAsync()).User, page, cancellationToken);
    public async Task<ContributorCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        var user = (await authentication.GetAuthenticationStateAsync()).User;
        var id = user.Identity?.IsAuthenticated == true ? user.FindFirstValue(ClaimTypes.NameIdentifier) : null;
        return new(string.IsNullOrEmpty(id) || await policy.IsBeginnerAsync(id, cancellationToken));
    }
    public async Task<bool> NeedsRevisionAsync(string id, bool isBoxset, CancellationToken cancellationToken = default) =>
        await query.NeedsRevisionAsync((await authentication.GetAuthenticationStateAsync()).User, id, isBoxset, cancellationToken);
}
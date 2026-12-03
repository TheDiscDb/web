using System.Security.Claims;
using TheDiscDb.Client.Services;
using TheDiscDb.Services;

namespace TheDiscDb.Endpoints;

public static class ContributionProgressEndpoints
{
    public static void MapContributionProgress(this WebApplication app)
    {
        var group = app.MapGroup("/api/contribution-progress").RequireAuthorization();
        group.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store, private";
            if (string.IsNullOrEmpty(context.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier)))
                return Results.Unauthorized();
            return await next(context);
        });
        group.MapGet("", (ClaimsPrincipal user, ContributionProgressQuery query, int? page, CancellationToken token) =>
            query.GetAsync(user, page ?? 0, token));
        group.MapGet("/capabilities", async (ClaimsPrincipal user, ContributorPolicyService policy, CancellationToken token) =>
            new ContributorCapabilities(await policy.IsBeginnerAsync(user.FindFirstValue(ClaimTypes.NameIdentifier)!, token)));
        group.MapGet("/revision/{id}", (string id, bool isBoxset, ClaimsPrincipal user, ContributionProgressQuery query, CancellationToken token) =>
            query.NeedsRevisionAsync(user, id, isBoxset, token));
    }
}
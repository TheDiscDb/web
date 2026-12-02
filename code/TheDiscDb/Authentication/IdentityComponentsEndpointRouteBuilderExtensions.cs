using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Primitives;
using TheDiscDb.Web.Data;
using TheDiscDb.Web.Authentication;

namespace Microsoft.AspNetCore.Routing
{
    internal static class IdentityComponentsEndpointRouteBuilderExtensions
    {
        public const string LoginCallbackAction = "LoginCallback";
        public const string LinkLoginCallbackAction = "LinkLoginCallback";

        // These endpoints are required by the Identity Razor components defined in the /Components/Account/Pages directory of this project.
        public static IEndpointConventionBuilder MapAdditionalIdentityEndpoints(this IEndpointRouteBuilder endpoints)
        {
            ArgumentNullException.ThrowIfNull(endpoints);

            var accountGroup = endpoints.MapGroup("/Account");

            var localOptions = endpoints.ServiceProvider.GetRequiredService<LocalDevelopmentAuthenticationOptions>();
            if (localOptions.Enabled)
            {
                accountGroup.MapPost("/LocalLogin", async (
                    HttpContext context,
                    [FromServices] IHostEnvironment environment,
                    [FromServices] LocalDevelopmentSignIn localSignIn,
                    [FromServices] ILogger<LocalDevelopmentSignIn> logger,
                    [FromForm] string persona,
                    [FromForm] string? returnUrl) =>
                {
                    if (!localOptions.Allows(context, environment))
                    {
                        logger.LogWarning("Rejected nonlocal development sign-in request.");
                        return Results.StatusCode(StatusCodes.Status403Forbidden);
                    }

                    if (!LocalDevelopmentSignIn.IsPersona(persona))
                    {
                        logger.LogWarning("Rejected unknown local sign-in persona.");
                        return Results.BadRequest("Unknown local development persona.");
                    }

                    var redirect = string.IsNullOrEmpty(returnUrl) ? "~/" : returnUrl;
                    if (!RedirectHttpResult.IsLocalUrl(redirect))
                    {
                        logger.LogWarning("Rejected nonlocal development sign-in return URL.");
                        return Results.BadRequest("Return URL must be local.");
                    }

                    await localSignIn.SignInAsync(persona);
                    logger.LogInformation("Signed in as local development {Persona}.", persona);
                    return Results.LocalRedirect(redirect);
                });
            }

            accountGroup.MapPost("/PerformExternalLogin", (
                HttpContext context,
                [FromServices] SignInManager<TheDiscDbUser> signInManager,
                [FromForm] string provider,
                [FromForm] string returnUrl) =>
            {
                IEnumerable<KeyValuePair<string, StringValues>> query = [
                    new("ReturnUrl", returnUrl),
                    new("Action", LoginCallbackAction)];

                var redirectUrl = UriHelper.BuildRelative(
                    context.Request.PathBase,
                    "/Account/ExternalLogin",
                    QueryString.Create(query));

                var properties = signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
                return TypedResults.Challenge(properties, [provider]);
            });

            accountGroup.MapPost("/Logout", async (
                ClaimsPrincipal user,
                [FromServices] SignInManager<TheDiscDbUser> signInManager,
                [FromForm] string returnUrl) =>
            {
                await signInManager.SignOutAsync();
                return TypedResults.LocalRedirect($"~/{returnUrl}");
            }).DisableAntiforgery();

            var manageGroup = accountGroup.MapGroup("/Manage").RequireAuthorization();

            manageGroup.MapPost("/LinkExternalLogin", async (
                HttpContext context,
                [FromServices] SignInManager<TheDiscDbUser> signInManager,
                [FromForm] string provider) =>
            {
                // Clear the existing external cookie to ensure a clean login process
                await context.SignOutAsync(IdentityConstants.ExternalScheme);

                var redirectUrl = UriHelper.BuildRelative(
                    context.Request.PathBase,
                    "/Account/Manage/ExternalLogins",
                    QueryString.Create("Action", LinkLoginCallbackAction));

                var properties = signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl, signInManager.UserManager.GetUserId(context.User));
                return TypedResults.Challenge(properties, [provider]);
            });

            return accountGroup;
        }
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Web.Authentication;

public sealed class LocalDevelopmentSignIn(
    UserManager<TheDiscDbUser> users,
    RoleManager<IdentityRole> roles,
    SignInManager<TheDiscDbUser> signInManager)
{
    public static void Register(IServiceCollection services, LocalDevelopmentAuthenticationOptions options)
    {
        services.AddSingleton(options);
        if (!options.Enabled)
        {
            return;
        }

        services.AddScoped<LocalDevelopmentSignIn>();
        services.AddDataProtection().SetApplicationName($"TheDiscDb.LocalDevelopment.{options.WorktreeId}");
        services.ConfigureApplicationCookie(cookie =>
        {
            cookie.Cookie.Name = $".TheDiscDb.LocalDevelopment.{options.WorktreeId}";
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            var validateSecurityStamp = cookie.Events.OnValidatePrincipal;
            cookie.Events.OnValidatePrincipal = async context =>
            {
                var environment = context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
                if (context.Principal?.HasClaim(LocalDevelopmentAuthenticationOptions.SessionClaim, options.WorktreeId) == true
                    && !options.Allows(context.HttpContext, environment))
                {
                    context.RejectPrincipal();
                    return;
                }

                await validateSecurityStamp(context);
            };
        });
        // Security-stamp renewal regenerates claims, so retain the local-session marker.
        services.AddScoped<IUserClaimsPrincipalFactory<TheDiscDbUser>, LocalDevelopmentClaimsPrincipalFactory>();
    }

    public static bool IsPersona(string persona) => persona is "contributor" or "administrator";

    public async Task SignInAsync(string persona)
    {
        if (!IsPersona(persona))
        {
            throw new ArgumentException("Unknown local development persona.", nameof(persona));
        }

        var user = await GetOrCreateUserAsync(persona);
        await signInManager.SignInAsync(user, isPersistent: false);
    }

    internal async Task<TheDiscDbUser> GetOrCreateUserAsync(string persona)
    {
        if (!IsPersona(persona))
        {
            throw new ArgumentException("Unknown local development persona.", nameof(persona));
        }

        var id = $"local-development-{persona}";
        var email = $"{id}@thediscdb.invalid";
        var user = await users.FindByIdAsync(id);
        var byName = await users.FindByNameAsync(id);
        var byEmail = await users.FindByEmailAsync(email);
        if ((byName is not null && byName.Id != id) || (byEmail is not null && byEmail.Id != id))
        {
            throw new InvalidOperationException("A reserved local development account conflicts with an existing user.");
        }

        if (user is null)
        {
            user = new TheDiscDbUser { Id = id, UserName = id, Email = email, EmailConfirmed = true };
            EnsureSucceeded(await users.CreateAsync(user), "create local development user");
        }
        else if (user.UserName != id || user.Email != email
            || await users.HasPasswordAsync(user) || (await users.GetLoginsAsync(user)).Count != 0)
        {
            throw new InvalidOperationException("The reserved local development identity is not a synthetic account.");
        }

        var expectedRole = persona == "administrator" ? DefaultRoles.Administrator : DefaultRoles.Contributor;
        if (!await roles.RoleExistsAsync(expectedRole))
        {
            EnsureSucceeded(await roles.CreateAsync(new IdentityRole(expectedRole)), "create local development role");
        }

        var currentRoles = await users.GetRolesAsync(user);
        var unexpectedRoles = currentRoles.Where(role => role != expectedRole).ToArray();
        if (unexpectedRoles.Length > 0)
        {
            EnsureSucceeded(await users.RemoveFromRolesAsync(user, unexpectedRoles), "remove unexpected local user roles");
        }

        if (!currentRoles.Contains(expectedRole))
        {
            EnsureSucceeded(await users.AddToRoleAsync(user, expectedRole), "assign local development role");
        }

        return user;
    }

    private static void EnsureSucceeded(IdentityResult result, string operation)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Could not {operation}: {string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"))}");
        }
    }
}

internal sealed class LocalDevelopmentClaimsPrincipalFactory(
    UserManager<TheDiscDbUser> users,
    RoleManager<IdentityRole> roles,
    Microsoft.Extensions.Options.IOptions<IdentityOptions> identityOptions,
    LocalDevelopmentAuthenticationOptions localOptions)
    : UserClaimsPrincipalFactory<TheDiscDbUser, IdentityRole>(users, roles, identityOptions)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(TheDiscDbUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        if (user.Id is "local-development-contributor" or "local-development-administrator")
        {
            identity.AddClaim(new Claim(LocalDevelopmentAuthenticationOptions.SessionClaim, localOptions.WorktreeId));
        }

        return identity;
    }
}

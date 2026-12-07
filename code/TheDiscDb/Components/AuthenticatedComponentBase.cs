using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components;

/// <summary>
/// Base component for pages that need the currently-authenticated user. Centralises
/// the cascading authentication state + <see cref="UserManager{T}"/> wiring
/// and the user-id lookup that was previously duplicated across the edit/review pages.
/// </summary>
public abstract class AuthenticatedComponentBase : ComponentBase
{
    [Inject]
    protected UserManager<TheDiscDbUser> UserManager { get; set; } = null!;

    [CascadingParameter]
    public Task<AuthenticationState> AuthenticationState { get; set; } = null!;

    /// <summary>
    /// Resolves the id of the currently-authenticated user, or <c>null</c> when no
    /// user is signed in.
    /// </summary>
    protected async Task<string?> GetCurrentUserIdAsync()
    {
        var authState = await AuthenticationState;
        return UserManager.GetUserId(authState.User);
    }
}

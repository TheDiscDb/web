using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Boxset;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Contribute;

[Authorize]
public partial class BoxsetReview : ComponentBase
{
    [Inject] private ContributionSubmissionService Submission { get; set; } = null!;
    [Parameter]
    public string BoxsetId { get; set; } = string.Empty;

    [Inject]
    IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;

    [Inject]
    IdEncoder IdEncoder { get; set; } = null!;

    [Inject]
    IEnumerable<IBoxsetValidation> Validators { get; set; } = null!;

    [Inject]
    UserManager<TheDiscDbUser> UserManager { get; set; } = null!;

    [Inject]
    NavigationManager Navigation { get; set; } = null!;

    [CascadingParameter]
    private Task<Microsoft.AspNetCore.Components.Authorization.AuthenticationState>? AuthState { get; set; }

    private UserContributionBoxset? Boxset;
    private Dictionary<string, Result> Results = new();
    private bool isLoading = true;
    private bool isSubmitting;
    private string? errorMessage;

    private bool PassedValidation => Results.Values.All(r => r.IsSuccess);

    private async Task<string?> GetCurrentUserIdAsync()
    {
        if (AuthState == null) return null;
        var state = await AuthState;
        var user = state.User;
        return UserManager.GetUserId(user);
    }

    protected override async Task OnInitializedAsync()
    {
        isLoading = true;

        var userId = await GetCurrentUserIdAsync();
        if (string.IsNullOrEmpty(userId))
        {
            isLoading = false;
            return;
        }

        var decodedId = IdEncoder.Decode(BoxsetId);
        await using var db = await DbFactory.CreateDbContextAsync();

        Boxset = await db.UserContributionBoxsets
            .Include(b => b.Members)
                .ThenInclude(m => m.Disc!)
                    .ThenInclude(d => d.UserContribution)
            .FirstOrDefaultAsync(b => b.Id == decodedId && b.UserId == userId);

        if (Boxset != null)
        {
            foreach (var validator in Validators)
            {
                var result = await validator.Validate(Boxset, CancellationToken.None);
                Results[validator.DisplayName] = result;
            }
        }

        isLoading = false;
    }

    private async Task HandleSubmit()
    {
        if (Boxset == null || !PassedValidation) return;

        isSubmitting = true;
        errorMessage = null;

        try
        {
            var userId = await GetCurrentUserIdAsync();
            if (string.IsNullOrEmpty(userId)) return;

            await this.Submission.SubmitBoxsetAsync(this.Boxset.Id, (await this.AuthState!).User);
            Navigation.NavigateTo("/contribute/my?submitted=true");
        }
        catch (InvalidOperationException ex) { errorMessage = ex.Message; }
        catch (Exception)
        {
            errorMessage = "An unexpected error occurred. Please try again.";
        }
        finally
        {
            isSubmitting = false;
        }
    }
}
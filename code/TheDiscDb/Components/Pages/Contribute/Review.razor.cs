using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Syncfusion.Blazor.Buttons;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;
using System.Security.Claims;
using Microsoft.AspNetCore.Components.Authorization;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Components.Pages.Contribute;

[Authorize]
public partial class Review : ComponentBase, IAsyncDisposable
{
    [Parameter]
    public string? ContributionId { get; set; }
    [Parameter, SupplyParameterFromQuery] public bool PrepareForBoxset { get; set; }
    [CascadingParameter] private Task<AuthenticationState> AuthState { get; set; } = null!;
    [Inject] private ContributorPolicyService Policy { get; set; } = null!;
    [Inject] private ContributionSubmissionService Submission { get; set; } = null!;
    private SubmissionChecklist checklist = new();
    private ContributionSubmissionReview? previousReview;
    private bool beginner;
    private bool submitting;
    private string? error;
    private string signature = "";

    [Inject]
    public IEnumerable<IContributionValidation>? Validators { get; set; }

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;

    [Inject]
    private IdEncoder IdEncoder { get; set; } = null!;

    [Inject]
    private ILogger<Review> Logger { get; set; } = null!;

    UserContribution? Contribution { get; set; }
    Dictionary<IContributionValidation, Result> Results { get; set; } = new Dictionary<IContributionValidation, Result>();
    private SqlServerDataContext database = default!;
    private readonly CancellationTokenSource cts = new();
    private CancellationToken ComponentCt => this.cts.Token;

    private bool PassedValidation => this.Results.Values.All(r => r.IsSuccess);
    private bool IsSubmitForReviewButtonDisabled => !PassedValidation || this.submitting || this.Contribution?.Status.IsEditableByOwner() != true;

    protected override async Task OnInitializedAsync()
    {
        if (DbFactory != null && IdEncoder != null)
        {
            var decodedId = this.IdEncoder.Decode(ContributionId!);
            this.database = await DbFactory.CreateDbContextAsync(this.ComponentCt);
            var user = (await this.AuthState).User;
            var owner = user.FindFirstValue(ClaimTypes.NameIdentifier);
            if (user.Identity?.IsAuthenticated != true || string.IsNullOrEmpty(owner))
                return;
            this.Contribution = await database.UserContributions
                .Include(uc => uc.Discs)
                    .ThenInclude(d => d.Items)
                .Include(uc => uc.Boxset)
                .FirstOrDefaultAsync(uc => uc.Id == decodedId && uc.UserId == owner, this.ComponentCt);

            if (this.Contribution?.Boxset != null)
            {
                this.Contribution.Boxset.EncodedId = this.IdEncoder.Encode(this.Contribution.Boxset.Id);
            }

            if (this.Contribution != null)
            {
                this.Contribution.EncodedId = this.IdEncoder.Encode(this.Contribution.Id);
                this.beginner = ContributionSubmissionService.NeedsChecklist(this.Contribution, await this.Policy.IsBeginnerAsync(owner, this.ComponentCt));
                this.signature = ContributionSubmissionService.Signature(this.Contribution);
                this.previousReview = await database.ContributionSubmissionReviews.Where(r => r.ContributionId == decodedId)
                    .OrderByDescending(r => r.Id).FirstOrDefaultAsync(this.ComponentCt);
                foreach (var validator in Validators!)
                {
                    var validationResult = await validator.Validate(this.Contribution, this.ComponentCt);
                    this.Results[validator] = validationResult;
                }
            }
        }
    }

    string GetResultCssClass(IContributionValidation validator)
    {
        if (this.Results.TryGetValue(validator, out var result))
        {
            if (result.IsSuccess)
            {
                return "validation-success";
            }
            else
            {
                return "validation-failure";
            }
        }

        return "";
    }

    IconName GetIcon(IContributionValidation validator)
    {
        if (this.Results.TryGetValue(validator, out var result))
        {
            if (result.IsSuccess)
            {
                return IconName.CircleCheck;
            }
            else
            {
                return IconName.CircleClose;
            }
        }
        return IconName.Circle;
    }

    string GetFailureSummary(IContributionValidation validator)
    {
        if (this.Results.TryGetValue(validator, out var result))
        {
            if (result.IsFailed)
            {
                var error = result.Errors.FirstOrDefault();
                if (error != null)
                {
                    return error.Message;
                }
            }
        }

        return "";
    }

    private async Task SubmitContribution(Microsoft.AspNetCore.Components.Web.MouseEventArgs args)
    {
        if (this.Contribution == null || this.submitting)
            return;
        this.submitting = true;
        this.error = null;
        try
        {
            await this.Submission.SubmitAsync(this.Contribution.Id, (await this.AuthState).User,
                this.checklist, this.signature, this.PrepareForBoxset, this.ComponentCt);
            this.NavigationManager.NavigateTo(this.PrepareForBoxset && this.Contribution.BoxsetId is int boxset
                ? $"/contribution/boxset/{this.IdEncoder.Encode(boxset)}/review" : "/contribute/my?submitted=true");
        }
        catch (InvalidOperationException ex) { this.error = ex.Message; }
        catch (UnauthorizedAccessException) { this.error = "You cannot submit this contribution."; }
        catch (Exception ex) { this.Logger.LogError(ex, "Contribution submission failed"); this.error = "Submission failed. Reload the review before trying again."; }
        finally { this.submitting = false; }
    }

    public async ValueTask DisposeAsync()
    {
        this.cts.Cancel();
        this.cts.Dispose();
        if (database != null)
            await database.DisposeAsync();
    }
}
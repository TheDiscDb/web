using FluentResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Syncfusion.Blazor.Buttons;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Validation.Contribution;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Contribute;

[Authorize]
public partial class Review : ComponentBase, IAsyncDisposable
{
    [Parameter]
    public string? ContributionId { get; set; }

    [Inject]
    public IEnumerable<IContributionValidation>? Validators { get; set; }

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;

    [Inject]
    private IdEncoder IdEncoder { get; set; } = null!;

    [Inject]
    private IContributionHistoryService HistoryService { get; set; } = null!;

    [Inject]
    private IContributionNotificationService NotificationService { get; set; } = null!;

    [Inject]
    private UserManager<TheDiscDbUser> UserManager { get; set; } = null!;

    [Inject]
    private ILogger<Review> Logger { get; set; } = null!;

    [CascadingParameter]
    private Task<AuthenticationState> Authentication { get; set; } = null!;

    UserContribution? Contribution { get; set; }
    Dictionary<IContributionValidation, Result> Results { get; set; } = new Dictionary<IContributionValidation, Result>();
    private SqlServerDataContext database = default!;
    private readonly CancellationTokenSource cts = new();
    private CancellationToken ComponentCt => this.cts.Token;

    private bool PassedValidation => this.Results.Values.All(r => r.IsSuccess);
    private bool IsSubmitForReviewButtonDisabled => !PassedValidation;
    private string? submissionError;
    [Inject] private ContributionSubmissionService Submission { get; set; } = default!;
    private bool isSubmitting;

    protected override async Task OnInitializedAsync()
    {
        if (DbFactory != null && IdEncoder != null)
        {
            var decodedId = this.IdEncoder.Decode(ContributionId!);
            this.database = await DbFactory.CreateDbContextAsync(this.ComponentCt);
            var userId = UserManager.GetUserId((await Authentication).User);
            this.Contribution = await database.UserContributions
                .Include(uc => uc.Discs)
                .Include(uc => uc.Boxset)
                .FirstOrDefaultAsync(uc => uc.Id == decodedId && uc.UserId == userId, this.ComponentCt);

            if (this.Contribution?.Boxset != null)
            {
                this.Contribution.Boxset.EncodedId = this.IdEncoder.Encode(this.Contribution.Boxset.Id);
            }

            if (this.Contribution != null)
            {
                if (Contribution.IsSingleDiscAddition)
                {
                    NavigationManager.NavigateTo($"/contribution/{ContributionId}/addition", replace: true);
                    return;
                }
                this.IdEncoder.EncodeInPlace(this.Contribution);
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
        if (this.Contribution != null && !isSubmitting)
        {
            isSubmitting = true;
            try
            {
                var userId = UserManager.GetUserId((await Authentication).User);
                var result = await Submission.SubmitAsync(Contribution.Id, userId ?? string.Empty, ComponentCt);
                if (!result.Succeeded)
                {
                    submissionError = string.Join(" ", result.Errors);
                    return;
                }
                this.NavigationManager.NavigateTo("/contribute/my");
            }
            finally
            {
                isSubmitting = false;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        this.cts.Cancel();
        this.cts.Dispose();
        await database.DisposeAsync();
    }
}
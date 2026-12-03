using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Controls;

public partial class ContributionAttentionSummary : CancellableComponentBase
{
    [Inject] private IContributionProgressService ProgressService { get; set; } = null!;
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = null!;
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Parameter] public bool ShowQueue { get; set; }
    private ContributionProgress progress = ContributionProgress.Empty;
    private IQueryable<ContributionWorkItem> queueItems = Array.Empty<ContributionWorkItem>().AsQueryable();
    private bool loading = true;
    private string? error;
    private int page;

    protected override async Task OnInitializedAsync()
    {
        if ((await this.Authentication.GetAuthenticationStateAsync()).User.Identity?.IsAuthenticated == true)
            await this.Load();
        else
            this.loading = false;
    }
    private async Task Load()
    {
        this.loading = true;
        this.error = null;
        try
        {
            this.progress = await this.ProgressService.GetAsync(this.page, this.CancellationToken);
            if (this.page > 0 && this.progress.Items.Count == 0)
            {
                this.page = 0;
                this.progress = await this.ProgressService.GetAsync(0, this.CancellationToken);
            }
            this.queueItems = this.progress.Items.AsQueryable();
        }
        catch (OperationCanceledException) when (this.CancellationToken.IsCancellationRequested) { }
        catch (Exception) { this.error = "Unable to load your contributions."; }
        finally { this.loading = false; }
    }
    private async Task Previous() { if (this.page > 0) { this.page--; await this.Load(); } }
    private async Task Next() { if (this.progress.HasMore) { this.page++; await this.Load(); } }
    private void ViewRequest(ContributionWorkItem item) => this.Navigation.NavigateTo(item.ChatUrl);
    private void ReviewAndResubmit(ContributionWorkItem item) => this.Navigation.NavigateTo(item.ReviewUrl);
}
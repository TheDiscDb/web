using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;
using TheDiscDb.Client.Interop;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Controls;

public partial class ContributionReminder : ComponentBase, IAsyncDisposable
{
    [Inject] private IContributionProgressService ProgressService { get; set; } = null!;
    [Inject] private AuthenticationStateProvider Authentication { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;

    private readonly CancellationTokenSource lifetime = new();
    private ContributionReminderStorage? storage;
    private ContributionProgress progress = ContributionProgress.Empty;
    private bool loaded;
    private bool dismissed;
    private bool expanded;
    private bool disposed;
    private int refreshVersion;
    private string Summary
    {
        get
        {
            var count = this.progress.Revisions + this.progress.Pending;
            return $"{count} unfinished contribution{(count == 1 ? "" : "s")}";
        }
    }

    protected override void OnInitialized() =>
        this.Authentication.AuthenticationStateChanged += this.AuthenticationChanged;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            this.storage = new(this.JS);
            await this.Refresh();
        }
    }

    private async Task Refresh(Task<AuthenticationState>? authentication = null)
    {
        var version = ++this.refreshVersion;
        var token = this.lifetime.Token;
        this.loaded = false;
        this.expanded = false;
        this.progress = ContributionProgress.Empty;
        try
        {
            var auth = await (authentication ?? this.Authentication.GetAuthenticationStateAsync());
            if (this.disposed || version != this.refreshVersion || auth.User.Identity?.IsAuthenticated != true)
                return;
            var work = await this.ProgressService.GetAsync(cancellationToken: token);
            if (this.disposed || version != this.refreshVersion)
                return;
            var hidden = this.storage != null && await this.storage.IsDismissedAsync(work.DismissalScope, work.WorkVersion);
            if (this.disposed || version != this.refreshVersion)
                return;
            this.progress = work;
            this.dismissed = hidden;
            this.loaded = true;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            // A nonessential reminder must not interrupt movie browsing.
        }
        finally
        {
            if (!this.disposed && version == this.refreshVersion)
                this.StateHasChanged();
        }
    }

    private async void AuthenticationChanged(Task<AuthenticationState> authentication)
    {
        if (this.disposed)
            return;
        try { await this.InvokeAsync(() => this.Refresh(authentication)); }
        catch (Exception ex)
        {
            if (!this.disposed)
                await this.DispatchExceptionAsync(ex);
        }
    }

    private void Toggle() => this.expanded = !this.expanded;

    private async Task Dismiss()
    {
        this.dismissed = true;
        if (this.storage != null)
            await this.storage.DismissAsync(this.progress.DismissalScope, this.progress.WorkVersion);
    }

    public async ValueTask DisposeAsync()
    {
        this.disposed = true;
        this.refreshVersion++;
        this.Authentication.AuthenticationStateChanged -= this.AuthenticationChanged;
        await this.lifetime.CancelAsync();
        if (this.storage != null)
            await this.storage.DisposeAsync();
        this.lifetime.Dispose();
    }
}
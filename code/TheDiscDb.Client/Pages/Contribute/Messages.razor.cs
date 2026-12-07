using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using StrawberryShake;
using TheDiscDb.Client.Contributions;

namespace TheDiscDb.Client.Pages.Contribute;

[Authorize]
public partial class Messages : CancellableComponentBase
{
    [Inject]
    private IContributionClient ContributionClient { get; set; } = null!;

    [CascadingParameter]
    public Task<AuthenticationState> AuthenticationState { get; set; } = null!;

    private bool isAdmin;
    private Task<AuthenticationState>? loadedAuthenticationState;
    private (string Text, string Url)[] breadcrumbItems = [];
    private List<IGetMessageThreads_MessageThreads>? threads;
    private bool isLoading = true;
    private string? loadError;
    private bool isMarkingRead;
    private bool refreshRequired;
    private string? readError;

    private bool CanMarkAllAsRead => !isLoading && !isMarkingRead && loadError == null &&
        (refreshRequired || threads?.Any(t => t.UnreadCount > 0) == true);

    protected override async Task OnParametersSetAsync()
    {
        if (this.loadedAuthenticationState == this.AuthenticationState)
            return;
        this.loadedAuthenticationState = this.AuthenticationState;
        this.isLoading = true;
        this.loadError = null;
        var token = this.CancellationToken;
        this.isAdmin = (await this.AuthenticationState).User.IsInRole("Administrator");
        if (token.IsCancellationRequested)
            return;
        breadcrumbItems = [
            this.isAdmin ? ("Admin", "/admin") : BreadCrumbHelper.GetRootContributionLink()
        ];

        try
        {
            await this.LoadMessages(token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            loadError = "Failed to load messages. Please try again.";
        }
        finally
        {
            isLoading = false;
        }
    }

    private async Task LoadMessages(CancellationToken cancellationToken)
    {
        var result = await this.ContributionClient.GetMessageThreads.ExecuteAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!result.IsSuccessResult() || result.Data == null)
            throw new InvalidOperationException("Failed to load messages.");
        this.threads = result.Data.MessageThreads.ToList();
    }

    private async Task MarkAllAsRead()
    {
        if (!this.CanMarkAllAsRead)
            return;

        var token = this.CancellationToken;
        this.isMarkingRead = true;
        this.readError = null;
        try
        {
            if (!this.refreshRequired)
            {
                var result = await this.ContributionClient.MarkAllMessagesAsRead.ExecuteAsync(token);
                token.ThrowIfCancellationRequested();
                if (!result.IsSuccessResult() || result.Data?.MarkAllMessagesAsRead?.Boolean != true ||
                    (result.Data.MarkAllMessagesAsRead.Errors?.Any() ?? false))
                    throw new InvalidOperationException("Read acknowledgement failed.");
                this.refreshRequired = true;
            }

            await this.LoadMessages(token);
            this.refreshRequired = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            this.readError = this.refreshRequired
                ? "Messages were marked as read, but the inbox could not be refreshed. Select Refresh messages to try again."
                : "Messages could not be marked as read. Please try again.";
        }
        finally
        {
            this.isMarkingRead = false;
        }
    }

    private static string FormatTime(DateTimeOffset time)
    {
        var diff = DateTimeOffset.UtcNow - time;
        if (diff.TotalMinutes < 1) return "just now";
        if (diff.TotalHours < 1) return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalDays < 1) return $"{(int)diff.TotalHours}h ago";
        if (diff.TotalDays < 7) return $"{(int)diff.TotalDays}d ago";
        return time.ToString("MMM d, yyyy");
    }
}
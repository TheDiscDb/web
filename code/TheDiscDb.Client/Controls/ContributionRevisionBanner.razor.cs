using Microsoft.AspNetCore.Components;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Controls;

public partial class ContributionRevisionBanner : CancellableComponentBase
{
    [Inject] private IContributionProgressService Progress { get; set; } = null!;
    [Parameter, EditorRequired] public string? ContributionId { get; set; }
    [Parameter] public bool IsBoxset { get; set; }
    [Parameter] public bool ShowConversationLink { get; set; } = true;
    private bool needsRevision;
    private int version;
    private string DetailUrl => this.IsBoxset ? $"/contribution/boxset/{this.ContributionId}" : $"/contribution/{this.ContributionId}";
    protected override async Task OnParametersSetAsync()
    {
        var current = ++this.version;
        this.needsRevision = false;
        if (string.IsNullOrEmpty(this.ContributionId))
            return;
        try
        {
            var value = await this.Progress.NeedsRevisionAsync(this.ContributionId, this.IsBoxset, this.CancellationToken);
            if (current == this.version)
                this.needsRevision = value;
        }
        catch (OperationCanceledException) when (this.CancellationToken.IsCancellationRequested) { }
        catch (HttpRequestException) { }
    }
}
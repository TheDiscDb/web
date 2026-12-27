using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace TheDiscDb.Components.Controls;

public partial class ReviewNavigation : IAsyncDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ILogger<ReviewNavigation> Logger { get; set; } = null!;
    [Parameter] public bool Busy { get; set; }
    [Parameter] public bool HasPrevious { get; set; }
    [Parameter] public bool HasNext { get; set; }
    [Parameter] public bool CanApprove { get; set; }
    [Parameter] public EventCallback Previous { get; set; }
    [Parameter] public EventCallback Next { get; set; }
    [Parameter] public EventCallback Approve { get; set; }
    private ElementReference container;
    private IJSObjectReference? module;
    private IJSObjectReference? binding;
    private string? shortcutError;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            module = await JS.InvokeAsync<IJSObjectReference>("import", "./js/admin-review-shortcuts.js");
            binding = await module.InvokeAsync<IJSObjectReference>("initialize", container);
        }
        catch (JSException exception)
        {
            Logger.LogError(exception, "Failed to enable admin review shortcuts");
            shortcutError = "Keyboard shortcuts could not be enabled. Use the review buttons.";
            StateHasChanged();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (binding != null)
            {
                await binding.InvokeVoidAsync("dispose");
                await binding.DisposeAsync();
            }
            if (module != null) await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
            Logger.LogDebug("Circuit disconnected while disposing admin shortcuts");
        }
    }
}

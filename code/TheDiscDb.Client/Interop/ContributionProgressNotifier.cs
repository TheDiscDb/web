using Microsoft.JSInterop;

namespace TheDiscDb.Client.Interop;

public sealed class ContributionProgressNotifier(IJSRuntime js) : IAsyncDisposable
{
    private const string ModulePath = "./Controls/NavMenu.razor.js";
    private const string SubscribeMethod = "subscribe";
    private const string PublishMethod = "publish";
    private const string DisposeMethod = "dispose";
    private Task<IJSObjectReference>? module;
    private IJSObjectReference? subscription;

    private Task<IJSObjectReference> ModuleAsync() =>
        this.module ??= js.InvokeAsync<IJSObjectReference>("import", ModulePath).AsTask();

    public async ValueTask SubscribeAsync<T>(DotNetObjectReference<T> receiver) where T : class
    {
        this.subscription = await (await this.ModuleAsync()).InvokeAsync<IJSObjectReference>(SubscribeMethod, receiver);
    }

    public async ValueTask PublishAsync()
    {
        try { await (await this.ModuleAsync()).InvokeVoidAsync(PublishMethod); }
        catch (JSException) { }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (this.subscription != null)
            {
                await this.subscription.InvokeVoidAsync(DisposeMethod);
                await this.subscription.DisposeAsync();
            }
            if (this.module != null)
                await (await this.module).DisposeAsync();
        }
        catch (JSException) { }
    }
}
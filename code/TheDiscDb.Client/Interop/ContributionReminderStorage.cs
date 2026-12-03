using Microsoft.JSInterop;

namespace TheDiscDb.Client.Interop;

public sealed class ContributionReminderStorage(IJSRuntime js) : IAsyncDisposable
{
    internal const string ModulePath = "./Controls/ContributionReminder.razor.js";
    private Task<IJSObjectReference>? module;

    private Task<IJSObjectReference> ModuleAsync() =>
        this.module ??= js.InvokeAsync<IJSObjectReference>("import", ModulePath).AsTask();

    public async ValueTask<bool> IsDismissedAsync(string scope, string version)
    {
        try { return await (await this.ModuleAsync()).InvokeAsync<bool>("isDismissed", scope, version); }
        catch (JSException) { return false; }
    }

    public async ValueTask DismissAsync(string scope, string version)
    {
        try { await (await this.ModuleAsync()).InvokeVoidAsync("dismiss", scope, version); }
        catch (JSException) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (this.module != null)
        {
            try { await (await this.module).DisposeAsync(); }
            catch (JSException) { }
        }
    }
}
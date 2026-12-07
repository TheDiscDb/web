using Microsoft.JSInterop;

namespace TheDiscDb.Client;

public interface IClipboardService
{
    ValueTask<string> ReadTextAsync(CancellationToken cancellationToken = default);
    ValueTask WriteTextAsync(string text, CancellationToken cancellationToken = default);
}

[System.Diagnostics.CodeAnalysis.SuppressMessage("Blazor", "BL0016",
    Justification = "Interop adapter propagates clipboard failures to the calling UI; it must not report a failed copy as successful.")]
public sealed class ClipboardService : IClipboardService
{
    private readonly IJSRuntime jsRuntime;

    public ClipboardService(IJSRuntime jsRuntime)
    {
        this.jsRuntime = jsRuntime;
    }

    public ValueTask<string> ReadTextAsync(CancellationToken cancellationToken = default)
    {
        return jsRuntime.InvokeAsync<string>("navigator.clipboard.readText", cancellationToken: cancellationToken);
    }

    public ValueTask WriteTextAsync(string text, CancellationToken cancellationToken = default)
    {
        return jsRuntime.InvokeVoidAsync("navigator.clipboard.writeText", cancellationToken, text);
    }
}

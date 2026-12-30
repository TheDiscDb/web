using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationChapterDialog
{
    [Inject] private IServiceProvider Services { get; set; } = null!;
    [Parameter] public IReadOnlyList<IdentificationLabel> Labels { get; set; } = [];
    [Parameter] public bool Visible { get; set; }
    [Parameter] public EventCallback<bool> VisibleChanged { get; set; }
    [Parameter] public EventCallback<IReadOnlyList<IdentificationLabel>> OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    private IReadOnlyList<IdentificationLabel> draft = [];
    private bool wasVisible;
    private string? warning;
    protected override void OnParametersSet()
    {
        if (Visible && !wasVisible)
        {
            draft = Labels.Select(l => l with { }).ToArray();
            warning = null;
        }
        wasVisible = Visible;
    }
    private void ChangeLabel(IdentificationLabel value) => draft = draft.Select(l => l.Index == value.Index ? value : l).ToArray();
    public bool ApplyPaste(string text)
    {
        var names = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();
        if (names.Count > draft.Count && names[^1].Length == 0) names.RemoveAt(names.Count - 1);
        if (names.Count != draft.Count || names.Any(n => string.IsNullOrWhiteSpace(n) || n.Contains('\0')))
        {
            warning = $"Paste exactly {draft.Count} non-empty chapter names, one per line.";
            return false;
        }
        draft = draft.Select((label, index) => label with { Text = names[index] }).ToArray();
        warning = null;
        return true;
    }
    private async Task CopyAsync()
    {
        try
        {
            var clipboard = Services.GetRequiredService<IClipboardService>();
            await clipboard.WriteTextAsync(string.Join(Environment.NewLine, draft.Select(l => l.Text)));
            warning = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.JSInterop.JSException or NotSupportedException)
        {
            warning = "Clipboard access is unavailable. Check your browser permissions and try again.";
        }
    }
    private async Task PasteAsync()
    {
        try { ApplyPaste(await Services.GetRequiredService<IClipboardService>().ReadTextAsync()); }
        catch (Exception ex) when (ex is InvalidOperationException or Microsoft.JSInterop.JSException or NotSupportedException)
        { warning = "Clipboard access is unavailable. Check your browser permissions and try again."; }
    }
    public async Task SaveAsync()
    {
        await OnSave.InvokeAsync(draft.ToArray());
        await VisibleChanged.InvokeAsync(false);
    }
    public async Task CancelAsync()
    {
        draft = Labels.Select(l => l with { }).ToArray();
        await OnCancel.InvokeAsync();
        await VisibleChanged.InvokeAsync(false);
    }
    private Task VisibilityChanged(bool visible) => visible ? Task.CompletedTask : CancelAsync();
}

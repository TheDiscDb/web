using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationTrackDialog
{
    [Parameter] public string Header { get; set; } = "Name Tracks";
    [Parameter] public IReadOnlyList<IdentificationLabel> Labels { get; set; } = [];
    [Parameter] public bool Visible { get; set; }
    [Parameter] public EventCallback<bool> VisibleChanged { get; set; }
    [Parameter] public EventCallback<IReadOnlyList<IdentificationLabel>> OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    private IReadOnlyList<IdentificationLabel> draft = [];
    private bool wasVisible;
    protected override void OnParametersSet()
    {
        if (Visible && !wasVisible)
        {
            draft = Labels.Select(l => l with { }).ToArray();
        }
        wasVisible = Visible;
    }
    private void ChangeLabel(IdentificationLabel value) => draft = draft.Select(l => l.Index == value.Index ? value : l).ToArray();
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

using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationItemDialog
{
    [Parameter] public IdentificationFields Fields { get; set; } = new();
    [Parameter] public string? MediaType { get; set; }
    [Parameter] public bool Visible { get; set; }
    [Parameter] public EventCallback<bool> VisibleChanged { get; set; }
    [Parameter] public EventCallback<IdentificationFields> OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    private IdentificationFields draft = new();
    private bool wasVisible;
    private string? error;

    protected override void OnParametersSet()
    {
        if (Visible && !wasVisible)
        {
            draft = Fields with { };
            error = null;
        }
        wasVisible = Visible;
    }

    private void TitleChanged(ChangeEventArgs args) => draft = draft with { Title = args.Value?.ToString() };
    private void TypeChanged(ChangeEventArgs args) => draft = draft with { Type = args.Value?.ToString() };
    private void DescriptionChanged(ChangeEventArgs args) => draft = draft with { Description = args.Value?.ToString() };
    private void SeasonChanged(ChangeEventArgs args) => draft = draft with { Season = args.Value?.ToString() };
    private void EpisodeChanged(ChangeEventArgs args) => draft = draft with { Episode = args.Value?.ToString() };

    public async Task SaveAsync()
    {
        if (string.IsNullOrWhiteSpace(draft.Title) || string.IsNullOrWhiteSpace(draft.Type))
        {
            error = "Enter a title and select a type.";
            return;
        }
        if (string.Equals(draft.Type, "Episode", StringComparison.OrdinalIgnoreCase) && (string.IsNullOrWhiteSpace(draft.Season) || string.IsNullOrWhiteSpace(draft.Episode)))
        {
            error = "Enter a season and episode number.";
            return;
        }
        await OnSave.InvokeAsync(draft with { });
        await VisibleChanged.InvokeAsync(false);
    }

    public async Task CancelAsync()
    {
        draft = Fields with { };
        await OnCancel.InvokeAsync();
        await VisibleChanged.InvokeAsync(false);
    }
    private Task VisibilityChanged(bool visible) => visible ? Task.CompletedTask : CancelAsync();
}

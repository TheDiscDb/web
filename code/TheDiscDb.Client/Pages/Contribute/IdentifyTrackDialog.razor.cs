using Microsoft.AspNetCore.Components;
using Syncfusion.Blazor.Popups;
using TheDiscDb.Client.Controls.Identification;

namespace TheDiscDb.Client.Pages.Contribute;

public partial class IdentifyTrackDialog
{
    private SfDialog? dialog;
    [Parameter, EditorRequired] public string Header { get; set; } = "";
    [Parameter, EditorRequired] public ItemIdentification Item { get; set; } = null!;
    [Parameter, EditorRequired] public IEnumerable<TrackLabelItem> Tracks { get; set; } = [];
    [Parameter] public bool Visible { get; set; }
    [Parameter] public EventCallback<bool> VisibleChanged { get; set; }
    [Parameter] public EventCallback OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    private IReadOnlyList<IdentificationLabel> TrackLabels => Tracks.Select(t => new IdentificationLabel(t.Index, t.Title,
        $"{t.GetDisplayName()} · Language: {t.Segment?.Language ?? t.Segment?.LanguageCode ?? "Unknown"}")).ToArray();
    private void ChangeTrack(IdentificationLabel label) => Tracks.Single(t => t.Index == label.Index).Title = label.Text;
    public Task HideAsync() => dialog?.HideAsync() ?? Task.CompletedTask;
}

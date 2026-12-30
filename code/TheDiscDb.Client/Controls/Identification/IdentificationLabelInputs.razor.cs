using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationLabelInputs
{
    [Parameter] public IReadOnlyList<IdentificationLabel> Labels { get; set; } = [];
    [Parameter] public EventCallback<IdentificationLabel> LabelChanged { get; set; }
    private Task Change(IdentificationLabel label, ChangeEventArgs args) =>
        LabelChanged.InvokeAsync(label with { Text = args.Value?.ToString() });
}

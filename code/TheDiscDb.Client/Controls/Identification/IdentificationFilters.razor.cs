using Microsoft.AspNetCore.Components;
using Syncfusion.Blazor.Inputs;

namespace TheDiscDb.Client.Controls.Identification;

public partial class IdentificationFilters
{
    [Parameter] public IReadOnlyList<int> Lengths { get; set; } = [];
    [Parameter] public int[] Range { get; set; } = [0, 0];
    [Parameter] public EventCallback<int[]> RangeChanged { get; set; }
    [Parameter] public string Search { get; set; } = "";
    [Parameter] public EventCallback<string> SearchChangedCallback { get; set; }
    [Parameter] public bool HasCustomSort { get; set; }
    [Parameter] public EventCallback OnResetSort { get; set; }
    [Parameter] public bool Collapsible { get; set; }
    private bool filtersExpanded;
    private void ToggleFilters() => filtersExpanded = !filtersExpanded;
    private Task ChangeRange(int[] value) => RangeChanged.InvokeAsync(value.ToArray());
    private Task ResetLength() => RangeChanged.InvokeAsync(new[] { 0, Math.Max(0, Lengths.Count - 1) });
    private Task SearchInput(InputEventArgs args) => SearchChangedCallback.InvokeAsync(args.Value ?? "");
    private Task SearchChanged(ChangedEventArgs args) => SearchChangedCallback.InvokeAsync(args.Value ?? "");
    private static string FormatLength(int seconds) => TimeSpan.FromSeconds(seconds).ToString(@"h\:mm\:ss");
    private void Tooltip(SliderTooltipEventArgs<int[]> args)
    {
        if (Lengths.Count == 0 || args.Value is not { Length: >= 2 }) return;
        args.Text = $"{FormatLength(Lengths[Math.Clamp(args.Value[0], 0, Lengths.Count - 1)])} – {FormatLength(Lengths[Math.Clamp(args.Value[1], 0, Lengths.Count - 1)])}";
    }
}

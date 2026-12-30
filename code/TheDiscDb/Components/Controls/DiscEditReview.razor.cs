using System.Text.Json;
using Microsoft.AspNetCore.Components;
using TheDiscDb.Services.EditSuggestions;

namespace TheDiscDb.Components.Controls;

public partial class DiscEditReview
{
    [Parameter, EditorRequired] public IReadOnlyList<DiscDraftChange> Changes { get; set; } = [];
    [Parameter] public string? Summary { get; set; }
    [Parameter] public EventCallback<string?> SummaryChanged { get; set; }
    [Parameter] public bool IsSubmitting { get; set; }
    [Parameter] public EventCallback OnSubmit { get; set; }
    [Parameter] public EventCallback OnBack { get; set; }

    private static string SerializeFields(IEnumerable<DiscDraftChange> changes, bool proposed) =>
        JsonSerializer.Serialize(changes.SelectMany(change => change.Fields).ToDictionary(
            field => field.Field,
            field => (proposed ? field.Proposed : field.Current) is { Length: > 0 } value ? value : "(empty)"));
}

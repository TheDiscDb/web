using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Controls;

public partial class PartialChangeSummary
{
    [Parameter, EditorRequired] public EditSuggestionChange Change { get; set; } = null!;
    [Inject] public ILogger<PartialChangeSummary> Logger { get; set; } = null!;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private PartialState? current;
    private PartialState? proposed;
    private string? error;

    protected override void OnParametersSet()
    {
        current = proposed = null;
        error = null;
        try
        {
            if (Change.Type == ReleasePartialUpdate.Key)
            {
                var original = Read<ReleasePartialUpdateDetails>(Change.OriginalSnapshotJson);
                var suggestion = Read<ReleasePartialUpdateDetails>(Change.ProposedJson);
                current = Describe(original.Partial);
                proposed = Describe(Apply(suggestion.Action, original.Partial, suggestion.Partial));
            }
            else if (Change.Type == DiscPartialUpdate.Key)
            {
                var original = Read<DiscPartialUpdateDetails>(Change.OriginalSnapshotJson);
                var suggestion = Read<DiscPartialUpdateDetails>(Change.ProposedJson);
                current = Describe(original.Partial);
                proposed = Describe(Apply(suggestion.Action, original.Partial, suggestion.Partial));
            }
            else
            {
                throw new JsonException("Unsupported partial status change type.");
            }
        }
        catch (JsonException ex)
        {
            Logger.LogWarning(ex, "Could not display partial status change {ChangeId}", Change.Id);
            error = "This partial status change could not be displayed because its saved details are invalid.";
        }
    }

    private static T Read<T>(string? json) where T : class =>
        JsonSerializer.Deserialize<T>(json ?? throw new JsonException("Missing partial status snapshot."), JsonOptions)
        ?? throw new JsonException("Missing partial status details.");

    private static T? Apply<T>(PartialStateAction action, T? original, T? suggestion) where T : class => action switch
    {
        PartialStateAction.Keep => original,
        PartialStateAction.Set => suggestion ?? throw new JsonException("Missing proposed partial status."),
        PartialStateAction.Clear when suggestion == null => null,
        _ => throw new JsonException("Invalid partial status action.")
    };

    private static PartialState Describe(ReleasePartialDeclaration? partial) => partial == null
        ? new("Not marked partial", "-", "-")
        : new("Missing discs", PartialPresentation.Reason(partial.Reason), partial.Note ?? "-");

    private static PartialState Describe(DiscPartialDeclaration? partial) => partial == null
        ? new("Not marked partial", "-", "-")
        : new("Partial identification", PartialPresentation.Reason(partial.Reason), partial.Note ?? "-");

    private sealed record PartialState(string Status, string Reason, string Note);
}

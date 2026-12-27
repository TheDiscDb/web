using System.Text.Json;
using Microsoft.AspNetCore.Components;
using TheDiscDb.Client.Controls;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Controls;

public partial class ChangePreview
{
    [Parameter] public EditSuggestion Suggestion { get; set; } = null!;
    private List<List<JsonDiff.DiffLine>> fields = [];
    private bool unavailable;
    public static readonly IReadOnlyCollection<string> IdentityFields =
    [
        "mediaItemSlug", "boxsetSlug", "releaseSlug", "discSlug", "discIndex", "titleIndex",
        "chapterIndex", "trackIndex", "sourceFile", "hasItem", "targetEntityKey"
    ];
    public static readonly IReadOnlyCollection<string> DiscAddOnlyFields = ["contentHash", "globalDiscId", "fingerprint"];

    protected override void OnParametersSet()
    {
        fields = [];
        unavailable = false;
        foreach (var change in Suggestion.Changes.OrderBy(change => change.Ordinal))
        {
            try
            {
                using var proposed = JsonDocument.Parse(change.ProposedJson);
                if (proposed.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
                if (!string.IsNullOrEmpty(change.OriginalSnapshotJson))
                {
                    using var original = JsonDocument.Parse(change.OriginalSnapshotJson);
                    if (original.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
                }
                var prefix = ContextPrefix(proposed.RootElement, change.Type);
                var fieldCount = fields.Count;
                var lines = JsonDiff.ComputeDiff(change.OriginalSnapshotJson, change.ProposedJson, IdentityFields,
                    change.Type == "disc.fields.update" ? DiscAddOnlyFields : null)
                    .Where(line => line.Prefix != " ");
                fields.AddRange(lines.GroupBy(line => line.Key).Select(group =>
                    group.Select(line => line with { Key = prefix + line.Key }).ToList()));
                if (change.Type.EndsWith(".delete", StringComparison.Ordinal) && fields.Count == fieldCount)
                    fields.Add([new("-", prefix.TrimEnd('.'), "Remove item", "diff-removed")]);
            }
            catch (JsonException)
            {
                unavailable = true;
            }
        }
    }

    private static string ContextPrefix(JsonElement payload, string type)
    {
        string? Read(string key) => payload.EnumerateObject().FirstOrDefault(property =>
            property.Name.Equals(key, StringComparison.OrdinalIgnoreCase)).Value.ToString();
        var title = Read("titleIndex");
        var track = Read("trackIndex");
        var chapter = Read("chapterIndex");
        if (!string.IsNullOrEmpty(track)) return $"title{title}.t{track}.";
        if (!string.IsNullOrEmpty(chapter)) return $"title{title}.chapter{chapter}.";
        if (!string.IsNullOrEmpty(title)) return $"title{title}.";
        return type.Split('.')[0] + ".";
    }

    private static string Truncate(string value) => value.Length > 100 ? value[..100] + "..." : value;
}

using TheDiscDb.InputModels;
using TheDiscDb.Data.Changes.Partial;

namespace TheDiscDb.Components.Controls;

public static class PartialPresentation
{
    public static IReadOnlyList<DiscPartialReason> DiscReasonChoices { get; } =
        PartialReasonChoices.Disc.Keys.Select(Enum.Parse<DiscPartialReason>).ToArray();

    public static bool NeedsIdentification(Disc? disc) =>
        disc != null && !disc.Titles.Any(title => title.HasItem);

    public static string Reason(ReleasePartialReason reason) => PartialReasonChoices.Label(reason);

    public static string Reason(DiscPartialReason reason) => PartialReasonChoices.Label(reason);

    public static bool IsPartialChange(string type) => type is ReleasePartialUpdate.Key or DiscPartialUpdate.Key;

    public static string ChangeLabel(string type) => type switch
    {
        ReleasePartialUpdate.Key => "Release partial status",
        DiscPartialUpdate.Key => "Shared disc partial status",
        _ => type
    };

    public static string? MissingDiscUrl(string? type, string? slug, string? releaseSlug) =>
        type is "movie" or "series" && !string.IsNullOrEmpty(slug) && !string.IsNullOrEmpty(releaseSlug)
            ? $"/{type}/{slug}/releases/{releaseSlug}/edit#add-missing-disc"
            : null;

}

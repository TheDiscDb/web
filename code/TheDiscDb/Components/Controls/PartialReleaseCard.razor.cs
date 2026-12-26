using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class PartialReleaseCard
{
    [Parameter, EditorRequired] public PartialReleaseCardData Release { get; set; } = null!;
    [Parameter] public string Category { get; set; } = "all";
    [Parameter] public string? Reason { get; set; }

    private string MediaType => Release.MediaType?.ToLowerInvariant() ?? "boxset";
    private string? ParentSlug => Release.ParentSlug;
    private string? ParentName => Release.ParentName;
    private string? CoverUrl => Release.CoverUrl;
    private string ReleaseUrl => MediaType == "boxset" ? $"/boxset/{ParentSlug}" : $"/{MediaType}/{ParentSlug}/releases/{Release.Slug}";
    private bool ShowMissingDiscs => Category is "all" or "missing-discs" && Release.IsMediaRelease &&
        Release.Partial != null && (string.IsNullOrEmpty(Reason) || Release.Partial.Reason.ToString() == Reason);

    private bool MatchesDisc(PartialDiscCardData disc) =>
        (Category is "all" or "declared-incomplete" && disc.Partial != null &&
            (string.IsNullOrEmpty(Reason) || disc.Partial.Reason.ToString() == Reason)) ||
        ((Category == "zero-identified" || (Category == "all" && string.IsNullOrEmpty(Reason))) &&
            disc.NeedsIdentification);

    private string DiscUrl(PartialDiscCardData disc) => MediaType == "boxset"
        ? $"/boxset/{ParentSlug}/discs/{SlugOrIndex.Create(disc.Slug, disc.Index).UrlValue}"
        : $"{ReleaseUrl}/discs/{SlugOrIndex.Create(disc.Slug, disc.Index).UrlValue}";
}

using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class PartialReleaseCard
{
    [Parameter, EditorRequired] public Release Release { get; set; } = null!;
    [Parameter] public string Category { get; set; } = "all";
    [Parameter] public string? Reason { get; set; }

    private string MediaType => Release.MediaItem?.Type?.ToLowerInvariant() ?? "boxset";
    private string? ParentSlug => Release.MediaItem?.Slug ?? Release.Boxset?.Slug;
    private string? ParentName => Release.MediaItem?.FullTitle ?? Release.MediaItem?.Title ?? Release.Boxset?.Title;
    private string? CoverUrl => Release.ImageUrl ?? Release.Boxset?.ImageUrl;
    private string ReleaseUrl => MediaType == "boxset" ? $"/boxset/{ParentSlug}" : $"/{MediaType}/{ParentSlug}/releases/{Release.Slug}";
    private bool ShowMissingDiscs => Category is "all" or "missing-discs" && Release.MediaItem != null &&
        Release.Partial != null && (string.IsNullOrEmpty(Reason) || Release.Partial.Reason.ToString() == Reason);

    private bool MatchesDisc(ReleaseDisc disc) =>
        (Category is "all" or "declared-incomplete" && disc.Disc?.Partial != null &&
            (string.IsNullOrEmpty(Reason) || disc.Disc.Partial.Reason.ToString() == Reason)) ||
        ((Category == "zero-identified" || (Category == "all" && string.IsNullOrEmpty(Reason))) &&
            PartialPresentation.NeedsIdentification(disc.Disc));

    private string DiscUrl(ReleaseDisc disc) => MediaType == "boxset"
        ? $"/boxset/{ParentSlug}/discs/{SlugOrIndex.Create(disc.Slug, disc.Index).UrlValue}"
        : $"{ReleaseUrl}/discs/{SlugOrIndex.Create(disc.Slug, disc.Index).UrlValue}";
}

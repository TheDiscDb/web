using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public sealed record PartialReleaseCardData
{
    public int Id { get; init; }
    public string? Slug { get; init; }
    public string? Title { get; init; }
    public int Year { get; init; }
    public string? MediaType { get; init; }
    public bool IsMediaRelease { get; init; }
    public string? ParentSlug { get; init; }
    public string? ParentName { get; init; }
    public string? CoverUrl { get; init; }
    public ReleasePartialDeclaration? Partial { get; init; }
    public IReadOnlyList<PartialDiscCardData> Discs { get; init; } = [];
    public string FullTitle => $"{Title} ({Year})";
}

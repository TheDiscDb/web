namespace TheDiscDb.Data.Changes.Partial;

using TheDiscDb.InputModels;

public sealed record DiscPartialUpdateDetails(
    string? MediaItemSlug, string? BoxsetSlug, string ReleaseSlug,
    string? DiscSlug, int DiscIndex, PartialStateAction Action,
    DiscPartialDeclaration? Partial, string? Format = null, string? ContentHash = null)
{
    public string TargetEntityKey => $"{MediaItemSlug ?? BoxsetSlug}/{ReleaseSlug}/{(string.IsNullOrEmpty(DiscSlug) ? "i" + DiscIndex : DiscSlug)}";
}

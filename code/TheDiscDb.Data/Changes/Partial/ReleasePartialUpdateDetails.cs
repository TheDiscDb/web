namespace TheDiscDb.Data.Changes.Partial;

using TheDiscDb.InputModels;

public sealed record ReleasePartialUpdateDetails(
    string? MediaItemSlug, string? BoxsetSlug, string ReleaseSlug,
    PartialStateAction Action, ReleasePartialDeclaration? Partial)
{
    public string TargetEntityKey => $"{MediaItemSlug ?? BoxsetSlug}/{ReleaseSlug}";
}

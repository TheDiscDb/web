using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public sealed record PartialDiscCardData : IDisc
{
    public int Id { get; init; }
    public int Index { get; init; }
    public string? Slug { get; init; }
    public string? Name { get; init; }
    public string? Format { get; init; }
    public DiscPartialDeclaration? Partial { get; init; }
    public bool NeedsIdentification { get; init; }
}

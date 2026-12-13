namespace TheDiscDb.Core.DiscHash;

public sealed record MissingDiscMatch(
    string ReleaseTitle, string MediaTitle, string ReleaseUrl, string DiscName, string Format, string SourcePath);

public sealed record MissingDiscMatches(bool AlreadyInRelease, IReadOnlyList<MissingDiscMatch> Releases);

public sealed record MissingDiscIntakeRequest(
    string MediaType, string Slug, string ReleaseSlug, string DiscHash, string? SourcePath);

public sealed record MissingDiscIntakeResult(string DetailsUrl);

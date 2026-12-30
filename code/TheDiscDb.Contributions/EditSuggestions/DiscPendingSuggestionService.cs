using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Services.EditSuggestions;

public interface IDiscPendingSuggestionService
{
    Task<IReadOnlyList<DiscPendingSuggestion>> GetAsync(string userId, int discId, CancellationToken cancellationToken = default);
}

public sealed record DiscPendingSuggestion(int SuggestionId, int? TitleIndex, string? Summary);

public sealed class DiscPendingSuggestionService(IDbContextFactory<SqlServerDataContext> databaseFactory)
    : IDiscPendingSuggestionService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<DiscPendingSuggestion>> GetAsync(
        string userId, int discId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        await using var database = await databaseFactory.CreateDbContextAsync(cancellationToken);
        var aliases = await database.Set<ReleaseDisc>().Where(d => d.DiscId == discId)
            .Select(d => new DiscAlias(
                d.Release!.MediaItem == null ? null : d.Release.MediaItem.Slug,
                d.Release.Boxset == null ? null : d.Release.Boxset.Slug,
                d.Release.Slug, d.Slug, d.Index))
            .ToListAsync(cancellationToken);

        var candidates = await database.EditSuggestions.AsNoTracking()
            .Where(s => s.UserId == userId &&
                (s.Status == EditSuggestionStatus.Pending || s.Status == EditSuggestionStatus.InReview ||
                 s.Status == EditSuggestionStatus.PartiallyApproved || s.Status == EditSuggestionStatus.Conflicted))
            .SelectMany(s => s.Changes.Where(c =>
                c.Status == EditSuggestionChangeStatus.Pending || c.Status == EditSuggestionChangeStatus.Conflicted ||
                (c.Status == EditSuggestionChangeStatus.Approved && c.AppliedAt == null))
                .Select(c => new { SuggestionId = s.Id, s.Summary, c.Type, c.ProposedJson }))
            .ToListAsync(cancellationToken);

        var matches = new List<DiscPendingSuggestion>();
        foreach (var candidate in candidates)
        {
            if (!candidate.Type.StartsWith("disc.", StringComparison.Ordinal) &&
                !candidate.Type.StartsWith("disc-item.", StringComparison.Ordinal) &&
                !candidate.Type.StartsWith("chapter.", StringComparison.Ordinal) &&
                !candidate.Type.StartsWith("track.", StringComparison.Ordinal))
            {
                continue;
            }

            var target = JsonSerializer.Deserialize<ChangeTarget>(candidate.ProposedJson, JsonOptions)
                ?? throw new JsonException("An outstanding disc suggestion has no target.");
            if (aliases.Any(a => a.Matches(target)))
            {
                matches.Add(new(candidate.SuggestionId, target.TitleIndex, candidate.Summary));
            }
        }
        return matches.Distinct().ToList();
    }

    private sealed record ChangeTarget(
        string? MediaItemSlug, string? BoxsetSlug, string? ReleaseSlug, string? DiscSlug, int? DiscIndex, int? TitleIndex);

    private sealed record DiscAlias(string? MediaItemSlug, string? BoxsetSlug, string? ReleaseSlug, string? DiscSlug, int DiscIndex)
    {
        public bool Matches(ChangeTarget target) =>
            ((!string.IsNullOrEmpty(target.MediaItemSlug) && string.IsNullOrEmpty(target.BoxsetSlug) && Equal(MediaItemSlug, target.MediaItemSlug)) ||
             (!string.IsNullOrEmpty(target.BoxsetSlug) && string.IsNullOrEmpty(target.MediaItemSlug) && Equal(BoxsetSlug, target.BoxsetSlug))) &&
            Equal(ReleaseSlug, target.ReleaseSlug) &&
            (!string.IsNullOrEmpty(DiscSlug)
                ? Equal(DiscSlug, target.DiscSlug)
                : string.IsNullOrEmpty(target.DiscSlug)
                    ? target.DiscIndex == DiscIndex
                    : target.DiscSlug == DiscIndex.ToString(CultureInfo.InvariantCulture));

        private static bool Equal(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }
}

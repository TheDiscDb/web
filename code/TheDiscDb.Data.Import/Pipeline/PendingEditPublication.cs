namespace TheDiscDb.Data.Import.Pipeline;

using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes.Chapter;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.Data.Changes.DiscItemFields;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.Data.Changes.ReleaseFields;
using TheDiscDb.Data.Changes.Track;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public static class PendingEditPublication
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<bool> BlocksExistingReleaseAsync(
        SqlServerDataContext database, string mediaSlug, string releaseSlug, CancellationToken cancellationToken)
    {
        var pending = await database.EditSuggestionChanges.AsNoTracking()
            .Where(change => change.AppliedAt != null && change.SyncedToFilesAt == null)
            .Select(change => new { change.Type, change.ProposedJson }).ToListAsync(cancellationToken);
        if (pending.Count == 0) return false;

        var discIds = database.ReleaseDiscs
            .Where(disc => disc.Release != null && disc.Release.Slug == releaseSlug &&
                disc.Release.MediaItem != null && disc.Release.MediaItem.Slug == mediaSlug)
            .Select(disc => disc.DiscId);
        // Include aliases in other releases: title, track and chapter edits mutate the shared canonical disc.
        var discs = await database.ReleaseDiscs.AsNoTracking()
            .Where(disc => discIds.Contains(disc.DiscId))
            .Select(disc => new
            {
                MediaItemSlug = disc.Release!.MediaItem == null ? null : disc.Release.MediaItem.Slug,
                BoxsetSlug = disc.Release.Boxset == null ? null : disc.Release.Boxset.Slug,
                ReleaseSlug = disc.Release.Slug,
                DiscSlug = disc.Slug,
                DiscIndex = disc.Index,
                disc.Disc!.Format,
                disc.Disc.ContentHash
            }).ToListAsync(cancellationToken);
        var identities = discs.Select(disc => CanonicalDiscIdentity.Key(disc.Format, disc.ContentHash))
            .Where(key => key != null).ToHashSet(StringComparer.Ordinal);
        foreach (var change in pending)
        {
            bool releaseChange = change.Type is ReleaseFieldsUpdate.Key or ReleasePartialUpdate.Key;
            bool discChange = change.Type is DiscFieldsUpdate.Key or DiscPartialUpdate.Key;
            bool contentChange = change.Type is DiscItemFieldsUpdate.Key or DiscItemAdd.Key or DiscItemDelete.Key
                or TrackFieldsUpdate.Key or TrackAdd.Key or TrackDelete.Key
                or ChapterUpdate.Key or ChapterAdd.Key or ChapterDelete.Key;
            if (!releaseChange && !discChange && !contentChange)
            {
                throw new InvalidOperationException($"Cannot determine the publication target for applied edit type '{change.Type}'.");
            }

            var target = JsonSerializer.Deserialize<PublicationTarget>(change.ProposedJson, JsonOptions);
            if (target == null || string.IsNullOrWhiteSpace(target.ReleaseSlug) ||
                string.IsNullOrWhiteSpace(target.MediaItemSlug) == string.IsNullOrWhiteSpace(target.BoxsetSlug))
            {
                throw new InvalidOperationException("An applied edit has an invalid publication target.");
            }
            if (target.BoxsetSlug == null && target.MediaItemSlug == mediaSlug && target.ReleaseSlug == releaseSlug)
                return true;
            if (releaseChange) continue;

            if (change.Type == DiscPartialUpdate.Key &&
                CanonicalDiscIdentity.Key(target.Format, target.ContentHash) is { } key && identities.Contains(key))
                return true;

            int? index = contentChange ? null : target.DiscIndex;
            if (contentChange && int.TryParse(target.DiscSlug, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
                index = parsed;
            if (string.IsNullOrEmpty(target.DiscSlug) && index == null)
                throw new InvalidOperationException("An applied disc edit has an invalid publication target.");

            if (discs.Any(disc => disc.MediaItemSlug == target.MediaItemSlug && disc.BoxsetSlug == target.BoxsetSlug
                && disc.ReleaseSlug == target.ReleaseSlug &&
                ((!string.IsNullOrEmpty(target.DiscSlug) && disc.DiscSlug == target.DiscSlug) ||
                 (index != null && disc.DiscIndex == index &&
                  (contentChange ? string.IsNullOrEmpty(disc.DiscSlug) : string.IsNullOrEmpty(target.DiscSlug))))))
                return true;
        }
        return false;
    }

    private sealed record PublicationTarget(
        string? MediaItemSlug, string? BoxsetSlug, string ReleaseSlug,
        string? DiscSlug, int? DiscIndex, string? Format, string? ContentHash);
}

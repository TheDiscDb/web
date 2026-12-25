namespace TheDiscDb.Data.Import.Pipeline;

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes.Partial;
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
        if (pending.Any(change => change.Type is not (ReleasePartialUpdate.Key or DiscPartialUpdate.Key)))
            return true;
        if (pending.Count == 0) return false;

        var discs = await database.ReleaseDiscs.AsNoTracking()
            .Where(disc => disc.Release != null && disc.Release.Slug == releaseSlug &&
                disc.Release.MediaItem != null && disc.Release.MediaItem.Slug == mediaSlug)
            .Select(disc => new { disc.Disc!.Format, disc.Disc.ContentHash }).ToListAsync(cancellationToken);
        var identities = discs.Select(disc => CanonicalDiscIdentity.Key(disc.Format, disc.ContentHash))
            .Where(key => key != null).ToHashSet(StringComparer.Ordinal);
        foreach (var change in pending)
        {
            if (change.Type == ReleasePartialUpdate.Key)
            {
                var target = Read<ReleasePartialUpdateDetails>(change.ProposedJson);
                if (target.BoxsetSlug == null && target.MediaItemSlug == mediaSlug && target.ReleaseSlug == releaseSlug)
                    return true;
            }
            else
            {
                var target = Read<DiscPartialUpdateDetails>(change.ProposedJson);
                if ((target.BoxsetSlug == null && target.MediaItemSlug == mediaSlug && target.ReleaseSlug == releaseSlug) ||
                    (CanonicalDiscIdentity.Key(target.Format, target.ContentHash) is { } key && identities.Contains(key)))
                    return true;
            }
        }
        return false;
    }

    private static T Read<T>(string json) where T : class => JsonSerializer.Deserialize<T>(json, JsonOptions)
        ?? throw new InvalidOperationException("An approved partial change has an invalid publication target.");
}

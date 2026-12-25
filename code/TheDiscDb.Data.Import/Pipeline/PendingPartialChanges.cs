namespace TheDiscDb.Data.Import.Pipeline;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

internal static class PendingPartialChanges
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static async Task ReconcileAsync(SqlServerDataContext database, ImportItem item, CancellationToken ct)
    {
        var releases = item.MediaItem?.Releases.ToArray()
            ?? (item.Boxset?.Release is { } boxsetRelease ? [boxsetRelease] : Array.Empty<Release>());
        if (releases.Length == 0) return;
        var pending = await database.EditSuggestionChanges.AsNoTracking()
            .Where(change => change.Status == EditSuggestionChangeStatus.Applied && change.SyncedToFilesAt == null &&
                (change.Type == ReleasePartialUpdate.Key || change.Type == DiscPartialUpdate.Key))
            .ToListAsync(ct);
        var changes = pending.OrderBy(change => change.AppliedAt).ThenBy(change => change.Id).ToArray();

        var releaseChanges = changes.Where(change => change.Type == ReleasePartialUpdate.Key)
            .Select(change => new
            {
                Proposed = Read<ReleasePartialUpdateDetails>(change.ProposedJson),
                Original = Read<ReleasePartialUpdateDetails>(change.OriginalSnapshotJson)
            }).Where(change => change.Proposed.MediaItemSlug == item.MediaItem?.Slug && change.Proposed.BoxsetSlug == null)
            .GroupBy(change => change.Proposed.ReleaseSlug);
        foreach (var group in releaseChanges)
        {
            var release = releases.SingleOrDefault(value => value.Slug == group.Key);
            if (release == null) continue;
            release.Partial = Reconcile(release.Partial, group.Select(change =>
                new DeclarationTransition<ReleasePartialDeclaration>(change.Original.Partial, change.Proposed.Partial)));
        }

        var discChanges = changes.Where(change => change.Type == DiscPartialUpdate.Key)
            .Select(change => new
            {
                Proposed = Read<DiscPartialUpdateDetails>(change.ProposedJson),
                Original = Read<DiscPartialUpdateDetails>(change.OriginalSnapshotJson)
            }).GroupBy(change => CanonicalDiscIdentity.Key(change.Proposed.Format, change.Proposed.ContentHash)
                ?? change.Proposed.TargetEntityKey);
        foreach (var group in discChanges)
        {
            var target = group.First().Proposed;
            foreach (var release in releases)
            {
                foreach (var disc in release.Discs)
                {
                    if (disc.Disc == null) continue;
                    var sameCanonical = CanonicalDiscIdentity.Matches(target.Format, target.ContentHash, disc.Format, disc.ContentHash);
                    var samePath = release.Slug == target.ReleaseSlug &&
                        ((item.MediaItem != null && item.MediaItem.Slug == target.MediaItemSlug) ||
                         (item.Boxset != null && item.Boxset.Slug == target.BoxsetSlug)) &&
                        (string.IsNullOrEmpty(target.DiscSlug) ? disc.Index == target.DiscIndex : disc.Slug == target.DiscSlug);
                    if (samePath && !string.IsNullOrEmpty(target.ContentHash) && !sameCanonical)
                        throw new InvalidOperationException("The file replaces a shared disc with approved declarations awaiting publication. Resolve the disc identity change before importing.");
                    if (!sameCanonical && !samePath) continue;
                    disc.Disc.Partial = Reconcile(disc.Disc.Partial, group.Select(change =>
                        new DeclarationTransition<DiscPartialDeclaration>(change.Original.Partial, change.Proposed.Partial)));
                }
            }
        }
    }

    internal static T? Reconcile<T>(T? fileDeclaration, IEnumerable<DeclarationTransition<T>> transitions) where T : class
    {
        var chain = transitions.ToArray();
        if (chain.Length == 0) return fileDeclaration;
        for (var index = 1; index < chain.Length; index++)
            if (!Equals(chain[index - 1].Proposed, chain[index].Original))
                throw new InvalidOperationException("Pending partial declarations have conflicting snapshots; resolve them before importing.");
        if (!Equals(fileDeclaration, chain[0].Original) && !chain.Any(change => Equals(fileDeclaration, change.Proposed)))
            throw new InvalidOperationException("The file's partial declaration conflicts with approved changes awaiting publication. Resolve the file change before importing.");
        return chain[^1].Proposed;
    }

    private static T Read<T>(string? json) where T : class =>
        json == null ? throw new InvalidOperationException("An approved partial change is missing its original snapshot.")
            : JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidOperationException("An approved partial change has an invalid payload.");
}

internal sealed record DeclarationTransition<T>(T? Original, T? Proposed) where T : class;

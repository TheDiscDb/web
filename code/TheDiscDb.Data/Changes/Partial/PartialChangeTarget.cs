namespace TheDiscDb.Data.Changes.Partial;

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public static class PartialChangeTarget
{
    public static void ValidateAction<T>(PartialStateAction action, T? declaration) where T : class
    {
        if (action is not (PartialStateAction.Set or PartialStateAction.Clear) ||
            (action == PartialStateAction.Set) != (declaration != null))
            throw new ArgumentException("Marking an item as partial requires a reason; removing partial status must not include a reason.");
    }

    public static Task<Release?> Release(SqlServerDataContext context, string? mediaSlug, string? boxsetSlug, string releaseSlug, CancellationToken ct) =>
        context.Releases.FirstOrDefaultAsync(release => release.Slug == releaseSlug &&
            ((mediaSlug != null && release.MediaItem != null && release.MediaItem.Slug == mediaSlug) ||
             (boxsetSlug != null && release.Boxset != null && release.Boxset.Slug == boxsetSlug)), ct);

    public static Task<ReleaseDisc?> Disc(SqlServerDataContext context, string? mediaSlug, string? boxsetSlug, string releaseSlug,
        string? discSlug, int discIndex, CancellationToken ct) =>
        context.ReleaseDiscs.Include(disc => disc.Disc).FirstOrDefaultAsync(disc =>
            disc.Release != null && disc.Release.Slug == releaseSlug &&
            ((mediaSlug != null && disc.Release.MediaItem != null && disc.Release.MediaItem.Slug == mediaSlug) ||
             (boxsetSlug != null && disc.Release.Boxset != null && disc.Release.Boxset.Slug == boxsetSlug)) &&
            ((!string.IsNullOrEmpty(discSlug) && disc.Slug == discSlug) ||
             (string.IsNullOrEmpty(discSlug) && disc.Index == discIndex)), ct);
}

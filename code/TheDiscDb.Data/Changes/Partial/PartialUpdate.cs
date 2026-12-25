namespace TheDiscDb.Data.Changes.Partial;

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public sealed class ReleasePartialUpdate : ChangeBase<ReleasePartialUpdateDetails>
{
    public const string Key = "release.partial.update";
    public ReleasePartialUpdate(ReleasePartialUpdateDetails proposed, JsonSerializerOptions? options = null) : base(proposed, options)
    {
        PartialChangeTarget.ValidateAction(proposed.Action, proposed.Partial);
        PartialDeclarations.Normalize(proposed.Partial);
        if (proposed.BoxsetSlug != null || string.IsNullOrWhiteSpace(proposed.MediaItemSlug))
            throw new ArgumentException("Missing-disc status currently supports movie and TV releases only.");
    }

    public override string TypeKey => Key;
    public override string TargetEntityKey => Proposed.TargetEntityKey;

    private Task<Release?> Resolve(SqlServerDataContext context, CancellationToken ct) =>
        PartialChangeTarget.Release(context, Proposed.MediaItemSlug, null, Proposed.ReleaseSlug, ct);

    protected override async Task<ReleasePartialUpdateDetails?> LoadCurrentSnapshotAsync(SqlServerDataContext context, CancellationToken cancellationToken)
    {
        var release = await Resolve(context, cancellationToken);
        return release == null ? null : Proposed with { Action = PartialStateAction.Keep, Partial = release.Partial };
    }

    protected override string? DescribeDrift(ReleasePartialUpdateDetails original, ReleasePartialUpdateDetails current) =>
        original.TargetEntityKey != current.TargetEntityKey || original.Partial != current.Partial
            ? "The release's partial status or reason has changed since this proposal was prepared." : null;

    protected override async Task ApplyCoreAsync(SqlServerDataContext context, IChangeApplyContext apply, ReleasePartialUpdateDetails? original, CancellationToken cancellationToken)
    {
        var release = await Resolve(context, cancellationToken) ?? throw new InvalidOperationException(MissingTargetMessage());
        release.Partial = Proposed.Action == PartialStateAction.Clear ? null : PartialDeclarations.Normalize(Proposed.Partial);
    }

    protected override string MissingTargetMessage() => "The release no longer exists.";
}

public sealed class DiscPartialUpdate : ChangeBase<DiscPartialUpdateDetails>
{
    public const string Key = "disc.partial.update";
    public DiscPartialUpdate(DiscPartialUpdateDetails proposed, JsonSerializerOptions? options = null) : base(proposed, options)
    {
        PartialChangeTarget.ValidateAction(proposed.Action, proposed.Partial);
        PartialDeclarations.Normalize(proposed.Partial);
        if ((proposed.MediaItemSlug == null) == (proposed.BoxsetSlug == null))
            throw new ArgumentException("Choose exactly one release parent.");
    }

    public override string TypeKey => Key;
    public override string TargetEntityKey => Proposed.TargetEntityKey;

    private Task<ReleaseDisc?> Resolve(SqlServerDataContext context, CancellationToken ct) =>
        PartialChangeTarget.Disc(context, Proposed.MediaItemSlug, Proposed.BoxsetSlug, Proposed.ReleaseSlug, Proposed.DiscSlug, Proposed.DiscIndex, ct);

    protected override async Task<DiscPartialUpdateDetails?> LoadCurrentSnapshotAsync(SqlServerDataContext context, CancellationToken cancellationToken)
    {
        var disc = await Resolve(context, cancellationToken);
        return disc?.Disc == null ? null : Proposed with
        {
            Action = PartialStateAction.Keep, Partial = disc.Disc.Partial,
            Format = Proposed.Format == null ? null : disc.Format,
            ContentHash = Proposed.ContentHash == null ? null : disc.ContentHash
        };
    }

    protected override string? DescribeDrift(DiscPartialUpdateDetails original, DiscPartialUpdateDetails current) =>
        original.TargetEntityKey != current.TargetEntityKey || original.Partial != current.Partial ||
        !CanonicalDiscIdentity.PartEquals(original.Format, current.Format) ||
        !CanonicalDiscIdentity.PartEquals(original.ContentHash, current.ContentHash) ||
        (Proposed.Format != null && !CanonicalDiscIdentity.PartEquals(Proposed.Format, current.Format)) ||
        (Proposed.ContentHash != null && !CanonicalDiscIdentity.PartEquals(Proposed.ContentHash, current.ContentHash))
            ? "The shared disc, its partial status or its reason has changed since this proposal was prepared." : null;

    protected override async Task ApplyCoreAsync(SqlServerDataContext context, IChangeApplyContext apply, DiscPartialUpdateDetails? original, CancellationToken cancellationToken)
    {
        var disc = await Resolve(context, cancellationToken);
        if (disc?.Disc == null) throw new InvalidOperationException(MissingTargetMessage());
        disc.Disc.Partial = Proposed.Action == PartialStateAction.Clear ? null : PartialDeclarations.Normalize(Proposed.Partial);
    }

    protected override string MissingTargetMessage() => "The shared disc no longer exists.";
}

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

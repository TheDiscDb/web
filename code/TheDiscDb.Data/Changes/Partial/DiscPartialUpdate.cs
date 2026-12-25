namespace TheDiscDb.Data.Changes.Partial;

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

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

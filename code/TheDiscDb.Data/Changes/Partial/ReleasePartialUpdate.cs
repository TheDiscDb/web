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

namespace TheDiscDb.Data.Import.Pipeline;

using System.Collections.Generic;
using TheDiscDb.Web.Data;

public sealed record ExistingReleaseAddition(string MediaType, string ParentSlug, string ReleaseSlug,
    IReadOnlyList<ExistingReleaseDiscSnapshot> OriginalSnapshot,
    IReadOnlyList<ExistingReleaseDiscSnapshot>? FinalSnapshot = null,
    bool AllowReplay = false,
    int? ContributionId = null,
    string? PublicationIdentity = null);
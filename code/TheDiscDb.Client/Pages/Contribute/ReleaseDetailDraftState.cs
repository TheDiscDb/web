namespace TheDiscDb.Client.Pages.Contribute;

using TheDiscDb.Client.Contributions;

public sealed record ReleaseDetailDraftState
{
    public string MediaType { get; init; } = string.Empty;
    public string ExternalId { get; init; } = string.Empty;
    public Guid StorageId { get; init; }
    public string Asin { get; init; } = string.Empty;
    public bool AsinNotAvailable { get; init; }
    public string Upc { get; init; } = string.Empty;
    public string FrontImageUrl { get; init; } = string.Empty;
    public string? BackImageUrl { get; init; }
    public string ReleaseTitle { get; init; } = string.Empty;
    public string ReleaseSlug { get; init; } = string.Empty;
    public string Locale { get; init; } = string.Empty;
    public string RegionCode { get; init; } = string.Empty;
    public DateTimeOffset ReleaseDate { get; init; }
    public string ReleaseDateText { get; init; } = string.Empty;
    public string? ContributionId { get; init; }
}

/// <summary>
/// Maps release details between the form request and the browser-saved draft.
/// </summary>
public static class ReleaseDetailDraft
{
    public static ReleaseDetailDraftState Capture(
        ContributionMutationRequestInput request,
        Guid storageId,
        bool asinNotAvailable,
        string releaseDateText,
        string? contributionId) => new()
        {
            MediaType = request.MediaType,
            ExternalId = request.ExternalId,
            StorageId = storageId,
            Asin = request.Asin ?? string.Empty,
            AsinNotAvailable = asinNotAvailable,
            Upc = request.Upc ?? string.Empty,
            FrontImageUrl = request.FrontImageUrl ?? string.Empty,
            BackImageUrl = request.BackImageUrl,
            ReleaseTitle = request.ReleaseTitle ?? string.Empty,
            ReleaseSlug = request.ReleaseSlug ?? string.Empty,
            Locale = request.Locale ?? string.Empty,
            RegionCode = request.RegionCode ?? string.Empty,
            ReleaseDate = request.ReleaseDate,
            ReleaseDateText = releaseDateText,
            ContributionId = contributionId,
        };

    /// <summary>
    /// A draft only applies to the title it was saved for.
    /// </summary>
    public static bool BelongsTo(this ReleaseDetailDraftState draft, string? mediaType, string? externalId)
        => string.Equals(draft.MediaType, mediaType, StringComparison.OrdinalIgnoreCase)
            && string.Equals(draft.ExternalId, externalId, StringComparison.Ordinal);

    /// <summary>
    /// Copies the saved release fields onto <paramref name="request"/>. The storage id is only
    /// copied when the draft has one.
    /// </summary>
    public static void ApplyTo(this ReleaseDetailDraftState draft, ContributionMutationRequestInput request)
    {
        if (draft.StorageId != Guid.Empty)
        {
            request.StorageId = draft.StorageId;
        }

        request.Asin = draft.Asin;
        request.Upc = draft.Upc;
        request.FrontImageUrl = draft.FrontImageUrl;
        request.BackImageUrl = draft.BackImageUrl;
        request.ReleaseTitle = draft.ReleaseTitle;
        request.ReleaseSlug = draft.ReleaseSlug;
        request.Locale = draft.Locale;
        request.RegionCode = draft.RegionCode;
        request.ReleaseDate = draft.ReleaseDate;
    }
}

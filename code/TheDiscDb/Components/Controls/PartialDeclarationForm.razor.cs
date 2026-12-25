using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Controls;

public partial class PartialDeclarationForm
{
    [Parameter] public string? Type { get; set; }
    [Parameter] public string? Slug { get; set; }
    [Parameter] public string? ReleaseSlug { get; set; }
    [Parameter] public string? DiscSlugOrIndex { get; set; }
    [Inject] public CacheHelper Cache { get; set; } = null!;
    [Inject] public IEditSuggestionService Suggestions { get; set; } = null!;
    [Inject] public IdEncoder IdEncoder { get; set; } = null!;
    [Inject] public ILogger<PartialDeclarationForm> Logger { get; set; } = null!;

    private readonly string formId = "partial-" + Guid.NewGuid().ToString("N");
    private readonly DeclarationRequest request = new();
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private bool IsDisc => !string.IsNullOrEmpty(DiscSlugOrIndex);
    private string TargetName => IsDisc ? "disc" : "release";
    private bool isLoading = true;
    private bool isLoaded;
    private bool isSubmitting;
    private bool hasOriginal;
    private bool dialogVisible;
    private string? message;
    private string? dialogMessage;
    private string? submittedSuggestionSquid;
    private ReleasePartialDeclaration? releasePartial;
    private DiscPartialDeclaration? discPartial;
    private string? snapshotJson;
    private ReleasePartialUpdateDetails? releaseSnapshot;
    private DiscPartialUpdateDetails? discSnapshot;

    protected override async Task OnInitializedAsync()
    {
        try
        {
            if (string.IsNullOrEmpty(Slug) || string.IsNullOrEmpty(Type))
            {
                return;
            }

            var boxset = Type == "boxset" ? await Cache.GetBoxsetAsync(Slug) : null;
            var item = Type is "movie" or "series" ? await Cache.GetMediaItemDetail(Type, Slug) : null;
            var release = boxset?.Release ?? item?.Releases.FirstOrDefault(r => r.Slug == ReleaseSlug);
            if (release?.Slug == null)
            {
                return;
            }

            if (IsDisc)
            {
                var disc = release.Discs.FirstOrDefault(d => SlugOrIndex.Create(d.Slug, d.Index) == SlugOrIndex.Create(DiscSlugOrIndex));
                if (disc?.Disc == null)
                {
                    return;
                }

                var partial = disc.Disc.Partial;
                discPartial = partial;
                discSnapshot = new(item?.Slug, boxset?.Slug, release.Slug, disc.Slug, disc.Index,
                    PartialStateAction.Keep, partial, disc.Format, disc.ContentHash);
                snapshotJson = JsonSerializer.Serialize(discSnapshot, JsonOptions);
                hasOriginal = partial != null;
                request.DiscReason = PartialReasonChoices.EditableDiscReason(partial?.Reason ?? DiscPartialReason.OnlyIdentifyingMainFeature);
                request.Note = partial?.Note;
            }
            else
            {
                if (item == null)
                {
                    return;
                }

                var partial = release.Partial;
                releasePartial = partial;
                releaseSnapshot = new(item.Slug, null, release.Slug, PartialStateAction.Keep, partial);
                snapshotJson = JsonSerializer.Serialize(releaseSnapshot, JsonOptions);
                hasOriginal = partial != null;
                request.ReleaseReason = partial?.Reason ?? ReleasePartialReason.MissingDisc;
                request.Note = partial?.Note;
            }

            isLoaded = true;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load partial declaration");
        }
        finally
        {
            isLoading = false;
        }
    }

    private void MarkedChanged(bool value)
    {
        if (value) OpenPartialDialog();
    }

    internal void OpenPartialDialog()
    {
        if (!isLoaded || isSubmitting) return;
        dialogMessage = null;
        dialogVisible = true;
    }

    internal void CancelPartialDialog()
    {
        if (isSubmitting) return;
        dialogVisible = false;
        dialogMessage = null;
    }

    internal async Task SuggestReleasePartialAsync(ReleasePartialDeclaration partial)
    {
        if (!dialogVisible || IsDisc || isSubmitting) return;
        await SubmitAsync(new() { Action = PartialStateAction.Set, ReleaseReason = partial.Reason, Note = partial.Note }, true);
    }

    internal async Task SuggestDiscPartialAsync(DiscPartialDeclaration partial)
    {
        if (!dialogVisible || !IsDisc || isSubmitting) return;
        await SubmitAsync(new() { Action = PartialStateAction.Set, DiscReason = partial.Reason, Note = partial.Note }, true);
    }

    private Task Submit() => SubmitAsync(request, false);

    private async Task SubmitAsync(DeclarationRequest proposal, bool fromDialog)
    {
        if (isSubmitting || !isLoaded || proposal.Action == PartialStateAction.Keep)
        {
            return;
        }

        void Report(string? error)
        {
            if (fromDialog) dialogMessage = error;
            else message = error;
        }

        Report(null);
        isSubmitting = true;
        try
        {
            var authState = await AuthenticationState;
            if (proposal.Action != PartialStateAction.Set &&
                !authState.User.IsInRole(DefaultRoles.Administrator))
            {
                Report("Only administrators can remove published partial status.");
                return;
            }

            var userId = await GetCurrentUserIdAsync();
            if (string.IsNullOrEmpty(userId))
            {
                Report("Sign in before changing partial status.");
                return;
            }

            SubmitChangeInput change;
            if (discSnapshot != null)
            {
                var partial = proposal.Action == PartialStateAction.Set
                    ? PartialDeclarations.Normalize(new DiscPartialDeclaration(
                        proposal.DiscReason ?? throw new ArgumentException("Choose a partial identification reason."), proposal.Note)) : null;
                if (Equals(partial, discSnapshot.Partial))
                {
                    Report("The partial status, reason and note have not changed.");
                    return;
                }
                var proposed = discSnapshot with { Action = proposal.Action, Partial = partial };
                change = new(DiscPartialUpdate.Key, JsonSerializer.Serialize(proposed, JsonOptions), snapshotJson);
            }
            else if (releaseSnapshot != null)
            {
                var partial = proposal.Action == PartialStateAction.Set
                    ? PartialDeclarations.Normalize(new ReleasePartialDeclaration(proposal.ReleaseReason, proposal.Note)) : null;
                if (Equals(partial, releaseSnapshot.Partial))
                {
                    Report("The partial status, reason and note have not changed.");
                    return;
                }
                var proposed = releaseSnapshot with { Action = proposal.Action, Partial = partial };
                change = new(ReleasePartialUpdate.Key, JsonSerializer.Serialize(proposed, JsonOptions), snapshotJson);
            }
            else
            {
                return;
            }

            var result = await Suggestions.SubmitAsync(userId, EditSuggestionSource.Web,
                IsDisc ? "Update shared disc partial status" : "Update release partial status", [change]);
            dialogVisible = false;
            submittedSuggestionSquid = IdEncoder.Encode(result.Id);
        }
        catch (ArgumentException ex)
        {
            Report(ex.Message);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to submit partial declaration");
            Report("The partial status change could not be submitted. Please try again.");
        }
        finally
        {
            isSubmitting = false;
        }
    }

    private sealed class DeclarationRequest
    {
        public PartialStateAction Action { get; set; }
        public ReleasePartialReason ReleaseReason { get; set; }
        public DiscPartialReason? DiscReason { get; set; }
        public string? Note { get; set; }
    }
}

using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Services.Admin;
using TheDiscDb.Components.Controls;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Admin;

[Authorize(Roles = DefaultRoles.Administrator)]
public partial class EditSuggestionDetail : ComponentBase
{
    [Parameter]
    public int SuggestionId { get; set; }
    [SupplyParameterFromQuery(Name = "userId")] public string? UserId { get; set; }
    [SupplyParameterFromQuery(Name = "status")] public string? StatusQuery { get; set; }
    [SupplyParameterFromQuery(Name = "queue")] public string? QueueQuery { get; set; }
    [Inject] private NavigationManager Navigation { get; set; } = null!;
    [Inject] private AdminUserNames UserNames { get; set; } = null!;
    [Inject] private AdminReviewQueue ReviewQueue { get; set; } = null!;
    private AdminReviewFilter Filter => new(UserId,
        Enum.TryParse<EditSuggestionStatus>(StatusQuery, true, out var status) ? status : null,
        QueueQuery == "conflicted");
    private ReviewNeighbors neighbors = new(null, null);
    private IReadOnlyDictionary<string, string> names = new Dictionary<string, string>();
    private string UserName(string? id) => id != null ? names.GetValueOrDefault(id, "Unknown user") : "Unknown user";
    private string? frontImageUrl;
    private string newUserFilterUrl => new AdminReviewFilter(suggestion?.UserId, null, Filter.Conflicts).ListUrl;
    private int? loadedSuggestionId;

    [Inject]
    private IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;

    [Inject]
    private IEditSuggestionReviewService ReviewService { get; set; } = null!;

    [CascadingParameter]
    public Task<AuthenticationState> AuthenticationState { get; set; } = null!;

    [Inject]
    private UserManager<TheDiscDbUser> UserManager { get; set; } = null!;

    [Inject]
    private ILogger<EditSuggestionDetail> Logger { get; set; } = null!;

    private EditSuggestion? suggestion;
    private string? actionMessage;
    private bool actionSuccess;
    private bool isProcessing;
    private bool isLoading;
    private bool ControlsBusy => isProcessing || isLoading;
    private string conflictResolution = string.Empty;
    private string suggestionRejectionReason = string.Empty;
    private Dictionary<int, string> rejectionReasons = [];

    // Disc ID conflict resolution context + the admin's chosen destination release-disc per change.
    private Dictionary<int, DiscIdConflictContext> discIdConflicts = [];
    private Dictionary<int, int> selectedDestination = [];

    private static IReadOnlyCollection<string> IdentityFields => ChangePreview.IdentityFields;
    private static IReadOnlyCollection<string> DiscAddOnlyFields => ChangePreview.DiscAddOnlyFields;

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    protected override async Task OnParametersSetAsync()
    {
        isLoading = true;
        try
        {
            if (loadedSuggestionId != SuggestionId)
            {
                actionMessage = null;
                actionSuccess = false;
                conflictResolution = "";
                suggestionRejectionReason = "";
                rejectionReasons.Clear();
                selectedDestination.Clear();
                loadedSuggestionId = SuggestionId;
            }
            await LoadSuggestion();
        }
        finally
        {
            isLoading = false;
        }
    }

    private async Task LoadSuggestion()
    {
        await using var db = await DbFactory.CreateDbContextAsync();
        suggestion = await db.EditSuggestions
            .Include(s => s.Changes.OrderBy(c => c.Ordinal))
            .FirstOrDefaultAsync(s => s.Id == SuggestionId);

        if (suggestion != null)
        {
            names = await UserNames.ResolveAsync([suggestion.UserId, suggestion.ReviewedByUserId]);
            neighbors = AdminReviewQueue.Neighbors(await ReviewQueue.LoadAsync(Filter), suggestion);
            frontImageUrl = await FindFrontImageAsync(db, suggestion);
            foreach (var change in suggestion.Changes)
            {
                rejectionReasons.TryAdd(change.Id, string.Empty);
            }

            // Load Disc ID conflict context (submitted id, target id, candidate release-discs) for
            // any conflicted disc.fields.update change so the admin can attribute the id correctly.
            discIdConflicts = [];
            foreach (var change in suggestion.Changes.Where(c =>
                c.Status == EditSuggestionChangeStatus.Conflicted && c.Type == "disc.fields.update"))
            {
                var context = await ReviewService.GetDiscIdConflictContextAsync(SuggestionId, change.Id);
                if (context is not null)
                {
                    discIdConflicts[change.Id] = context;
                    if (!selectedDestination.ContainsKey(change.Id))
                    {
                        // Default to the first candidate that currently has no id (a likely re-pressed sibling).
                        var preferred = context.Candidates.FirstOrDefault(c => string.IsNullOrEmpty(c.CurrentGlobalDiscId))
                            ?? context.Candidates.FirstOrDefault();
                        if (preferred is not null)
                        {
                            selectedDestination[change.Id] = preferred.ReleaseDiscId;
                        }
                    }
                }
            }
        }
        else
        {
            neighbors = new(null, null);
            frontImageUrl = null;
        }
    }

    private static async Task<string?> FindFrontImageAsync(SqlServerDataContext db, EditSuggestion suggestion)
    {
        foreach (var change in suggestion.Changes.OrderBy(change => change.Ordinal))
        {
            try
            {
                using var payload = JsonDocument.Parse(change.ProposedJson);
                if (payload.RootElement.ValueKind != JsonValueKind.Object) continue;
                string? Read(string key)
                {
                    var property = payload.RootElement.EnumerateObject().FirstOrDefault(item => item.Name.Equals(key, StringComparison.OrdinalIgnoreCase));
                    return property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
                }
                var media = Read("mediaItemSlug");
                var boxset = Read("boxsetSlug");
                var release = Read("releaseSlug");
                if (string.IsNullOrEmpty(release) || string.IsNullOrEmpty(media) && string.IsNullOrEmpty(boxset)) continue;
                var image = await db.Releases.Where(item => item.Slug == release &&
                    (media != null && item.MediaItem != null && item.MediaItem.Slug == media ||
                     boxset != null && item.Boxset != null && item.Boxset.Slug == boxset))
                    .Select(item => item.ImageUrl).FirstOrDefaultAsync();
                if (!string.IsNullOrEmpty(image))
                    return image.StartsWith('/') || image.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? image : "/images/" + image;
            }
            catch (JsonException)
            {
                // Malformed changes remain visible in the detail diff; they cannot resolve a cover.
            }
        }
        return null;
    }

    private async Task NavigateNeighbor(bool next)
    {
        if (ControlsBusy || suggestion == null) return;
        isProcessing = true;
        try
        {
            neighbors = AdminReviewQueue.Neighbors(await ReviewQueue.LoadAsync(Filter), suggestion);
            var id = next ? neighbors.NextId : neighbors.PreviousId;
            if (id != null) Navigation.NavigateTo(Filter.DetailUrl(id.Value));
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Failed to navigate edit suggestion {SuggestionId}", SuggestionId);
            actionMessage = "Could not load the review queue. Try again.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task ApproveChange(int changeId)
    {
        if (ControlsBusy) return;
        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.ApproveChangeAsync(SuggestionId, changeId, userId);
            if (result == null)
            {
                actionMessage = "Change not found or not in a pending state.";
                actionSuccess = false;
            }
            else if (result.Status == EditSuggestionChangeStatus.Conflicted)
            {
                actionMessage = $"Change #{changeId} has a conflict: {result.ConflictReason}";
                actionSuccess = false;
            }
            else
            {
                actionMessage = $"Change #{changeId} approved and applied.";
                actionSuccess = true;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to approve change {ChangeId}", changeId);
            actionMessage = "An error occurred while approving the change.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task RejectChange(int changeId)
    {
        if (ControlsBusy) return;
        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var reason = rejectionReasons.GetValueOrDefault(changeId);
            var result = await ReviewService.RejectChangeAsync(SuggestionId, changeId, userId, reason);
            if (result == null)
            {
                actionMessage = "Change not found or not eligible for rejection.";
                actionSuccess = false;
            }
            else
            {
                actionMessage = $"Change #{changeId} rejected.";
                actionSuccess = true;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to reject change {ChangeId}", changeId);
            actionMessage = "An error occurred while rejecting the change.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task ResolveConflict(int changeId)
    {
        if (ControlsBusy) return;
        if (string.IsNullOrWhiteSpace(conflictResolution))
        {
            actionMessage = "Please provide a resolution note.";
            actionSuccess = false;
            return;
        }

        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.ResolveConflictAsync(SuggestionId, changeId, userId, conflictResolution);
            if (result == null)
            {
                actionMessage = "Change not found or not in a conflicted state.";
                actionSuccess = false;
            }
            else if (result.Status == EditSuggestionChangeStatus.Applied)
            {
                actionMessage = $"Conflict resolved. Change #{changeId} applied.";
                actionSuccess = true;
                conflictResolution = string.Empty;
            }
            else
            {
                actionMessage = $"Change #{changeId} still conflicted: {result.ConflictReason}";
                actionSuccess = false;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to resolve conflict for change {ChangeId}", changeId);
            actionMessage = "An error occurred while resolving the conflict.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task AttributeDiscId(int changeId)
    {
        if (ControlsBusy) return;
        if (!selectedDestination.TryGetValue(changeId, out var destinationReleaseDiscId) || destinationReleaseDiscId <= 0)
        {
            actionMessage = "Please choose a release-disc to attribute the Disc ID to.";
            actionSuccess = false;
            return;
        }

        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.AttributeDiscIdAsync(SuggestionId, changeId, destinationReleaseDiscId, userId);
            if (result == null)
            {
                actionMessage = "Change not found or not resolvable.";
                actionSuccess = false;
            }
            else if (result.Status == EditSuggestionChangeStatus.Applied)
            {
                actionMessage = $"Disc ID attributed. Change #{changeId} applied.";
                actionSuccess = true;
            }
            else
            {
                actionMessage = $"Change #{changeId} still conflicted: {result.ConflictReason}";
                actionSuccess = false;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to attribute Disc ID for change {ChangeId}", changeId);
            actionMessage = "An error occurred while attributing the Disc ID.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task SwapDiscId(int changeId)
    {
        if (ControlsBusy) return;
        if (!selectedDestination.TryGetValue(changeId, out var secondaryReleaseDiscId) || secondaryReleaseDiscId <= 0)
        {
            actionMessage = "Please choose the sibling release-disc that should receive the displaced Disc ID.";
            actionSuccess = false;
            return;
        }

        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.SwapDiscIdAsync(SuggestionId, changeId, secondaryReleaseDiscId, userId);
            if (result == null)
            {
                actionMessage = "Change not found or not resolvable.";
                actionSuccess = false;
            }
            else if (result.Status == EditSuggestionChangeStatus.Applied)
            {
                actionMessage = $"Disc IDs swapped. Change #{changeId} applied.";
                actionSuccess = true;
            }
            else
            {
                actionMessage = $"Change #{changeId} still conflicted: {result.ConflictReason}";
                actionSuccess = false;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to swap Disc ID for change {ChangeId}", changeId);
            actionMessage = "An error occurred while swapping the Disc ID.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task RejectConflictedChange(int changeId)
    {
        if (ControlsBusy) return;
        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var reason = rejectionReasons.GetValueOrDefault(changeId);
            var result = await ReviewService.RejectChangeAsync(SuggestionId, changeId, userId, reason);
            actionMessage = result == null ? "Change not found." : $"Change #{changeId} rejected.";
            actionSuccess = result != null;
            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to reject conflicted change {ChangeId}", changeId);
            actionMessage = "An error occurred while rejecting the change.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task ApproveAll()
    {
        if (ControlsBusy || !CanReview || suggestion?.Changes.Any(change => change.Status == EditSuggestionChangeStatus.Pending) != true)
            return;
        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.ApproveAllPendingAsync(SuggestionId, userId);
            if (result == null)
            {
                actionMessage = "Suggestion not found.";
                actionSuccess = false;
            }
            else
            {
                actionMessage = $"All pending changes processed. Bundle status: {result.Status}";
                actionSuccess = result.Status is EditSuggestionStatus.Approved or EditSuggestionStatus.PartiallyApproved;
            }

            await LoadSuggestion();
            if (actionSuccess && suggestion != null &&
                !suggestion.Changes.Any(change => change.Status is EditSuggestionChangeStatus.Pending or EditSuggestionChangeStatus.Conflicted))
            {
                Navigation.NavigateTo(neighbors.NextId is { } next ? Filter.DetailUrl(next) : Filter.ListUrl);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to approve all changes for suggestion {SuggestionId}", SuggestionId);
            actionMessage = "An error occurred while approving changes.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task RejectSuggestion()
    {
        if (ControlsBusy) return;
        if (string.IsNullOrWhiteSpace(suggestionRejectionReason))
        {
            actionMessage = "Please provide a reason for rejecting the suggestion.";
            actionSuccess = false;
            return;
        }

        isProcessing = true;
        actionMessage = null;

        try
        {
            var userId = await GetAdminUserId();
            var result = await ReviewService.RejectAllChangesAsync(
                SuggestionId,
                userId,
                suggestionRejectionReason);

            if (result is null)
            {
                actionMessage = "Suggestion not found or not eligible for rejection.";
                actionSuccess = false;
            }
            else
            {
                actionMessage = "Suggestion rejected.";
                actionSuccess = true;
                suggestionRejectionReason = string.Empty;
            }

            await LoadSuggestion();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to reject suggestion {SuggestionId}", SuggestionId);
            actionMessage = "An error occurred while rejecting the suggestion.";
            actionSuccess = false;
        }
        finally
        {
            isProcessing = false;
        }
    }

    private async Task<string> GetAdminUserId()
    {
        var authState = await AuthenticationState;
        return UserManager.GetUserId(authState.User)
            ?? throw new InvalidOperationException("Admin user ID could not be resolved.");
    }

    private bool HasRejectionReason(int changeId) =>
        rejectionReasons.TryGetValue(changeId, out var reason) && !string.IsNullOrWhiteSpace(reason);

    private static bool CanCorrectToRejected(EditSuggestionChangeStatus status) =>
        status is EditSuggestionChangeStatus.Approved or EditSuggestionChangeStatus.Applied;

    private bool CanRejectSuggestion =>
        suggestion?.Changes.Any(c => c.Status is not EditSuggestionChangeStatus.Rejected) == true &&
        suggestion.Status is not EditSuggestionStatus.Draft and not EditSuggestionStatus.Withdrawn;

    private void SetDestination(int changeId, Microsoft.AspNetCore.Components.ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), out var id))
        {
            selectedDestination[changeId] = id;
        }
    }

    private static string CandidateLabel(DiscIdConflictCandidate c)
    {
        var name = c.MediaTitle ?? c.MediaItemSlug ?? "(unknown)";
        var disc = string.IsNullOrEmpty(c.DiscSlug) ? $"disc {c.DiscIndex}" : c.DiscSlug;
        var has = string.IsNullOrEmpty(c.CurrentGlobalDiscId) ? "no id" : $"has {c.CurrentGlobalDiscId}";
        return $"{name} / {c.ReleaseSlug} / {disc} — {has}";
    }

    private bool CanReview => suggestion is not null && suggestion.Status.IsReviewable();

    private static string FormatJson(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(doc, IndentedJson);
        }
        catch
        {
            return json;
        }
    }

    private static string GetStatusBadge(EditSuggestionStatus status) => status switch
    {
        EditSuggestionStatus.Pending => "bg-warning text-dark",
        EditSuggestionStatus.InReview => "bg-info text-dark",
        EditSuggestionStatus.Approved => "bg-success",
        EditSuggestionStatus.PartiallyApproved => "bg-success",
        EditSuggestionStatus.Rejected => "bg-danger",
        EditSuggestionStatus.Conflicted => "bg-danger",
        EditSuggestionStatus.Withdrawn => "bg-secondary",
        _ => "bg-light text-dark",
    };

    private static string GetChangeStatusBadge(EditSuggestionChangeStatus status) => status switch
    {
        EditSuggestionChangeStatus.Pending => "bg-warning text-dark",
        EditSuggestionChangeStatus.Approved => "bg-info",
        EditSuggestionChangeStatus.Applied => "bg-success",
        EditSuggestionChangeStatus.Rejected => "bg-danger",
        EditSuggestionChangeStatus.Conflicted => "bg-danger",
        _ => "bg-light text-dark",
    };

    private static (string Text, string Url) GetRootAdminLink() => ("Admin", "/admin");
    private (string Text, string Url) GetChangesLink() => (Filter.Conflicts ? "Disc ID Conflicts" : "Edit Suggestions", Filter.ListUrl);
}

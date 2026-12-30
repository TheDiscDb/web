using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TheDiscDb.Data.Changes.DiscFields;
using TheDiscDb.Components.Controls;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages;

[Authorize]
public partial class DiscEdit : AuthenticatedComponentBase
{
    [Parameter]
    public string? Type { get; set; }

    [Parameter]
    public string? Slug { get; set; }

    [Parameter]
    public string? ReleaseSlug { get; set; }

    [Parameter]
    public string? SlugOrIndex { get; set; }

    [Inject]
    public CacheHelper Cache { get; set; } = null!;

    [Inject]
    public IEditSuggestionService EditSuggestionService { get; set; } = null!;

    [Inject]
    public IDiscPendingSuggestionService PendingSuggestions { get; set; } = null!;

    [Inject]
    public NavigationManager Navigation { get; set; } = null!;

    [Inject]
    public IdEncoder IdEncoder { get; set; } = null!;

    [Inject]
    public ILogger<DiscEdit> Logger { get; set; } = null!;

    [CascadingParameter]
    public HttpContext? HttpContext { get; set; }

    private IDisplayItem? Item { get; set; }
    private Release? Release { get; set; }
    private ReleaseDisc? Disc { get; set; }

    private string? editName;
    private string? editFormat;
    private string? editContentHash;

    private string? originalName;
    private string? originalFormat;
    private string? originalContentHash;
    private string? originalGlobalDiscId;

    private string? summary;
    private string? submitMessage;
    private bool isSubmitting;
    private bool hasSubmitted;
    private bool isReviewing;
    private DiscIdentificationDraft? identification;
    private DiscFieldsDetails? originalDisc;
    private IReadOnlyList<DiscDraftChange> pendingChanges = [];
    private IReadOnlyList<DiscPendingSuggestion> outstandingSuggestions = [];
    private string? pendingLookupError;

    protected override async Task OnInitializedAsync()
    {
        // Handle boxset URL format where Type is not in the route
        if (string.IsNullOrEmpty(Type) && !string.IsNullOrEmpty(Slug) && !string.IsNullOrEmpty(SlugOrIndex))
        {
            Type = "boxset";
        }

        if (string.IsNullOrEmpty(Type) || string.IsNullOrEmpty(Slug))
        {
            return;
        }

        await LoadItemData();

        if (Item == null || Release == null || Disc == null)
        {
            if (HttpContext != null && !HttpContext.Response.HasStarted)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            }

            return;
        }

        editName = Disc.Name;
        editFormat = Disc.Format;
        editContentHash = Disc.ContentHash;

        originalName = editName;
        originalFormat = editFormat;
        originalContentHash = editContentHash;
        originalGlobalDiscId = Disc.GlobalDiscId;
        originalDisc = DiscFieldsUpdate.SnapshotFrom(Disc, IsBoxset() ? null : Slug, IsBoxset() ? Slug : null,
            Release.Slug ?? string.Empty);
        identification = new(Disc, IsBoxset() ? null : Slug, IsBoxset() ? Slug : null, Release.Slug ?? string.Empty);
        await LoadPendingSuggestions();
    }

    private async Task LoadPendingSuggestions()
    {
        try
        {
            var userId = await GetCurrentUserIdAsync();
            if (!string.IsNullOrEmpty(userId))
            {
                outstandingSuggestions = await PendingSuggestions.GetAsync(userId, Disc!.DiscId);
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load outstanding suggestions for disc {Disc}", SlugOrIndex);
            pendingLookupError = "Your pending suggestions could not be loaded. Check My Changes before submitting overlapping edits.";
        }
    }

    // ContentHash is add-only: editable only when the disc currently has none.
    private bool CanAddContentHash => string.IsNullOrEmpty(originalContentHash);

    private static string? NormalizeHash(string? hash)
        => string.IsNullOrWhiteSpace(hash) ? null : hash.Trim().ToUpperInvariant();

    // Disc content hashes are 32-character (MD5) uppercase hex strings.
    private static bool IsValidContentHash(string hash)
        => System.Text.RegularExpressions.Regex.IsMatch(hash, "^[0-9A-Fa-f]{32}$");

    private string? ProposedContentHash =>
        CanAddContentHash ? NormalizeHash(editContentHash) : originalContentHash;

    private bool ContentHashInputInvalid =>
        CanAddContentHash
        && !string.IsNullOrWhiteSpace(editContentHash)
        && !IsValidContentHash(editContentHash.Trim());

    private async Task LoadItemData()
    {
        if (Type!.Equals("Boxset", StringComparison.OrdinalIgnoreCase))
        {
            var boxset = await Cache.GetBoxsetAsync(Slug!);
            Item = boxset;

            if (boxset == null)
            {
                return;
            }

            Release = boxset.Release;
        }
        else
        {
            var item = await Cache.GetMediaItemDetail(Type!, Slug!);
            Item = item;

            if (item == null)
            {
                return;
            }

            Release = item.Releases.FirstOrDefault(r =>
                !string.IsNullOrEmpty(r.Slug) && r.Slug.Equals(ReleaseSlug, StringComparison.OrdinalIgnoreCase));
        }

        if (Release == null)
        {
            return;
        }

        Disc = Release.Discs.FirstOrDefault(d =>
            TheDiscDb.SlugOrIndex.Create(d.Slug, d.Index) == TheDiscDb.SlugOrIndex.Create(SlugOrIndex));
    }

    private bool HasChanges()
    {
        return editName != originalName
            || editFormat != originalFormat
            || (CanAddContentHash && ProposedContentHash != originalContentHash)
            || identification?.Titles.Any(t => t.HasChanges) == true;
    }

    private bool IsValid()
    {
        return !string.IsNullOrWhiteSpace(editName)
            && !string.IsNullOrWhiteSpace(editFormat)
            && !ContentHashInputInvalid
            && identification?.Titles.All(t => t.IsValid) == true;
    }

    private void ShowReview()
    {
        if (!HasChanges() || !IsValid())
        {
            return;
        }
        pendingChanges = BuildChanges();
        isReviewing = true;
    }

    private void BackToEdit()
    {
        isReviewing = false;
        submitMessage = null;
    }

    private IReadOnlyList<DiscDraftChange> BuildChanges()
    {
        var changes = new List<DiscDraftChange>();
        var diffs = new List<DiscDraftField>();
        AddDiffIfChanged(diffs, "Name", originalName, editName);
        AddDiffIfChanged(diffs, "Format", originalFormat, editFormat);
        if (CanAddContentHash)
        {
            AddDiffIfChanged(diffs, "Content Hash", originalContentHash, ProposedContentHash);
        }

        if (diffs.Count > 0)
        {
            var original = originalDisc!;
            var proposed = original with { Name = editName, Format = editFormat, ContentHash = ProposedContentHash };
            changes.Add(DiscDraftChange.Create("Disc Details", diffs, DiscFieldsUpdate.Key, original, proposed));
        }
        changes.AddRange(identification!.BuildChanges());
        return changes;
    }

    private static void AddDiffIfChanged(List<DiscDraftField> diffs, string fieldName, string? current, string? proposed)
    {
        if (current != proposed)
        {
            diffs.Add(new(fieldName, current, proposed));
        }
    }

    private async Task HandleSubmit()
    {
        if (isSubmitting || hasSubmitted || !isReviewing || !IsValid() || pendingChanges.Count == 0)
        {
            return;
        }

        isSubmitting = true;
        submitMessage = null;

        try
        {
            var userId = await GetCurrentUserIdAsync();
            if (string.IsNullOrEmpty(userId))
            {
                submitMessage = "You must be signed in to submit suggestions.";
                return;
            }

            var changes = pendingChanges.Select(c => c.Input).ToList();
            var result = await EditSuggestionService.SubmitAsync(userId, EditSuggestionSource.Web, summary, changes);
            hasSubmitted = true;

            var sqid = IdEncoder.Encode(result.Id);
            var discUrl = GetDiscUrl() + $"?editSubmitted={sqid}";
            Navigation.NavigateTo(discUrl, forceLoad: true);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to submit disc edit suggestions");
            submitMessage = "Something went wrong while submitting your suggestion. Please try again.";
        }
        finally
        {
            isSubmitting = false;
        }
    }

    private string GetDiscUrl()
    {
        if (Item == null || Release == null || Disc == null)
        {
            return "/";
        }

        var link = BreadCrumbHelper.GetDiscLink(Item, Release, Disc);
        return link.Url;
    }

    private List<(string Text, string Url)> GetBreadcrumbs()
    {
        var items = new List<(string Text, string Url)>();
        if (Item != null)
        {
            items.Add(BreadCrumbHelper.GetRootLink(Item));
            items.Add(BreadCrumbHelper.GetMediaItemLink(Item));
        }

        if (Item != null && Release != null)
        {
            items.Add(BreadCrumbHelper.GetReleaseLink(Item, Release));
        }

        if (Item != null && Release != null && Disc != null)
        {
            items.Add(BreadCrumbHelper.GetDiscLink(Item, Release, Disc));
        }

        return items;
    }

    private bool IsBoxset() =>
        Type?.Equals("boxset", StringComparison.OrdinalIgnoreCase) == true;

    private void IdentificationChanged(DiscIdentificationEdit edit)
    {
        var title = identification!.Titles.Single(t => t.Key == edit.Key);
        if (edit.Fields is { } fields)
        {
            title.Proposed = title.Proposed with
            {
                ItemTitle = fields.Title, ItemType = fields.Type, ItemDescription = fields.Description,
                ItemSeason = fields.Season, ItemEpisode = fields.Episode
            };
        }
        foreach (var label in edit.Chapters ?? [])
        {
            title.Chapters.Single(c => c.Original.ChapterIndex == label.Index).Title = label.Text;
        }
        foreach (var label in edit.Tracks ?? [])
        {
            title.Tracks.Single(t => t.Original.TrackIndex == label.Index - 1).Description = label.Text;
        }
    }

    private string GetSuggestionUrl(int id) => $"/changes/my/{IdEncoder.Encode(id)}";
}

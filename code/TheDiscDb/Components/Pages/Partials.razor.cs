using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Controls;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages;

public partial class Partials
{
    [SupplyParameterFromQuery(Name = "category")] public string? CategoryFilter { get; set; }
    [SupplyParameterFromQuery(Name = "media")] public string? Media { get; set; }
    [SupplyParameterFromQuery(Name = "reason")] public string? Reason { get; set; }
    [SupplyParameterFromQuery(Name = "page")] public int? Page { get; set; }
    [Inject] public IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;
    [Inject] public ILogger<Partials> Logger { get; set; } = null!;

    private const int PageSize = 25;
    private string Category => CategoryFilter is "missing-discs" or "declared-incomplete" or "zero-identified" ? CategoryFilter : "all";
    private List<Release> releases = [];
    private int currentPage = 1;
    private int totalCount;
    private int TotalPages => totalCount == 0 ? 1 : 1 + (totalCount - 1) / PageSize;
    private bool loadFailed;

    protected override async Task OnParametersSetAsync()
    {
        loadFailed = false;
        releases = [];
        totalCount = 0;
        try
        {
            await using var db = await DbFactory.CreateDbContextAsync();
            var query = FilterPublished(db.Releases.AsNoTracking(), Category, Media, Reason);
            totalCount = await query.CountAsync();
            currentPage = Math.Clamp(Page ?? 1, 1, TotalPages);
            releases = await query
                .OrderBy(r => r.MediaItem != null ? r.MediaItem.Title : r.Boxset!.Title)
                .ThenBy(r => r.Slug)
                .ThenBy(r => r.Id)
                .Skip((currentPage - 1) * PageSize)
                .Take(PageSize)
                .Include(r => r.MediaItem)
                .Include(r => r.Boxset)
                .Include(r => r.Discs).ThenInclude(d => d.Disc).ThenInclude(d => d!.Titles).ThenInclude(t => t.Item)
                .AsSplitQuery()
                .ToListAsync();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load partial contribution hub");
            loadFailed = true;
        }
    }

    public static IQueryable<Release> FilterPublished(IQueryable<Release> releases, string category, string? media, string? reason)
    {
        var query = releases.Where(r => r.Slug != null &&
            ((r.MediaItem != null && (r.MediaItem.Type == "movie" || r.MediaItem.Type == "series" ||
                r.MediaItem.Type == "Movie" || r.MediaItem.Type == "Series")) || r.Boxset != null));
        if (media == "boxset")
        {
            query = query.Where(r => r.Boxset != null);
        }
        else if (media is "movie" or "series")
        {
            query = query.Where(r => r.MediaItem != null && r.MediaItem.Type != null && r.MediaItem.Type.ToLower() == media);
        }

        var noReason = string.IsNullOrEmpty(reason);
        var releaseReasonValid = Enum.TryParse<ReleasePartialReason>(reason, out var releaseReason)
            && Enum.IsDefined(releaseReason) && releaseReason.ToString() == reason;
        var discReasonValid = Enum.TryParse<DiscPartialReason>(reason, out var discReason)
            && Enum.IsDefined(discReason) && discReason.ToString() == reason;
        var includeMissing = category is "all" or "missing-discs";
        var includePartial = category is "all" or "declared-incomplete";
        var includeZero = category == "zero-identified" || (category == "all" && noReason);

        return query.Where(r =>
            (includeMissing && r.MediaItem != null && r.Partial != null &&
                (noReason || (releaseReasonValid && r.Partial.Reason == releaseReason))) ||
            (includePartial && r.Discs.Any(d => d.Disc != null && d.Disc.Partial != null &&
                (noReason || (discReasonValid && d.Disc.Partial.Reason == discReason)))) ||
            (includeZero && r.Discs.Any(d => d.Disc != null && !d.Disc.Titles.Any(t => t.Item != null))));
    }

    private string PagingUrl => $"/partials?category={Category}&media={Uri.EscapeDataString(Media ?? "")}&reason={Uri.EscapeDataString(Reason ?? "")}";
}

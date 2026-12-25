using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using TheDiscDb.Client;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Pages;

public partial class DiscDetail : ComponentBase
{
    [Parameter]
    public string? Type { get; set; }

    [Parameter]
    public string? Slug { get; set; }

    [Parameter]
    public string? ReleaseSlug { get; set; }

    [Parameter]
    public string? SlugOrIndexString { get; set; }

    [Parameter]
    public string? ContentHash { get; set; }

    [Inject]
    public CacheHelper? Cache { get; set; }

    [CascadingParameter]
    public HttpContext? HttpContext { get; set; }

    [SupplyParameterFromQuery(Name = "editSubmitted")]
    public string? EditSubmittedSquid { get; set; }

    [SupplyParameterFromQuery(Name = "showAllTitles")]
    public bool ShowAllTitles { get; set; }

    private MediaItem? Item { get; set; }
    private Boxset? BoxsetItem { get; set; }
    private Release? DiscRelease { get; set; }
    private ReleaseDisc? Disc { get; set; }
    private DiscNavigation NavigationLinks { get; set; } = new(null, null);

    protected override async Task OnInitializedAsync()
    {
        // Detect the boxset disc case (legacy URL: /boxset/{slug}/discs/{slugOrIndex})
        bool isBoxsetUrl = false;
        if (string.IsNullOrEmpty(this.Type) && !string.IsNullOrEmpty(this.Slug) && !string.IsNullOrEmpty(this.SlugOrIndexString))
        {
            this.Type = "boxset";
            isBoxsetUrl = true;
        }

        // Also handle boxset via /{type}/... route
        if (this.Type?.Equals("boxset", StringComparison.OrdinalIgnoreCase) == true)
        {
            isBoxsetUrl = true;
        }

        if (Cache == null || string.IsNullOrEmpty(Type) || string.IsNullOrEmpty(Slug))
        {
            return;
        }

        if (isBoxsetUrl)
        {
            BoxsetItem = await Cache.GetBoxsetAsync(Slug);
            this.DiscRelease = BoxsetItem?.Release;

            if (this.DiscRelease != null)
            {
                this.Disc = DiscRelease.Discs.FirstOrDefault(d =>
                        SlugOrIndex.Create(d.Slug, d.Index) == SlugOrIndex.Create(SlugOrIndexString));
            }
        }
        else
        {
            Item = await Cache.GetMediaItemDetail(Type, Slug);

            if (Item != null && !string.IsNullOrEmpty(ReleaseSlug))
            {
                DiscRelease = Item.Releases.FirstOrDefault(r =>
                    !string.IsNullOrEmpty(r.Slug) && r.Slug.Equals(ReleaseSlug, StringComparison.OrdinalIgnoreCase));

                if (DiscRelease != null && !string.IsNullOrEmpty(SlugOrIndexString))
                {
                    Disc = DiscRelease.Discs.FirstOrDefault(d =>
                        SlugOrIndex.Create(d.Slug, d.Index) == SlugOrIndex.Create(SlugOrIndexString));
                }
            }
        }

        NavigationLinks = GetDiscNavigation(DiscRelease, Disc, Item, BoxsetItem);

        if (DiscRelease == null || Disc == null)
        {
            if (HttpContext != null && !HttpContext.Response.HasStarted)
            {
                HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
            }
        }
    }

    public static DiscNavigation GetDiscNavigation(Release? release, ReleaseDisc? currentDisc, MediaItem? item, Boxset? boxset)
    {
        if (release == null || currentDisc == null)
        {
            return new(null, null);
        }

        var discs = release.Discs.OrderBy(d => d.Index).ToList();
        int position = discs.IndexOf(currentDisc);
        if (position < 0)
        {
            return new(null, null);
        }

        string? GetUrl(ReleaseDisc disc)
        {
            if (item != null)
            {
                return BreadCrumbHelper.GetDiscLink(item, release, disc).Url;
            }

            return boxset != null ? BreadCrumbHelper.GetBoxsetDiscLink(boxset, disc).Url : null;
        }

        return new(
            position > 0 ? GetUrl(discs[position - 1]) : null,
            position < discs.Count - 1 ? GetUrl(discs[position + 1]) : null);
    }

    private string GetDiscEditUrl()
    {
        if (Item == null && BoxsetItem != null)
        {
            return $"/boxset/{BoxsetItem.Slug}/discs/{SlugOrIndex.Create(Disc?.Slug, Disc?.Index ?? 0)}/edit";
        }

        return $"/{Type}/{Slug}/releases/{ReleaseSlug}/discs/{SlugOrIndexString}/edit";
    }

    private string GetTitleEditUrl(Title title)
    {
        var discUrl = Item != null
            ? BreadCrumbHelper.GetDiscLink(Item, DiscRelease!, Disc!).Url
            : BreadCrumbHelper.GetBoxsetDiscLink(BoxsetItem!, Disc!).Url;
        var extension = NavigationExtensions.GetExtension(title.SourceFile!);
        return $"{discUrl}/{NavigationExtensions.GetFile(title.SourceFile!)}/{(string.IsNullOrEmpty(extension) ? "-" : extension)}/edit";
    }
}

public sealed record DiscNavigation(string? PreviousUrl, string? NextUrl);
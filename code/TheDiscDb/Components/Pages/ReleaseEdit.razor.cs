namespace TheDiscDb.Components.Pages;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public partial class ReleaseEdit
{
    [Parameter] public string? Type { get; set; }
    [Parameter] public string? Slug { get; set; }
    [Parameter] public string? ReleaseSlug { get; set; }

    [Inject] public CacheHelper Cache { get; set; } = null!;
    [CascadingParameter] public HttpContext? HttpContext { get; set; }

    private MediaItem? Item { get; set; }
    private Release? Release { get; set; }

    protected override async Task OnInitializedAsync()
    {
        if (Type != null && Slug != null)
        {
            Item = await Cache.GetMediaItemDetail(Type, Slug);
        }

        Release = Item?.Releases.FirstOrDefault(
            r => !string.IsNullOrEmpty(r.Slug) && r.Slug.Equals(ReleaseSlug, StringComparison.OrdinalIgnoreCase));

        if ((Item == null || Release == null) && HttpContext != null && !HttpContext.Response.HasStarted)
        {
            HttpContext.Response.StatusCode = StatusCodes.Status404NotFound;
        }
    }
}

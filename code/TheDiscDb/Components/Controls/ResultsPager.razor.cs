using Microsoft.AspNetCore.Components;

namespace TheDiscDb.Components.Controls;

public partial class ResultsPager
{
    [Parameter] public int CurrentPage { get; set; } = 1;
    [Parameter] public int TotalPages { get; set; } = 1;
    [Parameter, EditorRequired] public string BaseUrl { get; set; } = "";

    private int FirstVisiblePage => Math.Max(1, CurrentPage - 2);
    private int LastVisiblePage => Math.Min(TotalPages, CurrentPage + 2);
    private string PageUrl(int page) => $"{BaseUrl}{(BaseUrl.Contains('?') ? '&' : '?')}page={page}";
}

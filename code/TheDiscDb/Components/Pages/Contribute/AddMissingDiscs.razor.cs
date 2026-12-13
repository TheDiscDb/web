namespace TheDiscDb.Components.Pages.Contribute;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;

[Authorize]
public partial class AddMissingDiscs : ComponentBase
{
    [Parameter] public string MediaType { get; set; } = string.Empty;
    [Parameter] public string Slug { get; set; } = string.Empty;
    [Parameter] public string ReleaseSlug { get; set; } = string.Empty;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    protected override void OnParametersSet()
    {
        Navigation.NavigateTo($"/{MediaType}/{Uri.EscapeDataString(Slug)}/releases/{Uri.EscapeDataString(ReleaseSlug)}/edit", replace: true);
    }
}

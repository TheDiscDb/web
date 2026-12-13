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
    [Inject] private IConfiguration Configuration { get; set; } = default!;

    private string? error;

    protected override void OnParametersSet()
    {
        error = null;
        if (!Configuration.GetValue<bool>("Contributions:ExistingReleaseEnabled"))
        {
            error = "Missing-disc contributions are not currently available.";
            return;
        }

        Navigation.NavigateTo($"/{MediaType}/{Uri.EscapeDataString(Slug)}/releases/{Uri.EscapeDataString(ReleaseSlug)}/edit", replace: true);
    }
}

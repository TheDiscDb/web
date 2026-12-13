using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using StrawberryShake;
using TheDiscDb.Client.Contributions;
using TheDiscDb.InputModels;
using TheDiscDb.Services;
using TheDiscDb.Core.DiscHash;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Pages.Contribute;

[Authorize]
public partial class EditDisc : CancellableComponentBase
{
    [Parameter]
    public string? ContributionId { get; set; }

    [Parameter]
    public string? DiscId { get; set; }

    [SupplyParameterFromQuery(Name = "returnUrl")]
    public string? ReturnUrl { get; set; }

    [Inject]
    public IContributionClient ContributionClient { get; set; } = default!;

    [Inject]
    public NavigationManager Navigation { get; set; } = default!;
    [Inject] private HttpClient Http { get; set; } = default!;

    private readonly SaveDiscRequest request = new();
    private readonly string[] formats = [.. DiscFormatConstants.ContributionFormats];

    private string? globalDiscId;
    private string? mediaTitle;
    private ContributionNamingSuggestion? DiscNamingSuggestion =>
        ContributionInputGuard.GetNamingSuggestion(
            this.mediaTitle,
            this.request.Name,
            this.request.Slug,
            title => title.Slugify());

    private bool isLoading = true;
    private bool discFound;
    private string? errorMessage;
    private bool isMissingDisc;
    private bool needsManifest;
    private bool isSaving;

    protected override async Task OnInitializedAsync()
    {
        var result = await this.ContributionClient.GetDisc.ExecuteAsync(this.ContributionId!, this.DiscId!, this.CancellationToken);
        if (result?.Data?.MyContributions?.Nodes != null && result.IsSuccessResult())
        {
            var contribution = result.Data.MyContributions.Nodes.FirstOrDefault();
            if (contribution != null)
            {
                this.mediaTitle = contribution.Title;
                this.isMissingDisc = contribution.IsExistingRelease && contribution.MediaType is "movie" or "series";
                var disc = contribution.Discs.FirstOrDefault();
                if (disc != null)
                {
                    this.request.ContentHash = disc.ContentHash;
                    this.request.Name = disc.Name;
                    this.request.Slug = disc.Slug;
                    this.request.Format = disc.Format;
                    this.request.ExistingDiscPath = disc.ExistingDiscPath;
                    this.needsManifest = this.isMissingDisc && string.IsNullOrEmpty(disc.ExistingDiscPath) && !disc.ManifestUploaded;
                    this.globalDiscId = disc.GlobalDiscId;
                    this.discFound = true;
                }
            }
        }

        if (!this.discFound)
        {
            this.errorMessage = "Disc not found.";
        }

        this.isLoading = false;
    }

    async Task HandleValidSubmit()
    {
        if (isSaving) return;
        isSaving = true;
        errorMessage = null;
        try
        {
            if (needsManifest)
            {
                using var attachment = await Http.PostAsync(
                    $"api/contribute/{ContributionId}/discs/{DiscId}/scan/{DiscScanDraft.EncodeHashForRoute(request.ContentHash)}/attach",
                    null, CancellationToken);
                if (!attachment.IsSuccessStatusCode)
                {
                    errorMessage = DiscScanUploader.ExtractErrorDetail(await attachment.Content.ReadAsStringAsync(CancellationToken), "saved disc scan");
                    return;
                }
                needsManifest = false;
            }
            var response = await this.ContributionClient.UpdateDisc.ExecuteAsync(new UpdateDiscInput
            {
                ContributionId = this.ContributionId!,
                DiscId = this.DiscId!,
                Format = request.Format,
                Name = request.Name,
                Slug = request.Slug
            });

            if (response.IsSuccessResult() && response.Data?.UpdateDisc?.UserContributionDisc != null)
            {
                var returnUrl = !string.IsNullOrEmpty(this.ReturnUrl) ? this.ReturnUrl
                    : $"/contribution/{this.ContributionId}/discs/{this.DiscId}";
                this.Navigation!.NavigateTo(returnUrl);
            }
            else
            {
                errorMessage = response.Data?.UpdateDisc?.Errors?.FirstOrDefault() switch
                {
                    IUpdateDisc_UpdateDisc_Errors_InvalidOperationError error => error.Message,
                    IUpdateDisc_UpdateDisc_Errors_ContributionNotFoundError error => error.Message,
                    IUpdateDisc_UpdateDisc_Errors_DiscNotFoundError error => error.Message,
                    IUpdateDisc_UpdateDisc_Errors_AuthenticationError error => error.Message,
                    IUpdateDisc_UpdateDisc_Errors_InvalidIdError error => error.Message,
                    IUpdateDisc_UpdateDisc_Errors_InvalidOwnershipError error => error.Message,
                    _ => response.Errors?.FirstOrDefault()?.Message ?? "The disc details could not be saved. Check its title, format, and unique slug."
                };
            }
        }
        catch (HttpRequestException)
        {
            errorMessage = "The saved scan could not be attached. Your draft is saved; retry to continue.";
        }
        finally { isSaving = false; }
    }

    private void DiscTitleChanged(ChangeEventArgs args)
    {
        if (args?.Value != null)
        {
            string title = args.Value.ToString()!;
            this.request.Name = title;

            if (!string.IsNullOrEmpty(title))
            {
                this.request.Slug = title.Slugify();
            }
        }
    }

    private void ApplyDiscNamingSuggestion()
    {
        var suggestion = this.DiscNamingSuggestion;
        if (suggestion?.CanApply != true)
        {
            return;
        }

        this.request.Name = suggestion.SuggestedName!;
        this.request.Slug = suggestion.SuggestedSlug!;
    }
}

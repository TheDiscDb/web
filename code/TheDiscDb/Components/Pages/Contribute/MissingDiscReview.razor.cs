namespace TheDiscDb.Components.Pages.Contribute;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.GraphQL.Contribute;
using TheDiscDb.GraphQL.Contribute.Exceptions;
using TheDiscDb.InputModels;
using TheDiscDb.Services;
using TheDiscDb.Services.Contributions;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

[Authorize]
public partial class MissingDiscReview : AuthenticatedComponentBase
{
    [Parameter] public string ContributionId { get; set; } = string.Empty;
    [Inject] private IDbContextFactory<SqlServerDataContext> Factory { get; set; } = default!;
    [Inject] private IdEncoder Encoder { get; set; } = default!;
    [Inject] private ExistingReleaseContributionService Targets { get; set; } = default!;
    [Inject] private ContributionSubmissionService Submission { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private UserContribution? contribution;
    private UserContributionDisc? disc;
    private Release? release;
    private string? error;
    private IReadOnlyList<string> validationErrors = [];
    private readonly List<string> contents = [];
    private bool isSubmitting;
    private string TargetUrl => ExistingReleaseContributionService.TargetUrl(contribution!);
    private string DetailsUrl => $"/contribution/{ContributionId}/disc/{Encoder.Encode(disc!.Id)}/edit?returnUrl=/contribution/{ContributionId}/addition";
    private string IdentifyUrl => $"/contribution/{ContributionId}/discs/{Encoder.Encode(disc!.Id)}/identify";
    private string StatusBadgeClass => contribution?.Status switch
    {
        UserContributionStatus.Pending => "info",
        UserContributionStatus.Approved => "success",
        UserContributionStatus.Rejected => "danger",
        _ => "secondary"
    };

    protected override async Task OnParametersSetAsync()
    {
        contribution = null;
        error = null;
        contents.Clear();
        try
        {
            await using var database = await Factory.CreateDbContextAsync();
            var userId = await GetCurrentUserIdAsync();
            var id = Encoder.Decode(ContributionId);
            var current = await database.UserContributions.AsNoTracking()
                .Include(item => item.Discs).ThenInclude(item => item.Items)
                .SingleOrDefaultAsync(item => item.Id == id && item.UserId == userId);
            if (current?.IsSingleDiscAddition != true)
                throw new InvalidOperationException("Missing-disc contribution not found.");
            contribution = current;
            if (current.Discs.Count != 1)
                throw new InvalidOperationException("This flow requires one disc per contribution. The saved draft has not been changed.");
            disc = current.Discs.Single();
            release = await Targets.ResolveAsync(current.Target!.MediaType, current.Target.MediaSlug, current.Target.ReleaseSlug);
            if (current.Status.IsEditableByOwner())
            {
                if (string.IsNullOrWhiteSpace(disc.Name) || string.IsNullOrWhiteSpace(disc.Slug) ||
                    (string.IsNullOrEmpty(disc.ExistingDiscPath) && !disc.ManifestUploaded && !disc.LogsUploaded))
                {
                    Navigation.NavigateTo(DetailsUrl, replace: true);
                    return;
                }
                if (string.IsNullOrEmpty(disc.ExistingDiscPath) && disc.Items.Count == 0 && !disc.IsPartial)
                {
                    Navigation.NavigateTo(IdentifyUrl, replace: true);
                    return;
                }
                validationErrors = await Submission.ValidateAsync(current, CancellationToken.None);
            }
            if (string.IsNullOrEmpty(disc.ExistingDiscPath))
            {
                contents.AddRange(disc.Items.OrderBy(item => item.Id)
                    .Select(item => $"{item.Name} ({item.Type}, {item.Duration})"));
            }
            else
            {
                var source = await ExistingDiscPathValidator.ValidateAsync(disc.ExistingDiscPath, database, CancellationToken.None);
                var keyIsIndex = int.TryParse(source.DiscSlug, out var index);
                var stored = await database.ReleaseDiscs.AsNoTracking()
                    .Include(item => item.Disc!).ThenInclude(item => item.Titles).ThenInclude(item => item.Item)
                    .SingleAsync(item => item.Release!.MediaItem!.Type == source.MediaType &&
                        item.Release.MediaItem.Externalids.Tmdb == source.ExternalId &&
                        item.Release.Slug == source.ReleaseSlug &&
                        (item.Slug == source.DiscSlug || (keyIsIndex && (item.Slug == null || item.Slug == "") && item.Index == index)));
                contents.AddRange(stored.Titles.Where(item => item.HasItem).OrderBy(item => item.Index)
                    .Select(item => $"{item.Description} ({item.ItemType}, {item.Duration})"));
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or InvalidDiscPathException)
        {
            error = exception.Message;
        }
    }

    private async Task SubmitAsync()
    {
        if (isSubmitting || contribution == null) return;
        isSubmitting = true;
        try
        {
            var result = await Submission.SubmitAsync(contribution.Id, await GetCurrentUserIdAsync() ?? string.Empty, CancellationToken.None);
            validationErrors = result.Errors;
            if (result.Succeeded)
                Navigation.NavigateTo($"/contribution/{ContributionId}/addition/submitted");
        }
        finally { isSubmitting = false; }
    }
}

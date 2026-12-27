using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client.Pages.Contribute;
using TheDiscDb.Components.Pages.Contribute;
using TheDiscDb.InputModels;
using TheDiscDb.Services;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Admin;

[Authorize(Roles = DefaultRoles.Administrator)]
public partial class DiscDetails : ComponentBase, IAsyncDisposable
{
    [Inject]
    private IDbContextFactory<SqlServerDataContext> DbFactory { get; set; } = null!;

    [Inject]
    private UserManager<TheDiscDbUser> UserManager { get; set; } = null!;

    [Inject]
    private NavigationManager Navigation { get; set; } = null!;

    [Parameter]
    public string? ContributionId { get; set; }

    [Parameter]
    public string? DiscId { get; set; }

    private SqlServerDataContext database = default!;
    private UserContribution? Contribution { get; set; }
    private UserContributionDisc? Disc { get; set; }
    private IQueryable<UserContributionDiscItem>? Items { get; set; }
    private TheDiscDbUser? User { get; set; }
    private PartialDraftInput partialInput = new();
    private string? saveError;
    private bool autoSlug = true;
    private bool AutoSlug
    {
        get => autoSlug;
        set
        {
            autoSlug = value;
            if (value && Disc != null) Disc.Slug = Disc.Name.Slugify();
        }
    }
    private ContributionNamingSuggestion? NamingSuggestion => ContributionInputGuard.GetNamingSuggestion(
        Contribution?.Title, Disc?.Name, Disc?.Slug, title => title.Slugify());

    private void DiscTitleChanged(ChangeEventArgs args)
    {
        if (Disc == null) return;
        Disc.Name = args.Value?.ToString() ?? "";
        if (autoSlug) Disc.Slug = Disc.Name.Slugify();
    }

    private void ApplyNamingSuggestion()
    {
        if (Disc != null && NamingSuggestion is { CanApply: true } suggestion)
        {
            Disc.Name = suggestion.SuggestedName!;
            Disc.Slug = suggestion.SuggestedSlug!;
        }
    }

    readonly string[] formats = [.. DiscFormatConstants.ContributionFormats];

    protected override async Task OnInitializedAsync()
    {
        if (DbFactory != null)
        {
            this.database = await DbFactory.CreateDbContextAsync();

            this.Contribution = await database.UserContributions
                .AsSplitQuery()
                .Include(c => c.Discs)
                    .ThenInclude(d => d.Items).ThenInclude(item => item.Chapters)
                .Include(c => c.Discs)
                    .ThenInclude(d => d.Items).ThenInclude(item => item.AudioTracks)
                .Include(c => c.Discs)
                    .ThenInclude(d => d.Items).ThenInclude(item => item.SubtitleTracks)
                .FirstOrDefaultAsync(uc => uc.Id.ToString() == ContributionId);

            if (this.Contribution != null && !string.IsNullOrEmpty(this.DiscId))
            {
                this.Disc = this.Contribution.Discs.FirstOrDefault(d => d.Id.ToString() == this.DiscId);
                if (this.Disc != null)
                {
                    this.Items = this.Disc.Items.AsQueryable();
                    partialInput = PartialDraftInput.From(this.Disc);
                }
            }

            if (!string.IsNullOrEmpty(this.Contribution?.UserId))
            {
                this.User = await UserManager.FindByIdAsync(this.Contribution.UserId);
            }
        }
    }

    string Truncate(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }

        return text.Length <= maxLength ? text : text.Substring(0, maxLength) + "...";
    }

    async Task HandleValidSubmit()
    {
        saveError = null;
        if (this.Disc != null)
        {
            if (string.IsNullOrEmpty(this.Disc.ExistingDiscPath))
            {
                try
                {
                    if (partialInput.Action == PartialStateAction.Clear)
                        throw new ArgumentException("Change a published disc's partial status through Suggest Edits.");
                    this.Disc.UpdatePartialState(partialInput.Action,
                        partialInput.Action == PartialStateAction.Set ? partialInput.Reason : null,
                        partialInput.Action == PartialStateAction.Set ? partialInput.Note : null);
                }
                catch (ArgumentException exception)
                {
                    saveError = exception.Message;
                    return;
                }
            }
            await this.database.SaveChangesAsync();
            Navigation.NavigateTo($"/admin/contribution/{ContributionId}");
        }
    }


    public async ValueTask DisposeAsync() => await database.DisposeAsync();
}

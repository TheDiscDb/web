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

    readonly string[] formats = [.. DiscFormatConstants.ContributionFormats];

    protected override async Task OnInitializedAsync()
    {
        if (DbFactory != null)
        {
            this.database = await DbFactory.CreateDbContextAsync();

            this.Contribution = await database.UserContributions
                .Include(c => c.Discs)
                .ThenInclude(d => d.Items)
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
        }
    }


    public async ValueTask DisposeAsync() => await database.DisposeAsync();
}

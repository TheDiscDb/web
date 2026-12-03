using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client;
using TheDiscDb.Services;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Components.Pages.Admin;

public partial class ContributorPolicyEditor : CancellableComponentBase
{
    [Parameter, EditorRequired] public string UserId { get; set; } = "";
    [Inject] private ContributorPolicyService Policy { get; set; } = null!;
    [Inject] private IDbContextFactory<SqlServerDataContext> Factory { get; set; } = null!;
    [CascadingParameter] private Task<AuthenticationState> AuthState { get; set; } = null!;
    private ContributorExperienceOverride experience;
    private bool trusted;
    private bool saving;
    private bool saved;
    private bool loading = true;
    private bool canSave;
    private string? error;
    private DateTimeOffset? establishedAt;
    private List<ContributorPolicyAudit> audit = [];
    protected override async Task OnParametersSetAsync()
    {
        this.loading = true;
        this.canSave = false;
        var id = this.UserId;
        try
        {
            await this.Policy.IsBeginnerAsync(id, this.CancellationToken);
            await using var db = await this.Factory.CreateDbContextAsync(this.CancellationToken);
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == id, this.CancellationToken);
            var entries = await db.ContributorPolicyAudits.Where(a => a.UserId == id).OrderByDescending(a => a.Id).Take(20).ToListAsync(this.CancellationToken);
            if (id != this.UserId || this.CancellationToken.IsCancellationRequested)
                return;
            this.experience = user.ExperienceOverride;
            this.trusted = user.IsTrustedContributor;
            this.establishedAt = user.EstablishedAt;
            this.audit = entries;
            this.canSave = true;
        }
        catch (OperationCanceledException) when (this.CancellationToken.IsCancellationRequested) { }
        catch (Exception) { this.error = "Unable to load contributor settings."; }
        finally { this.loading = false; }
    }
    private async Task Save()
    {
        this.saving = true;
        this.saved = false;
        this.error = null;
        try
        {
            await this.Policy.UpdateAsync((await this.AuthState).User, this.UserId, this.experience, this.trusted, this.CancellationToken);
            await this.OnParametersSetAsync();
            this.saved = true;
        }
        catch (OperationCanceledException) when (this.CancellationToken.IsCancellationRequested) { }
        catch (Exception) { this.error = "Unable to save contributor settings."; }
        finally { this.saving = false; }
    }
}
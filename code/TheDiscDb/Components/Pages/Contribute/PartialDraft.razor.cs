namespace TheDiscDb.Components.Pages.Contribute;

using System.Data;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.InputModels;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

public partial class PartialDraft
{
    [Parameter] public string ContributionId { get; set; } = string.Empty;
    [Inject] private IDbContextFactory<SqlServerDataContext> Factory { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private IdEncoder Encoder { get; set; } = default!;
    private UserContribution? contribution;
    private PartialDraftInput releaseInput = new();
    private readonly Dictionary<int, PartialDraftInput> discInputs = [];
    private InputBaseline? releaseBaseline;
    private readonly Dictionary<int, InputBaseline> discBaselines = [];
    private string? error;
    private bool saving;

    protected override async Task OnParametersSetAsync()
    {
        await using var database = await Factory.CreateDbContextAsync();
        var id = Encoder.Decode(ContributionId);
        var owner = await GetCurrentUserIdAsync();
        contribution = await database.UserContributions.AsNoTracking().Include(item => item.Discs)
            .SingleOrDefaultAsync(item => item.Id == id && item.UserId == owner);
        if (contribution == null)
        {
            error = "Contribution not found.";
            return;
        }
        Encoder.EncodeInPlace(contribution);
        releaseInput = PartialDraftInput.From(contribution);
        releaseBaseline = new(releaseInput with { }, new(contribution.PartialAction, contribution.PartialReason, contribution.PartialNote));
        discInputs.Clear();
        discBaselines.Clear();
        foreach (var disc in contribution.Discs)
        {
            var input = PartialDraftInput.From(disc);
            discInputs.Add(disc.Id, input);
            discBaselines.Add(disc.Id, new(input with { }, new(disc.PartialAction, disc.PartialReason, disc.PartialNote)));
        }
    }

    private async Task SaveAsync()
    {
        if (saving || contribution == null) return;
        saving = true;
        error = null;
        try
        {
            await using var database = await Factory.CreateDbContextAsync();
            var owner = await GetCurrentUserIdAsync();
            await database.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                database.ChangeTracker.Clear();
                await using var transaction = database.Database.IsRelational()
                    ? await database.Database.BeginTransactionAsync(IsolationLevel.Serializable) : null;
                var current = await database.UserContributions.Include(item => item.Discs)
                    .SingleOrDefaultAsync(item => item.Id == contribution.Id && item.UserId == owner);
                if (current == null || !current.Status.IsEditableByOwner())
                    throw new InvalidOperationException("This contribution can no longer be edited.");
                var editableDiscIds = current.Discs.Where(disc => string.IsNullOrEmpty(disc.ExistingDiscPath)).Select(disc => disc.Id).ToHashSet();
                if (!editableDiscIds.SetEquals(contribution.Discs.Where(disc => string.IsNullOrEmpty(disc.ExistingDiscPath)).Select(disc => disc.Id)))
                    throw new InvalidOperationException("The contribution's discs changed. Reload before saving.");
                if (!current.IsExistingRelease && current.BoxsetId == null &&
                    Changed(releaseInput, releaseBaseline!))
                {
                    EnsureCurrent(releaseBaseline!, new(current.PartialAction, current.PartialReason, current.PartialNote));
                    if (releaseInput.Action == PartialStateAction.Clear)
                        throw new ArgumentException("A new release has no published partial status to remove.");
                    current.UpdatePartialState(releaseInput.Action,
                        releaseInput.Action == PartialStateAction.Set ? releaseInput.Reason : null,
                        releaseInput.Action == PartialStateAction.Set ? releaseInput.Note : null);
                }
                foreach (var disc in current.Discs)
                {
                    if (!string.IsNullOrEmpty(disc.ExistingDiscPath)) continue;
                    if (!discInputs.TryGetValue(disc.Id, out var input))
                        throw new InvalidOperationException("The contribution's discs changed. Reload before saving.");
                    var baseline = discBaselines[disc.Id];
                    if (!Changed(input, baseline)) continue;
                    EnsureCurrent(baseline, new(disc.PartialAction, disc.PartialReason, disc.PartialNote));
                    if (input.Action == PartialStateAction.Clear)
                        throw new ArgumentException("Change a published disc's partial status through Suggest Edits.");
                    disc.UpdatePartialState(input.Action,
                        input.Action == PartialStateAction.Set ? input.Reason : null,
                        input.Action == PartialStateAction.Set ? input.Note : null);
                }
                await database.SaveChangesAsync();
                if (transaction != null) await transaction.CommitAsync();
            });
            Navigation.NavigateTo($"/contribution/{ContributionId}/review");
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            error = exception.Message;
        }
        finally { saving = false; }
    }

    private static PartialStateSnapshot Effective(PartialDraftInput input) => new(input.Action,
        input.Action == PartialStateAction.Set ? input.Reason : null,
        input.Action == PartialStateAction.Set ? input.Note : null);

    private static bool Changed(PartialDraftInput input, InputBaseline baseline) => Effective(input) != Effective(baseline.Input);

    private static void EnsureCurrent(InputBaseline baseline, PartialStateSnapshot current)
    {
        if (baseline.Saved != current)
            throw new InvalidOperationException("This partial status changed in another editor. Reload before saving your changes.");
    }

    private sealed record PartialStateSnapshot(PartialStateAction Action, string? Reason, string? Note);
    private sealed record InputBaseline(PartialDraftInput Input, PartialStateSnapshot Saved);
}

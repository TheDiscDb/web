using Microsoft.AspNetCore.Components;
using StrawberryShake;
using TheDiscDb.Client.Contributions;

namespace TheDiscDb.Client.Controls;

public partial class ContributionIncompleteEditor
{
    [Parameter, EditorRequired] public string ContributionId { get; set; } = string.Empty;
    [Parameter] public string? DiscId { get; set; }
    [Parameter] public bool IsPartial { get; set; }
    [Parameter] public string? Reason { get; set; }
    [Parameter] public string? Note { get; set; }
    [Parameter] public bool Disabled { get; set; }
    [Parameter] public EventCallback<bool> MarkedIncompleteChanged { get; set; }
    [Parameter] public EventCallback<bool> BusyChanged { get; set; }
    [Inject] public IContributionClient ContributionClient { get; set; } = default!;

    private string? loadedKey;
    private bool markedIncomplete;
    private string? reason;
    private string? note;
    private string? savedReason;
    private string? savedNote;
    private bool dialogVisible;
    private bool saving;
    private string? error;

    private bool IsDisc => DiscId != null;
    private string TargetName => IsDisc ? "disc" : "release";
    private string Label => $"Mark this {TargetName} as partial";
    private string HelpText => (IsDisc
        ? "Use this when some or all titles still need identification. "
        : "Use this when one or more physical discs are missing from this release. ") +
        "Checking opens a reason dialog.";

    protected override void OnParametersSet()
    {
        var key = $"{ContributionId}/{DiscId}";
        if (loadedKey == key) return;
        loadedKey = key;
        markedIncomplete = IsPartial;
        reason = savedReason = Reason;
        note = savedNote = Note;
        dialogVisible = false;
        error = null;
    }

    private async Task CheckboxChangedAsync(bool value) => await OnMarkedChangedAsync(value);
    private async Task EditClickedAsync() => await OpenDialogAsync();
    private async Task ConfirmClickedAsync() => await ConfirmAsync();
    private async Task CancelClickedAsync() => await CancelAsync();

    internal async Task OnMarkedChangedAsync(bool value)
    {
        if (Disabled || saving || dialogVisible) return;
        error = null;
        if (value)
            await OpenDialogAsync();
        else if (markedIncomplete)
            await PersistAsync(false);
    }

    private async Task OpenDialogAsync()
    {
        if (Disabled || saving || dialogVisible) return;
        reason = IsDisc ? TheDiscDb.InputModels.PartialReasonChoices.EditableDiscReason(savedReason) : savedReason;
        note = savedNote;
        error = null;
        dialogVisible = true;
        await BusyChanged.InvokeAsync(true);
        StateHasChanged();
    }

    private async Task DialogVisibilityChangedAsync(bool visible)
    {
        if (!visible) await CancelAsync();
    }

    internal async Task CancelAsync()
    {
        if (saving) return;
        dialogVisible = false;
        error = null;
        await BusyChanged.InvokeAsync(false);
        StateHasChanged();
    }

    internal async Task<bool> ConfirmAsync()
    {
        if (Disabled || saving || !dialogVisible) return false;
        error = null;
        if (string.IsNullOrWhiteSpace(reason))
        {
            error = $"Choose a reason for marking this {TargetName} as partial.";
            StateHasChanged();
            return false;
        }
        if (string.IsNullOrWhiteSpace(note))
        {
            error = IsDisc
                ? "Add a public note explaining what still needs identification."
                : "Add a public note explaining which discs are missing.";
            StateHasChanged();
            return false;
        }

        return await PersistAsync(true);
    }

    private async Task<bool> PersistAsync(bool incomplete)
    {
        saving = true;
        await BusyChanged.InvokeAsync(true);
        StateHasChanged();
        try
        {
            var response = await ContributionClient.UpdateContributionPartialState.ExecuteAsync(new UpdateContributionPartialStateInput
            {
                ContributionId = ContributionId,
                DiscId = DiscId,
                Action = incomplete ? PartialStateAction.Set : PartialStateAction.Keep,
                Reason = incomplete ? reason : null,
                Note = incomplete ? note : null,
            });
            var payload = response.Data?.UpdateContributionPartialState;
            if (!response.IsSuccessResult() || payload?.UserContribution == null || payload.Errors?.Count > 0)
            {
                error = payload?.Errors?.FirstOrDefault() switch
                {
                    IUpdateContributionPartialState_UpdateContributionPartialState_Errors_ArgumentError failure => failure.Message,
                    IUpdateContributionPartialState_UpdateContributionPartialState_Errors_InvalidOperationError failure => failure.Message,
                    _ => response.Errors.FirstOrDefault()?.Message ?? "The partial status could not be saved. Please try again."
                };
                return false;
            }

            markedIncomplete = incomplete;
            if (incomplete)
            {
                savedReason = reason;
                savedNote = note;
                dialogVisible = false;
            }
            await MarkedIncompleteChanged.InvokeAsync(markedIncomplete);
            return true;
        }
        catch (HttpRequestException)
        {
            error = "The partial status could not be saved. Check your connection and try again.";
            return false;
        }
        finally
        {
            saving = false;
            await BusyChanged.InvokeAsync(dialogVisible);
            StateHasChanged();
        }
    }
}

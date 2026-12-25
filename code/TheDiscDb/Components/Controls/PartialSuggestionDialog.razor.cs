using Microsoft.AspNetCore.Components;
using TheDiscDb.InputModels;

namespace TheDiscDb.Components.Controls;

public partial class PartialSuggestionDialog
{
    [Parameter] public bool Visible { get; set; }
    [Parameter] public bool Saving { get; set; }
    [Parameter] public bool IsDisc { get; set; }
    [Parameter] public ReleasePartialDeclaration? ReleasePartial { get; set; }
    [Parameter] public DiscPartialDeclaration? DiscPartial { get; set; }
    [Parameter] public string? Error { get; set; }
    [Parameter] public EventCallback<ReleasePartialDeclaration> ReleaseSaveRequested { get; set; }
    [Parameter] public EventCallback<DiscPartialDeclaration> DiscSaveRequested { get; set; }
    [Parameter] public EventCallback CancelRequested { get; set; }

    private bool wasVisible;
    private ReleasePartialReason? releaseReason;
    private DiscPartialReason? discReason;
    private string? note;
    private string? validationMessage;
    private string TargetName => IsDisc ? "disc" : "release";

    protected override void OnParametersSet()
    {
        if (Visible && !wasVisible)
        {
            releaseReason = ReleasePartial?.Reason;
            discReason = DiscPartial?.Reason == DiscPartialReason.LogsOnlyForOthersToComplete ? null : DiscPartial?.Reason;
            note = IsDisc ? DiscPartial?.Note : ReleasePartial?.Note;
            validationMessage = null;
        }
        wasVisible = Visible;
    }

    private async Task ConfirmAsync()
    {
        if (Saving) return;
        validationMessage = null;
        if (IsDisc ? discReason == null : releaseReason == null)
        {
            validationMessage = $"Choose a reason for marking this {TargetName} as partial.";
            return;
        }
        if (string.IsNullOrWhiteSpace(note))
        {
            validationMessage = IsDisc
                ? "Add a public note explaining what still needs identification."
                : "Add a public note explaining which discs are missing.";
            return;
        }
        if (IsDisc)
            await DiscSaveRequested.InvokeAsync(new DiscPartialDeclaration(discReason!.Value, note));
        else
            await ReleaseSaveRequested.InvokeAsync(new ReleasePartialDeclaration(releaseReason!.Value, note));
    }

    private async Task CancelAsync()
    {
        if (!Saving) await CancelRequested.InvokeAsync();
    }

    private async Task VisibilityChangedAsync(bool visible)
    {
        if (!visible) await CancelAsync();
    }
}

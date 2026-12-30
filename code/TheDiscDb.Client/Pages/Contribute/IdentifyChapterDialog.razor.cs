using Microsoft.AspNetCore.Components;
using Syncfusion.Blazor.Popups;
using Syncfusion.Blazor.SplitButtons;
using TheDiscDb.Client.Controls.Identification;

namespace TheDiscDb.Client.Pages.Contribute;

public partial class IdentifyChapterDialog
{
    private SfDialog? dialog;
    [Parameter, EditorRequired] public ItemIdentification Item { get; set; } = null!;
    [Parameter] public bool ClipboardHasChapters { get; set; }
    [Parameter] public string? ClipboardWarning { get; set; }
    [Parameter] public bool Visible { get; set; }
    [Parameter] public EventCallback<bool> VisibleChanged { get; set; }
    [Parameter] public EventCallback<MenuEventArgs> OnCopy { get; set; }
    [Parameter] public EventCallback OnPaste { get; set; }
    [Parameter] public EventCallback OnSave { get; set; }
    [Parameter] public EventCallback OnCancel { get; set; }
    private IReadOnlyList<IdentificationLabel> ChapterLabels => Item.Chapters.Select(c => new IdentificationLabel(c.Index, c.Title)).ToArray();
    private void ChangeChapter(IdentificationLabel label) => Item.Chapters.Single(c => c.Index == label.Index).Title = label.Text;
    public Task HideAsync() => dialog?.HideAsync() ?? Task.CompletedTask;
}

using Microsoft.AspNetCore.Components;
using Syncfusion.Blazor.Inputs;

namespace TheDiscDb.Client.Pages.Contribute;

/// <summary>
/// Upload control and preview for one release cover image. The parent owns the image URL
/// and preview state, and applies each <see cref="ReleaseCoverImageChange"/>.
/// </summary>
public partial class ReleaseCoverImageInput : ComponentBase
{
    [Parameter, EditorRequired]
    public ReleaseCoverSide Side { get; set; }

    [Parameter, EditorRequired]
    public Guid StorageId { get; set; }

    [Parameter, EditorRequired]
    public string Label { get; set; } = string.Empty;

    [Parameter]
    public bool Required { get; set; }

    [Parameter]
    public bool ShowPreview { get; set; }

    [Parameter]
    public EventCallback<ReleaseCoverImageChange> OnChange { get; set; }

    [Parameter]
    public RenderFragment? ChildContent { get; set; }

    [Inject]
    public HttpClient HttpClient { get; set; } = default!;

    private SfUploader? uploader;

    /// <summary>
    /// Shows a file uploaded outside the control (for example, copied from a boxset) in its file list.
    /// </summary>
    public async Task ShowUploadedFileAsync(Syncfusion.Blazor.Inputs.FileInfo file)
    {
        if (this.uploader != null)
        {
            await this.uploader.CreateFileList([file]);
        }
    }

    private Task FileSelected(SelectedEventArgs args) => this.OnChange.InvokeAsync(ReleaseCoverImageChange.Selected);

    private Task UploadSucceeded(SuccessEventArgs args) => this.OnChange.InvokeAsync(ReleaseCoverImageChange.Uploaded);

    private Task Removed(RemovingEventArgs args) => this.OnChange.InvokeAsync(ReleaseCoverImageChange.Removed);

    private async Task BeforeRemove(BeforeRemoveEventArgs args)
    {
        if (this.uploader != null)
        {
            await this.uploader.ClearAllAsync();
            await this.HttpClient.PostAsync(ReleaseCoverImages.RemoveUrl(this.StorageId, this.Side), null);
            await this.OnChange.InvokeAsync(ReleaseCoverImageChange.Removed);
        }
    }
}

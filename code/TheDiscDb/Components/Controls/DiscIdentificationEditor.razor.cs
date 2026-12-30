using Microsoft.AspNetCore.Components;
using TheDiscDb.Client.Controls.Identification;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Services.Server;

namespace TheDiscDb.Components.Controls;

public partial class DiscIdentificationEditor
{
    [Parameter, EditorRequired] public DiscIdentificationDraft Draft { get; set; } = null!;
    [Parameter, EditorRequired] public string DiscUrl { get; set; } = "";
    [Parameter] public string? MediaType { get; set; }
    [Parameter] public IReadOnlyList<DiscPendingSuggestion> PendingSuggestions { get; set; } = [];
    [Parameter] public EventCallback<DiscIdentificationEdit> OnChanged { get; set; }
    [Inject] public IdEncoder IdEncoder { get; set; } = null!;

    private DiscTitleDraft? activeTitle;
    private DialogKind dialog;
    private int dialogKey;
    private enum DialogKind { Item, Chapters, Audio, Subtitles }

    private IReadOnlyList<IdentificationTitleRow> Rows => Draft.Titles.Select(title => new IdentificationTitleRow
    {
        Key = title.Key,
        Index = title.Original.TitleIndex,
        Source = title.Original.SourceFile,
        SegmentMap = title.Original.SegmentMap,
        Duration = title.Original.Duration,
        DisplaySize = title.DisplaySize,
        SizeBytes = title.Size > 0 ? title.Size : null,
        Comment = title.Original.Comment,
        Fields = Fields(title),
        HasChapters = title.Chapters.Count > 0,
        ChapterEditUrl = GetChapterEditUrl(title.Original.SourceFile),
        HasAudio = title.Tracks.Any(t => t.IsAudio),
        HasSubtitles = title.Tracks.Any(t => !t.IsAudio),
        IsStaged = title.HasChanges,
        PendingLinks = PendingSuggestions.Where(s => s.TitleIndex == title.Original.TitleIndex)
            .Select(s => new IdentificationPendingLink("Pending suggestion", $"/changes/my/{IdEncoder.Encode(s.SuggestionId)}"))
            .Distinct().ToList()
    }).ToList();

    private string? GetChapterEditUrl(string? sourceFile)
    {
        if (string.IsNullOrEmpty(sourceFile))
        {
            return null;
        }

        var file = NavigationExtensions.GetFile(sourceFile);
        var extension = NavigationExtensions.GetExtension(sourceFile);
        var titlePath = string.IsNullOrEmpty(extension) ? file : $"{file}/{extension}";
        return $"{DiscUrl}/{titlePath}/chapters/edit";
    }

    private static IdentificationFields Fields(DiscTitleDraft title) =>
        new(title.Proposed.ItemTitle, title.Proposed.ItemType, title.Proposed.ItemDescription,
            title.Proposed.ItemSeason, title.Proposed.ItemEpisode);

    private IReadOnlyList<IdentificationLabel> ChapterLabels => activeTitle!.Chapters
        .Select(c => new IdentificationLabel(c.Original.ChapterIndex, c.Title)).ToList();

    private IReadOnlyList<IdentificationLabel> TrackLabels => activeTitle!.Tracks
        .Where(t => t.IsAudio == (dialog == DialogKind.Audio))
        .Select(t => new IdentificationLabel(t.Original.TrackIndex + 1, t.Description, t.Context)).ToList();

    private void EditItem(string key) => Open(key, DialogKind.Item);
    private void EditChapters(string key) => Open(key, DialogKind.Chapters);
    private void EditAudio(string key) => Open(key, DialogKind.Audio);
    private void EditSubtitles(string key) => Open(key, DialogKind.Subtitles);
    private void Open(string key, DialogKind kind)
    {
        activeTitle = Draft.Titles.Single(t => t.Key == key);
        dialog = kind;
        dialogKey++;
    }
    private void Close() => activeTitle = null;
    private void VisibilityChanged(bool visible)
    {
        if (!visible) Close();
    }
    private Task SaveItem(IdentificationFields fields) => OnChanged.InvokeAsync(new(activeTitle!.Key, Fields: fields));
    private Task SaveChapters(IReadOnlyList<IdentificationLabel> labels) => OnChanged.InvokeAsync(new(activeTitle!.Key, Chapters: labels));
    private Task SaveTracks(IReadOnlyList<IdentificationLabel> labels) => OnChanged.InvokeAsync(new(activeTitle!.Key, Tracks: labels));
}

public sealed record DiscIdentificationEdit(
    string Key,
    IdentificationFields? Fields = null,
    IReadOnlyList<IdentificationLabel>? Chapters = null,
    IReadOnlyList<IdentificationLabel>? Tracks = null);

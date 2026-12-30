using System.Text.Json;
using TheDiscDb.Data.Changes.Chapter;
using TheDiscDb.Data.Changes.DiscItemFields;
using TheDiscDb.Data.Changes.Track;
using TheDiscDb.InputModels;

namespace TheDiscDb.Services.EditSuggestions;

public sealed class DiscIdentificationDraft
{
    public IReadOnlyList<DiscTitleDraft> Titles { get; }

    public DiscIdentificationDraft(ReleaseDisc disc, string? mediaItemSlug, string? boxsetSlug, string releaseSlug)
    {
        var discKey = SlugOrIndex.Create(disc.Slug, disc.Index).UrlValue;
        Titles = disc.Titles.OrderBy(t => t.Index)
            .Select(t => new DiscTitleDraft(t, mediaItemSlug, boxsetSlug, releaseSlug, discKey)).ToList();
    }

    public IReadOnlyList<DiscDraftChange> BuildChanges() => Titles.SelectMany(t => t.BuildChanges()).ToList();

    internal static string? ChangedText(string? original, string? edited) =>
        string.IsNullOrEmpty(original) && string.IsNullOrEmpty(edited) ? original : edited ?? string.Empty;
}

public sealed class DiscTitleDraft
{
    public DiscItemFieldsDetails Original { get; }
    public DiscItemFieldsDetails Proposed { get; set; }
    public string? DisplaySize { get; }
    public long Size { get; }
    public IReadOnlyList<DiscChapterDraft> Chapters { get; }
    public IReadOnlyList<DiscTrackDraft> Tracks { get; }
    public string Key => Original.TitleIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string Heading => string.IsNullOrEmpty(Original.SourceFile)
        ? $"Title {Original.TitleIndex}" : $"Title {Original.TitleIndex}: {Original.SourceFile}";
    public bool HasChanges => HasIdentificationChange ||
        Chapters.Any(c => DiscIdentificationDraft.ChangedText(c.Original.Title, c.Title) != c.Original.Title) ||
        Tracks.Any(t => DiscIdentificationDraft.ChangedText(t.Original.Description, t.Description) != t.Original.Description);
    public bool IsValid => !HasIdentificationChange ||
        (!string.IsNullOrWhiteSpace(Proposed.ItemTitle) && !string.IsNullOrWhiteSpace(Proposed.ItemType) &&
         (!string.Equals(Proposed.ItemType, "Episode", StringComparison.OrdinalIgnoreCase) ||
          (!string.IsNullOrWhiteSpace(Proposed.ItemSeason) && !string.IsNullOrWhiteSpace(Proposed.ItemEpisode))));

    internal DiscTitleDraft(Title title, string? mediaItemSlug, string? boxsetSlug, string releaseSlug, string discKey)
    {
        Original = DiscItemFieldsUpdate.SnapshotFrom(title, mediaItemSlug, boxsetSlug, releaseSlug, discKey);
        Proposed = Original;
        DisplaySize = title.DisplaySize;
        Size = title.Size;
        Chapters = title.Item?.Chapters.OrderBy(c => c.Index).Select(c => new DiscChapterDraft(
            ChapterUpdate.SnapshotFrom(c, mediaItemSlug, boxsetSlug, releaseSlug, discKey, title.Index))).ToList() ?? [];
        Tracks = title.Tracks.Where(t => t.IsTrackType("Audio") || t.IsTrackType("Subtitles"))
            .OrderBy(t => t.Index).Select(t => new DiscTrackDraft(
                TrackFieldsUpdate.SnapshotFrom(t, mediaItemSlug, boxsetSlug, releaseSlug, discKey, title.Index))).ToList();
    }

    private DiscItemFieldsDetails Identification => Original with
    {
        HasItem = Original.HasItem || !string.IsNullOrWhiteSpace(Proposed.ItemTitle),
        ItemTitle = DiscIdentificationDraft.ChangedText(Original.ItemTitle, Proposed.ItemTitle),
        ItemType = DiscIdentificationDraft.ChangedText(Original.ItemType, Proposed.ItemType),
        ItemDescription = DiscIdentificationDraft.ChangedText(Original.ItemDescription, Proposed.ItemDescription),
        ItemSeason = DiscIdentificationDraft.ChangedText(Original.ItemSeason, Proposed.ItemSeason),
        ItemEpisode = DiscIdentificationDraft.ChangedText(Original.ItemEpisode, Proposed.ItemEpisode),
    };

    private bool HasIdentificationChange => Identification != Original;

    public IReadOnlyList<DiscDraftChange> BuildChanges()
    {
        var changes = new List<DiscDraftChange>();
        var identification = Identification;
        if (identification != Original)
        {
            var diffs = new List<DiscDraftField>();
            AddField(diffs, "Title", Original.ItemTitle, identification.ItemTitle);
            AddField(diffs, "Type", Original.ItemType, identification.ItemType);
            AddField(diffs, "Description", Original.ItemDescription, identification.ItemDescription);
            AddField(diffs, "Season", Original.ItemSeason, identification.ItemSeason);
            AddField(diffs, "Episode", Original.ItemEpisode, identification.ItemEpisode);
            changes.Add(DiscDraftChange.Create(Heading, diffs, DiscItemFieldsUpdate.Key, Original, identification));
        }

        foreach (var chapter in Chapters)
        {
            var proposed = chapter.Original with
            {
                Title = DiscIdentificationDraft.ChangedText(chapter.Original.Title, chapter.Title)
            };
            if (proposed != chapter.Original)
            {
                changes.Add(DiscDraftChange.Create(Heading,
                    [new($"Chapter {proposed.ChapterIndex}", chapter.Original.Title, proposed.Title)],
                    ChapterUpdate.Key, chapter.Original, proposed));
            }
        }

        foreach (var track in Tracks)
        {
            var proposed = track.Original with
            {
                Description = DiscIdentificationDraft.ChangedText(track.Original.Description, track.Description)
            };
            if (proposed != track.Original)
            {
                changes.Add(DiscDraftChange.Create(Heading,
                    [new($"{track.Original.Type} track {track.Original.TrackIndex + 1}", track.Original.Description, proposed.Description)],
                    TrackFieldsUpdate.Key, track.Original, proposed));
            }
        }
        return changes;
    }

    private static void AddField(List<DiscDraftField> diffs, string field, string? original, string? proposed)
    {
        if (original != proposed)
        {
            diffs.Add(new(field, original, proposed));
        }
    }
}

public sealed class DiscChapterDraft(ChapterDetails original)
{
    public ChapterDetails Original { get; } = original;
    public string? Title { get; set; } = original.Title;
}

public sealed class DiscTrackDraft(TrackFieldsDetails original)
{
    public TrackFieldsDetails Original { get; } = original;
    public string? Description { get; set; } = original.Description;
    public bool IsAudio => MakeMkv.IdentifyTitlePresentation.IsAudio(Original.Type);
    public string Context => $"{Original.Name} {Original.AudioType} ({Original.Language ?? Original.LanguageCode ?? "Unknown"})";
}

public sealed record DiscDraftField(string Field, string? Current, string? Proposed);

public sealed record DiscDraftChange(string Group, IReadOnlyList<DiscDraftField> Fields, SubmitChangeInput Input)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static DiscDraftChange Create<T>(string group, IReadOnlyList<DiscDraftField> fields, string type, T original, T proposed) =>
        new(group, fields, new(type, JsonSerializer.Serialize(proposed, JsonOptions), JsonSerializer.Serialize(original, JsonOptions)));
}

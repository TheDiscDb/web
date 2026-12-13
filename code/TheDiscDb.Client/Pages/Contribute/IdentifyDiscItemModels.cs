using System.ComponentModel.DataAnnotations;
using TheDiscDb.Client.Contributions;

namespace TheDiscDb.Client.Pages.Contribute;

public class EpisodeIdentification
{
    [Required]
    public string? Season { get; set; }
    [Required]
    public string? Episode { get; set; }
}

public class ChapterItem
{
    public int Index { get; set; }
    public string? Title { get; set; }
}

public abstract class TrackLabelItem
{
    public int Index { get; set; }
    public string? Title { get; set; }
    public IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments? Segment { get; set; }

    public string GetDisplayName() => this.Segment == null ? "" : this.FormatName(this.Segment);

    protected abstract string FormatName(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments segment);
}

public sealed class AudioTrackItem : TrackLabelItem
{
    public const string SegmentType = "Audio";

    protected override string FormatName(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments segment)
        => MakeMkv.IdentifyTitlePresentation.AudioName(segment.Name, segment.AudioType);
}

public sealed class SubtitleTrackItem : TrackLabelItem
{
    public const string SegmentType = "Subtitles";

    protected override string FormatName(IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments segment)
        => MakeMkv.IdentifyTitlePresentation.SubtitleName(segment.Name);
}

public static class TrackLabels
{
    /// <summary>
    /// Creates one label per segment of <paramref name="segmentType"/>, numbered from 1, using any saved title for that index.
    /// </summary>
    public static IEnumerable<T> FromSegments<T>(
        IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles title,
        string segmentType,
        Func<int, string?>? savedTitle = null)
        where T : TrackLabelItem, new()
    {
        int index = 1;
        foreach (var segment in title.Segments.Where(s => s.Type != null && s.Type.Equals(segmentType, StringComparison.OrdinalIgnoreCase)))
        {
            yield return new T
            {
                Index = index,
                Title = savedTitle?.Invoke(index) ?? "",
                Segment = segment
            };
            index++;
        }
    }
}

public class ItemIdentification
{
    public required IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles Title { get; set; }
    [Required]
    public required string ItemTitle { get; set; }
    public string? Description { get; set; }
    public required string Type { get; set; }
    public EpisodeIdentification? Episode { get; set; } = new EpisodeIdentification();
    public string? DatabaseId { get; set; }
    public List<ChapterItem> Chapters { get; set; } = new List<ChapterItem>();
    public List<AudioTrackItem> AudioTracks { get; set; } = new List<AudioTrackItem>();
    public List<SubtitleTrackItem> SubtitleTracks { get; set; } = new List<SubtitleTrackItem>();
    public bool EpisodeTitleUserEdited { get; set; } = false;
    public Dictionary<IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs, IEnumerable<IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs_Items>> ChapterMatches { get; set; } = new Dictionary<IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs, IEnumerable<IGetDiscLogs_DiscLogs_DiscLogs_Contribution_Discs_Items>>();

    // These map to non-null GraphQL inputs, but a disc description is not obliged to carry them:
    // MakeMKV omits fields it cannot determine, and the optical disc manifest marks them optional.
    // Sending an empty value keeps the mutation usable instead of failing in the generated serializer.
    private string Size => this.Title.DisplaySize ?? string.Empty;
    private string Duration => this.Title.Length ?? string.Empty;
    private string SegmentMap => this.Title.SegmentMap ?? string.Empty;
    private string Source => this.Title.Playlist ?? string.Empty;
    private int VideoSegmentCount => this.Title.Segments.Count(t => t.Type != null && t.Type.Equals("Video", StringComparison.OrdinalIgnoreCase));

    public AddItemToDiscInput ToAddInput(string contributionId, string discId) => new()
    {
        ContributionId = contributionId,
        DiscId = discId,
        ChapterCount = this.Title.ChapterCount,
        Description = this.Description,
        Duration = this.Duration,
        Name = this.ItemTitle,
        SegmentCount = this.VideoSegmentCount,
        SegmentMap = this.SegmentMap,
        Size = this.Size,
        Source = this.Source,
        Type = this.Type,
        Season = this.Episode?.Season,
        Episode = this.Episode?.Episode
    };

    public EditItemOnDiscInput ToEditInput(string contributionId, string discId) => new()
    {
        ContributionId = contributionId,
        DiscId = discId,
        ItemId = this.DatabaseId!,
        ChapterCount = this.Title.ChapterCount,
        Description = this.Description,
        Duration = this.Duration,
        Name = this.ItemTitle,
        SegmentCount = this.VideoSegmentCount,
        SegmentMap = this.SegmentMap,
        Size = this.Size,
        Source = this.Source,
        Type = this.Type,
        Season = this.Episode?.Season,
        Episode = this.Episode?.Episode
    };
}

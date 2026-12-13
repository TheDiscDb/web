using TheDiscDb.Client.Contributions;
using TheDiscDb.Client.Pages.Contribute;

namespace TheDiscDb.UnitTests.Client;

public class IdentifyDiscItemModelsTests
{
    private static GetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments_Segment Segment(string? type, string name = "seg")
        => new(type, name, audioType: null, languageCode: null, language: null);

    private static GetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Title Title(
        IReadOnlyList<IGetDiscLogs_DiscLogs_DiscLogs_Info_Titles_Segments> segments,
        string? length = "1:30:00",
        string? displaySize = "20.1 GB",
        string? playlist = "00800.mpls",
        string? segmentMap = "1,2,3")
        => new(index: 0, chapterCount: 12, length, displaySize, size: 0, playlist, segmentMap, comment: null, javaComment: null, segments);

    [Test]
    public async Task ToAddInput_MapsTitleAndIdentification()
    {
        var item = new ItemIdentification
        {
            Title = Title([Segment("Video"), Segment("video"), Segment("Audio"), Segment(null)]),
            ItemTitle = "Pilot",
            Description = "First episode",
            Type = "Episode",
            Episode = new EpisodeIdentification { Season = "1", Episode = "2" }
        };

        var input = item.ToAddInput("contrib", "disc");

        await Assert.That(input.ContributionId).IsEqualTo("contrib");
        await Assert.That(input.DiscId).IsEqualTo("disc");
        await Assert.That(input.Name).IsEqualTo("Pilot");
        await Assert.That(input.Description).IsEqualTo("First episode");
        await Assert.That(input.Type).IsEqualTo("Episode");
        await Assert.That(input.ChapterCount).IsEqualTo(12);
        await Assert.That(input.Duration).IsEqualTo("1:30:00");
        await Assert.That(input.Size).IsEqualTo("20.1 GB");
        await Assert.That(input.Source).IsEqualTo("00800.mpls");
        await Assert.That(input.SegmentMap).IsEqualTo("1,2,3");
        await Assert.That(input.SegmentCount).IsEqualTo(2);
        await Assert.That(input.Season).IsEqualTo("1");
        await Assert.That(input.Episode).IsEqualTo("2");
    }

    [Test]
    public async Task ToEditInput_SendsEmptyValuesForMissingDiscFields()
    {
        var item = new ItemIdentification
        {
            Title = Title([], length: null, displaySize: null, playlist: null, segmentMap: null),
            ItemTitle = "Extras",
            Type = "Extra",
            Episode = null,
            DatabaseId = "DXl"
        };

        var input = item.ToEditInput("contrib", "disc");

        await Assert.That(input.ItemId).IsEqualTo("DXl");
        await Assert.That(input.Duration).IsEqualTo(string.Empty);
        await Assert.That(input.Size).IsEqualTo(string.Empty);
        await Assert.That(input.Source).IsEqualTo(string.Empty);
        await Assert.That(input.SegmentMap).IsEqualTo(string.Empty);
        await Assert.That(input.SegmentCount).IsEqualTo(0);
        await Assert.That(input.Season).IsNull();
        await Assert.That(input.Episode).IsNull();
    }

    [Test]
    public async Task FromSegments_NumbersMatchingSegmentsAndAppliesSavedTitles()
    {
        var title = Title([Segment("Video"), Segment("Audio", "a1"), Segment("Subtitles"), Segment("AUDIO", "a2"), Segment("Audio", "a3")]);

        var tracks = TrackLabels.FromSegments<AudioTrackItem>(title, AudioTrackItem.SegmentType, i => i == 2 ? "Commentary" : null).ToList();

        await Assert.That(tracks.Select(t => t.Index)).IsEquivalentTo([1, 2, 3]);
        await Assert.That(tracks.Select(t => t.Segment!.Name)).IsEquivalentTo(["a1", "a2", "a3"]);
        await Assert.That(tracks.Select(t => t.Title)).IsEquivalentTo(["", "Commentary", ""]);
    }

    [Test]
    public async Task GetDisplayName_WithoutSegment_IsEmpty()
    {
        await Assert.That(new SubtitleTrackItem().GetDisplayName()).IsEqualTo(string.Empty);
    }
}

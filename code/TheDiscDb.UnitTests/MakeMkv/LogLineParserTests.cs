namespace TheDiscDb.UnitTests.MakeMkvTools;

using MakeMkv;

public class LogLineParserTests
{
    [Test]
    public async Task DriveScanLogLine_ParsesIndexAndQuotedCommas()
    {
        const string line = "DRV:1,2,999,12,\"BD-ROM HL-DT-ST, UH12NS30 1.03\",\"SEASON 2, DISC 1\",\"E:\"";

        var drive = DriveScanLogLine.Parse(line);

        await Assert.That(drive.Index).IsEqualTo(1);
        await Assert.That(drive.Visible).IsTrue();
        await Assert.That(drive.Flags).IsEqualTo("12");
        await Assert.That(drive.DriveName).IsEqualTo("BD-ROM HL-DT-ST, UH12NS30 1.03");
        await Assert.That(drive.DiscName).IsEqualTo("SEASON 2, DISC 1");
        await Assert.That(drive.DriveLetter).IsEqualTo("E:");
        await Assert.That(drive.OriginalLine).IsEqualTo(line);
    }

    [Test]
    public async Task SegmentInformationLogLine_ParsesTrackIndexAndQuotedCommas()
    {
        var segment = SegmentInformationLogLine.Parse("SINFO:3,35,30,0,\"PGS Greek, Moder  (forced only)\"");

        await Assert.That(segment.TrackIndex).IsEqualTo(3);
        await Assert.That(segment.SegmentIndex).IsEqualTo(35);
        await Assert.That(segment.Code).IsEqualTo(30);
        await Assert.That(segment.SubCode).IsEqualTo(0);
        await Assert.That(segment.Message).IsEqualTo("PGS Greek, Moder  (forced only)");
    }

    [Test]
    public async Task SourceInformationLogLine_ParsesQuotedCommas()
    {
        var source = SourceInformationLogLine.Parse("CINFO:2,0,\"Mr Selfridge, Season 2\"");

        await Assert.That(source.Code).IsEqualTo(2);
        await Assert.That(source.Message).IsEqualTo("Mr Selfridge, Season 2");
    }

    [Test]
    public async Task TrackInformationLogLine_ParsesQuotedCommas()
    {
        var track = TrackInformationLogLine.Parse("TINFO:4,2,0,\"Mr Selfridge, Season 2\"");

        await Assert.That(track.Index).IsEqualTo(4);
        await Assert.That(track.Code).IsEqualTo(2);
        await Assert.That(track.Message).IsEqualTo("Mr Selfridge, Season 2");
    }

    [Test]
    public async Task TrackInformationLogLine_UnquotedMessage_DoesNotThrow()
    {
        var track = TrackInformationLogLine.Parse("TINFO:0,8,0,12");

        await Assert.That(track.Code).IsEqualTo(8);
        await Assert.That(track.Message).IsEqualTo("12");
    }

    [Test]
    public async Task Organize_SubtitleNameWithComma_KeepsFullLanguageName()
    {
        string[] lines =
        [
            "TCOUNT:1",
            "TINFO:0,8,0,\"12\"",
            "SINFO:0,0,1,6201,\"Video\"",
            "SINFO:0,1,1,6203,\"Subtitles\"",
            "SINFO:0,1,4,0,\"Greek, Moder\"",
        ];

        var disc = LogParser.Organize(LogParser.Parse(lines));

        var subtitle = disc.Titles.Single().Segments.Single(s => s.Index == 1);
        await Assert.That(subtitle.Language).IsEqualTo("Greek, Moder");
    }

    [Test]
    public async Task CleanLogs_DriveNameWithComma_RedactsWholeName()
    {
        string[] lines = ["DRV:0,2,999,12,\"BD-ROM VENDOR, SERIAL123\",\"DISC\",\"E:\""];

        var cleaned = LogParser.CleanLogs(lines, out bool changed).Single();

        await Assert.That(changed).IsTrue();
        await Assert.That(cleaned).DoesNotContain("SERIAL123");
    }
}

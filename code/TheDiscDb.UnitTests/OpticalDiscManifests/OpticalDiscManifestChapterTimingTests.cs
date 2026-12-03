namespace TheDiscDb.UnitTests.OpticalDiscManifests;

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.InputModels;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

public class OpticalDiscManifestChapterTimingTests
{
    internal const string Manifest = """
        {
          "schemaVersion": 1,
          "producer": { "name": "thediscdb", "version": "1.0.0" },
          "disc": {
            "format": "blu-ray",
            "identifiers": [
              { "kind": "thediscdb-content-hash", "value": "57B059114B517DF43BE4D05FCA0869FA" }
            ],
            "titles": [{
              "source": { "path": "BDMV/PLAYLIST/00001.mpls" },
              "durationSeconds": 1200,
              "chapters": [{ "startSeconds": 0 }, { "startSeconds": 450.123456789 }],
              "segments": [{ "clip": "00001" }]
            }]
          }
        }
        """;

    [Test]
    public async Task ApplyToDisc_MatchedTitle_PreservesPreciseStartsAndChapterNames()
    {
        var manifest = CreateManifest();
        var disc = CreateDisc(manifest, out var sourceInfo);
        var chapters = disc.Titles.Single().Item!.Chapters;

        var warnings = OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);

        await Assert.That(warnings.Count).IsEqualTo(0);
        await Assert.That(chapters.Single(c => c.Index == 1).StartSeconds).IsEqualTo(0d);
        await Assert.That(chapters.Single(c => c.Index == 2).StartSeconds).IsEqualTo(450.123456789d);
        await Assert.That(chapters.Single(c => c.Index == 2).Title).IsEqualTo("Ending");
    }

    [Test]
    [Arguments("disc")]
    [Arguments("source")]
    [Arguments("part")]
    [Arguments("runtime")]
    [Arguments("segments")]
    [Arguments("declared-count")]
    [Arguments("source-count")]
    [Arguments("ambiguous")]
    [Arguments("count-only")]
    [Arguments("negative")]
    [Arguments("non-finite")]
    [Arguments("unordered")]
    [Arguments("beyond-runtime")]
    [Arguments("indices")]
    public async Task ApplyToDisc_UnsafeMatch_KeepsNamesClearsTimesAndWarns(string problem)
    {
        var manifest = CreateManifest();
        var disc = CreateDisc(manifest, out var sourceInfo);
        var title = manifest.Disc!.Titles.Single();
        var storedTitle = disc.Titles.Single();
        switch (problem)
        {
            case "disc": disc.ContentHash = new string('A', 32); break;
            case "source": storedTitle.SourceFile = "00002.mpls"; break;
            case "part": title.Source!.Part = 1; break;
            case "runtime": storedTitle.Duration = "0:21:00"; break;
            case "segments": storedTitle.SegmentMap = "2"; break;
            case "declared-count": title.ChapterCount = 3; break;
            case "source-count": sourceInfo.Titles[0].ChapterCount = 3; break;
            case "ambiguous": manifest.Disc.Titles.Add(title); break;
            case "count-only": title.Chapters.Clear(); title.ChapterCount = 2; break;
            case "negative": title.Chapters[0].StartSeconds = -1; break;
            case "non-finite": title.Chapters[1].StartSeconds = double.NaN; break;
            case "unordered": title.Chapters[1].StartSeconds = 0; break;
            case "beyond-runtime": title.Chapters[1].StartSeconds = 1200; break;
            case "indices": storedTitle.Item!.Chapters.Single(c => c.Index == 2).Index = 3; break;
            default: throw new ArgumentOutOfRangeException(nameof(problem));
        }

        var warnings = OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);

        await Assert.That(warnings.Count).IsEqualTo(1);
        await Assert.That(warnings[0]).Contains("Chapter names have been kept");
        await Assert.That(storedTitle.Item!.Chapters.All(c => c.StartSeconds is null)).IsTrue();
        await Assert.That(storedTitle.Item.Chapters.Select(c => c.Title).Order().ToArray())
            .IsEquivalentTo(new string?[] { "Ending", "Opening" });
    }

    [Test]
    public async Task ApplyToDisc_ExtraColorBarsLabel_DoesNotTrimOrInventTiming()
    {
        var manifest = CreateManifest();
        var disc = CreateDisc(manifest, out var sourceInfo);
        var chapters = disc.Titles.Single().Item!.Chapters;
        chapters.Add(new Chapter { Index = 3, Title = "Color bars" });

        var warnings = OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);

        await Assert.That(warnings.Single()).Contains("chapter count");
        await Assert.That(chapters.Count).IsEqualTo(3);
        await Assert.That(chapters.All(c => c.StartSeconds is null)).IsTrue();
        await Assert.That(chapters.Single(c => c.Index == 3).Title).IsEqualTo("Color bars");
    }

    [Test]
    public async Task ApplyToDisc_DvdCellRounding_DoesNotScaleOrTruncateActualStarts()
    {
        var manifest = CreateManifest();
        manifest.Disc!.Format = "dvd";
        var title = manifest.Disc.Titles.Single();
        title.Source = new() { Title = 7, TitleSet = 2, TitleSetTitle = 1 };
        title.DurationSeconds = 61.8;
        title.Segments = [
            new() { Cell = 1, DurationSeconds = 30.9 },
            new() { Cell = 2, DurationSeconds = 30.9 }
        ];
        title.Chapters[1].StartSeconds = 61.4;
        var disc = CreateDisc(manifest, out var sourceInfo);
        disc.Titles.Single().SourceFile = "7";

        var warnings = OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);

        await Assert.That(warnings.Count).IsEqualTo(0);
        await Assert.That(disc.Titles.Single().Duration).IsEqualTo("0:01:00");
        await Assert.That(disc.Titles.Single().Item!.Chapters.Single(c => c.Index == 2).StartSeconds).IsEqualTo(61.4d);
    }

    [Test]
    public async Task ApplyToDisc_SplitPlaylist_MatchesPartNotManifestArrayIndex()
    {
        var manifest = CreateManifest();
        var title = manifest.Disc!.Titles.Single();
        title.Source!.Part = 2;
        manifest.Disc.Titles.Insert(0, new OpticalDiscManifestTitle
        {
            Source = new() { Path = title.Source.Path, Part = 1 },
            DurationSeconds = 1200,
            Chapters = [new() { StartSeconds = 0 }, new() { StartSeconds = 100 }],
            Segments = title.Segments
        });
        var disc = CreateDisc(manifest, out var sourceInfo, titleIndex: 1);

        var warnings = OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);

        await Assert.That(warnings.Count).IsEqualTo(0);
        await Assert.That(disc.Titles.Single().Item!.Chapters.Single(c => c.Index == 2).StartSeconds).IsEqualTo(450.123456789d);
    }

    [Test]
    public async Task ChapterTimestamps_JsonAndDatabaseRoundTrip_PreserveKnownZeroFractionAndUnknown()
    {
        var manifest = CreateManifest();
        var disc = CreateDisc(manifest, out var sourceInfo);
        OpticalDiscManifestChapterTimings.ApplyToDisc(manifest, disc, sourceInfo);
        disc.Titles.Single().Item!.Chapters.Add(new Chapter { Index = 3, Title = "Unknown" });
        string json = JsonSerializer.Serialize(disc, JsonHelper.JsonOptions);
        var restored = JsonSerializer.Deserialize<Disc>(json, JsonHelper.JsonOptions)!;
        using var database = ChangeTestSeed.CreateDbContext();
        database.Discs.Add(restored);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        var chapters = await database.Chapters.OrderBy(c => c.Index).ToListAsync();
        await Assert.That(chapters[0].StartSeconds).IsEqualTo(0d);
        await Assert.That(chapters[1].StartSeconds).IsEqualTo(450.123456789d);
        await Assert.That(chapters[2].StartSeconds).IsNull();
        await Assert.That(json).Contains("\"StartSeconds\": 0");
        var legacy = JsonSerializer.Deserialize<Chapter>("""{"Index":1,"Title":"Existing name"}""")!;
        await Assert.That(legacy.StartSeconds).IsNull();
    }

    internal static OpticalDiscManifestDocument CreateManifest() =>
        new OpticalDiscManifestValidator().Parse(Manifest).Document!;

    private static Disc CreateDisc(OpticalDiscManifestDocument manifest, out MakeMkv.DiscInfo sourceInfo, int titleIndex = 0)
    {
        sourceInfo = OpticalDiscManifestMapper.ToDiscInfo(manifest);
        var title = sourceInfo.Titles[titleIndex];
        return new Disc
        {
            ContentHash = OpticalDiscManifestMapper.GetContentHash(manifest),
            Titles = [
                new Title
                {
                    Index = title.Index,
                    SourceFile = title.Playlist,
                    Duration = title.Length,
                    SegmentMap = title.SegmentMap,
                    Item = new DiscItemReference
                    {
                        Chapters = [
                            new Chapter { Index = 2, Title = "Ending", StartSeconds = 999 },
                            new Chapter { Index = 1, Title = "Opening", StartSeconds = 999 }
                        ]
                    }
                }
            ]
        };
    }
}

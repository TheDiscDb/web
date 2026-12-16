using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TheDiscDb.OpticalDiscManifest.Generation;
using TheDiscDb.OpticalDiscManifest.Models;
using TheDiscDb.OpticalDiscParsers.Bdmv;
using TheDiscDb.OpticalDiscParsers.Bdmv.Models;
using TheDiscDb.OpticalDiscParsers.Input;

namespace TheDiscDb.OpticalDiscParsers.Tests;

public sealed class OpticalDiscManifestGeneratorTests
{
    private readonly string fixturesPath = Path.Combine(AppContext.BaseDirectory, "fixtures");

    [Fact]
    public async Task GenerateAsync_BluRay_IsValidDeterministicAndDoesNotReadPayload()
    {
        var files = CreateBluRayFiles("BD-A");
        var request = CreateRequest(files, "aacs-disc-id", new string('A', 40));
        var generator = new OpticalDiscManifestGenerator();

        var first = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);
        var second = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(first.Validation.IsValid, string.Join(Environment.NewLine, first.Validation.Errors));
        Assert.Equal("blu-ray", first.Manifest.Disc.Format);
        Assert.Contains(first.Diagnostics, item => item.Code == "ODM_BD_TITLES_PARTIAL");
        Assert.Equal(1, first.Manifest.Disc.Identifiers.Count(item => item.Kind == "thediscdb-content-hash"));
        Assert.DoesNotContain("\"capabilities\"", System.Text.Encoding.UTF8.GetString(first.Json));
        Assert.DoesNotContain("\"diagnostics\"", System.Text.Encoding.UTF8.GetString(first.Json));
        Assert.NotEmpty(first.Manifest.Disc.Titles!);
        Assert.Equal(first.Json, second.Json);
        var persistedDiagnostics = first.Manifest.Extensions![
            "thediscdb.optical-disc-manifest/scan-diagnostics"];
        Assert.Equal(first.Diagnostics.Count, persistedDiagnostics.GetArrayLength());
        Assert.Contains(
            persistedDiagnostics.EnumerateArray(),
            item => item.GetProperty("code").GetString() == "ODM_BD_CHAPTER_FINAL_MARK");
        foreach (string code in new[]
        {
            "ODM_BD_PLAYLIST_AUTHORED_EVIDENCE",
            "ODM_BD_PLAYLIST_SPLIT_DECISION",
            "ODM_BD_PLAYLIST_PRESENTATION_TIMING",
        })
        {
            Assert.Contains(persistedDiagnostics.EnumerateArray(),
                item => item.GetProperty("code").GetString() == code
                    && item.GetProperty("severity").GetString() == "info");
        }
        Assert.Equal(
            System.Text.Json.JsonSerializer.SerializeToElement(
                first.Diagnostics.ToArray(),
                TheDiscDb.OpticalDiscManifest.Serialization.OpticalDiscManifestJson.Options).GetRawText(),
            persistedDiagnostics.GetRawText());
        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public void SchemaValidator_RejectsRemovedPropertiesAndMissingContentHash()
    {
        const string documentPrefix =
            """{"schemaVersion":1,"producer":{"name":"test","version":"1"},"disc":{"format":"unknown","identifiers":[{"kind":"thediscdb-content-hash","value":"0123456789ABCDEF0123456789ABCDEF"}],"files":[]""";
        var validator = new TheDiscDb.OpticalDiscManifest.Validation.OpticalDiscManifestSchemaValidator();
        string[] invalidDocuments =
        [
            """{"schemaVersion":1,"producer":{"name":"test","version":"1"},"capabilities":[],"disc":{"format":"unknown","identifiers":[{"kind":"thediscdb-content-hash","value":"0123456789ABCDEF0123456789ABCDEF"}],"files":[]}}""",
            documentPrefix + ""","titles":[{"source":{"title":1},"index":0}]}}""",
            """{"schemaVersion":1,"producer":{"name":"test","version":"1"},"disc":{"format":"unknown","files":[]}}""",
        ];

        Assert.All(invalidDocuments, json =>
            Assert.False(validator.Validate(Encoding.UTF8.GetBytes(json)).IsValid));
        Assert.True(validator.Validate(Encoding.UTF8.GetBytes(documentPrefix + "}}")).IsValid);
    }

    [Fact]
    public async Task GenerateAsync_ContentHashUsesOrdinalBareNamesAndExcludesBackupAndSsifFiles()
    {
        var files = new[]
        {
            RecordingFile.Payload("BDMV/STREAM/2.m2ts", 2),
            RecordingFile.Payload("BDMV/STREAM/10.M2TS", 1),
            RecordingFile.Payload("BDMV/BACKUP/STREAM/01.m2ts", 99),
            RecordingFile.Payload("BDMV/STREAM/00001.ssif", 77),
        };

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('A', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var contentHash = Assert.Single(
            result.Manifest.Disc.Identifiers,
            item => item.Kind == "thediscdb-content-hash");
        Span<byte> sizes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(sizes[..8], 1);
        BinaryPrimitives.WriteInt64LittleEndian(sizes[8..], 2);
        Assert.Equal(Convert.ToHexString(MD5.HashData(sizes)), contentHash.Value);
        Assert.All(files, file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_BluRay_UsesDiscNameFromDlXml()
    {
        const string Xml =
            """<di:discinfo xmlns:di="urn:BDA:bdmv;discinfo"><di:title><di:name>Example Disc Name</di:name></di:title></di:discinfo>""";
        var xmlFile = RecordingFile.FromBytes(
            "BDMV/META/DL/bdmv_dl.xml",
            Encoding.UTF8.GetBytes(Xml));
        var files = CreateBluRayFiles("BD-A").Append(xmlFile).ToArray();

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('A', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal("Example Disc Name", result.Manifest.Disc.Name);
        Assert.Equal(1, xmlFile.ReadCount);
        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_BluRay_UsesBackupControlFileWhenPrimaryIsMissing()
    {
        var files = CreateBluRayFiles("BD-A")
            .Where(file => !file.Path.Equals("BDMV/index.bdmv", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var indexSource = Path.Combine(fixturesPath, "BDMV", "BD-A", "index.bdmv");
        files.Add(RecordingFile.FromDisk("BDMV/BACKUP/index.bdmv", indexSource));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('E', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal("blu-ray", result.Manifest.Disc.Format);
        Assert.Contains(result.Manifest.Disc.Files, item => item.Path == "BDMV/BACKUP/index.bdmv");
        Assert.Contains(result.Diagnostics, item =>
            item.Code == "ODM_CONTROL_FILE_BACKUP_USED"
            && item.Path == "BDMV/BACKUP/index.bdmv");
        Assert.DoesNotContain(result.Diagnostics, item =>
            item.Code == "ODM_CONTROL_FILE_MISSING"
            && item.Path == "BDMV/index.bdmv");
    }

    [Fact]
    public async Task GenerateAsync_Uhd_UsesVersion0300Signal()
    {
        var files = CreateBluRayFiles("UHD-A");
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('B', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal("uhd-blu-ray", result.Manifest.Disc.Format);
        Assert.NotEmpty(result.Manifest.Disc.Titles!);
    }

    [Fact]
    public async Task GenerateAsync_Uhd_ListsClipsOfDolbyVisionPlaylistsAsStreamTitles()
    {
        // 1917's 00149.mpls carries a Dolby Vision enhancement-layer subpath (type 10) and
        // plays clips 174 and 175. MakeMKV 1.18.3 lists the clips of such playlists as
        // stream titles too (all 90 on Spartacus), so both the playlist and its clips appear.
        var files = CreateBluRayFiles("UHD-A")
            .Concat(
            [
                RecordingFile.Payload("BDMV/STREAM/00174.m2ts", 1_000_000),
                RecordingFile.Payload("BDMV/STREAM/00175.m2ts", 1_000_000),
            ])
            .ToList();
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('D', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var sources = result.Manifest.Disc.Titles!.Select(title => title.Source!.Path).ToArray();
        Assert.Contains("BDMV/PLAYLIST/00149.mpls", sources);
        Assert.Contains("BDMV/STREAM/00174.m2ts", sources);
        Assert.Contains("BDMV/STREAM/00175.m2ts", sources);
    }

    [Fact]
    public async Task GenerateAsync_Uhd_SurfacesHevcDynamicRangeAndColorSpaceEvidence()
    {
        // Real UHD CLPI evidence (00589.clpi), already verified at the parser layer:
        // DynamicRangeTypeCode=1, ColorSpaceCode=2, HdrPlusFlag=false. This test proves the ODM
        // mapper surfaces that control-file-only HDR/color-space evidence into disc.clips instead
        // of silently dropping it.
        var files = CreateBluRayFiles("UHD-A")
            .Concat([RecordingFile.Payload("BDMV/STREAM/00589.m2ts", 1_000_000)])
            .ToList();
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('C', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));

        var clip = Assert.Single(result.Manifest.Disc.Clips!, item => item.ClipId == "00589");
        var hevcStream = Assert.Single(clip.Streams!, stream => stream.Pid == 0x1011);
        Assert.Equal(1, hevcStream.DynamicRangeTypeCode);
        Assert.Equal(2, hevcStream.ColorSpaceCode);
        Assert.False(hevcStream.HdrPlusFlag);
        Assert.Equal("video", hevcStream.Category);
        Assert.Equal("3840x2160", hevcStream.Resolution);
        Assert.Equal("16:9", hevcStream.AspectRatio);
        Assert.Equal(23.976, hevcStream.FrameRate);
        Assert.False(hevcStream.IsInterlaced);
        Assert.Contains(clip.Streams!, stream => stream.Type == "audio" && stream.SampleRate is not null);
        Assert.Contains(
            result.Manifest.Disc.Titles!.SelectMany(title => title.Streams ?? []),
            stream => stream.Category == "video"
                && stream.Resolution is not null
                && stream.FrameRate is not null
                && stream.IsInterlaced is not null);

        // Non-video streams must not fabricate HDR/color-space evidence they don't carry.
        Assert.All(
            clip.Streams!.Where(stream => stream.Type != "video"),
            stream =>
            {
                Assert.Null(stream.DynamicRangeTypeCode);
                Assert.Null(stream.ColorSpaceCode);
                Assert.Null(stream.HdrPlusFlag);
            });

        // On audio streams formatCode/rateCode are presentation type and sampling frequency, not video format.
        Assert.All(
            clip.Streams!.Concat(result.Manifest.Disc.Titles!.SelectMany(title => title.Streams ?? []))
                .Where(stream => stream.Type != "video"),
            stream =>
            {
                Assert.Null(stream.Resolution);
                Assert.Null(stream.FrameRate);
                Assert.Null(stream.IsInterlaced);
            });

        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_MvcPlaylist_MapsBaseAndDependentViewRelationshipAndClips()
    {
        // Combined base + dependent-view byte total per task evidence: 43,553,961,984.
        const long CombinedBytes = 43_553_961_984;
        const long PerClipBytes = CombinedBytes / 2;

        var files = new[]
        {
            RecordingFile.FromDisk(
                "BDMV/PLAYLIST/00800.mpls",
                Path.Combine(fixturesPath, "MPLS", "BD-3D", "00800.mpls")),
            RecordingFile.FromDisk(
                "BDMV/CLIPINF/00301.clpi",
                Path.Combine(fixturesPath, "CLPI", "BD-3D", "00301.clpi")),
            RecordingFile.Payload("BDMV/STREAM/00300.m2ts", PerClipBytes),
            RecordingFile.Payload("BDMV/STREAM/00301.m2ts", PerClipBytes),
        };
        var generator = new OpticalDiscManifestGenerator();
        var request = CreateRequest(files, "aacs-disc-id", new string('F', 40));

        var first = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);
        var second = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(first.Validation.IsValid, string.Join(Environment.NewLine, first.Validation.Errors));
        Assert.Equal(first.Json, second.Json);

        var title = Assert.Single(first.Manifest.Disc.Titles!);
        var stereoscopic3D = title.Stereoscopic3D;
        Assert.NotNull(stereoscopic3D);
        Assert.Equal("3d-dependent-view", stereoscopic3D!.RelationshipType);
        Assert.Equal("00300", stereoscopic3D.BaseClipId);
        Assert.Equal("00301", stereoscopic3D.DependentClipId);
        Assert.True(stereoscopic3D.IsSsVideoSubPath);
        Assert.NotNull(stereoscopic3D.DependentStream);
        Assert.Equal(0x1012, stereoscopic3D.DependentStream!.Pid);
        Assert.Equal(0x20, stereoscopic3D.DependentStream.CodingTypeCode);
        Assert.Equal("MVC Video", stereoscopic3D.DependentStream.Codec);
        Assert.Equal(6, stereoscopic3D.DependentStream.FormatCode);
        Assert.Equal(1, stereoscopic3D.DependentStream.RateCode);

        // Title size must account for both 00300 (base) and 00301 (dependent) without
        // reading any payload bytes -- only file-size metadata.
        Assert.Equal(CombinedBytes, title.SizeBytes);

        var clips = Assert.IsAssignableFrom<IReadOnlyList<ManifestClip>>(first.Manifest.Disc.Clips);
        Assert.Equal(2, clips.Count);

        var baseClip = Assert.Single(clips, clip => clip.ClipId == "00300");
        Assert.Equal("BDMV/STREAM/00300.m2ts", baseClip.StreamPath);
        Assert.Equal(PerClipBytes, Assert.Single(
            first.Manifest.Disc.Files,
            file => file.Path == baseClip.StreamPath).SizeBytes);
        // No CLPI fixture is available for 00300: CLPI-derived fields must be honestly
        // absent rather than inferred or guessed.
        Assert.Null(baseClip.ClipInfoPath);
        Assert.Null(baseClip.DurationSeconds);
        Assert.Null(baseClip.NumberOfSourcePackets);
        Assert.Null(baseClip.TransportStreamRecordingRate);
        Assert.Null(baseClip.Streams);

        var dependentClip = Assert.Single(clips, clip => clip.ClipId == "00301");
        Assert.Equal("BDMV/STREAM/00301.m2ts", dependentClip.StreamPath);
        Assert.Equal(PerClipBytes, Assert.Single(
            first.Manifest.Disc.Files,
            file => file.Path == dependentClip.StreamPath).SizeBytes);
        Assert.Equal("BDMV/CLIPINF/00301.clpi", dependentClip.ClipInfoPath);
        Assert.True(dependentClip.DurationSeconds > 0);
        Assert.True(dependentClip.NumberOfSourcePackets > 0);
        Assert.True(dependentClip.TransportStreamRecordingRate > 0);
        var mvcStream = Assert.Single(dependentClip.Streams!, stream => stream.CodingTypeCode == 0x20);
        Assert.Equal(0x1012, mvcStream.Pid);
        Assert.Equal("MVC Video", mvcStream.Codec);
        Assert.Equal(6, mvcStream.FormatCode);
        Assert.Equal(1, mvcStream.RateCode);

        // disc.clips are never opened; only control-file/CLPI evidence and file-size
        // metadata back them, per the CLPI/M2TS/SSIF payload no-read guarantee.
        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_BluRay_CollapsesDuplicatePlaylistsAndPromotesUnreferencedStreams()
    {
        // The same playlist authored twice is one playback candidate, and a stream file
        // no playlist reaches would otherwise never reach the identify flow at all.
        string fixture = Path.Combine(fixturesPath, "MPLS", "BD-B", "00050.mpls");
        var files = new[]
        {
            RecordingFile.FromDisk("BDMV/PLAYLIST/00050.mpls", fixture),
            RecordingFile.FromDisk("BDMV/PLAYLIST/00051.mpls", fixture),
            RecordingFile.Payload("BDMV/STREAM/00135.m2ts", 4096),
            RecordingFile.Payload("BDMV/STREAM/00007.m2ts", 8192),
            RecordingFile.Payload("BDMV/STREAM/00999.m2ts", 16384),
        };
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('3', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var titles = result.Manifest.Disc.Titles!;
        Assert.Equal(4, titles.Count);

        // 00051 duplicates 00050 exactly, so only the first survives.
        Assert.Equal("BDMV/PLAYLIST/00050.mpls", titles[0].Source!.Path);
        var duplicate = Assert.Single(result.Diagnostics, item => item.Code == "ODM_BD_TITLE_DUPLICATE");
        Assert.Equal("BDMV/PLAYLIST/00051.mpls", duplicate.Path);
        Assert.Equal("info", duplicate.Severity);

        // 00999 is orphaned. 00135 and 00007 are reachable through the playlist, but it
        // holds both as infinite stills, so they are listed too, as MakeMKV lists the
        // clips of Monsters University's still playlists.
        Assert.Equal(
            ["BDMV/STREAM/00135.m2ts", "BDMV/STREAM/00007.m2ts", "BDMV/STREAM/00999.m2ts"],
            titles.Skip(1).Select(title => title.Source!.Path));
        var promoted = titles[3];
        Assert.Equal("BDMV/STREAM/00999.m2ts", promoted.Source!.Path);
        Assert.Equal(16384, promoted.SizeBytes);
        Assert.Equal("00999", Assert.Single(promoted.Segments!).Clip);
        Assert.Contains(result.Diagnostics, item => item.Code == "ODM_BD_STREAM_TITLES");
        var orphanDiagnostic = Assert.Single(result.Diagnostics,
            item => item.Code == "ODM_BD_STREAM_TITLE_PROMOTED" && item.Path == promoted.Source.Path);
        Assert.Contains("unreferenced=True", orphanDiagnostic.Message);
        Assert.Contains("still playlist=False", orphanDiagnostic.Message);
        Assert.Contains(result.Diagnostics, item => item.Code == "ODM_BD_STREAM_TITLE_PROMOTED"
            && item.Path == "BDMV/STREAM/00135.m2ts"
            && item.Message.Contains("still playlist=True", StringComparison.Ordinal));

        // Promotion is backed by file-size metadata alone; payload bytes stay unread.
        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconcileBluRayTitles_ExcludesOnlyKnownMenuOnlyPromotions(bool incompleteEvidence)
    {
        var bytes = await File.ReadAllBytesAsync(Path.Combine(fixturesPath, "CLPI", "BD-A", "00000.clpi"),
            TestContext.Current.CancellationToken);
        var parsed = (await new ClpiParser(new MemoryOpticalDiscReader(bytes)).ParseAsync()).Value!;
        var menu = parsed.Programs[0].Streams[0] with
        {
            Category = "interactiveGraphics", CodingTypeCode = 0x91, CodingType = "Interactive Graphics"
        };
        var clip = parsed with
        {
            Programs = [parsed.Programs[0] with { Streams = [menu] }],
            ExtensionStreams = []
        };
        Assert.True(BluRayTitleReconciler.IsMenuOnlyClip(clip, false));
        Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(clip, true));
        Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(null, false));
        Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(clip with { Programs = [] }, false));
        Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(
            clip with { Programs = [clip.Programs[0] with { Streams = [] }] }, false));
        foreach (int coding in new[] { 0x1b, 0x81, 0x90, 0xff })
        {
            Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(
                clip with { ExtensionStreams = [menu with { CodingTypeCode = coding }] }, false));
            Assert.False(BluRayTitleReconciler.IsMenuOnlyClip(
                clip with { Programs = [clip.Programs[0] with { Streams = [menu, menu with { CodingTypeCode = coding }] }] },
                false));
        }

        var menuFile = RecordingFile.Payload("BDMV/STREAM/00010.m2ts", 3698688);
        var unknownFile = RecordingFile.Payload("BDMV/STREAM/00999.m2ts", 1000);
        var diagnostics = new List<ManifestDiagnostic>();
        if (incompleteEvidence)
        {
            diagnostics.Add(new ManifestDiagnostic
            {
                Severity = "warning", Code = "CL_TEST", Message = "Incomplete stream table",
                Path = "BDMV/BACKUP/CLIPINF/00010.clpi"
            });
        }
        var titles = BluRayTitleReconciler.ReconcileBluRayTitles(
            [], [new(menuFile.Path, menuFile, 0), new(unknownFile.Path, unknownFile, 1)],
            new Dictionary<string, ClpiFile> { ["00010"] = clip },
            new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), diagnostics);
        Assert.Equal(incompleteEvidence ? 2 : 1, titles.Count);
        Assert.Contains(titles, title => title.Source?.Path == unknownFile.Path);
        if (!incompleteEvidence)
        {
            var excluded = Assert.Single(diagnostics, d => d.Code == "ODM_BD_STREAM_TITLE_MENU_ONLY_EXCLUDED");
            Assert.Equal(menuFile.Path, excluded.Path);
            Assert.DoesNotContain(diagnostics, d => d.Code == "ODM_BD_STREAM_TITLE_PROMOTED" && d.Path == menuFile.Path);
        }
        else
        {
            Assert.DoesNotContain(diagnostics, d => d.Code == "ODM_BD_STREAM_TITLE_MENU_ONLY_EXCLUDED");
        }
        Assert.Contains(diagnostics, d => d.Code == "ODM_BD_STREAM_TITLES"
            && d.Message.StartsWith($"Promoted {(incompleteEvidence ? 2 : 1)} stream", StringComparison.Ordinal));
        Assert.Equal(0, menuFile.ReadCount);
        Assert.Equal(0, unknownFile.ReadCount);
    }

    [Fact]
    public async Task GenerateAsync_BluRay_DoesNotPromoteStreamsOnlyASubPathPlays()
    {
        // 2001: A Space Odyssey (UHD) 00100.mpls plays 00316 with popup-menu subpaths
        // (type 3) over 00327-00329. MakeMKV never lists those menu clips as titles.
        string fixture = Path.Combine(fixturesPath, "MPLS", "UHD-C", "00100.mpls");
        var files = new[]
        {
            RecordingFile.FromDisk("BDMV/PLAYLIST/00100.mpls", fixture),
            RecordingFile.Payload("BDMV/STREAM/00316.m2ts", 4096),
            RecordingFile.Payload("BDMV/STREAM/00327.m2ts", 8192),
            RecordingFile.Payload("BDMV/STREAM/00328.m2ts", 8192),
            RecordingFile.Payload("BDMV/STREAM/00329.m2ts", 8192),
            RecordingFile.Payload("BDMV/STREAM/00999.m2ts", 16384),
        };
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('4', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal(
            ["BDMV/PLAYLIST/00100.mpls", "BDMV/STREAM/00999.m2ts"],
            result.Manifest.Disc.Titles!.Select(title => title.Source!.Path));
    }

    [Fact]
    public async Task GenerateAsync_BluRay_PreservesDirectoryOrderIndependentlyOfSortedInventory()
    {
        string fixture = Path.Combine(fixturesPath, "MPLS", "BD-B", "00050.mpls");
        var files = new[]
        {
            RecordingFile.FromDisk("BDMV/PLAYLIST/00050.mpls", fixture),
            RecordingFile.FromDisk("BDMV/PLAYLIST/00051.mpls", fixture),
            RecordingFile.Payload("BDMV/STREAM/00135.m2ts", 4096),
            RecordingFile.Payload("BDMV/STREAM/00007.m2ts", 8192),
            RecordingFile.Payload("BDMV/STREAM/00999.m2ts", 16384),
        };
        var generator = new OpticalDiscManifestGenerator();
        var first = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('3', 40)),
            TestContext.Current.CancellationToken);
        var reversed = await generator.GenerateAsync(
            CreateRequest(files.Reverse().ToArray(), "aacs-disc-id", new string('3', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(first.Validation.IsValid);
        Assert.True(reversed.Validation.IsValid);
        Assert.Equal(first.Manifest.Disc.Files, reversed.Manifest.Disc.Files);
        Assert.Equal(first.Manifest.Disc.Identifiers, reversed.Manifest.Disc.Identifiers);
        Assert.Equal(
            ["BDMV/PLAYLIST/00050.mpls", "BDMV/STREAM/00135.m2ts", "BDMV/STREAM/00007.m2ts", "BDMV/STREAM/00999.m2ts"],
            first.Manifest.Disc.Titles!.Select(title => title.Source.Path));
        Assert.Equal(
            ["BDMV/PLAYLIST/00051.mpls", "BDMV/STREAM/00999.m2ts", "BDMV/STREAM/00007.m2ts", "BDMV/STREAM/00135.m2ts"],
            reversed.Manifest.Disc.Titles!.Select(title => title.Source.Path));
        Assert.Equal(
            "BDMV/PLAYLIST/00050.mpls",
            Assert.Single(reversed.Diagnostics, item => item.Code == "ODM_BD_TITLE_DUPLICATE").Path);
        Assert.All(files.Where(file => file.Path.EndsWith(".m2ts")), file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task CreateBluRayStreams_PreservesFirstClipEvidenceAndMplsFallbacks()
    {
        var path = Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi");
        var parsed = await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken)))
            .ParseAsync();
        Assert.NotNull(parsed.Value);
        var clpi = parsed.Value;
        var evidence = clpi.Programs.SelectMany(program => program.Streams).First() with
        {
            Category = "Video",
            Pid = 4096,
            CodingType = "HEVC",
            CodingTypeCode = 0x24,
            FormatCode = 8,
            RateCode = null,
            LanguageCode = null,
            AspectCode = 3,
            DynamicRangeTypeCode = 2,
            ColorSpaceCode = 1,
            HdrPlusFlag = true,
        };
        var firstClip = clpi with { Programs = [clpi.Programs[0] with { Streams = [evidence] }] };
        var laterClip = clpi with
        {
            Programs = [clpi.Programs[0] with { Streams = [evidence with { CodingType = "Later", FormatCode = 6 }] }],
        };
        var playlist = CreateSyntheticPlaylist(90_000, []);
        var item = playlist.PlayItems[0];
        var mplsStream = new MplsStream
        {
            Category = "SecondaryVideo",
            Pid = 4096,
            StreamTypeCode = 1,
            CodingType = "AVC",
            CodingTypeCode = 0x1B,
            FormatCode = 6,
            RateCode = 1,
            LanguageCode = " ENG ",
        };
        playlist = playlist with
        {
            PlayItems =
            [
                item with { StreamTable = item.StreamTable with { SecondaryVideoStreams = [mplsStream, mplsStream] } },
                item with { Index = 1, ClipId = "00001", Clips = [item.Clips[0] with { ClipId = "00001" }] },
            ],
        };
        var clips = new Dictionary<string, ClpiFile>
        {
            ["00000"] = firstClip,
            ["00001"] = laterClip,
        };

        var stream = Assert.Single(ManifestStreamMapper.CreateBluRayStreams(playlist, clips));
        Assert.Equal("HEVC", stream.Codec);
        Assert.Equal("secondaryVideo", stream.Category);
        Assert.Equal(8, stream.FormatCode);
        Assert.Equal(1, stream.RateCode);
        Assert.Equal("eng", stream.Language);
        Assert.Equal("3840x2160", stream.Resolution);
        Assert.Equal("16:9", stream.AspectRatio);
        Assert.Equal(23.976, stream.FrameRate);
        Assert.False(stream.IsInterlaced);
        Assert.True(stream.HdrPlusFlag);
        Assert.Equal(2, stream.DynamicRangeTypeCode);
        Assert.Equal(1, stream.ColorSpaceCode);

        var fallback = Assert.Single(ManifestStreamMapper.CreateBluRayStreams(playlist, new Dictionary<string, ClpiFile>()));
        Assert.Equal("AVC", fallback.Codec);
        Assert.Equal(6, fallback.FormatCode);
        Assert.Null(fallback.HdrPlusFlag);
        var standalone = Assert.Single(ManifestStreamMapper.CreateClpiStreams(firstClip with { ExtensionStreams = [] }));
        Assert.Equal("video", standalone.Category);
        Assert.Null(standalone.RateCode);
        Assert.Null(standalone.Language);
    }

    [Theory]
    [InlineData("Audio", 1, "mono")]
    [InlineData("Audio", 3, "stereo")]
    [InlineData("SecondaryAudio", 1, "mono")]
    [InlineData("SecondaryAudio", 3, "stereo")]
    [InlineData("Audio", 6, null)]
    [InlineData("Audio", 12, null)]
    [InlineData("Audio", 0, null)]
    [InlineData("Audio", 15, null)]
    [InlineData("Audio", null, null)]
    [InlineData("SecondaryAudio", 6, null)]
    [InlineData("SecondaryAudio", 12, null)]
    [InlineData("Video", 3, null)]
    public async Task CreateStreams_ProjectsOnlyExplicitAudioLayouts(string category, int? format, string? expected)
    {
        var parsed = await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(
                Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi"),
                TestContext.Current.CancellationToken))).ParseAsync();
        Assert.NotNull(parsed.Value);
        var clpi = parsed.Value;
        var evidence = clpi.Programs.SelectMany(program => program.Streams).First() with
        {
            Category = category,
            Pid = 4352,
            CodingType = "AC-3",
            CodingTypeCode = 0x81,
            FormatCode = format,
        };
        clpi = clpi with
        {
            Programs = [clpi.Programs[0] with { Streams = [evidence] }],
            ExtensionStreams = [],
        };
        var mplsStream = new MplsStream
        {
            Category = category,
            Pid = 4352,
            StreamTypeCode = 1,
            CodingType = "AC-3",
            CodingTypeCode = 0x81,
            FormatCode = format,
        };
        var playlist = CreateSyntheticPlaylist(90_000, []);
        var item = playlist.PlayItems[0];
        playlist = playlist with
        {
            PlayItems = [item with { StreamTable = item.StreamTable with { AudioStreams = [mplsStream] } }],
        };

        var fallback = Assert.Single(ManifestStreamMapper.CreateBluRayStreams(playlist, new Dictionary<string, ClpiFile>()));
        var enriched = Assert.Single(ManifestStreamMapper.CreateBluRayStreams(playlist,
            new Dictionary<string, ClpiFile> { [item.ClipId] = clpi }));
        var standalone = Assert.Single(ManifestStreamMapper.CreateClpiStreams(clpi));
        foreach (var stream in new[] { fallback, enriched, standalone })
        {
            Assert.Equal(expected, stream.AudioLayout);
            Assert.Equal("AC-3", stream.Codec);
            Assert.Equal(format, stream.FormatCode);
        }

        // Explicit CLPI stereo overrides the MPLS mono fallback, using the same evidence
        // precedence as the other stream attributes.
        if (category is "Audio" or "SecondaryAudio" && format == 1)
        {
            clpi = clpi with { Programs = [clpi.Programs[0] with { Streams = [evidence with { FormatCode = 3 }] }] };
            var overridden = Assert.Single(ManifestStreamMapper.CreateBluRayStreams(playlist,
                new Dictionary<string, ClpiFile> { [item.ClipId] = clpi }));
            Assert.Equal("stereo", overridden.AudioLayout);
        }
    }

    [Fact]
    public void CreateBluRayCompositionKey_DistinguishesTitlesThatPlayDifferently()
    {
        var baseline = CreateSegmentTitle(("00001", 0d, 10d, null));

        Assert.Equal(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(
                CreateSegmentTitle(("00001", 0d, 10d, null))));

        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(
                CreateSegmentTitle(("00002", 0d, 10d, null))));
        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(
                CreateSegmentTitle(("00001", 0d, 11d, null))));
        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(
                CreateSegmentTitle(("00001", 0d, 10d, 2))));
        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(
                CreateSegmentTitle(("00001", 0d, 10d, null), ("00002", 10d, 5d, null))));

        // Two playlists over the same clips still differ when their chapter marks do,
        // in number or in position.
        var chaptered = baseline with
        {
            Chapters = [new ManifestChapter { StartSeconds = 0 }, new ManifestChapter { StartSeconds = 5 }],
        };
        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline),
            BluRayTitleReconciler.CreateBluRayCompositionKey(chaptered));
        Assert.NotEqual(
            BluRayTitleReconciler.CreateBluRayCompositionKey(chaptered),
            BluRayTitleReconciler.CreateBluRayCompositionKey(baseline with
            {
                Chapters = [new ManifestChapter { StartSeconds = 0 }, new ManifestChapter { StartSeconds = 6 }],
            }));
    }

    [Fact]
    public void SelectsNoStreamBeyond_SkipsOnlyPlaylistsThatAddNoStream()
    {
        var baseline = CreateSegmentTitle(("00001", 0d, 10d, null));
        var english = baseline with
        {
            Streams = [new ManifestStream { Type = "audio", Codec = "ac3", Pid = 0x1100, Language = "eng" }],
        };
        var commentary = baseline with
        {
            Streams =
            [
                new ManifestStream { Type = "audio", Codec = "ac3", Pid = 0x1100, Language = "eng" },
                new ManifestStream { Type = "audio", Codec = "ac3", Pid = 0x1101, Language = "eng" },
            ],
        };

        // Stream selection does not change how a title plays.
        Assert.Equal(
            BluRayTitleReconciler.CreateBluRayCompositionKey(english),
            BluRayTitleReconciler.CreateBluRayCompositionKey(commentary));

        // A later playlist adding a commentary track is a distinct presentation...
        Assert.False(BluRayTitleReconciler.SelectsNoStreamBeyond(commentary, english));

        // ...but one selecting a subset of an earlier playlist's streams is the same
        // title to MakeMKV ("Title 00090.mpls is equal to title 00089.mpls").
        Assert.True(BluRayTitleReconciler.SelectsNoStreamBeyond(english, commentary));
        Assert.True(BluRayTitleReconciler.SelectsNoStreamBeyond(english, english with { }));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(12.012, true)]
    [InlineData(0.500489, true)]
    [InlineData(0.041689, false)]
    [InlineData(0d, false)]
    public void IsPlayableStreamCandidate_RejectsOnlySingleFrameStubs(double? duration, bool expected)
    {
        // 0.041689s is one frame at 23.976fps: BD-J filler, not a playback candidate.
        Assert.Equal(expected, BluRayTitleReconciler.IsPlayableStreamCandidate(duration));
    }

    [Fact]
    public void AttributeSingleClipTitleToStream_UsesStreamPathOnlyWhenThePlaylistAddsNothing()
    {
        IReadOnlySet<string> streams = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "BDMV/STREAM/00001.m2ts",
            "BDMV/STREAM/00002.m2ts",
            "BDMV/STREAM/00003.m2ts",
        };
        var clipDurations = new Dictionary<string, double>
        {
            ["00001"] = 10.0,
            ["00002"] = 15.0,
            ["00003"] = 93.460022,
        };
        Func<string, double?> durationOf = clip => clipDurations.TryGetValue(clip, out var value) ? value : null;
        var diagnostics = new List<ManifestDiagnostic>();

        var single = CreateSegmentTitle(("00001", 0d, 10d, null));
        Assert.Equal(
            "BDMV/STREAM/00001.m2ts",
            BluRayTitleReconciler.AttributeSingleClipTitleToStream(single, streams, durationOf, diagnostics).Source!.Path);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("ODM_BD_STREAM_TITLE_ATTRIBUTED", diagnostic.Code);
        Assert.Equal("info", diagnostic.Severity);
        Assert.Equal("BDMV/STREAM/00001.m2ts", diagnostic.Path);
        Assert.Contains("BDMV/PLAYLIST/00050.mpls", diagnostic.Message);
        Assert.Contains("played seconds=10, clip seconds=10", diagnostic.Message);
        Assert.Contains("0 chapter mark(s) removed", diagnostic.Message);
        diagnostics.Clear();

        // A lone chapter mark is just the title's start, so it still adds nothing, and a
        // stream-sourced title carries no chapters, as in MakeMKV.
        var oneChapter = single with { Chapters = [new ManifestChapter { StartSeconds = 0 }] };
        var attributed = BluRayTitleReconciler.AttributeSingleClipTitleToStream(oneChapter, streams, durationOf, diagnostics);
        Assert.Equal("BDMV/STREAM/00001.m2ts", attributed.Source!.Path);
        Assert.Null(attributed.Chapters);
        Assert.Contains("1 chapter mark(s) removed", Assert.Single(diagnostics).Message);
        diagnostics.Clear();
        BluRayTitleReconciler.AttributeSingleClipTitleToStream(attributed, streams, durationOf, diagnostics);
        Assert.Empty(diagnostics);
        var part = single with { Source = single.Source! with { Part = 1 } };
        BluRayTitleReconciler.AttributeSingleClipTitleToStream(part, streams, durationOf, diagnostics);
        Assert.Contains("(part 1)", Assert.Single(diagnostics).Message);
        diagnostics.Clear();

        // Everything the playlist genuinely contributes keeps the playlist attribution.
        var chaptered = single with
        {
            Chapters = [new ManifestChapter { StartSeconds = 0 }, new ManifestChapter { StartSeconds = 5 }],
        };
        var multiSegment = CreateSegmentTitle(("00001", 0d, 10d, null), ("00002", 10d, 5d, null));
        var angled = CreateSegmentTitle(("00001", 0d, 10d, 1));
        var missingStream = CreateSegmentTitle(("00777", 0d, 10d, null));
        // Mirrors a real disc: the playlist plays 89.089s of a 93.46s clip, and MakeMKV
        // keeps the playlist name for it.
        var trimmed = CreateSegmentTitle(("00003", 0d, 89.089, null));
        var unknownClipDuration = CreateSegmentTitle(("00002", 0d, 15d, null));
        foreach (var title in new[] { chaptered, multiSegment, angled, missingStream, trimmed })
        {
            Assert.Equal(
                "BDMV/PLAYLIST/00050.mpls",
                BluRayTitleReconciler.AttributeSingleClipTitleToStream(title, streams, durationOf, diagnostics).Source!.Path);
        }

        Assert.Equal(
            "BDMV/PLAYLIST/00050.mpls",
            BluRayTitleReconciler.AttributeSingleClipTitleToStream(unknownClipDuration, streams, _ => null, diagnostics).Source!.Path);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void OrderBluRayTitles_PlacesPlaylistTitlesBeforeStreamTitlesInDiscOrder()
    {
        static ManifestTitle At(string path) => new() { Source = new ManifestTitleSource { Path = path } };

        // On-disc directory order of 2001: A Space Odyssey's bonus disc, as MakeMKV lists it.
        string[] discOrder =
        [
            "BDMV/PLAYLIST/00054.mpls",
            "BDMV/PLAYLIST/00053.mpls",
            "BDMV/PLAYLIST/00055.mpls",
            "BDMV/PLAYLIST/00017.mpls",
            "BDMV/STREAM/00004.m2ts",
            "BDMV/STREAM/00050.m2ts",
            "BDMV/STREAM/00003.m2ts",
        ];

        var ordered = BluRayTitleReconciler.OrderBluRayTitles(
        [
            At("BDMV/PLAYLIST/00017.mpls"),
            At("BDMV/STREAM/00003.m2ts"),
            At("BDMV/PLAYLIST/00053.mpls"),
            At("BDMV/STREAM/00050.m2ts"),
            At("BDMV/PLAYLIST/00054.mpls"),
            At("BDMV/STREAM/00004.m2ts"),
            At("BDMV/PLAYLIST/00055.mpls"),
        ],
            path => Array.IndexOf(discOrder, path));

        Assert.Equal(discOrder, ordered.Select(title => title.Source!.Path));
    }

    [Fact]
    public void OrderBluRayTitles_UsesClipInfoOrderRatherThanStreamFileOrder()
    {
        static ManifestTitle At(string path) => new() { Source = new ManifestTitleSource { Path = path } };
        string[] inventory =
        [
            "BDMV/PLAYLIST/00000.mpls",
            "BDMV/CLIPINF/00002.clpi",
            "BDMV/CLIPINF/00001.clpi",
            "BDMV/STREAM/00001.m2ts",
            "BDMV/STREAM/00002.m2ts",
            "BDMV/STREAM/00003.m2ts",
        ];
        var ordered = BluRayTitleReconciler.OrderBluRayTitles(
        [
            At("BDMV/STREAM/00001.m2ts"),
            At("BDMV/STREAM/00003.m2ts"),
            At("BDMV/PLAYLIST/00000.mpls"),
            At("BDMV/STREAM/00002.m2ts"),
        ], path =>
        {
            int index = Array.IndexOf(inventory, path);
            return index >= 0 ? index : int.MaxValue;
        });

        Assert.Equal(
            ["BDMV/PLAYLIST/00000.mpls", "BDMV/STREAM/00002.m2ts", "BDMV/STREAM/00001.m2ts", "BDMV/STREAM/00003.m2ts"],
            ordered.Select(title => title.Source!.Path));
    }

    [Fact]
    public void OrderBluRayTitles_FallsBackToClipOrderForStreamsWithoutDiscOrder()
    {
        static ManifestTitle At(string path) => new() { Source = new ManifestTitleSource { Path = path } };

        var ordered = BluRayTitleReconciler.OrderBluRayTitles(
        [
            At("BDMV/PLAYLIST/00004.mpls"),
            At("BDMV/STREAM/00012.m2ts"),
            At("BDMV/PLAYLIST/00000.mpls"),
            At("BDMV/STREAM/00002.m2ts"),
        ],
            _ => int.MaxValue);

        // Playlist titles keep their incoming order; stream titles follow in clip order.
        Assert.Equal(
            [
                "BDMV/PLAYLIST/00004.mpls",
                "BDMV/PLAYLIST/00000.mpls",
                "BDMV/STREAM/00002.m2ts",
                "BDMV/STREAM/00012.m2ts",
            ],
            ordered.Select(title => title.Source!.Path));
    }

    [Fact]
    public async Task GenerateAsync_BluRay_ReproducesMakeMkvTitleListForHellOnWheelsDisc()
    {
        // Real control files from Hell on Wheels Season 1 Disc 1 (fixture set BD-C),
        // compared with a MakeMKV 1.18.3 log of the same disc. The chapter counts and
        // h:mm:ss lengths (partial seconds truncated) match MakeMKV's. One known difference
        // remains: MakeMKV splits 00005.mpls, listing 00005.mpls(1) and 00010.m2ts
        // where 00005.mpls appears here. 00009.mpls now splits at its primary-stream
        // membership change and is covered by the existing standalone stream choices.
        (string Clip, long Size)[] streams =
        [
            ("00000", 7910012928), ("00001", 15003648), ("00002", 5812224), ("00003", 5407795200),
            ("00004", 5895487488), ("00005", 7580424192), ("00006", 110592), ("00007", 1013760),
            ("00008", 119734272), ("00009", 2328576), ("00010", 6936576), ("00011", 405504),
            ("00012", 4294656), ("00013", 243701760), ("00014", 246521856), ("00015", 61022208),
            ("00016", 2476032), ("00017", 24576), ("00018", 325570560),
        ];
        var files = new List<RecordingFile>();
        AddDirectory(files, Path.Combine(fixturesPath, "MPLS", "BD-C"), "BDMV/PLAYLIST");
        AddDirectory(files, Path.Combine(fixturesPath, "CLPI", "BD-C"), "BDMV/CLIPINF");
        files.AddRange(streams.Select(stream => RecordingFile.Payload($"BDMV/STREAM/{stream.Clip}.m2ts", stream.Size)));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('4', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title =>
            {
                string name = Path.GetFileName(title.Source!.Path!);
                if (title.Source.Part is > 0)
                {
                    name += $"({title.Source.Part})";
                }

                return (name, title.Chapters?.Count ?? 0, (int)Math.Floor(title.DurationSeconds!.Value), title.SizeBytes);
            })
            .ToArray();

        Assert.Equal<(string, int, int, long?)>(
            [
                ("00000.mpls", 6, 2535, 5407795200),
                ("00004.mpls", 6, 2694, 7910012928),
                ("00005.mpls", 3, 101, 250638336),
                ("00006.mpls", 2, 93, 246521856),
                ("00012.mpls", 6, 2571, 7580424192),
                ("00013.mpls", 6, 2557, 5895487488),
                ("00001.m2ts", 0, 15, 15003648),
                ("00002.m2ts", 0, 12, 5812224),
                ("00006.m2ts", 0, 0, 110592),
                ("00007.m2ts", 0, 5, 1013760),
                ("00008.m2ts", 0, 30, 119734272),
                ("00011.m2ts", 0, 0, 405504),
                ("00012.m2ts", 0, 7, 4294656),
                ("00015.m2ts", 0, 80, 61022208),
                ("00017.m2ts", 0, 1, 24576),
                ("00018.m2ts", 0, 100, 325570560),
            ],
            actual);
    }

    [Fact]
    public async Task GenerateAsync_BluRay3D_ReproducesMakeMkvTitleListForSuperMarioBrosDisc()
    {
        // Real control files from Super Mario Bros (3D Blu-ray) (fixture set BD-3D-B),
        // compared with a MakeMKV 1.18.3 log of the same disc, which lists these 17 titles
        // in this order. 01000.mpls and 01003.mpls end with the 0.42 s clip 13,
        // which selects no audio, so it is trimmed; 01003.mpls then plays clip 3 alone and
        // is listed as 00003.m2ts. 00006.mpls is 01005.mpls without chapters. 01009.mpls
        // differs from 00005.mpls only by a menu stream. MakeMKV does not list 00012.mpls
        // (a single-frame still of clip 14), but it lists Hell on Wheels' single-frame
        // still 00006.m2ts and thousands of 0:00:00 titles across the corpus, so no rule
        // explains the omission and the still is kept as an 18th title.
        (string Clip, long Size)[] streams =
        [
            ("00000", 110893056), ("00001", 12288), ("00002", 12288), ("00003", 68567040),
            ("00004", 12288), ("00005", 238571520), ("00006", 86538240), ("00007", 24956436480),
            ("00008", 8754653184), ("00009", 2322432), ("00010", 2371584), ("00011", 1880064),
            ("00012", 12288), ("00013", 12288), ("00014", 276480), ("00015", 331776),
            ("00016", 331776),
        ];
        var files = new List<RecordingFile>();
        AddDirectory(files, Path.Combine(fixturesPath, "MPLS", "BD-3D-B"), "BDMV/PLAYLIST");
        AddDirectory(files, Path.Combine(fixturesPath, "CLPI", "BD-3D-B"), "BDMV/CLIPINF");
        files.AddRange(streams.Select(stream => RecordingFile.Payload($"BDMV/STREAM/{stream.Clip}.m2ts", stream.Size)));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('5', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title => (
                Path.GetFileName(title.Source!.Path!),
                title.Chapters?.Count ?? 0,
                title.SizeBytes,
                string.Join(",", title.Segments!.Select(segment => segment.DependentClip is null
                    ? segment.Clip
                    : $"{segment.Clip}/{segment.DependentClip}"))))
            .ToArray();

        Assert.Equal<(string, int, long?, string)>(
            [
                ("00005.mpls", 1, 325109760, "00005/00006"),
                ("01000.mpls", 3, 110893056, "00000"),
                ("01001.mpls", 2, 24576, "00001,00012"),
                ("01002.mpls", 2, 24576, "00002,00012"),
                ("01005.mpls", 35, 33711089664, "00007/00008"),
                ("01006.mpls", 1, 2334720, "00009,00012"),
                ("01007.mpls", 1, 2383872, "00010,00012"),
                ("01008.mpls", 1, 1892352, "00011,00012"),
                ("00001.m2ts", 0, 12288, "00001"),
                ("00002.m2ts", 0, 12288, "00002"),
                ("00003.m2ts", 0, 68567040, "00003"),
                ("00004.m2ts", 0, 12288, "00004"),
                ("00009.m2ts", 0, 2322432, "00009"),
                ("00010.m2ts", 0, 2371584, "00010"),
                ("00011.m2ts", 0, 1880064, "00011"),
                ("00012.m2ts", 0, 12288, "00012"),
                ("00013.m2ts", 0, 12288, "00013"),
                ("00014.m2ts", 0, 276480, "00014"),
            ],
            actual);
    }

    [Fact]
    public async Task GenerateAsync_BluRay_ReproducesMakeMkvTitlesForMonstersUniversityStillsAndAudioVariants()
    {
        // Real control files from Monsters University (UHD) (fixture set UHD-D), compared
        // with a MakeMKV 1.18.3 log of the same disc. 00002.mpls plays stills 150, 151,
        // 151, 151, 150 and is listed as "150,151"; 00016.mpls (150, then still 151 twice)
        // is reported equal to it. 00004.mpls plays 00800.mpls' clips with only one audio
        // track and is reported equal to the later 00800.mpls. The still playlists' clips
        // are listed as 00057.m2ts, 00150.m2ts and 00151.m2ts, while the looping
        // 00020.mpls (40, then 41 repeated) leaves 00040.m2ts and 00041.m2ts unlisted.
        var files = new List<RecordingFile>();
        AddDirectory(files, Path.Combine(fixturesPath, "MPLS", "UHD-D"), "BDMV/PLAYLIST");
        AddDirectory(files, Path.Combine(fixturesPath, "CLPI", "UHD-D"), "BDMV/CLIPINF");
        files.AddRange(Directory.EnumerateFiles(Path.Combine(fixturesPath, "CLPI", "UHD-D"))
            .Select(path => RecordingFile.Payload($"BDMV/STREAM/{Path.GetFileNameWithoutExtension(path)}.m2ts", 6144)));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('6', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title => (
                Path.GetFileName(title.Source!.Path!),
                title.Chapters?.Count ?? 0,
                string.Join(",", title.Segments!.Select(segment => segment.Clip).Take(3))))
            .ToArray();

        Assert.Equal<(string, int, string)>(
            [
                ("00002.mpls", 2, "00150,00151"),
                ("00015.mpls", 2, "00150,00057"),
                ("00020.mpls", 3, "00040,00041"),
                ("00800.mpls", 32, "00055,00056,00086"),
                ("00057.m2ts", 0, "00057"),
                ("00150.m2ts", 0, "00150"),
                ("00151.m2ts", 0, "00151"),
            ],
            actual);
    }

    [Fact]
    public async Task GenerateAsync_BluRay_ReproducesMakeMkvTitlesForMonstersUniversityBonusDisc()
    {
        // Real control files from the Monsters University Blu-ray bonus disc (fixture set
        // BD-D), compared with a MakeMKV 1.18.3 log of the same disc, which lists these 63
        // titles (in on-disc order; here in name order). 00000.mpls plays clip 2 103 times
        // then the still clip 1 and is not listed: the loop ends it after clip 2, which is
        // listed as 00002.m2ts. 00100.mpls holds 366 consecutive stills of clip 914, listed
        // as the one segment 914, and 00914.m2ts is not listed.
        (string Clip, long Size)[] streams =
        [
            ("00001", 159744), ("00002", 70877184), ("00003", 1308672), ("00004", 1308672),
            ("00011", 59910144), ("00021", 40003584), ("00022", 95170560), ("00082", 2648064),
            ("00252", 2116521984), ("00504", 2666496), ("00505", 2666496), ("00506", 2844672),
            ("00507", 2666496), ("00508", 4239360), ("00509", 4239360), ("00510", 4239360),
            ("00875", 1278105600), ("00876", 664227840), ("00877", 856197120), ("00878", 912832512),
            ("00879", 1042083840), ("00880", 779372544), ("00881", 737851392), ("00882", 1133838336),
            ("00883", 708925440), ("00884", 127125504), ("00885", 700035072), ("00886", 471005184),
            ("00887", 629864448), ("00888", 1314828288), ("00889", 551301120), ("00890", 77629440),
            ("00891", 63946752), ("00892", 218935296), ("00893", 165298176), ("00894", 343523328),
            ("00895", 165709824), ("00896", 339572736), ("00897", 286593024), ("00898", 172308480),
            ("00899", 171423744), ("00900", 245864448), ("00901", 238989312), ("00908", 11323392),
            ("00909", 4245504), ("00910", 4257792), ("00911", 2660352), ("00912", 12853248),
            ("00913", 10358784), ("00914", 123850752), ("00915", 15544320), ("00916", 11372544),
        ];
        var files = new List<RecordingFile>();
        AddDirectory(files, Path.Combine(fixturesPath, "MPLS", "BD-D"), "BDMV/PLAYLIST");
        AddDirectory(files, Path.Combine(fixturesPath, "CLPI", "BD-D"), "BDMV/CLIPINF");
        files.AddRange(streams.Select(stream => RecordingFile.Payload($"BDMV/STREAM/{stream.Clip}.m2ts", stream.Size)));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "aacs-disc-id", new string('7', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title => (
                Path.GetFileName(title.Source!.Path!),
                title.Chapters?.Count ?? 0,
                title.SizeBytes,
                string.Join(",", title.Segments!.Select(segment => segment.Clip))))
            .ToArray();

        Assert.Equal<(string, int, long?, string)>(
            [
                ("00020.mpls", 3, 135174144, "00021,00022"),
                ("00050.mpls", 1, 3975168, "00504,00004"),
                ("00051.mpls", 1, 3975168, "00505,00004"),
                ("00052.mpls", 1, 12632064, "00908,00004"),
                ("00053.mpls", 1, 4153344, "00506,00004"),
                ("00054.mpls", 1, 3975168, "00507,00004"),
                ("00060.mpls", 4, 13522944, "00508,00504,00911,00082,00004"),
                ("00061.mpls", 3, 21067776, "00509,00505,00912,00004"),
                ("00062.mpls", 4, 16889856, "00910,00908,00004"),
                ("00063.mpls", 3, 18751488, "00510,00506,00913,00004"),
                ("00064.mpls", 2, 8220672, "00909,00507,00004"),
                ("00100.mpls", 366, 123850752, "00914"),
                ("00300.mpls", 5, 2116521984, "00252"),
                ("00301.mpls", 2, 1278105600, "00875"),
                ("00303.mpls", 2, 856197120, "00877"),
                ("00304.mpls", 2, 912832512, "00878"),
                ("00305.mpls", 4, 1042083840, "00879"),
                ("00306.mpls", 2, 779372544, "00880"),
                ("00307.mpls", 2, 737851392, "00881"),
                ("00308.mpls", 2, 1133838336, "00882"),
                ("00309.mpls", 2, 708925440, "00883"),
                ("00314.mpls", 3, 1314828288, "00888"),
                ("00315.mpls", 7, 3242858496, "00884,00885,00886,00887,00888"),
                ("00328.mpls", 4, 876189696, "00897,00898,00899,00900"),
                ("00001.m2ts", 0, 159744, "00001"),
                ("00002.m2ts", 0, 70877184, "00002"),
                ("00003.m2ts", 0, 1308672, "00003"),
                ("00004.m2ts", 0, 1308672, "00004"),
                ("00011.m2ts", 0, 59910144, "00011"),
                ("00021.m2ts", 0, 40003584, "00021"),
                ("00022.m2ts", 0, 95170560, "00022"),
                ("00082.m2ts", 0, 2648064, "00082"),
                ("00504.m2ts", 0, 2666496, "00504"),
                ("00505.m2ts", 0, 2666496, "00505"),
                ("00506.m2ts", 0, 2844672, "00506"),
                ("00507.m2ts", 0, 2666496, "00507"),
                ("00508.m2ts", 0, 4239360, "00508"),
                ("00509.m2ts", 0, 4239360, "00509"),
                ("00510.m2ts", 0, 4239360, "00510"),
                ("00876.m2ts", 0, 664227840, "00876"),
                ("00884.m2ts", 0, 127125504, "00884"),
                ("00885.m2ts", 0, 700035072, "00885"),
                ("00886.m2ts", 0, 471005184, "00886"),
                ("00887.m2ts", 0, 629864448, "00887"),
                ("00889.m2ts", 0, 551301120, "00889"),
                ("00890.m2ts", 0, 77629440, "00890"),
                ("00891.m2ts", 0, 63946752, "00891"),
                ("00892.m2ts", 0, 218935296, "00892"),
                ("00893.m2ts", 0, 165298176, "00893"),
                ("00894.m2ts", 0, 343523328, "00894"),
                ("00895.m2ts", 0, 165709824, "00895"),
                ("00896.m2ts", 0, 339572736, "00896"),
                ("00897.m2ts", 0, 286593024, "00897"),
                ("00898.m2ts", 0, 172308480, "00898"),
                ("00899.m2ts", 0, 171423744, "00899"),
                ("00900.m2ts", 0, 245864448, "00900"),
                ("00901.m2ts", 0, 238989312, "00901"),
                ("00908.m2ts", 0, 11323392, "00908"),
                ("00909.m2ts", 0, 4245504, "00909"),
                ("00910.m2ts", 0, 4257792, "00910"),
                ("00911.m2ts", 0, 2660352, "00911"),
                ("00912.m2ts", 0, 12853248, "00912"),
                ("00913.m2ts", 0, 10358784, "00913"),
            ],
            actual);
    }

    [Fact]
    public async Task CollapseRepeatedPlayItems_ListsLoopedClipOnceLikeMakeMkv()
    {
        // 1917's 00149.mpls plays clip 174 then loops clip 175 251 times, one mark per
        // play item. MakeMKV 1.16.4 lists it as segments "174,175" with 2 chapters.
        var bytes = await File.ReadAllBytesAsync(
            Path.Combine(fixturesPath, "MPLS", "UHD-A", "00149.mpls"),
            TestContext.Current.CancellationToken);
        var playlist = (await new MplsParser(new MemoryOpticalDiscReader(bytes)).ParseAsync()).Value!;

        var collapsed = BluRayPlaylistRules.CollapseRepeatedPlayItems(playlist);

        Assert.Equal(252, playlist.PlayItems.Count);
        Assert.Equal(["00174", "00175"], collapsed.PlayItems.Select(item => item.ClipId));
        Assert.Equal([0, 1], collapsed.PlayItems.Select(item => item.Index));
        Assert.Equal([0, 1], collapsed.Marks.Select(mark => mark.PlayItemReference));
    }

    [Theory]
    [InlineData("BD-3D-B", "01000.mpls", new[] { "00000" })]
    [InlineData("BD-3D-B", "01003.mpls", new[] { "00003" })]
    [InlineData("BD-3D-B", "01001.mpls", new[] { "00001", "00012" })]
    [InlineData("BD-C", "00009.mpls", new[] { "00001", "00017" })]
    public async Task TrimTrailingNarrowerPlayItems_DropsOnlyShortTailsSelectingFewerStreams(string set, string file, string[] expected)
    {
        // Mario's 0.42 s video-only clip 13 after a video-and-audio clip is dropped by
        // MakeMKV; its 0.42 s clip 12 after another video-only clip, and Hell on Wheels'
        // 1.04 s video-only clip 17 after a video-and-audio clip, are kept.
        var bytes = await File.ReadAllBytesAsync(
            Path.Combine(fixturesPath, "MPLS", set, file),
            TestContext.Current.CancellationToken);
        var playlist = (await new MplsParser(new MemoryOpticalDiscReader(bytes)).ParseAsync()).Value!;

        var trimmed = BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(playlist);

        Assert.Equal(expected, trimmed.PlayItems.Select(item => item.ClipId));
        Assert.All(trimmed.Marks, mark => Assert.True(mark.PlayItemReference < expected.Length));
    }

    [Theory]
    [InlineData(4, 22499u, true)]
    [InlineData(4, 22500u, true)]
    [InlineData(4, 22522u, true)]
    [InlineData(4, 22523u, true)]
    [InlineData(4, 22524u, true)]
    [InlineData(4, 45045u, true)]
    [InlineData(4, 45046u, false)]
    [InlineData(4, 46921u, false)]
    [InlineData(1, 22523u, true)]
    [InlineData(7, 22523u, true)]
    [InlineData(2, 45000u, true)]
    [InlineData(2, 45001u, false)]
    [InlineData(0, 45001u, false)]
    public void TrimTrailingNarrowerPlayItems_UsesNtscOneSecondBoundary(int rateCode, uint ticks, bool trim)
    {
        var playlist = CreateMultiItemPlaylist([("00017", 1, 0), ("00009", 1, 0)], [(0, 0u), (1, 0u)]);
        var video = new MplsStream
        {
            Category = "video", StreamTypeCode = 1, CodingTypeCode = 2,
            CodingType = "MPEG-2 Video", RateCode = rateCode
        };
        var first = playlist.PlayItems[0];
        var last = playlist.PlayItems[1];
        playlist = playlist with
        {
            PlayItems =
            [
                first with
                {
                    StreamTable = first.StreamTable with { VideoStreams = [video], AudioStreams = [video with { Category = "audio" }] }
                },
                last with { OutTime = ticks, StreamTable = last.StreamTable with { VideoStreams = [video] } }
            ]
        };
        var trimmed = BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(playlist);
        Assert.Equal(trim ? 1 : 2, trimmed.PlayItems.Count);
        Assert.Equal(trim ? 1 : 2, trimmed.Marks.Count);

        var sameStreams = playlist with
        {
            PlayItems = [playlist.PlayItems[0] with { StreamTable = playlist.PlayItems[1].StreamTable }, playlist.PlayItems[1]]
        };
        Assert.Same(sameStreams, BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(sameStreams));
        var stereo = playlist with { StereoVideoRelationships = [CreateMvcStereoRelationship()] };
        Assert.Same(stereo, BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(stereo));
    }

    [Theory]
    [InlineData("repeat", true)]
    [InlineData("before-end", false)]
    [InlineData("other-clip", false)]
    [InlineData("long-tail", false)]
    [InlineData("three-items", false)]
    public async Task RepeatsFinalFrameOfSingleClip_MatchesOnlyAFullClipFollowedByItsLastFrame(string shape, bool expected)
    {
        const uint clipEnd = 315_450;
        uint tailStart = shape == "long-tail" ? clipEnd - 4_001 : clipEnd - 1_876;
        uint tailEnd = shape == "before-end" ? clipEnd - 1 : clipEnd;
        var items = shape switch
        {
            "other-clip" => new[] { ("00031", 1, 0), ("00032", 1, 0) },
            "three-items" => [("00031", 1, 0), ("00031", 1, 0), ("00031", 1, 0)],
            _ => [("00031", 1, 0), ("00031", 1, 0)],
        };
        var playlist = CreateMultiItemPlaylist(items, []);
        playlist = playlist with
        {
            PlayItems = playlist.PlayItems.Select((item, index) => index == 0
                ? item with { InTime = 0, OutTime = clipEnd }
                : item with { InTime = tailStart, OutTime = tailEnd }).ToArray(),
        };
        var clpi = (await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi"),
                TestContext.Current.CancellationToken))).ParseAsync()).Value!;
        clpi = clpi with
        {
            PresentationSummary = new ClpiPresentationSummary
            {
                StartTime = 0, EndTime = clipEnd, DurationTicks45k = clipEnd, StcSequenceCount = 1,
            },
        };
        var clips = new Dictionary<string, ClpiFile> { ["00031"] = clpi, ["00032"] = clpi };

        Assert.Equal(expected, BluRayPlaylistRules.RepeatsFinalFrameOfSingleClip(playlist, clips));
    }

    [Theory]
    [InlineData("random")]
    [InlineData("angle")]
    [InlineData("still")]
    [InlineData("incomplete")]
    public void TrimTrailingNarrowerPlayItems_DoesNotExtendThresholdForComplexOrIncompleteEvidence(string reason)
    {
        var playlist = CreateSyntheticPlaylist([90_000L, 45_045L], []);
        var video = new MplsStream
        {
            Category = "Video", StreamTypeCode = 1, Pid = 4113,
            CodingType = "AVC", CodingTypeCode = 0x1B, FormatCode = 6, RateCode = 1,
        };
        playlist = playlist with
        {
            AppInfo = playlist.AppInfo with { PlaybackTypeCode = reason == "random" ? 2 : 1 },
            PlayItems = playlist.PlayItems.Select((item, index) => item with
            {
                IsMultiAngle = reason == "angle",
                StillMode = reason == "still" ? 2 : 0,
                StreamTable = item.StreamTable with
                {
                    VideoStreams = [video],
                    AudioStreams = index == 0 ? [video with { Category = "Audio" }] : [],
                },
            }).ToArray(),
        };
        Assert.Same(playlist, BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(playlist, reason == "incomplete"));
    }

    [Fact]
    public void PlaylistRules_TrimDiscoveryTailAndSeparateEpisodesWhenOneAudioPidDisappears()
    {
        long[] ticks = [4_500_000L, 3_600_000L, 4_050_000L, 3_150_000L, 45_045L];
        var playlist = CreateSyntheticPlaylist(ticks,
            Enumerable.Range(0, ticks.Length).Select(index => (index, 1, index, 0u, 0u)).ToArray());
        var video = new MplsStream
        {
            Category = "Video", StreamTypeCode = 1, Pid = 4113,
            CodingType = "AVC", CodingTypeCode = 0x1B, FormatCode = 6, RateCode = 1,
        };
        var audio = video with { Category = "Audio", Pid = 4352, CodingType = "AC-3", CodingTypeCode = 0x81 };
        playlist = playlist with
        {
            PlayItems = playlist.PlayItems.Select((item, index) => item with
            {
                StreamTable = item.StreamTable with
                {
                    VideoStreams = [video],
                    AudioStreams = index < 2 ? [audio, audio with { Pid = 4358 }] : index < 4 ? [audio] : [],
                },
            }).ToArray(),
        };
        var trimmed = BluRayPlaylistRules.TrimTrailingNarrowerPlayItems(playlist);
        var clips = new Dictionary<string, ClpiFile>();
        var parts = BluRayPlaylistRules.SplitIncompatiblePlayItems(trimmed, clips);
        var diagnostics = new List<ManifestDiagnostic>();
        var files = DiscFileCatalog.NormalizeFiles(
            playlist.PlayItems.Select(item => RecordingFile.Payload($"BDMV/STREAM/{item.ClipId}.m2ts", 4096)).ToArray(),
            diagnostics);
        var titles = parts.Select((part, index) => BluRayTitleMapper.CreateBluRayTitle(
            "BDMV/PLAYLIST/00200.mpls", part, files, clips, diagnostics, index)).ToArray();

        Assert.Equal([0, 1], titles.Select(title => title.Source.Part));
        Assert.Equal([180d, 160d], titles.Select(title => title.DurationSeconds!.Value));
        Assert.Equal([8192L, 8192L], titles.Select(title => title.SizeBytes!.Value));
        Assert.Equal([2, 2], titles.Select(title => title.Chapters!.Count));
        Assert.Equal(["00000", "00001"], titles[0].Segments!.Select(segment => segment.Clip));
        Assert.Equal(["00002", "00003"], titles[1].Segments!.Select(segment => segment.Clip));
        Assert.Equal(0, titles[1].Segments![0].StartSeconds);
        Assert.Equal(0, titles[1].Chapters![0].StartSeconds);
    }

    [Theory]
    [InlineData(1, true, 2)]
    [InlineData(1, false, 2)]
    [InlineData(5, true, 1)]
    [InlineData(6, true, 1)]
    public void SplitIncompatiblePlayItems_SplitsKnownPrimaryMembershipChanges(int connection, bool adding, int expectedParts)
    {
        var playlist = CreateMultiItemPlaylist([("00000", 1, 0), ("00001", 1, 0)], [(0, 0u), (1, 0u)]);
        var video = new MplsStream
        {
            Category = "Video", StreamTypeCode = 1, Pid = 4113,
            CodingType = "AVC", CodingTypeCode = 0x1B, FormatCode = 6, RateCode = 1,
        };
        var audio = video with { Category = "Audio", Pid = 4358, CodingType = "AC-3", CodingTypeCode = 0x81 };
        playlist = playlist with
        {
            PlayItems = playlist.PlayItems.Select((item, index) => item with
            {
                ConnectionCondition = index == 0 ? 1 : connection,
                StreamTable = item.StreamTable with
                {
                    VideoStreams = [video],
                    AudioStreams = (index == 1) == adding ? [audio] : [],
                },
            }).ToArray(),
        };
        var clips = new Dictionary<string, ClpiFile>();
        var parts = BluRayPlaylistRules.SplitIncompatiblePlayItems(playlist, clips);
        Assert.Equal(expectedParts, parts.Count);
        if (expectedParts == 2)
        {
            Assert.All(parts, part => Assert.Equal(0, Assert.Single(part.Marks).PlayItemReference));
        }

        var unknown = playlist with
        {
            PlayItems = playlist.PlayItems.Select(item => item with
            {
                StreamTable = item.StreamTable with
                {
                    AudioStreams = item.StreamTable.AudioStreams.Select(stream => stream with { CodingTypeCode = 0 }).ToArray(),
                },
            }).ToArray(),
        };
        Assert.Same(unknown, Assert.Single(BluRayPlaylistRules.SplitIncompatiblePlayItems(unknown, clips)));
        Assert.Same(playlist, Assert.Single(BluRayPlaylistRules.SplitIncompatiblePlayItems(playlist, clips, incompleteEvidence: true)));
    }

    [Fact]
    public void RemoveStreamsCoveredByChapteredPlaylists_RemovesSpongeBobDuplicateButKeepsDistinctCandidates()
    {
        var video = new ManifestStream { Type = "video", Codec = "AVC Video", Pid = 4113 };
        var playlist = CreateSegmentTitle(("01101", 0d, 153.194689, null)) with
        {
            Source = new ManifestTitleSource { Path = "BDMV/PLAYLIST/00255.mpls" },
            DurationSeconds = 155.196689,
            SizeBytes = 380995584,
            Streams = [video],
            Chapters = [new() { StartSeconds = 0 }, new() { StartSeconds = 152.944444 }]
        };
        var stream = CreateSegmentTitle(("01101", 0d, 155.196689, null)) with
        {
            Source = new ManifestTitleSource { Path = "BDMV/STREAM/01101.m2ts" },
            DurationSeconds = 155.196689, SizeBytes = 380995584, Streams = [video]
        };
        var diagnostics = new List<ManifestDiagnostic>();
        var titles = BluRayTitleReconciler.ReconcileBluRayTitles(
            [stream, playlist], [], new Dictionary<string, ClpiFile>(),
            new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), diagnostics);
        Assert.Equal([playlist], titles);
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("ODM_BD_TITLE_DUPLICATE", diagnostic.Code);
        Assert.Equal(stream.Source.Path, diagnostic.Path);
        Assert.Contains("00255.mpls", diagnostic.Message);

        var distinctStreams = new[]
        {
            stream with { DurationSeconds = 153.194689 },
            stream with { SizeBytes = 380995583 },
            stream with { Streams = [video, new ManifestStream { Type = "audio", Codec = "AC-3", Pid = 4352 }] },
            stream with { Streams = null },
            stream with { Segments = [stream.Segments![0] with { Angle = 1 }] },
            stream with { Segments = [stream.Segments![0] with { DependentClip = "01102" }] },
            stream with { Segments = [stream.Segments![0] with { Clip = "01102" }] },
            stream with { Chapters = [new() { StartSeconds = 0 }] },
            stream with { Segments = [stream.Segments![0] with { DurationSeconds = 153.194689 }] }
        };
        foreach (var distinct in distinctStreams)
        {
            titles = [playlist, distinct];
            diagnostics.Clear();
            BluRayTitleReconciler.RemoveStreamsCoveredByChapteredPlaylists(titles,
                new HashSet<string>(), new HashSet<string>(), diagnostics);
            Assert.Equal(2, titles.Count);
            Assert.Empty(diagnostics);
        }

        foreach (var candidate in new[]
        {
            playlist with { DurationSeconds = 153.194689 },
            playlist with { Chapters = [new() { StartSeconds = 0 }] },
            playlist with { Streams = null },
            playlist with { Segments = [playlist.Segments![0] with { Angle = 1 }] },
            playlist with { Segments = [playlist.Segments![0], new ManifestSegment { Clip = "01102" }] }
        })
        {
            titles = [candidate, stream];
            BluRayTitleReconciler.RemoveStreamsCoveredByChapteredPlaylists(titles,
                new HashSet<string>(), new HashSet<string>(), diagnostics);
            Assert.Equal(2, titles.Count);
        }
        titles = [playlist, stream];
        BluRayTitleReconciler.RemoveStreamsCoveredByChapteredPlaylists(titles,
            new HashSet<string> { "01101" }, new HashSet<string>(), diagnostics);
        Assert.Equal(2, titles.Count);
        BluRayTitleReconciler.RemoveStreamsCoveredByChapteredPlaylists(titles,
            new HashSet<string>(), new HashSet<string> { "01101" }, diagnostics);
        Assert.Equal(2, titles.Count);
    }

    [Fact]
    public void CollapseRepeatedPlayItems_KeepsDistinctAndNonConsecutivePlayItems()
    {
        var distinct = CreateMultiItemPlaylist([("00010", 1, 0), ("00011", 1, 0), ("00010", 1, 0)], [(0, 0u), (2, 0u)]);
        var loop = CreateMultiItemPlaylist([("00006", 1, 0), ("00010", 5, 0), ("00010", 5, 0), ("00010", 5, 0)], [(0, 0u), (0, 90u), (1, 0u), (3, 0u)]);

        var collapsed = BluRayPlaylistRules.CollapseRepeatedPlayItems(loop);

        Assert.Same(distinct, BluRayPlaylistRules.CollapseRepeatedPlayItems(distinct));
        Assert.Equal(["00006", "00010"], collapsed.PlayItems.Select(item => item.ClipId));
        Assert.Equal([0, 0, 1], collapsed.Marks.Select(mark => mark.PlayItemReference));
        Assert.Equal([0, 1, 2], collapsed.Marks.Select(mark => mark.Index));
    }

    [Fact]
    public void CollapseRepeatedPlayItems_CapsLoopsFollowedByPlaybackAtThreePlays()
    {
        // The Gentlemen/Nope 00149.mpls: clip 174, clip 175 250 times, then the 10 s still
        // 448, listed by MakeMKV as "174,175,175,175,448"; a later loop running to the end
        // is listed once. A trailing still shorter than ten seconds leaves the first loop at
        // the end, so the playlist ends at that loop as before ("141,142").
        static MplsPlaylist Create(uint stillTicks, int trailingLoop)
        {
            var playlist = CreateMultiItemPlaylist(
                [("00174", 1, 0), .. Enumerable.Repeat(("00175", 5, 0), 6), ("00448", 1, 2), .. Enumerable.Repeat(("00602", 5, 0), trailingLoop)],
                [(0, 0u), (2, 0u), (7, 0u)]);
            return playlist with
            {
                PlayItems = playlist.PlayItems
                    .Select(item => item.Index == 7 ? item with { OutTime = item.InTime + stillTicks } : item)
                    .ToArray(),
            };
        }

        var capped = BluRayPlaylistRules.CollapseRepeatedPlayItems(Create(450_450, 4));
        var ended = BluRayPlaylistRules.CollapseRepeatedPlayItems(Create(136_800, 0));

        Assert.Equal(["00174", "00175", "00175", "00175", "00448", "00602"], capped.PlayItems.Select(item => item.ClipId));
        Assert.Equal([0, 2, 4], capped.Marks.Select(mark => mark.PlayItemReference));
        Assert.Equal(["00174", "00175"], ended.PlayItems.Select(item => item.ClipId));
    }

    [Fact]
    public void CollapseRepeatedPlayItems_DropsInfiniteStillRepeatingAnEarlierStill()
    {
        // Monsters University (UHD) 00002.mpls: stills 150, 151, 151, 151, 150 are listed
        // by MakeMKV as "150,151". A repeat that is not an infinite still is kept, as
        // MakeMKV keeps Stranger Things' "12,0,14,12,1,14".
        var stills = CreateMultiItemPlaylist(
            [("00150", 1, 2), ("00151", 1, 2), ("00151", 1, 2), ("00151", 1, 2), ("00150", 1, 2)],
            [(0, 0u), (1, 0u), (4, 0u)]);
        var mixed = CreateMultiItemPlaylist([("00150", 1, 0), ("00151", 1, 2), ("00150", 1, 2)], [(0, 0u)]);

        var collapsed = BluRayPlaylistRules.CollapseRepeatedPlayItems(stills);

        Assert.Equal(["00150", "00151"], collapsed.PlayItems.Select(item => item.ClipId));
        Assert.Equal([0, 1], collapsed.Marks.Select(mark => mark.PlayItemReference));
        Assert.Same(mixed, BluRayPlaylistRules.CollapseRepeatedPlayItems(mixed));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(16)]
    public void GetStandaloneStillClips_PromotesAtMostTwoDistinctInfiniteStillClips(int stillCount)
    {
        var items = Enumerable.Range(0, stillCount)
            .Select(index => (Clip: index.ToString("D5"), ConnectionCondition: 1, StillMode: 2))
            .ToArray();
        var playlist = CreateMultiItemPlaylist(
            [("00998", 1, 0), .. items, .. items, ("00999", 1, 1)], []);
        var diagnostics = new List<ManifestDiagnostic>();
        const string path = "BDMV/PLAYLIST/00001.mpls";

        var clips = BluRayPlaylistRules.GetStandaloneStillClips(playlist, diagnostics, path);

        Assert.Equal(stillCount <= 2 ? items.Select(item => item.Clip) : [], clips);
        if (stillCount > 2)
        {
            var diagnostic = Assert.Single(diagnostics);
            Assert.Equal("ODM_BD_STILL_GALLERY_STREAMS_SKIPPED", diagnostic.Code);
            Assert.Equal("info", diagnostic.Severity);
            Assert.Equal(path, diagnostic.Path);
            Assert.Contains($"{stillCount} distinct infinite-still clips", diagnostic.Message);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Fact]
    public void GetStandaloneStillClips_DoesNotPromoteSingleClipGallery()
    {
        var playlist = CreateMultiItemPlaylist(
            [("00914", 1, 2), ("00914", 1, 2), ("00914", 1, 2)], []);
        var diagnostics = new List<ManifestDiagnostic>();

        Assert.Empty(BluRayPlaylistRules.GetStandaloneStillClips(
            playlist, diagnostics, "BDMV/PLAYLIST/00100.mpls"));
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void ReconcileBluRayTitles_LargeStillGalleriesDoNotAdd128StandaloneChoices()
    {
        var files = new List<NormalizedFile>();
        var playlists = new List<MplsPlaylist>();
        for (int index = 0; index < 8; index++)
        {
            var items = Enumerable.Range(index * 16, 16)
                .Select(clip => (Clip: clip.ToString("D5"), ConnectionCondition: 1, StillMode: 2))
                .ToArray();
            playlists.Add(CreateMultiItemPlaylist(items, [(0, 0u)]));
            foreach (var item in items)
            {
                var file = RecordingFile.Payload($"BDMV/STREAM/{item.Clip}.m2ts", 6144);
                files.Add(new(file.Path, file, files.Count));
            }
        }
        var diagnostics = new List<ManifestDiagnostic>();
        var catalog = DiscFileCatalog.NormalizeFiles(files.Select(file => file.File).ToArray(), diagnostics);
        var clpi = new Dictionary<string, ClpiFile>();
        var stillClips = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = playlists.Select((playlist, index) =>
        {
            string path = $"BDMV/PLAYLIST/{index:D5}.mpls";
            stillClips.UnionWith(BluRayPlaylistRules.GetStandaloneStillClips(playlist, diagnostics, path));
            return BluRayTitleMapper.CreateBluRayTitle(path, playlist, catalog, clpi, diagnostics);
        }).ToArray();

        var titles = BluRayTitleReconciler.ReconcileBluRayTitles(
            candidates, files, clpi, new HashSet<string>(), new HashSet<string>(), stillClips, diagnostics);

        Assert.Equal(128, files.Count);
        Assert.Equal(candidates.Select(title => title.Source!.Path), titles.Select(title => title.Source!.Path));
        Assert.Equal(8, titles.Count);
        Assert.Empty(stillClips);
        Assert.Equal(
            candidates.Select(title => title.Source!.Path),
            diagnostics.Where(d => d.Code == "ODM_BD_STILL_GALLERY_STREAMS_SKIPPED").Select(d => d.Path));
        Assert.DoesNotContain(diagnostics, d => d.Code == "ODM_BD_STREAM_TITLE_PROMOTED");
        Assert.All(files, file => Assert.Equal(0, ((RecordingFile)file.File).ReadCount));
    }

    [Fact]
    public void RemoveDominatedPlaylists_RemovesPartialPlaylistsOfTheSameClipsOnly()
    {
        ManifestStream Stream(string type, int pid, string? language = null)
            => new() { Type = type, Codec = type, Pid = pid, Language = language };
        ManifestStream[] full = [Stream("video", 4113), Stream("audio", 4352, "eng"), Stream("subtitle", 4608, "eng"), Stream("subtitle", 4609, "fra")];
        ManifestStream[] other = [Stream("video", 4113), Stream("audio", 4352, "eng"), Stream("subtitle", 4608, "eng"), Stream("subtitle", 4610, "jpn")];
        ManifestTitle Title(string playlist, double duration, int chapters, ManifestStream[] streams, string clip = "00105")
            => new()
            {
                Source = new ManifestTitleSource { Path = $"BDMV/PLAYLIST/{playlist}.mpls" },
                DurationSeconds = duration,
                Segments = [new ManifestSegment { Clip = clip, StartSeconds = 0, DurationSeconds = duration }],
                Chapters = Enumerable.Range(0, chapters)
                    .Select(index => new ManifestChapter { StartSeconds = duration * index / chapters })
                    .ToArray(),
                Streams = streams,
            };

        var retained = new List<ManifestTitle>
        {
            Title("00010", 120, 1, full[..3]),
            Title("00201", 5_400, 24, full),
            Title("00301", 5_400, 24, other),
            Title("00011", 300, 2, full, "00107"),
            Title("00012", 300, 2, full, "00107"),
            Title("00013", 100, 1, full, "00106"),
        };
        var diagnostics = new List<ManifestDiagnostic>();

        BluRayTitleReconciler.RemoveDominatedPlaylists(retained, diagnostics);

        // Scene playlists are equal to the full-clip playlists; the two full-clip playlists
        // select different subtitles, the exact tie 00011/00012 is left alone and 00013
        // plays another clip.
        Assert.Equal(
            ["00201", "00301", "00011", "00012", "00013"],
            retained.Select(title => Path.GetFileNameWithoutExtension(title.Source!.Path)));
        var duplicate = Assert.Single(diagnostics);
        Assert.Equal("ODM_BD_TITLE_DUPLICATE", duplicate.Code);
        Assert.Equal("BDMV/PLAYLIST/00010.mpls", duplicate.Path);
    }

    private static MplsPlaylist CreateMultiItemPlaylist(
        IReadOnlyList<(string Clip, int ConnectionCondition, int StillMode)> items,
        IReadOnlyList<(int PlayItem, uint Time)> marks)
    {
        var template = CreateSyntheticPlaylist(45_000, []);
        var playItem = template.PlayItems[0];
        return template with
        {
            PlayItems = items
                .Select((item, index) => playItem with
                {
                    Index = index,
                    ClipId = item.Clip,
                    ConnectionCondition = item.ConnectionCondition,
                    StillMode = item.StillMode,
                    Clips = [new MplsClipReference { ClipId = item.Clip, CodecId = "M2TS", StcId = 0 }],
                })
                .ToArray(),
            Marks = marks
                .Select((mark, index) => new MplsPlaylistMark
                {
                    Index = index,
                    MarkType = MplsPlaylistMark.EntryMarkType,
                    PlayItemReference = mark.PlayItem,
                    Time = mark.Time,
                    EntryElementaryStreamPid = 0,
                    Duration = 0,
                })
                .ToArray(),
        };
    }

    [Theory]
    [InlineData(45_045, 2)]
    [InlineData(22_523, 1)]
    public void CreateBluRayChapters_PreservesOneSecondPlayItemStartButNotSubsecondTails(long tailTicks, int expectedChapters)
    {
        var playlist = CreateSyntheticPlaylist(
            [56_561_505, tailTicks],
            [(0, 1, 0, 0u, 0u), (1, 1, 1, 0u, 0u)]);
        var diagnostics = new List<ManifestDiagnostic>();
        var chapters = BluRayChapterMapper.CreateBluRayChapters(playlist, diagnostics, "BDMV/PLAYLIST/00003.mpls");

        Assert.Equal(expectedChapters, chapters.Count);
        if (expectedChapters == 2)
        {
            Assert.Equal(1256.922333, chapters[1].StartSeconds);
            Assert.Equal(1.001, chapters[1].DurationSeconds);
            Assert.Contains(diagnostics, item => item.Code == "ODM_BD_CHAPTER_PLAY_ITEM_START_PRESERVED");
            Assert.DoesNotContain(diagnostics, item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
        }
    }

    [Theory]
    [InlineData(1, 3, 2)]
    [InlineData(5, 3, 1)]
    [InlineData(6, 3, 1)]
    [InlineData(1, 6, 1)]
    [InlineData(1, 0, 1)]
    public void SplitIncompatiblePlayItems_RequiresNonSeamlessKnownFormatChange(int connection, int secondFormat, int expectedParts)
    {
        var playlist = CreateSyntheticPlaylist(
            [45_000L * 1528, 45_000L * 364],
            [(0, 1, 0, 0u, 0u), (1, 1, 1, 0u, 0u)]);
        var audio = new MplsStream
        {
            Category = "Audio", StreamTypeCode = 1, Pid = 4352,
            CodingType = "AC-3", CodingTypeCode = 0x81, FormatCode = 6, RateCode = 1,
        };
        playlist = playlist with
        {
            PlayItems =
            [
                playlist.PlayItems[0] with { StreamTable = playlist.PlayItems[0].StreamTable with { AudioStreams = [audio] } },
                playlist.PlayItems[1] with
                {
                    ConnectionCondition = connection,
                    StreamTable = playlist.PlayItems[1].StreamTable with { AudioStreams = [audio with { FormatCode = secondFormat }] },
                },
            ],
        };

        var decisions = new List<ManifestDiagnostic>();
        var parts = BluRayPlaylistRules.SplitIncompatiblePlayItems(
            playlist, new Dictionary<string, ClpiFile>(), decisions, "test");
        Assert.Equal(expectedParts, parts.Count);
        var decision = Assert.Single(decisions);
        Assert.Equal("ODM_BD_PLAYLIST_SPLIT_DECISION", decision.Code);
        Assert.Contains($"Emitted parts={expectedParts}", decision.Message);
        Assert.Contains($"item=1,connection={connection}", decision.Message);
        if (expectedParts == 2)
        {
            Assert.Equal(0, Assert.Single(parts[1].PlayItems).Index);
            Assert.Equal(0, Assert.Single(parts[1].Marks).PlayItemReference);
            var diagnostics = new List<ManifestDiagnostic>();
            Assert.Equal(0, Assert.Single(BluRayChapterMapper.CreateBluRayChapters(parts[1], diagnostics, "test")).StartSeconds);
        }
    }

    [Fact]
    public void SplitIncompatiblePlayItems_PreservesAnglesAndRandomPlayback()
    {
        var playlist = CreateMultiItemPlaylist([("00000", 1, 0), ("00001", 1, 0)], []);
        var anglePlaylist = playlist with { PlayItems = [playlist.PlayItems[0] with { IsMultiAngle = true }, playlist.PlayItems[1]] };
        var randomPlaylist = playlist with { AppInfo = playlist.AppInfo with { PlaybackTypeCode = 2 } };
        var clips = new Dictionary<string, ClpiFile>();
        Assert.Same(anglePlaylist, Assert.Single(BluRayPlaylistRules.SplitIncompatiblePlayItems(anglePlaylist, clips)));
        Assert.Same(randomPlaylist, Assert.Single(BluRayPlaylistRules.SplitIncompatiblePlayItems(randomPlaylist, clips)));
    }

    [Fact]
    public async Task SplitIncompatiblePlayItems_ProjectsProductionSplitShapeWithClipEvidence()
    {
        // Comparison 2648: the first four clips use multichannel AC-3, the last two stereo.
        double[] seconds = [937.311356, 82.874444, 132.006867, 375.833778, 195.945733, 168.835333];
        string[] clipIds = ["00016", "00017", "00018", "00019", "00036", "00037"];
        long[] ticks = seconds.Select(value => (long)Math.Round(value * 45_000)).ToArray();
        var marks = Enumerable.Range(0, 6)
            .Select(index => (index, MplsPlaylistMark.EntryMarkType, index, 0u, 0u))
            .Append((6, MplsPlaylistMark.EntryMarkType, 5, (uint)(ticks[5] - 11_262), 0u)).ToArray();
        var playlist = CreateSyntheticPlaylist(ticks, marks);
        var audio = new MplsStream
        {
            Category = "Audio", StreamTypeCode = 1, Pid = 4352,
            CodingType = "AC-3", CodingTypeCode = 0x81, FormatCode = 6, RateCode = 1,
        };
        playlist = playlist with
        {
            PlayItems = playlist.PlayItems.Select((item, index) => item with
            {
                ClipId = clipIds[index],
                Clips = [item.Clips[0] with { ClipId = clipIds[index] }],
                StreamTable = item.StreamTable with { AudioStreams = [audio] },
            }).ToArray(),
        };
        var clpi = (await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi"),
                TestContext.Current.CancellationToken))).ParseAsync()).Value!;
        var clips = clipIds.Select((clipId, index) => (clipId, clip: clpi with
        {
            // No presentation-end extension is involved in this production case.
            PresentationSummary = null,
            Programs = [clpi.Programs[0] with
            {
                Streams = [clpi.Programs[0].Streams[0] with
                {
                    Pid = 4352, Category = "Audio", CodingType = "AC-3", CodingTypeCode = 0x81,
                    FormatCode = index < 4 ? 6 : 3, RateCode = 1,
                }],
            }],
        })).ToDictionary(item => item.clipId, item => item.clip);
        var diagnostics = new List<ManifestDiagnostic>();
        var files = DiscFileCatalog.NormalizeFiles(clipIds.Select(clip =>
            RecordingFile.Payload($"BDMV/STREAM/{clip}.m2ts", 4096)).ToArray(), diagnostics);

        var parts = BluRayPlaylistRules.SplitIncompatiblePlayItems(playlist, clips);
        Assert.Equal(2, parts.Count);
        var titles = parts.Select((part, index) => BluRayTitleMapper.CreateBluRayTitle(
            "BDMV/PLAYLIST/00032.mpls", part, files, clips, diagnostics, index)).ToArray();
        Assert.Equal([0, 1], titles.Select(title => title.Source.Part));
        Assert.Equal(1528.026444, titles[0].DurationSeconds);
        Assert.Equal(364.781067, titles[1].DurationSeconds);
        Assert.Equal([4, 2], titles.Select(title => title.Chapters!.Count));
        Assert.Equal([16384L, 8192L], titles.Select(title => title.SizeBytes));
        Assert.Equal(clipIds.Take(4), titles[0].Segments!.Select(segment => segment.Clip));
        Assert.Equal(clipIds.Skip(4), titles[1].Segments!.Select(segment => segment.Clip));
        Assert.Equal(0, titles[1].Segments![0].StartSeconds);
        Assert.Equal(0, titles[1].Chapters![0].StartSeconds);
        Assert.Equal(3, Assert.Single(titles[1].Streams!).FormatCode);

        var ambiguous = clips["00036"] with
        {
            Programs = [clips["00036"].Programs[0], clips["00016"].Programs[0]],
        };
        clips["00036"] = ambiguous;
        var decisions = new List<ManifestDiagnostic>();
        Assert.Same(playlist, Assert.Single(BluRayPlaylistRules.SplitIncompatiblePlayItems(
            playlist, clips, decisions, "test")));
        Assert.Contains("unknown or ambiguous evidence", Assert.Single(decisions).Message);
    }

    [Theory]
    [InlineData("warning/error evidence")]
    [InlineData("alternate angles")]
    [InlineData("still mode")]
    [InlineData("non-sequential playback")]
    [InlineData("fewer than two play items")]
    public void PlaylistSplitDiagnostics_ReportExclusionsWithoutChangingPlaylist(string reason)
    {
        var playlist = CreateMultiItemPlaylist([("00000", 1, 0), ("00001", 1, 0)], []);
        playlist = reason switch
        {
            "alternate angles" => playlist with
            {
                PlayItems = [playlist.PlayItems[0] with { IsMultiAngle = true }, playlist.PlayItems[1]],
            },
            "still mode" => playlist with
            {
                PlayItems = [playlist.PlayItems[0] with { StillMode = 2 }, playlist.PlayItems[1]],
            },
            "non-sequential playback" => playlist with { AppInfo = playlist.AppInfo with { PlaybackTypeCode = 2 } },
            "fewer than two play items" => playlist with { PlayItems = [playlist.PlayItems[0]] },
            _ => playlist,
        };
        var diagnostics = new List<ManifestDiagnostic>();
        var parts = BluRayPlaylistRules.SplitIncompatiblePlayItems(
            playlist, new Dictionary<string, ClpiFile>(), diagnostics, "test",
            incompleteEvidence: reason == "warning/error evidence");
        Assert.Same(playlist, Assert.Single(parts));
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("info", diagnostic.Severity);
        Assert.Equal("test", diagnostic.Path);
        Assert.Contains($"Split not evaluated: {reason}", diagnostic.Message);
    }

    [Fact]
    public async Task PlaylistDiagnostics_PreserveOriginalRangesAndClipEvidenceInOrderedBatches()
    {
        var playlist = CreateSyntheticPlaylist(Enumerable.Repeat(45_000L, 17).ToArray(), []);
        var first = playlist.PlayItems[0] with
        {
            InTime = 9_000_000, OutTime = 9_045_000, ConnectionCondition = 5,
        };
        playlist = playlist with { PlayItems = playlist.PlayItems.Select((item, index) => index == 0 ? first : item).ToArray() };
        var clpi = (await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi"),
                TestContext.Current.CancellationToken))).ParseAsync()).Value!;
        clpi = clpi with
        {
            AtcSequences =
            [
                clpi.AtcSequences[0] with
                {
                    OffsetStcId = 7,
                    StcSequences =
                    [
                        clpi.AtcSequences[0].StcSequences[0] with
                        {
                            Index = 1, PresentationStartTime = 8_955_000, PresentationEndTime = 9_090_000,
                        },
                    ],
                },
            ],
            PresentationSummary = new ClpiPresentationSummary
            {
                StartTime = 8_955_000, EndTime = 9_090_000, DurationTicks45k = 135_000, StcSequenceCount = 2,
            },
        };
        var diagnostics = new List<ManifestDiagnostic>();
        var clips = new Dictionary<string, ClpiFile> { [first.ClipId] = clpi };
        BluRayPlaylistDiagnostics.AddAuthoredEvidence("test", playlist, clips, diagnostics);

        Assert.Equal(2, diagnostics.Count);
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.Equal("ODM_BD_PLAYLIST_AUTHORED_EVIDENCE", diagnostic.Code);
            Assert.Equal("info", diagnostic.Severity);
            Assert.Equal("test", diagnostic.Path);
        });
        Assert.Contains("in=9000000,out=9045000,connection=5", diagnostics[0].Message);
        Assert.Contains("start=8955000,end=9090000,duration=135000,stcCount=2", diagnostics[0].Message);
        Assert.Contains("programStreams=[", diagnostics[0].Message);
        Assert.Contains("offsetStcId=7,stcIndex=1,start=8955000,end=9090000", diagnostics[0].Message);
        Assert.Contains("CLPI unavailable", diagnostics[0].Message);
        Assert.Contains("item=15,", diagnostics[0].Message);
        Assert.DoesNotContain("item=16,", diagnostics[0].Message);
        Assert.Contains("item=16,", diagnostics[1].Message);
        Assert.Equal(9_000_000u, playlist.PlayItems[0].InTime);
        Assert.Equal(9_045_000u, playlist.PlayItems[0].OutTime);
    }

    [Fact]
    public async Task PlaylistPresentationDiagnostics_DistinguishAuthoredDurationFromTrailingClipExtension()
    {
        var playlist = CreateSyntheticPlaylist([45_000L], []);
        var item = playlist.PlayItems[0] with { InTime = 9_000_000, OutTime = 9_045_000 };
        playlist = playlist with { PlayItems = [item] };
        var clpi = (await new ClpiParser(new MemoryOpticalDiscReader(
            await File.ReadAllBytesAsync(Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi"),
                TestContext.Current.CancellationToken))).ParseAsync()).Value!;
        clpi = clpi with
        {
            PresentationSummary = new ClpiPresentationSummary
            {
                StartTime = 8_955_000, EndTime = 9_090_000, DurationTicks45k = 135_000, StcSequenceCount = 1,
            },
        };
        var diagnostics = new List<ManifestDiagnostic>();
        var files = DiscFileCatalog.NormalizeFiles(
            [RecordingFile.Payload($"BDMV/STREAM/{item.ClipId}.m2ts", 4096)], diagnostics);
        var title = BluRayTitleMapper.CreateBluRayTitle(
            "test", playlist, files, new Dictionary<string, ClpiFile> { [item.ClipId] = clpi }, diagnostics, 1);

        Assert.Equal(2, title.DurationSeconds);
        Assert.Equal(1, Assert.Single(title.Segments!).DurationSeconds);
        Assert.Equal(4096L, title.SizeBytes);
        var timing = Assert.Single(diagnostics, diagnostic => diagnostic.Code == "ODM_BD_PLAYLIST_PRESENTATION_TIMING");
        Assert.Equal("info", timing.Severity);
        Assert.Contains("part=1: playItemTicks=45000,trailingClipTicks=45000,presentationTicks=90000", timing.Message);
        Assert.Contains("start=0,duration=1", timing.Message);
    }

    private static ManifestTitle CreateSegmentTitle(
        params (string Clip, double Start, double Duration, int? Angle)[] segments)
        => new()
        {
            Source = new ManifestTitleSource { Path = "BDMV/PLAYLIST/00050.mpls" },
            Segments = segments
                .Select(segment => new ManifestSegment
                {
                    Clip = segment.Clip,
                    StartSeconds = segment.Start,
                    DurationSeconds = segment.Duration,
                    Angle = segment.Angle,
                })
                .ToArray(),
        };

    /// <summary>
    /// Real long-playlist evidence captured from a mounted disc and cross-checked against its
    /// stored manifest. Clip byte sizes and segment ordering are retained as regression data;
    /// only the clip payload bytes are synthesized because the parser must never read them.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, long> LongPlaylistClipSizes = new Dictionary<string, long>
    {
        ["00062"] = 5905029120L,
        ["00069"] = 3544399872L,
        ["00070"] = 129718272L,
        ["00071"] = 16803827712L,
        ["00072"] = 257193984L,
        ["00073"] = 717262848L,
        ["00074"] = 588361728L,
        ["00075"] = 334688256L,
        ["00076"] = 363061248L,
        ["00077"] = 80590848L,
        ["00078"] = 4780916736L,
        ["00079"] = 94113792L,
        ["00080"] = 873486336L,
        ["00081"] = 230240256L,
        ["00082"] = 2554140672L,
        ["00083"] = 269598720L,
        ["00084"] = 5606166528L,
        ["00085"] = 121092096L,
        ["00086"] = 3854635008L,
        ["00087"] = 230019072L,
        ["00088"] = 645347328L,
        ["00089"] = 90605568L,
        ["00090"] = 279035904L,
        ["00091"] = 118407168L,
        ["00092"] = 2760923136L,
        ["00093"] = 210868224L,
        ["00094"] = 636125184L,
        ["00095"] = 116459520L,
        ["00096"] = 439842816L,
        ["00097"] = 252493824L,
        ["00098"] = 831375360L,
        ["00099"] = 111728640L,
        ["00100"] = 2473943040L,
        ["00101"] = 278476800L,
        ["00102"] = 6244890624L,
        ["00103"] = 125024256L,
        ["00104"] = 971065344L,
        ["00105"] = 8711098368L,
        ["00106"] = 13898870784L,
        ["00107"] = 129589248L,
        ["00108"] = 256739328L,
        ["00109"] = 588158976L,
        ["00110"] = 80584704L,
        ["00111"] = 94083072L,
        ["00112"] = 230719488L,
        ["00113"] = 269457408L,
        ["00114"] = 121067520L,
        ["00115"] = 230191104L,
        ["00116"] = 90519552L,
        ["00117"] = 118628352L,
        ["00118"] = 210714624L,
        ["00119"] = 116496384L,
        ["00120"] = 252499968L,
        ["00121"] = 111642624L,
        ["00122"] = 278673408L,
        ["00123"] = 125128704L,
        ["00124"] = 8710748160L,
        ["00125"] = 363356160L,
    };

    private static readonly string[] LongPlaylist00800SegmentMap =
    [
        "00062", "00107", "00071", "00108", "00073", "00109", "00075", "00125", "00069", "00110",
        "00078", "00111", "00080", "00112", "00082", "00113", "00084", "00114", "00086", "00115",
        "00088", "00116", "00090", "00117", "00092", "00118", "00094", "00119", "00096", "00120",
        "00098", "00121", "00100", "00122", "00102", "00123", "00104", "00124", "00106",
    ];

    private static readonly string[] LongPlaylist00801SegmentMap =
    [
        "00062", "00070", "00071", "00072", "00073", "00074", "00075", "00076", "00069", "00077",
        "00078", "00079", "00080", "00081", "00082", "00083", "00084", "00085", "00086", "00087",
        "00088", "00089", "00090", "00091", "00092", "00093", "00094", "00095", "00096", "00097",
        "00098", "00099", "00100", "00101", "00102", "00103", "00104", "00105", "00106",
    ];

    [Theory]
    [InlineData("00800.mpls", 86_534_971_392L)]
    [InlineData("00801.mpls", 86_535_124_992L)]
    public async Task GenerateAsync_LongPlaylist_MatchesSegmentOrderSizeDurationAndCorrectedChapterCount(
        string playlistFileName,
        long expectedSizeBytes)
    {
        var files = new List<RecordingFile>
        {
            RecordingFile.FromDisk(
                $"BDMV/PLAYLIST/{playlistFileName}",
                Path.Combine(fixturesPath, "MPLS", "UHD-B", playlistFileName)),
        };
        foreach (var (clipId, size) in LongPlaylistClipSizes)
        {
            files.Add(RecordingFile.FromDisk(
                $"BDMV/CLIPINF/{clipId}.clpi",
                Path.Combine(fixturesPath, "CLPI", "UHD-A", "00589.clpi")));
            files.Add(RecordingFile.Payload($"BDMV/STREAM/{clipId}.m2ts", size));
        }

        var generator = new OpticalDiscManifestGenerator();
        var request = CreateRequest(files, "aacs-disc-id", new string('D', 40));

        var first = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);
        var second = await generator.GenerateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(first.Validation.IsValid, string.Join(Environment.NewLine, first.Validation.Errors));
        Assert.Equal(first.Json, second.Json);

        var title = Assert.Single(
            first.Manifest.Disc.Titles!,
            candidate => candidate.Source.Path == $"BDMV/PLAYLIST/{playlistFileName}");

        // Exact whole-file byte sum from the real disc / stored disc02.json fixture.
        Assert.Equal(expectedSizeBytes, title.SizeBytes);
        var expectedSegmentMapForSizeCheck = playlistFileName == "00800.mpls"
            ? LongPlaylist00800SegmentMap
            : LongPlaylist00801SegmentMap;
        Assert.Equal(
            expectedSegmentMapForSizeCheck.Sum(clip => LongPlaylistClipSizes[clip]),
            title.SizeBytes);

        // Real-disc duration evidence (9722.003467s / 437,490,156 ticks @ 45kHz).
        Assert.Equal(9722.003467, title.DurationSeconds);

        // Exact 39-segment ordering per the stored disc02.json SegmentMap.
        var expectedSegmentMap = playlistFileName == "00800.mpls"
            ? LongPlaylist00800SegmentMap
            : LongPlaylist00801SegmentMap;
        Assert.Equal(39, expectedSegmentMap.Length);
        Assert.Equal(expectedSegmentMap, title.Segments!.Select(segment => segment.Clip).ToArray());

        // Raw entry marks are 36; the corrected/emitted chapter count excludes the terminal
        // chapter-end sentinel, per task evidence (final mark 11,261 ticks from playlist end).
        Assert.Equal(35, title.Chapters!.Count);

        Assert.Contains(
            first.Diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED"
                && item.Path == $"BDMV/PLAYLIST/{playlistFileName}"
                && item.Message.Contains("11261"));

        // The real MPLS extension type/version (3.5) is preserved as a truthful,
        // unsupported-entry diagnostic rather than guessed at in the mapper.
        Assert.Contains(
            first.Diagnostics,
            item => item.Code == "ODM_BD_EXTENSION_UNSUPPORTED"
                && item.Path == $"BDMV/PLAYLIST/{playlistFileName}"
                && item.Message.Contains("3.5"));
        string unsupportedExtensionEvidence =
            title.Extensions!["thediscdb.optical-disc-manifest/unsupported-mpls-extensions"].GetRawText();
        Assert.Contains("\"typeIdentifier\":3", unsupportedExtensionEvidence);
        Assert.Contains("\"versionIdentifier\":5", unsupportedExtensionEvidence);

        // Never open CLPI/M2TS payloads: only file-size metadata backs disc.clips/segments.
        Assert.All(
            files.Where(file => file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase)),
            file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_ComputesFingerprintAndAacsDiscIdWhenNotSupplied()
    {
        byte[] unitKey = Encoding.ASCII.GetBytes("unit key ro");
        var files = new[]
        {
            RecordingFile.Payload("BDMV/STREAM/00000.m2ts", 1_000),
            RecordingFile.FromBytes("AACS/Unit_Key_RO.inf", unitKey),
        };

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            new ManifestGenerationRequest { Files = files, ProducerName = "test", ProducerVersion = "1" },
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal(
            ["aacs-disc-id", "matrix256", "thediscdb-content-hash"],
            result.Manifest.Disc.Identifiers.Select(item => item.Kind));
        Assert.Equal(Convert.ToHexString(SHA1.HashData(unitKey)), result.Manifest.Disc.Identifiers[0].Value);
        Assert.Equal(
            TheDiscDb.Core.DiscHash.DiscFingerprint.Calculate(
                files.Select(file => new TheDiscDb.Core.DiscHash.DiscFingerprintFile(file.Path, file.Size))),
            result.Manifest.Disc.Identifiers[1].Value);
        Assert.Equal(0, files[0].ReadCount);
    }

    [Fact]
    public async Task GenerateAsync_KeepsSuppliedDiscIdAndReportsUnreadableKeyFileAsInfo()
    {
        var supplied = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(
                [RecordingFile.Payload("BDMV/STREAM/00000.m2ts", 1), RecordingFile.Payload("AACS/Unit_Key_RO.inf", 4)],
                "aacs-disc-id",
                new string('A', 40)),
            TestContext.Current.CancellationToken);
        var unreadable = await new OpticalDiscManifestGenerator().GenerateAsync(
            new ManifestGenerationRequest
            {
                Files = [RecordingFile.Payload("BDMV/STREAM/00000.m2ts", 1), RecordingFile.Payload("AACS/Unit_Key_RO.inf", 4)],
                ProducerName = "test",
                ProducerVersion = "1",
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(new string('A', 40), Assert.Single(supplied.Manifest.Disc.Identifiers, item => item.Kind == "aacs-disc-id").Value);
        Assert.DoesNotContain(supplied.Diagnostics, item => item.Code == "ODM_DISC_IDENTIFIER_UNAVAILABLE");
        Assert.True(unreadable.Validation.IsValid, string.Join(Environment.NewLine, unreadable.Validation.Errors));
        Assert.DoesNotContain(unreadable.Manifest.Disc.Identifiers, item => item.Kind == "aacs-disc-id");
        Assert.Contains(
            unreadable.Diagnostics,
            item => item.Code == "ODM_DISC_IDENTIFIER_UNAVAILABLE" && item.Severity == "info");
    }

    [Fact]
    public async Task GenerateAsync_Dvd_ComputesDvdDiscIdFromIfos()
    {
        var root = Path.Combine(fixturesPath, "DVD-A");
        var ifos = Directory.GetFiles(root, "*.IFO").OrderBy(path => path, StringComparer.Ordinal).ToArray();
        var files = ifos.Select(path => RecordingFile.FromDisk($"VIDEO_TS/{Path.GetFileName(path)}", path)).ToArray();

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            new ManifestGenerationRequest { Files = files, ProducerName = "test", ProducerVersion = "1" },
            TestContext.Current.CancellationToken);

        var vtsIfos = ifos
            .Where(path => !Path.GetFileName(path).Equals("VIDEO_TS.IFO", StringComparison.OrdinalIgnoreCase))
            .Select(File.ReadAllBytes)
            .ToArray<byte[]?>();
        string expected = TheDiscDb.Core.DiscHash.DvdDiscId.Compute(
            File.ReadAllBytes(Path.Combine(root, "VIDEO_TS.IFO")),
            vtsIfos);
        Assert.Equal(expected, Assert.Single(result.Manifest.Disc.Identifiers, item => item.Kind == "dvd-disc-id").Value);
    }

    [Theory]
    [InlineData("AACS/Unit_Key_RO.inf")]
    [InlineData("BDMV/index.bdmv")]
    [InlineData("BDMV/STREAM/placeholder.txt")]
    [InlineData(@"bdmv\stream\nested\00001.m2ts")]
    public async Task GenerateAsync_DvdWithBluRayFolders_FallsBackToVideoTs(string extraPath)
    {
        var root = Path.Combine(fixturesPath, "DVD-A");
        var dvdFiles = Directory.GetFiles(root, "*.IFO")
            .Select(path => RecordingFile.FromDisk($"VIDEO_TS/{Path.GetFileName(path)}", path))
            .ToArray();
        var extraFile = RecordingFile.Payload(extraPath, 100);
        var generator = new OpticalDiscManifestGenerator();
        var baseline = await generator.GenerateAsync(
            new ManifestGenerationRequest { Files = dvdFiles, ProducerName = "test", ProducerVersion = "1" },
            TestContext.Current.CancellationToken);

        var result = await generator.GenerateAsync(
            new ManifestGenerationRequest
            {
                Files = dvdFiles.Append(extraFile).ToArray(),
                ProducerName = "test",
                ProducerVersion = "1",
            },
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal("dvd", result.Manifest.Disc.Format);
        Assert.Equal(baseline.Manifest.Disc.Titles!.Count, result.Manifest.Disc.Titles!.Count);
        foreach (string kind in new[] { "dvd-disc-id", "thediscdb-content-hash" })
        {
            Assert.Equal(
                Assert.Single(baseline.Manifest.Disc.Identifiers, item => item.Kind == kind).Value,
                Assert.Single(result.Manifest.Disc.Identifiers, item => item.Kind == kind).Value);
        }
        Assert.Contains(result.Manifest.Disc.Files, file => file.Path == extraPath.Replace('\\', '/'));
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "ODM_FORMAT_UNKNOWN");
        Assert.Equal(0, extraFile.ReadCount);
    }

    [Fact]
    public async Task GenerateAsync_Dvd_JoinsLogicalTitlesAndChapterTiming()
    {
        var root = Path.Combine(fixturesPath, "DVD-A");
        var files = Directory.GetFiles(root, "*.IFO")
            .Select(path => RecordingFile.FromDisk(
                $"VIDEO_TS/{Path.GetFileName(path)}",
                path))
            .Append(RecordingFile.Payload("VIDEO_TS/VTS_01_1.VOB", 1_000_000))
            .ToArray();
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('C', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Equal("dvd", result.Manifest.Disc.Format);
        Assert.DoesNotContain(
            result.Diagnostics,
            item => item.Code == "ODM_DVD_PARTIAL");

        var titles = Assert.IsAssignableFrom<IReadOnlyList<ManifestTitle>>(result.Manifest.Disc.Titles);
        Assert.Equal(23, titles.Count);
        var mainTitle = titles[0];
        Assert.Equal(1, mainTitle.Source.Title);
        Assert.Equal(1, mainTitle.Source.TitleSet);
        Assert.Equal(1, mainTitle.Source.TitleSetTitle);
        Assert.Equal(35, mainTitle.Chapters!.Count);
        Assert.Equal(0, mainTitle.Chapters[0].StartSeconds);
        Assert.True(mainTitle.Chapters[0].DurationSeconds > 0);
        Assert.True(mainTitle.DurationSeconds > 0);
        Assert.Equal(4_459_864_064L, mainTitle.SizeBytes);
        Assert.Equal(0, files.Single(file => file.Path.EndsWith(".VOB", StringComparison.OrdinalIgnoreCase)).ReadCount);
    }

    [Fact]
    public async Task GenerateAsync_DvdSequentialTitles_SumAuthoredCellSectorsToMakeMkvTitleSizes()
    {
        // MakeMKV TINFO:11 sizes from the associated multi-title DVD fixture baseline.
        long[] expected =
        [
            4_774_885_376, 141_600_768, 86_566_912, 78_424_064, 29_485_056, 42_805_248,
            378_882_048, 209_395_712, 198_991_872, 351_432_704, 185_497_600, 271_239_168,
            454_447_104, 1_671_004_160, 48_924_672, 11_198_464, 37_392_384,
        ];
        var files = CreateDvdIfoFiles("DVD-B");

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('E', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var titles = result.Manifest.Disc.Titles!;
        Assert.Equal(expected, titles.Select(title => title.SizeBytes ?? -1).ToArray());
        Assert.All(files.Where(file => file.Path.EndsWith(".VOB", StringComparison.OrdinalIgnoreCase)), file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_Dvd_SizesSequentialMainFeatureAndMultiPgcFirstPlayedChain()
    {
        var files = CreateDvdIfoFiles("DVD-D");

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('F', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var titles = result.Manifest.Disc.Titles!;
        Assert.Equal(4, titles.Count);

        var main = titles[0];
        Assert.Equal(2, main.Source.TitleSet);
        Assert.Equal(37, main.Chapters!.Count);
        Assert.Equal(8342.527528, main.DurationSeconds);
        // Exactly MakeMKV's title size and every sector of VTS_02_1..8.VOB (all 59 cells).
        Assert.Equal(7_932_198_912L, main.SizeBytes);

        // VTS_V_ATR 0x4E 0x80: NTSC 16:9 with line-21 CC field 1 (MakeMKV: 16:9 + CC608 track).
        var video = Assert.Single(main.Streams!, stream => stream.Type == "video");
        Assert.Equal("720x480", video.Resolution);
        Assert.Equal("16:9", video.AspectRatio);
        Assert.Equal("video", video.Category);
        Assert.Equal(29.97, video.FrameRate);
        Assert.Equal([1], video.Line21ClosedCaptionFields);
        Assert.All(main.Streams!.Where(stream => stream.Type == "subtitle"), stream => Assert.Equal("RLE", stream.Codec));
        Assert.Contains("\"line21ClosedCaptionFields\":[1]", System.Text.RegularExpressions.Regex.Replace(System.Text.Encoding.UTF8.GetString(result.Json), @"\s", string.Empty));

        // Titles 5 and VTS 3's second title declare no whole seconds and are omitted. The other
        // multi-PGC titles are their first chain declaring whole seconds; VTS 4 and VTS 5 are the
        // Fox logo chains MakeMKV lists on Die Hard (1988) and Bedazzled (2000) as 0:00:07 /
        // 7,921,664 bytes and 0:00:17 / 7,118,848 bytes, one chapter each.
        Assert.All(titles.Skip(1), title => Assert.NotNull(title.DurationSeconds));
        var logo = titles.Single(title => title.Source.TitleSet == 4);
        Assert.Equal(7_921_664L, logo.SizeBytes);
        Assert.Single(logo.Chapters!);
        var trailer = titles.Single(title => title.Source.TitleSet == 5);
        Assert.Equal(7_118_848L, trailer.SizeBytes);
        Assert.Equal(17, Math.Floor(trailer.DurationSeconds!.Value));
        Assert.Single(trailer.Chapters!);
        Assert.All(files.Where(file => file.Path.EndsWith(".VOB", StringComparison.OrdinalIgnoreCase)), file => Assert.Equal(0, file.ReadCount));
    }

    [Fact]
    public async Task GenerateAsync_Dvd_EmitsCellSegmentsThatReproduceMakeMkvLengthsAndSegmentMaps()
    {
        // MakeMKV 1.x TINFO:9 lengths and TINFO:26 segment maps for the same DVD-B disc
        // (Reservoir Dogs 2002 SE disc 1). MakeMKV sums whole cell seconds, so the 23-cell
        // feature reads 1:38:50 although its frame-accurate playback time is 1:38:59.
        (string Length, string SegmentMap)[] expected =
        [
            ("1:38:50", "1-23"), ("0:04:39", "1,2"), ("0:02:57", "1,2"), ("0:02:31", "1,2"),
            ("0:00:58", "1,2"), ("0:01:20", "1,2"), ("0:12:25", "1,2,3,4,5,6,7,8,9,10"),
            ("0:06:54", "1"), ("0:06:49", "1"), ("0:11:16", "1"), ("0:06:08", "1"),
            ("0:09:07", "1"), ("0:14:45", "1"), ("0:54:59", "1,2,3,4,5,6"), ("0:01:34", "1"),
            ("0:00:11", "1"), ("0:00:36", "1,2"),
        ];
        var files = CreateDvdIfoFiles("DVD-B");

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('E', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title =>
            {
                var segments = title.Segments!;
                Assert.All(segments, segment => Assert.Matches(@"^\d+\.\d+$", segment.Clip));
                Assert.Equal(title.DurationSeconds!.Value, segments.Sum(segment => segment.DurationSeconds!.Value), 3);
                var wholeSeconds = TimeSpan.FromSeconds(segments.Sum(segment => Math.Floor(segment.DurationSeconds!.Value)));
                return (wholeSeconds.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture), GroupCellsByVob(segments));
            })
            .ToArray();
        Assert.Equal(expected, actual);

        static string GroupCellsByVob(IReadOnlyList<ManifestSegment> segments)
        {
            var ranges = new List<string>();
            int start = 1;
            for (int number = 2; number <= segments.Count + 1; number++)
            {
                if (number > segments.Count
                    || segments[number - 1].Clip.Split('.')[0] != segments[start - 1].Clip.Split('.')[0])
                {
                    ranges.Add(start == number - 1 ? $"{start}" : $"{start}-{number - 1}");
                    start = number;
                }
            }

            return string.Join(",", ranges);
        }
    }

    [Fact]
    public async Task GenerateAsync_Dvd_SkipsCellsPlaybackNeverReachesLikeMakeMkv()
    {
        // DVD-E is United 93 (2006). MakeMKV 1.18.3 logged "Cells 1-2 were removed from title
        // start" and "Cells 26-26 were removed from title end" for title 1, trimmed titles 2-6 the
        // same way, and did not list titles 7 and 8, whose PGCs have no valid program map. These
        // are its TINFO:9 lengths, TINFO:11 sizes, TINFO:8 chapter counts (absent, so 0, for
        // title 3) and TINFO:26 segment maps.
        (int Title, string Length, long Size, int Chapters, string SegmentMap)[] expected =
        [
            (1, "1:50:42", 5815142400, 20, "3,4,5-25"),
            (2, "0:02:14", 82825216, 1, "1"),
            (3, "0:59:48", 2164613120, 0, "3,4,5"),
            (4, "0:00:23", 17776640, 1, "1"),
            (5, "0:00:13", 12242944, 1, "1"),
            (6, "0:00:13", 13604864, 1, "1"),
        ];
        var files = CreateDvdIfoFiles("DVD-E");

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('E', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title =>
            {
                var segments = title.Segments!;
                var wholeSeconds = TimeSpan.FromSeconds(segments.Sum(segment => Math.Floor(segment.DurationSeconds!.Value)));
                return (
                    title.Source.Title!.Value,
                    wholeSeconds.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture),
                    title.SizeBytes!.Value,
                    title.Chapters?.Count ?? 0,
                    GroupCellsByVob(segments));
            })
            .ToArray();
        Assert.Equal(expected, actual);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Code == "ODM_DVD_TIMING_PARTIAL");
        Assert.Equal(2, result.Diagnostics.Count(diagnostic => diagnostic.Code == "ODM_DVD_TITLE_SKIPPED"));
    }

    [Fact]
    public async Task GenerateAsync_Dvd_SkipsZeroLengthFakeTitlesLikeMakeMkv()
    {
        // DVD-F is Avatar (2009). MakeMKV 1.18.3 logged "Title #N declared length is 0:00:00 ...
        // assuming fake title" and listed only titles 1, 5, 10 and 11; titles 2-4 and 6-9 are
        // built from 0.52 s cells. These are its TINFO:9 lengths, TINFO:11 sizes, TINFO:8 chapter
        // counts and TINFO:26 segment maps.
        (int Title, string Length, long Size, int Chapters, string SegmentMap)[] expected =
        [
            (1, "2:34:40", 7034075136, 36, "1-21,22-46,47"),
            (5, "0:00:27", 22016000, 2, "1,2"),
            (10, "0:00:41", 40779776, 2, "1,2"),
            (11, "0:00:42", 20209664, 7, "1,2,3,4,5,6,7"),
        ];
        var files = CreateDvdIfoFiles("DVD-F");

        var result = await new OpticalDiscManifestGenerator().GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('F', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        var actual = result.Manifest.Disc.Titles!
            .Select(title =>
            {
                var segments = title.Segments!;
                var wholeSeconds = TimeSpan.FromSeconds(segments.Sum(segment => Math.Floor(segment.DurationSeconds!.Value)));
                return (
                    title.Source.Title!.Value,
                    wholeSeconds.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture),
                    title.SizeBytes!.Value,
                    title.Chapters?.Count ?? 0,
                    GroupCellsByVob(segments));
            })
            .ToArray();
        Assert.Equal(expected, actual);
        Assert.Equal(7, result.Diagnostics.Count(diagnostic => diagnostic.Code == "ODM_DVD_TITLE_SKIPPED"));
    }

    private static string GroupCellsByVob(IReadOnlyList<ManifestSegment> segments)
    {
        var ranges = new List<string>();
        int start = 0;
        for (int index = 0; index <= segments.Count; index++)
        {
            if (index == segments.Count
                || (index > start && segments[index].Clip.Split('.')[0] != segments[start].Clip.Split('.')[0]))
            {
                int first = segments[start].Cell!.Value;
                int last = segments[index - 1].Cell!.Value;
                ranges.Add(first == last ? $"{first}" : $"{first}-{last}");
                start = index;
            }
        }

        return string.Join(",", ranges);
    }

    private RecordingFile[] CreateDvdIfoFiles(string fixture)
        => Directory.GetFiles(Path.Combine(fixturesPath, fixture), "*.IFO")
            .Select(path => RecordingFile.FromDisk($"VIDEO_TS/{Path.GetFileName(path)}", path))
            .Append(RecordingFile.Payload("VIDEO_TS/VTS_01_1.VOB", 1_000_000))
            .ToArray();

    [Fact]
    public async Task GenerateAsync_DvdMissingTitleSet_DoesNotClaimCompleteTitles()
    {
        var root = Path.Combine(fixturesPath, "DVD-A");
        var files = Directory.GetFiles(root, "*.IFO")
            .Where(path => !path.EndsWith("VTS_02_0.IFO", StringComparison.OrdinalIgnoreCase))
            .Select(path => RecordingFile.FromDisk(
                $"VIDEO_TS/{Path.GetFileName(path)}",
                path))
            .ToArray();
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest(files, "dvd-disc-id", new string('D', 32)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid, string.Join(Environment.NewLine, result.Validation.Errors));
        Assert.Contains(result.Diagnostics, item => item.Code == "ODM_DVD_PARTIAL");
    }

    [Fact]
    public void CreateBluRayChapters_OnlyEmitsEntryMarksAsChapters()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(
            outTime: 200_000,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.LinkMarkType, 20_000, 0),
                (2, MplsPlaylistMark.EntryMarkType, 100_000, 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00000.mpls");

        Assert.Equal(2, chapters.Count);
        Assert.Equal(0, chapters[0].StartSeconds);
        Assert.Equal(2.222222, chapters[1].StartSeconds);
    }

    [Theory]
    [InlineData(1_876)] // One-frame terminal marks from short titles.
    [InlineData(11_261)] // Measured terminal-mark offset.
    [InlineData(11_262)] // Measured terminal-mark offset.
    [InlineData(15_014)] // Measured terminal-mark offset.
    [InlineData(22_523)] // Production comparison: 0.500511 seconds.
    [InlineData(36_036)] // Production comparison: 0.8008 seconds.
    [InlineData(43_168)] // Production comparisons: 0.959289 seconds.
    [InlineData(45_045)] // Production comparison: 1.001 seconds, inclusive upper bound.
    public void CreateBluRayChapters_ExcludesFinalEntryMarkAtKnownTerminalSentinelTicks(long ticksFromEnd)
    {
        var diagnostics = new List<ManifestDiagnostic>();
        const long TotalDurationTicks = 200_000;
        long finalMarkStart = TotalDurationTicks - ticksFromEnd;
        var playlist = CreateSyntheticPlaylist(
            outTime: TotalDurationTicks,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, (uint)finalMarkStart, 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00000.mpls");

        var chapter = Assert.Single(chapters);
        Assert.Equal(0, chapter.StartSeconds);
        Assert.Contains(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED" && item.Severity == "info");
        Assert.Contains(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_FINAL_MARK"
                && item.Message.Contains($"distance from end {ticksFromEnd} ticks", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)] // A mark exactly at playlist end is not strictly before end.
    [InlineData(45_046)] // Just above the production-evidenced 1.001-second band.
    [InlineData(90_000)] // A clearly legitimate final chapter, 2 seconds from end.
    public void CreateBluRayChapters_DoesNotExcludeLegitimateFinalChapterOutsideSentinelTolerance(
        long ticksFromEnd)
    {
        var diagnostics = new List<ManifestDiagnostic>();
        const long TotalDurationTicks = 200_000;
        long finalMarkStart = TotalDurationTicks - ticksFromEnd;
        var playlist = CreateSyntheticPlaylist(
            outTime: TotalDurationTicks,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, (uint)finalMarkStart, 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00000.mpls");

        Assert.Equal(2, chapters.Count);
        Assert.Equal(Math.Round(finalMarkStart / 45_000d, 6), chapters[1].StartSeconds);
        Assert.DoesNotContain(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Theory]
    [InlineData(false)] // All authored marks reference PlayItem 0.
    [InlineData(true)] // The same chapter cadence crosses PlayItems 0, 1 and 2.
    public void CreateBluRayChapters_PreservesAuthoredFinalChapterAtOnePointZeroZeroOneSecondsFromEnd(
        bool marksSpanPlayItems)
    {
        var diagnostics = new List<ManifestDiagnostic>();
        MplsPlaylist playlist = marksSpanPlayItems
            ? CreateSyntheticPlaylist(
                [45_045, 45_045, 45_045],
                [
                    (0, MplsPlaylistMark.EntryMarkType, 0, 0u, 45_000u),
                    (1, MplsPlaylistMark.EntryMarkType, 1, 0u, 45_000u),
                    (2, MplsPlaylistMark.EntryMarkType, 2, 0u, 45_000u),
                ])
            : CreateSyntheticPlaylist(
                135_135,
                [
                    (0, MplsPlaylistMark.EntryMarkType, 0u, 45_000u),
                    (1, MplsPlaylistMark.EntryMarkType, 45_045u, 45_000u),
                    (2, MplsPlaylistMark.EntryMarkType, 90_090u, 45_000u),
                ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00120.mpls");

        Assert.Equal(3, chapters.Count);
        Assert.Equal(2.002, chapters[2].StartSeconds);
        Assert.Contains(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_REPEATED_INTERVAL_PRESERVED");
        Assert.DoesNotContain(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Fact]
    public async Task GenerateAsync_ShortPlaylist_PreservesLegitimateSecondChapter()
    {
        var playlist = RecordingFile.FromDisk(
            "BDMV/PLAYLIST/00050.mpls",
            Path.Combine(fixturesPath, "MPLS", "BD-B", "00050.mpls"));
        var generator = new OpticalDiscManifestGenerator();

        var result = await generator.GenerateAsync(
            CreateRequest([playlist], "aacs-disc-id", new string('2', 40)),
            TestContext.Current.CancellationToken);

        Assert.True(result.Validation.IsValid);
        var title = Assert.Single(result.Manifest.Disc.Titles!);
        Assert.Equal(2, title.Chapters!.Count);
        Assert.Equal([0d, 0.0834], title.Chapters.Select(chapter => chapter.StartSeconds));
        Assert.DoesNotContain(
            result.Diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
        Assert.Equal(1, playlist.ReadCount);
    }

    [Fact]
    public void CreateBluRayChapters_OnlyChecksSentinelToleranceAgainstTheFinalMark()
    {
        // A non-final mark within the sentinel tolerance band must not be excluded
        // when the actual final mark is outside that band.
        var diagnostics = new List<ManifestDiagnostic>();
        const long TotalDurationTicks = 200_000;
        const long CoincidentalSentinelLikeStart = TotalDurationTicks - 11_261;
        var playlist = CreateSyntheticPlaylist(
            outTime: TotalDurationTicks,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, (uint)CoincidentalSentinelLikeStart, 45_000),
                (2, MplsPlaylistMark.EntryMarkType, (uint)(TotalDurationTicks - 45_046), 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00000.mpls");

        Assert.Equal(3, chapters.Count);
        Assert.DoesNotContain(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(1_876, true)]
    [InlineData(11_261, true)]
    [InlineData(11_262, true)]
    [InlineData(15_014, true)]
    [InlineData(22_500, true)]
    [InlineData(22_501, true)]
    [InlineData(45_045, true)]
    [InlineData(45_046, false)]
    public void IsTerminalChapterSentinel_MatchesProductionEvidenceBasedToleranceBand(
        long ticksFromEnd, bool expected)
    {
        Assert.Equal(expected, BluRayChapterMapper.IsTerminalChapterSentinel(ticksFromEnd));
    }

    [Theory]
    [InlineData(3_753, 15_014)] // Short two-item playlist shape.
    [InlineData(44_999, 60_000)] // Final mark just under one second in.
    public void CreateBluRayChapters_PreservesFinalMarkWithLessThanOneSecondOfPrecedingContent(
        long finalMarkStart, long totalDurationTicks)
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(
            outTime: totalDurationTicks,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, (uint)finalMarkStart, 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00050.mpls");

        Assert.Equal(2, chapters.Count);
        Assert.Equal(Math.Round(finalMarkStart / 45_000d, 6), chapters[1].StartSeconds);
        Assert.DoesNotContain(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Fact]
    public void CreateBluRayChapters_KnivesOutFiveSecondClip_ExcludesOneFrameFinalMark()
    {
        // Knives Out 1080p 00002.mpls: 227,101-tick playlist, final entry mark at 225,225
        // (1,876 ticks / one frame before end). MakeMKV reports one chapter.
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(
            outTime: 227_101,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, 225_225, 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00002.mpls");

        Assert.Single(chapters);
        Assert.Contains(diagnostics, item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Fact]
    public void CreateBluRayChapters_ExcludesProductionObservedOneSecondTerminalMark()
    {
        // Multiple production episode discs have a final entry mark 43,168 ticks
        // (0.959289 seconds) before playlist end; MakeMKV omits that terminal chapter.
        const long TotalDurationTicks = 90_000_000;
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(
            outTime: TotalDurationTicks,
            marks:
            [
                (0, MplsPlaylistMark.EntryMarkType, 0, 45_000),
                (1, MplsPlaylistMark.EntryMarkType, (uint)(TotalDurationTicks - 43_168), 45_000),
            ]);

        var chapters = BluRayChapterMapper.CreateBluRayChapters(
            playlist, diagnostics, "BDMV/PLAYLIST/00007.mpls");

        Assert.Single(chapters);
        Assert.Contains(
            diagnostics,
            item => item.Code == "ODM_BD_CHAPTER_TERMINAL_SENTINEL_EXCLUDED");
    }

    [Fact]
    public void CreateStereoscopicView_ReturnsNullWhenNoRelationshipIsDeclared()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []);

        var view = BluRayTitleMapper.CreateStereoscopicView(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        Assert.Null(view);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CreateStereoscopicView_MapsBaseAndDependentViewEvidence()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []) with
        {
            StereoVideoRelationships = [CreateMvcStereoRelationship()],
        };

        var view = BluRayTitleMapper.CreateStereoscopicView(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        Assert.NotNull(view);
        Assert.Equal("3d-dependent-view", view!.RelationshipType);
        Assert.Equal("00300", view.BaseClipId);
        Assert.Equal("00301", view.DependentClipId);
        Assert.True(view.IsSsVideoSubPath);
        Assert.NotNull(view.DependentStream);
        Assert.Equal(0x1012, view.DependentStream!.Pid);
        Assert.Equal(0x20, view.DependentStream.CodingTypeCode);
        Assert.Equal("MVC Video", view.DependentStream.Codec);
        Assert.Equal(6, view.DependentStream.FormatCode);
        Assert.Equal(1, view.DependentStream.RateCode);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void CreateStereoscopicView_EmitsDiagnosticWhenMultipleRelationshipsAreDeclared()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var relationship = CreateMvcStereoRelationship();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []) with
        {
            StereoVideoRelationships = [relationship, relationship],
        };

        var view = BluRayTitleMapper.CreateStereoscopicView(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        Assert.NotNull(view);
        Assert.Contains(diagnostics, item => item.Code == "ODM_BD_3D_MULTIPLE_RELATIONSHIPS");
    }

    [Fact]
    public void AddUnsupportedExtensionDiagnostics_DoesNothingWhenNoExtensionDataIsPresent()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []);

        BluRayTitleMapper.AddUnsupportedExtensionDiagnostics(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AddUnsupportedExtensionDiagnostics_DoesNotEmitDiagnosticsForSupportedEntries()
    {
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []) with
        {
            ExtensionData = new MplsExtensionData
            {
                Length = 20,
                DataBlockStartAddress = 4,
                Entries =
                [
                    new MplsExtensionDataEntry
                    {
                        Index = 0,
                        TypeIdentifier = 2,
                        VersionIdentifier = 1,
                        RelativeStartAddress = 0,
                        Length = 10,
                        Name = "STN SS extension",
                        IsSupported = true,
                        OverlapsAnotherEntry = false,
                        IsRawDataTruncated = false,
                    },
                ],
            },
        };

        BluRayTitleMapper.AddUnsupportedExtensionDiagnostics(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AddUnsupportedExtensionDiagnostics_EmitsTruthfulDiagnosticForUnsupportedType3Point5()
    {
        // Parser commit 961ffd6 preserves entries it does not interpret (for example,
        // an unsupported 3.5 extension type) rather than guessing its semantics. The mapper
        // must surface this honestly and must never infer meaning for it.
        var diagnostics = new List<ManifestDiagnostic>();
        var playlist = CreateSyntheticPlaylist(outTime: 1_000, marks: []) with
        {
            ExtensionData = new MplsExtensionData
            {
                Length = 20,
                DataBlockStartAddress = 4,
                Entries =
                [
                    new MplsExtensionDataEntry
                    {
                        Index = 0,
                        TypeIdentifier = 3,
                        VersionIdentifier = 5,
                        RelativeStartAddress = 0,
                        Length = 10,
                        Name = null,
                        IsSupported = false,
                        OverlapsAnotherEntry = false,
                        RawDataHex = "0102030405",
                        IsRawDataTruncated = false,
                    },
                ],
            },
        };

        BluRayTitleMapper.AddUnsupportedExtensionDiagnostics(
            playlist, diagnostics, "BDMV/PLAYLIST/00800.mpls");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("ODM_BD_EXTENSION_UNSUPPORTED", diagnostic.Code);
        Assert.Equal("info", diagnostic.Severity);
        Assert.Contains("3.5", diagnostic.Message);
    }

    private static MplsStereoVideoRelationship CreateMvcStereoRelationship()
        => new()
        {
            RelationshipType = MplsStereoVideoRelationship.ThreeDimensionalDependentView,
            BasePlayItemIndex = 0,
            BaseClipId = "00300",
            BaseCodecId = "M2TS",
            BaseStcId = 0,
            DependentSubPathIndex = 0,
            DependentSubPathType = 8,
            DependentSubPlayItemIndex = 0,
            DependentClipId = "00301",
            DependentCodecId = "M2TS",
            DependentStcId = 1,
            SyncPlayItemId = 0,
            SyncPresentationTimestamp = 524_280,
            IsSsVideoSubPath = true,
            DependentViewStream = new MplsStereoVideoStream
            {
                PlayItemIndex = 0,
                VideoStreamIndex = 0,
                StreamTypeCode = 2,
                Pid = 0x1012,
                CodingTypeCode = 0x20,
                CodingType = "MVC Video",
                FormatCode = 6,
                RateCode = 1,
                RawAttributesHex = "20",
            },
        };

    private static MplsPlaylist CreateSyntheticPlaylist(
        long outTime,
        IReadOnlyList<(int Index, int MarkType, uint Time, uint Duration)> marks)
        => CreateSyntheticPlaylist(
            [outTime],
            marks.Select(mark => (mark.Index, mark.MarkType, PlayItemReference: 0, mark.Time, mark.Duration)).ToArray());

    private static MplsPlaylist CreateSyntheticPlaylist(
        IReadOnlyList<long> playItemDurations,
        IReadOnlyList<(int Index, int MarkType, int PlayItemReference, uint Time, uint Duration)> marks)
    {
        var streamTable = new MplsStreamTable
        {
            VideoStreams = [],
            AudioStreams = [],
            PresentationGraphicsStreams = [],
            InteractiveGraphicsStreams = [],
            SecondaryAudioStreams = [],
            SecondaryVideoStreams = [],
        };
        var playItems = playItemDurations
            .Select((duration, index) => new MplsPlayItem
            {
                Index = index,
                ClipId = index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture),
                CodecId = "M2TS",
                ConnectionCondition = 1,
                IsMultiAngle = false,
                StcId = 0,
                InTime = 0,
                OutTime = (uint)duration,
                RandomAccessFlag = true,
                StillMode = 0,
                Clips =
                [
                    new MplsClipReference
                    {
                        ClipId = index.ToString("D5", System.Globalization.CultureInfo.InvariantCulture),
                        CodecId = "M2TS",
                        StcId = 0,
                    },
                ],
                StreamTable = streamTable,
            })
            .ToArray();
        var playlistMarks = marks
            .Select(mark => new MplsPlaylistMark
            {
                Index = mark.Index,
                MarkType = mark.MarkType,
                PlayItemReference = mark.PlayItemReference,
                Time = mark.Time,
                EntryElementaryStreamPid = 0,
                Duration = mark.Duration,
            })
            .ToArray();

        return new MplsPlaylist
        {
            Identifier = "MPLS",
            Version = "0200",
            PlaylistStartAddress = 0,
            PlaylistMarkStartAddress = 0,
            ExtensionDataStartAddress = 0,
            AppInfo = new MplsAppInfo
            {
                Length = 0,
                PlaybackTypeCode = 1,
                PlaybackType = "sequential",
                RandomAccessFlag = false,
                AudioMixFlag = false,
                LosslessBypassFlag = false,
                MvcBaseViewRFlag = false,
            },
            PlayItems = playItems,
            SubPaths = [],
            Marks = playlistMarks,
            ExtensionData = null,
            ExtensionSubPaths = [],
            StereoVideoRelationships = [],
        };
    }

    private ManifestGenerationRequest CreateRequest(
        IReadOnlyList<RecordingFile> files,
        string identifierKind,
        string identifier)
        => new()
        {
            Files = files,
            ProducerName = "test",
            ProducerVersion = "1.0.0",
            Identifiers =
            [
                new ManifestIdentifier
                {
                    Kind = identifierKind,
                    Value = identifier,
                },
            ],
        };

    private IReadOnlyList<RecordingFile> CreateBluRayFiles(string discName)
    {
        var files = new List<RecordingFile>();
        AddDirectory(files, Path.Combine(fixturesPath, "BDMV", discName), "BDMV");
        AddDirectory(files, Path.Combine(fixturesPath, "MPLS", discName), "BDMV/PLAYLIST");
        AddDirectory(files, Path.Combine(fixturesPath, "CLPI", discName), "BDMV/CLIPINF");
        files.Add(RecordingFile.Payload("BDMV/STREAM/00000.m2ts", 1_000_000));
        return files;
    }

    private static void AddDirectory(
        ICollection<RecordingFile> destination,
        string directory,
        string manifestDirectory)
    {
        foreach (var path in Directory.GetFiles(directory).OrderBy(path => path, StringComparer.Ordinal))
        {
            destination.Add(RecordingFile.FromDisk(
                $"{manifestDirectory}/{Path.GetFileName(path)}",
                path));
        }
    }

    private sealed class RecordingFile : IManifestDiscFile
    {
        private readonly string? sourcePath;
        private readonly byte[]? content;

        private RecordingFile(string path, long size, string? sourcePath, byte[]? content = null)
        {
            Path = path;
            Size = size;
            this.sourcePath = sourcePath;
            this.content = content;
        }

        public string Path { get; }

        public long Size { get; }

        public int ReadCount { get; private set; }

        public static RecordingFile FromDisk(string path, string sourcePath)
            => new(path, new FileInfo(sourcePath).Length, sourcePath);

        public static RecordingFile Payload(string path, long size)
            => new(path, size, null);

        public static RecordingFile FromBytes(string path, byte[] content)
            => new(path, content.LongLength, null, content);

        public async ValueTask<byte[]> ReadBytesAsync(
            long maxAllowedSize,
            CancellationToken cancellationToken = default)
        {
            ReadCount++;
            if (content is not null)
            {
                return content;
            }

            if (sourcePath is null)
            {
                throw new InvalidOperationException($"Payload file was read: {Path}");
            }

            if (Size > maxAllowedSize)
            {
                throw new IOException($"{Path} exceeds the read limit.");
            }

            return await File.ReadAllBytesAsync(sourcePath, cancellationToken);
        }
    }
}

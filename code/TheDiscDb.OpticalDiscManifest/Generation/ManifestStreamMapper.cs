using TheDiscDb.OpticalDiscManifest.Models;
using TheDiscDb.OpticalDiscParsers.Bdmv.Models;

namespace TheDiscDb.OpticalDiscManifest.Generation;

internal static class ManifestStreamMapper
{
    internal static IReadOnlyList<ManifestStream> CreateBluRayStreams(
        MplsPlaylist playlist,
        IReadOnlyDictionary<string, ClpiFile> clpiByClip)
    {
        var candidates = new List<MplsStream>();
        foreach (var item in playlist.PlayItems.OrderBy(item => item.Index))
        {
            candidates.AddRange(item.StreamTable.VideoStreams);
            candidates.AddRange(item.StreamTable.AudioStreams);
            candidates.AddRange(item.StreamTable.PresentationGraphicsStreams);
            candidates.AddRange(item.StreamTable.InteractiveGraphicsStreams);
            candidates.AddRange(item.StreamTable.SecondaryAudioStreams);
            candidates.AddRange(item.StreamTable.SecondaryVideoStreams);
        }

        var streams = new List<ManifestStream>();
        foreach (var stream in candidates
            .DistinctBy(item => (item.Category, item.Pid, item.CodingTypeCode, item.LanguageCode)))
        {
            var clpi = FindClpiStream(playlist, clpiByClip, stream.Pid);
            streams.Add(ProjectStream(
                stream.Category,
                stream.Pid,
                clpi?.CodingType ?? stream.CodingType,
                clpi?.CodingTypeCode ?? stream.CodingTypeCode,
                clpi?.FormatCode ?? stream.FormatCode,
                clpi?.RateCode ?? stream.RateCode,
                clpi?.LanguageCode ?? stream.LanguageCode,
                clpi));
        }

        return streams;
    }

    private static ClpiProgramStream? FindClpiStream(
        MplsPlaylist playlist,
        IReadOnlyDictionary<string, ClpiFile> clpiByClip,
        ushort? pid)
    {
        if (pid is null)
        {
            return null;
        }

        foreach (var clipId in playlist.PlayItems
            .SelectMany(item => item.Clips.Count > 0
                ? item.Clips.Select(clip => clip.ClipId)
                : new[] { item.ClipId })
            .Distinct(StringComparer.Ordinal))
        {
            if (clpiByClip.TryGetValue(clipId, out var clpi))
            {
                var stream = clpi.Programs
                    .SelectMany(program => program.Streams)
                    .FirstOrDefault(item => item.Pid == pid);
                if (stream is not null)
                {
                    return stream;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Maps CLPI stream evidence (ProgramInfo streams plus any ExtensionData streams,
    /// such as the MVC dependent-view stream declared for 3D dependent clips) into
    /// deterministic <see cref="ManifestStream"/> records for a standalone clip
    /// candidate. This is CLPI-only evidence: it does not cross-reference any MPLS
    /// playlist stream table.
    /// </summary>
    internal static IReadOnlyList<ManifestStream> CreateClpiStreams(ClpiFile clpi)
    {
        var candidates = clpi.Programs.SelectMany(program => program.Streams)
            .Concat(clpi.ExtensionStreams);

        var streams = new List<ManifestStream>();
        foreach (var stream in candidates
            .DistinctBy(item => (item.Category, item.Pid, item.CodingTypeCode, item.LanguageCode)))
        {
            streams.Add(ProjectStream(
                stream.Category,
                stream.Pid,
                stream.CodingType,
                stream.CodingTypeCode,
                stream.FormatCode,
                stream.RateCode,
                stream.LanguageCode,
                stream));
        }

        return streams;
    }

    private static ManifestStream ProjectStream(
        string category,
        int? pid,
        string codec,
        int? codingTypeCode,
        int? formatCode,
        int? rateCode,
        string? language,
        ClpiProgramStream? clipEvidence)
        => new()
        {
            Type = MapStreamType(category),
            Category = MapStreamCategory(category),
            Pid = pid,
            Codec = codec,
            CodingTypeCode = codingTypeCode,
            FormatCode = formatCode,
            RateCode = rateCode,
            DynamicRangeTypeCode = clipEvidence?.DynamicRangeTypeCode,
            ColorSpaceCode = clipEvidence?.ColorSpaceCode,
            HdrPlusFlag = clipEvidence?.HdrPlusFlag,
            Language = NormalizeLanguage(language),
            AudioLayout = MapAudioLayout(formatCode, category),
            Resolution = IsVideo(category) ? MapVideoResolution(formatCode) : null,
            AspectRatio = MapAspectRatio(clipEvidence?.AspectCode),
            FrameRate = IsVideo(category) ? MapFrameRate(rateCode) : null,
            IsInterlaced = IsVideo(category) ? MapIsInterlaced(formatCode) : null,
            SampleRate = MapSampleRate(rateCode, category),
        };

    // formatCode and rateCode mean video format/frame rate on video streams but audio
    // presentation type/sampling frequency on audio streams, so each mapping is category-specific.
    private static bool IsVideo(string category) => category is "Video" or "SecondaryVideo" or "DolbyVisionVideo";

    private static bool IsAudio(string category) => category is "Audio" or "SecondaryAudio";

    private static string MapStreamType(string category)
        => category switch
        {
            "Video" or "SecondaryVideo" or "DolbyVisionVideo" => "video",
            "Audio" or "SecondaryAudio" => "audio",
            "PresentationGraphics" or "PictureInPicturePresentationGraphics" or "Subpicture" => "subtitle",
            "InteractiveGraphics" => "menu",
            _ => "unknown",
        };

    private static string? MapStreamCategory(string category)
        => category switch
        {
            "Video" => "video",
            "SecondaryVideo" => "secondaryVideo",
            "Audio" => "audio",
            "SecondaryAudio" => "secondaryAudio",
            "PresentationGraphics" => "presentationGraphics",
            "InteractiveGraphics" => "interactiveGraphics",
            "DolbyVisionVideo" => "dolbyVisionVideo",
            "PictureInPicturePresentationGraphics" => "pictureInPicturePresentationGraphics",
            "Subpicture" => "subpicture",
            _ => null,
        };

    private static string? MapVideoResolution(int? formatCode)
        => formatCode switch
        {
            1 or 3 => "720x480",
            2 or 7 => "720x576",
            4 or 6 => "1920x1080",
            5 => "1280x720",
            8 => "3840x2160",
            _ => null,
        };

    private static string? MapAspectRatio(int? aspectCode)
        => aspectCode switch
        {
            2 => "4:3",
            3 => "16:9",
            _ => null,
        };

    private static double? MapFrameRate(int? rateCode)
        => rateCode switch
        {
            1 => 23.976,
            2 => 24,
            3 => 25,
            4 => 29.97,
            6 => 50,
            7 => 59.94,
            _ => null,
        };

    private static bool? MapIsInterlaced(int? formatCode)
        => formatCode switch
        {
            1 or 2 or 4 => true,
            3 or 5 or 6 or 7 or 8 => false,
            _ => null,
        };

    private static int? MapSampleRate(int? rateCode, string category)
    {
        if (!IsAudio(category))
        {
            return null;
        }

        return rateCode switch
        {
            1 => 48000,
            2 => 96000,
            3 => 192000,
            _ => null,
        };
    }

    private static string? MapAudioLayout(int? formatCode, string category)
        => IsAudio(category)
            ? formatCode switch
            {
                1 => "mono",
                3 => "stereo",
                // Multichannel (6) and combined stereo/multichannel (12) do not specify
                // a speaker layout. In particular, neither proves 5.1, 7.1 or Atmos.
                _ => null,
            }
            : null;

    internal static string? NormalizeLanguage(string? language)
    {
        string? code = language?.Trim().ToLowerInvariant();
        if (code is null or "" or "und")
        {
            return null;
        }

        return code.Length == 3 && code.All(character => character is >= 'a' and <= 'z')
            ? code
            : DvdLanguageCodes.GetValueOrDefault(code);
    }

    // Fixed ISO 639-1 -> 639-2/T mappings work in browser and invariant-globalization builds.
    private static readonly IReadOnlyDictionary<string, string> DvdLanguageCodes =
        ("aa:aar ab:abk ae:ave af:afr ak:aka am:amh an:arg ar:ara as:asm av:ava ay:aym az:aze "
        + "ba:bak be:bel bg:bul bh:bih bi:bis bm:bam bn:ben bo:bod br:bre bs:bos "
        + "ca:cat ce:che ch:cha co:cos cr:cre cs:ces cu:chu cv:chv cy:cym "
        + "da:dan de:deu dv:div dz:dzo ee:ewe el:ell en:eng eo:epo es:spa et:est eu:eus "
        + "fa:fas ff:ful fi:fin fj:fij fo:fao fr:fra fy:fry ga:gle gd:gla gl:glg gn:grn gu:guj gv:glv "
        + "ha:hau he:heb hi:hin ho:hmo hr:hrv ht:hat hu:hun hy:hye hz:her "
        + "ia:ina id:ind ie:ile ig:ibo ii:iii ik:ipk io:ido is:isl it:ita iu:iku "
        + "ja:jpn jv:jav ka:kat kg:kon ki:kik kj:kua kk:kaz kl:kal km:khm kn:kan ko:kor kr:kau ks:kas ku:kur kv:kom kw:cor ky:kir "
        + "la:lat lb:ltz lg:lug li:lim ln:lin lo:lao lt:lit lu:lub lv:lav "
        + "mg:mlg mh:mah mi:mri mk:mkd ml:mal mn:mon mr:mar ms:msa mt:mlt my:mya "
        + "na:nau nb:nob nd:nde ne:nep ng:ndo nl:nld nn:nno no:nor nr:nbl nv:nav ny:nya "
        + "oc:oci oj:oji om:orm or:ori os:oss pa:pan pi:pli pl:pol ps:pus pt:por qu:que "
        + "rm:roh rn:run ro:ron ru:rus rw:kin sa:san sc:srd sd:snd se:sme sg:sag si:sin sk:slk sl:slv sm:smo sn:sna so:som sq:sqi sr:srp ss:ssw st:sot su:sun sv:swe sw:swa "
        + "ta:tam te:tel tg:tgk th:tha ti:tir tk:tuk tl:tgl tn:tsn to:ton tr:tur ts:tso tt:tat tw:twi ty:tah "
        + "ug:uig uk:ukr ur:urd uz:uzb ve:ven vi:vie vo:vol wa:wln wo:wol xh:xho yi:yid yo:yor za:zha zh:zho zu:zul "
        + "in:ind iw:heb ji:yid")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split(':'))
        .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
}

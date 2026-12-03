using System.Globalization;
using TheDiscDb.InputModels;

namespace TheDiscDb.Contributions.OpticalDiscManifest;

public sealed record ChapterTimingMatch(IReadOnlyList<double>? Starts, string? Warning);

public static class OpticalDiscManifestChapterTimings
{
    public static ChapterTimingMatch Match(
        OpticalDiscManifestDocument manifest,
        string? contentHash,
        string? sourceFile,
        int chapterCount,
        string? duration,
        string? segmentMap)
    {
        ChapterTimingMatch Unknown(string reason) =>
            new(null, $"Chapter timestamps for '{sourceFile}' are unknown: {reason} Chapter names have been kept.");

        if (string.IsNullOrWhiteSpace(contentHash)
            || !string.Equals(contentHash, OpticalDiscManifestMapper.GetContentHash(manifest), StringComparison.OrdinalIgnoreCase))
        {
            return Unknown("the ODM does not identify the same disc.");
        }

        var discInfo = OpticalDiscManifestMapper.ToDiscInfo(manifest);
        bool isDvd = string.Equals(manifest.Disc!.Format, "dvd", StringComparison.OrdinalIgnoreCase);
        string? normalizedSource = sourceFile;
        if (isDvd && int.TryParse(sourceFile, NumberStyles.None, CultureInfo.InvariantCulture, out int titleNumber))
        {
            normalizedSource = titleNumber.ToString("D2", CultureInfo.InvariantCulture);
        }

        var matches = discInfo.Titles
            .Select((title, index) => new ManifestTitleMatch(title, manifest.Disc.Titles[index]))
            .Where(match => !string.IsNullOrWhiteSpace(normalizedSource)
                && string.Equals(match.Title.Playlist, normalizedSource, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (matches.Count != 1)
        {
            return Unknown("the ODM title could not be matched unambiguously.");
        }

        var match = matches[0];
        if (!string.Equals(duration, match.Title.Length, StringComparison.Ordinal)
            || !string.Equals(segmentMap ?? string.Empty, match.Title.SegmentMap ?? string.Empty, StringComparison.Ordinal))
        {
            return Unknown("the title runtime or segment map differs from the ODM.");
        }

        var chapters = match.ManifestTitle.Chapters;
        if (chapters.Count == 0)
        {
            return Unknown("the ODM contains no chapter timings for this title.");
        }

        if (chapters.Count != chapterCount
            || (match.ManifestTitle.ChapterCount is { } declaredCount && declaredCount != chapters.Count))
        {
            return Unknown($"the chapter count ({chapterCount}) does not match the ODM ({chapters.Count}).");
        }

        double previous = -1;
        foreach (var chapter in chapters)
        {
            double start = chapter.StartSeconds;
            if (!double.IsFinite(start) || start < 0 || start <= previous
                || (match.ManifestTitle.DurationSeconds is { } length && start >= length))
            {
                return Unknown("the ODM chapter timings are not a valid increasing timeline.");
            }

            previous = start;
        }

        return new(chapters.Select(chapter => chapter.StartSeconds).ToArray(), null);
    }

    public static IReadOnlyList<string> ApplyToDisc(OpticalDiscManifestDocument manifest, Disc disc, MakeMkv.DiscInfo sourceInfo)
    {
        var warnings = new List<string>();
        foreach (var title in disc.Titles.Where(title => title.Item?.Chapters.Count > 0))
        {
            var chapters = title.Item!.Chapters.OrderBy(chapter => chapter.Index).ToList();
            var match = Match(manifest, disc.ContentHash, title.SourceFile, chapters.Count, title.Duration, title.SegmentMap);
            // These indices connect the finalizer's output to its own input, not to ODM title order.
            var sourceTitles = sourceInfo.Titles.Where(source => source.Index == title.Index).ToList();
            if (sourceTitles.Count != 1 || sourceTitles[0].ChapterCount != chapters.Count)
            {
                match = new(null, $"Chapter timestamps for '{title.SourceFile}' are unknown: the named chapter count does not match the source title. Chapter names have been kept.");
            }

            if (match.Starts is not null
                && !chapters.Select(chapter => chapter.Index).SequenceEqual(Enumerable.Range(1, chapters.Count)))
            {
                match = new(null, $"Chapter timestamps for '{title.SourceFile}' are unknown: chapter indices are not contiguous and 1-based. Chapter names have been kept.");
            }

            foreach (var chapter in chapters)
            {
                chapter.StartSeconds = match.Starts?[chapter.Index - 1];
            }

            if (match.Warning is not null)
            {
                warnings.Add(match.Warning);
            }
        }

        return warnings;
    }

    private sealed record ManifestTitleMatch(MakeMkv.Title Title, OpticalDiscManifestTitle ManifestTitle);
}

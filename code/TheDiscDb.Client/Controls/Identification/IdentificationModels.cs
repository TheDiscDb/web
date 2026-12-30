using System.Globalization;

namespace TheDiscDb.Client.Controls.Identification;

public sealed record IdentificationFields(string? Title = null, string? Type = null, string? Description = null, string? Season = null, string? Episode = null);
public sealed record IdentificationLabel(int Index, string? Text, string? Context = null);
public sealed record IdentificationPendingLink(string Text, string Url);

public sealed record IdentificationTitleRow
{
    public string Key { get; init; } = "";
    public int Index { get; init; }
    public string? Source { get; init; }
    public string? SegmentMap { get; init; }
    public string? Duration { get; init; }
    public double? DurationSeconds { get; init; }
    public string? DisplaySize { get; init; }
    public long? SizeBytes { get; init; }
    public int? ChapterCount { get; init; }
    public string? Comment { get; init; }
    public IdentificationFields Fields { get; init; } = new();
    public bool HasAudio { get; init; }
    public bool HasSubtitles { get; init; }
    public bool HasChapters { get; init; }
    public string? ChapterEditUrl { get; init; }
    public bool IsStaged { get; init; }
    public IReadOnlyList<IdentificationPendingLink> PendingLinks { get; init; } = [];
}

public static class IdentificationPresentation
{
    public static double? Seconds(IdentificationTitleRow row) => row.DurationSeconds ??
        (TimeSpan.TryParse(row.Duration, CultureInfo.InvariantCulture, out var duration) ? duration.TotalSeconds : null);

    public static long Number(string? text)
    {
        var digits = new string((text ?? "").SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
        return long.TryParse(digits, CultureInfo.InvariantCulture, out var value) ? value : -1;
    }

    public static long? Bytes(IdentificationTitleRow row)
    {
        if (row.SizeBytes.HasValue) return row.SizeBytes;
        var parts = row.DisplaySize?.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts is not { Length: 2 } || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double size) || !double.IsFinite(size) || size < 0)
            return null;
        double multiplier = parts[1].ToUpperInvariant() switch
        {
            "B" => 1,
            "KB" or "KIB" => 1024,
            "MB" or "MIB" => 1024 * 1024,
            "GB" or "GIB" => 1024L * 1024 * 1024,
            "TB" or "TIB" => 1024L * 1024 * 1024 * 1024,
            _ => 0
        };
        return multiplier == 0 || size * multiplier > long.MaxValue ? null : (long)(size * multiplier);
    }

    public static IReadOnlyList<IdentificationTitleRow> Filter(IReadOnlyList<IdentificationTitleRow> rows, string? search, double? minimum, double? maximum)
    {
        return rows.Where(row =>
        {
            var seconds = Seconds(row);
            if ((minimum.HasValue || maximum.HasValue) &&
                (!seconds.HasValue || seconds < minimum || seconds > maximum))
                return false;
            return string.IsNullOrWhiteSpace(search) || string.Join(" ", row.Index, row.Source, row.SegmentMap,
                row.Duration, row.DisplaySize, row.ChapterCount, row.Comment, row.Fields.Title, row.Fields.Type,
                row.Fields.Description, row.Fields.Season, row.Fields.Episode).Contains(search, StringComparison.OrdinalIgnoreCase);
        }).ToArray();
    }

    public static IReadOnlyList<string> Types(string? mediaType, string? storedType)
    {
        var types = new List<string>();
        if (!string.Equals(mediaType, "series", StringComparison.OrdinalIgnoreCase)) types.Add("MainMovie");
        if (!string.Equals(mediaType, "movie", StringComparison.OrdinalIgnoreCase)) types.Add("Episode");
        types.AddRange(["Extra", "DeletedScene", "Trailer", "Featurette", "Interview", "Scene", "Music", "Short", "Other"]);
        if (!string.IsNullOrEmpty(storedType) && !types.Contains(storedType, StringComparer.Ordinal)) types.Insert(0, storedType);
        return types;
    }
}

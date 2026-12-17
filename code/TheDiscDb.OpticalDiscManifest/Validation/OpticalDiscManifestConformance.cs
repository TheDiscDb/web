using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using TheDiscDb.Core.DiscHash;

namespace TheDiscDb.OpticalDiscManifest.Validation;

public static class OpticalDiscManifestConformance
{
    public const int MaxDocumentBytes = 32 * 1024 * 1024;
    public const int MaxDepth = 64;
    public const int MaxArrayItems = 100_000;

    public static IReadOnlyList<string> CheckJson(JsonElement root)
    {
        var errors = new List<string>();
        CheckObjects(root, "", errors);
        return errors;
    }

    public static IReadOnlyList<string> CheckSemantics(JsonElement root)
    {
        var errors = new List<string>();
        var disc = root.GetProperty("disc");
        if (disc.TryGetProperty("titles", out var titles))
        {
            foreach (var title in titles.EnumerateArray())
            {
                if (title.TryGetProperty("chapterCount", out var count)
                    && title.TryGetProperty("chapters", out var chapters)
                    && (!count.TryGetInt32(out int declaredCount) || declaredCount != chapters.GetArrayLength()))
                {
                    errors.Add("title.chapterCount must equal the length of chapters when both are present.");
                }
            }
        }

        CheckPaths(root, errors);
        if (!disc.TryGetProperty("files", out var inventory))
        {
            return errors;
        }

        var files = new List<DiscFingerprintFile>();
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in inventory.EnumerateArray())
        {
            string path = file.GetProperty("path").GetString()!;
            if (!paths.Add(path.Normalize(NormalizationForm.FormC)))
            {
                errors.Add($"Duplicate disc.files path: {path}.");
            }

            if (!file.GetProperty("sizeBytes").TryGetInt64(out long size))
            {
                errors.Add($"File size is outside the supported signed 64-bit range: {path}.");
                continue;
            }

            files.Add(new DiscFingerprintFile(path, size));
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        string format = disc.GetProperty("format").GetString()!;
        foreach (var identifier in disc.GetProperty("identifiers").EnumerateArray())
        {
            string kind = identifier.GetProperty("kind").GetString()!;
            string? computed = kind switch
            {
                "thediscdb-content-hash" => CalculateContentHash(files, format),
                "matrix256" => DiscFingerprint.Calculate(files),
                _ => null
            };
            if (computed is not null && computed != identifier.GetProperty("value").GetString())
            {
                errors.Add($"The {kind} does not match disc.files (computed {computed}).");
            }
        }

        return errors;
    }

    public static string CalculateContentHash(IEnumerable<DiscFingerprintFile> files, string format)
    {
        var selected = files.Where(file => format == "dvd"
                ? file.Path.StartsWith("VIDEO_TS/", StringComparison.OrdinalIgnoreCase)
                    && (file.Path.EndsWith(".vob", StringComparison.OrdinalIgnoreCase)
                        || file.Path.EndsWith(".ifo", StringComparison.OrdinalIgnoreCase)
                        || file.Path.EndsWith(".bup", StringComparison.OrdinalIgnoreCase))
                : file.Path.StartsWith("BDMV/STREAM/", StringComparison.OrdinalIgnoreCase)
                    && file.Path.EndsWith(".m2ts", StringComparison.OrdinalIgnoreCase))
            .OrderBy(file => file.Path[(file.Path.LastIndexOf('/') + 1)..], StringComparer.Ordinal);
        var hash = new Md5Digest();
        Span<byte> sizeBytes = stackalloc byte[sizeof(long)];
        foreach (var file in selected)
        {
            if (file.Size < 0)
            {
                throw new InvalidDataException($"File '{file.Path}' has a negative size.");
            }

            BinaryPrimitives.WriteInt64LittleEndian(sizeBytes, file.Size);
            hash.Append(sizeBytes);
        }

        return Convert.ToHexString(hash.Finish());
    }

    private static void CheckObjects(JsonElement element, string location, List<string> errors)
    {
        if (errors.Count >= 100)
        {
            return;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    errors.Add($"Duplicate JSON key at {location}/{property.Name}.");
                }

                CheckObjects(property.Value, $"{location}/{property.Name}", errors);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            if (element.GetArrayLength() > MaxArrayItems)
            {
                errors.Add($"Array exceeds the {MaxArrayItems} item limit at {location}.");
                return;
            }

            foreach (var item in element.EnumerateArray())
            {
                CheckObjects(item, location, errors);
            }
        }
    }

    private static void CheckPaths(JsonElement element, List<string> errors)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Name is "path" or "streamPath" or "clipInfoPath"
                    && property.Value.ValueKind == JsonValueKind.String
                    && property.Value.GetString() is { } path
                    && !path.IsNormalized(NormalizationForm.FormC))
                {
                    errors.Add($"Path must be NFC-normalized: {path}.");
                }

                CheckPaths(property.Value, errors);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                CheckPaths(item, errors);
            }
        }
    }
}

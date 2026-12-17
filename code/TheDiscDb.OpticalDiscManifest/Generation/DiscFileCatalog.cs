using System.Collections;
using System.Text;
using TheDiscDb.Core.DiscHash;
using TheDiscDb.OpticalDiscManifest.Models;
using TheDiscDb.OpticalDiscManifest.Validation;

namespace TheDiscDb.OpticalDiscManifest.Generation;

internal sealed class DiscFileCatalog : IReadOnlyList<NormalizedFile>
{
    private readonly IReadOnlyList<NormalizedFile> files;
    private readonly IReadOnlyDictionary<string, NormalizedFile> byPath;

    private DiscFileCatalog(IReadOnlyList<NormalizedFile> files)
    {
        this.files = files;
        byPath = files.ToDictionary(file => file.Path, StringComparer.Ordinal);
    }

    public int Count => files.Count;

    public NormalizedFile this[int index] => files[index];

    public IEnumerator<NormalizedFile> GetEnumerator() => files.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal int EnumerationIndexOf(string? path)
        => path is not null ? Find(this, path)?.EnumerationIndex ?? int.MaxValue : int.MaxValue;

    internal static string NormalizePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var normalized = path.Replace('\\', '/').Trim('/');
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
        {
            throw new InvalidDataException($"Invalid disc-relative path: {path}");
        }

        return string.Join('/', segments).Normalize(NormalizationForm.FormC);
    }

    internal static DiscFileCatalog NormalizeFiles(
        IReadOnlyList<IManifestDiscFile> source,
        ICollection<ManifestDiagnostic> diagnostics)
    {
        var files = new List<NormalizedFile>(source.Count);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in source)
        {
            string path;
            try
            {
                path = NormalizePath(file.Path);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
            {
                diagnostics.Add(new ManifestDiagnostic
                {
                    Severity = "error",
                    Code = "ODM_PATH_INVALID",
                    Message = ex.Message,
                });
                continue;
            }

            if (!paths.Add(path))
            {
                diagnostics.Add(new ManifestDiagnostic
                {
                    Severity = "error",
                    Code = "ODM_PATH_DUPLICATE",
                    Message = "The selected directory contains duplicate NFC-normalized paths.",
                    Path = path,
                });
                continue;
            }

            files.Add(new NormalizedFile(path, file, files.Count));
        }

        return new DiscFileCatalog(files.OrderBy(item => item.Path, StringComparer.Ordinal).ToArray());
    }

    internal static string DetectFormat(IReadOnlyList<NormalizedFile> files)
    {
        bool dvd = files.Any(item =>
            item.Path.StartsWith("VIDEO_TS/", StringComparison.OrdinalIgnoreCase));
        bool bluRay = files.Any(item =>
            item.Path.StartsWith("BDMV/", StringComparison.OrdinalIgnoreCase));

        return (dvd, bluRay) switch
        {
            (true, false) => "dvd",
            (true, true) when !files.Any(item => IsControlFile(item.Path, "BDMV/STREAM", ".m2ts")) => "dvd",
            (false, true) => "blu-ray",
            _ => "unknown",
        };
    }

    /// <summary>
    /// The content hash and Matrix256 fingerprint are always derived from the inventory.
    /// A supplied AACS/DVD Disc ID is kept (it may come from a source whose key files are
    /// not replayable); otherwise the Disc ID is read from the disc.
    /// </summary>
    internal static async Task<IReadOnlyList<ManifestIdentifier>> CreateIdentifiersAsync(
        DiscFileCatalog files,
        string format,
        IReadOnlyList<ManifestIdentifier>? suppliedIdentifiers,
        ICollection<ManifestDiagnostic> diagnostics,
        ReadMetrics metrics,
        CancellationToken cancellationToken)
    {
        var identifiers = (suppliedIdentifiers ?? [])
            .Where(item => item.Kind is not (ManifestIdentifierKinds.ContentHash or ManifestIdentifierKinds.Matrix256))
            .ToList();
        identifiers.Add(new ManifestIdentifier
        {
            Kind = ManifestIdentifierKinds.ContentHash,
            Value = ComputeContentHash(files, format),
        });

        if (DiscIdentifierCalculator.ComputeFingerprint(files, diagnostics) is { } fingerprint)
        {
            identifiers.Add(fingerprint);
        }

        if (!identifiers.Any(item => item.Kind is ManifestIdentifierKinds.AacsDiscId or ManifestIdentifierKinds.DvdDiscId)
            && await DiscIdentifierCalculator.ComputeDiscIdAsync(files, format, diagnostics, metrics, cancellationToken) is { } discId)
        {
            identifiers.Add(discId);
        }

        return identifiers
            .OrderBy(item => item.Kind, StringComparer.Ordinal)
            .ToArray();
    }

    private static string ComputeContentHash(IReadOnlyList<NormalizedFile> files, string format)
    {
        return OpticalDiscManifestConformance.CalculateContentHash(
            files.Select(file => new DiscFingerprintFile(file.Path, file.File.Size)), format);
    }

    internal static NormalizedFile? Find(DiscFileCatalog files, string path)
    {
        if (files.byPath.TryGetValue(path, out var file))
        {
            return file;
        }

        var matches = files.files.Where(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static bool IsControlFile(string path, string directory, string extension)
        => path.StartsWith($"{directory}/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
            && path[(directory.Length + 1)..].IndexOf('/') < 0;
}

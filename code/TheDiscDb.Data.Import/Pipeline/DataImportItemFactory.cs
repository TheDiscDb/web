using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Fantastic.FileSystem;
using IMDbApiLib.Models;
using Microsoft.Extensions.Options;
using Spectre.Console;
using TheDiscDb.ImportModels;
using TheDiscDb.InputModels;
using TheDiscDb.Data.Import;

namespace TheDiscDb.Data.Import.Pipeline;

public class DataImportItemFactory
{
    private readonly IFileSystem fileSystem;
    private readonly IOptions<DataImporterOptions> dataImportOptions;

    public DataImportItemFactory(IFileSystem fileSystem, IOptions<DataImporterOptions> dataImportOptions)
    {
        this.fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        this.dataImportOptions = dataImportOptions ?? throw new ArgumentNullException(nameof(dataImportOptions));
    }

    public async Task<IEnumerable<ImportItem>> FindMediaItemsToProcess(string baseDirectory, CancellationToken cancellationToken = default)
        => await this.FindMediaItemsToProcess(baseDirectory, null, cancellationToken);

    public async Task<IEnumerable<ImportItem>> FindMediaItemsToProcess(string baseDirectory, ReleaseImportScope? releaseScope, CancellationToken cancellationToken)
    {
        HashSet<string> mediaItemQueue = new();
        HashSet<string> boxsetQueue = new();

        if (releaseScope != null)
        {
            mediaItemQueue.Add(this.fileSystem.Path.GetDirectoryName(releaseScope.Directory));
        }
        else
        {
            await this.fileSystem.VisitAsync(baseDirectory, async (item, token) =>
            {
                var type = await DetermineType(item, token);
                if (type == ImportFolderType.MediaItemRoot)
                {
                    mediaItemQueue.Add(item.Path);
                }
                else if (type == ImportFolderType.Boxset)
                {
                    boxsetQueue.Add(item.Path);
                }
                else if (type == ImportFolderType.Release)
                {
                    mediaItemQueue.Add(this.fileSystem.Path.GetDirectoryName(item.Path));
                }
            }, cancellationToken);
        }

        List<ImportItem> results = new();

        string mediaLibraryRoot = await this.ResolveReferenceDataRoot(baseDirectory, cancellationToken);

        foreach (var inputDirectory in mediaItemQueue)
        {
            string metaDataFile = this.fileSystem.Path.Combine(inputDirectory, MetadataFile.Filename);
            if (await this.fileSystem.File.Exists(metaDataFile, cancellationToken))
            {
                string json = await this.fileSystem.File.ReadAllText(metaDataFile, cancellationToken);
                var metadata = JsonSerializer.Deserialize<MetadataFile>(json, DataImporter.JsonOptions);
                var imdbFilePath = this.fileSystem.Path.Combine(inputDirectory, "imdb.json");
                TitleData imdbTitle = null;

                if (metadata.DateAdded == default && releaseScope?.PreserveFiles != true)
                {
                    AnsiConsole.WriteLine("Warning: DateAdded is not set in metadata file for {0}", metaDataFile);
                    metadata.DateAdded = metadata.ReleaseDate;

                    // re-save the metadata file
                    json = JsonSerializer.Serialize(metadata, DataImporter.JsonOptions);
                    await this.fileSystem.File.WriteAllText(metaDataFile, json, cancellationToken);
                }

                if (await this.fileSystem.File.Exists(imdbFilePath, cancellationToken))
                {
                    json = await this.fileSystem.File.ReadAllText(imdbFilePath, cancellationToken);
                    imdbTitle = JsonSerializer.Deserialize<TitleData>(json, DataImporter.JsonOptions);
                }

                TmdbMetadata tmdbData = null;
                var tmdbFilePath = this.fileSystem.Path.Combine(inputDirectory, "tmdb.json");
                if (await this.fileSystem.File.Exists(tmdbFilePath, cancellationToken))
                {
                    try
                    {
                        json = await this.fileSystem.File.ReadAllText(tmdbFilePath, cancellationToken);
                        tmdbData = TmdbDataExtractor.Extract(json);
                    }
                    catch (JsonException)
                    {
                        AnsiConsole.WriteLine($"Warning: Malformed tmdb.json in {inputDirectory}, skipping TMDB enrichment");
                    }
                }

                if (string.IsNullOrEmpty(metadata.Type))
                {
                    // TODO: Throw exception here?
                    AnsiConsole.WriteLine("Unable to determine type of item being imported (series or movie)");
                    continue;
                }

                string type = metadata.Type;
                MediaItem item = null;
                if (type.Equals("series", StringComparison.OrdinalIgnoreCase))
                {
                    var series = MapSeries(metadata);
                    item = series;
                }
                else if (type.Equals("movie", StringComparison.OrdinalIgnoreCase))
                {
                    var movie = MapMovie(metadata);
                    item = movie;
                }

                var releaseFolders = releaseScope == null
                    ? await this.fileSystem.Directory.GetDirectories(inputDirectory, cancellationToken)
                    : new[] { releaseScope.Directory };
                foreach (var releaseFolder in releaseFolders)
                {
                    string releaseFilePath = this.fileSystem.Path.Combine(releaseFolder, ReleaseFile.Filename);
                    if (await this.fileSystem.File.Exists(releaseFilePath, cancellationToken))
                    {
                        json = await this.fileSystem.File.ReadAllText(releaseFilePath, cancellationToken);
                        var releaseFile = JsonSerializer.Deserialize<ReleaseFile>(json, DataImporter.JsonOptions);
                        if (releaseScope != null && !string.Equals(releaseFile?.Slug, releaseScope.ReleaseSlug, StringComparison.OrdinalIgnoreCase))
                        {
                            throw new InvalidOperationException($"Release identity changed while importing '{releaseFolder}'.");
                        }

                        if (releaseFile.DateAdded == default && releaseScope?.PreserveFiles != true)
                        {
                            AnsiConsole.WriteLine("Warning: DateAdded is not set in release file for {0}", releaseFilePath);
                            releaseFile.DateAdded = releaseFile.ReleaseDate;

                            // re-save the release file
                            json = JsonSerializer.Serialize(releaseFile, DataImporter.JsonOptions);
                            await this.fileSystem.File.WriteAllText(releaseFilePath, json, cancellationToken);
                        }

                        var release = item.Releases.FirstOrDefault(r => r.Slug.Equals(releaseFile.Slug, StringComparison.OrdinalIgnoreCase));
                        if (release == null)
                        {
                            release = new Release
                            {
                                DateAdded = releaseFile.DateAdded,
                            };

                            item.Releases.Add(release);
                        }

                        Map(release, releaseFile);

                        // Keep track of the most recent release date of all the releases for this item
                        if (releaseFile.ReleaseDate > item.LatestReleaseDate)
                        {
                            item.LatestReleaseDate = releaseFile.ReleaseDate;
                        }

                        foreach (var file in await this.fileSystem.Directory.GetFiles(releaseFolder, "disc*.*", cancellationToken))
                        {
                            if (this.IsDiscBundleFile(file))
                            {
                                var disc = await this.LoadReleaseDiscFromBundleFile(file, mediaLibraryRoot, cancellationToken);
                                if (disc != null)
                                {
                                    release.Discs.Add(disc);
                                }
                            }
                        }
                        ApplyDiscOrder(release.Discs, releaseFile.DiscOrder);
                    }
                }

                // Fill metadata gaps from TMDB data when available
                if (item != null && tmdbData != null)
                {
                    tmdbData.FillGaps(item);
                }

                results.Add(new ImportItem
                {
                    MediaItem = item,
                    ImdbData = imdbTitle,
                    TmdbData = tmdbData,
                    Metadata = metadata,
                    BasePath = inputDirectory,
                    ReleaseScope = releaseScope
                });
            }
        }

        foreach (var inputDirectory in boxsetQueue)
        {
            Boxset boxset = null;
            string boxsetFile = this.fileSystem.Path.Combine(inputDirectory, BoxSetReleaseFile.Filename);
            if (await this.fileSystem.File.Exists(boxsetFile, cancellationToken))
            {
                string json = await this.fileSystem.File.ReadAllText(boxsetFile, cancellationToken);
                var file = JsonSerializer.Deserialize<BoxSetReleaseFile>(json, DataImporter.JsonOptions);

                boxset = new Boxset
                {
                    Title = file.Title,
                    SortTitle = file.SortTitle,
                    Slug = file.Slug,
                    ImageUrl = file.ImageUrl,
                    Release = new Release
                    {
                        Slug = file.Slug,
                        Isbn = file.Isbn,
                        Locale = file.Locale,
                        Title = file.Title,
                        Upc = file.Upc,
                        Asin = file.Asin,
                        Year = file.Year,
                        RegionCode = file.RegionCode,
                        BackImageUrl = file.BackImageUrl,
                        ReleaseDate = file.ReleaseDate,
                        DateAdded = DateTimeOffset.UtcNow
                    }
                };

                foreach (var discInfo in file.Discs)
                {
                    var foundDisc = await this.FindBoxsetDisc(mediaLibraryRoot, file, discInfo, cancellationToken);
                    if (foundDisc != null)
                    {
                        ApplyBoxsetOverrides(foundDisc, discInfo);
                        boxset.Release.Discs.Add(this.ToReleaseDisc(foundDisc));
                    }
                    else
                    {
                        AnsiConsole.WriteLine(
                            "No disc found for box set '{0}' ({1}), member title '{2}', disc {3} ('{4}'), slug '{5}'",
                            file.Title,
                            file.Slug,
                            discInfo.TitleSlug,
                            discInfo.Index,
                            discInfo.Name,
                            discInfo.Slug);
                    }
                }

                results.Add(new ImportItem
                {
                    BasePath = inputDirectory,
                    Boxset = boxset
                });
            }
        }

        return results;
    }

    private async Task<string> TryFindMediaItemRoot(string baseDirectory, CancellationToken cancellationToken)
    {
        var nestedDataRoot = this.fileSystem.Path.Combine(baseDirectory, "data");
        if (await this.IsMediaLibraryRoot(nestedDataRoot, cancellationToken))
        {
            return nestedDataRoot;
        }

        if (await this.IsMediaLibraryRoot(baseDirectory, cancellationToken))
        {
            return baseDirectory;
        }

        var span = baseDirectory.AsSpan();
        var index = span.IndexOf("data\\sets", StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            var candidate = span.Slice(0, index + 4).ToString();
            if (await this.IsMediaLibraryRoot(candidate, cancellationToken))
            {
                return candidate;
            }
        }

        return baseDirectory;
    }

    public static void ApplyDiscOrder(ICollection<ReleaseDisc> discs, IList<string>? order)
    {
        if (order == null)
        {
            return;
        }

        var keyedDiscs = discs.Select(d => new
        {
            Disc = d,
            Key = string.IsNullOrEmpty(d.Slug) ? d.Index.ToString(System.Globalization.CultureInfo.InvariantCulture) : d.Slug
        }).ToArray();
        if (order.Count != discs.Count
            || order.Any(string.IsNullOrWhiteSpace)
            || order.Distinct(StringComparer.OrdinalIgnoreCase).Count() != order.Count
            || keyedDiscs.Select(d => d.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != discs.Count
            || order.Any(key => !keyedDiscs.Any(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase))))
        {
            throw new InvalidOperationException("DiscOrder must contain every release-local disc key exactly once.");
        }

        for (int i = 0; i < order.Count; i++)
        {
            var keyed = keyedDiscs.Single(d => string.Equals(d.Key, order[i], StringComparison.OrdinalIgnoreCase));
            keyed.Disc.Slug = keyed.Key;
            keyed.Disc.Index = i + 1;
        }
    }

    public async Task<IReadOnlyList<ReleaseDisc>> ReadPublishedDiscs(string directory, string dataRoot, CancellationToken cancellationToken = default)
    {
        List<ReleaseDisc> result = [];
        var json = await this.fileSystem.File.ReadAllText(this.fileSystem.Path.Combine(directory, ReleaseFile.Filename), cancellationToken);
        var file = JsonSerializer.Deserialize<ReleaseFile>(json, DataImporter.JsonOptions)
            ?? throw new InvalidOperationException("Invalid release file.");
        foreach (var path in await this.fileSystem.Directory.GetFiles(directory, "disc*.*", cancellationToken))
        {
            if (this.IsDiscBundleFile(path))
            {
                var disc = await this.LoadReleaseDiscFromBundleFile(path, dataRoot, cancellationToken)
                    ?? throw new InvalidOperationException($"Empty disc bundle '{path}'.");
                result.Add(disc);
            }
        }
        ApplyDiscOrder(result, file.DiscOrder);
        return result.OrderBy(d => d.Index).ToArray();
    }

    private async Task<bool> IsMediaLibraryRoot(string path, CancellationToken cancellationToken)
    {
        var hasSets = await this.fileSystem.Directory.Exists(this.fileSystem.Path.Combine(path, "sets"), cancellationToken);
        if (!hasSets)
        {
            return false;
        }

        var hasMovies = await this.fileSystem.Directory.Exists(this.fileSystem.Path.Combine(path, "movie"), cancellationToken);
        var hasSeries = await this.fileSystem.Directory.Exists(this.fileSystem.Path.Combine(path, "series"), cancellationToken);
        return hasMovies || hasSeries;
    }

    private async Task<Disc?> FindBoxsetDisc(string baseDirectory, BoxSetReleaseFile file, BoxSetDisc disc, CancellationToken cancellationToken = default)
    {
        if (baseDirectory.EndsWith("sets", StringComparison.OrdinalIgnoreCase) || baseDirectory.EndsWith("sets" + fileSystem.Path.PathSeparator, StringComparison.OrdinalIgnoreCase))
        {
            baseDirectory = this.fileSystem.Path.GetDirectoryName(baseDirectory);
        }

        // Boxset.json's Type is set at the boxset level (typically "Movie"), but a "mixed" boxset
        // can contain discs whose title actually lives under a different media type folder (e.g. a
        // TV series disc in a movie+series boxset). Search every known media type folder rather than
        // trusting file.Type alone, so mixed boxsets resolve all of their member discs.
        string[] candidateMediaTypeFolders = new[] { file.Type?.ToLowerInvariant(), "movie", "series" }
            .Where(f => !string.IsNullOrEmpty(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var mediaType in candidateMediaTypeFolders)
        {
            string mediaTypeDirectory = this.fileSystem.Path.Combine(baseDirectory, mediaType);
            if (!await this.fileSystem.Directory.Exists(mediaTypeDirectory, cancellationToken))
            {
                continue;
            }

            await foreach (var mediaItemDirectory in this.fileSystem.Directory.EnumerateDirectories(mediaTypeDirectory, cancellationToken))
            {
                string metaDataFile = this.fileSystem.Path.Combine(mediaItemDirectory, MetadataFile.Filename);
                if (await this.fileSystem.File.Exists(metaDataFile, cancellationToken))
                {
                    string json = await this.fileSystem.File.ReadAllText(metaDataFile, cancellationToken);
                    var metadata = JsonSerializer.Deserialize<MetadataFile>(json, DataImporter.JsonOptions);
                    if (!string.IsNullOrEmpty(metadata.Slug) && metadata.Slug.Equals(disc.TitleSlug, StringComparison.OrdinalIgnoreCase))
                    {
                        await foreach (var releaseDirectory in this.fileSystem.Directory.EnumerateDirectories(mediaItemDirectory, cancellationToken))
                        {
                            string releaseFilePath = this.fileSystem.Path.Combine(releaseDirectory, ReleaseFile.Filename);
                            if (!await this.fileSystem.File.Exists(releaseFilePath, cancellationToken))
                            {
                                continue;
                            }

                            var releaseJson = await this.fileSystem.File.ReadAllText(releaseFilePath, cancellationToken);
                            var release = JsonSerializer.Deserialize<ReleaseFile>(releaseJson, DataImporter.JsonOptions);
                            if (!string.Equals(release?.Slug, file.Slug, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            List<Disc> releaseDiscs = [];
                            await foreach (var discJsonPath in this.fileSystem.Directory.EnumerateFiles(releaseDirectory, "disc*.*", cancellationToken))
                            {
                                if (!this.IsDiscBundleFile(discJsonPath))
                                {
                                    continue;
                                }

                                var discFile = await this.LoadDiscFromBundleFile(discJsonPath, baseDirectory, cancellationToken);
                                if (discFile == null)
                                {
                                    continue;
                                }

                                releaseDiscs.Add(discFile);
                            }

                            var match = MatchBoxsetDisc(releaseDiscs, disc);
                            if (match is not null)
                            {
                                return match;
                            }
                        }
                    }
                }
            }
        }

        return null;
    }

    internal static Disc? MatchBoxsetDisc(IReadOnlyCollection<Disc> releaseDiscs, BoxSetDisc boxsetDisc)
    {
        string? lookupSlug = string.IsNullOrEmpty(boxsetDisc.SourceDiscSlug)
            ? boxsetDisc.Slug
            : boxsetDisc.SourceDiscSlug;
        var slugMatch = releaseDiscs.FirstOrDefault(
            candidate => !string.IsNullOrEmpty(candidate.Slug) &&
                candidate.Slug.Equals(lookupSlug, StringComparison.OrdinalIgnoreCase));
        if (slugMatch is not null)
        {
            return slugMatch;
        }

        if (int.TryParse(lookupSlug, out var refIndex))
        {
            var indexMatch = releaseDiscs.FirstOrDefault(candidate => candidate.Index == refIndex);
            if (indexMatch is not null)
            {
                return indexMatch;
            }
        }

        // A single-disc member release is unambiguous even when its release-local box-set slug
        // intentionally differs from the canonical disc slug loaded through a .ref file.
        return string.IsNullOrEmpty(boxsetDisc.SourceDiscSlug) && releaseDiscs.Count == 1
            ? releaseDiscs.Single()
            : null;
    }

    private Series MapSeries(MetadataFile metadata)
    {
        var series = new Series();
        Map(series, metadata);
        return series;
    }

    private Movie MapMovie(MetadataFile metadata)
    {
        var movie = new Movie();
        Map(movie, metadata);
        return movie;
    }

    private void Map(Release release, ReleaseFile releaseFile)
    {
        release.Slug = releaseFile.Slug;
        release.Isbn = releaseFile.Isbn;
        release.Locale = releaseFile.Locale;
        release.Upc = releaseFile.Upc;
        release.Asin = releaseFile.Asin;
        release.RegionCode = releaseFile.RegionCode;
        release.Year = releaseFile.Year;
        release.Title = releaseFile.Title;
        release.ImageUrl = releaseFile.ImageUrl;
        release.BackImageUrl = releaseFile.BackImageUrl;
        release.ReleaseDate = releaseFile.ReleaseDate;
        release.DateAdded = releaseFile.DateAdded;

        foreach (var contributor in releaseFile.Contributors)
        {
            release.Contributors.Add(new InputModels.Contributor
            {
                Name = contributor.Name,
                Source = contributor.Source
            });
        }
    }

    private void Map(MediaItem instance, MetadataFile metadata)
    {
        if (!string.IsNullOrEmpty(metadata.Slug) && HasInvalidChars(metadata.Slug))
        {
            AnsiConsole.WriteLine("Warning: Invalid slug char in " + metadata.Slug);
        }

        instance.Title = metadata.Title;
        instance.SortTitle = metadata.SortTitle;
        instance.FullTitle = metadata.FullTitle;
        instance.Externalids = metadata.ExternalIds;
        instance.Slug = metadata.Slug;
        instance.Year = metadata.Year;
        instance.ImageUrl = metadata.ImageUrl;
        instance.ReleaseDate = metadata.ReleaseDate;
        instance.LatestReleaseDate = metadata.ReleaseDate; // default to the release date but hopefully override with a releases release date
        instance.DateAdded = metadata.DateAdded;

        instance.ContentRating = metadata.ContentRating;
        instance.Directors = metadata.Directors;
        instance.Stars = metadata.Stars;
        instance.Genres = metadata.Genres;
        instance.Plot = metadata.Plot;
        instance.Tagline = metadata.Tagline;
        instance.Runtime = metadata.Runtime;
        instance.RuntimeMinutes = metadata.RuntimeMinutes;
        instance.Writers = metadata.Writers;
    }

    public static bool HasInvalidChars(string slug)
    {
        if (string.IsNullOrEmpty(slug))
        {
            return false;
        }

        foreach (char c in slug)
        {
            if (!char.IsLetterOrDigit(c) && c != '-')
            {
                return true;
            }
        }

        return false;
    }

    private async Task<ImportFolderType> DetermineType(FileItem item, CancellationToken cancellationToken)
    {
        if (item.Type != FileItemType.Directory)
        {
            return ImportFolderType.Unknown;
        }

        await foreach (var file in this.fileSystem.Directory.EnumerateFiles(item.Path))
        {
            string fileName = this.fileSystem.Path.GetFileName(file);
            if (fileName.Equals(ReleaseFile.Filename, StringComparison.OrdinalIgnoreCase))
            {
                return ImportFolderType.Release;
            }
            else if (fileName.Equals(MetadataFile.Filename, StringComparison.OrdinalIgnoreCase))
            {
                return ImportFolderType.MediaItemRoot;
            }
            else if (fileName.Equals(BoxSetReleaseFile.Filename, StringComparison.OrdinalIgnoreCase))
            {
                return ImportFolderType.Boxset;
            }
        }

        return ImportFolderType.Unknown;
    }

    private bool IsDiscBundleFile(string path)
    {
        string fileName = this.fileSystem.Path.GetFileName(path);
        if (!fileName.StartsWith("disc", StringComparison.OrdinalIgnoreCase)
            || DataImporter.IsOpticalDiscManifestFile(fileName))
        {
            return false;
        }

        var extension = this.fileSystem.Path.GetExtension(path);
        return extension.Equals(".json", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".ref", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<Disc?> LoadDiscFromBundleFile(string path, string dataRoot, CancellationToken cancellationToken)
    {
        var extension = this.fileSystem.Path.GetExtension(path);
        if (extension.Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            var json = await this.fileSystem.File.ReadAllText(path, cancellationToken);
            return JsonSerializer.Deserialize<Disc>(json, DataImporter.JsonOptions);
        }

        if (!extension.Equals(".ref", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var refJson = await this.fileSystem.File.ReadAllText(path, cancellationToken);
        var reference = JsonSerializer.Deserialize<DiscReferenceFile>(refJson, DataImporter.JsonOptions);
        if (reference == null || string.IsNullOrWhiteSpace(reference.ReleasePath) || string.IsNullOrWhiteSpace(reference.Disc))
        {
            throw new InvalidOperationException($"Invalid disc reference file '{path}'. Expected releasePath and disc.");
        }

        var referencedReleasePath = await this.ResolveReferencedReleasePath(dataRoot, reference.ReleasePath, cancellationToken);
        var referencedDiscPath = this.fileSystem.Path.Combine(referencedReleasePath, $"{reference.Disc}.json");
        if (!await this.fileSystem.File.Exists(referencedDiscPath, cancellationToken))
        {
            throw new InvalidOperationException($"Disc reference '{path}' points to missing disc json '{referencedDiscPath}'.");
        }

        var referencedJson = await this.fileSystem.File.ReadAllText(referencedDiscPath, cancellationToken);
        var referencedDisc = JsonSerializer.Deserialize<Disc>(referencedJson, DataImporter.JsonOptions);
        if (referencedDisc is not null)
        {
            ApplyReferenceOverrides(referencedDisc, reference);
        }

        return referencedDisc;
    }

    internal static void ApplyReferenceOverrides(Disc referencedDisc, DiscReferenceFile reference)
    {
        if (!string.IsNullOrEmpty(reference.Name))
        {
            referencedDisc.Name = reference.Name;
        }

        // The referenced disc.json carries the referenced release's pressing id. This .ref represents
        // a different physical pressing, so never inherit that id.
        referencedDisc.GlobalDiscId = reference.GlobalDiscId;
        referencedDisc.Fingerprint = reference.Fingerprint;
    }

    internal static void ApplyBoxsetOverrides(Disc referencedDisc, BoxSetDisc boxsetDisc)
    {
        referencedDisc.Index = boxsetDisc.Index;
        referencedDisc.Name = boxsetDisc.Name;
        referencedDisc.Slug = boxsetDisc.Slug;

        // A box-set row aggregates the member release's disc; it is not another physical pressing.
        // Leave its id empty so EffectiveGlobalDiscId can resolve it from the canonical disc.
        referencedDisc.GlobalDiscId = null;
        referencedDisc.Fingerprint = null;
    }

    private ReleaseDisc ToReleaseDisc(Disc disc)
    {
        return new ReleaseDisc
        {
            Index = disc.Index,
            Name = disc.Name,
            Slug = disc.Slug,
            GlobalDiscId = disc.GlobalDiscId,
            Fingerprint = disc.Fingerprint,
            Disc = disc
        };
    }

    private async Task<ReleaseDisc?> LoadReleaseDiscFromBundleFile(string path, string dataRoot, CancellationToken cancellationToken)
    {
        var disc = await this.LoadDiscFromBundleFile(path, dataRoot, cancellationToken);
        if (disc == null)
        {
            return null;
        }
        var link = this.ToReleaseDisc(disc);
        if (this.fileSystem.Path.GetExtension(path).Equals(".ref", StringComparison.OrdinalIgnoreCase))
        {
            var reference = JsonSerializer.Deserialize<DiscReferenceFile>(
                await this.fileSystem.File.ReadAllText(path, cancellationToken), DataImporter.JsonOptions)!;
            link.Slug = reference.Slug ?? link.Slug;
            link.Index = reference.Index ?? link.Index;
        }
        return link;
    }

    private async Task<string> ResolveReferencedReleasePath(string dataRoot, string releasePath, CancellationToken cancellationToken)
    {
        string normalizedReleasePath = releasePath
            .Replace('/', this.fileSystem.Path.DirectorySeparatorChar)
            .Replace('\\', this.fileSystem.Path.DirectorySeparatorChar)
            .TrimStart(this.fileSystem.Path.DirectorySeparatorChar);

        if (this.fileSystem.Path.IsPathRooted(normalizedReleasePath) &&
            await this.fileSystem.Directory.Exists(normalizedReleasePath, cancellationToken))
        {
            return normalizedReleasePath;
        }

        string relativeReleasePath = normalizedReleasePath;
        string dataPrefix = $"data{this.fileSystem.Path.DirectorySeparatorChar}";
        if (relativeReleasePath.StartsWith(dataPrefix, StringComparison.OrdinalIgnoreCase))
        {
            relativeReleasePath = relativeReleasePath[dataPrefix.Length..];
        }

        string resolvedPath = this.fileSystem.Path.Combine(dataRoot, relativeReleasePath);
        if (await this.fileSystem.Directory.Exists(resolvedPath, cancellationToken))
        {
            return resolvedPath;
        }

        return resolvedPath;
    }

    private async Task<string> ResolveReferenceDataRoot(string inputPath, CancellationToken cancellationToken)
    {
        string? configuredDataRepositoryPath = this.dataImportOptions.Value.DataRepositoryPath;
        if (string.IsNullOrWhiteSpace(configuredDataRepositoryPath))
        {
            throw new InvalidOperationException("DataImporter:DataRepositoryPath is not configured.");
        }

        string dataRepositoryPath = Path.GetFullPath(configuredDataRepositoryPath);
        if (!await this.fileSystem.Directory.Exists(dataRepositoryPath, cancellationToken))
        {
            throw new InvalidOperationException($"DataImporter:DataRepositoryPath '{dataRepositoryPath}' does not exist.");
        }

        return dataRepositoryPath;
    }

    private enum ImportFolderType
    {
        Unknown,
        MediaItemRoot,
        Release,
        Boxset
    }

}
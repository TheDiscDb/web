using System.Text;
using System.Security.Cryptography;
using System.Security.Claims;
using System.Text.Json;
using System.Net.Http.Json;
using FluentResults;
using MakeMkv;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TheDiscDb.Client;
using TheDiscDb.Core.DiscHash;
using TheDiscDb.Contributions.OpticalDiscManifest;
using TheDiscDb.Data.Import;
using TheDiscDb.Services;
using TheDiscDb.Services.DiscLookup;
using TheDiscDb.Services.Server;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.Web;

public partial class ContributionEndpoints
{
    private static async Task<IResult> DownloadDiscAsset(
        int discId,
        string kind,
        IDbContextFactory<SqlServerDataContext> dbContextFactory,
        IStaticAssetStore assetStore,
        IdEncoder idEncoder,
        CancellationToken cancellationToken)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        var disc = await dbContext.UserContributionDiscs
            .AsNoTracking()
            .Include(item => item.UserContribution)
            .FirstOrDefaultAsync(item => item.Id == discId, cancellationToken);

        if (disc is null)
        {
            return Results.NotFound();
        }

        string contributionId = idEncoder.Encode(disc.UserContribution.Id);
        string encodedDiscId = idEncoder.Encode(disc.Id);
        string discLabel = $"disc{disc.Index ?? disc.Id:00}";
        DiscAssetDownload? asset = kind.ToLowerInvariant() switch
        {
            "manifest" => new(ContributionDiscAssets.ManifestPath(contributionId, encodedDiscId), $"{discLabel}.odm.json", ContentTypes.JsonContentType),
            "log" => new(ContributionDiscAssets.LogsPath(contributionId, encodedDiscId), $"{discLabel}.txt", ContentTypes.TextContentType),
            "comparison" => new(ContributionDiscAssets.ComparisonPath(contributionId, encodedDiscId), $"{discLabel}-comparison.json", ContentTypes.JsonContentType),
            _ => null
        };

        if (asset is null || !await assetStore.Exists(asset.RemotePath, cancellationToken))
        {
            return Results.NotFound();
        }

        var data = await assetStore.Download(asset.RemotePath, cancellationToken);
        return Results.File(data.ToArray(), asset.ContentType, asset.FileName);
    }

    private sealed record DiscAssetDownload(string RemotePath, string FileName, string ContentType);

    public async Task<IResult> SaveDiscLogs(
        IDbContextFactory<SqlServerDataContext> dbContextFactory,
        IdEncoder idEncoder,
        IStaticAssetStore assetStore,
        IDiscScanComparisonService comparisonService,
        ILogger<ContributionEndpoints> logger,
        HttpRequest request,
        string contributionId,
        string discId,
        CancellationToken cancellationToken)
    {
        using (StreamReader reader = new StreamReader(request.Body, Encoding.UTF8))
        {
            string logs = await reader.ReadToEndAsync();
            var result = await SaveDiscLogsInternal(dbContextFactory, idEncoder, assetStore, contributionId, discId, logs, cancellationToken, comparisonService, logger,
                request.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier));
            // TODO: include a traceid people can share to look up problem later
            return OkOrProblem(result, $"Unable to save disc logs for contribution {contributionId}, disc {discId}");
        }
    }

    public async Task<Result> SaveDiscLogsInternal(
        IDbContextFactory<SqlServerDataContext> dbContextFactory,
        IdEncoder idEncoder,
        IStaticAssetStore assetStore,
        string contributionId,
        string discId,
        string logs,
        CancellationToken cancellationToken,
        IDiscScanComparisonService? comparisonService = null,
        ILogger<ContributionEndpoints>? logger = null,
        string? authenticatedUserId = null)
    {
        int savedDiscId;
        bool manifestExists;
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        {
            int id = idEncoder.Decode(contributionId);
            var contribution = await dbContext.UserContributions
                .Include(c => c.Discs)
                .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

            if (contribution == null)
            {
                return Result.Fail($"Contribution {contributionId} not found");
            }

            if (contribution.IsExistingRelease &&
                (contribution.UserId != authenticatedUserId || !contribution.Status.IsEditableByOwner()))
                return Result.Fail("Only the owner can upload to an editable missing-disc contribution. Upload through the signed-in browser.");

            int realDiscId = idEncoder.Decode(discId);
            var disc = contribution.Discs.FirstOrDefault(d => d.Id == realDiscId);

            if (disc == null)
            {
                return Result.Fail($"Disc {discId} not found");
            }

            // Convert any LF line endings to CRLF
            logs = logs.Replace("\r\n", "\n") // normalize any CRLF to LF first
                .Replace("\n", "\r\n"); // then convert LF to CRLF

            byte[] byteArray = Encoding.UTF8.GetBytes(logs);
            using (MemoryStream memoryStream = new MemoryStream(byteArray))
            {
                // Validate the logs are from makemkv and not something else
                memoryStream.Position = 0;
                List<string> allLines = new();
                using (StreamReader reader = new StreamReader(memoryStream, Encoding.UTF8, bufferSize: 1024, leaveOpen: true))
                {
                    string? line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        allLines.Add(line);
                    }

                    try
                    {
                        var parsed = LogParser.Parse(allLines).ToList();
                        if (parsed.Count == 0)
                        {
                            disc.LogsUploaded = false;
                            disc.LogUploadError = "Log file contains no valid MakeMKV log entries";
                            await dbContext.SaveChangesAsync(cancellationToken);
                            return Result.Fail(disc.LogUploadError);
                        }

                        LogParser.Organize(parsed);
                    }
                    catch (Exception)
                    {
                        disc.LogsUploaded = false;
                        disc.LogUploadError = "Could not parse log file";
                        await dbContext.SaveChangesAsync(cancellationToken);
                        return Result.Fail(disc.LogUploadError);
                    }
                }

                // TODO: if the logs have changed, rewrite the memorystream

                //Save the logs in blob storage
                memoryStream.Position = 0;
                await assetStore.Save(memoryStream, $"{contributionId}/{idEncoder.Encode(disc.Id)}-logs.txt", ContentTypes.TextContentType, cancellationToken);
            }

            disc.LogsUploaded = true;
            disc.LogUploadError = null;
            await dbContext.SaveChangesAsync(cancellationToken);
            savedDiscId = disc.Id;
            manifestExists = await assetStore.Exists(ContributionDiscAssets.ManifestPath(contributionId, idEncoder.Encode(disc.Id)), cancellationToken);
        }

        if (manifestExists)
        {
            await TryCompareDiscAsync(comparisonService, logger, savedDiscId, cancellationToken);
        }

        return Result.Ok();

        //TODO: Notify the client a disc has been added? (to prevent the client having to poll)
    }

    public async Task<IResult> SaveDiscManifest(
        IDbContextFactory<SqlServerDataContext> dbContextFactory,
        IdEncoder idEncoder,
        IStaticAssetStore assetStore,
        IDiscScanComparisonService comparisonService,
        ILogger<ContributionEndpoints> logger,
        HttpRequest request,
        string contributionId,
        string discId,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        string manifest = await reader.ReadToEndAsync(cancellationToken);
        var result = await SaveDiscManifestInternal(
            dbContextFactory,
            idEncoder,
            assetStore,
            contributionId,
            discId,
            manifest,
            cancellationToken,
            request.Headers["User-Agent"].ToString(),
            comparisonService,
            logger,
            request.HttpContext.User.FindFirstValue(ClaimTypes.NameIdentifier));
        return OkOrProblem(result, $"Unable to save the disc manifest for contribution {contributionId}, disc {discId}");
    }

    public async Task<Result> SaveDiscManifestInternal(
        IDbContextFactory<SqlServerDataContext> dbContextFactory,
        IdEncoder idEncoder,
        IStaticAssetStore assetStore,
        string contributionId,
        string discId,
        string manifest,
        CancellationToken cancellationToken,
        string? userAgent = null,
        IDiscScanComparisonService? comparisonService = null,
        ILogger<ContributionEndpoints>? logger = null,
        string? authenticatedUserId = null)
    {
        int savedDiscId;
        bool logExists;
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        int id = idEncoder.Decode(contributionId);
        var contribution = await dbContext.UserContributions
            .Include(c => c.Discs)
            .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

        if (contribution == null)
        {
            return Result.Fail($"Contribution {contributionId} not found");
        }

        if (contribution.IsExistingRelease &&
            (contribution.UserId != authenticatedUserId || !contribution.Status.IsEditableByOwner()))
            return Result.Fail("Only the owner can upload to an editable missing-disc contribution. Upload through the signed-in browser.");

        int realDiscId = idEncoder.Decode(discId);
        var disc = contribution.Discs.FirstOrDefault(d => d.Id == realDiscId);

        if (disc == null)
        {
            return Result.Fail($"Disc {discId} not found");
        }

        logExists = await assetStore.Exists(ContributionDiscAssets.LogsPath(contributionId, idEncoder.Encode(disc.Id)), cancellationToken);

        var parsed = new OpticalDiscManifestValidator().Parse(manifest);
        if (!parsed.IsValid)
        {
            if (!logExists)
            {
                disc.LogsUploaded = false;
                disc.LogUploadError = parsed.Error;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return Result.Fail(parsed.Error!);
        }

        // Mapping now means a manifest that the identify flow cannot use is rejected at upload
        // time rather than failing later, when the contributor has moved on.
        try
        {
            OpticalDiscManifestMapper.ToDiscInfo(parsed.Document!);
        }
        catch (Exception)
        {
            const string error = "The manifest is valid but does not describe any titles that can be identified.";
            if (!logExists)
            {
                disc.LogsUploaded = false;
                disc.LogUploadError = error;
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            return Result.Fail(error);
        }

        byte[] bytes = Encoding.UTF8.GetBytes(manifest);
        string manifestPath = ContributionDiscAssets.ManifestPath(contributionId, idEncoder.Encode(disc.Id));
        await assetStore.Delete(manifestPath, cancellationToken);
        using (var memoryStream = new MemoryStream(bytes))
        {
            await assetStore.Save(memoryStream, manifestPath, ContentTypes.JsonContentType, cancellationToken);
        }

        disc.ManifestUploaded = true;
        disc.ManifestUserAgent = string.IsNullOrWhiteSpace(userAgent) ? null : userAgent;
        if (!logExists)
        {
            disc.LogsUploaded = true;
            disc.LogUploadError = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        savedDiscId = disc.Id;

        if (logExists)
        {
            await TryCompareDiscAsync(comparisonService, logger, savedDiscId, cancellationToken);
        }

        return Result.Ok();
    }

    private static async Task TryCompareDiscAsync(
        IDiscScanComparisonService? comparisonService,
        ILogger<ContributionEndpoints>? logger,
        int discId,
        CancellationToken cancellationToken)
    {
        if (comparisonService is null)
        {
            return;
        }

        try
        {
            await comparisonService.RecompareDiscAsync(discId, cancellationToken);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Unable to compare MakeMKV log and ODM manifest for contribution disc {DiscId}", discId);
        }
    }

    public async Task<IResult> ClearDiscLogError(IDbContextFactory<SqlServerDataContext> dbContextFactory, IdEncoder idEncoder, string contributionId, string discId, CancellationToken cancellationToken, HttpContext? httpContext = null)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);

        int realDiscId = idEncoder.Decode(discId);
        var disc = await dbContext.UserContributionDiscs
            .Include(disc => disc.UserContribution)
            .FirstOrDefaultAsync(d => d.Id == realDiscId, cancellationToken);

        if (disc == null)
        {
            return TypedResults.NotFound();
        }

        if (disc.UserContribution.IsExistingRelease &&
            (disc.UserContribution.Id != idEncoder.Decode(contributionId) ||
             disc.UserContribution.UserId != httpContext?.User.FindFirstValue(ClaimTypes.NameIdentifier) ||
             !disc.UserContribution.Status.IsEditableByOwner()))
            return TypedResults.Forbid();

        disc.LogUploadError = null;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Results.Ok();
    }
}

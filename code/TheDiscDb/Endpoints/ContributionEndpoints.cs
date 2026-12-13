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
    public void MapEndpoints(WebApplication app)
    {
        app.MapGet("/api/admin/contribution-discs/{discId:int}/assets/{kind}", DownloadDiscAsset)
            .RequireAuthorization("Admin");

        var contribute = app.MapGroup("/api/contribute").RequireAuthorization();
        contribute.MapGet("missing-disc/matches", FindMissingDiscMatches);
        contribute.MapPost("missing-disc", BeginMissingDisc);

        contribute.MapPost("{contributionId}/discs/{discId}/logs", SaveDiscLogs)
            .AllowAnonymous()
            .Accepts<string>("text/plain");
        contribute.MapPost("{contributionId}/discs/{discId}/manifest", SaveDiscManifest)
            .AllowAnonymous()
            .Accepts<string>("application/json");
        contribute.MapDelete("{contributionId}/discs/{discId}/logs/error", ClearDiscLogError)
            .AllowAnonymous();
        contribute.MapPost("disc/{discHash}/scan", SavePreContributionDiscScanDraft)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .Accepts<DiscScanDraft>("application/json");
        contribute.MapGet("disc/{discHash}/scan", GetPreContributionDiscScanDraft);
        contribute.MapDelete("disc/{discHash}/scan", DeletePreContributionDiscScanDraft);
        contribute.MapPost("disc/{discHash}/scan/contribution/{contributionId}", LinkPreContributionDiscScanDraft);
        contribute.MapPost("{contributionId}/discs/{discId}/scan/{discHash}/attach", AttachPreContributionDiscScanDraft);
        contribute.MapGet("externalsearch/{type}", ExternalSearch).AllowAnonymous();

        contribute.MapPost("images/front/upload/{id:guid}", UploadFrontImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("images/front/remove/{id:guid}", RemoveFrontImage)
            .DisableAntiforgery();
        contribute.MapPost("images/back/upload/{id:guid}", UploadBackImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("images/back/remove/{id:guid}", RemoveBackImage)
            .DisableAntiforgery();

        contribute.MapPost("{contributionId}/images/front/upload", UploadContributionFrontImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("{contributionId}/images/back/upload", UploadContributionBackImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("{contributionId}/images/back/delete", DeleteContributionBackImage)
            .DisableAntiforgery();

        contribute.MapPost("boxset/{boxsetId}/images/front/upload", UploadBoxsetFrontImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("boxset/{boxsetId}/images/back/upload", UploadBoxsetBackImage)
            .WithMetadata(new DisableRequestSizeLimitAttribute())
            .DisableAntiforgery();
        contribute.MapPost("boxset/{boxsetId}/images/front/delete", DeleteBoxsetFrontImage)
            .DisableAntiforgery();
        contribute.MapPost("boxset/{boxsetId}/images/back/delete", DeleteBoxsetBackImage)
            .DisableAntiforgery();

        contribute.MapGet("images/{**path}", ServeContributionImage);
    }

    public async Task<IResult> ExternalSearch(IExternalSearchService service, string type, [FromQuery] string query, CancellationToken cancellationToken)
    {
        if (type.Equals("movie", StringComparison.OrdinalIgnoreCase))
        {
            var response = await service.SearchMovies(query, cancellationToken);
            return JsonResult<ExternalSearchResponse>(response, $"Unable to search for movies with query {query}");
        }
        else if (type.Equals("series", StringComparison.OrdinalIgnoreCase) || type.Equals("tv", StringComparison.OrdinalIgnoreCase))
        {
            var results = await service.SearchSeries(query, cancellationToken);
            return JsonResult(results, $"Unable to search for series with query {query}");
        }

        return TypedResults.BadRequest($"Unknown external search type {type}");
    }

    private static IResult OkOrProblem(FluentResults.Result result, string problemMessage)
        => result.IsSuccess ? Results.Ok() : Problem(result.Errors, problemMessage);

    private static IResult JsonResult<T>(FluentResults.Result<T> result, string problemMessage)
        => result.IsSuccess ? Results.Json(result.Value) : Problem(result.Errors, problemMessage);

    private static IResult Problem(IEnumerable<FluentResults.IError> errors, string problemMessage)
    {
        var sb = new StringBuilder();
        sb.AppendLine(problemMessage);
        sb.AppendLine("Errors:");
        foreach (var error in errors)
        {
            sb.AppendLine($"- {error.Message}");
        }

        return TypedResults.Problem(sb.ToString());
    }
}

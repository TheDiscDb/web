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
    #region Image Upload (temp storage during creation)

    public async Task<IResult> RemoveFrontImage(Guid id, [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore service, CancellationToken cancellationToken)
        => await RemoveImage(id, "front", service, cancellationToken);

    public async Task<IResult> UploadFrontImage(IFormFileCollection files, Guid id, [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore service, CancellationToken cancellationToken)
        => await UploadImage(files, id, "front", service, cancellationToken);

    public async Task<IResult> RemoveBackImage(Guid id, [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore service, CancellationToken cancellationToken)
        => await RemoveImage(id, "back", service, cancellationToken);

    public async Task<IResult> UploadBackImage(IFormFileCollection files, Guid id, [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore service, CancellationToken cancellationToken)
        => await UploadImage(files, id, "back", service, cancellationToken);

    public async Task<IResult> RemoveImage(Guid id, string name, IStaticAssetStore service, CancellationToken cancellationToken)
    {
        var path = GetReleaseImagePath(id, name);
        await service.Delete(path, cancellationToken);
        return TypedResults.Ok();
    }

    private async Task<IResult> UploadImage(IFormFileCollection files, Guid id, string name, IStaticAssetStore service, CancellationToken cancellationToken)
    {
        var file = files.FirstOrDefault();

        if (file == null || file.Length == 0)
        {
            return Results.BadRequest("No file uploaded.");
        }

        var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream, cancellationToken);

        memoryStream.Position = 0;
        string path = GetReleaseImagePath(id, name);
        var result = await service.Save(memoryStream, path, file.ContentType, cancellationToken);

        return TypedResults.Ok();
    }

    private static string GetReleaseImagePath(Guid id, string name) => $"Contributions/releaseImages/{id}/{name}.jpg";

    #endregion

    #region Image Upload (direct replacement for existing contributions)
    public async Task<IResult> UploadContributionFrontImage(
        IFormFileCollection files,
        string contributionId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await UploadContributionImage(files, contributionId, "front", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    public async Task<IResult> UploadContributionBackImage(
        IFormFileCollection files,
        string contributionId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await UploadContributionImage(files, contributionId, "back", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    public async Task<IResult> DeleteContributionBackImage(
        string contributionId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var access = await ContributionAccess.LoadContributionForImageEdit(db, idEncoder, contributionId, userManager.GetUserId(httpContext.User), cancellationToken);
        if (access is not AccessGranted<UserContribution>(var contribution))
            return ContributionAccess.ToDeniedResult(access, "Contribution");

        var paths = ContributionImagePaths(idEncoder.Encode(contribution.Id), "back");
        await DeleteStoredImage(paths, imageStore, assetStore, cancellationToken);

        contribution.BackImageUrl = null;
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok();
    }

    private async Task<IResult> UploadContributionImage(
        IFormFileCollection files,
        string contributionId,
        string name,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var file = files.FirstOrDefault();
        if (file == null || file.Length == 0)
            return Results.BadRequest("No file uploaded.");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var access = await ContributionAccess.LoadContributionForImageEdit(db, idEncoder, contributionId, userManager.GetUserId(httpContext.User), cancellationToken);
        if (access is not AccessGranted<UserContribution>(var contribution))
            return ContributionAccess.ToDeniedResult(access, "Contribution");

        var paths = ContributionImagePaths(idEncoder.Encode(contribution.Id), name);
        await ReplaceStoredImage(file, paths, imageStore, assetStore, cancellationToken);

        if (name == "front")
            contribution.FrontImageUrl = paths.Url;
        else
            contribution.BackImageUrl = paths.Url;

        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new { imageUrl = paths.Url });
    }

    #endregion

    #region Boxset Image Upload

    public async Task<IResult> UploadBoxsetFrontImage(
        IFormFileCollection files,
        string boxsetId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await UploadBoxsetImage(files, boxsetId, "front", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    public async Task<IResult> UploadBoxsetBackImage(
        IFormFileCollection files,
        string boxsetId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await UploadBoxsetImage(files, boxsetId, "back", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    public async Task<IResult> DeleteBoxsetFrontImage(
        string boxsetId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await DeleteBoxsetImage(boxsetId, "front", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    public async Task<IResult> DeleteBoxsetBackImage(
        string boxsetId,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
        => await DeleteBoxsetImage(boxsetId, "back", dbFactory, idEncoder, userManager, imageStore, assetStore, httpContext, cancellationToken);

    private async Task<IResult> UploadBoxsetImage(
        IFormFileCollection files,
        string boxsetId,
        string name,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        var file = files.FirstOrDefault();
        if (file == null || file.Length == 0)
            return Results.BadRequest("No file uploaded.");

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var access = await ContributionAccess.LoadBoxsetForImageEdit(db, idEncoder, boxsetId, userManager.GetUserId(httpContext.User), cancellationToken);
        if (access is not AccessGranted<UserContributionBoxset>(var boxset))
            return ContributionAccess.ToDeniedResult(access, "Boxset");

        var paths = BoxsetImagePaths(idEncoder.Encode(boxset.Id), name);
        await ReplaceStoredImage(file, paths, imageStore, assetStore, cancellationToken);

        if (name == "front")
            boxset.FrontImageUrl = paths.Url;
        else
            boxset.BackImageUrl = paths.Url;

        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new { imageUrl = paths.Url });
    }

    private async Task<IResult> DeleteBoxsetImage(
        string boxsetId,
        string name,
        IDbContextFactory<SqlServerDataContext> dbFactory,
        IdEncoder idEncoder,
        UserManager<TheDiscDbUser> userManager,
        IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var access = await ContributionAccess.LoadBoxsetForImageEdit(db, idEncoder, boxsetId, userManager.GetUserId(httpContext.User), cancellationToken);
        if (access is not AccessGranted<UserContributionBoxset>(var boxset))
            return ContributionAccess.ToDeniedResult(access, "Boxset");

        var paths = BoxsetImagePaths(idEncoder.Encode(boxset.Id), name);
        await DeleteStoredImage(paths, imageStore, assetStore, cancellationToken);

        if (name == "front")
            boxset.FrontImageUrl = null;
        else
            boxset.BackImageUrl = null;

        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok();
    }

    #endregion

    #region Shared dual-store image helpers

    // ImagesAssetStore path, IStaticAssetStore path, and the URL stored on the entity.
    private sealed record StoredImagePaths(string ImageStorePath, string AssetStorePath, string Url);

    private static StoredImagePaths ContributionImagePaths(string encodedId, string name) => new(
        $"Contributions/{encodedId}/{name}.jpg",
        $"{encodedId}/{name}.jpg",
        $"/images/Contributions/{encodedId}/{name}.jpg");

    private static StoredImagePaths BoxsetImagePaths(string encodedId, string name) => new(
        $"Contributions/Boxsets/{encodedId}/{name}.jpg",
        $"Boxsets/{encodedId}/{name}.jpg",
        $"/api/contribute/images/Contributions/Boxsets/{encodedId}/{name}.jpg");

    private static async Task ReplaceStoredImage(
        IFormFile file,
        StoredImagePaths paths,
        IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        CancellationToken cancellationToken)
    {
        // Save() skips the upload when the blob already exists, so delete first.
        await DeleteStoredImage(paths, imageStore, assetStore, cancellationToken);

        using var memoryStream = new MemoryStream();
        await file.CopyToAsync(memoryStream, cancellationToken);

        memoryStream.Position = 0;
        await imageStore.Save(memoryStream, paths.ImageStorePath, ContentTypes.ImageContentType, cancellationToken);

        memoryStream.Position = 0;
        await assetStore.Save(memoryStream, paths.AssetStorePath, ContentTypes.ImageContentType, cancellationToken);
    }

    private static async Task DeleteStoredImage(
        StoredImagePaths paths,
        IStaticAssetStore imageStore,
        IStaticAssetStore assetStore,
        CancellationToken cancellationToken)
    {
        await imageStore.Delete(paths.ImageStorePath, cancellationToken);
        await assetStore.Delete(paths.AssetStorePath, cancellationToken);
    }

    #endregion

    #region Direct image serving (bypasses ImageSharp caching)

    public async Task<IResult> ServeContributionImage(
        string path,
        [FromKeyedServices(KeyedServiceNames.ImagesAssetStore)] IStaticAssetStore imageStore,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(path) || !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
            return TypedResults.BadRequest("Invalid image path.");

        try
        {
            var data = await imageStore.Download(path, cancellationToken);
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Bytes(data.ToArray(), "image/jpeg");
        }
        catch
        {
            return TypedResults.NotFound();
        }
    }

    #endregion
}

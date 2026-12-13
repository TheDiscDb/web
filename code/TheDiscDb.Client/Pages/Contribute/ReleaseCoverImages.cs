namespace TheDiscDb.Client.Pages.Contribute;

public enum ReleaseCoverSide
{
    Front,
    Back,
}

public enum ReleaseCoverImageChange
{
    Selected,
    Uploaded,
    Removed,
}

public sealed record CopiedReleaseCoverImage(string StoredPath, Syncfusion.Blazor.Inputs.FileInfo File);

/// <summary>
/// URL conventions for release cover images uploaded to temporary storage before the
/// contribution exists. CreateContribution later moves them to permanent storage.
/// </summary>
public static class ReleaseCoverImages
{
    public static string Name(ReleaseCoverSide side) => side switch
    {
        ReleaseCoverSide.Front => "front",
        ReleaseCoverSide.Back => "back",
        _ => throw new ArgumentOutOfRangeException(nameof(side)),
    };

    public static string UploadUrl(Guid storageId, ReleaseCoverSide side) => $"/api/contribute/images/{Name(side)}/upload/{storageId}";

    public static string RemoveUrl(Guid storageId, ReleaseCoverSide side) => $"/api/contribute/images/{Name(side)}/remove/{storageId}";

    public static string PreviewUrl(Guid storageId, ReleaseCoverSide side) => $"/api/contribute/images/Contributions/releaseImages/{storageId}/{Name(side)}.jpg";

    public static string StoredPath(Guid storageId, ReleaseCoverSide side) => $"{storageId}/{Name(side)}.jpg";

    /// <summary>
    /// Downloads an image from <paramref name="remoteUrl"/> and uploads it as the given cover.
    /// Returns null when the upload is rejected.
    /// </summary>
    public static async Task<CopiedReleaseCoverImage?> CopyFromUrlAsync(HttpClient httpClient, Guid storageId, ReleaseCoverSide side, string remoteUrl)
    {
        using var downloadResponse = await httpClient.GetAsync(remoteUrl);
        downloadResponse.EnsureSuccessStatusCode();
        var data = await downloadResponse.Content.ReadAsByteArrayAsync();
        var contentType = downloadResponse.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
        var extension = contentType.ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/webp" => ".webp",
            _ => ".jpg",
        };
        var name = Name(side);
        var fileName = $"{name}{extension}";
        var imageContent = new ByteArrayContent(data);
        imageContent.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(contentType);
        using var content = new MultipartFormDataContent
        {
            { imageContent, name, fileName }
        };

        using var uploadResponse = await httpClient.PostAsync(UploadUrl(storageId, side), content);
        if (!uploadResponse.IsSuccessStatusCode)
        {
            Console.WriteLine("Failed to upload image " + uploadResponse.StatusCode);
            return null;
        }

        return new CopiedReleaseCoverImage(StoredPath(storageId, side), new Syncfusion.Blazor.Inputs.FileInfo
        {
            Id = storageId.ToString(),
            Name = fileName,
            Size = data.Length,
            Type = contentType,
            StatusCode = "Uploaded",
            Status = "File uploaded successfully",
            LastModifiedDate = DateTime.UtcNow
        });
    }
}

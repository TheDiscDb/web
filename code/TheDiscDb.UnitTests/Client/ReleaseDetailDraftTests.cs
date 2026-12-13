using System.Net;
using TheDiscDb.Client.Contributions;
using TheDiscDb.Client.Pages.Contribute;

namespace TheDiscDb.UnitTests.Client;

public class ReleaseDetailDraftTests
{
    [Test]
    public async Task CaptureThenApply_RoundTripsReleaseFields()
    {
        var storageId = Guid.NewGuid();
        var source = new ContributionMutationRequestInput
        {
            MediaType = "Movie",
            ExternalId = "603",
            Asin = "B000000000",
            Upc = "012345678905",
            FrontImageUrl = $"{storageId}/front.jpg",
            BackImageUrl = null,
            ReleaseTitle = "2024 Blu-ray",
            ReleaseSlug = "2024-blu-ray",
            Locale = "en-us",
            RegionCode = "1",
            ReleaseDate = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
        };

        var draft = ReleaseDetailDraft.Capture(source, storageId, asinNotAvailable: true, "01-02-2024", "contribution");
        var target = new ContributionMutationRequestInput();
        draft.ApplyTo(target);

        await Assert.That(draft.AsinNotAvailable).IsTrue();
        await Assert.That(draft.ReleaseDateText).IsEqualTo("01-02-2024");
        await Assert.That(draft.ContributionId).IsEqualTo("contribution");
        await Assert.That(target.StorageId).IsEqualTo(storageId);
        await Assert.That(target.Asin).IsEqualTo(source.Asin);
        await Assert.That(target.Upc).IsEqualTo(source.Upc);
        await Assert.That(target.FrontImageUrl).IsEqualTo(source.FrontImageUrl);
        await Assert.That(target.BackImageUrl).IsNull();
        await Assert.That(target.ReleaseTitle).IsEqualTo(source.ReleaseTitle);
        await Assert.That(target.ReleaseSlug).IsEqualTo(source.ReleaseSlug);
        await Assert.That(target.Locale).IsEqualTo(source.Locale);
        await Assert.That(target.RegionCode).IsEqualTo(source.RegionCode);
        await Assert.That(target.ReleaseDate).IsEqualTo(source.ReleaseDate);
    }

    [Test]
    public async Task ApplyTo_EmptyStorageId_KeepsCurrentStorageId()
    {
        var current = Guid.NewGuid();
        var target = new ContributionMutationRequestInput { StorageId = current };

        new ReleaseDetailDraftState().ApplyTo(target);

        await Assert.That(target.StorageId).IsEqualTo(current);
    }

    [Test]
    [Arguments("movie", "603", true)]
    [Arguments("Series", "603", false)]
    [Arguments("Movie", "604", false)]
    public async Task BelongsTo_MatchesMediaTypeIgnoringCaseAndExternalIdExactly(string mediaType, string externalId, bool expected)
    {
        var draft = new ReleaseDetailDraftState { MediaType = "Movie", ExternalId = "603" };

        await Assert.That(draft.BelongsTo(mediaType, externalId)).IsEqualTo(expected);
    }

    [Test]
    [Arguments(HttpStatusCode.OK, true)]
    [Arguments(HttpStatusCode.BadRequest, false)]
    public async Task CopyFromUrlAsync_UploadsToSideUrl(HttpStatusCode uploadStatus, bool expectCopied)
    {
        var storageId = Guid.NewGuid();
        var handler = new CopyHandler(uploadStatus);
        using var client = new HttpClient(handler) { BaseAddress = new Uri("https://localhost/") };

        var copied = await ReleaseCoverImages.CopyFromUrlAsync(client, storageId, ReleaseCoverSide.Back, "https://images.example/cover.png");

        await Assert.That(handler.UploadPath).IsEqualTo($"/api/contribute/images/back/upload/{storageId}");
        await Assert.That(copied is not null).IsEqualTo(expectCopied);
        if (copied is not null)
        {
            await Assert.That(copied.StoredPath).IsEqualTo($"{storageId}/back.jpg");
            await Assert.That(copied.File.Name).IsEqualTo("back.png");
            await Assert.That(copied.File.Size).IsEqualTo(3d);
        }
    }

    private sealed class CopyHandler(HttpStatusCode uploadStatus) : HttpMessageHandler
    {
        public string? UploadPath { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                var content = new ByteArrayContent([1, 2, 3]);
                content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }

            this.UploadPath = request.RequestUri!.AbsolutePath;
            return Task.FromResult(new HttpResponseMessage(uploadStatus));
        }
    }
}

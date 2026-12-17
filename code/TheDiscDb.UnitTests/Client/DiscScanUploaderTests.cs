using System.Net;
using System.Text.Json;
using TheDiscDb.Client.Pages.Contribute;
using TheDiscDb.Client.Services;
using TheDiscDb.Core.DiscHash;
using TheDiscDb.InputModels;
using TheDiscDb.OpticalDiscManifest.Generation;

namespace TheDiscDb.UnitTests.Client;

public class DiscScanUploaderTests
{
    [Test]
    public async Task SaveDraftAsync_ParseErrorsCannotBecomeSuccessfulUploads()
    {
        var handler = new CapturingHandler();
        var scanner = new BrowserOpticalDiscManifestScanner(new OpticalDiscManifestGenerator());
        var uploader = new DiscScanUploader(null!, scanner, new HttpClient(handler));
        var file = new DiscScanFile("VIDEO_TS/VIDEO_TS.IFO", "VIDEO_TS.IFO", 8, DateTime.UnixEpoch,
            (_, _) => ValueTask.FromResult(new byte[8]));
        var identifiers = new DiscScanResult(DiscFormatConstants.Dvd, null,
            [new FileHashInfo { Name = "VIDEO_TS.IFO", Size = 8 }],
            [new DiscFingerprintFile(file.Path, file.Size)], null);

        var scan = await scanner.ScanAsync([file], identifierScan: identifiers);
        await Assert.That(scan.Validation.IsValid).IsTrue();
        await Assert.That(scan.Diagnostics.Any(item => item.Severity == "error")).IsTrue();

        var (result, _) = await uploader.SaveDraftAsync(
            [file], "https://localhost/", _ => { }, CancellationToken.None, identifiers);

        await Assert.That(result.Uploaded).IsFalse();
        await Assert.That(result.Error).Contains("invalid or incomplete");
        await Assert.That(handler.Body).IsNull();
    }

    [Test]
    public async Task SaveDraftAsync_LocalKnownDisc_DoesNotUploadBeforeLogin()
    {
        var handler = new CapturingHandler();
        await using var storage = new BrowserScanStorage(new BrowserScanFlowTests.MemoryJsRuntime());
        var uploader = new DiscScanUploader(null!, null!, new HttpClient(handler), storage);
        var identifiers = new DiscScanResult(
            DiscFormatConstants.BluRay, null,
            [new FileHashInfo { Name = "00000.m2ts", Size = 1024 }],
            [new DiscFingerprintFile("BDMV/index.bdmv", 120)], null);

        var (result, hash) = await uploader.SaveDraftAsync(
            [], "https://localhost/", _ => { }, CancellationToken.None, identifiers,
            isKnownDisc: (_, _) => Task.FromResult(true), saveLocally: true);

        await Assert.That(result.Uploaded).IsTrue();
        await Assert.That(handler.Body).IsNull();
        var saved = await storage.GetScanAsync(hash!);
        await Assert.That(saved!.Draft.IsExistingDiscReference).IsTrue();
        await Assert.That(saved.Draft.ManifestJson).IsEmpty();
    }

    [Test]
    public async Task SaveDraftAsync_KnownDisc_SavesReferenceWithoutManifestScan()
    {
        var handler = new CapturingHandler();
        // A null scanner proves the expensive manifest scan is never reached.
        var uploader = new DiscScanUploader(null!, null!, new HttpClient(handler));
        var identifiers = new DiscScanResult(
            DiscFormatConstants.FourK,
            null,
            [new FileHashInfo { Index = 0, Name = "00000.m2ts", Size = 1024, CreationTime = new DateTime(2020, 1, 1) }],
            [new DiscFingerprintFile("BDMV/index.bdmv", 120)],
            null);
        string? checkedHash = null;

        var (result, discHash) = await uploader.SaveDraftAsync(
            [],
            "https://localhost/",
            _ => { },
            CancellationToken.None,
            identifiers,
            isKnownDisc: (hash, _) =>
            {
                checkedHash = hash;
                return Task.FromResult(true);
            });

        await Assert.That(result.Uploaded).IsTrue();
        await Assert.That(result.ExistingDisc).IsTrue();
        await Assert.That(discHash).IsEqualTo(checkedHash!.ToLowerInvariant());
        var draft = JsonSerializer.Deserialize<DiscScanDraft>(handler.Body!, JsonSerializerOptions.Web)!;
        await Assert.That(draft.IsExistingDiscReference).IsTrue();
        await Assert.That(draft.ManifestJson).IsEmpty();
        await Assert.That(draft.Format).IsEqualTo(DiscFormatConstants.FourK);
        await Assert.That(draft.HashFiles.Count).IsEqualTo(1);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
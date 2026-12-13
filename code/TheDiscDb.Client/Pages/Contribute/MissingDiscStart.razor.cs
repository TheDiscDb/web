namespace TheDiscDb.Client.Pages.Contribute;

using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using TheDiscDb.Client.Services;
using TheDiscDb.Core.DiscHash;

public partial class MissingDiscStart : CancellableComponentBase
{
    [Parameter] public string? MediaType { get; set; }
    [Parameter] public string? Slug { get; set; }
    [Parameter] public string? ReleaseSlug { get; set; }
    [Inject] private DiscScanUploader Scanner { get; set; } = default!;
    [Inject] private BrowserScanStorage Storage { get; set; } = default!;
    [Inject] private HttpClient Http { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private bool ready;
    private bool isBusy;
    private bool showCompatibilityPicker;
    private bool showMatches;
    private string? progress;
    private string? error;
    private string? pendingHash;
    private string? selectedSource;
    private MissingDiscMatches? matches;

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!firstRender) return;
        try
        {
            await Scanner.PreloadAsync(CancellationToken);
            ready = true;
        }
        catch (Microsoft.JSInterop.JSException)
        {
            error = "The folder picker could not be loaded. Reload this page to try again.";
        }
        StateHasChanged();
    }

    private Task ScanAsync() => ScanAsync(false);
    private Task ScanCompatibleAsync() => ScanAsync(true);

    private async Task ScanAsync(bool compatible)
    {
        if (isBusy) return;
        error = null;
        pendingHash = null;
        selectedSource = null;
        matches = null;
        isBusy = true;
        try
        {
            var scan = await Scanner.ScanAndSaveDraftAsync(Navigation.BaseUri,
                StateHasChanged, message => { progress = message; StateHasChanged(); }, CancellationToken,
                isKnownDisc: FindMatchesAsync, saveLocally: true, useCompatibilityPicker: compatible,
                onNativePickerAborted: () => showCompatibilityPicker = true);
            if (scan.Result.Cancelled) return;
            if (!scan.Result.Uploaded || scan.DiscHash == null)
                throw new InvalidOperationException(scan.Result.Error ?? "The disc scan could not be saved.");
            if (matches?.AlreadyInRelease == true)
            {
                showMatches = true;
                return;
            }
            pendingHash = scan.DiscHash;
            if (matches?.Releases.Count > 0)
                showMatches = true;
            else
                await SaveAsync();
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            error = exception.Message;
        }
        finally
        {
            isBusy = false;
            progress = null;
        }
    }

    private async Task<bool> FindMatchesAsync(string hash, CancellationToken cancellationToken)
    {
        var uri = $"api/contribute/missing-disc/matches?mediaType={Uri.EscapeDataString(MediaType!)}&slug={Uri.EscapeDataString(Slug!)}&releaseSlug={Uri.EscapeDataString(ReleaseSlug!)}&hash={Uri.EscapeDataString(hash)}";
        using var response = await Http.GetAsync(uri, cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(DiscScanUploader.ExtractErrorDetail(
                await response.Content.ReadAsStringAsync(cancellationToken), "database lookup"));
        matches = await response.Content.ReadFromJsonAsync<MissingDiscMatches>(cancellationToken)
            ?? throw new InvalidOperationException("The database check returned no result. Please try again.");
        return matches.AlreadyInRelease || matches.Releases.Count > 0;
    }

    private void CloseMatches() => showMatches = false;

    private async Task AcceptAsync(string source)
    {
        selectedSource = source;
        showMatches = false;
        await RetryAsync();
    }

    private async Task RetryAsync()
    {
        if (isBusy) return;
        isBusy = true;
        error = null;
        try { await SaveAsync(); }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            error = exception.Message;
        }
        finally { isBusy = false; }
    }

    private async Task SaveAsync()
    {
        var local = await Storage.GetScanAsync(pendingHash!, CancellationToken)
            ?? throw new InvalidOperationException("The saved scan is unavailable. Select the folder again.");
        var draftUrl = DiscScanContextLoader.DraftUrl(pendingHash!);
        using var saved = await Http.GetAsync(draftUrl, CancellationToken);
        if (saved.StatusCode == HttpStatusCode.NotFound)
        {
            using var upload = await Http.PostAsJsonAsync(draftUrl, local.Draft, CancellationToken);
            await EnsureSuccessAsync(upload);
        }
        else
        {
            await EnsureSuccessAsync(saved);
            var draft = await saved.Content.ReadFromJsonAsync<DiscScanDraft>(CancellationToken);
            if (draft?.Fingerprint != local.Draft.Fingerprint)
                throw new InvalidOperationException("A different saved scan uses this hash. Resume it from My Contributions before continuing.");
        }
        progress = "Preparing disc details...";
        using var result = await Http.PostAsJsonAsync("api/contribute/missing-disc",
            new MissingDiscIntakeRequest(MediaType!, Slug!, ReleaseSlug!, pendingHash!, selectedSource), CancellationToken);
        await EnsureSuccessAsync(result);
        var intake = await result.Content.ReadFromJsonAsync<MissingDiscIntakeResult>(CancellationToken)
            ?? throw new InvalidOperationException("The contribution could not be opened. Your scan is saved; retry to continue.");
        await Storage.RemoveScanAsync(pendingHash!, local.Id, CancellationToken);
        Navigation.NavigateTo(intake.DetailsUrl, forceLoad: true);
    }

    private async Task EnsureSuccessAsync(HttpResponseMessage response)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException(DiscScanUploader.ExtractErrorDetail(
                await response.Content.ReadAsStringAsync(CancellationToken), "disc scan"));
    }
}

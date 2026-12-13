using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using StrawberryShake;
using Syncfusion.Blazor.Inputs;
using System.Text;
using TheDiscDb.Client.Contributions;
using TheDiscDb.Client.Services;

namespace TheDiscDb.Client.Pages.Contribute;

record State(string Text, string IconClassName, bool IsDisabled = false);

[Authorize]
public partial class DiscUpload : CancellableComponentBase
{
    [Parameter]
    public string? ContributionId { get; set; }

    [Parameter]
    public string? DiscId { get; set; }

    [Inject]
    private NavigationManager NavigationManager { get; set; } = null!;

    [Inject]
    private IJSRuntime JSRuntime { get; set; } = null!;

    [Inject]
    private IClipboardService Clipboard { get; set; } = null!;

    [Inject]
    public IContributionClient ContributionClient { get; set; } = default!;

    [Inject]
    private HttpClient HttpClient { get; set; } = null!;

    [Inject]
    private DiscScanUploader ScanUploader { get; set; } = default!;

    [Inject]
    private IConfiguration Configuration { get; set; } = null!;

    private readonly string powershellCommandTemplate = "Invoke-WebRequest -Uri \"{0}\" -Method POST -UseBasicParsing -ContentType \"text/plain\" -Body ((& '{1}' --minlength=0 --robot info disc:{2}) | Out-String)";
    private readonly string bashCommandTemplate = "makemkvcon --minlength=0 --robot info disc:{1} 2>&1 | curl -X POST -H \"Content-Type: text/plain\" --data-binary @- {0}";
    //private readonly string powershellLocalCommandTempalte = "Invoke-WebRequest -Uri \"{0}\" -Method POST -ContentType \"text/plain\" -Body ((Get-Content -Path '{1}') | Out-String)";

    State state = new("Copy", "e-icons e-copy");
    IDiscUploadPageData_MyContributions_Nodes? contribution;

    public string? PowershellCommand => string.Format(powershellCommandTemplate, GetUri(), GetMakeMkvPath(), this.DriveIndex);
    public string? BashCommand => string.Format(bashCommandTemplate, GetUri(), this.DriveIndex);

    public string DriveIndex { get; set; } = "0";

    int selectedIndex = 0;
    private readonly string[] driveIndices = Enumerable.Range(0, 8).Select(i => i.ToString()).ToArray();

    // Only the PowerShell and Bash tabs produce a command, so the copy button and the drive
    // selector that feeds it have nothing to act on anywhere else.
    private bool IsCommandTab => !IsDefaultMode && selectedIndex is PowershellTabIndex or BashTabIndex;

    // Scanning reads the disc in the browser and reports its own progress, so the banner that
    // waits on an upload from somewhere else would only compete with it. Polling continues
    // underneath either way, which is what carries a finished scan on to the next page.
    private bool IsScanTab => IsDefaultMode && selectedIndex == 0;

    private const int PowershellTabIndex = 0;
    private const int BashTabIndex = 1;
    private string GetUri() => $"{NavigationManager.BaseUri}api/contribute/{ContributionId}/discs/{DiscId}/logs";
    private string GetManifestUri() => $"{NavigationManager.BaseUri}api/contribute/{ContributionId}/discs/{DiscId}/manifest";
    private string GetClearErrorUri() => $"{GetUri()}/error";

    private string GetMakeMkvPath() => "C:\\Program Files (x86)\\MakeMKV\\makemkvcon64.exe";

    private CancellationTokenSource? pollCts;
    private TimeSpan spinnerDelay = TimeSpan.FromSeconds(4);
    private TimeSpan pollInterval = TimeSpan.FromSeconds(2);

    private bool showSpinner;
    private string? uploadError;

    private bool isScanning;
    private bool showCompatibilityPicker;
    private string? scanProgress;
    private IReadOnlyList<string> scanWarnings = [];
    private bool scanUploadSucceeded;

    private bool IsDefaultMode => contribution?.IsExistingRelease == true || string.Equals(
        Configuration.GetValue<string>("Contributions:DiscScanMode"),
        "Default",
        StringComparison.OrdinalIgnoreCase);

    protected override async Task OnInitializedAsync()
    {
        if (IsDefaultMode)
        {
            this.selectedIndex = 0;
        }

        StartPolling();

        var response = await this.ContributionClient.DiscUploadPageData.ExecuteAsync(this.ContributionId ?? string.Empty, this.CancellationToken);
        if (response != null && response.IsSuccessResult())
        {
            this.contribution = response.Data!.MyContributions!.Nodes!.FirstOrDefault();
        }
    }

    private void StartPolling()
    {
        StopPolling();
        this.pollCts = CancellationTokenSource.CreateLinkedTokenSource(this.CancellationToken);
        _ = PollUploadStatusAsync(this.pollCts.Token);
    }

    private void StopPolling()
    {
        this.pollCts?.Cancel();
        this.pollCts?.Dispose();
        this.pollCts = null;
    }

    // Waits for the log to arrive from wherever the user ran the command, one request at a time.
    private async Task PollUploadStatusAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(this.spinnerDelay, cancellationToken);
            this.showSpinner = true;
            await InvokeAsync(StateHasChanged);

            var input = new DiscUploadStatusInput { DiscId = this.DiscId ?? string.Empty };
            using var timer = new PeriodicTimer(this.pollInterval);
            do
            {
                IGetDiscUploadStatus_DiscUploadStatus_DiscUploadStatus? uploadStatus = null;
                try
                {
                    var result = await this.ContributionClient.GetDiscUploadStatus.ExecuteAsync(input, cancellationToken);
                    uploadStatus = result.Data?.DiscUploadStatus?.DiscUploadStatus;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Console.WriteLine(ex.Message);
                }

                if (uploadStatus?.LogsUploaded == true)
                {
                    if (!IsDefaultMode && !uploadStatus.ManifestUploaded)
                    {
                        NavigateToScanOffer();
                    }
                    else
                    {
                        NavigateToIdentify();
                    }
                    return;
                }

                if (!string.IsNullOrEmpty(uploadStatus?.LogUploadError))
                {
                    this.uploadError = uploadStatus.LogUploadError;
                    this.showSpinner = false;
                    await InvokeAsync(StateHasChanged);
                    return;
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task CopyTextToClipboard()
    {
        string currentCommand = selectedIndex switch
        {
            BashTabIndex => this.BashCommand ?? string.Empty,
            _ => this.PowershellCommand ?? string.Empty,
        };

        if (!string.IsNullOrEmpty(currentCommand))
        {
            var temp = state;
            state = new("Copied", "e-icons e-circle-check", IsDisabled: true);
            await Clipboard.WriteTextAsync(currentCommand);
            await Task.Delay(TimeSpan.FromSeconds(2), this.CancellationToken);
            state = temp;
        }
    }

    private Task ValueChange(UploadChangeEventArgs args)
        => Upload(args, GetUri(), "text/plain", "log file");

    private Task ManifestValueChange(UploadChangeEventArgs args)
        => Upload(args, GetManifestUri(), "application/json", "disc manifest");

    private async Task CopyCommandToClipboard(string command)
    {
        if (!string.IsNullOrEmpty(command))
        {
            await Clipboard.WriteTextAsync(command);
        }
    }

    private Task CopyPowerShellCommand() => CopyCommandToClipboard(PowershellCommand ?? string.Empty);

    private Task CopyBashCommand() => CopyCommandToClipboard(BashCommand ?? string.Empty);

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            // Warm the interop module up front. An awaited import inside the click handler yields
            // the event loop and drops the browser's transient user activation, which makes the
            // directory picker silently refuse to open.
            await this.ScanUploader.PreloadAsync(this.CancellationToken);
        }
    }

    private Task ScanDiscAsync() => ScanDiscAsync(false);

    private Task ScanDiscWithCompatibilityPickerAsync() => ScanDiscAsync(true);

    private async Task ScanDiscAsync(bool useCompatibilityPicker)
    {
        this.uploadError = null;
        this.scanWarnings = [];
        this.scanProgress = null;
        this.scanUploadSucceeded = false;

        try
        {
            var result = await this.ScanUploader.ScanAndUploadAsync(
                GetManifestUri(),
                MarkScanning,
                ReportScanProgress,
                this.CancellationToken,
                useCompatibilityPicker: useCompatibilityPicker,
                onNativePickerAborted: () => this.showCompatibilityPicker = true);

            this.scanWarnings = result.Warnings;
            if (result.Uploaded)
            {
                this.scanUploadSucceeded = true;
                NavigateToIdentify();
            }
            else if (result.Error is not null)
            {
                this.uploadError = result.Error;
            }
        }
        finally
        {
            this.isScanning = false;
            this.scanProgress = null;
            this.StateHasChanged();
        }
    }

    private void NavigateToIdentify()
        => this.NavigationManager.NavigateTo($"/contribution/{this.ContributionId}/discs/{this.DiscId}/identify", forceLoad: true, replace: true);

    // Phase 1 of the disc scan rollout: once the MakeMKV log is in, offer an optional scan on its own page.
    private void NavigateToScanOffer()
        => this.NavigationManager.NavigateTo($"/contribution/{this.ContributionId}/discs/{this.DiscId}/scan", forceLoad: true, replace: true);

    private void MarkScanning()
    {
        this.isScanning = true;
        this.StateHasChanged();
    }

    private void ReportScanProgress(string message)
    {
        this.scanProgress = message;
        this.InvokeAsync(this.StateHasChanged);
    }

    private async Task Upload(UploadChangeEventArgs args, string uri, string contentType, string description)
    {
        try
        {
            var file = args.Files.FirstOrDefault();
            if (file == null)
            {
                return;
            }

            using var stream = file.File.OpenReadStream(long.MaxValue);
            using var reader = new StreamReader(stream);
            string contents = await reader.ReadToEndAsync(this.CancellationToken);
            var content = new StringContent(contents, Encoding.UTF8, contentType);
            var response = await HttpClient.PostAsync(uri, content, this.CancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(this.CancellationToken);
                uploadError = DiscScanUploader.ExtractErrorDetail(body, description);
                StateHasChanged();
            }
        }
        catch (Exception ex)
        {
            uploadError = $"An unexpected error occurred uploading the {description}.";
            Console.WriteLine(ex.Message);
            StateHasChanged();
        }
    }

    private async Task ResetError()
    {
        this.uploadError = null;
        this.showSpinner = false;
        StopPolling();

        await HttpClient.DeleteAsync(GetClearErrorUri(), this.CancellationToken);

        StartPolling();
    }

    public override void Dispose()
    {
        StopPolling();
        base.Dispose();
    }
}
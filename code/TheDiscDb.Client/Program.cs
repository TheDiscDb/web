using Fantastic.TheMovieDb.Caching.FileSystem;
using HighlightBlazor;
using KristofferStrube.Blazor.FileSystemAccess;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Syncfusion.Blazor;
using Syncfusion.Blazor.Popups;
using TheDiscDb.Client;
using TheDiscDb.Client.Interop;
using TheDiscDb.Client.Services;
using TheDiscDb.OpticalDiscManifest.Generation;
using TheDiscDb.OpticalDiscManifest.Validation;
using TheDiscDb.Services;
using TheDiscDb.Services.Client;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

var syncfusionLicenseKey = builder.Configuration["Syncfusion:LicenseKey"];
if (!string.IsNullOrWhiteSpace(syncfusionLicenseKey))
{
    Syncfusion.Licensing.SyncfusionLicenseProvider.RegisterLicense(syncfusionLicenseKey);
}
builder.Services.AddSyncfusionBlazor();
builder.Services.AddScoped<SfDialogService>();
builder.Services.AddScoped<IUnreadMessagesService, BrowserUnreadMessagesService>();
builder.Services.AddScoped<IContributionProgressService, BrowserContributionProgressService>();

builder.Services.AddHttpClient();
builder.Services.AddScoped(sp => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddScoped<ApiClient>();
builder.Services.Configure<Fantastic.TheMovieDb.TheMovieDbOptions>(builder.Configuration.GetSection("TheMovieDb"));
builder.Services.AddSingleton<IFileSystemCache, NullFileSystemCache>();
builder.Services.AddScoped<Fantastic.TheMovieDb.TheMovieDbClient>();
builder.Services.AddScoped<ExternalSearchDataAdaptor>();

var publicApiKey = builder.Configuration.GetValue<string>("GraphQL:ApiKeyAuthentication:PublicApiKey") ?? string.Empty;

builder.Services
    .AddTheDiscDbClient()
    .ConfigureHttpClient(client =>
    {
        client.BaseAddress = new Uri($"{builder.HostEnvironment.BaseAddress}graphql");
        if (!string.IsNullOrEmpty(publicApiKey))
        {
            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("ApiKey", publicApiKey);
        }
    });

builder.Services
    .AddContributionClient()
    .ConfigureHttpClient(client =>
    {
        client.BaseAddress = new Uri($"{builder.HostEnvironment.BaseAddress}graphql/contributions");
    });

builder.Services.AddFileSystemAccessService();
builder.Services.AddFileSystemAccessServiceInProcess();
builder.Services.AddScoped<DiscDirectoryPicker>();
builder.Services.AddSingleton<OpticalDiscManifestSchemaValidator>();
builder.Services.AddScoped<OpticalDiscManifestGenerator>();
builder.Services.AddScoped<BrowserOpticalDiscManifestScanner>();
builder.Services.AddScoped<DiscScanUploader>();
builder.Services.AddScoped<ContributionDraftStorage>();
builder.Services.AddScoped<BrowserScanStorage>();
builder.Services.AddScoped<DiscScanContextLoader>();
builder.Services.AddScoped<ContributionContinuationService>();
builder.Services.AddScoped<DiscScanHandoff>();

builder.Services.AddScoped<IExternalSearchService, ExternalSearchService>();

builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthenticationStateDeserialization();
builder.Services.AddScoped<IClipboardService, ClipboardService>();
builder.Services.AddHighlight();

await builder.Build().RunAsync();
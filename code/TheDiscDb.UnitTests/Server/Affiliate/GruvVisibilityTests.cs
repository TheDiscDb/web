using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb;
using TheDiscDb.Affiliate;
using TheDiscDb.Components.Controls;
using TheDiscDb.Components.Pages;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Server.Affiliate;

public class GruvVisibilityTests
{
    [Test]
    [Arguments(null, false)]
    [Arguments("false", false)]
    [Arguments("true", true)]
    public async Task GruvLinks_WithoutProvider_AreHiddenAndWarnOnlyWhenEnabled(string? enabled, bool warningExpected)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Gruv:Enabled"] = enabled,
            ["Gruv:Pid"] = "old-publisher",
            ["Gruv:AdvertiserId"] = "old-advertiser",
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var logger = new RecordingLogger();
        var lookup = new RecordingLookup();
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<GruvLinkOptions>(configuration.GetSection("Gruv"));
        services.AddSingleton<ILogger<GruvLinkAvailability>>(logger);
        services.AddSingleton<GruvLinkAvailability>();
        services.AddSingleton<IGruvLinkLookup>(lookup);
        await using var provider = services.BuildServiceProvider();
        var availability = provider.GetRequiredService<GruvLinkAvailability>();

        await Assert.That(availability.IsAvailable).IsFalse();
        await Assert.That(availability.CreateAffiliateUrl("https://gruv.com/products/example")).IsNull();
        await Assert.That(logger.Warnings.Count).IsEqualTo(warningExpected ? 1 : 0);
        if (warningExpected)
        {
            await Assert.That(logger.Warnings[0]).Contains("no affiliate provider");
        }

        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var buttonHtml = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(GruvBuyButton.MediaItemSlug)] = "example",
                [nameof(GruvBuyButton.ReleaseSlug)] = "release"
            });
            return (await renderer.RenderComponentAsync<GruvBuyButton>(parameters)).ToHtmlString();
        });
        var listHtml = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(ReleaseList.Item)] = new MediaItem { Slug = "example", Type = "movie", Title = "Example" },
                [nameof(ReleaseList.Releases)] = new[] { new Release { Slug = "release", Title = "Release", Asin = "B000TEST" } }
            });
            return (await renderer.RenderComponentAsync<ReleaseList>(parameters)).ToHtmlString();
        });

        await Assert.That(buttonHtml).DoesNotContain("href=");
        await Assert.That(listHtml).DoesNotContain("gruv");
        await Assert.That(listHtml).Contains("https://www.amazon.com/dp/B000TEST/");
        await Assert.That(lookup.Calls).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DetailPages_HideGruvAndRetainAmazon(bool enabled)
    {
        var lookup = new RecordingLookup();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddSingleton<CacheHelper>();
        services.Configure<GruvLinkOptions>(options => options.Enabled = enabled);
        services.AddSingleton<GruvLinkAvailability>();
        services.AddSingleton<IGruvLinkLookup>(lookup);
        await using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.MediaItems.Add(new MediaItem
            {
                Slug = "movie",
                Type = "movie",
                Title = "Movie",
                Releases = [new Release { Slug = "release", Title = "Release", Asin = "MOVIEASIN" }]
            });
            db.BoxSets.Add(new Boxset
            {
                Slug = "boxset",
                Title = "Boxset",
                Release = new Release { Slug = "box-release", Title = "Box release", Asin = "BOXASIN" }
            });
            await db.SaveChangesAsync();
        }

        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var (releaseHtml, boxsetHtml) = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var release = await renderer.RenderComponentAsync<ReleaseDetail>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ReleaseDetail.Type)] = "movie",
                    [nameof(ReleaseDetail.Slug)] = "movie",
                    [nameof(ReleaseDetail.ReleaseSlug)] = "release"
                }));
            var boxset = await renderer.RenderComponentAsync<BoxsetDetail>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(BoxsetDetail.Slug)] = "boxset" }));
            return (release.ToHtmlString(), boxset.ToHtmlString());
        });

        await Assert.That(releaseHtml).Contains("https://www.amazon.com/dp/MOVIEASIN/");
        await Assert.That(boxsetHtml).Contains("https://www.amazon.com/dp/BOXASIN/");
        await Assert.That(releaseHtml).DoesNotContain("gruv");
        await Assert.That(boxsetHtml).DoesNotContain("gruv");
        await Assert.That(lookup.Calls).IsEqualTo(0);
    }

    private sealed class RecordingLookup : IGruvLinkLookup
    {
        public int Calls { get; private set; }

        public Task<ReleaseAffiliateLink?> GetAsync(string? mediaItemSlug, string? boxsetSlug, string releaseSlug, CancellationToken ct)
        {
            this.Calls++;
            return Task.FromResult<ReleaseAffiliateLink?>(null);
        }

        public Task PreloadAsync(string? mediaItemSlug, string? boxsetSlug, IReadOnlyCollection<string> releaseSlugs, CancellationToken ct)
        {
            this.Calls++;
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogger : ILogger<GruvLinkAvailability>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                this.Warnings.Add(formatter(state, exception));
            }
        }
    }
}

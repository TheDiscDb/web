using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb;
using TheDiscDb.Affiliate;
using TheDiscDb.Components.Controls;
using TheDiscDb.Components.Pages;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class PartialListIndicatorsTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task ReleaseList_IndicatesReleaseAndDiscIndependentlyWithoutDetails(bool releasePartial, bool discPartial)
    {
        await using var services = CreateServices();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var release = new Release
        {
            Slug = "edition",
            Title = "Edition",
            Partial = releasePartial ? new(ReleasePartialReason.MissingDisc, "Release explanation") : null,
            Discs = [new ReleaseDisc
            {
                Slug = "disc-one",
                Name = "Disc one",
                Disc = new Disc
                {
                    Partial = discPartial ? new(DiscPartialReason.ExtrasOutOfScope, "Disc explanation") : null
                }
            }]
        };
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ReleaseList>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ReleaseList.Item)] = new MediaItem { Slug = "movie", Type = "movie", Title = "Movie" },
                    [nameof(ReleaseList.Releases)] = new[] { release }
                }))).ToHtmlString());

        await Assert.That(html.Contains("title=\"Partial release\"", StringComparison.Ordinal)).IsEqualTo(releasePartial);
        await Assert.That(html.Contains("title=\"Partial disc\"", StringComparison.Ordinal)).IsEqualTo(discPartial);
        await Assert.That(html).DoesNotContain("Release explanation");
        await Assert.That(html).DoesNotContain("Disc explanation");
        await Assert.That(html).DoesNotContain("Extras still need identification");
        await Assert.That(html).DoesNotContain("partial-status");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscLists_ShowOnlyIndicatorWhileReleaseDetailsRemainOnReleasePage(bool boxset)
    {
        await using var services = CreateServices();
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            var disc = new Disc
            {
                Partial = new(DiscPartialReason.ExtrasOutOfScope, "Disc explanation")
            };
            db.MediaItems.Add(new MediaItem
            {
                Slug = "movie", Type = "movie", Title = "Movie",
                Releases = [new Release
                {
                    Slug = "edition", Title = "Edition",
                    Partial = new(ReleasePartialReason.MissingDisc, "Release explanation"),
                    Discs = [new ReleaseDisc { Slug = "disc-one", Name = "Disc one", Disc = disc }]
                }]
            });
            db.BoxSets.Add(new Boxset
            {
                Slug = "boxset", Title = "Boxset",
                Release = new Release
                {
                    Slug = "box-edition", Title = "Box edition",
                    Discs = [new ReleaseDisc { Slug = "disc-one", Name = "Disc one", Disc = disc }]
                }
            });
            await db.SaveChangesAsync();
        }

        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () => boxset
            ? (await renderer.RenderComponentAsync<BoxsetDetail>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(BoxsetDetail.Slug)] = "boxset" }))).ToHtmlString()
            : (await renderer.RenderComponentAsync<ReleaseDetail>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(ReleaseDetail.Type)] = "movie",
                    [nameof(ReleaseDetail.Slug)] = "movie",
                    [nameof(ReleaseDetail.ReleaseSlug)] = "edition"
                }))).ToHtmlString());

        await Assert.That(html).Contains("title=\"Partial disc\"");
        await Assert.That(html).DoesNotContain("Disc explanation");
        await Assert.That(html).DoesNotContain("Extras still need identification");
        await Assert.That(html.Contains("Release explanation", StringComparison.Ordinal)).IsEqualTo(!boxset);
    }

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddSingleton<CacheHelper>();
        services.Configure<GruvLinkOptions>(_ => { });
        services.AddSingleton<GruvLinkAvailability>();
        services.AddSingleton<IGruvLinkLookup, UnusedGruvLookup>();
        return services.BuildServiceProvider();
    }

    private sealed class UnusedGruvLookup : IGruvLinkLookup
    {
        public Task<ReleaseAffiliateLink?> GetAsync(string? mediaItemSlug, string? boxsetSlug, string releaseSlug, CancellationToken ct) =>
            throw new InvalidOperationException("Disabled affiliate links must not be queried.");

        public Task PreloadAsync(string? mediaItemSlug, string? boxsetSlug, IReadOnlyCollection<string> releaseSlugs, CancellationToken ct) =>
            throw new InvalidOperationException("Disabled affiliate links must not be queried.");
    }
}

using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Controls;
using TheDiscDb.Components.Pages;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class PartialsPageTests
{
    [Test]
    public async Task Projection_KeepsSharedDiscStatusAndIdentificationFlagsWithoutTitleGraphs()
    {
        var collection = new ServiceCollection().AddLogging();
        collection.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        await using var services = collection.BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            var identified = new Disc
            {
                Format = "Blu-ray", Partial = new(DiscPartialReason.Other, "<b>Bonus features remain.</b>"),
                Titles = [new Title { Item = new DiscItemReference { Title = "Feature" } }]
            };
            var scanned = new Disc { Format = "UHD", Titles = [new Title { SourceFile = "00001.mpls" }] };
            db.Releases.Add(new Release
            {
                Slug = "edition", Title = "Edition", Year = 2026,
                MediaItem = new MediaItem { Type = "movie", Slug = "film", Title = "Film", FullTitle = "Film (2026)" },
                Partial = new(ReleasePartialReason.MissingDisc, "An additional disc is missing."),
                Discs = [
                    new ReleaseDisc { Index = 1, Slug = "feature", Name = "Feature", Disc = identified },
                    new ReleaseDisc { Index = 2, Name = "Extras", Disc = scanned },
                    new ReleaseDisc { Index = 3, Name = "Shared feature", Disc = identified }
                ]
            });
            await db.SaveChangesAsync();
        }
        await using var read = await factory.CreateDbContextAsync();
        var query = Partials.FilterPublished(read.Releases.AsNoTracking(), "all", null, null);
        var card = await Partials.ProjectCards(query).SingleAsync();

        await Assert.That(card.ParentName).IsEqualTo("Film (2026)");
        await Assert.That(card.Partial!.Reason).IsEqualTo(ReleasePartialReason.MissingDisc);
        await Assert.That(card.Discs.Count).IsEqualTo(3);
        await Assert.That(card.Discs.Single(d => d.Index == 2).NeedsIdentification).IsTrue();
        await Assert.That(card.Discs.Single(d => d.Index == 1).NeedsIdentification).IsFalse();
        await Assert.That(card.Discs.Single(d => d.Index == 3).Partial!.Note).IsEqualTo("<b>Bonus features remain.</b>");
        await Assert.That(read.ChangeTracker.Entries().Any()).IsFalse();
    }

    [Test]
    public async Task Query_TranslatesCombinedBranchesAndProjectsOnlyCardData()
    {
        await using var db = new SqlServerDataContext(new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseSqlServer("Server=localhost;Database=translation-only;Integrated Security=true;TrustServerCertificate=true").Options);
        var query = Partials.FilterPublished(db.Releases.AsNoTracking(), "all", null, null)
            .OrderBy(r => r.MediaItem != null ? r.MediaItem.Title : r.Boxset!.Title)
            .ThenBy(r => r.Slug).ThenBy(r => r.Id).Skip(25).Take(25);
        var sql = Partials.ProjectCards(query).AsSingleQuery().ToQueryString();

        await Assert.That(sql).Contains("UNION");
        await Assert.That(sql).Contains("NOT EXISTS");
        await Assert.That(sql).Contains("OFFSET");
        await Assert.That(sql).DoesNotContain("[SourceFile]");
        await Assert.That(sql).DoesNotContain("[Plot]");
        await Assert.That(sql).DoesNotContain("[SegmentMap]");
    }

    [Test]
    [Arguments("all", null, true, true)]
    [Arguments("missing-discs", null, true, false)]
    [Arguments("declared-incomplete", null, false, true)]
    [Arguments("all", "MissingDisc", true, false)]
    [Arguments("all", "ExtrasOutOfScope", false, true)]
    public async Task Card_ShowsCoverAndOnlyRelevantExistingWorkflows(string category, string? reason, bool missing, bool identify)
    {
        var release = new Release
        {
            Slug = "edition", Title = "Edition", Year = 2026, ImageUrl = "film/edition/front.jpg",
            MediaItem = new MediaItem { Type = "movie", Slug = "film", Title = "Film" },
            Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing"),
            Discs = [new ReleaseDisc
            {
                Index = 2, Name = "Bonus", Disc = new Disc
                {
                    Partial = new(DiscPartialReason.ExtrasOutOfScope, "<b>More extras</b>"),
                    Titles = [new Title { SourceFile = "00001.mpls", Item = new DiscItemReference() }]
                }
            }]
        };
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var html = await RenderAsync<PartialReleaseCard>(services, new()
        {
            [nameof(PartialReleaseCard.Release)] = Partials.ProjectCards(new[] { release }.AsQueryable()).Single(),
            [nameof(PartialReleaseCard.Category)] = category,
            [nameof(PartialReleaseCard.Reason)] = reason
        });

        await Assert.That(html).Contains("/images/film/edition/front.jpg?width=120");
        await Assert.That(html).Contains("Edition (2026) front cover");
        await Assert.That(html).Contains("href=\"/movie/film/releases/edition\"");
        await Assert.That(html.Contains("/edit#add-missing-disc", StringComparison.Ordinal)).IsEqualTo(missing);
        await Assert.That(html.Contains("/discs/2?showAllTitles=true#disc-items", StringComparison.Ordinal)).IsEqualTo(identify);
        await Assert.That(Regex.Count(html, "<a ")).IsEqualTo(1 + (missing ? 1 : 0) + (identify ? 2 : 0));
        await Assert.That(html).DoesNotContain("/complete");
        await Assert.That(html).DoesNotContain("published disc evidence");
        if (identify)
        {
            await Assert.That(html).Contains("&lt;b&gt;More extras&lt;/b&gt;");
        }
    }

    [Test]
    public async Task Card_BoxsetUsesExistingBoxsetDiscRoutes()
    {
        var release = new Release
        {
            Slug = "edition", Boxset = new Boxset { Slug = "collection", Title = "Collection", ImageUrl = "cover.jpg" },
            Discs = [new ReleaseDisc { Index = 3, Disc = new Disc() }]
        };
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var html = await RenderAsync<PartialReleaseCard>(services, new()
        {
            [nameof(PartialReleaseCard.Release)] = Partials.ProjectCards(new[] { release }.AsQueryable()).Single()
        });

        await Assert.That(html).Contains("href=\"/boxset/collection\"");
        await Assert.That(html).Contains("href=\"/boxset/collection/discs/3?showAllTitles=true#disc-items\"");
        await Assert.That(html).DoesNotContain("add-missing-disc");
    }

    [Test]
    [Arguments(1, "Release 01", false, true)]
    [Arguments(2, "Release 26", true, false)]
    [Arguments(999, "Release 26", true, false)]
    public async Task Page_PaginatesPublishedResultsAndPreservesFilters(int requestedPage, string expected, bool previous, bool next)
    {
        var collection = new ServiceCollection().AddLogging();
        collection.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        await using var services = collection.BuildServiceProvider();
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            var media = new MediaItem { Type = "movie", Slug = "film", Title = "Film" };
            for (var index = 1; index <= 26; index++)
            {
                db.Releases.Add(new Release
                {
                    MediaItem = media, Slug = $"edition-{index:00}", Title = $"Release {index:00}",
                    Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing")
                });
            }
            await db.SaveChangesAsync();
        }

        var html = await RenderAsync<TestPartials>(services, new()
        {
            [nameof(TestPartials.RequestedPage)] = requestedPage
        });

        await Assert.That(html).Contains(expected);
        await Assert.That(Regex.Count(html, "<section class=\"card")).IsEqualTo(requestedPage == 1 ? 25 : 1);
        await Assert.That(html).Contains(requestedPage == 1 ? "Page 1 of 2" : "Page 2 of 2");
        await Assert.That(html).Contains("category=all&amp;media=movie&amp;reason=MissingDisc&amp;page=");
        await Assert.That(html.Contains("rel=\"prev\"", StringComparison.Ordinal)).IsEqualTo(previous);
        await Assert.That(html.Contains("rel=\"next\"", StringComparison.Ordinal)).IsEqualTo(next);
        await Assert.That(html).Contains("value=\"all\" selected");
        await Assert.That(html).DoesNotContain("Private drafts");
        await Assert.That(html).DoesNotContain("Missing discs apply to a release");
        await Assert.That(html).DoesNotContain("Choose a reason for");
        await Assert.That(html).DoesNotContain("Showing up to");
    }

    [Test]
    public async Task Pager_LimitsNumberedLinksAndKeepsCurrentPageNonClickable()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var html = await RenderAsync<ResultsPager>(services, new()
        {
            [nameof(ResultsPager.CurrentPage)] = 50,
            [nameof(ResultsPager.TotalPages)] = 100,
            [nameof(ResultsPager.BaseUrl)] = "/partials?category=all"
        });
        await Assert.That(html).Contains("aria-current=\"page\">50</span>");
        await Assert.That(html).Contains("page=1\"");
        await Assert.That(html).Contains("page=100\"");
        await Assert.That(html).Contains("page=48\"");
        await Assert.That(html).Contains("page=52\"");
        await Assert.That(html).DoesNotContain("page=50\"");
        await Assert.That(Regex.Count(html, "<a ")).IsEqualTo(8);
    }

    public sealed class TestPartials : Partials
    {
        [Parameter] public int RequestedPage { get; set; }

        protected override Task OnParametersSetAsync()
        {
            Page = RequestedPage;
            Media = "movie";
            Reason = "MissingDisc";
            return base.OnParametersSetAsync();
        }
    }

    private static async Task<string> RenderAsync<TComponent>(IServiceProvider services, Dictionary<string, object?> parameters)
        where TComponent : IComponent
    {
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<TComponent>(ParameterView.FromDictionary(parameters))).ToHtmlString());
    }
}

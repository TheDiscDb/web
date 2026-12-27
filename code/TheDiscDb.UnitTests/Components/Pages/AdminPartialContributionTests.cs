using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sqids;
using TheDiscDb.Components.Pages.Admin;
using TheDiscDb.Components.Pages.Contribute;
using TheDiscDb.InputModels;
using TheDiscDb.Services;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class AdminPartialContributionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdminNaming_PreservesStoredSlugThenSupportsAutomaticManualAndSuggestedNames(bool release)
    {
        await using var services = CreateServices();
        var id = await SeedAsync(services);
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            var contribution = await db.UserContributions.Include(item => item.Discs).SingleAsync();
            contribution.ReleaseSlug = "stored-custom";
            contribution.Discs.Single().Slug = "stored-custom";
            await db.SaveChangesAsync();
        }
        await using var renderer = CreateRenderer(services);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var page = await RenderAsync(renderer, id, release);
            string Slug() => release ? Field<EditContributionRequest>(page, "request").ReleaseSlug :
                ((UserContributionDisc)page.GetType().GetProperty("Disc", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!).Slug!;
            await Assert.That(Slug()).IsEqualTo("stored-custom");
            var titleMethod = page.GetType().GetMethod(release ? "ReleaseTitleChanged" : "DiscTitleChanged",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            titleMethod.Invoke(page, [new ChangeEventArgs { Value = "Example -- Blu-ray" }]);
            await Assert.That(Slug()).IsEqualTo("example-blu-ray");
            var auto = page.GetType().GetProperty("AutoSlug", BindingFlags.Instance | BindingFlags.NonPublic)!;
            auto.SetValue(page, false);
            titleMethod.Invoke(page, [new ChangeEventArgs { Value = "Example Collector Edition" }]);
            await Assert.That(Slug()).IsEqualTo("example-blu-ray");
            auto.SetValue(page, true);
            await Assert.That(Slug()).IsEqualTo("example-collector-edition");
            page.GetType().GetMethod("ApplyNamingSuggestion", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null);
            await Assert.That(Slug()).IsEqualTo("collector-edition");
            await SaveAsync(page, release);
            await Assert.That(services.GetRequiredService<NavigationManager>().Uri).EndsWith($"/admin/contribution/{id}");
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdminEdit_SavesAndRemovesPartialDeclaration_WithRememberedReason(bool release)
    {
        await using var services = CreateServices();
        var id = await SeedAsync(services);
        await using var renderer = CreateRenderer(services);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            string html = "";
            var page = await RenderAsync(renderer, id, release, value => html = value);
            await Assert.That(html).Contains("Partial Contribution");
            await Assert.That(html).Contains("Mark as partial");
            await Assert.That(html.ToLowerInvariant()).DoesNotContain("declar");
            if (release)
            {
                await Assert.That(html).DoesNotContain("Partial release");
                await Assert.That(html).DoesNotContain("Mark this contribution as partial when physical discs are missing.");
            }
            else
            {
                await Assert.That(html).DoesNotContain("<h3>Partial disc</h3>");
                await Assert.That(html).DoesNotContain("Mark this disc as partial when titles still need identification.");
            }
            var input = Field<PartialDraftInput>(page, "partialInput");
            input.Action = PartialStateAction.Set;
            input.Reason = "Other";
            input.Note = "  Work remains  ";
            await SaveAsync(page, release);

            await using var saved = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
            var contribution = await saved.UserContributions.Include(c => c.Discs).SingleAsync();
            await Assert.That(release ? contribution.PartialAction : contribution.Discs.Single().PartialAction)
                .IsEqualTo(PartialStateAction.Set);
            await Assert.That(release ? contribution.PartialNote : contribution.Discs.Single().PartialNote)
                .IsEqualTo("Work remains");

            input.Action = PartialStateAction.Keep;
            await SaveAsync(page, release);
            saved.ChangeTracker.Clear();
            contribution = await saved.UserContributions.Include(c => c.Discs).SingleAsync();
            await Assert.That(release ? contribution.PartialAction : contribution.Discs.Single().PartialAction)
                .IsEqualTo(PartialStateAction.Keep);
            await Assert.That(release ? contribution.IsPartial : contribution.Discs.Single().IsPartial).IsFalse();
            await Assert.That(release ? contribution.PartialReason : contribution.Discs.Single().PartialReason)
                .IsEqualTo("Other");
            await Assert.That(release ? contribution.PartialNote : contribution.Discs.Single().PartialNote)
                .IsEqualTo("Work remains");
        });

        await using var reopenedRenderer = CreateRenderer(services);
        await reopenedRenderer.Dispatcher.InvokeAsync(async () =>
        {
            var reopened = await RenderAsync(reopenedRenderer, id, release);
            var remembered = Field<PartialDraftInput>(reopened, "partialInput");
            await Assert.That(remembered.Action).IsEqualTo(PartialStateAction.Keep);
            await Assert.That(remembered.Reason).IsEqualTo("Other");
            await Assert.That(remembered.Note).IsEqualTo("Work remains");
        });
    }

    [Test]
    [Arguments(false, PartialStateAction.Set)]
    [Arguments(true, PartialStateAction.Set)]
    [Arguments(false, PartialStateAction.Clear)]
    [Arguments(true, PartialStateAction.Clear)]
    public async Task AdminEdit_RejectsMissingOtherNoteAndUnsupportedClears(bool release, PartialStateAction action)
    {
        await using var services = CreateServices();
        var id = await SeedAsync(services);
        await using var renderer = CreateRenderer(services);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var page = await RenderAsync(renderer, id, release);
            var input = Field<PartialDraftInput>(page, "partialInput");
            input.Action = action;
            input.Reason = "Other";
            input.Note = " ";
            await SaveAsync(page, release);

            await Assert.That(Field<string?>(page, "saveError")).IsNotNull();
            await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
            var contribution = await db.UserContributions.Include(c => c.Discs).SingleAsync();
            await Assert.That(release ? contribution.PartialAction : contribution.Discs.Single().PartialAction)
                .IsEqualTo(PartialStateAction.Keep);
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdminEdit_HidesAndDoesNotApplyUnsupportedPartialChanges(bool release)
    {
        await using var services = CreateServices();
        var id = await SeedAsync(services, unsupported: true);
        await using var renderer = CreateRenderer(services);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            string html = "";
            var page = await RenderAsync(renderer, id, release, value => html = value);
            await Assert.That(html).DoesNotContain("Partial Contribution");
            var input = Field<PartialDraftInput>(page, "partialInput");
            input.Action = PartialStateAction.Set;
            input.Reason = "Other";
            input.Note = "Work remains";
            await SaveAsync(page, release);

            await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
            var contribution = await db.UserContributions.Include(c => c.Discs).SingleAsync();
            await Assert.That(release ? contribution.PartialAction : contribution.Discs.Single().PartialAction)
                .IsEqualTo(PartialStateAction.Keep);
        });
    }

    private static ServiceProvider CreateServices() =>
        TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices(configure: services =>
        {
            services.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            services.AddIdentityCore<TheDiscDbUser>().AddEntityFrameworkStores<SqlServerDataContext>();
            services.AddSingleton(new IdEncoder(new SqidsEncoder<int>()));
            services.AddScoped<IContributionHistoryService, ContributionHistoryService>();
            services.AddSingleton<NavigationManager, AdminTestNavigation>();
        });

    private static TrackNamingPageTests.TestHtmlRenderer CreateRenderer(ServiceProvider services) =>
        new(services, services.GetRequiredService<ILoggerFactory>());

    private static async Task<int> SeedAsync(ServiceProvider services, bool unsupported = false)
    {
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        var contribution = new UserContribution
        {
            UserId = "", MediaType = unsupported ? "boxset" : "Movie", Title = "Example",
            ReleaseTitle = "Edition", ReleaseSlug = "edition", ReleaseDate = DateTimeOffset.UtcNow,
            Status = UserContributionStatus.ReadyForReview,
            Discs = [new UserContributionDisc
            {
                Name = "Blu-ray", Format = "Blu-ray", Slug = "bluray",
                ExistingDiscPath = unsupported ? "movie/19995/edition/bluray" : null
            }]
        };
        db.UserContributions.Add(contribution);
        await db.SaveChangesAsync();
        return contribution.Id;
    }

    private static async Task<ComponentBase> RenderAsync(
        TrackNamingPageTests.TestHtmlRenderer renderer, int id, bool release, Action<string>? html = null)
    {
        ComponentBase? page = null;
        RenderFragment content = builder =>
        {
            builder.OpenComponent(0, release ? typeof(ContributionEdit) : typeof(DiscDetails));
            builder.AddAttribute(1, "ContributionId", id.ToString());
            if (!release) builder.AddAttribute(2, "DiscId", "1");
            builder.AddComponentReferenceCapture(3, value => page = (ComponentBase)value);
            builder.CloseComponent();
        };
        var result = renderer.BeginRenderingComponent(typeof(CascadingValue<string>), ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(CascadingValue<string>.Value)] = "test",
                [nameof(CascadingValue<string>.ChildContent)] = content
            }));
        await result.QuiescenceTask;
        html?.Invoke(result.ToHtmlString());
        return page!;
    }

    private static T Field<T>(ComponentBase page, string name) =>
        (T)page.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static Task SaveAsync(ComponentBase page, bool release) =>
        (Task)page.GetType().GetMethod("HandleValidSubmit", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(page, release ? [new EditContext(new object())] : null)!;

    private sealed class AdminTestNavigation : NavigationManager
    {
        public AdminTestNavigation() => Initialize("https://localhost/", "https://localhost/");
        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }
}

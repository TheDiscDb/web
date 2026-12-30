using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sqids;
using TheDiscDb.Components.Controls;
using TheDiscDb.Data.Changes;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Services.Server;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class PublishedPartialStatusTests
{
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task PublishedStatus_IsCompactAndOnlyAdminsGetTheForm(bool disc, bool admin)
    {
        await using var services = await CreateServicesAsync(admin);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var (html, _) = await RenderAsync(renderer, disc);
            await Assert.That(html).Contains(disc ? "Extras still need identification" : "One or more discs are missing");
            await Assert.That(html).Contains(disc ? "&lt;b&gt;Disc note&lt;/b&gt;" : "&lt;b&gt;Release note&lt;/b&gt;");
            await Assert.That(html).DoesNotContain("card-body");
            await Assert.That(html).DoesNotContain("Current partial status");
            await Assert.That(html).DoesNotContain("Partial status stays in place");
            await Assert.That(html).DoesNotContain("<option value=\"LogsOnlyForOthersToComplete\"");
            await Assert.That(html.Contains("<form", StringComparison.Ordinal)).IsEqualTo(admin);
            await Assert.That(html.Contains("Manage partial status", StringComparison.Ordinal)).IsEqualTo(admin);
            await Assert.That(html.Contains("Submit for review", StringComparison.Ordinal)).IsEqualTo(admin);
            if (admin)
            {
                await Assert.That(html).Contains("<details class=\"my-3\">");
                await Assert.That(html).DoesNotContain("<details open");
            }
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnmarkedPublishedItem_DoesNotShowAnEmptyStatusSection(bool disc)
    {
        await using var services = await CreateServicesAsync(admin: false, marked: false);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var (html, _) = await RenderAsync(renderer, disc);
            await Assert.That(html).DoesNotContain("partial-status");
            await Assert.That(html).DoesNotContain("Not marked partial");
            await Assert.That(html).DoesNotContain("<form");
        });
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task PublishedStatus_RemovalChecksAdministratorRole(bool disc, bool admin)
    {
        await using var services = await CreateServicesAsync(admin);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var (_, component) = await RenderAsync(renderer, disc);
            var request = typeof(PartialDeclarationForm).GetField("request", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(component)!;
            request.GetType().GetProperty("Action")!.SetValue(request, PartialStateAction.Clear);
            await (Task)typeof(PartialDeclarationForm).GetMethod("Submit", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(component, null)!;
        });

        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(admin ? 1 : 0);
        await Assert.That((await db.Releases.SingleAsync()).Partial).IsNotNull();
        await Assert.That((await db.Discs.SingleAsync()).Partial).IsNotNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReleaseCheckbox_DialogCreatesPendingSuggestionWithoutChangingPublishedStatus(bool marked)
    {
        await using var services = await CreateServicesAsync(admin: false, marked);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc: false);
            await Assert.That(rendered.Html).Contains("Mark this release as partial");
            if (marked)
            {
                await Assert.That(rendered.Html).Contains("Suggest a change to the partial reason");
                await Assert.That(rendered.Html).Contains("class=\"icon-btn\" title=\"Suggest a change to the partial reason\"");
            }
            var navigation = services.GetRequiredService<NavigationManager>();
            var originalUri = navigation.Uri;
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.OpenPartialDialog).InvokeAsync();
            await Assert.That(rendered.Root.ToHtmlString()).Contains("role=\"dialog\"");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Choose a reason");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Provide as much detail as you can to help others understand what is missing.");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("required");
            await EventCallback.Factory.Create<ReleasePartialDeclaration>(rendered.Component, rendered.Component.SuggestReleasePartialAsync)
                .InvokeAsync(new(ReleasePartialReason.Other, "A bonus disc is missing"));
            await Assert.That(navigation.Uri).IsEqualTo(originalUri);
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Your edit has been submitted for review.");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Partial status is submitted separately.");
        });

        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        var suggestion = await db.EditSuggestions.Include(s => s.Changes).SingleAsync();
        var change = suggestion.Changes.Single();
        await Assert.That(change.Type).IsEqualTo(ReleasePartialUpdate.Key);
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var proposed = JsonSerializer.Deserialize<ReleasePartialUpdateDetails>(change.ProposedJson, options)!;
        var original = JsonSerializer.Deserialize<ReleasePartialUpdateDetails>(change.OriginalSnapshotJson!, options)!;
        await Assert.That(proposed.Action).IsEqualTo(PartialStateAction.Set);
        await Assert.That(proposed.MediaItemSlug).IsEqualTo(ChangeTestSeed.MediaItemSlug);
        await Assert.That(proposed.ReleaseSlug).IsEqualTo(ChangeTestSeed.ReleaseSlug);
        await Assert.That(proposed.Partial).IsEqualTo(new ReleasePartialDeclaration(ReleasePartialReason.Other, "A bonus disc is missing"));
        await Assert.That(original.Partial).IsEqualTo(marked ? new ReleasePartialDeclaration(ReleasePartialReason.MissingDisc, "<b>Release note</b>") : null);
        await Assert.That((await db.Releases.SingleAsync()).Partial).IsEqualTo(original.Partial);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task PartialCheckbox_CancellingDoesNotSubmitOrLeaveAnUnsavedCheck(bool disc, bool marked)
    {
        await using var services = await CreateServicesAsync(admin: false, marked);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc);
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.OpenPartialDialog).InvokeAsync();
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.CancelPartialDialog).InvokeAsync();
            await Assert.That(rendered.Root.ToHtmlString()).DoesNotContain("role=\"dialog\"");
            await Assert.That(rendered.Root.ToHtmlString().Contains("checked", StringComparison.Ordinal)).IsEqualTo(marked);
            if (disc)
                await rendered.Component.SuggestDiscPartialAsync(new(DiscPartialReason.ExtrasOutOfScope, "Cancelled note"));
            else
                await rendered.Component.SuggestReleasePartialAsync(new(ReleasePartialReason.MissingDisc, "Cancelled note"));
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task PartialSuggestion_RejectsMissingNoteAndUnchangedStatus(bool disc, bool unchanged)
    {
        await using var services = await CreateServicesAsync(admin: false);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc);
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.OpenPartialDialog).InvokeAsync();
            if (disc)
                await EventCallback.Factory.Create<DiscPartialDeclaration>(rendered.Component, rendered.Component.SuggestDiscPartialAsync)
                    .InvokeAsync(unchanged ? new(DiscPartialReason.ExtrasOutOfScope, "<b>Disc note</b>") : new(DiscPartialReason.ExtrasOutOfScope, " "));
            else
                await EventCallback.Factory.Create<ReleasePartialDeclaration>(rendered.Component, rendered.Component.SuggestReleasePartialAsync)
                    .InvokeAsync(unchanged ? new(ReleasePartialReason.MissingDisc, "<b>Release note</b>") : new(ReleasePartialReason.MissingDisc, " "));
            await Assert.That(rendered.Root.ToHtmlString()).Contains("role=\"alert\"");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("role=\"dialog\"");
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DiscCheckbox_CreatesPendingCanonicalDiscSuggestionWithoutChangingPublishedStatus(bool marked)
    {
        await using var services = await CreateServicesAsync(admin: false, marked);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc: true);
            await Assert.That(rendered.Html).Contains("Mark this disc as partial");
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.OpenPartialDialog).InvokeAsync();
            var dialogHtml = rendered.Root.ToHtmlString();
            await Assert.That(dialogHtml).Contains("role=\"dialog\"");
            await Assert.That(dialogHtml).Contains("Extras still need identification");
            await Assert.That(dialogHtml).Contains("Provide as much detail as you can to help others understand what is missing.");
            await Assert.That(dialogHtml).Contains("required");
            await Assert.That(dialogHtml).DoesNotContain("One or more discs are missing");
            await Assert.That(dialogHtml).DoesNotContain("<option value=\"LogsOnlyForOthersToComplete\"");
            await EventCallback.Factory.Create<DiscPartialDeclaration>(rendered.Component, rendered.Component.SuggestDiscPartialAsync)
                .InvokeAsync(new(DiscPartialReason.Other, "The extras still need identifying"));
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        var suggestion = await db.EditSuggestions.Include(s => s.Changes).SingleAsync();
        var change = suggestion.Changes.Single();
        await Assert.That(change.Type).IsEqualTo(DiscPartialUpdate.Key);
        await Assert.That(change.Status).IsEqualTo(EditSuggestionChangeStatus.Pending);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var proposed = JsonSerializer.Deserialize<DiscPartialUpdateDetails>(change.ProposedJson, options)!;
        var original = JsonSerializer.Deserialize<DiscPartialUpdateDetails>(change.OriginalSnapshotJson!, options)!;
        await Assert.That(proposed.Action).IsEqualTo(PartialStateAction.Set);
        await Assert.That(proposed.MediaItemSlug).IsEqualTo(ChangeTestSeed.MediaItemSlug);
        await Assert.That(proposed.ReleaseSlug).IsEqualTo(ChangeTestSeed.ReleaseSlug);
        await Assert.That(proposed.DiscSlug).IsEqualTo(ChangeTestSeed.DiscSlug);
        await Assert.That(proposed.DiscIndex).IsEqualTo(ChangeTestSeed.DiscIndex);
        await Assert.That(proposed.Format).IsEqualTo("Blu-ray");
        await Assert.That(proposed.Partial).IsEqualTo(new DiscPartialDeclaration(DiscPartialReason.Other, "The extras still need identifying"));
        await Assert.That(original.Partial).IsEqualTo(marked ? new DiscPartialDeclaration(DiscPartialReason.ExtrasOutOfScope, "<b>Disc note</b>") : null);
        await Assert.That((await db.Discs.SingleAsync()).Partial).IsEqualTo(original.Partial);
        await Assert.That((await db.Releases.SingleAsync()).Partial).IsEqualTo(marked
            ? new ReleasePartialDeclaration(ReleasePartialReason.MissingDisc, "<b>Release note</b>") : null);
    }

    [Test]
    public async Task FailedContributorDialog_DoesNotMutateAdministratorInputsOrErrors()
    {
        await using var services = await CreateServicesAsync(admin: true);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc: true);
            var fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var request = typeof(PartialDeclarationForm).GetField("request", fields)!.GetValue(rendered.Component)!;
            request.GetType().GetProperty("Note")!.SetValue(request, "Unsaved administrator note");
            typeof(PartialDeclarationForm).GetField("message", fields)!.SetValue(rendered.Component, "Administrator error");
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.OpenPartialDialog).InvokeAsync();
            await EventCallback.Factory.Create<DiscPartialDeclaration>(rendered.Component, rendered.Component.SuggestDiscPartialAsync)
                .InvokeAsync(new(DiscPartialReason.Other, " "));
            await Assert.That(rendered.Root.ToHtmlString()).Contains("role=\"dialog\"");
            await EventCallback.Factory.Create(rendered.Component, rendered.Component.CancelPartialDialog).InvokeAsync();
            await Assert.That(request.GetType().GetProperty("Action")!.GetValue(request)).IsEqualTo(PartialStateAction.Keep);
            await Assert.That(request.GetType().GetProperty("Note")!.GetValue(request)).IsEqualTo("Unsaved administrator note");
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Administrator error");
        });
    }

    [Test]
    public async Task PartialSubmission_KeepsUnsavedReleaseMetadataOnThePage()
    {
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = await CreateServicesAsync(admin: false,
            configure: collection => collection.AddSingleton<IComponentActivator>(activator));
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            RenderFragment content = builder =>
            {
                builder.OpenComponent<PartialDeclarationForm>(0);
                builder.AddAttribute(1, nameof(PartialDeclarationForm.Type), "movie");
                builder.AddAttribute(2, nameof(PartialDeclarationForm.Slug), ChangeTestSeed.MediaItemSlug);
                builder.AddAttribute(3, nameof(PartialDeclarationForm.ReleaseSlug), ChangeTestSeed.ReleaseSlug);
                builder.CloseComponent();
                builder.OpenComponent<TheDiscDb.Components.Pages.ReleaseEditForm>(4);
                builder.AddAttribute(5, nameof(TheDiscDb.Components.Pages.ReleaseEditForm.Type), "movie");
                builder.AddAttribute(6, nameof(TheDiscDb.Components.Pages.ReleaseEditForm.Slug), ChangeTestSeed.MediaItemSlug);
                builder.AddAttribute(7, nameof(TheDiscDb.Components.Pages.ReleaseEditForm.ReleaseSlug), ChangeTestSeed.ReleaseSlug);
                builder.CloseComponent();
            };
            var root = renderer.BeginRenderingComponent(typeof(CascadingValue<string>),
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(CascadingValue<string>.Value)] = "test",
                    [nameof(CascadingValue<string>.ChildContent)] = content
                }));
            await root.QuiescenceTask;
            var metadata = activator.Get<TheDiscDb.Components.Pages.ReleaseEditForm>();
            var request = (TheDiscDb.Components.Pages.EditReleaseRequest)typeof(TheDiscDb.Components.Pages.ReleaseEditForm)
                .GetField("request", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(metadata)!;
            await EventCallback.Factory.Create(metadata, () => request.Title = "Unsaved release title").InvokeAsync();
            var partial = activator.Get<PartialDeclarationForm>();
            var navigation = services.GetRequiredService<NavigationManager>();
            var originalUri = navigation.Uri;
            await EventCallback.Factory.Create(partial, partial.OpenPartialDialog).InvokeAsync();
            await EventCallback.Factory.Create<ReleasePartialDeclaration>(partial, partial.SuggestReleasePartialAsync)
                .InvokeAsync(new(ReleasePartialReason.Other, "Bonus disc missing"));
            await Assert.That(navigation.Uri).IsEqualTo(originalUri);
            await Assert.That(request.Title).IsEqualTo("Unsaved release title");
            await Assert.That(root.ToHtmlString()).Contains("value=\"Unsaved release title\"");
            await Assert.That(root.ToHtmlString()).Contains("Your edit has been submitted for review.");
        });
    }

    [Test]
    public async Task AdministratorLegacyDiscReason_MustSelectReplacementBeforeSubmitting()
    {
        await using var services = await CreateServicesAsync(admin: true);
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using (var database = await factory.CreateDbContextAsync())
        {
            (await database.Discs.SingleAsync()).Partial = new(DiscPartialReason.LogsOnlyForOthersToComplete, "Old note");
            await database.SaveChangesAsync();
        }
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await RenderAsync(renderer, disc: true);
            var fields = BindingFlags.Instance | BindingFlags.NonPublic;
            var request = typeof(PartialDeclarationForm).GetField("request", fields)!.GetValue(rendered.Component)!;
            await Assert.That(request.GetType().GetProperty("DiscReason")!.GetValue(request)).IsNull();
            request.GetType().GetProperty("Action")!.SetValue(request, PartialStateAction.Set);
            request.GetType().GetProperty("Note")!.SetValue(request, "Updated note");
            await EventCallback.Factory.Create(rendered.Component,
                () => (Task)typeof(PartialDeclarationForm).GetMethod("Submit", fields)!.Invoke(rendered.Component, null)!).InvokeAsync();
            await Assert.That(rendered.Root.ToHtmlString()).Contains("Choose a partial identification reason.");
            request.GetType().GetProperty("DiscReason")!.SetValue(request, DiscPartialReason.ExtrasOutOfScope);
            await (Task)typeof(PartialDeclarationForm).GetMethod("Submit", fields)!.Invoke(rendered.Component, null)!;
        });
        await using var verify = await factory.CreateDbContextAsync();
        await Assert.That(await verify.EditSuggestions.CountAsync()).IsEqualTo(1);
        await Assert.That((await verify.Discs.SingleAsync()).Partial!.Reason).IsEqualTo(DiscPartialReason.LogsOnlyForOthersToComplete);
    }

    internal static async Task<ServiceProvider> CreateServicesAsync(
        bool admin, bool marked = true, Action<IServiceCollection>? configure = null)
    {
        var services = TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices(configure: collection =>
        {
            collection.AddMemoryCache();
            collection.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            collection.AddSingleton<CacheHelper>();
            collection.AddIdentityCore<TheDiscDbUser>().AddEntityFrameworkStores<SqlServerDataContext>();
            collection.AddSingleton(new IdEncoder(new SqidsEncoder<int>()));
            collection.AddSingleton<NavigationManager, TestNavigationManager>();
            collection.AddAuthorizationCore(options => options.AddPolicy("Admin", policy => policy.RequireRole(DefaultRoles.Administrator)));
            collection.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider(admin));
            collection.AddCascadingAuthenticationState();
            collection.AddSingleton<IChangeFactory>(new ChangeFactory([
                new ChangeBuilder<ReleasePartialUpdateDetails>(ReleasePartialUpdate.Key, (details, options) => new ReleasePartialUpdate(details, options)),
                new ChangeBuilder<DiscPartialUpdateDetails>(DiscPartialUpdate.Key, (details, options) => new DiscPartialUpdate(details, options))
            ]));
            collection.AddScoped<IEditSuggestionHistoryService, EditSuggestionHistoryService>();
            collection.AddScoped<IEditSuggestionService, EditSuggestionService>();
            collection.AddScoped<IDiscPendingSuggestionService, DiscPendingSuggestionService>();
            configure?.Invoke(collection);
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        var seed = ChangeTestSeed.Seed(db);
        if (marked)
        {
            seed.Release.Partial = new(ReleasePartialReason.MissingDisc, "<b>Release note</b>");
            seed.Disc.Partial = new(DiscPartialReason.ExtrasOutOfScope, "<b>Disc note</b>");
        }
        await db.SaveChangesAsync();
        return services;
    }

    private sealed record RenderedStatus(string Html, PartialDeclarationForm Component)
    {
        public HtmlRootComponent Root { get; init; }
    }

    private static async Task<RenderedStatus> RenderAsync(
        TrackNamingPageTests.TestHtmlRenderer renderer, bool disc)
    {
        PartialDeclarationForm? component = null;
        RenderFragment content = builder =>
        {
            builder.OpenComponent<PartialDeclarationForm>(0);
            builder.AddAttribute(1, nameof(PartialDeclarationForm.Type), "movie");
            builder.AddAttribute(2, nameof(PartialDeclarationForm.Slug), ChangeTestSeed.MediaItemSlug);
            builder.AddAttribute(3, nameof(PartialDeclarationForm.ReleaseSlug), ChangeTestSeed.ReleaseSlug);
            builder.AddAttribute(4, nameof(PartialDeclarationForm.DiscSlugOrIndex), disc ? ChangeTestSeed.DiscSlug : null);
            builder.AddComponentReferenceCapture(5, value => component = (PartialDeclarationForm)value);
            builder.CloseComponent();
        };
        var result = renderer.BeginRenderingComponent(typeof(CascadingValue<string>), ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(CascadingValue<string>.Value)] = "test",
                [nameof(CascadingValue<string>.ChildContent)] = content
            }));
        await result.QuiescenceTask;
        return new(result.ToHtmlString(), component!) { Root = result };
    }

    private sealed class TestAuthenticationStateProvider(bool admin) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() =>
            Task.FromResult(new AuthenticationState(new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, "test-user"),
                new Claim(ClaimTypes.Role, admin ? DefaultRoles.Administrator : DefaultRoles.Contributor)
            ], "test"))));
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");
        protected override void NavigateToCore(string uri, bool forceLoad) => Uri = ToAbsoluteUri(uri).ToString();
    }
}

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using TheDiscDb.Components.Controls;
using TheDiscDb.InputModels;
using TheDiscDb.Components.Pages;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;
using TheDiscDb.Services.EditSuggestions;

namespace TheDiscDb.UnitTests.Components.Pages;

public class DiscEditTests
{
    [Test]
    [Arguments("00005.mpls", "00005/mpls", true)]
    [Arguments("00005.mpls", "00005/mpls", false)]
    [Arguments("1", "1", false)]
    [Arguments("00005.m2ts(3)", "00005/m2ts[3]", false)]
    [Arguments(null, null, false)]
    public async Task ChapterAction_LinksToStandaloneEditor_EvenWithoutExistingNames(
        string? sourceFile, string? titlePath, bool hasChapters)
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false);
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            var title = await db.Set<Title>().Include(t => t.Item).ThenInclude(i => i!.Chapters).SingleAsync();
            title.SourceFile = sourceFile;
            if (!hasChapters)
            {
                title.Item!.Chapters.Clear();
            }
            await db.SaveChangesAsync();
        }

        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), Parameters());
            await root.QuiescenceTask;
            return root.ToHtmlString();
        });

        if (titlePath == null)
        {
            await Assert.That(html).DoesNotContain("/chapters/edit");
        }
        else
        {
            var expectedUrl = $"/movie/{ChangeTestSeed.MediaItemSlug}/releases/{ChangeTestSeed.ReleaseSlug}/discs/{ChangeTestSeed.DiscSlug}/{titlePath}/chapters/edit";
            await Assert.That(html).Contains($"href=\"{expectedUrl}\"");
            await Assert.That(html).Contains("title=\"Edit chapter names (opens separate form)\"");
            await Assert.That(html).Contains("e-icons e-changes-track");
            await Assert.That(html).DoesNotContain("title=\"Name chapters\"");
        }
    }

    [Test]
    public async Task Review_UsesGroupedAdminDiffs_ForEditsAdditionsAndClears()
    {
        IReadOnlyList<DiscDraftChange> changes =
        [
            new("Disc Details", [new("Name", "Old disc", "New disc")], new("disc.fields.update", "{}", "{}")),
            new("Title 3: 00007.m2ts",
                [new("Title", "Old title", "New title"), new("Description", null, "<script>Not markup</script>")],
                new("disc-item.fields.update", "{}", "{}")),
            new("Title 3: 00007.m2ts", [new("Chapter 1", "Opening", "")], new("chapter.update", "{}", "{}")),
            new("Title 3: 00007.m2ts", [new("Audio track 1", "", "Commentary")], new("track.fields.update", "{}", "{}"))
        ];
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = await renderer.RenderComponentAsync<DiscEditReview>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(DiscEditReview.Changes)] = changes }));
            return root.ToHtmlString();
        });

        await Assert.That(html.Split("class=\"json-diff ").Length - 1).IsEqualTo(2);
        await Assert.That(html.Split("diff-removed").Length - 1).IsEqualTo(5);
        await Assert.That(html.Split("diff-added").Length - 1).IsEqualTo(5);
        await Assert.That(html).DoesNotContain("table-warning");
        await Assert.That(html).DoesNotContain("diff-unchanged");
        await Assert.That(html).Contains(">Old title</span>");
        await Assert.That(html).Contains(">New title</span>");
        await Assert.That(html).Contains(">Chapter 1</span>");
        await Assert.That(html).Contains(">Audio track 1</span>");
        await Assert.That(html).Contains(">(empty)</span>");
        await Assert.That(html).Contains("&lt;script&gt;Not markup&lt;/script&gt;");
        await Assert.That(html).DoesNotContain("<script>");
    }

    [Test]
    public async Task DiscWideEdits_PreserveStagingOnReviewBack_AndSubmitOneBundle()
    {
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false,
            configure: collection =>
            {
                collection.AddEditSuggestions();
                collection.AddSingleton<IComponentActivator>(activator);
            });
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), Parameters());
            await root.QuiescenceTask;
            var editor = activator.Get<DiscEdit>();
            var draft = (DiscIdentificationDraft)typeof(DiscEdit).GetField("identification", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            var title = draft.Titles.Single();
            await EventCallback.Factory.Create(editor, () =>
            {
                title.Proposed = title.Proposed with { ItemTitle = "Batch title" };
                title.Chapters.Single().Title = "Batch chapter";
                title.Tracks.Single().Description = "Batch commentary";
            }).InvokeAsync();
            await InvokeAsync(editor, "ShowReview");
            await Assert.That(root.ToHtmlString()).Contains("Batch chapter");
            await Assert.That(root.ToHtmlString()).Contains("Batch commentary");
            await InvokeAsync(editor, "BackToEdit");
            await Assert.That(title.Proposed.ItemTitle).IsEqualTo("Batch title");
            await InvokeAsync(editor, "ShowReview");
            await InvokeAsync(editor, "HandleSubmit");
            await InvokeAsync(editor, "HandleSubmit");
            await Assert.That(services.GetRequiredService<NavigationManager>().Uri).Contains("?editSubmitted=");
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        var suggestion = await db.EditSuggestions.Include(s => s.Changes).SingleAsync();
        await Assert.That(suggestion.Changes.Count).IsEqualTo(3);
        await Assert.That((await db.Set<Title>().Include(t => t.Item).SingleAsync()).Item!.Title).IsEqualTo("Original Item Title");
    }

    [Test]
    public async Task PendingLookupFailure_IsVisibleWithoutDiscardingTheEditor()
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false,
            configure: collection => collection.AddSingleton<IDiscPendingSuggestionService, FailedPendingLookup>());
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), Parameters());
            await root.QuiescenceTask;
            return root.ToHtmlString();
        });
        await Assert.That(html).Contains("Your pending suggestions could not be loaded");
        await Assert.That(html).Contains("Original Disc Name");
        await Assert.That(html).Contains("Review Suggested Changes");
    }

    [Test]
    public async Task FailedSubmission_KeepsStagedValuesAndAllowsReturningToEdit()
    {
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false,
            configure: collection => collection.AddSingleton<IComponentActivator>(activator));
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), Parameters());
            await root.QuiescenceTask;
            var editor = activator.Get<DiscEdit>();
            var draft = (DiscIdentificationDraft)typeof(DiscEdit).GetField("identification", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(editor)!;
            draft.Titles.Single().Proposed = draft.Titles.Single().Proposed with { ItemTitle = "Keep this draft" };
            await InvokeAsync(editor, "ShowReview");
            await InvokeAsync(editor, "HandleSubmit");
            await Assert.That(root.ToHtmlString()).Contains("Something went wrong while submitting");
            await InvokeAsync(editor, "BackToEdit");
            await Assert.That(draft.Titles.Single().Proposed.ItemTitle).IsEqualTo("Keep this draft");
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        await Assert.That(await db.EditSuggestions.CountAsync()).IsEqualTo(0);
    }

    [Test]
    public async Task PartialSubmission_KeepsUnsavedDiscMetadataOnThePage()
    {
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false,
            configure: collection => collection.AddSingleton<IComponentActivator>(activator));
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(
            services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit),
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(DiscEdit.Type)] = "movie",
                    [nameof(DiscEdit.Slug)] = ChangeTestSeed.MediaItemSlug,
                    [nameof(DiscEdit.ReleaseSlug)] = ChangeTestSeed.ReleaseSlug,
                    [nameof(DiscEdit.SlugOrIndex)] = ChangeTestSeed.DiscSlug
                }));
            await root.QuiescenceTask;
            var editor = activator.Get<DiscEdit>();
            var name = typeof(DiscEdit).GetField("editName", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await EventCallback.Factory.Create(editor, () => name.SetValue(editor, "Unsaved disc name")).InvokeAsync();
            var partial = activator.Get<PartialDeclarationForm>();
            var navigation = services.GetRequiredService<NavigationManager>();
            var originalUri = navigation.Uri;
            await EventCallback.Factory.Create(partial, partial.OpenPartialDialog).InvokeAsync();
            await EventCallback.Factory.Create<DiscPartialDeclaration>(partial, partial.SuggestDiscPartialAsync)
                .InvokeAsync(new(DiscPartialReason.Other, "Identification remains"));
            await Assert.That(navigation.Uri).IsEqualTo(originalUri);
            await Assert.That(name.GetValue(editor)).IsEqualTo("Unsaved disc name");
            await Assert.That(root.ToHtmlString()).Contains("value=\"Unsaved disc name\"");
            await Assert.That(root.ToHtmlString()).Contains("Your edit has been submitted for review.");
        });
    }

    [Test]
    [Arguments("Blu-Ray")]
    [Arguments("Blu-ray")]
    [Arguments("blu-ray")]
    [Arguments("4K")]
    [Arguments("UHD")]
    [Arguments("DVD")]
    public async Task FormatDropdown_SelectsStoredFormatWithoutCreatingAnEdit(string format)
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false);
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            (await db.Discs.SingleAsync()).Format = format;
            await db.SaveChangesAsync();
        }

        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DiscEdit.Type)] = "movie",
                [nameof(DiscEdit.Slug)] = ChangeTestSeed.MediaItemSlug,
                [nameof(DiscEdit.ReleaseSlug)] = ChangeTestSeed.ReleaseSlug,
                [nameof(DiscEdit.SlugOrIndex)] = ChangeTestSeed.DiscSlug
            }));
            await root.QuiescenceTask;
            var html = root.ToHtmlString();
            await Assert.That(html).Contains($"<option value=\"{format}\" selected");
            await Assert.That(html).Contains("<button type=\"button\" class=\"btn btn-primary\" disabled");
        });
    }

    private static ParameterView Parameters() => ParameterView.FromDictionary(new Dictionary<string, object?>
    {
        [nameof(DiscEdit.Type)] = "movie",
        [nameof(DiscEdit.Slug)] = ChangeTestSeed.MediaItemSlug,
        [nameof(DiscEdit.ReleaseSlug)] = ChangeTestSeed.ReleaseSlug,
        [nameof(DiscEdit.SlugOrIndex)] = ChangeTestSeed.DiscSlug
    });

    private static Task InvokeAsync(DiscEdit editor, string name) =>
        EventCallback.Factory.Create(editor, async () =>
        {
            var result = typeof(DiscEdit).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(editor, null);
            if (result is Task task)
            {
                await task;
            }
        }).InvokeAsync();

    private sealed class FailedPendingLookup : IDiscPendingSuggestionService
    {
        public Task<IReadOnlyList<DiscPendingSuggestion>> GetAsync(string userId, int discId, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Lookup unavailable");
    }
}

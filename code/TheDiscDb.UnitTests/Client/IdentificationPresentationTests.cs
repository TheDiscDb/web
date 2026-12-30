using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.QuickGrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Client.Controls.Identification;
using TheDiscDb.UnitTests.Components.Pages;

namespace TheDiscDb.UnitTests.Client;

public class IdentificationPresentationTests
{
    [Test]
    public async Task Filters_ComposeSearchAndLengthWithoutHidingUnknownDurationByDefault()
    {
        IdentificationTitleRow[] rows =
        [
            new() { Key = "one", Duration = "00:02:00", Fields = new("Commentary", "Extra", "Director Alice") },
            new() { Key = "two", Duration = "00:20:00", Fields = new("Interview", "Extra", "Alice") },
            new() { Key = "three", Fields = new("Unknown duration", "Other") }
        ];
        await Assert.That(IdentificationPresentation.Filter(rows, "", null, null).Count).IsEqualTo(3);
        var matches = IdentificationPresentation.Filter(rows, "ALICE", 60, 300);
        await Assert.That(matches.Count).IsEqualTo(1);
        await Assert.That(matches[0].Key).IsEqualTo("one");
        await Assert.That(IdentificationPresentation.Filter(rows, "unknown", null, null)[0].Key).IsEqualTo("three");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Filters_OnlyCollapseWhenEnabled(bool collapsible)
    {
        var activator = new AllComponentsActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(IdentificationFilters), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationFilters.Collapsible)] = collapsible
            }));
            await root.QuiescenceTask;
            var html = root.ToHtmlString();
            await Assert.That(html.Contains("class=\"filter-controls\"", StringComparison.Ordinal)).IsEqualTo(!collapsible);
            await Assert.That(html.Contains("aria-expanded=\"false\"", StringComparison.Ordinal)).IsEqualTo(collapsible);
        });
    }

    [Test]
    public async Task NumericSortKeys_UseNumbersNotFormattedText()
    {
        IdentificationTitleRow[] rows =
        [
            new() { Key = "ten", Source = "00010.mpls", SegmentMap = "10,11", Duration = "01:00:00", DisplaySize = "2 GB" },
            new() { Key = "two", Source = "00002.mpls", SegmentMap = "2,3", Duration = "00:09:00", DisplaySize = "900 MB" }
        ];
        await Assert.That(rows.OrderBy(r => IdentificationPresentation.Number(r.Source)).First().Key).IsEqualTo("two");
        await Assert.That(rows.OrderBy(r => IdentificationPresentation.Number(r.SegmentMap)).First().Key).IsEqualTo("two");
        await Assert.That(rows.OrderBy(IdentificationPresentation.Seconds).First().Key).IsEqualTo("two");
        await Assert.That(rows.OrderBy(IdentificationPresentation.Bytes).First().Key).IsEqualTo("two");
        await Assert.That(IdentificationPresentation.Types("movie", "LegacyType")).Contains("LegacyType");
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("  ")]
    public async Task Grid_UsesIdentificationColumnsAndLeavesUnidentifiedNamesBlank(string? unidentifiedName)
    {
        var activator = new AllComponentsActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IdentificationTitleRow[] rows =
            [
                new() { Key = "unnamed", Fields = new(unidentifiedName) },
                new() { Key = "named", Fields = new("A feature", "Extra"), ChapterCount = 3, Comment = "A comment" }
            ];
            var root = renderer.BeginRenderingComponent(typeof(IdentificationTitleGrid), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationTitleGrid.Rows)] = rows
            }));
            await root.QuiescenceTask;
            await Assert.That(activator.Components.OfType<IdentificationFilters>().Single().Collapsible).IsTrue();
            var columns = activator.Components.OfType<ColumnBase<IdentificationTitleRow>>().Select(c => c.Title);
            await Assert.That(string.Join(",", columns)).IsEqualTo("ChapterCount,Display Size,Length,Segment Map,Playlist,Comment,Name,Type,");
            var html = root.ToHtmlString();
            await Assert.That(html).DoesNotContain(">Identify</button>");
            await Assert.That(html.Split("class=\"title-button\"").Length - 1).IsEqualTo(1);
            await Assert.That(html.Split("title=\"Edit identification\"").Length - 1).IsEqualTo(2);
            await Assert.That(html).Contains(">A feature</button>");
        });
    }

    [Test]
    public async Task Grid_NumericSortAndResetKeepFiltersAndStagedRows()
    {
        var activator = new AllComponentsActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IdentificationTitleRow[] rows =
            [
                new() { Key = "large", DisplaySize = "2 GB", Fields = new("Larger", "Extra"), IsStaged = true },
                new() { Key = "small", DisplaySize = "900 MB", Fields = new("Smaller", "Extra") }
            ];
            var root = renderer.BeginRenderingComponent(typeof(IdentificationTitleGrid), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationTitleGrid.Rows)] = rows
            }));
            await root.QuiescenceTask;
            var header = activator.Components.OfType<IdentificationSortHeader>().Single(h => h.Column.Title == "Display Size");
            await header.OnSort.InvokeAsync(header.Column);
            var html = root.ToHtmlString();
            await Assert.That(html.IndexOf("Smaller", StringComparison.Ordinal) < html.IndexOf("Larger", StringComparison.Ordinal)).IsTrue();
            var filters = activator.Components.OfType<IdentificationFilters>().Single();
            await filters.SearchChangedCallback.InvokeAsync("Larger");
            await Assert.That(filters.Search).IsEqualTo("Larger");
            await filters.OnResetSort.InvokeAsync();
            html = root.ToHtmlString();
            await Assert.That(html).Contains("Larger");
            await Assert.That(html).Contains("Staged");
            await Assert.That(html).DoesNotContain("Smaller");
            await filters.SearchChangedCallback.InvokeAsync("");
            html = root.ToHtmlString();
            await Assert.That(html.IndexOf("Larger", StringComparison.Ordinal) < html.IndexOf("Smaller", StringComparison.Ordinal)).IsTrue();
        });
    }

    [Test]
    public async Task ItemDialog_CancelDiscardsDraftAndSaveEmitsDetachedFields()
    {
        var original = new IdentificationFields("Original", "LegacyType", "Keep description", "4", "5");
        IdentificationFields? accepted = null;
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(IdentificationItemDialog), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationItemDialog.Fields)] = original,
                [nameof(IdentificationItemDialog.Visible)] = true,
                [nameof(IdentificationItemDialog.OnSave)] = EventCallback.Factory.Create<IdentificationFields>(this, fields => accepted = fields)
            }));
            await root.QuiescenceTask;
            var dialog = activator.Get<IdentificationItemDialog>();
            ChangeItem(dialog, "TitleChanged", "Cancelled");
            await dialog.CancelAsync();
            await Assert.That(accepted).IsNull();
            await Assert.That(original.Title).IsEqualTo("Original");
            ChangeItem(dialog, "TitleChanged", "Saved");
            await dialog.SaveAsync();
            await Assert.That(accepted!.Title).IsEqualTo("Saved");
            await Assert.That(accepted.Type).IsEqualTo("LegacyType");
            await Assert.That(accepted.Description).IsEqualTo("Keep description");
            await Assert.That(accepted.Season).IsEqualTo("4");
            await Assert.That(original.Title).IsEqualTo("Original");
        });
    }

    [Test]
    public async Task TrackDialog_LabelInputOnlyChangesAcceptedSnapshot()
    {
        IdentificationLabel[] original = [new(0, "Original", "English DTS")];
        IReadOnlyList<IdentificationLabel>? accepted = null;
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(IdentificationTrackDialog), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationTrackDialog.Labels)] = original,
                [nameof(IdentificationTrackDialog.Visible)] = true,
                [nameof(IdentificationTrackDialog.OnSave)] = EventCallback.Factory.Create<IReadOnlyList<IdentificationLabel>>(this, labels => accepted = labels)
            }));
            await root.QuiescenceTask;
            var dialog = activator.Get<IdentificationTrackDialog>();
            var inputs = activator.Get<IdentificationLabelInputs>();
            await inputs.LabelChanged.InvokeAsync(new IdentificationLabel(0, "Cancelled", "English DTS"));
            await dialog.CancelAsync();
            await Assert.That(accepted).IsNull();
            await Assert.That(original[0].Text).IsEqualTo("Original");
            await inputs.LabelChanged.InvokeAsync(new IdentificationLabel(0, "", "English DTS"));
            await dialog.SaveAsync();
            await Assert.That(accepted![0].Text).IsEqualTo("");
            await Assert.That(accepted[0].Index).IsEqualTo(0);
            await Assert.That(accepted[0].Context).IsEqualTo("English DTS");
            await Assert.That(original[0].Text).IsEqualTo("Original");
        });
    }

    [Test]
    public async Task ChapterPaste_ValidatesCountAndPreservesExistingIndices()
    {
        IdentificationLabel[] original = [new(1, "First"), new(3, "Third")];
        IReadOnlyList<IdentificationLabel>? accepted = null;
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = Services(activator);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(IdentificationChapterDialog), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentificationChapterDialog.Labels)] = original,
                [nameof(IdentificationChapterDialog.Visible)] = true,
                [nameof(IdentificationChapterDialog.OnSave)] = EventCallback.Factory.Create<IReadOnlyList<IdentificationLabel>>(this, labels => accepted = labels)
            }));
            await root.QuiescenceTask;
            var dialog = activator.Get<IdentificationChapterDialog>();
            await Assert.That(dialog.ApplyPaste("Only one")).IsFalse();
            await Assert.That(dialog.ApplyPaste("One\n\n")).IsFalse();
            await dialog.SaveAsync();
            await Assert.That(accepted![0].Text).IsEqualTo("First");
            await Assert.That(dialog.ApplyPaste("One\r\nThree\r\n")).IsTrue();
            await dialog.CancelAsync();
            await dialog.SaveAsync();
            await Assert.That(accepted![0].Text).IsEqualTo("First");
            await Assert.That(dialog.ApplyPaste("One\nThree")).IsTrue();
            await dialog.SaveAsync();
            await Assert.That(accepted![0].Text).IsEqualTo("One");
            await Assert.That(accepted[1].Index).IsEqualTo(3);
            await Assert.That(original[1].Text).IsEqualTo("Third");
        });
    }

    private static ServiceProvider Services(IComponentActivator activator) =>
        ContributionIncompleteEditorTests.CreateServices(configure: collection =>
        {
            collection.AddSingleton<IComponentActivator>(activator);
            collection.AddSingleton<NavigationManager, TestNavigationManager>();
        });

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");
        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).ToString();
    }

    private static void ChangeItem(IdentificationItemDialog dialog, string handler, string value) =>
        typeof(IdentificationItemDialog).GetMethod(handler, BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(dialog, [new ChangeEventArgs { Value = value }]);

    private sealed class AllComponentsActivator : IComponentActivator
    {
        public List<IComponent> Components { get; } = [];
        public IComponent CreateInstance(Type componentType)
        {
            var component = (IComponent)Activator.CreateInstance(componentType)!;
            Components.Add(component);
            return component;
        }
    }
}

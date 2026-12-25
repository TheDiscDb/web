using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Controls;
using TheDiscDb.Data.Changes.Partial;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Controls;

public class PartialChangeSummaryTests
{
    [Test]
    [Arguments(false, PartialStateAction.Set)]
    [Arguments(true, PartialStateAction.Set)]
    [Arguments(false, PartialStateAction.Keep)]
    [Arguments(true, PartialStateAction.Keep)]
    [Arguments(false, PartialStateAction.Clear)]
    [Arguments(true, PartialStateAction.Clear)]
    public async Task Summary_ShowsReadableEffectiveStatusAndEscapedNotes(bool disc, PartialStateAction action)
    {
        var html = await RenderAsync(CreateChange(disc, action, marked: true));
        await Assert.That(html).Contains(">Current</th>");
        await Assert.That(html).Contains(">Proposed</th>");
        await Assert.That(html).Contains(disc ? "Extras still need identification" : "One or more discs are missing");
        await Assert.That(html).Contains("Original &lt;b&gt;note&lt;/b&gt;");
        await Assert.That(html).DoesNotContain("<b>note</b>");
        await Assert.That(html).DoesNotContain("partial.reason");
        await Assert.That(html).DoesNotContain("action:");
        if (action == PartialStateAction.Set)
            await Assert.That(html).Contains("Proposed &lt;b&gt;note&lt;/b&gt;");
        else
            await Assert.That(html).DoesNotContain("Proposed &lt;b&gt;note&lt;/b&gt;");
        await Assert.That(html.Contains("Not marked partial", StringComparison.Ordinal))
            .IsEqualTo(action == PartialStateAction.Clear);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Summary_NewDeclarationDoesNotClaimPreviouslyComplete(bool disc)
    {
        var html = await RenderAsync(CreateChange(disc, PartialStateAction.Set, marked: false));
        await Assert.That(html).Contains("Not marked partial");
        await Assert.That(html).Contains(disc ? "Partial identification" : "Missing discs");
        await Assert.That(html).Contains("Proposed &lt;b&gt;note&lt;/b&gt;");
        await Assert.That(html).DoesNotContain("Complete");
    }

    [Test]
    [Arguments(null, "{}")]
    [Arguments("{}", "{")]
    [Arguments("{}", """{"action":"Set","partial":null}""")]
    public async Task Summary_InvalidDetailsShowsAnExplicitError(string? original, string proposed)
    {
        var html = await RenderAsync(new EditSuggestionChange
        {
            Type = ReleasePartialUpdate.Key, OriginalSnapshotJson = original, ProposedJson = proposed
        });
        await Assert.That(html).Contains("role=\"alert\"");
        await Assert.That(html).Contains("saved details are invalid");
        await Assert.That(html).DoesNotContain("<table");
    }

    private static EditSuggestionChange CreateChange(bool disc, PartialStateAction action, bool marked)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        if (disc)
        {
            var original = new DiscPartialUpdateDetails("film", null, "edition", "disc", 1,
                PartialStateAction.Keep, marked ? new(DiscPartialReason.ExtrasOutOfScope, "Original <b>note</b>") : null);
            return new()
            {
                Type = DiscPartialUpdate.Key,
                OriginalSnapshotJson = JsonSerializer.Serialize(original, options),
                ProposedJson = JsonSerializer.Serialize(original with
                {
                    Action = action,
                    Partial = action == PartialStateAction.Clear ? null
                        : new(DiscPartialReason.Other, "Proposed <b>note</b>")
                }, options)
            };
        }

        var release = new ReleasePartialUpdateDetails("film", null, "edition", PartialStateAction.Keep,
            marked ? new(ReleasePartialReason.MissingDisc, "Original <b>note</b>") : null);
        return new()
        {
            Type = ReleasePartialUpdate.Key,
            OriginalSnapshotJson = JsonSerializer.Serialize(release, options),
            ProposedJson = JsonSerializer.Serialize(release with
            {
                Action = action,
                Partial = action == PartialStateAction.Clear ? null
                    : new(ReleasePartialReason.Other, "Proposed <b>note</b>")
            }, options)
        };
    }

    private static async Task<string> RenderAsync(EditSuggestionChange change)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<PartialChangeSummary>(
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(PartialChangeSummary.Change)] = change
                }))).ToHtmlString());
    }
}

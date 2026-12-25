using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Controls;
using TheDiscDb.Components.Pages;
using TheDiscDb.Components.Pages.Contribute;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;
using IncompleteEditor = TheDiscDb.Client.Controls.ContributionIncompleteEditor;
using ContributionPartialAction = TheDiscDb.Client.Contributions.PartialStateAction;

namespace TheDiscDb.UnitTests.Components.Pages;

public class PartialContributionsUiTests
{
    [Test]
    public async Task ZeroIdentifiedItems_UsesPublishedIdentificationNotScanCount()
    {
        var disc = new Disc { Titles = [new Title { SourceFile = "00001.mpls" }, new Title { SourceFile = "00002.mpls" }] };
        await Assert.That(PartialPresentation.NeedsIdentification(disc)).IsTrue();
        disc.Titles.First().Item = new DiscItemReference { Title = "Feature", Type = "MainMovie" };
        await Assert.That(PartialPresentation.NeedsIdentification(disc)).IsFalse();
        await Assert.That(PartialPresentation.NeedsIdentification(null)).IsFalse();
    }

    [Test]
    public async Task Hub_DistinguishesReleaseDeclarationFromDiscWorkAndExcludesUnpublished()
    {
        var missing = PublishedRelease("missing");
        missing.Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing");
        missing.Discs = [new ReleaseDisc { Disc = new Disc { Titles = [new Title { Item = new DiscItemReference() }] } }];
        var zero = PublishedRelease("zero");
        zero.Discs = [new ReleaseDisc { Disc = new Disc { Titles = [new Title { SourceFile = "scan.mpls" }] } }];
        var partial = PublishedRelease("partial");
        partial.Discs = [new ReleaseDisc { Disc = new Disc
        {
            Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified"),
            Titles = [new Title { Item = new DiscItemReference() }]
        } }];
        var orphan = new Release { Slug = "unpublished", Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing") };
        var all = new[] { missing, zero, partial, orphan }.AsQueryable();

        await Assert.That(Partials.FilterPublished(all, "missing-discs", null, null).Single()).IsEqualTo(missing);
        await Assert.That(Partials.FilterPublished(all, "zero-identified", null, null).Single()).IsEqualTo(zero);
        await Assert.That(Partials.FilterPublished(all, "declared-incomplete", null, null).Single()).IsEqualTo(partial);
    }

    [Test]
    public async Task Hub_CanonicalDeclarationAppearsThroughBoxsetReferenceWithoutMissingDiscCta()
    {
        var canonical = new Disc
        {
            Partial = new(DiscPartialReason.LogsOnlyForOthersToComplete, "The uploaded logs still need identification."),
            Titles = [new Title { SourceFile = "00001.mpls" }]
        };
        var movie = PublishedRelease("movie");
        movie.Discs = [new ReleaseDisc { Disc = canonical }];
        var boxset = new Release { Slug = "box-release", Boxset = new Boxset { Slug = "collection" },
            Discs = [new ReleaseDisc { Disc = canonical }] };
        var all = new[] { movie, boxset }.AsQueryable();

        await Assert.That(Partials.FilterPublished(all, "declared-incomplete", null, null).Count()).IsEqualTo(2);
        await Assert.That(Partials.FilterPublished(all, "declared-incomplete", "boxset", null).Single()).IsEqualTo(boxset);
        await Assert.That(PartialPresentation.MissingDiscUrl("boxset", "collection", "box-release")).IsNull();
    }

    [Test]
    public async Task Hub_ReasonFiltersAreContextSpecific()
    {
        var release = PublishedRelease("release");
        release.Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing");
        release.Discs = [new ReleaseDisc { Disc = new Disc { Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified") } }];
        var all = new[] { release }.AsQueryable();

        await Assert.That(Partials.FilterPublished(all, "missing-discs", null, "MissingDisc").Count()).IsEqualTo(1);
        await Assert.That(Partials.FilterPublished(all, "declared-incomplete", null, "ExtrasOutOfScope").Count()).IsEqualTo(1);
        await Assert.That(Partials.FilterPublished(all, "missing-discs", null, "ExtrasOutOfScope").Any()).IsFalse();
        await Assert.That(Partials.FilterPublished(all, "declared-incomplete", null, "999").Any()).IsFalse();
    }

    [Test]
    [Arguments("missing-discs", "MissingDisc")]
    [Arguments("declared-incomplete", "ExtrasOutOfScope")]
    [Arguments("zero-identified", null)]
    [Arguments("all", null)]
    [Arguments("all", "Other")]
    [Arguments("all", "ExtrasOutOfScope")]
    [Arguments("all", "MissingDisc")]
    public async Task Hub_FiltersTranslateToSql(string category, string? reason)
    {
        await using var db = new SqlServerDataContext(new DbContextOptionsBuilder<SqlServerDataContext>()
            .UseSqlServer("Server=localhost;Database=translation-only;Integrated Security=true;TrustServerCertificate=true").Options);
        var sql = Partials.FilterPublished(db.Releases, category, null, reason).ToQueryString();
        await Assert.That(sql).Contains("SELECT");
        await Assert.That(sql).DoesNotContain("Intake");
        await Assert.That(sql).DoesNotContain("UserContribution");
    }

    [Test]
    public async Task MissingDiscLink_UsesExistingReleaseEditFlow()
    {
        await Assert.That(PartialPresentation.MissingDiscUrl("movie", "film", "edition"))
            .IsEqualTo("/movie/film/releases/edition/edit#add-missing-disc");
    }

    [Test]
    [Arguments(null, 3)]
    [Arguments("MissingDisc", 1)]
    [Arguments("ExtrasOutOfScope", 1)]
    [Arguments("Other", 0)]
    [Arguments("999", 0)]
    public async Task Hub_AllCombinesWorkWithoutDuplicatesAndHonorsReason(string? reason, int expected)
    {
        var both = PublishedRelease("both");
        both.Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing");
        both.Discs = [new ReleaseDisc { Disc = new Disc { Partial = new(DiscPartialReason.ExtrasOutOfScope, "Extras remain unidentified") } }];
        var zero = PublishedRelease("zero");
        zero.Discs = [new ReleaseDisc { Disc = new Disc() }];
        var missing = PublishedRelease("missing");
        missing.Partial = new(ReleasePartialReason.OnlyOwnThisFormat, "Only the Blu-ray is available");
        var complete = PublishedRelease("complete");
        complete.Discs = [new ReleaseDisc { Disc = new Disc { Titles = [new Title { Item = new DiscItemReference() }] } }];
        var orphan = new Release { Slug = "orphan", Partial = new(ReleasePartialReason.MissingDisc, "Bonus disc missing") };

        var matches = Partials.FilterPublished(new[] { both, zero, missing, complete, orphan }.AsQueryable(),
            "all", null, reason).ToList();

        await Assert.That(matches.Count).IsEqualTo(expected);
        await Assert.That(matches.Distinct().Count()).IsEqualTo(expected);
        await Assert.That(matches.Contains(complete)).IsFalse();
        await Assert.That(matches.Contains(orphan)).IsFalse();
    }

    [Test]
    public async Task Status_EscapesPublicNoteWithoutRedundantReasonOrSharedDiscInstruction()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(PartialStatus.ReleasePartial)] = new ReleasePartialDeclaration(ReleasePartialReason.Other, "Missing the bonus disc"),
                [nameof(PartialStatus.DiscPartial)] = new DiscPartialDeclaration(DiscPartialReason.Other, "<script>alert('note')</script>"),
                [nameof(PartialStatus.NeedsIdentification)] = true,
            });
            return (await renderer.RenderComponentAsync<PartialStatus>(parameters)).ToHtmlString();
        });

        await Assert.That(html).Contains("Partial identification");
        await Assert.That(html).Contains("Missing the bonus disc");
        await Assert.That(html).DoesNotContain(">Other<");
        await Assert.That(html).Contains("Zero identified items");
        await Assert.That(html).DoesNotContain("Identification is shared by every release that uses this disc.");
        await Assert.That(html).Contains("&lt;script&gt;");
        await Assert.That(html).DoesNotContain("<script>");
        await Assert.That(html).DoesNotContain("href=\"/partials\"");
        await Assert.That(html.ToLowerInvariant()).DoesNotContain("declar");
    }

    [Test]
    [Arguments(ContributionPartialAction.Keep, false, false)]
    [Arguments(ContributionPartialAction.Set, true, false)]
    [Arguments(ContributionPartialAction.Clear, false, false)]
    [Arguments(ContributionPartialAction.Keep, false, true)]
    [Arguments(ContributionPartialAction.Set, true, true)]
    [Arguments(ContributionPartialAction.Clear, false, true)]
    public async Task InlineEditor_InitiallyShowsOnlySavedCheckboxState(ContributionPartialAction action, bool expanded, bool release)
    {
        await using var provider = TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IncompleteEditor.ContributionId)] = "contribution",
                [nameof(IncompleteEditor.DiscId)] = release ? null : "disc",
                [nameof(IncompleteEditor.IsPartial)] = action == ContributionPartialAction.Set,
                [nameof(IncompleteEditor.Reason)] = expanded ? "Other" : null,
                [nameof(IncompleteEditor.Note)] = expanded ? "<b>Missing extras</b>" : null,
            });
            return (await renderer.RenderComponentAsync<IncompleteEditor>(parameters)).ToHtmlString();
        });

        await Assert.That(html).Contains(release ? "Mark this release as partial" : "Mark this disc as partial");
        await Assert.That(html).Contains(release
            ? "aria-label=\"About marking this release as partial\""
            : "aria-label=\"About marking this disc as partial\"");
        await Assert.That(html).Contains("class=\"help-popover__trigger\"");
        await Assert.That(html).Contains("class=\"help-popover__panel\"");
        await Assert.That(html).Contains("aria-expanded=\"false\"");
        await Assert.That(html).Contains(release
            ? "Use this when one or more physical discs are missing from this release."
            : "Use this when some or all titles still need identification.");
        await Assert.That(html).DoesNotContain("incomplete-help");
        await Assert.That(html).DoesNotContain("<select");
        await Assert.That(html.Contains("checked", StringComparison.Ordinal)).IsEqualTo(expanded);
        await Assert.That(html).DoesNotContain("href=");
        await Assert.That(html).DoesNotContain("<textarea");
        await Assert.That(html).DoesNotContain("Unsaved changes");
        await Assert.That(html.Contains("Edit partial reason", StringComparison.Ordinal)).IsEqualTo(expanded);
    }

    [Test]
    [Arguments(ContributionPartialAction.Set, "Yes", false)]
    [Arguments(ContributionPartialAction.Keep, "No", false)]
    [Arguments(ContributionPartialAction.Clear, "No", false)]
    [Arguments(ContributionPartialAction.Keep, "No", true)]
    public async Task DiscList_ShowsDraftPartialStatusInsteadOfLogs(
        ContributionPartialAction action, string expected, bool copied)
    {
        using var handler = new ContributionDiscsHandler(action, copied);
        await using var services = TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices(handler);
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(TheDiscDb.Client.Pages.Contribute.ContributionDiscs.ContributionId)] = "contribution"
            });
            var result = renderer.BeginRenderingComponent(typeof(TheDiscDb.Client.Pages.Contribute.ContributionDiscs), parameters);
            await result.QuiescenceTask;
            return result.ToHtmlString();
        });

        await Assert.That(html).Contains(">Partial</th>");
        await Assert.That(html).Contains($">{expected}</td>");
        await Assert.That(html).DoesNotContain(">Logs</th>");
        await Assert.That(html).Contains("Mark this release as partial");
        if (copied)
        {
            await Assert.That(html).Contains("Copied from matching disc");
            await Assert.That(html).Contains("edition / extras (TMDB 19995)");
        }
    }

    [Test]
    [Arguments(false, "DiscDamagedOrUnreadable", "A disc is damaged or unreadable")]
    [Arguments(true, "OnlyIdentifyingMainFeature", "Only the main feature is identified")]
    public async Task DraftSummary_UsesReadableReasonAndEscapesPublicNote(bool isDisc, string reason, string expected)
    {
        var html = await RenderDraftSummary(PartialStateAction.Set, isDisc, reason, "<b>Public note</b>");

        await Assert.That(html).Contains(expected);
        await Assert.That(html).Contains("Proposed");
        await Assert.That(html).Contains("&lt;b&gt;Public note&lt;/b&gt;");
        await Assert.That(html).DoesNotContain(reason);
        await Assert.That(html.ToLowerInvariant()).DoesNotContain("declar");
        await Assert.That(html).DoesNotContain("every release sharing the canonical disc");
    }

    [Test]
    public async Task ReleaseListDialog_PrefillsSavedReasonAndNote()
    {
        using var handler = new ContributionDiscsHandler(ContributionPartialAction.Keep, copied: false, releaseMarked: true);
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices(handler,
            collection => collection.AddSingleton<IComponentActivator>(activator));
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(TheDiscDb.Client.Pages.Contribute.ContributionDiscs),
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(TheDiscDb.Client.Pages.Contribute.ContributionDiscs.ContributionId)] = "contribution"
                }));
            await root.QuiescenceTask;
            var editor = activator.Get<IncompleteEditor>();
            await Assert.That(editor.Reason).IsEqualTo("MissingDisc");
            await Assert.That(editor.Note).IsEqualTo("Release <b>note</b>");
            await EventCallback.Factory.Create(editor, () => editor.OnMarkedChangedAsync(true)).InvokeAsync();
            var html = root.ToHtmlString();
            await Assert.That(html).Contains("Release &lt;b&gt;note&lt;/b&gt;");
            await Assert.That(html).DoesNotContain("Contribution.PartialNote");
            await Assert.That(html).Contains("class=\"icon-btn\" title=\"Edit partial reason\"");
        });
    }

    [Test]
    public async Task DraftSummary_DoesNotOfferPublishedRemoval()
    {
        var html = await RenderDraftSummary(PartialStateAction.Clear, true, "Other", "Old note");

        await Assert.That(html.Trim()).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DraftSummary_NoChangeRendersNothing(bool isDisc)
    {
        var html = await RenderDraftSummary(PartialStateAction.Keep, isDisc, "Other", "Old note");
        await Assert.That(html.Trim()).IsEmpty();
    }

    [Test]
    [Arguments(PartialStateAction.Set, "Proposed missing discs")]
    public async Task DraftSummary_InReleaseDetails_OmitsDuplicateLabel(PartialStateAction action, string expected)
    {
        var html = await RenderDraftSummary(action, false, "MissingDisc", "Public note", showLabel: false);
        await Assert.That(html).Contains(expected);
        await Assert.That(html).DoesNotContain("<strong>Missing discs");
    }

    [Test]
    [Arguments("")]
    [Arguments("<b>Extras need identification</b>")]
    public async Task DraftSummary_DetailsOnlyShowsReasonAndOptionalEscapedExplanation(string note)
    {
        var html = await RenderDraftSummary(PartialStateAction.Set, true, "OnlyIdentifyingMainFeature", note, detailsOnly: true);

        await Assert.That(html).Contains("Only the main feature is identified");
        await Assert.That(html).DoesNotContain("<strong>Partial identification");
        await Assert.That(html).DoesNotContain("Proposed");
        await Assert.That(html).DoesNotContain("Public note:");
        await Assert.That(html).DoesNotContain("every release");
        if (note.Length > 0)
        {
            await Assert.That(html).Contains("&lt;b&gt;Extras need identification&lt;/b&gt;");
            await Assert.That(html).DoesNotContain("<b>");
        }
        else
        {
            await Assert.That(html).DoesNotContain("public-note");
        }
    }

    [Test]
    [Arguments(PartialStateAction.Keep)]
    [Arguments(PartialStateAction.Clear)]
    public async Task DraftSummary_DetailsOnlyDoesNotShowStaleReasonOrExplanation(PartialStateAction action)
    {
        var html = await RenderDraftSummary(action, true, "Other", "Old explanation", detailsOnly: true);
        await Assert.That(html.Trim()).IsEmpty();
    }

    [Test]
    public async Task PartialFields_UsesCheckboxWithoutPublishedRemovalOption()
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(PartialDraftFields.Input)] = new PartialDraftInput
                {
                    Action = PartialStateAction.Set, Reason = "Other", Note = "More titles need identification"
                },
                [nameof(PartialDraftFields.IsDisc)] = true
            });
            return (await renderer.RenderComponentAsync<PartialDraftFields>(parameters)).ToHtmlString();
        });

        await Assert.That(html).Contains("Mark as partial");
        await Assert.That(html).DoesNotContain("<option value=\"LogsOnlyForOthersToComplete\"");
        await Assert.That(html).Contains("type=\"checkbox\"");
        await Assert.That(html).DoesNotContain("Request removal of partial status");
        await Assert.That(html.ToLowerInvariant()).DoesNotContain("declar");
    }

    private static async Task<string> RenderDraftSummary(
        PartialStateAction action, bool isDisc, string reason, string note, bool showLabel = true, bool detailsOnly = false)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(PartialDraftSummary.Action)] = action,
                [nameof(PartialDraftSummary.IsDisc)] = isDisc,
                [nameof(PartialDraftSummary.Reason)] = reason,
                [nameof(PartialDraftSummary.Note)] = note,
                [nameof(PartialDraftSummary.ShowLabel)] = showLabel,
                [nameof(PartialDraftSummary.DetailsOnly)] = detailsOnly,
            });
            return (await renderer.RenderComponentAsync<PartialDraftSummary>(parameters)).ToHtmlString();
        });
    }

    private static Release PublishedRelease(string slug) => new()
    {
        Slug = slug,
        MediaItem = new MediaItem { Slug = "example", Type = "movie", Title = "Example" }
    };

    private sealed class ContributionDiscsHandler(ContributionPartialAction action, bool copied, bool releaseMarked = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    data = new
                    {
                        __typename = "ContributionQuery",
                        myContributions = new
                        {
                            __typename = "MyContributionsConnection",
                            nodes = new[]
                            {
                                new
                                {
                                    __typename = "UserContribution", id = 1, encodedId = "contribution",
                                    isExistingRelease = false,
                                    partialAction = releaseMarked ? "SET" : "KEEP", isPartial = releaseMarked,
                                    partialReason = releaseMarked ? "MissingDisc" : null,
                                    partialNote = releaseMarked ? "Release <b>note</b>" : null,
                                    year = "2009", releaseTitle = "Edition", releaseSlug = "edition", status = "PENDING",
                                    mediaType = "movie", releaseDate = "2009-01-01T00:00:00Z",
                                    regionCode = "1", title = "Example", asin = "", upc = "",
                                    externalProvider = "TMDB", externalId = "19995",
                                    frontImageUrl = "", backImageUrl = "", created = "2009-01-01T00:00:00Z",
                                    locale = "en-us", boxset = (object?)null,
                                    discs = new[]
                                    {
                                        new
                                        {
                                            __typename = "UserContributionDisc", id = 2, encodedId = "disc",
                                            partialAction = action.ToString().ToUpperInvariant(), isPartial = action == ContributionPartialAction.Set,
                                            partialReason = action == ContributionPartialAction.Set ? "Other" : null,
                                            partialNote = action == ContributionPartialAction.Set ? "Work remains" : null,
                                            index = 1, name = "Blu-ray",
                                            existingDiscPath = copied ? "movie/19995/edition/extras" : null,
                                            logsUploaded = true, format = "Blu-ray", slug = "bluray"
                                        }
                                    }
                                }
                            }
                        }
                    }
                })
            });
    }
}

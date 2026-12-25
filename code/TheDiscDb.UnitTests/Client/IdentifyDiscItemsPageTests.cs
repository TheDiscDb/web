using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Client;
using TheDiscDb.Client.Pages.Contribute;
using TheDiscDb.UnitTests.Components.Pages;

namespace TheDiscDb.UnitTests.Client;

public class IdentifyDiscItemsPageTests
{
    [Test]
    public async Task DraftDiscDialog_PrefillsSavedReasonAndNote()
    {
        using var handler = new DiscHandler(draft: true);
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = ContributionIncompleteEditorTests.CreateServices(handler,
            collection =>
            {
                collection.AddSingleton<IComponentActivator>(activator);
                collection.AddSingleton<IClipboardService, Clipboard>();
                collection.AddTheDiscDbClient().ConfigureHttpClient(
                    client => client.BaseAddress = new Uri("https://localhost/graphql"),
                    builder => builder.ConfigurePrimaryHttpMessageHandler(() => handler));
            });
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(IdentifyDiscItems),
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(IdentifyDiscItems.ContributionId)] = "contribution",
                    [nameof(IdentifyDiscItems.DiscId)] = "disc"
                }));
            await root.QuiescenceTask;
            var editor = activator.Get<TheDiscDb.Client.Controls.ContributionIncompleteEditor>();
            await Assert.That(editor.Reason).IsEqualTo("ExtrasOutOfScope");
            await Assert.That(editor.Note).IsEqualTo("Disc <b>note</b>");
            await EventCallback.Factory.Create(editor, () => editor.OnMarkedChangedAsync(true)).InvokeAsync();
            var html = root.ToHtmlString();
            await Assert.That(html).Contains("Disc &lt;b&gt;note&lt;/b&gt;");
            await Assert.That(html).DoesNotContain("disc.PartialNote");
        });
    }

    [Test]
    public async Task PublishedDiscView_OffersTitleEditsWithoutFilenameOrMisleadingDraftInstructions()
    {
        using var handler = new DiscHandler();
        await using var services = ContributionIncompleteEditorTests.CreateServices(handler, services =>
        {
            services.AddTheDiscDbClient().ConfigureHttpClient(
                client => client.BaseAddress = new Uri("https://localhost/graphql"),
                builder => builder.ConfigurePrimaryHttpMessageHandler(() => handler));
            services.AddSingleton<IClipboardService, Clipboard>();
        });
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(IdentifyDiscItems.ContributionId)] = "contribution",
                [nameof(IdentifyDiscItems.DiscId)] = "disc"
            });
            var result = renderer.BeginRenderingComponent(typeof(IdentifyDiscItems), parameters);
            await result.QuiescenceTask;
            return result.ToHtmlString();
        });

        await Assert.That(html).Contains("Shared disc identification");
        await Assert.That(html).Contains("Suggest edits to this title");
        await Assert.That(html).Contains("/series/example/releases/matching-release/discs/2/00005/mpls/edit");
        await Assert.That(html).Contains("/series/example/releases/matching-release/discs/2/7/-/edit");
        await Assert.That(html).DoesNotContain("wrong-release/discs");
        await Assert.That(html).DoesNotContain("Filename");
        await Assert.That(html).DoesNotContain("generated-output.mkv");
        await Assert.That(html).DoesNotContain("Done Identifying");
        await Assert.That(html).Contains("cannot be edited directly in this draft");
        await Assert.That(html).DoesNotContain("Upload scan or log");
    }

    private sealed class DiscHandler(bool draft = false) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var operation = body.RootElement.GetProperty("operationName").GetString();
            var data = operation switch
            {
                "GetDiscLogs" => """
                    {
                      "discLogs": {
                        "__typename": "DiscLogsPayload",
                        "discLogs": {
                          "__typename": "DiscLogs", "info": null,
                          "disc": {
                            "__typename": "UserContributionDisc", "id": 1, "encodedId": "disc",
                            "contentHash": "MATCH", "format": "Blu-ray", "name": "Disc 1", "slug": "disc-one",
                            "logsUploaded": false, "manifestUploaded": false,
                            "existingDiscPath": "series/example/matching-release/2",
                            "partialAction": "KEEP", "isPartial": false, "partialReason": null, "partialNote": null, "items": []
                          },
                          "contribution": {
                            "__typename": "UserContribution", "id": 1, "encodedId": "contribution",
                            "isExistingRelease": false,
                            "mediaType": "series", "title": "Example", "year": "2015",
                            "releaseTitle": "Draft", "discs": []
                          }
                        },
                        "errors": null
                      }
                    }
                    """,
                "GetDiscDetailByContentHash" => """
                    {
                      "mediaItems": {
                        "__typename": "MediaItemsConnection",
                        "nodes": [{
                          "__typename": "MediaItem", "id": 1, "title": "Example", "year": 2015,
                          "slug": "example", "type": "Series", "imageUrl": null,
                          "externalids": { "__typename": "ExternalIds", "id": 1, "tmdb": "123", "imdb": null },
                          "releases": [
                            {
                              "__typename": "Release", "id": 1, "slug": "wrong-release", "title": "Wrong release", "year": 2015,
                              "discs": [{
                                "__typename": "ReleaseDisc", "id": 1, "index": 1, "slug": "wrong-disc",
                                "name": "Wrong disc", "format": "Blu-ray", "contentHash": "OTHER", "titles": []
                              }]
                            },
                            {
                              "__typename": "Release", "id": 2, "slug": "matching-release", "title": "Matching release", "year": 2015,
                              "discs": [{
                                "__typename": "ReleaseDisc", "id": 2, "index": 2, "slug": null,
                                "name": "Matching disc", "format": "Blu-ray", "contentHash": "match",
                                "globalDiscId": null, "fingerprint": null,
                                "titles": [
                                  {
                                    "__typename": "Title", "id": 1, "index": 0, "sourceFile": "00005.mpls",
                                    "duration": "0:24:42", "displaySize": "4.5 GB", "size": 0,
                                    "segmentMap": "6", "filename": "generated-output.mkv",
                                    "item": {
                                      "__typename": "DiscItemReference", "id": 1, "title": "Pilot",
                                      "type": "Episode", "season": "1", "episode": "1", "chapters": []
                                    }
                                  },
                                  {
                                    "__typename": "Title", "id": 2, "index": 1, "sourceFile": "7",
                                    "duration": "0:01:00", "displaySize": "20 MB", "size": 0,
                                    "segmentMap": "7", "filename": "", "item": null
                                  }
                                ]
                              }]
                            }
                          ]
                        }]
                      }
                    }
                    """,
                "GetExternalDataForContribution" => """
                    {
                      "externalDataForContribution": {
                        "__typename": "ExternalDataForContributionPayload",
                        "externalMetadata": {
                          "__typename": "ExternalMetadata", "id": 1, "title": "Example", "year": 2015, "imageUrl": ""
                        },
                        "errors": null
                      }
                    }
                    """,
                _ => throw new InvalidOperationException($"Unexpected GraphQL operation: {operation}")
            };
            if (draft && operation == "GetDiscLogs")
            {
                var node = JsonNode.Parse(data)!;
                var logs = node["discLogs"]!["discLogs"]!;
                logs["info"] = JsonNode.Parse("""{"__typename":"DiscInfo","titles":[]}""");
                logs["contribution"]!["mediaType"] = "movie";
                var disc = logs["disc"]!;
                disc["existingDiscPath"] = null;
                disc["isPartial"] = true;
                disc["partialAction"] = "SET";
                disc["partialReason"] = "ExtrasOutOfScope";
                disc["partialNote"] = "Disc <b>note</b>";
                data = node.ToJsonString();
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"data":{{data}}}""", Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class Clipboard : IClipboardService
    {
        public ValueTask<string> ReadTextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult("");
        public ValueTask WriteTextAsync(string text, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Client;
using DiscDetail = TheDiscDb.Client.Pages.DiscDetail;

namespace TheDiscDb.UnitTests.Client;

public class DiscDetailPageTests
{
    [Test]
    [Arguments("movie", false)]
    [Arguments("movie", true)]
    [Arguments("series", true)]
    [Arguments("boxset", true)]
    [Arguments("hash", true)]
    public async Task Titles_RespectInitialFilterAndOfferEditsOnlyForUnidentifiedItems(string source, bool showAll)
    {
        using var handler = new DiscHandler(source);
        await using var services = ContributionIncompleteEditorTests.CreateServices(handler, collection =>
        {
            collection.AddTheDiscDbClient().ConfigureHttpClient(
                client => client.BaseAddress = new Uri("https://localhost/graphql"),
                builder => builder.ConfigurePrimaryHttpMessageHandler(() => handler));
            collection.AddSingleton<IClipboardService, Clipboard>();
        });
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = new Dictionary<string, object?>
            {
                [nameof(DiscDetail.Type)] = source == "hash" ? null : source,
                [nameof(DiscDetail.Slug)] = source == "hash" ? null : "example",
                [nameof(DiscDetail.ReleaseSlug)] = source is "hash" or "boxset" ? null : "edition",
                [nameof(DiscDetail.SlugOrIndexString)] = source == "hash" ? null : "2",
                [nameof(DiscDetail.ContentHash)] = source == "hash" ? "MATCH" : null
            };
            if (showAll)
            {
                parameters[nameof(DiscDetail.ShowAllTitles)] = true;
            }
            return (await renderer.RenderComponentAsync<DiscDetail>(ParameterView.FromDictionary(parameters))).ToHtmlString();
        });

        var discUrl = source == "boxset" ? "/boxset/example/discs/2"
            : $"/{(source == "hash" ? "series" : source)}/example/releases/edition/discs/2";
        await Assert.That(html).Contains("Pilot");
        await Assert.That(html).DoesNotContain($"{discUrl}/00001/mpls/edit");
        await Assert.That(html.Contains("00002.mpls", StringComparison.Ordinal)).IsEqualTo(showAll);
        await Assert.That(html.Contains("e-switch-active", StringComparison.Ordinal)).IsEqualTo(showAll);
        await Assert.That(html.Contains($"{discUrl}/00002/mpls/edit", StringComparison.Ordinal)).IsEqualTo(showAll);
        await Assert.That(html.Contains($"{discUrl}/7/-/edit", StringComparison.Ordinal)).IsEqualTo(showAll);
        await Assert.That(html.Contains("title=\"Suggest edits to this title\"", StringComparison.Ordinal)).IsEqualTo(showAll);
    }

    private sealed class DiscHandler(string source) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var operation = body.RootElement.GetProperty("operationName").GetString();
            var mediaType = source == "hash" ? "series" : source;
            var data = operation switch
            {
                "GetDiscDetail" or "GetDiscDetailByContentHash" => $$"""
                    {
                      "mediaItems": {
                        "__typename": "MediaItemsConnection",
                        "nodes": [{
                          "__typename": "MediaItem", "id": 1, "slug": "example", "title": "Example",
                          "type": "{{mediaType}}", "year": 2026, "imageUrl": null,
                          "externalids": { "__typename": "ExternalIds", "id": 8, "tmdb": "123", "imdb": null },
                          "releases": [{{ReleaseJson}}]
                        }]
                      }
                    }
                    """,
                "GetBoxsetDiscs" => $$"""
                    {
                      "boxsets": {
                        "__typename": "BoxsetsConnection",
                        "nodes": [{
                          "__typename": "Boxset", "id": 1, "slug": "example", "title": "Example",
                          "release": {{ReleaseJson}}
                        }]
                      }
                    }
                    """,
                _ => throw new InvalidOperationException($"Unexpected GraphQL operation: {operation}")
            };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent($$"""{"data":{{data}}}""", Encoding.UTF8, "application/json")
            };
        }

        private const string ReleaseJson = """
            {
              "__typename": "Release", "id": 2, "slug": "edition", "title": "Edition", "year": 2026,
              "isbn": null, "locale": null, "regionCode": null, "upc": null, "imageUrl": null,
              "discs": [{
                "__typename": "ReleaseDisc", "id": 3, "index": 2, "slug": null, "name": "Disc 2",
                "format": "Blu-ray", "globalDiscId": null, "fingerprint": null, "contentHash": "MATCH",
                "titles": [
                  {
                    "__typename": "Title", "id": 4, "index": 0, "sourceFile": "00001.mpls",
                    "duration": "0:24:42", "displaySize": "4.5 GB", "size": 0, "segmentMap": "6", "filename": "",
                    "item": {
                      "__typename": "DiscItemReference", "id": 7, "title": "Pilot",
                      "type": "Episode", "season": "1", "episode": "1", "chapters": []
                    }
                  },
                  {
                    "__typename": "Title", "id": 5, "index": 1, "sourceFile": "00002.mpls",
                    "duration": "0:01:00", "displaySize": "20 MB", "size": 0, "segmentMap": "7", "filename": "",
                    "item": null
                  },
                  {
                    "__typename": "Title", "id": 6, "index": 2, "sourceFile": "7",
                    "duration": "0:01:00", "displaySize": "20 MB", "size": 0, "segmentMap": "", "filename": "",
                    "item": null
                  }
                ]
              }]
            }
            """;
    }

    private sealed class Clipboard : IClipboardService
    {
        public ValueTask<string> ReadTextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult("");
        public ValueTask WriteTextAsync(string text, CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
    }
}

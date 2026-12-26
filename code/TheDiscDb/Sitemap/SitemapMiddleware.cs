namespace TheDiscDb.Web.Sitemap;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;

public static class MiddlewareExtensions
{
    public static IApplicationBuilder UseSitemap(this IApplicationBuilder builder) => UseMiddlewareExtensions.UseMiddleware<SitemapMiddleware>(builder, Array.Empty<object>());
}

public class SitemapMiddleware
{
    private const string SitemapNamespace = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const int FlushBatchSize = 128;

    // Matches /sitemap-{stem}.xml (e.g. /sitemap-movies-discs.xml, /sitemap-movies-discs-2.xml),
    // but not the bare "/sitemap.xml" index itself (no leading hyphen there).
    private static readonly Regex CategorySitemapPattern = new(@"^/sitemap-(?<stem>[a-z0-9-]+)\.xml$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly RequestDelegate next;
    private readonly SitemapGenerator generator;
    private readonly IMemoryCache cache;
    private readonly SemaphoreSlim buildLock = new(1, 1);

    public SitemapMiddleware(RequestDelegate next, SitemapGenerator generator, IMemoryCache cache)
    {
        this.next = next ?? throw new ArgumentNullException(nameof(next));
        this.generator = generator ?? throw new ArgumentNullException(nameof(generator));
        this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
    }

    // Holds the paginated, per-category sitemap nodes for a single host, cached for 15 minutes.
    // "PagesByStem" is keyed by the file stem used in /sitemap-{stem}.xml (e.g. "movies-discs",
    // "movies-discs-2"); "OrderedStems" preserves category/page order for the sitemap index.
    private sealed record SitemapCacheEntry(IReadOnlyDictionary<string, IReadOnlyList<SitemapNode>> PagesByStem, IReadOnlyList<string> OrderedStems);

    public async Task InvokeAsync(HttpContext context)
    {
        if (IsSiteMapRequested(context))
        {
            await this.WriteSitemapIndexAsync(context);
        }
        else if (TryGetCategorySitemapStem(context, out string stem))
        {
            await this.WriteCategorySitemapAsync(context, stem);
        }
        else if (IsGroupsSiteMapRequested(context))
        {
            await this.WriteGroupsSitemapAsync(context);
        }
        else if (IsRobotsRequested(context))
        {
            await this.WriteRobotsAsync(context);
        }
        else
        {
            await this.next.Invoke(context);
        }
    }

    private async Task<SitemapCacheEntry> GetOrBuildSitemapCacheAsync(HttpContext context)
    {
        string cacheKey = $"sitemap-pages-{context.Request.Host}";
        return await this.GetOrBuildAsync(cacheKey, context, async () =>
        {
            var categories = await this.generator.BuildByCategory(this.GetSiteBaseUrl(context.Request), context.RequestAborted);

            var pagesByStem = new Dictionary<string, IReadOnlyList<SitemapNode>>(StringComparer.OrdinalIgnoreCase);
            var orderedStems = new List<string>();

            foreach (string category in SitemapCategories.All)
            {
                IReadOnlyList<SitemapNode> nodes = categories.TryGetValue(category, out var categoryNodes)
                    ? categoryNodes
                    : Array.Empty<SitemapNode>();

                foreach (SitemapPage page in SitemapPaginator.Paginate(category, nodes))
                {
                    pagesByStem[page.Stem] = page.Nodes;
                    orderedStems.Add(page.Stem);
                }
            }

            return new SitemapCacheEntry(pagesByStem, orderedStems);
        });
    }

    private async Task<T> GetOrBuildAsync<T>(string cacheKey, HttpContext context, Func<Task<T>> build) where T : class
    {
        if (this.cache.TryGetValue<T>(cacheKey, out var cached) && cached != null)
        {
            return cached;
        }

        // Cache factories are not single-flight; serialize misses and recheck after waiting.
        await this.buildLock.WaitAsync(context.RequestAborted);
        try
        {
            if (this.cache.TryGetValue<T>(cacheKey, out cached) && cached != null)
            {
                return cached;
            }

            var result = await build();
            this.cache.Set(cacheKey, result, TimeSpan.FromMinutes(15));
            return result;
        }
        finally
        {
            this.buildLock.Release();
        }
    }

    private async Task WriteSitemapIndexAsync(HttpContext context)
    {
        SitemapCacheEntry cacheEntry = await this.GetOrBuildSitemapCacheAsync(context);
        string siteBase = this.GetSiteBaseUrl(context.Request);
        await WriteXmlAsync(context, "sitemapindex", async writer =>
        {
            foreach (string stem in cacheEntry.OrderedStems)
            {
                context.RequestAborted.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "sitemap", SitemapNamespace);
                await writer.WriteElementStringAsync(null, "loc", SitemapNamespace, $"{siteBase}/sitemap-{stem}.xml");
                await writer.WriteEndElementAsync();
            }
        });
    }

    private async Task WriteCategorySitemapAsync(HttpContext context, string stem)
    {
        SitemapCacheEntry cacheEntry = await this.GetOrBuildSitemapCacheAsync(context);
        if (!cacheEntry.PagesByStem.TryGetValue(stem, out IReadOnlyList<SitemapNode>? nodes))
        {
            // Unknown stem (e.g. stale/guessed URL) — fall through to normal 404 handling.
            await this.next.Invoke(context);
            return;
        }

        await WriteSitemapXmlAsync(context, nodes);
    }

    private async Task WriteGroupsSitemapAsync(HttpContext context)
    {
        string cacheKey = $"groups-sitemap-{context.Request.Host}";
        var nodes = await this.GetOrBuildAsync(cacheKey, context,
            () => this.generator.BuildGroupsMap(this.GetSiteBaseUrl(context.Request), context.RequestAborted));

        await WriteSitemapXmlAsync(context, nodes);
    }

    private static Task WriteSitemapXmlAsync(HttpContext context, IEnumerable<SitemapNode> nodes)
    {
        return WriteXmlAsync(context, "urlset", async writer =>
        {
            int count = 0;
            foreach (SitemapNode node in nodes)
            {
                context.RequestAborted.ThrowIfCancellationRequested();
                await writer.WriteStartElementAsync(null, "url", SitemapNamespace);
                await writer.WriteElementStringAsync(null, "loc", SitemapNamespace, node.Url);

                if (node.Frequency.HasValue)
                {
                    await writer.WriteElementStringAsync(null, "changefreq", SitemapNamespace, node.Frequency.Value.ToString().ToLowerInvariant());
                }

                if (node.LastModified.HasValue)
                {
                    await writer.WriteElementStringAsync(null, "lastmod", SitemapNamespace,
                        node.LastModified.Value.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
                }

                if (node.Priority.HasValue)
                {
                    await writer.WriteElementStringAsync(null, "priority", SitemapNamespace, node.Priority.Value.ToString(CultureInfo.InvariantCulture));
                }

                await writer.WriteEndElementAsync();
                if (++count % FlushBatchSize == 0)
                {
                    await FlushXmlAsync(writer, context);
                }
            }
        });
    }

    private static async Task WriteXmlAsync(HttpContext context, string rootElement, Func<XmlWriter, Task> writeContent)
    {
        context.RequestAborted.ThrowIfCancellationRequested();
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/xml";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        await using var writer = XmlWriter.Create(context.Response.Body, new XmlWriterSettings
        {
            Async = true,
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            CloseOutput = false,
            WriteEndDocumentOnClose = false
        });

        await writer.WriteStartDocumentAsync();
        await writer.WriteStartElementAsync(null, rootElement, SitemapNamespace);
        await FlushXmlAsync(writer, context);
        await writeContent(writer);
        context.RequestAborted.ThrowIfCancellationRequested();
        await writer.WriteEndElementAsync();
        await writer.WriteEndDocumentAsync();
        await FlushXmlAsync(writer, context);
    }

    private static async Task FlushXmlAsync(XmlWriter writer, HttpContext context)
    {
        context.RequestAborted.ThrowIfCancellationRequested();
        await writer.FlushAsync();
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    private Task WriteRobotsAsync(HttpContext context)
    {
        // These paths all require an authenticated user ([Authorize]) and, when crawled while
        // signed out, return a 302 to the login page — which Search Console flags as
        // "Page with redirect". Keep crawlers off them entirely rather than relying on noindex,
        // since the redirect happens before any page content (and any noindex tag) is served.
        string content = $"User-agent: *\r\nAllow: /\r\nDisallow: /*/edit\r\nDisallow: /admin/\r\nDisallow: /admin\r\nDisallow: /contribute/\r\nDisallow: /contribution/\r\nDisallow: /changes/my\r\nSitemap: {this.GetSitemapUrl(context.Request)}\r\nSitemap: {this.GetGroupsSitemapUrl(context.Request)}";
        return WriteStringContentAsync(context, content, "text/plain");
    }

    private string GetSitemapUrl(HttpRequest contextRequest) => this.GetSiteBaseUrl(contextRequest) + "/sitemap.xml";
    private string GetGroupsSitemapUrl(HttpRequest contextRequest) => this.GetSiteBaseUrl(contextRequest) + "/groups.xml";

    private static bool IsSiteMapRequested(HttpContext context)
    {
        if (!context.Request.Path.HasValue)
        {
            return false;
        }

        return context.Request.Path.Value.Equals("/sitemap.xml", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetCategorySitemapStem(HttpContext context, out string stem)
    {
        stem = string.Empty;
        if (!context.Request.Path.HasValue)
        {
            return false;
        }

        Match match = CategorySitemapPattern.Match(context.Request.Path.Value);
        if (!match.Success)
        {
            return false;
        }

        stem = match.Groups["stem"].Value;
        return true;
    }

    private static bool IsGroupsSiteMapRequested(HttpContext context)
    {
        if (!context.Request.Path.HasValue)
        {
            return false;
        }

        return context.Request.Path.Value.Equals("/groups.xml", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsRobotsRequested(HttpContext context)
    {
        if (!context.Request.Path.HasValue)
        {
            return false;
        }

        return context.Request.Path.Value.Equals("/robots.txt", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WriteStringContentAsync(HttpContext context, string content, string contentType)
    {
        context.Response.StatusCode = 200;
        context.Response.ContentType = contentType;
        await context.Response.WriteAsync(content, context.RequestAborted);
    }

    private string GetSiteBaseUrl(HttpRequest request)
    {
        return string.Format("{0}://{1}{2}", request.Scheme, request.Host, request.PathBase);
    }
}

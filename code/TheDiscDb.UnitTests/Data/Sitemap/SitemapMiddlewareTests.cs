namespace TheDiscDb.UnitTests.Data.Sitemap;

using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;
using TheDiscDb.Web.Sitemap;

public class SitemapMiddlewareTests
{
    [Test]
    [Arguments("/sitemap.xml", "sitemapindex")]
    [Arguments("/sitemap-movies.xml", "urlset")]
    [Arguments("/groups.xml", "urlset")]
    public async Task XmlResponses_FlushBeforeEntries_AndStreamBoundedBatches(string path, string root)
    {
        var factory = new GatedFactory();
        factory.Proceed.TrySetResult(true);
        await using (var db = factory.CreateDbContext())
        {
            for (int index = 0; index < 300; index++)
            {
                db.MediaItems.Add(new MediaItem { Type = "Movie", Slug = $"movie-{index}", Title = $"Movie {index}" });
                db.Groups.Add(new Group { Slug = $"group-{index}" });
            }
            await db.SaveChangesAsync();
        }

        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var context = CreateContext(path);
        await context.Response.Body.DisposeAsync();
        await using var body = new StreamingResponseBody();
        context.Response.Body = body;

        var response = middleware.InvokeAsync(context);
        try
        {
            await body.FirstFlush.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await Assert.That(response.IsCompleted).IsFalse();
            await Assert.That(body.Content).Contains($"<{root}");
            await Assert.That(body.Content).DoesNotContain("<loc>");
            await Assert.That(body.Content).DoesNotContain($"</{root}>");
        }
        finally
        {
            body.Proceed.TrySetResult(true);
            await response;
        }

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var xml = XDocument.Parse(body.Content);
        await Assert.That(xml.Root!.Name).IsEqualTo(ns + root);
        await Assert.That(xml.Root.Elements().Count()).IsEqualTo(root == "urlset" ? 300 : SitemapCategories.All.Count);
        await Assert.That(body.CanWrite).IsTrue();
        if (root == "urlset")
        {
            await Assert.That(body.UrlCountsAtFlush.Contains(128)).IsTrue();
            await Assert.That(body.UrlCountsAtFlush.Contains(256)).IsTrue();
            int previous = 0;
            foreach (int count in body.UrlCountsAtFlush)
            {
                await Assert.That(count - previous <= 128).IsTrue();
                previous = count;
            }
        }

        var cachedContext = CreateContext(path);
        await middleware.InvokeAsync(cachedContext);
        await Assert.That(ReadResponse(cachedContext)).IsEqualTo(body.Content);
        await Assert.That(factory.Builds).IsEqualTo(1);
        await cachedContext.Response.Body.DisposeAsync();
    }

    [Test]
    public async Task CancelledResponse_StopsStreaming_WithoutCompletingTheDocument()
    {
        var factory = new GatedFactory();
        factory.Proceed.TrySetResult(true);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var context = CreateContext("/sitemap-leaderboard.xml");
        await context.Response.Body.DisposeAsync();
        await using var body = new StreamingResponseBody();
        using var cancellation = new CancellationTokenSource();
        context.Response.Body = body;
        context.RequestAborted = cancellation.Token;

        var response = middleware.InvokeAsync(context);
        try
        {
            await body.FirstFlush.Task.WaitAsync(TimeSpan.FromSeconds(5));
            cancellation.Cancel();
        }
        finally
        {
            body.Proceed.TrySetResult(true);
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => response);
        await Assert.That(body.Content).DoesNotContain("<loc>");
        await Assert.That(body.Content).DoesNotContain("</urlset>");
        await Assert.That(body.CanWrite).IsTrue();
    }

    [Test]
    public async Task CachedGroupNodes_PreserveXmlValues_UsingUtf8AndInvariantNumbers()
    {
        var factory = new GatedFactory();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        const string url = "https://example.com/g/café?one=1&two=<two>";
        var modified = new DateTime(2026, 12, 14, 12, 30, 0, DateTimeKind.Utc);
        cache.Set<IEnumerable<SitemapNode>>("groups-sitemap-example.com",
        [
            new SitemapNode { Url = url, Frequency = SitemapFrequency.Weekly, Priority = 0.7, LastModified = modified },
            new SitemapNode { Url = "https://example.com/g/other" }
        ]);
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var context = CreateContext("/groups.xml");
        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            await middleware.InvokeAsync(context);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }

        string content = ReadResponse(context);
        var xml = XDocument.Parse(content);
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        var entries = xml.Root!.Elements(ns + "url").ToArray();
        await Assert.That(xml.Declaration!.Encoding).IsEqualTo("utf-8");
        await Assert.That(content.StartsWith("<?xml", StringComparison.Ordinal)).IsTrue();
        await Assert.That(entries[0].Element(ns + "loc")!.Value).IsEqualTo(url);
        await Assert.That(entries[0].Element(ns + "changefreq")!.Value).IsEqualTo("weekly");
        await Assert.That(entries[0].Element(ns + "priority")!.Value).IsEqualTo("0.7");
        await Assert.That(entries[0].Element(ns + "lastmod")!.Value)
            .IsEqualTo(modified.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:sszzz", CultureInfo.InvariantCulture));
        await Assert.That(entries[1].Elements().Count()).IsEqualTo(1);
        await Assert.That(factory.Builds).IsEqualTo(0);
        await context.Response.Body.DisposeAsync();
    }

    [Test]
    [Arguments("/sitemap.xml", "/sitemap-movies.xml")]
    [Arguments("/groups.xml", "/groups.xml")]
    public async Task ConcurrentCacheMisses_ShareOneBuild(string firstPath, string otherPath)
    {
        var factory = new GatedFactory();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var contexts = Enumerable.Range(0, 12)
            .Select(index => CreateContext(index == 0 ? firstPath : otherPath)).ToArray();
        var first = middleware.InvokeAsync(contexts[0]);
        await factory.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var requests = new[] { first }.Concat(contexts.Skip(1).Select(middleware.InvokeAsync)).ToArray();
        try
        {
            await Assert.That(factory.Builds).IsEqualTo(1);
        }
        finally
        {
            factory.Proceed.TrySetResult(true);
            await Task.WhenAll(requests);
        }
        await Assert.That(factory.Builds).IsEqualTo(1);
        foreach (var context in contexts)
        {
            await Assert.That(context.Response.StatusCode).IsEqualTo(200);
            await Assert.That(context.Response.ContentType).IsEqualTo("application/xml");
            var xml = XDocument.Parse(ReadResponse(context));
            await Assert.That(xml.Root!.Name.LocalName)
                .IsEqualTo(context.Request.Path == "/sitemap.xml" ? "sitemapindex" : "urlset");
            await context.Response.Body.DisposeAsync();
        }
    }

    [Test]
    public async Task CancelledWaiter_DoesNotCancelTheSharedBuild()
    {
        var factory = new GatedFactory();
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var firstContext = CreateContext("/sitemap.xml");
        var first = middleware.InvokeAsync(firstContext);
        await factory.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var waiterContext = CreateContext("/sitemap-movies.xml");
        waiterContext.RequestAborted = cancellation.Token;
        var waiter = middleware.InvokeAsync(waiterContext);
        try
        {
            cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => waiter);
            await Assert.That(first.IsCompleted).IsFalse();
            await Assert.That(factory.Builds).IsEqualTo(1);
        }
        finally
        {
            factory.Proceed.TrySetResult(true);
            await first;
            await firstContext.Response.Body.DisposeAsync();
            await waiterContext.Response.Body.DisposeAsync();
        }
    }

    [Test]
    public async Task FailedBuild_IsRetried_AndHostCachesStaySeparate()
    {
        var factory = new GatedFactory { FailFirst = true };
        factory.Proceed.TrySetResult(true);
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var middleware = new SitemapMiddleware(_ => Task.CompletedTask, new SitemapGenerator(factory), cache);
        var failedContext = CreateContext("/sitemap.xml");
        await Assert.ThrowsAsync<InvalidOperationException>(() => middleware.InvokeAsync(failedContext));
        var successContext = CreateContext("/sitemap.xml");
        await middleware.InvokeAsync(successContext);
        await Assert.That(factory.Builds).IsEqualTo(2);
        var cachedContext = CreateContext("/sitemap-movies.xml");
        await middleware.InvokeAsync(cachedContext);
        await Assert.That(factory.Builds).IsEqualTo(2);
        var otherHostContext = CreateContext("/sitemap.xml", "other.example");
        await middleware.InvokeAsync(otherHostContext);
        await Assert.That(factory.Builds).IsEqualTo(3);
        await Assert.That(ReadResponse(otherHostContext)).Contains("https://other.example/sitemap-movies.xml");
        await Assert.That(ReadResponse(otherHostContext)).DoesNotContain("https://example.com/");
        foreach (var context in new[] { failedContext, successContext, cachedContext, otherHostContext })
        {
            await context.Response.Body.DisposeAsync();
        }
    }

    private static DefaultHttpContext CreateContext(string path, string host = "example.com")
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Host = new HostString(host);
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static string ReadResponse(HttpContext context) =>
        Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());

    private sealed class StreamingResponseBody : Stream
    {
        private readonly MemoryStream buffer = new();
        public TaskCompletionSource<bool> FirstFlush { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Proceed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<int> UrlCountsAtFlush { get; } = [];
        public string Content => Encoding.UTF8.GetString(buffer.ToArray());
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => buffer.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UrlCountsAtFlush.Add(Content.Split("<url>", StringSplitOptions.None).Length - 1);
            if (FirstFlush.TrySetResult(true))
            {
                await Proceed.Task.WaitAsync(cancellationToken);
            }
        }

        public override Task WriteAsync(byte[] bytes, int offset, int count, CancellationToken cancellationToken) =>
            buffer.WriteAsync(bytes, offset, count, cancellationToken);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
            buffer.WriteAsync(bytes, cancellationToken);

        public override void Flush() => throw new InvalidOperationException("Response I/O must be asynchronous.");
        public override void Write(byte[] bytes, int offset, int count) => throw new InvalidOperationException("Response I/O must be asynchronous.");
        public override int Read(byte[] bytes, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                buffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    private sealed class GatedFactory : IDbContextFactory<SqlServerDataContext>
    {
        private readonly string databaseName = Guid.NewGuid().ToString();
        private int builds;
        public int Builds => Volatile.Read(ref builds);
        public bool FailFirst { get; init; }
        public TaskCompletionSource<bool> Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Proceed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public SqlServerDataContext CreateDbContext() =>
            new(new DbContextOptionsBuilder<SqlServerDataContext>().UseInMemoryDatabase(databaseName).Options);

        public async Task<SqlServerDataContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref builds) == 1)
            {
                Entered.TrySetResult(true);
                await Proceed.Task.WaitAsync(cancellationToken);
                if (FailFirst)
                {
                    throw new InvalidOperationException("Test sitemap generation failure.");
                }
            }
            return CreateDbContext();
        }
    }
}

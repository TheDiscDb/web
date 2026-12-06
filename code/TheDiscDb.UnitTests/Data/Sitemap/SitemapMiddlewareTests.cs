namespace TheDiscDb.UnitTests.Data.Sitemap;

using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using TheDiscDb.Web.Data;
using TheDiscDb.Web.Sitemap;

public class SitemapMiddlewareTests
{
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

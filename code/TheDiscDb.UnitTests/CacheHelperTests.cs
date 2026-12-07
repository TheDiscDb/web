using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using TheDiscDb.InputModels;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests;

public class CacheHelperTests
{
    [Test]
    public async Task GetMediaItemDetail_DoesNotCacheMissingItems()
    {
        await using var services = CreateServices();
        var cache = services.GetRequiredService<CacheHelper>();
        var contextFactory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();

        await Assert.That(await cache.GetMediaItemDetail("movie", "new-item")).IsNull();

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            context.MediaItems.Add(new MediaItem { Slug = "new-item", Type = "movie", Title = "New item" });
            await context.SaveChangesAsync();
        }

        var result = await cache.GetMediaItemDetail("movie", "new-item");
        await Assert.That(result?.Title).IsEqualTo("New item");
    }

    [Test]
    public async Task GetMediaItemDetail_CachesItemsWithinTheSizeLimit()
    {
        await using var services = CreateServices();
        var cache = services.GetRequiredService<CacheHelper>();
        var contextFactory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            context.MediaItems.Add(new MediaItem { Slug = "cached-item", Type = "movie", Title = "Cached title" });
            await context.SaveChangesAsync();
        }

        await cache.GetMediaItemDetail("movie", "cached-item");

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            var item = await context.MediaItems.SingleAsync(i => i.Slug == "cached-item");
            item.Title = "Updated title";
            await context.SaveChangesAsync();
        }

        var result = await cache.GetMediaItemDetail("movie", "cached-item");
        await Assert.That(result?.Title).IsEqualTo("Cached title");
    }

    [Test]
    public async Task GetBoxsetAsync_DoesNotCacheMissingItems()
    {
        await using var services = CreateServices();
        var cache = services.GetRequiredService<CacheHelper>();
        var contextFactory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();

        await Assert.That(await cache.GetBoxsetAsync("new-boxset")).IsNull();

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            var seed = ChangeTestSeed.Seed(context);
            context.BoxSets.Add(new Boxset { Slug = "new-boxset", Title = "New boxset", Release = seed.Release });
            await context.SaveChangesAsync();
        }

        var result = await cache.GetBoxsetAsync("new-boxset");
        await Assert.That(result?.Title).IsEqualTo("New boxset");
    }

    [Test]
    public async Task GetMediaItemDetail_DoesNotRetainAnEntryLargerThanTheCacheLimit()
    {
        await using var services = CreateServices();
        var contextFactory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        using var sharedCache = new MemoryCache(new MemoryCacheOptions());
        using var cache = new CacheHelper(contextFactory, sharedCache, detailCacheSizeLimit: 1);

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            context.MediaItems.Add(new MediaItem { Slug = "large-item", Type = "movie", Title = "Before" });
            await context.SaveChangesAsync();
        }

        await cache.GetMediaItemDetail("movie", "large-item");

        await using (var context = await contextFactory.CreateDbContextAsync())
        {
            var item = await context.MediaItems.SingleAsync(i => i.Slug == "large-item");
            item.Title = "After";
            await context.SaveChangesAsync();
        }

        var result = await cache.GetMediaItemDetail("movie", "large-item");
        await Assert.That(result?.Title).IsEqualTo("After");
    }

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddDbContextFactory<SqlServerDataContext>(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddSingleton<CacheHelper>();
        return services.BuildServiceProvider();
    }
}

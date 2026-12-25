using TheDiscDb.Components.Pages;
using TheDiscDb.InputModels;

namespace TheDiscDb.UnitTests.Server;

public class DiscDetailNavigationTests
{
    [Test]
    [Arguments(false, "00001", "/00001/-/edit")]
    [Arguments(true, "00001", "/00001/-/edit")]
    [Arguments(false, "00001.mpls", "/00001/mpls/edit")]
    public async Task IdentifyTitle_UsesRoutableExtensionFallback(bool boxset, string source, string suffix)
    {
        var page = new DiscDetail();
        var disc = new ReleaseDisc { Index = 1 };
        var release = new Release { Slug = "edition", Discs = [disc] };
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        typeof(DiscDetail).GetProperty("Disc", flags)!.SetValue(page, disc);
        typeof(DiscDetail).GetProperty("DiscRelease", flags)!.SetValue(page, release);
        if (boxset)
            typeof(DiscDetail).GetProperty("BoxsetItem", flags)!.SetValue(page, new Boxset { Slug = "collection", Release = release });
        else
            typeof(DiscDetail).GetProperty("Item", flags)!.SetValue(page, new MediaItem { Type = "movie", Slug = "example" });
        var url = (string)typeof(DiscDetail).GetMethod("GetTitleEditUrl", flags)!.Invoke(page, [new Title { SourceFile = source }])!;
        await Assert.That(url.EndsWith(suffix, StringComparison.Ordinal)).IsTrue();
        await Assert.That(url).DoesNotContain("//");
    }

    [Test]
    [Arguments("movie")]
    [Arguments("series")]
    public async Task MiddleDisc_UsesIndexOrderAcrossSeasonsAndGaps(string type)
    {
        var first = new ReleaseDisc { Index = 2, Slug = "season-1-disc-1" };
        var middle = new ReleaseDisc { Index = 4, Slug = "season-1-disc-2" };
        var last = new ReleaseDisc { Index = 7, Slug = "season-2-disc-1" };
        var release = new Release { Slug = "complete-series", Discs = [last, first, middle] };
        var item = new MediaItem { Type = type, Slug = "example" };

        var links = DiscDetail.GetDiscNavigation(release, middle, item, null);

        await Assert.That(links.PreviousUrl).IsEqualTo($"/{type}/example/releases/complete-series/discs/season-1-disc-1");
        await Assert.That(links.NextUrl).IsEqualTo($"/{type}/example/releases/complete-series/discs/season-2-disc-1");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task EndDisc_HasOnlyInwardLinkWithoutWrapping(bool isFirst)
    {
        var first = new ReleaseDisc { Index = 1 };
        var last = new ReleaseDisc { Index = 3 };
        var release = new Release { Slug = "release", Discs = [last, first] };
        var item = new MediaItem { Type = "movie", Slug = "example" };

        var links = DiscDetail.GetDiscNavigation(release, isFirst ? first : last, item, null);

        await Assert.That(links.PreviousUrl).IsEqualTo(isFirst ? null : "/movie/example/releases/release/discs/1");
        await Assert.That(links.NextUrl).IsEqualTo(isFirst ? "/movie/example/releases/release/discs/3" : null);
    }

    [Test]
    public async Task Boxset_UsesBoxsetReleaseAndSlugOrIndexFallback()
    {
        var first = new ReleaseDisc { Index = 1, Slug = "first-disc" };
        var middle = new ReleaseDisc { Index = 2, Slug = "middle-disc" };
        var last = new ReleaseDisc { Index = 3 };
        var release = new Release { Slug = "box-release", Discs = [last, middle, first] };
        var boxset = new Boxset { Slug = "collection", Release = release };

        var links = DiscDetail.GetDiscNavigation(release, middle, null, boxset);

        await Assert.That(links.PreviousUrl).IsEqualTo("/boxset/collection/releases/box-release/discs/first-disc");
        await Assert.That(links.NextUrl).IsEqualTo("/boxset/collection/releases/box-release/discs/3");
    }

    [Test]
    public async Task SingleDisc_HasNoNavigation()
    {
        var disc = new ReleaseDisc { Index = 1 };
        var release = new Release { Slug = "release", Discs = [disc] };
        var item = new MediaItem { Type = "movie", Slug = "example" };

        var links = DiscDetail.GetDiscNavigation(release, disc, item, null);

        await Assert.That(links.PreviousUrl).IsNull();
        await Assert.That(links.NextUrl).IsNull();
    }

    [Test]
    public async Task MissingDiscOrRelease_HasNoNavigation()
    {
        var disc = new ReleaseDisc { Index = 1 };
        var release = new Release { Slug = "release", Discs = [disc, new ReleaseDisc { Index = 2 }] };
        var item = new MediaItem { Type = "movie", Slug = "example" };
        DiscNavigation[] results =
        [
            DiscDetail.GetDiscNavigation(null, disc, item, null),
            DiscDetail.GetDiscNavigation(release, null, item, null),
            DiscDetail.GetDiscNavigation(release, new ReleaseDisc { Index = 3 }, item, null),
            DiscDetail.GetDiscNavigation(new Release(), disc, item, null)
        ];

        foreach (var links in results)
        {
            await Assert.That(links.PreviousUrl).IsNull();
            await Assert.That(links.NextUrl).IsNull();
        }
    }
}

using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.InfiniteScrolling;

namespace TheDiscDb.UnitTests.Client;

public class InfiniteScrollingTests
{
    [Test]
    public async Task Refresh_WhileLoading_DiscardsStaleResultsAndLoadsFirstPage()
    {
        var stale = new TaskCompletionSource<IEnumerable<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = new List<InfiniteScrollingItemsProviderRequest>();
        int call = 0;
#pragma warning disable BL0005 // The test drives the component directly rather than through a parent.
        await using var component = new TestInfiniteScrolling
        {
            ItemsProvider = request =>
            {
                requests.Add(request);
                return ++call == 1 ? stale.Task : Task.FromResult<IEnumerable<string>>(["fresh"]);
            }
        };
#pragma warning restore BL0005
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new TestRenderer(services);
        renderer.Attach(component);

        Task staleLoad = await renderer.Dispatcher.InvokeAsync(() => Task.FromResult(component.LoadMoreItems()));
        await renderer.Dispatcher.InvokeAsync(component.Refresh);
        stale.SetResult(["stale"]);
        await staleLoad;

        await Assert.That(requests.Count).IsEqualTo(2);
        await Assert.That(requests[0].CancellationToken.IsCancellationRequested).IsTrue();
        await Assert.That(requests[1].StartIndex).IsEqualTo(0);
        await Assert.That(Items(component)).IsEquivalentTo(["fresh"]);

        // The refreshed list keeps paging from where it is.
        await renderer.Dispatcher.InvokeAsync(component.LoadMoreItems);
        await Assert.That(requests.Count).IsEqualTo(3);
        await Assert.That(requests[2].StartIndex).IsEqualTo(1);
    }

    private static List<string> Items(InfiniteScrolling<string> component)
        => (List<string>)typeof(InfiniteScrolling<string>)
            .GetField("_items", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!;

    private sealed class TestInfiniteScrolling : InfiniteScrolling<string>
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) { }
        protected override Task OnAfterRenderAsync(bool firstRender) => Task.CompletedTask;
    }

#pragma warning disable BL0006 // The test renderer attaches the component without rendering it.
    private sealed class TestRenderer(IServiceProvider services)
        : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        public void Attach(IComponent component) => AssignRootComponentId(component);
        protected override void HandleException(Exception exception) => throw exception;
        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
#pragma warning restore BL0006
}

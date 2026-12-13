using System.Net;
using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Client;
using TheDiscDb.Client.Contributions;
using TheDiscDb.Client.Pages.Contribute;

namespace TheDiscDb.UnitTests.Client;

public class DiscUploadPollingTests
{
    [Test]
    public async Task Polling_RunsOneRequestAtATime_AndStopsOnDispose()
    {
        var handler = new StatusHandler { Delay = TimeSpan.FromMilliseconds(30) };
        await using var services = CreateServices(handler);
        await using var renderer = new TestRenderer(services);
        var component = CreateComponent(services, new TestNavigation());
        renderer.Attach(component);

        await renderer.Dispatcher.InvokeAsync(() => Invoke(component, "StartPolling"));
        await handler.WaitForRequestsAsync(3);
        await renderer.Dispatcher.InvokeAsync(component.Dispose);
        int afterDispose = handler.Requests;
        await Task.Delay(100);

        await Assert.That(handler.MaxConcurrent).IsEqualTo(1);
        await Assert.That(handler.Requests).IsLessThanOrEqualTo(afterDispose + 1);
        await Assert.That(GetField<bool>(component, "showSpinner")).IsTrue();
    }

    [Test]
    public async Task Polling_LogsUploaded_NavigatesOnceAndStops()
    {
        var handler = new StatusHandler { LogsUploaded = true };
        await using var services = CreateServices(handler);
        await using var renderer = new TestRenderer(services);
        var navigation = new TestNavigation();
        using var component = CreateComponent(services, navigation);
        renderer.Attach(component);

        await renderer.Dispatcher.InvokeAsync(() => Invoke(component, "StartPolling"));
        await navigation.Navigated.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Task.Delay(50);

        await Assert.That(new Uri(navigation.Uri).AbsolutePath).IsEqualTo("/contribution/c/discs/d/identify");
        await Assert.That(handler.Requests).IsEqualTo(1);
    }

    [Test]
    public async Task Polling_UploadError_ShowsErrorAndStops()
    {
        var handler = new StatusHandler { LogUploadError = "Bad log" };
        await using var services = CreateServices(handler);
        await using var renderer = new TestRenderer(services);
        using var component = CreateComponent(services, new TestNavigation());
        renderer.Attach(component);

        await renderer.Dispatcher.InvokeAsync(() => Invoke(component, "StartPolling"));
        await handler.WaitForRequestsAsync(1);
        await Task.Delay(50);

        await Assert.That(GetField<string?>(component, "uploadError")).IsEqualTo("Bad log");
        await Assert.That(GetField<bool>(component, "showSpinner")).IsFalse();
        await Assert.That(handler.Requests).IsEqualTo(1);
    }

    private static ServiceProvider CreateServices(StatusHandler handler)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddContributionClient().ConfigureHttpClient(
            client => client.BaseAddress = new Uri("https://localhost/graphql/contributions"),
            builder => builder.ConfigurePrimaryHttpMessageHandler(() => handler));
        return services.BuildServiceProvider();
    }

    private static TestDiscUpload CreateComponent(ServiceProvider services, TestNavigation navigation)
    {
#pragma warning disable BL0005 // Parameters are set directly because the test does not render through a parent.
        var component = new TestDiscUpload
        {
            ContributionClient = services.GetRequiredService<IContributionClient>(),
            ContributionId = "c",
            DiscId = "d"
        };
#pragma warning restore BL0005
        SetProperty(component, "NavigationManager", navigation);
        SetProperty(component, "Configuration", new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Contributions:DiscScanMode"] = "Default" }).Build());
        SetField(component, "spinnerDelay", TimeSpan.Zero);
        SetField(component, "pollInterval", TimeSpan.FromMilliseconds(1));
        return component;
    }

    private static void Invoke(DiscUpload component, string method)
        => typeof(DiscUpload).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(component, null);

    private static T GetField<T>(DiscUpload component, string name)
        => (T)typeof(DiscUpload).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(component)!;

    private static void SetField(DiscUpload component, string name, object value)
        => typeof(DiscUpload).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(component, value);

    private static void SetProperty(DiscUpload component, string name, object value)
        => typeof(DiscUpload).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(component, value);

    private sealed class StatusHandler : HttpMessageHandler
    {
        private int requests;
        private int concurrent;
        private int maxConcurrent;

        public TimeSpan Delay { get; init; }
        public bool LogsUploaded { get; init; }
        public string? LogUploadError { get; init; }
        public int Requests => Volatile.Read(ref this.requests);
        public int MaxConcurrent => Volatile.Read(ref this.maxConcurrent);

        public async Task WaitForRequestsAsync(int count)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (this.Requests < count && DateTime.UtcNow < deadline)
            {
                await Task.Delay(5);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref this.requests);
            int now = Interlocked.Increment(ref this.concurrent);
            int max;
            while (now > (max = Volatile.Read(ref this.maxConcurrent)) &&
                Interlocked.CompareExchange(ref this.maxConcurrent, now, max) != max)
            {
            }

            try
            {
                await Task.Delay(this.Delay, cancellationToken);
                string error = this.LogUploadError is null ? "null" : $"\"{this.LogUploadError}\"";
                string logsUploaded = this.LogsUploaded ? "true" : "false";
                string json = "{\"data\":{\"discUploadStatus\":{\"__typename\":\"DiscUploadStatusPayload\",\"discUploadStatus\":{\"__typename\":\"DiscUploadStatus\","
                    + $"\"logsUploaded\":{logsUploaded},\"manifestUploaded\":true,\"logUploadError\":{error}}},\"errors\":null}}}}}}";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json")
                };
            }
            finally
            {
                Interlocked.Decrement(ref this.concurrent);
            }
        }
    }

    private sealed class TestDiscUpload : DiscUpload
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder) { }
        protected override Task OnAfterRenderAsync(bool firstRender) => Task.CompletedTask;
    }

#pragma warning disable BL0006 // The test renderer attaches the component without rendering third-party controls.
    private sealed class TestRenderer(IServiceProvider services)
        : Renderer(services, services.GetRequiredService<ILoggerFactory>())
    {
        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();
        public void Attach(IComponent component) => AssignRootComponentId(component);
        protected override void HandleException(Exception exception) => throw exception;
        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }
#pragma warning restore BL0006

    private sealed class TestNavigation : NavigationManager
    {
        public TaskCompletionSource Navigated { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TestNavigation() => Initialize("https://localhost/", "https://localhost/contribution/c/discs/d/upload");
        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            this.Uri = ToAbsoluteUri(uri).ToString();
            this.Navigated.TrySetResult();
        }
    }
}

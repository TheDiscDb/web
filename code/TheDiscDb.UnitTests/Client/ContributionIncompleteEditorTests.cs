using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Syncfusion.Blazor;
using TheDiscDb.Client.Contributions;
using IncompleteEditor = TheDiscDb.Client.Controls.ContributionIncompleteEditor;

namespace TheDiscDb.UnitTests.Client;

public class ContributionIncompleteEditorTests
{
    [Test]
    public async Task LogsOnlyReason_IsNotOfferedAndRequiresAReplacementBeforeSaving()
    {
        using var handler = new MutationHandler();
        await using var services = Services(handler);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IncompleteEditor? editor = null;
            var root = await RenderEditor(renderer, PartialStateAction.Set, "LogsOnlyForOthersToComplete",
                "Existing note", component => editor = component);
            await editor!.OnMarkedChangedAsync(true);
            await Assert.That(root.ToHtmlString()).DoesNotContain("<option value=\"LogsOnlyForOthersToComplete\"");
            await Assert.That(root.ToHtmlString()).Contains("Existing note");
            await Assert.That(await editor.ConfirmAsync()).IsFalse();
            await Assert.That(root.ToHtmlString()).Contains("Choose a reason");
            await editor.CancelAsync();
            await Assert.That(root.ToHtmlString()).Contains("checked");
            await Assert.That(handler.RequestCount).IsEqualTo(0);
        });
    }

    [Test]
    [Arguments(false, null, null, "Choose a reason")]
    [Arguments(false, "Other", " ", "Add a public note")]
    [Arguments(true, null, null, "Choose a reason")]
    [Arguments(true, "Other", " ", "Add a public note")]
    [Arguments(false, "OnlyIdentifyingMainFeature", null, "Add a public note")]
    [Arguments(false, "ExtrasOutOfScope", "", "Add a public note")]
    [Arguments(false, "ExtrasOutOfScope", " \t ", "Add a public note")]
    [Arguments(true, "OnlyOwnThisFormat", null, "Add a public note")]
    [Arguments(true, "MissingDisc", "", "Add a public note")]
    [Arguments(true, "DiscDamagedOrUnreadable", " \t ", "Add a public note")]
    public async Task MarkingIncomplete_RequiresReasonAndNoteBeforeSaving(bool release, string? reason, string? note, string expected)
    {
        using var handler = new MutationHandler();
        await using var services = Services(handler);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IncompleteEditor? editor = null;
            var root = await RenderEditor(renderer, PartialStateAction.Keep, reason, note, component => editor = component, release: release);

            await editor!.OnMarkedChangedAsync(true);
            var saved = await editor.ConfirmAsync();

            await Assert.That(saved).IsFalse();
            await Assert.That(handler.RequestCount).IsEqualTo(0);
            await Assert.That(root.ToHtmlString()).Contains(expected);
            await Assert.That(root.ToHtmlString()).Contains("role=\"dialog\"");
        });
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(false, true, false)]
    [Arguments(false, true, true)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task CheckboxAndDialog_SaveImmediately_AndHandleRejection(bool release, bool marked, bool reject)
    {
        using var handler = new MutationHandler { Reject = reject };
        await using var services = Services(handler);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IncompleteEditor? editor = null;
            var changes = new List<bool>();
            var busy = new List<bool>();
            var reason = release ? "MissingDisc" : "ExtrasOutOfScope";
            var root = await RenderEditor(renderer, marked ? PartialStateAction.Keep : PartialStateAction.Set,
                reason, "Work remains", component => editor = component, changes.Add, busy.Add, release);

            await editor!.OnMarkedChangedAsync(marked);
            if (marked)
            {
                await Assert.That(handler.RequestCount).IsEqualTo(0);
                await Assert.That(changes.Count).IsEqualTo(0);
                await Assert.That(await editor.ConfirmAsync()).IsEqualTo(!reject);
            }

            await Assert.That(handler.RequestCount).IsEqualTo(1);
            using var request = JsonDocument.Parse(handler.Request!);
            var input = request.RootElement.GetProperty("variables").GetProperty("input");
            await Assert.That(input.GetProperty("contributionId").GetString()).IsEqualTo("contribution");
            await Assert.That(input.GetProperty("discId").GetString()).IsEqualTo(release ? null : "disc");
            await Assert.That(input.GetProperty("action").GetString()).IsEqualTo(marked ? "SET" : "KEEP");
            await Assert.That(input.GetProperty("reason").GetString()).IsEqualTo(marked ? reason : null);
            await Assert.That(input.GetProperty("note").GetString()).IsEqualTo(marked ? "Work remains" : null);
            await Assert.That(root.ToHtmlString()).DoesNotContain("Unsaved changes");
            await Assert.That(changes.Count).IsEqualTo(reject ? 0 : 1);
            await Assert.That(busy.Last()).IsEqualTo(marked && reject);
            if (reject)
            {
                await Assert.That(root.ToHtmlString()).Contains("This contribution can no longer be edited.");
                await Assert.That(root.ToHtmlString()).Contains("checked");
                handler.Reject = false;
                if (marked)
                    await Assert.That(await editor.ConfirmAsync()).IsTrue();
                else
                    await editor.OnMarkedChangedAsync(false);
                await Assert.That(handler.RequestCount).IsEqualTo(2);
                await Assert.That(changes.Single()).IsEqualTo(marked);
                await Assert.That(root.ToHtmlString()).DoesNotContain("This contribution can no longer be edited.");
            }
            await Assert.That(root.ToHtmlString()).DoesNotContain("role=\"dialog\"");
            await Assert.That(busy.Last()).IsFalse();
        });
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task Cancel_PreservesSavedStatus_AndReopenPrefillsSavedReason(bool release, bool initiallyMarked)
    {
        using var handler = new MutationHandler();
        await using var services = Services(handler);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IncompleteEditor? editor = null;
            var changes = new List<bool>();
            var busy = new List<bool>();
            var root = await RenderEditor(renderer, initiallyMarked ? PartialStateAction.Set : PartialStateAction.Keep,
                "Other", "<b>Missing material</b>", component => editor = component, changes.Add, busy.Add, release);

            await Assert.That(root.ToHtmlString()).DoesNotContain("<textarea");
            await editor!.OnMarkedChangedAsync(true);
            await Assert.That(root.ToHtmlString()).DoesNotContain("optional");
            await Assert.That(root.ToHtmlString()).Contains("Provide as much detail as you can to help others understand what is missing.");
            await Assert.That(root.ToHtmlString()).Contains("required");
            await Assert.That(root.ToHtmlString()).Contains("&lt;b&gt;Missing material&lt;/b&gt;");
            await Assert.That(root.ToHtmlString().Contains("One or more discs are missing", StringComparison.Ordinal)).IsEqualTo(release);
            await Assert.That(root.ToHtmlString().Contains("Extras still need identification", StringComparison.Ordinal)).IsEqualTo(!release);
            await Assert.That(root.ToHtmlString()).DoesNotContain("<option value=\"LogsOnlyForOthersToComplete\"");
            await editor.CancelAsync();

            await Assert.That(handler.RequestCount).IsEqualTo(0);
            await Assert.That(changes.Count).IsEqualTo(0);
            await Assert.That(root.ToHtmlString().Contains("checked", StringComparison.Ordinal)).IsEqualTo(initiallyMarked);
            await Assert.That(root.ToHtmlString()).DoesNotContain("role=\"dialog\"");
            await Assert.That(busy.Last()).IsFalse();

            await editor.OnMarkedChangedAsync(true);
            await Assert.That(root.ToHtmlString()).Contains("&lt;b&gt;Missing material&lt;/b&gt;");
            await Assert.That(await editor.ConfirmAsync()).IsTrue();
            await editor.OnMarkedChangedAsync(false);
            await Assert.That(handler.RequestCount).IsEqualTo(2);
            await editor.OnMarkedChangedAsync(true);
            await Assert.That(root.ToHtmlString()).Contains("&lt;b&gt;Missing material&lt;/b&gt;");
        });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Saving_BlocksDuplicateRequestsAndCancel_UntilSaveCompletes(bool release)
    {
        using var handler = new MutationHandler { Pause = true };
        await using var services = Services(handler);
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            IncompleteEditor? editor = null;
            var busy = new List<bool>();
            var root = await RenderEditor(renderer, PartialStateAction.Keep,
                release ? "MissingDisc" : "ExtrasOutOfScope", "Work remains", component => editor = component, busy: busy.Add, release: release);
            await editor!.OnMarkedChangedAsync(true);
            var pending = editor.ConfirmAsync();
            await handler.Started.Task;

            await Assert.That(await editor.ConfirmAsync()).IsFalse();
            await editor.CancelAsync();
            await Assert.That(root.ToHtmlString()).Contains("role=\"dialog\"");
            await Assert.That(root.ToHtmlString()).Contains("Saving...");
            await Assert.That(busy.Last()).IsTrue();

            handler.Continue.TrySetResult();
            await Assert.That(await pending).IsTrue();
            await Assert.That(handler.RequestCount).IsEqualTo(1);
            await Assert.That(busy.Last()).IsFalse();
            await Assert.That(root.ToHtmlString()).DoesNotContain("role=\"dialog\"");
        });
    }

    private static ServiceProvider Services(MutationHandler handler) => CreateServices(handler);

    internal static ServiceProvider CreateServices(HttpMessageHandler? handler = null, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddSyncfusionBlazor();
        services.AddScoped<Syncfusion.Blazor.Popups.SfDialogService>();
        services.AddSingleton<IJSRuntime, StaticJsRuntime>();
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddContributionClient().ConfigureHttpClient(
            client => client.BaseAddress = new Uri("https://localhost/graphql/contributions"),
            builder => builder.ConfigurePrimaryHttpMessageHandler(() => handler ?? new HttpClientHandler()));
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private static Task<Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent> RenderEditor(
        HtmlRenderer renderer, PartialStateAction action, string? reason, string? note, Action<IncompleteEditor> capture,
        Action<bool>? changed = null, Action<bool>? busy = null, bool release = false)
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<IncompleteEditor>(0);
            builder.AddAttribute(1, nameof(IncompleteEditor.ContributionId), "contribution");
            builder.AddAttribute(2, nameof(IncompleteEditor.DiscId), release ? null : "disc");
            builder.AddAttribute(3, nameof(IncompleteEditor.IsPartial), action == PartialStateAction.Set);
            builder.AddAttribute(4, nameof(IncompleteEditor.Reason), reason);
            builder.AddAttribute(5, nameof(IncompleteEditor.Note), note);
            builder.AddAttribute(6, nameof(IncompleteEditor.MarkedIncompleteChanged),
                EventCallback.Factory.Create<bool>(capture, changed ?? (_ => { })));
            builder.AddAttribute(7, nameof(IncompleteEditor.BusyChanged),
                EventCallback.Factory.Create<bool>(capture, busy ?? (_ => { })));
            builder.AddComponentReferenceCapture(8, component => capture((IncompleteEditor)component));
            builder.CloseComponent();
        };
        return renderer.RenderComponentAsync<CascadingValue<string>>(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(CascadingValue<string>.Value)] = "test",
            [nameof(CascadingValue<string>.ChildContent)] = content,
        }));
    }

    private sealed class MutationHandler : HttpMessageHandler
    {
        public bool Reject { get; set; }
        public int RequestCount { get; private set; }
        public string? Request { get; private set; }
        public bool Pause { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Continue { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            Request = await request.Content!.ReadAsStringAsync(cancellationToken);
            Started.TrySetResult();
            if (Pause) await Continue.Task.WaitAsync(cancellationToken);
            object payload = Reject
                ? new { __typename = "UpdateContributionPartialStatePayload", userContribution = (object?)null, errors = new[] { new { __typename = "InvalidOperationError", message = "This contribution can no longer be edited." } } }
                : new { __typename = "UpdateContributionPartialStatePayload", userContribution = (object?)new { __typename = "UserContribution", id = 1, encodedId = "contribution" }, errors = Array.Empty<object>() };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new { data = new { __typename = "ContributionMutations", updateContributionPartialState = payload } }), Encoding.UTF8, "application/json")
            };
        }
    }

    private sealed class StaticJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => ValueTask.FromResult(default(TValue)!);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            ValueTask.FromResult(default(TValue)!);
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("https://localhost/", "https://localhost/");
    }
}

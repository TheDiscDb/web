using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Reflection;
using TheDiscDb.Components.Controls;
using TheDiscDb.InputModels;
using TheDiscDb.Components.Pages;
using TheDiscDb.UnitTests.Data.Changes;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class DiscEditTests
{
    [Test]
    public async Task PartialSubmission_KeepsUnsavedDiscMetadataOnThePage()
    {
        var activator = new TrackNamingPageTests.CapturingComponentActivator();
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false,
            configure: collection => collection.AddSingleton<IComponentActivator>(activator));
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(
            services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit),
                ParameterView.FromDictionary(new Dictionary<string, object?>
                {
                    [nameof(DiscEdit.Type)] = "movie",
                    [nameof(DiscEdit.Slug)] = ChangeTestSeed.MediaItemSlug,
                    [nameof(DiscEdit.ReleaseSlug)] = ChangeTestSeed.ReleaseSlug,
                    [nameof(DiscEdit.SlugOrIndex)] = ChangeTestSeed.DiscSlug
                }));
            await root.QuiescenceTask;
            var editor = activator.Get<DiscEdit>();
            var name = typeof(DiscEdit).GetField("editName", BindingFlags.Instance | BindingFlags.NonPublic)!;
            await EventCallback.Factory.Create(editor, () => name.SetValue(editor, "Unsaved disc name")).InvokeAsync();
            var partial = activator.Get<PartialDeclarationForm>();
            var navigation = services.GetRequiredService<NavigationManager>();
            var originalUri = navigation.Uri;
            await EventCallback.Factory.Create(partial, partial.OpenPartialDialog).InvokeAsync();
            await EventCallback.Factory.Create<DiscPartialDeclaration>(partial, partial.SuggestDiscPartialAsync)
                .InvokeAsync(new(DiscPartialReason.Other, "Identification remains"));
            await Assert.That(navigation.Uri).IsEqualTo(originalUri);
            await Assert.That(name.GetValue(editor)).IsEqualTo("Unsaved disc name");
            await Assert.That(root.ToHtmlString()).Contains("value=\"Unsaved disc name\"");
            await Assert.That(root.ToHtmlString()).Contains("Your edit has been submitted for review.");
        });
    }

    [Test]
    [Arguments("Blu-Ray")]
    [Arguments("Blu-ray")]
    [Arguments("blu-ray")]
    [Arguments("4K")]
    [Arguments("UHD")]
    [Arguments("DVD")]
    public async Task FormatDropdown_SelectsStoredFormatWithoutCreatingAnEdit(string format)
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false);
        await using (var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync())
        {
            (await db.Discs.SingleAsync()).Format = format;
            await db.SaveChangesAsync();
        }

        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var root = renderer.BeginRenderingComponent(typeof(DiscEdit), ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(DiscEdit.Type)] = "movie",
                [nameof(DiscEdit.Slug)] = ChangeTestSeed.MediaItemSlug,
                [nameof(DiscEdit.ReleaseSlug)] = ChangeTestSeed.ReleaseSlug,
                [nameof(DiscEdit.SlugOrIndex)] = ChangeTestSeed.DiscSlug
            }));
            await root.QuiescenceTask;
            var html = root.ToHtmlString();
            await Assert.That(html).Contains($"<option value=\"{format}\" selected");
            await Assert.That(html).Contains("<button type=\"button\" class=\"btn btn-primary\" disabled");
        });
    }
}

namespace TheDiscDb.UnitTests.Components.Pages;

using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Pages.Contribute;
using TheDiscDb.InputModels;
using TheDiscDb.Services.Server;
using TheDiscDb.Web.Data;

public class PartialDraftTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Save_PreservesIndependentChangesAndRejectsSameFieldDrift(bool sameField)
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false);
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        int id;
        int discId;
        await using (var database = await factory.CreateDbContextAsync())
        {
            var draft = new UserContribution
            {
                UserId = "test-user", MediaType = "movie", Title = "Example",
                PartialAction = PartialStateAction.Set, PartialReason = "MissingDisc", PartialNote = "Original release note",
                Discs = [new UserContributionDisc
                {
                    Name = "Feature disc", PartialAction = PartialStateAction.Set,
                    PartialReason = "ExtrasOutOfScope", PartialNote = "Original disc note"
                }]
            };
            database.Add(draft);
            await database.SaveChangesAsync();
            id = draft.Id;
            discId = draft.Discs.Single().Id;
        }
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var first = await RenderAsync(renderer, services.GetRequiredService<IdEncoder>().Encode(id));
            var second = await RenderAsync(renderer, services.GetRequiredService<IdEncoder>().Encode(id));
            Field<Dictionary<int, PartialDraftInput>>(second, "discInputs")[discId].Note = "New disc note";
            if (sameField)
                Field<Dictionary<int, PartialDraftInput>>(first, "discInputs")[discId].Note = "Stale competing disc note";
            else
                Field<PartialDraftInput>(first, "releaseInput").Note = "New release note";
            await SaveAsync(second);
            await SaveAsync(first);
            await Assert.That(Field<string?>(first, "error") != null).IsEqualTo(sameField);
        });

        await using var verify = await factory.CreateDbContextAsync();
        var saved = await verify.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(saved.Discs.Single().PartialNote).IsEqualTo("New disc note");
        await Assert.That(saved.PartialNote).IsEqualTo(sameField ? "Original release note" : "New release note");
    }

    [Test]
    public async Task LegacyReason_RequiresReplacementWhenEditedAndCannotClearPublishedStatus()
    {
        await using var services = await PublishedPartialStatusTests.CreateServicesAsync(admin: false);
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        int id;
        await using (var database = await factory.CreateDbContextAsync())
        {
            var draft = new UserContribution
            {
                UserId = "test-user",
                Discs = [new UserContributionDisc
                {
                    Name = "Feature disc", PartialAction = PartialStateAction.Set,
                    PartialReason = "LogsOnlyForOthersToComplete", PartialNote = "Original note"
                }]
            };
            database.Add(draft);
            await database.SaveChangesAsync();
            id = draft.Id;
        }
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var page = await RenderAsync(renderer, services.GetRequiredService<IdEncoder>().Encode(id));
            var input = Field<Dictionary<int, PartialDraftInput>>(page, "discInputs").Values.Single();
            await Assert.That(input.Reason).IsNull();
            input.Note = "New note without a replacement reason";
            await SaveAsync(page);
            await Assert.That(Field<string?>(page, "error")).IsNotNull();
            input.Action = PartialStateAction.Clear;
            await SaveAsync(page);
            await Assert.That(Field<string?>(page, "error")).IsNotNull();
            input.Action = PartialStateAction.Set;
            input.Reason = "Other";
            await SaveAsync(page);
            await Assert.That(Field<string?>(page, "error")).IsNull();
        });
        await using var verify = await factory.CreateDbContextAsync();
        await Assert.That((await verify.UserContributionDiscs.SingleAsync()).PartialAction).IsEqualTo(PartialStateAction.Set);
    }

    private static async Task<PartialDraft> RenderAsync(TrackNamingPageTests.TestHtmlRenderer renderer, string id)
    {
        PartialDraft? page = null;
        RenderFragment content = builder =>
        {
            builder.OpenComponent<PartialDraft>(0);
            builder.AddAttribute(1, nameof(PartialDraft.ContributionId), id);
            builder.AddComponentReferenceCapture(2, value => page = (PartialDraft)value);
            builder.CloseComponent();
        };
        var root = renderer.BeginRenderingComponent(typeof(CascadingValue<string>), ParameterView.FromDictionary(
            new Dictionary<string, object?>
            {
                [nameof(CascadingValue<string>.Value)] = "test",
                [nameof(CascadingValue<string>.ChildContent)] = content
            }));
        await root.QuiescenceTask;
        return page!;
    }

    private static T Field<T>(PartialDraft page, string name) =>
        (T)typeof(PartialDraft).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

    private static Task SaveAsync(PartialDraft page) => EventCallback.Factory.Create(page,
        () => (Task)typeof(PartialDraft).GetMethod("SaveAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(page, null)!).InvokeAsync();
}

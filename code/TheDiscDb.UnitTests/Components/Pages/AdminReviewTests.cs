using System.Security.Claims;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TheDiscDb.Components.Controls;
using AdminPages = TheDiscDb.Components.Pages.Admin;
using TheDiscDb.Services.Admin;
using TheDiscDb.Services.EditSuggestions;
using TheDiscDb.Web.Data;

namespace TheDiscDb.UnitTests.Components.Pages;

public class AdminReviewTests
{
    [Test]
    [Arguments("  Edition --  Blu-ray  ", "edition-blu-ray")]
    [Arguments("---4K---", "4k")]
    [Arguments("A & B", "a-and-b")]
    [Arguments("A\t \nB", "a-b")]
    [Arguments("--", "")]
    [Arguments("Café 4K", "café-4k")]
    public async Task Slugify_CollapsesSeparatorsWithoutChangingOtherRules(string title, string expected)
    {
        await Assert.That(title.Slugify()).IsEqualTo(expected);
    }

    [Test]
    public async Task Metadata_UsesLatestReviewSubmissionAndSharedUnreadState()
    {
        await using var db = CreateDb();
        var now = DateTimeOffset.UtcNow;
        db.UserContributions.AddRange(new UserContribution { Id = 1, UserId = "contributor" }, new UserContribution { Id = 2, UserId = "contributor" });
        db.ContributionHistory.AddRange(
            new ContributionHistory { ContributionId = 1, Type = ContributionHistoryType.Created, TimeStamp = now.AddDays(-10) },
            new ContributionHistory { ContributionId = 1, Type = ContributionHistoryType.StatusChanged, TimeStamp = now.AddDays(-5), Description = "Status changed from **Pending** to **ReadyForReview**" },
            new ContributionHistory { ContributionId = 1, Type = ContributionHistoryType.StatusChanged, TimeStamp = now.AddDays(-1), Description = "Status changed from **ChangesRequested** to **ReadyForReview**" },
            new ContributionHistory { ContributionId = 1, Type = ContributionHistoryType.StatusChanged, TimeStamp = now, Description = "Status changed from **ReadyForReview** to **Approved**" });
        db.UserMessages.AddRange(
            new UserMessage { ContributionId = 1, Type = UserMessageType.UserMessage, IsRead = false },
            new UserMessage { ContributionId = 2, Type = UserMessageType.AdminMessage, ToUserId = "contributor", IsRead = false });
        await db.SaveChangesAsync();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new(ClaimTypes.NameIdentifier, "admin"), new(ClaimTypes.Role, DefaultRoles.Administrator)], "test"));
        var metadata = await ContributionReviewMetadata.LoadAsync(db, [1, 2], principal);
        await Assert.That(metadata[1].SubmittedAt).IsEqualTo(now.AddDays(-1));
        await Assert.That(metadata[1].HasUnreadMessages).IsTrue();
        await Assert.That(metadata[2].SubmittedAt).IsNull();
        await Assert.That(metadata[2].HasUnreadMessages).IsFalse();
        db.UserMessages.First().IsRead = true;
        await db.SaveChangesAsync();
        metadata = await ContributionReviewMetadata.LoadAsync(db, [1, 2], principal);
        await Assert.That(metadata[1].HasUnreadMessages).IsFalse();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task QueuePages_RenderCorrectQueueWithoutDerivingModeFromCurrentUrl(bool conflicts)
    {
        await using var services = TheDiscDb.UnitTests.Client.ContributionIncompleteEditorTests.CreateServices(configure: collection =>
        {
            collection.AddDbContextFactory<SqlServerDataContext>(options => options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
            collection.AddIdentityCore<TheDiscDbUser>().AddEntityFrameworkStores<SqlServerDataContext>();
            collection.AddSingleton<AdminUserNames>();
            collection.AddScoped<AdminReviewQueue>();
            collection.AddScoped<IEditSuggestionBulkReviewService, EditSuggestionBulkReviewService>();
        });
        await using var db = await services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>().CreateDbContextAsync();
        db.EditSuggestions.AddRange(
            new EditSuggestion { Summary = "Normal fixture", Status = EditSuggestionStatus.Pending,
                Changes = [new() { Type = "track.fields.update", ProposedJson = "{}" }] },
            new EditSuggestion { Summary = "Mixed fixture", Status = EditSuggestionStatus.Conflicted,
                Changes = [DiscIdConflict(), new() { Type = "track.fields.update", ProposedJson = "{}" }] },
            new EditSuggestion { Summary = "Conflict-only fixture", Status = EditSuggestionStatus.Conflicted,
                Changes = [DiscIdConflict()] });
        await db.SaveChangesAsync();
        await using var renderer = new TrackNamingPageTests.TestHtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var result = renderer.BeginRenderingComponent(
                conflicts ? typeof(AdminPages.ConflictedEditSuggestions) : typeof(AdminPages.EditSuggestions), ParameterView.Empty);
            await result.QuiescenceTask;
            return result.ToHtmlString();
        });
        await Assert.That(html).Contains("Mixed fixture");
        if (conflicts)
        {
            await Assert.That(html).Contains(">Disc ID Conflicts</h1>");
            await Assert.That(html).Contains("Conflict-only fixture");
            await Assert.That(html).DoesNotContain("Normal fixture");
        }
        else
        {
            await Assert.That(html).Contains(">Edit Suggestions</h1>");
            await Assert.That(html).Contains("Normal fixture");
            await Assert.That(html).DoesNotContain("Conflict-only fixture");
        }
    }

    [Test]
    public async Task Queue_SplitsConflictOnlyBundlesAndKeepsMixedBundlesInBoth()
    {
        var conflictOnly = new EditSuggestion { Changes = [DiscIdConflict()] };
        var mixed = new EditSuggestion { Changes = [DiscIdConflict(), new() { Status = EditSuggestionChangeStatus.Pending }] };
        var ordinaryConflict = new EditSuggestion { Changes = [WithReason(DiscIdConflict(), "Content hash is assigned elsewhere")] };
        await Assert.That(AdminReviewQueue.InQueue(conflictOnly, false)).IsFalse();
        await Assert.That(AdminReviewQueue.InQueue(conflictOnly, true)).IsTrue();
        await Assert.That(AdminReviewQueue.InQueue(mixed, false)).IsTrue();
        await Assert.That(AdminReviewQueue.InQueue(mixed, true)).IsTrue();
        await Assert.That(AdminReviewQueue.InQueue(ordinaryConflict, false)).IsTrue();
        await Assert.That(AdminReviewQueue.InQueue(ordinaryConflict, true)).IsFalse();
    }

    [Test]
    public async Task Queue_FiltersUsersAndStatusesAndOrdersBySubmissionThenId()
    {
        await using var services = new ServiceCollection().AddDbContextFactory<SqlServerDataContext>(
            options => options.UseInMemoryDatabase(Guid.NewGuid().ToString())).BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using var db = await factory.CreateDbContextAsync();
        var now = DateTimeOffset.UtcNow;
        db.EditSuggestions.AddRange(
            new EditSuggestion { Id = 1, UserId = "a", Created = now, Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 2, UserId = "a", Created = now, Status = EditSuggestionStatus.InReview },
            new EditSuggestion { Id = 3, UserId = "b", Created = now.AddDays(-1), Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 4, UserId = "a", Created = now, Status = EditSuggestionStatus.Withdrawn });
        await db.SaveChangesAsync();
        var queue = new AdminReviewQueue(factory);
        var all = await queue.LoadAsync(new());
        await Assert.That(string.Join(",", all.Select(s => s.Id))).IsEqualTo("3,1,2");
        var user = await queue.LoadAsync(new("a"));
        await Assert.That(string.Join(",", user.Select(s => s.Id))).IsEqualTo("1,2");
        var neighbors = AdminReviewQueue.Neighbors(user, user[0]);
        await Assert.That(neighbors.PreviousId).IsNull();
        await Assert.That(neighbors.NextId).IsEqualTo(2);
        await Assert.That((await queue.LoadAsync(new("a", EditSuggestionStatus.Withdrawn))).Single().Id).IsEqualTo(4);
        await Assert.That(new AdminReviewFilter("a b", null, true).DetailUrl(1)).Contains("queue=conflicted");
    }

    [Test]
    [Arguments("isLoading")]
    [Arguments("isProcessing")]
    public async Task ReviewActions_DoNotProcessOrNavigateWhileBusy(string busyField)
    {
        var page = new TheDiscDb.Components.Pages.Admin.EditSuggestionDetail();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = page.GetType();
        type.GetField(busyField, flags)!.SetValue(page, true);
        type.GetField("suggestion", flags)!.SetValue(page, new EditSuggestion
        {
            Id = 1, Status = EditSuggestionStatus.Pending,
            Changes = [new() { Id = 1, Status = EditSuggestionChangeStatus.Pending }]
        });
        type.GetField("suggestionRejectionReason", flags)!.SetValue(page, "Reject fixture");
        foreach (var (method, arguments) in new Dictionary<string, object?[]>
        {
            ["ApproveChange"] = [1],
            ["ApproveAll"] = [],
            ["RejectSuggestion"] = [],
            ["NavigateNeighbor"] = [true]
        })
        {
            await (Task)type.GetMethod(method, flags)!.Invoke(page, arguments)!;
        }
        await Assert.That(type.GetField("actionMessage", flags)!.GetValue(page)).IsNull();
    }

    [Test]
    public async Task Queue_NeighborsRemainOrderedAfterCurrentSuggestionLeavesTheQueue()
    {
        var now = DateTimeOffset.UtcNow;
        var current = new EditSuggestion { Id = 3, Created = now, Status = EditSuggestionStatus.Approved };
        var items = new[]
        {
            new EditSuggestion { Id = 5, Created = now.AddDays(1), Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 2, Created = now, Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 4, Created = now, Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 1, Created = now.AddDays(-1), Status = EditSuggestionStatus.Pending },
            new EditSuggestion { Id = 6, Created = now, Status = EditSuggestionStatus.Rejected },
        };
        var neighbors = AdminReviewQueue.Neighbors(items, current);
        await Assert.That(neighbors.PreviousId).IsEqualTo(2);
        await Assert.That(neighbors.NextId).IsEqualTo(4);
    }

    [Test]
    public async Task UserNames_ResolveInBatchWithoutDisplayingUnknownIds()
    {
        await using var services = new ServiceCollection().AddDbContextFactory<SqlServerDataContext>(
            options => options.UseInMemoryDatabase(Guid.NewGuid().ToString())).BuildServiceProvider();
        var factory = services.GetRequiredService<IDbContextFactory<SqlServerDataContext>>();
        await using var db = await factory.CreateDbContextAsync();
        db.Users.Add(new TheDiscDbUser { Id = "person", UserName = "Reviewer" });
        await db.SaveChangesAsync();
        using var resolver = new AdminUserNames(factory);
        var names = await resolver.ResolveAsync(["person", "unknown-id", "person"]);
        await Assert.That(names["person"]).IsEqualTo("Reviewer");
        await Assert.That(names["unknown-id"]).IsEqualTo("Unknown user");
        await Assert.That((await resolver.ResolveAsync(["person"]))["person"]).IsEqualTo("Reviewer");
    }

    [Test]
    public async Task Preview_ShowsTwoActualFieldsWithContextAndRemainingCount()
    {
        var suggestion = new EditSuggestion { Changes =
        [
            new()
            {
                Type = "track.fields.update", OriginalSnapshotJson = """{"titleIndex":1,"trackIndex":2,"description":null,"language":"French","name":"Track"}""",
                ProposedJson = """{"titleIndex":1,"trackIndex":2,"description":"English","language":"English","name":"Subtitle"}"""
            }
        ] };
        var html = await RenderPreview(suggestion);
        await Assert.That(html).Contains("title1.t2.description");
        await Assert.That(html).Contains("null");
        await Assert.That(html).Contains("English");
        await Assert.That(System.Net.WebUtility.HtmlDecode(html)).Contains("+1 more fields");
        await Assert.That(html).DoesNotContain("title1.t2.name");
    }

    [Test]
    public async Task Preview_IncludesIdentityOnlyDeletionAfterAnotherFieldChange()
    {
        var suggestion = new EditSuggestion { Changes =
        [
            new()
            {
                Ordinal = 1, Type = "track.fields.update",
                OriginalSnapshotJson = """{"titleIndex":1,"trackIndex":2,"description":null}""",
                ProposedJson = """{"titleIndex":1,"trackIndex":2,"description":"English"}"""
            },
            new()
            {
                Ordinal = 2, Type = "chapter.delete",
                ProposedJson = """{"titleIndex":1,"chapterIndex":2}"""
            }
        ] };
        var html = await RenderPreview(suggestion);
        await Assert.That(html).Contains("title1.chapter2");
        await Assert.That(html).Contains("Remove item");
    }

    [Test]
    public async Task Preview_PreservesIdentifiersAndShowsExplicitClearsLikeTheExistingDiff()
    {
        var suggestion = new EditSuggestion { Changes =
        [
            new()
            {
                Type = "disc.fields.update", OriginalSnapshotJson = """{"name":"Feature","globalDiscId":"ID","fingerprint":"HASH"}""",
                ProposedJson = """{"name":null,"globalDiscId":null,"fingerprint":null}"""
            }
        ] };
        var html = await RenderPreview(suggestion);
        await Assert.That(html).Contains("disc.name");
        await Assert.That(html).Contains("null");
        await Assert.That(html).DoesNotContain("globalDiscId");
        suggestion.Changes.First().ProposedJson = "invalid";
        await Assert.That(await RenderPreview(suggestion)).Contains("Preview unavailable");
    }

    private static SqlServerDataContext CreateDb() => new(new DbContextOptionsBuilder<SqlServerDataContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static EditSuggestionChange DiscIdConflict() => new()
    {
        Type = "disc.fields.update", Status = EditSuggestionChangeStatus.Conflicted,
        ConflictReason = "Disc ID submitted is already assigned to a different release-disc.",
        ProposedJson = """{"mediaItemSlug":"movie","releaseSlug":"edition","discIndex":1,"globalDiscId":"submitted"}"""
    };
    private static EditSuggestionChange WithReason(EditSuggestionChange change, string reason)
    {
        change.ConflictReason = reason;
        return change;
    }

    private static async Task<string> RenderPreview(EditSuggestion suggestion)
    {
        await using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
            (await renderer.RenderComponentAsync<ChangePreview>(ParameterView.FromDictionary(
                new Dictionary<string, object?> { [nameof(ChangePreview.Suggestion)] = suggestion }))).ToHtmlString());
    }
}

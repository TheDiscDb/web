namespace TheDiscDb.UnitTests.Data;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using TheDiscDb.DatabaseMigration.Migrations;
using TheDiscDb.InputModels;
using TheDiscDb.Web.Data;

public class RemoveDiscCompletionDraftsTests
{
    [Test]
    public async Task Cleanup_RemovesOnlyExperimentalDraftsAndPreservesSuggestedEdits()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<SqlServerDataContext>().UseSqlite(connection).Options;
        await using var database = new SqlServerDataContext(options);
        await database.Database.ExecuteSqlRawAsync(database.Database.GenerateCreateScript()
            .Replace("nvarchar(max)", "TEXT", StringComparison.Ordinal));
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TABLE [UserContributionDiscCompletionTargets] (
                [UserContributionId] INTEGER PRIMARY KEY REFERENCES [UserContributions] ([Id]) ON DELETE CASCADE);
            """);
        var regular = new UserContribution { UserId = "owner", Discs = [new UserContributionDisc { Name = "Regular disc" }] };
        regular.UpdatePartialState(PartialStateAction.Set, "Other", "Missing bonus disc");
        var experimental = new UserContribution
        {
            UserId = "owner", Status = UserContributionStatus.Approved,
            Discs = [new UserContributionDisc
            {
                Name = "Experimental disc",
                Items = [new UserContributionDiscItem { Name = "Experimental identification" }]
            }]
        };
        var suggestion = new EditSuggestion { UserId = "owner", Summary = "Existing suggested edit" };
        database.AddRange(regular, experimental, suggestion);
        await database.SaveChangesAsync();
        database.ContributionHistory.AddRange(
            new ContributionHistory { ContributionId = regular.Id, Description = "Regular history" },
            new ContributionHistory { ContributionId = experimental.Id, Description = "Experimental history" });
        await database.SaveChangesAsync();
        await database.Database.ExecuteSqlAsync(
            $"INSERT INTO [UserContributionDiscCompletionTargets] ([UserContributionId]) VALUES ({experimental.Id})");

        var migration = new _20261225054651_RemoveDiscCompletionDrafts();
        await database.Database.ExecuteSqlRawAsync(migration.UpOperations.OfType<SqlOperation>().Single().Sql);
        database.ChangeTracker.Clear();

        var saved = await database.UserContributions.Include(item => item.Discs).SingleAsync();
        await Assert.That(saved.Id).IsEqualTo(regular.Id);
        await Assert.That(saved.IsPartial).IsTrue();
        await Assert.That(saved.PartialNote).IsEqualTo("Missing bonus disc");
        await Assert.That(saved.Discs.Single().Name).IsEqualTo("Regular disc");
        await Assert.That(await database.UserContributionDiscs.CountAsync()).IsEqualTo(1);
        await Assert.That(await database.UserContributionDiscItems.CountAsync()).IsEqualTo(0);
        await Assert.That((await database.ContributionHistory.SingleAsync()).Description).IsEqualTo("Regular history");
        await Assert.That((await database.EditSuggestions.SingleAsync()).Id).IsEqualTo(suggestion.Id);
    }
}

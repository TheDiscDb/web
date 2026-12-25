using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.DatabaseMigration.Migrations;

/// <inheritdoc />
public partial class _20261225054651_RemoveDiscCompletionDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DELETE FROM [ContributionHistory]
            WHERE [ContributionId] IN (SELECT [UserContributionId] FROM [UserContributionDiscCompletionTargets]);

            DELETE FROM [UserContributionBoxsetMembers]
            WHERE [DiscId] IN (
                SELECT [Id] FROM [UserContributionDiscs]
                WHERE [UserContributionId] IN (SELECT [UserContributionId] FROM [UserContributionDiscCompletionTargets]));

            DELETE FROM [UserContributions]
            WHERE [Id] IN (SELECT [UserContributionId] FROM [UserContributionDiscCompletionTargets]);

            UPDATE [UserContributions] SET [PartialAction] = 'Keep'
            WHERE [IsPartial] = 0 AND [PartialAction] = 'Clear';

            UPDATE [UserContributionDiscs] SET [PartialAction] = 'Keep'
            WHERE [IsPartial] = 0 AND [PartialAction] = 'Clear';
            """);

        migrationBuilder.DropTable(
            name: "UserContributionDiscCompletionTargets");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributions_Partial",
            table: "UserContributions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserContributions_Partial",
            table: "UserContributions",
            sql: "([IsPartial] = 0 AND [PartialAction] = 'Keep') OR ([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs",
            sql: "([IsPartial] = 0 AND [PartialAction] = 'Keep') OR ([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributions_Partial",
            table: "UserContributions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs");

        migrationBuilder.CreateTable(
            name: "UserContributionDiscCompletionTargets",
            columns: table => new
            {
                UserContributionId = table.Column<int>(type: "int", nullable: false),
                ContentHash = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                DiscIndex = table.Column<int>(type: "int", nullable: false),
                DiscSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                Format = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                MediaSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                MediaType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                OriginalSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ReleaseSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserContributionDiscCompletionTargets", x => x.UserContributionId);
                table.ForeignKey(
                    name: "FK_UserContributionDiscCompletionTargets_UserContributions_UserContributionId",
                    column: x => x.UserContributionId,
                    principalTable: "UserContributions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserContributions_Partial",
            table: "UserContributions",
            sql: "([IsPartial] = 0 AND [PartialAction] IN ('Keep','Clear')) OR ([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs",
            sql: "([IsPartial] = 0 AND [PartialAction] IN ('Keep','Clear')) OR ([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");
    }
}

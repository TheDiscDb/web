using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations;

/// <inheritdoc />
public partial class _20261223175941_AddPartialContributions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PartialAction",
            table: "UserContributions",
            type: "nvarchar(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "Keep");

        migrationBuilder.AddColumn<string>(
            name: "PartialNote",
            table: "UserContributions",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialReason",
            table: "UserContributions",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialAction",
            table: "UserContributionDiscs",
            type: "nvarchar(16)",
            maxLength: 16,
            nullable: false,
            defaultValue: "Keep");

        migrationBuilder.AddColumn<string>(
            name: "PartialNote",
            table: "UserContributionDiscs",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialReason",
            table: "UserContributionDiscs",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialNote",
            table: "Releases",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialReason",
            table: "Releases",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FileSyncPullRequestUrl",
            table: "EditSuggestionChanges",
            type: "nvarchar(2048)",
            maxLength: 2048,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialNote",
            table: "Discs",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "PartialReason",
            table: "Discs",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "UserContributionDiscCompletionTargets",
            columns: table => new
            {
                UserContributionId = table.Column<int>(type: "int", nullable: false),
                MediaType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                MediaSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ReleaseSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                DiscSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                DiscIndex = table.Column<int>(type: "int", nullable: false),
                Format = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                ContentHash = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                OriginalSnapshotJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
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
            sql: "([PartialAction] IN ('Keep','Clear') AND [PartialReason] IS NULL AND [PartialNote] IS NULL) OR ([PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs",
            sql: "([PartialAction] IN ('Keep','Clear') AND [PartialReason] IS NULL AND [PartialNote] IS NULL) OR ([PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Releases_Partial",
            table: "Releases",
            sql: "([PartialReason] IS NULL AND [PartialNote] IS NULL) OR ([PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");

        migrationBuilder.AddCheckConstraint(
            name: "CK_Discs_Partial",
            table: "Discs",
            sql: "([PartialReason] IS NULL AND [PartialNote] IS NULL) OR ([PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UserContributionDiscCompletionTargets");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributions_Partial",
            table: "UserContributions");

        migrationBuilder.DropCheckConstraint(
            name: "CK_UserContributionDiscs_Partial",
            table: "UserContributionDiscs");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Releases_Partial",
            table: "Releases");

        migrationBuilder.DropCheckConstraint(
            name: "CK_Discs_Partial",
            table: "Discs");

        migrationBuilder.DropColumn(
            name: "PartialAction",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "PartialNote",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "PartialReason",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "PartialAction",
            table: "UserContributionDiscs");

        migrationBuilder.DropColumn(
            name: "PartialNote",
            table: "UserContributionDiscs");

        migrationBuilder.DropColumn(
            name: "PartialReason",
            table: "UserContributionDiscs");

        migrationBuilder.DropColumn(
            name: "PartialNote",
            table: "Releases");

        migrationBuilder.DropColumn(
            name: "PartialReason",
            table: "Releases");

        migrationBuilder.DropColumn(
            name: "FileSyncPullRequestUrl",
            table: "EditSuggestionChanges");

        migrationBuilder.DropColumn(
            name: "PartialNote",
            table: "Discs");

        migrationBuilder.DropColumn(
            name: "PartialReason",
            table: "Discs");
    }
}

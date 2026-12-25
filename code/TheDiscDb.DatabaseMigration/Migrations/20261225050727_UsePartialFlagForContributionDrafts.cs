using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.DatabaseMigration.Migrations;

/// <inheritdoc />
public partial class _20261225050727_UsePartialFlagForContributionDrafts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_UserContributions_Partial", "UserContributions");
        migrationBuilder.DropCheckConstraint("CK_UserContributionDiscs_Partial", "UserContributionDiscs");
        migrationBuilder.Sql("""
            UPDATE UserContributions
            SET PartialReason = COALESCE(PartialReason, RememberedPartialReason),
                PartialNote = CASE WHEN PartialReason IS NULL THEN RememberedPartialNote ELSE PartialNote END;
            UPDATE UserContributionDiscs
            SET PartialReason = COALESCE(PartialReason, RememberedPartialReason),
                PartialNote = CASE WHEN PartialReason IS NULL THEN RememberedPartialNote ELSE PartialNote END;
            """);

        migrationBuilder.DropColumn(
            name: "RememberedPartialNote",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "RememberedPartialReason",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "RememberedPartialNote",
            table: "UserContributionDiscs");

        migrationBuilder.DropColumn(
            name: "RememberedPartialReason",
            table: "UserContributionDiscs");

        migrationBuilder.AddColumn<bool>(
            name: "IsPartial",
            table: "UserContributions",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "IsPartial",
            table: "UserContributionDiscs",
            type: "bit",
            nullable: false,
            defaultValue: false);

        migrationBuilder.Sql("""
            UPDATE UserContributions SET IsPartial = CASE WHEN PartialAction = 'Set' THEN 1 ELSE 0 END;
            UPDATE UserContributionDiscs SET IsPartial = CASE WHEN PartialAction = 'Set' THEN 1 ELSE 0 END;
            """);
        migrationBuilder.AddCheckConstraint("CK_UserContributions_Partial", "UserContributions",
            "([IsPartial] = 0 AND [PartialAction] IN ('Keep','Clear')) OR " +
            "([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");
        migrationBuilder.AddCheckConstraint("CK_UserContributionDiscs_Partial", "UserContributionDiscs",
            "([IsPartial] = 0 AND [PartialAction] IN ('Keep','Clear')) OR " +
            "([IsPartial] = 1 AND [PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint("CK_UserContributions_Partial", "UserContributions");
        migrationBuilder.DropCheckConstraint("CK_UserContributionDiscs_Partial", "UserContributionDiscs");
        migrationBuilder.DropColumn(
            name: "IsPartial",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "IsPartial",
            table: "UserContributionDiscs");

        migrationBuilder.AddColumn<string>(
            name: "RememberedPartialNote",
            table: "UserContributions",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RememberedPartialReason",
            table: "UserContributions",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RememberedPartialNote",
            table: "UserContributionDiscs",
            type: "nvarchar(1000)",
            maxLength: 1000,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "RememberedPartialReason",
            table: "UserContributionDiscs",
            type: "nvarchar(64)",
            maxLength: 64,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE UserContributions
            SET RememberedPartialReason = PartialReason, RememberedPartialNote = PartialNote,
                PartialReason = NULL, PartialNote = NULL WHERE PartialAction <> 'Set';
            UPDATE UserContributionDiscs
            SET RememberedPartialReason = PartialReason, RememberedPartialNote = PartialNote,
                PartialReason = NULL, PartialNote = NULL WHERE PartialAction <> 'Set';
            """);
        migrationBuilder.AddCheckConstraint("CK_UserContributions_Partial", "UserContributions",
            "([PartialAction] IN ('Keep','Clear') AND [PartialReason] IS NULL AND [PartialNote] IS NULL) OR " +
            "([PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyOwnThisFormat','MissingDisc','DiscDamagedOrUnreadable','Other'))");
        migrationBuilder.AddCheckConstraint("CK_UserContributionDiscs_Partial", "UserContributionDiscs",
            "([PartialAction] IN ('Keep','Clear') AND [PartialReason] IS NULL AND [PartialNote] IS NULL) OR " +
            "([PartialAction] = 'Set' AND [PartialReason] IS NOT NULL AND [PartialReason] IN ('OnlyIdentifyingMainFeature','ExtrasOutOfScope','LogsOnlyForOthersToComplete','Other'))");
    }
}

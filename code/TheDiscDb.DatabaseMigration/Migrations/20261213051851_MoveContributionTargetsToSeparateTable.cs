using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations;

/// <inheritdoc />
public partial class _20261213051851_MoveContributionTargetsToSeparateTable : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UserContributionTargets",
            columns: table => new
            {
                UserContributionId = table.Column<int>(type: "int", nullable: false),
                MediaType = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                MediaSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ReleaseSlug = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserContributionTargets", x => x.UserContributionId);
                table.ForeignKey(
                    name: "FK_UserContributionTargets_UserContributions_UserContributionId",
                    column: x => x.UserContributionId,
                    principalTable: "UserContributions",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.Sql("""
            INSERT INTO [UserContributionTargets] ([UserContributionId], [MediaType], [MediaSlug], [ReleaseSlug])
            SELECT [Id], [TargetMediaType], [TargetSlug], [TargetReleaseSlug]
            FROM [UserContributions]
            WHERE [TargetMediaType] IS NOT NULL;
            """);

        migrationBuilder.DropColumn(
            name: "TargetDiscSnapshot",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "TargetMediaType",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "TargetReleaseSlug",
            table: "UserContributions");

        migrationBuilder.DropColumn(
            name: "TargetSlug",
            table: "UserContributions");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "TargetDiscSnapshot",
            table: "UserContributions",
            type: "nvarchar(max)",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TargetMediaType",
            table: "UserContributions",
            type: "nvarchar(16)",
            maxLength: 16,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TargetReleaseSlug",
            table: "UserContributions",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TargetSlug",
            table: "UserContributions",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: true);

        migrationBuilder.Sql("""
            UPDATE contribution
            SET [TargetMediaType] = target.[MediaType],
                [TargetSlug] = target.[MediaSlug],
                [TargetReleaseSlug] = target.[ReleaseSlug]
            FROM [UserContributions] contribution
            INNER JOIN [UserContributionTargets] target ON target.[UserContributionId] = contribution.[Id];
            """);

        migrationBuilder.DropTable(
            name: "UserContributionTargets");
    }
}

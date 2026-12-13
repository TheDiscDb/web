using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations;

/// <inheritdoc />
public partial class _20261211002448_AddExistingReleaseContributions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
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

    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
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
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations;

/// <inheritdoc />
public partial class _20261223220516_RememberDiscIncompleteReason : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "RememberedPartialNote",
            table: "UserContributionDiscs");

        migrationBuilder.DropColumn(
            name: "RememberedPartialReason",
            table: "UserContributionDiscs");
    }
}

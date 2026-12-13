using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations;

/// <inheritdoc />
public partial class _20261211002448_AddExistingReleaseContributions : Migration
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
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UserContributionTargets");
    }
}

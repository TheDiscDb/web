using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations
{
    /// <inheritdoc />
    public partial class AddChapterStartSeconds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<double>(
                name: "StartSeconds",
                table: "UserContributionChapters",
                type: "float",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "StartSeconds",
                table: "Chapters",
                type: "float",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "StartSeconds",
                table: "UserContributionChapters");

            migrationBuilder.DropColumn(
                name: "StartSeconds",
                table: "Chapters");
        }
    }
}

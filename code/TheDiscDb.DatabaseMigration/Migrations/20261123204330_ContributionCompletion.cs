using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TheDiscDb.Web.Migrations
{
    /// <inheritdoc />
    public partial class ContributionCompletion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "EstablishedAt",
                table: "AspNetUsers",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ExperienceOverride",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsTrustedContributor",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ContributionSubmissionReviews",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContributionId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SubmittedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<int>(type: "int", nullable: false),
                    IdentityConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    AllDiscsIncluded = table.Column<bool>(type: "bit", nullable: false),
                    ExtrasReviewed = table.Column<bool>(type: "bit", nullable: false),
                    DiscExplanation = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ExtrasExplanation = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    ContentSignature = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContributionSubmissionReviews", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContributionSubmissionReviews_UserContributions_ContributionId",
                        column: x => x.ContributionId,
                        principalTable: "UserContributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ContributorPolicyAudits",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Created = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContributorPolicyAudits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContributionSubmissionReviews_ContributionId_Created",
                table: "ContributionSubmissionReviews",
                columns: new[] { "ContributionId", "Created" });

            migrationBuilder.CreateIndex(
                name: "IX_ContributorPolicyAudits_UserId_Created",
                table: "ContributorPolicyAudits",
                columns: new[] { "UserId", "Created" });

            migrationBuilder.Sql("""
                UPDATE u SET EstablishedAt = SYSDATETIMEOFFSET()
                FROM AspNetUsers u
                WHERE u.EstablishedAt IS NULL
                  AND EXISTS (
                    SELECT 1 FROM UserContributions c
                    WHERE c.UserId = u.Id AND c.Status = N'Imported'
                  );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ContributionSubmissionReviews");

            migrationBuilder.DropTable(
                name: "ContributorPolicyAudits");

            migrationBuilder.DropColumn(
                name: "EstablishedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "ExperienceOverride",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "IsTrustedContributor",
                table: "AspNetUsers");
        }
    }
}
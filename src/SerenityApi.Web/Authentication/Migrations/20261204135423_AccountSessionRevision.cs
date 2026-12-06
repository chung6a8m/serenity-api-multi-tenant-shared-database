using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SerenityApi.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class AccountSessionRevision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSeenAt",
                schema: "auth",
                table: "TokenFamilies",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "SecurityRevision",
                schema: "auth",
                table: "TokenFamilies",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BrowserLoginSessions",
                schema: "auth",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AbsoluteExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BrowserLoginSessions", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TokenFamilies_Subject_SecurityRevision",
                schema: "auth",
                table: "TokenFamilies",
                columns: new[] { "Subject", "SecurityRevision" });

            // Pre-upgrade credentials carry no revision. Queue their protocol cleanup
            // instead of binding them to the current account state.
            migrationBuilder.Sql("""
                UPDATE auth.TokenFamilies SET RevokedAt = SYSUTCDATETIME()
                WHERE SecurityRevision IS NULL AND RevokedAt IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BrowserLoginSessions",
                schema: "auth");

            migrationBuilder.DropIndex(
                name: "IX_TokenFamilies_Subject_SecurityRevision",
                schema: "auth",
                table: "TokenFamilies");

            migrationBuilder.DropColumn(
                name: "LastSeenAt",
                schema: "auth",
                table: "TokenFamilies");

            migrationBuilder.DropColumn(
                name: "SecurityRevision",
                schema: "auth",
                table: "TokenFamilies");
        }
    }
}

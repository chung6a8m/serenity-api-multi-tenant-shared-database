using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SerenityApi.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class BrowserLoginFamilyBinding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "BrowserLoginId",
                schema: "auth",
                table: "TokenFamilies",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TokenFamilies_BrowserLoginId_ClientId",
                schema: "auth",
                table: "TokenFamilies",
                columns: new[] { "BrowserLoginId", "ClientId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TokenFamilies_BrowserLoginId_ClientId",
                schema: "auth",
                table: "TokenFamilies");

            migrationBuilder.DropColumn(
                name: "BrowserLoginId",
                schema: "auth",
                table: "TokenFamilies");
        }
    }
}

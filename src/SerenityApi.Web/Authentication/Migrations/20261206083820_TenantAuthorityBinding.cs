using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SerenityApi.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class TenantAuthorityBinding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "TenantAuthorityVersion",
                schema: "auth",
                table: "TokenFamilies",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "TenantId",
                schema: "auth",
                table: "TokenFamilies",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_TokenFamilies_TenantBinding",
                schema: "auth",
                table: "TokenFamilies",
                sql: "([TenantId] IS NULL AND [TenantAuthorityVersion] IS NULL) OR ([TenantId] IS NOT NULL AND [TenantAuthorityVersion] IS NOT NULL)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Token family tenant bindings must be retained during rollback.");
    }
}

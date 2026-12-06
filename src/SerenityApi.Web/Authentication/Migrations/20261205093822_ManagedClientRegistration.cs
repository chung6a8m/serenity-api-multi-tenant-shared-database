using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SerenityApi.Authentication.Migrations
{
    /// <inheritdoc />
    public partial class ManagedClientRegistration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "ClientGeneration",
                schema: "auth",
                table: "TokenFamilies",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ManagedClients",
                schema: "auth",
                columns: table => new
                {
                    ClientId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    ApplicationId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Fingerprint = table.Column<string>(type: "nchar(64)", fixedLength: true, maxLength: 64, nullable: false),
                    Generation = table.Column<long>(type: "bigint", nullable: false),
                    Enabled = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagedClients", x => x.ClientId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TokenFamilies_ClientId_RevokedAt",
                schema: "auth",
                table: "TokenFamilies",
                columns: new[] { "ClientId", "RevokedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder) =>
            throw new NotSupportedException("Managed client generation tombstones must be retained during rollback.");
    }
}

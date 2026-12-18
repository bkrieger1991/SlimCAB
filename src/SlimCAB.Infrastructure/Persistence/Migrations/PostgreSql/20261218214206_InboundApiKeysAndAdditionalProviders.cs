using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SlimCAB.Infrastructure.Persistence.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class InboundApiKeysAndAdditionalProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "InboundApiKeyId",
                table: "ChangeRequests",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "InboundApiKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    KeyPrefix = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    KeyHashSha256 = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DefaultImportMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DefaultCategory = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DefaultTeamId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultManagedSystemId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    LastUsedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TotalIngestedCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboundApiKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InboundApiKeys_ManagedSystems_DefaultManagedSystemId",
                        column: x => x.DefaultManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_InboundApiKeys_Teams_DefaultTeamId",
                        column: x => x.DefaultTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_InboundApiKeyId_ExternalItemId",
                table: "ChangeRequests",
                columns: new[] { "InboundApiKeyId", "ExternalItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InboundApiKeys_DefaultManagedSystemId",
                table: "InboundApiKeys",
                column: "DefaultManagedSystemId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundApiKeys_DefaultTeamId",
                table: "InboundApiKeys",
                column: "DefaultTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_InboundApiKeys_KeyHashSha256",
                table: "InboundApiKeys",
                column: "KeyHashSha256",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_InboundApiKeys_KeyPrefix",
                table: "InboundApiKeys",
                column: "KeyPrefix");

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeRequests_InboundApiKeys_InboundApiKeyId",
                table: "ChangeRequests",
                column: "InboundApiKeyId",
                principalTable: "InboundApiKeys",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChangeRequests_InboundApiKeys_InboundApiKeyId",
                table: "ChangeRequests");

            migrationBuilder.DropTable(
                name: "InboundApiKeys");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_InboundApiKeyId_ExternalItemId",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "InboundApiKeyId",
                table: "ChangeRequests");
        }
    }
}

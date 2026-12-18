using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SlimCAB.Infrastructure.Persistence.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class ExternalChangeSourceIntegrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "SubmittingTeamId",
                table: "ChangeRequests",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AddColumn<string>(
                name: "ExternalDisplayKey",
                table: "ChangeRequests",
                type: "TEXT",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "ExternalIntegrationId",
                table: "ChangeRequests",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalItemId",
                table: "ChangeRequests",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalStatus",
                table: "ChangeRequests",
                type: "TEXT",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "ExternalIntegrations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 150, nullable: false),
                    ProviderType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    BaseUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    AuthMode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    AuthUsername = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    EncryptedToken = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    MaskedTokenHint = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ScopeFilter = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    LabelMarkersCsv = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    TitleMarkersCsv = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    BodyMarkersCsv = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    LookbackDays = table.Column<int>(type: "INTEGER", nullable: false),
                    IncludeDraftPullRequests = table.Column<bool>(type: "INTEGER", nullable: false),
                    ImportMode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    DefaultCategory = table.Column<string>(type: "TEXT", maxLength: 24, nullable: false),
                    DefaultTeamId = table.Column<Guid>(type: "TEXT", nullable: true),
                    DefaultManagedSystemId = table.Column<Guid>(type: "TEXT", nullable: true),
                    PollingIntervalMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsAutoPaused = table.Column<bool>(type: "INTEGER", nullable: false),
                    ConsecutiveAuthFailures = table.Column<int>(type: "INTEGER", nullable: false),
                    LastSyncedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastSyncOutcome = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    LastSyncMessage = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    LastSyncImportedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExternalIntegrations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExternalIntegrations_ManagedSystems_DefaultManagedSystemId",
                        column: x => x.DefaultManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ExternalIntegrations_Teams_DefaultTeamId",
                        column: x => x.DefaultTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_ExternalIntegrationId_ExternalItemId",
                table: "ChangeRequests",
                columns: new[] { "ExternalIntegrationId", "ExternalItemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIntegrations_DefaultManagedSystemId",
                table: "ExternalIntegrations",
                column: "DefaultManagedSystemId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIntegrations_DefaultTeamId",
                table: "ExternalIntegrations",
                column: "DefaultTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_ExternalIntegrations_IsActive",
                table: "ExternalIntegrations",
                column: "IsActive");

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeRequests_ExternalIntegrations_ExternalIntegrationId",
                table: "ChangeRequests",
                column: "ExternalIntegrationId",
                principalTable: "ExternalIntegrations",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChangeRequests_ExternalIntegrations_ExternalIntegrationId",
                table: "ChangeRequests");

            migrationBuilder.DropTable(
                name: "ExternalIntegrations");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_ExternalIntegrationId_ExternalItemId",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "ExternalDisplayKey",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "ExternalIntegrationId",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "ExternalItemId",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "ExternalStatus",
                table: "ChangeRequests");

            migrationBuilder.AlterColumn<Guid>(
                name: "SubmittingTeamId",
                table: "ChangeRequests",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}

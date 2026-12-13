using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SlimCAB.Infrastructure.Persistence.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class MultiAffectedSystems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ChangeRequests_ManagedSystems_PrimarySystemId",
                table: "ChangeRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_ChangeTemplates_ManagedSystems_PrimarySystemId",
                table: "ChangeTemplates");

            migrationBuilder.DropIndex(
                name: "IX_ChangeTemplates_PrimarySystemId",
                table: "ChangeTemplates");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_PrimarySystemId_Status",
                table: "ChangeRequests");

            migrationBuilder.DropColumn(
                name: "PrimarySystemId",
                table: "ChangeTemplates");

            migrationBuilder.DropColumn(
                name: "PrimarySystemId",
                table: "ChangeRequests");

            migrationBuilder.CreateTable(
                name: "ChangeTemplateAffectedSystems",
                columns: table => new
                {
                    ChangeTemplateId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagedSystemId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeTemplateAffectedSystems", x => new { x.ChangeTemplateId, x.ManagedSystemId });
                    table.ForeignKey(
                        name: "FK_ChangeTemplateAffectedSystems_ChangeTemplates_ChangeTemplat~",
                        column: x => x.ChangeTemplateId,
                        principalTable: "ChangeTemplates",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChangeTemplateAffectedSystems_ManagedSystems_ManagedSystemId",
                        column: x => x.ManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_Status",
                table: "ChangeRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeTemplateAffectedSystems_ManagedSystemId",
                table: "ChangeTemplateAffectedSystems",
                column: "ManagedSystemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ChangeTemplateAffectedSystems");

            migrationBuilder.DropIndex(
                name: "IX_ChangeRequests_Status",
                table: "ChangeRequests");

            migrationBuilder.AddColumn<Guid>(
                name: "PrimarySystemId",
                table: "ChangeTemplates",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<Guid>(
                name: "PrimarySystemId",
                table: "ChangeRequests",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.CreateIndex(
                name: "IX_ChangeTemplates_PrimarySystemId",
                table: "ChangeTemplates",
                column: "PrimarySystemId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_PrimarySystemId_Status",
                table: "ChangeRequests",
                columns: new[] { "PrimarySystemId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeRequests_ManagedSystems_PrimarySystemId",
                table: "ChangeRequests",
                column: "PrimarySystemId",
                principalTable: "ManagedSystems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ChangeTemplates_ManagedSystems_PrimarySystemId",
                table: "ChangeTemplates",
                column: "PrimarySystemId",
                principalTable: "ManagedSystems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}

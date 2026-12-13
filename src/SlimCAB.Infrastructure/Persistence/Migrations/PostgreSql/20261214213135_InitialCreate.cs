using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SlimCAB.Infrastructure.Persistence.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CabMeetings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduledAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    StartedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ClosedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    CurrentItemId = table.Column<Guid>(type: "uuid", nullable: true),
                    TimeboxSecondsPerItem = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SummaryMarkdownSnapshot = table.Column<string>(type: "text", nullable: false),
                    SummaryPlainTextSnapshot = table.Column<string>(type: "text", nullable: false),
                    StartedByUserId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CabMeetings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FreezeWindows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    StartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    EndUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Severity = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    AppliesToAllSystems = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FreezeWindows", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Sites",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IsGlobal = table.Column<bool>(type: "boolean", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Sites", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Teams",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ShortCode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    ColorHex = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Teams", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FreezeWindowSites",
                columns: table => new
                {
                    FreezeWindowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FreezeWindowSites", x => new { x.FreezeWindowId, x.SiteId });
                    table.ForeignKey(
                        name: "FK_FreezeWindowSites_FreezeWindows_FreezeWindowId",
                        column: x => x.FreezeWindowId,
                        principalTable: "FreezeWindows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FreezeWindowSites_Sites_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Sites",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AppUsers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalSubject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Username = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Email = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Role = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsLocalAccount = table.Column<bool>(type: "boolean", nullable: false),
                    PasswordHash = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AppUsers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AppUsers_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "CabMeetingTeamAttendances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CabMeetingId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConfirmedNoChanges = table.Column<bool>(type: "boolean", nullable: false),
                    ConfirmedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CabMeetingTeamAttendances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CabMeetingTeamAttendances_CabMeetings_CabMeetingId",
                        column: x => x.CabMeetingId,
                        principalTable: "CabMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CabMeetingTeamAttendances_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ManagedSystems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Code = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    OwnerTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    Criticality = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManagedSystems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ManagedSystems_Teams_OwnerTeamId",
                        column: x => x.OwnerTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SubmittingTeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrimarySystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    PlannedStartUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PlannedEndUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ActualCompletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ImpactLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DowntimeMinutes = table.Column<int>(type: "integer", nullable: false),
                    RiskLevel = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    TestStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RollbackCapability = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RollbackNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    StakeholdersToNotify = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FreezeExceptionReason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DiscussionRequested = table.Column<bool>(type: "boolean", nullable: false),
                    NeedsPostReview = table.Column<bool>(type: "boolean", nullable: false),
                    CausedIncident = table.Column<bool>(type: "boolean", nullable: false),
                    IncidentReferenceUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    IncidentNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    TemplateId = table.Column<Guid>(type: "uuid", nullable: true),
                    SeriesOccurrenceDateUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeRequests_AppUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AppUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequests_ManagedSystems_PrimarySystemId",
                        column: x => x.PrimarySystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeRequests_Teams_SubmittingTeamId",
                        column: x => x.SubmittingTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeTemplates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    TeamId = table.Column<Guid>(type: "uuid", nullable: false),
                    PrimarySystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefaultCategory = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DefaultImpactLevel = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DefaultDowntimeMinutes = table.Column<int>(type: "integer", nullable: false),
                    DefaultRiskLevel = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DefaultTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DefaultSummary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    DefaultRollbackNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    RecurrencePattern = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    DayOfWeek = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    StartHourUtc = table.Column<int>(type: "integer", nullable: false),
                    StartMinuteUtc = table.Column<int>(type: "integer", nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    AnchorDateUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    SkippedDatesCsv = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeTemplates", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeTemplates_ManagedSystems_PrimarySystemId",
                        column: x => x.PrimarySystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ChangeTemplates_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "FreezeWindowSystems",
                columns: table => new
                {
                    FreezeWindowId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagedSystemId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FreezeWindowSystems", x => new { x.FreezeWindowId, x.ManagedSystemId });
                    table.ForeignKey(
                        name: "FK_FreezeWindowSystems_FreezeWindows_FreezeWindowId",
                        column: x => x.FreezeWindowId,
                        principalTable: "FreezeWindows",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_FreezeWindowSystems_ManagedSystems_ManagedSystemId",
                        column: x => x.ManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SystemDependencies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceSystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetSystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    DependencyType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Notes = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemDependencies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SystemDependencies_ManagedSystems_SourceSystemId",
                        column: x => x.SourceSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SystemDependencies_ManagedSystems_TargetSystemId",
                        column: x => x.TargetSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SystemSites",
                columns: table => new
                {
                    ManagedSystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SystemSites", x => new { x.ManagedSystemId, x.SiteId });
                    table.ForeignKey(
                        name: "FK_SystemSites_ManagedSystems_ManagedSystemId",
                        column: x => x.ManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SystemSites_Sites_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Sites",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "UrlMatchRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagedSystemId = table.Column<Guid>(type: "uuid", nullable: false),
                    Pattern = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    PatternType = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    LabelTemplate = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UrlMatchRules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UrlMatchRules_ManagedSystems_ManagedSystemId",
                        column: x => x.ManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AuditEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    EntityType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ActorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorDisplayName = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    ActorTeamName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    EventType = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    DetailsJson = table.Column<string>(type: "text", nullable: false),
                    CabMeetingId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditEvents_ChangeRequests_ChangeRequestId",
                        column: x => x.ChangeRequestId,
                        principalTable: "ChangeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CabMeetingItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CabMeetingId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    Section = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ConditionsCsv = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ModeratorNotes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ClarificationTeamsCsv = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    DecidedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CabMeetingItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CabMeetingItems_CabMeetings_CabMeetingId",
                        column: x => x.CabMeetingId,
                        principalTable: "CabMeetings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CabMeetingItems_ChangeRequests_ChangeRequestId",
                        column: x => x.ChangeRequestId,
                        principalTable: "ChangeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeAffectedSites",
                columns: table => new
                {
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    SiteId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeAffectedSites", x => new { x.ChangeRequestId, x.SiteId });
                    table.ForeignKey(
                        name: "FK_ChangeAffectedSites_ChangeRequests_ChangeRequestId",
                        column: x => x.ChangeRequestId,
                        principalTable: "ChangeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChangeAffectedSites_Sites_SiteId",
                        column: x => x.SiteId,
                        principalTable: "Sites",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeAffectedSystems",
                columns: table => new
                {
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    ManagedSystemId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeAffectedSystems", x => new { x.ChangeRequestId, x.ManagedSystemId });
                    table.ForeignKey(
                        name: "FK_ChangeAffectedSystems_ChangeRequests_ChangeRequestId",
                        column: x => x.ChangeRequestId,
                        principalTable: "ChangeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ChangeAffectedSystems_ManagedSystems_ManagedSystemId",
                        column: x => x.ManagedSystemId,
                        principalTable: "ManagedSystems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ChangeReferenceLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangeRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    Url = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeReferenceLinks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ChangeReferenceLinks_ChangeRequests_ChangeRequestId",
                        column: x => x.ChangeRequestId,
                        principalTable: "ChangeRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_TeamId",
                table: "AppUsers",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_AppUsers_Username",
                table: "AppUsers",
                column: "Username",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_ChangeRequestId_OccurredAtUtc",
                table: "AuditEvents",
                columns: new[] { "ChangeRequestId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEvents_OccurredAtUtc",
                table: "AuditEvents",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_CabMeetingItems_CabMeetingId",
                table: "CabMeetingItems",
                column: "CabMeetingId");

            migrationBuilder.CreateIndex(
                name: "IX_CabMeetingItems_ChangeRequestId",
                table: "CabMeetingItems",
                column: "ChangeRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CabMeetingTeamAttendances_CabMeetingId_TeamId",
                table: "CabMeetingTeamAttendances",
                columns: new[] { "CabMeetingId", "TeamId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CabMeetingTeamAttendances_TeamId",
                table: "CabMeetingTeamAttendances",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeAffectedSites_SiteId",
                table: "ChangeAffectedSites",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeAffectedSystems_ManagedSystemId",
                table: "ChangeAffectedSystems",
                column: "ManagedSystemId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeReferenceLinks_ChangeRequestId",
                table: "ChangeReferenceLinks",
                column: "ChangeRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_ActualCompletedAtUtc",
                table: "ChangeRequests",
                column: "ActualCompletedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_CreatedByUserId",
                table: "ChangeRequests",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_PlannedStartUtc_PlannedEndUtc",
                table: "ChangeRequests",
                columns: new[] { "PlannedStartUtc", "PlannedEndUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_PrimarySystemId_Status",
                table: "ChangeRequests",
                columns: new[] { "PrimarySystemId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeRequests_SubmittingTeamId_Status",
                table: "ChangeRequests",
                columns: new[] { "SubmittingTeamId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ChangeTemplates_PrimarySystemId",
                table: "ChangeTemplates",
                column: "PrimarySystemId");

            migrationBuilder.CreateIndex(
                name: "IX_ChangeTemplates_TeamId",
                table: "ChangeTemplates",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_FreezeWindows_StartUtc_EndUtc",
                table: "FreezeWindows",
                columns: new[] { "StartUtc", "EndUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_FreezeWindowSites_SiteId",
                table: "FreezeWindowSites",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_FreezeWindowSystems_ManagedSystemId",
                table: "FreezeWindowSystems",
                column: "ManagedSystemId");

            migrationBuilder.CreateIndex(
                name: "IX_ManagedSystems_Code",
                table: "ManagedSystems",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ManagedSystems_OwnerTeamId",
                table: "ManagedSystems",
                column: "OwnerTeamId");

            migrationBuilder.CreateIndex(
                name: "IX_Sites_Code",
                table: "Sites",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemDependencies_SourceSystemId_TargetSystemId",
                table: "SystemDependencies",
                columns: new[] { "SourceSystemId", "TargetSystemId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SystemDependencies_TargetSystemId",
                table: "SystemDependencies",
                column: "TargetSystemId");

            migrationBuilder.CreateIndex(
                name: "IX_SystemSites_SiteId",
                table: "SystemSites",
                column: "SiteId");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_ShortCode",
                table: "Teams",
                column: "ShortCode",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_UrlMatchRules_ManagedSystemId",
                table: "UrlMatchRules",
                column: "ManagedSystemId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditEvents");

            migrationBuilder.DropTable(
                name: "CabMeetingItems");

            migrationBuilder.DropTable(
                name: "CabMeetingTeamAttendances");

            migrationBuilder.DropTable(
                name: "ChangeAffectedSites");

            migrationBuilder.DropTable(
                name: "ChangeAffectedSystems");

            migrationBuilder.DropTable(
                name: "ChangeReferenceLinks");

            migrationBuilder.DropTable(
                name: "ChangeTemplates");

            migrationBuilder.DropTable(
                name: "FreezeWindowSites");

            migrationBuilder.DropTable(
                name: "FreezeWindowSystems");

            migrationBuilder.DropTable(
                name: "SystemDependencies");

            migrationBuilder.DropTable(
                name: "SystemSites");

            migrationBuilder.DropTable(
                name: "UrlMatchRules");

            migrationBuilder.DropTable(
                name: "CabMeetings");

            migrationBuilder.DropTable(
                name: "ChangeRequests");

            migrationBuilder.DropTable(
                name: "FreezeWindows");

            migrationBuilder.DropTable(
                name: "Sites");

            migrationBuilder.DropTable(
                name: "AppUsers");

            migrationBuilder.DropTable(
                name: "ManagedSystems");

            migrationBuilder.DropTable(
                name: "Teams");
        }
    }
}

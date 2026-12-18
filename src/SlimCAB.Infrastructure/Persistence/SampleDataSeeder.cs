using Microsoft.EntityFrameworkCore;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Admin;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;

namespace SlimCAB.Infrastructure.Persistence;

/// <summary>
/// Generates a realistic 30-day dataset covering past history, active incidents, overdue feedback, and upcoming CAB items.
/// </summary>
public sealed class SampleDataSeeder : ISampleDataSeeder
{
    private readonly IDbContextFactory<AppDbContext> _dbFactory;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly IDateTimeProvider _clock;

    public SampleDataSeeder(
        IDbContextFactory<AppDbContext> dbFactory,
        IPasswordHasherService passwordHasher,
        IDateTimeProvider clock)
    {
        _dbFactory = dbFactory;
        _passwordHasher = passwordHasher;
        _clock = clock;
    }

    public async Task<SampleSeedResult> SeedAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await _dbFactory.CreateDbContextAsync(cancellationToken);

        if (await db.ManagedSystems.AnyAsync(s => s.Code == "ERP-CORE", cancellationToken))
        {
            return new SampleSeedResult(
                AlreadySeeded: true,
                TeamsCreated: 0,
                SystemsCreated: 0,
                ChangesCreated: 0,
                MeetingsCreated: 0,
                Message: "Sample dataset is already present (ERP-CORE exists).");
        }

        var now = _clock.UtcNow;

        // 1. Sites
        var globalSite = await db.Sites.FirstOrDefaultAsync(s => s.IsGlobal, cancellationToken);
        if (globalSite is null)
        {
            globalSite = new Site { Name = "All Sites (Global)", Code = "GLOBAL", IsGlobal = true, IsActive = true };
            db.Sites.Add(globalSite);
        }

        var plant1 = new Site { Name = "Plant 1 - Assembly", Code = "PLANT-1", IsGlobal = false, IsActive = true };
        var plant2 = new Site { Name = "Plant 2 - Logistics", Code = "PLANT-2", IsGlobal = false, IsActive = true };
        var hq = new Site { Name = "Headquarters", Code = "HQ", IsGlobal = false, IsActive = true };
        db.Sites.AddRange(plant1, plant2, hq);

        // 2. Teams
        var defaultTeam = await db.Teams.FirstOrDefaultAsync(cancellationToken);
        var erpTeam = new Team { Name = "ERP & Finance", ShortCode = "ERP", ColorHex = "#3B82F6" };
        var mesTeam = new Team { Name = "Shopfloor & MES", ShortCode = "MES", ColorHex = "#10B981" };
        var wmsTeam = new Team { Name = "Warehouse & Logistics", ShortCode = "WMS", ColorHex = "#F59E0B" };
        var infraTeam = new Team { Name = "Platform & Infrastructure", ShortCode = "INFRA", ColorHex = "#8B5CF6" };
        var ediTeam = new Team { Name = "Integration & EDI", ShortCode = "EDI", ColorHex = "#06B6D4" };
        var biTeam = new Team { Name = "BI & Reporting", ShortCode = "BI", ColorHex = "#EC4899" };

        var teams = new[] { erpTeam, mesTeam, wmsTeam, infraTeam, ediTeam, biTeam };
        db.Teams.AddRange(teams);

        // 3. Demo Users
        var adminUser = await db.AppUsers.FirstOrDefaultAsync(u => u.Role == UserRole.Admin, cancellationToken);
        var demoUsers = new List<AppUser>
        {
            CreateUser("cab.moderator", "Sarah Miller", "sarah.miller@example.internal", UserRole.Moderator, erpTeam.Id, now),
            CreateUser("mes.lead", "Jonas Weber", "jonas.weber@example.internal", UserRole.TeamMember, mesTeam.Id, now),
            CreateUser("wms.dev", "Lukas Becker", "lukas.becker@example.internal", UserRole.TeamMember, wmsTeam.Id, now),
            CreateUser("infra.ops", "Hannah Klein", "hannah.klein@example.internal", UserRole.TeamMember, infraTeam.Id, now),
            CreateUser("edi.dev", "Marco Rossi", "marco.rossi@example.internal", UserRole.TeamMember, ediTeam.Id, now),
            CreateUser("qm.auditor", "Elena Vogel", "elena.vogel@example.internal", UserRole.Viewer, biTeam.Id, now)
        };
        foreach (var u in demoUsers)
        {
            if (!await db.AppUsers.AnyAsync(existing => existing.Username == u.Username, cancellationToken))
            {
                db.AppUsers.Add(u);
            }
        }

        var primaryActor = adminUser ?? demoUsers[0];
        var adminTeamId = adminUser?.TeamId ?? defaultTeam?.Id ?? erpTeam.Id;

        // 4. Managed Systems (12 systems)
        ManagedSystem MakeSys(string code, string name, string desc, Team owner, SystemCriticality crit, params Site[] sites)
        {
            var sys = new ManagedSystem
            {
                Code = code,
                Name = name,
                Description = desc,
                OwnerTeamId = owner.Id,
                Criticality = crit,
                IsActive = true
            };
            foreach (var site in sites)
            {
                sys.SystemSites.Add(new SystemSite { ManagedSystemId = sys.Id, SiteId = site.Id });
            }
            return sys;
        }

        var erpCore = MakeSys("ERP-CORE", "ERP Core Finance & Orders", "Central enterprise resource planning", erpTeam, SystemCriticality.Critical, globalSite, hq);
        var mesLine1 = MakeSys("MES-LINE1", "MES Assembly Line 1", "Shopfloor production execution control", mesTeam, SystemCriticality.Critical, plant1);
        var mesLabel = MakeSys("MES-LABEL", "Shopfloor Label Printing", "Barcode and pallet label spooler", mesTeam, SystemCriticality.High, plant1, plant2);
        var wmsCore = MakeSys("WMS-CORE", "Warehouse Management", "Automated high-bay and shipping control", wmsTeam, SystemCriticality.Critical, plant2);
        var ediGw = MakeSys("EDI-GW", "EDI Message Gateway", "B2B and internal XML/IDoc routing", ediTeam, SystemCriticality.High, globalSite);
        var authSso = MakeSys("AUTH-SSO", "Identity & SSO Broker", "Internal authentication gateway", infraTeam, SystemCriticality.Critical, globalSite);
        var dbCluster = MakeSys("DB-CLUSTER", "Primary SQL Cluster", "Shared transactional database cluster", infraTeam, SystemCriticality.Critical, globalSite);
        var netCore = MakeSys("NET-CORE", "Core Campus Network", "VLANs, firewalls, and plant VPN", infraTeam, SystemCriticality.High, plant1, plant2, hq);
        var apiOrders = MakeSys("API-ORDERS", "Order Ingestion Service", "Distributed microservice for order intake", erpTeam, SystemCriticality.High, hq);
        var apiBilling = MakeSys("API-BILLING", "Invoice & Billing Service", "Distributed billing calculation service", erpTeam, SystemCriticality.High, hq);
        var biDwh = MakeSys("BI-DWH", "Manufacturing Data Warehouse", "Nightly KPI and production reporting", biTeam, SystemCriticality.Medium, hq);
        var portalInt = MakeSys("PORTAL-INT", "Internal Operations Portal", "Employee shift and maintenance portal", infraTeam, SystemCriticality.Low, globalSite);

        var systems = new[] { erpCore, mesLine1, mesLabel, wmsCore, ediGw, authSso, dbCluster, netCore, apiOrders, apiBilling, biDwh, portalInt };
        db.ManagedSystems.AddRange(systems);

        void AddChecklist(ManagedSystem sys, params string[] items)
        {
            for (var i = 0; i < items.Length; i++)
            {
                db.SystemChecklistItems.Add(new SystemChecklistItem
                {
                    ManagedSystemId = sys.Id,
                    Label = items[i],
                    SortOrder = (i + 1) * 10
                });
            }
        }

        AddChecklist(erpCore, "Unit Tests", "E2E Tests", "Runbook Update", "Backup Verified");
        AddChecklist(apiBilling, "Unit Tests", "E2E Tests", "Contract Tests");
        AddChecklist(apiOrders, "Unit Tests", "E2E Tests", "Manual Smoke Test");
        AddChecklist(mesLine1, "E2E Tests", "Shift Lead Notified", "Backup Verified");
        AddChecklist(dbCluster, "Backup Verified", "Migration Rollback Tested", "Runbook Update");
        AddChecklist(wmsCore, "Unit Tests", "Manual Smoke Test", "Runbook Update");

        // 5. Directed Acyclic Dependencies (11 edges)
        db.SystemDependencies.AddRange(
            new SystemDependency { SourceSystemId = mesLabel.Id, TargetSystemId = mesLine1.Id, DependencyType = DependencyType.DependsOn, Notes = "Receives print triggers per work order" },
            new SystemDependency { SourceSystemId = mesLine1.Id, TargetSystemId = ediGw.Id, DependencyType = DependencyType.DependsOn, Notes = "Production confirmations via async queue" },
            new SystemDependency { SourceSystemId = ediGw.Id, TargetSystemId = erpCore.Id, DependencyType = DependencyType.DependsOn, Notes = "Posts bookings to ERP ledger" },
            new SystemDependency { SourceSystemId = erpCore.Id, TargetSystemId = dbCluster.Id, DependencyType = DependencyType.DependsOn, Notes = "Primary transactional storage" },
            new SystemDependency { SourceSystemId = wmsCore.Id, TargetSystemId = ediGw.Id, DependencyType = DependencyType.DependsOn, Notes = "Shipping notices and stock sync" },
            new SystemDependency { SourceSystemId = wmsCore.Id, TargetSystemId = dbCluster.Id, DependencyType = DependencyType.DependsOn, Notes = "Warehouse inventory database" },
            new SystemDependency { SourceSystemId = apiOrders.Id, TargetSystemId = apiBilling.Id, DependencyType = DependencyType.Impacts, Notes = "Publishes order-confirmed domain events" },
            new SystemDependency { SourceSystemId = apiBilling.Id, TargetSystemId = erpCore.Id, DependencyType = DependencyType.DependsOn, Notes = "Submits invoice batches" },
            new SystemDependency { SourceSystemId = apiOrders.Id, TargetSystemId = authSso.Id, DependencyType = DependencyType.DependsOn, Notes = "Validates service tokens" },
            new SystemDependency { SourceSystemId = biDwh.Id, TargetSystemId = erpCore.Id, DependencyType = DependencyType.DependsOn, Notes = "Nightly ETL extraction" },
            new SystemDependency { SourceSystemId = portalInt.Id, TargetSystemId = authSso.Id, DependencyType = DependencyType.DependsOn, Notes = "User login session" }
        );

        // 6. Local URL Match Rules (generic patterns)
        db.UrlMatchRules.AddRange(
            new UrlMatchRule { ManagedSystemId = erpCore.Id, Pattern = "git.internal/erp/*", PatternType = UrlPatternType.Prefix, LabelTemplate = "Repo #{last}", Priority = 10 },
            new UrlMatchRule { ManagedSystemId = mesLine1.Id, Pattern = "git.internal/mes/*", PatternType = UrlPatternType.Prefix, LabelTemplate = "MES #{last}", Priority = 10 },
            new UrlMatchRule { ManagedSystemId = wmsCore.Id, Pattern = "git.internal/wms/*", PatternType = UrlPatternType.Prefix, LabelTemplate = "WMS #{last}", Priority = 10 },
            new UrlMatchRule { ManagedSystemId = dbCluster.Id, Pattern = "git.internal/platform/*", PatternType = UrlPatternType.Prefix, LabelTemplate = "Platform #{last}", Priority = 20 },
            new UrlMatchRule { ManagedSystemId = erpCore.Id, Pattern = @"tracker\.internal/browse/(ERP-\d+)", PatternType = UrlPatternType.Regex, LabelTemplate = "Ticket {1}", Priority = 5 },
            new UrlMatchRule { ManagedSystemId = mesLabel.Id, Pattern = @"tracker\.internal/browse/(MES-\d+)", PatternType = UrlPatternType.Regex, LabelTemplate = "Ticket {1}", Priority = 5 }
        );

        // 7. Freeze Windows (3 windows)
        var pastFreeze = new FreezeWindow
        {
            Title = "November Month-End Closing",
            Reason = "Financial ledger reconciliation and inventory lock",
            StartUtc = now.Date.AddDays(-14),
            EndUtc = now.Date.AddDays(-12),
            Severity = FreezeSeverity.HardFreeze,
            AppliesToAllSystems = false,
            IsActive = true,
            TargetSystems = [new FreezeWindowSystem { ManagedSystemId = erpCore.Id }, new FreezeWindowSystem { ManagedSystemId = apiBilling.Id }]
        };
        var futureFreeze = new FreezeWindow
        {
            Title = "Year-End Inventory Freeze",
            Reason = "Annual physical stocktake across plants and warehouse",
            StartUtc = now.Date.AddDays(3),
            EndUtc = now.Date.AddDays(6),
            Severity = FreezeSeverity.HardFreeze,
            AppliesToAllSystems = true,
            IsActive = true
        };
        var peakWarning = new FreezeWindow
        {
            Title = "Morning Peak Production Window",
            Reason = "High assembly throughput; avoid restarts without plant coordination",
            StartUtc = now.Date.AddDays(1).AddHours(6),
            EndUtc = now.Date.AddDays(1).AddHours(14),
            Severity = FreezeSeverity.SoftWarning,
            AppliesToAllSystems = false,
            IsActive = true,
            TargetSites = [new FreezeWindowSite { SiteId = plant1.Id }]
        };
        db.FreezeWindows.AddRange(pastFreeze, futureFreeze, peakWarning);

        // 8. Changes across the last 30 days + upcoming 7 days (48 changes total)
        var changes = new List<ChangeRequest>();
        var auditEvents = new List<AuditEvent>();

        ChangeRequest AddChange(
            string title,
            string summary,
            Guid teamId,
            string teamName,
            AppUser actor,
            ManagedSystem[] affectedSystems,
            Site[] affectedSites,
            ChangeCategory category,
            ChangeStatus status,
            DateTime? plannedStart,
            DateTime? plannedEnd,
            DateTime? completedAt,
            ImpactLevel impact,
            int downtimeMin,
            RiskLevel risk,
            TestStatus testStatus,
            RollbackCapability rollbackCap,
            string rollbackNotes,
            string linkUrl,
            string linkLabel,
            int leadHours = 48,
            string freezeReason = "",
            bool causedIncident = false,
            string incidentUrl = "",
            string incidentNotes = "",
            bool discussionRequested = false,
            bool needsPostReview = false)
        {
            var createdAt = (plannedStart ?? now).AddHours(-leadHours);
            var ch = new ChangeRequest
            {
                Id = Guid.NewGuid(),
                Title = title,
                Summary = summary,
                SubmittingTeamId = teamId,
                Category = category,
                Status = status,
                PlannedStartUtc = plannedStart,
                PlannedEndUtc = plannedEnd,
                ActualCompletedAtUtc = completedAt,
                ImpactLevel = impact,
                DowntimeMinutes = downtimeMin,
                RiskLevel = risk,
                TestStatus = testStatus,
                RollbackCapability = rollbackCap,
                RollbackNotes = rollbackNotes,
                FreezeExceptionReason = freezeReason,
                CausedIncident = causedIncident,
                IncidentReferenceUrl = incidentUrl,
                IncidentNotes = incidentNotes,
                DiscussionRequested = discussionRequested,
                NeedsPostReview = needsPostReview,
                CreatedByUserId = actor.Id,
                CreatedAtUtc = createdAt,
                UpdatedAtUtc = completedAt ?? createdAt
            };

            foreach (var sys in affectedSystems)
            {
                ch.AffectedSystems.Add(new ChangeAffectedSystem { ChangeRequestId = ch.Id, ManagedSystemId = sys.Id });
            }
            foreach (var site in affectedSites)
            {
                ch.AffectedSites.Add(new ChangeAffectedSite { ChangeRequestId = ch.Id, SiteId = site.Id });
            }
            if (!string.IsNullOrWhiteSpace(linkUrl))
            {
                ch.ReferenceLinks.Add(new ChangeReferenceLink { ChangeRequestId = ch.Id, Url = linkUrl, Label = linkLabel });
            }

            changes.Add(ch);

            auditEvents.Add(new AuditEvent
            {
                ChangeRequestId = ch.Id,
                EntityType = nameof(ChangeRequest),
                EntityId = ch.Id,
                OccurredAtUtc = createdAt,
                ActorUserId = actor.Id,
                ActorDisplayName = actor.DisplayName,
                ActorTeamName = teamName,
                EventType = AuditEventType.Created,
                Summary = $"Change created in status {ChangeStatus.Scheduled}"
            });

            if (status is ChangeStatus.Approved or ChangeStatus.Completed or ChangeStatus.RolledBack)
            {
                auditEvents.Add(new AuditEvent
                {
                    ChangeRequestId = ch.Id,
                    EntityType = nameof(ChangeRequest),
                    EntityId = ch.Id,
                    OccurredAtUtc = createdAt.AddHours(Math.Min(12, leadHours / 2)),
                    ActorUserId = demoUsers[0].Id,
                    ActorDisplayName = demoUsers[0].DisplayName,
                    ActorTeamName = erpTeam.Name,
                    EventType = AuditEventType.Approved,
                    Summary = "Approved in CAB meeting"
                });
            }

            if (status == ChangeStatus.Completed && completedAt.HasValue)
            {
                auditEvents.Add(new AuditEvent
                {
                    ChangeRequestId = ch.Id,
                    EntityType = nameof(ChangeRequest),
                    EntityId = ch.Id,
                    OccurredAtUtc = completedAt.Value,
                    ActorUserId = actor.Id,
                    ActorDisplayName = actor.DisplayName,
                    ActorTeamName = teamName,
                    EventType = AuditEventType.Completed,
                    Summary = "Marked as completed"
                });
            }
            else if (status == ChangeStatus.RolledBack && completedAt.HasValue)
            {
                auditEvents.Add(new AuditEvent
                {
                    ChangeRequestId = ch.Id,
                    EntityType = nameof(ChangeRequest),
                    EntityId = ch.Id,
                    OccurredAtUtc = completedAt.Value,
                    ActorUserId = actor.Id,
                    ActorDisplayName = actor.DisplayName,
                    ActorTeamName = teamName,
                    EventType = AuditEventType.RolledBack,
                    Summary = "Rolled back after verification failure"
                });
            }

            if (causedIncident)
            {
                auditEvents.Add(new AuditEvent
                {
                    ChangeRequestId = ch.Id,
                    EntityType = nameof(ChangeRequest),
                    EntityId = ch.Id,
                    OccurredAtUtc = (completedAt ?? now).AddHours(1),
                    ActorUserId = demoUsers[0].Id,
                    ActorDisplayName = demoUsers[0].DisplayName,
                    ActorTeamName = erpTeam.Name,
                    EventType = AuditEventType.FlaggedAsIncidentCause,
                    Summary = $"Flagged as incident cause: {incidentNotes}"
                });
            }

            return ch;
        }

        // Past 30 days completed changes (28 realistic entries across weeks 1..4)
        var pastSpecs = new (int DaysAgo, int Hour, int DurMin, string Title, string Summary, Team Team, AppUser Actor, ManagedSystem[] Sys, Site[] Sites, ChangeCategory Cat, ImpactLevel Imp, RiskLevel Risk, string Link, string Label, int LeadHrs, string Freeze)[]
        {
            (29, 17, 30, "WMS Scanner Firmware Rollout", "Update handheld barcode firmware to v4.2 for faster scan confirmation.", wmsTeam, demoUsers[2], [wmsCore], [plant2], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/wms/scanner/merge/101", "WMS #101", 72, ""),
            (28, 6, 45, "BI Nightly ETL Partitioning", "Split daily production fact tables by month to reduce report runtime.", biTeam, demoUsers[5], [biDwh], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://git.internal/bi/etl/merge/44", "BI #44", 96, ""),
            (27, 18, 60, "Core Switch OS Security Patch", "Apply vendor security patch on Plant 1 distribution switches.", infraTeam, demoUsers[3], [netCore], [plant1], ChangeCategory.Normal, ImpactLevel.BriefInterruption, RiskLevel.Medium, "https://git.internal/platform/net/merge/88", "Platform #88", 120, ""),
            (26, 7, 30, "Order & Billing Event Contract v2", "Add tax jurisdiction field across Order Ingestion and Billing microservices.", erpTeam, demoUsers[0], [apiOrders, apiBilling], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Medium, "https://git.internal/erp/orders/merge/312", "Repo #312", 72, ""),
            (25, 19, 20, "SSO Session Timeout Adjustment", "Set internal web session idle timeout to 12 hours for shift terminals.", infraTeam, demoUsers[3], [authSso, portalInt], [globalSite], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/platform/sso/merge/52", "Platform #52", 48, ""),
            (24, 16, 40, "MES Assembly Line 1 PLC Adapter", "Improve retry logic when PLC buffer acknowledges slower than 200ms.", mesTeam, demoUsers[1], [mesLine1], [plant1], ChangeCategory.Normal, ImpactLevel.BriefInterruption, RiskLevel.Medium, "https://git.internal/mes/plc/merge/219", "MES #219", 72, ""),
            (23, 6, 30, "EDI Partner Certificate Renewal", "Rotate TLS client certificate for automotive tier-1 EDI endpoint.", ediTeam, demoUsers[4], [ediGw], [globalSite], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/edi/certs/merge/77", "EDI #77", 96, ""),
            (22, 17, 90, "Primary SQL Cluster Index Maintenance", "Rebuild fragmented indexes on ERP and WMS order tables.", infraTeam, demoUsers[3], [dbCluster, erpCore, wmsCore], [globalSite], ChangeCategory.Normal, ImpactLevel.MaintenanceWindow, RiskLevel.Medium, "https://git.internal/platform/db/merge/140", "Platform #140", 120, ""),
            (21, 12, 25, "Hotfix: Label Printer UTF-8 Escaping", "Immediate fix for special characters in customer shipping labels.", mesTeam, demoUsers[1], [mesLabel], [plant1, plant2], ChangeCategory.Emergency, ImpactLevel.BriefInterruption, RiskLevel.High, "https://tracker.internal/browse/MES-901", "Ticket MES-901", 2, ""),
            (20, 7, 30, "ERP Cost Center Validation Rule", "Enforce valid plant cost center on manual journal postings.", erpTeam, demoUsers[0], [erpCore], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://tracker.internal/browse/ERP-4410", "Ticket ERP-4410", 72, ""),
            (19, 17, 30, "WMS Sprint Release 2026.48", "Deploy picking route optimization and pallet consolidation rules.", wmsTeam, demoUsers[2], [wmsCore], [plant2], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/wms/core/merge/204", "WMS #204", 96, ""),
            (18, 6, 45, "Portal Shift Handover Export", "Add PDF export for shift supervisor handover logs.", infraTeam, demoUsers[3], [portalInt], [globalSite], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/platform/portal/merge/61", "Platform #61", 48, ""),
            (17, 18, 30, "Billing Microservice Tax Rate Table", "Load updated regional VAT table for Q4 export invoices.", erpTeam, demoUsers[0], [apiBilling, erpCore], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Medium, "https://git.internal/erp/billing/merge/180", "Repo #180", 72, ""),
            (16, 7, 30, "MES Line 1 Cycle Time Telemetry", "Emit sub-second cycle duration metrics to BI warehouse.", mesTeam, demoUsers[1], [mesLine1, biDwh], [plant1, hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://git.internal/mes/telemetry/merge/95", "MES #95", 72, ""),
            (13, 14, 30, "Emergency VAT Rounding Fix", "Fix rounding discrepancy on multi-currency export invoices during closing.", erpTeam, demoUsers[0], [erpCore, apiBilling], [hq], ChangeCategory.Emergency, ImpactLevel.None, RiskLevel.High, "https://tracker.internal/browse/ERP-4490", "Ticket ERP-4490", 3, "Approved by Finance Director for month-end closing"),
            (13, 8, 20, "Freeze Exception: Regulatory EDI Schema", "Add mandatory customs tariff field required by carrier.", ediTeam, demoUsers[4], [ediGw, erpCore], [globalSite], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Medium, "https://tracker.internal/browse/ERP-4492", "Ticket ERP-4492", 36, "Carrier deadline requires immediate compliance"),
            (11, 17, 45, "Auth SSO Key Rotation", "Rotate internal token signing keys across Order and Portal services.", infraTeam, demoUsers[3], [authSso, apiOrders, portalInt], [globalSite], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Medium, "https://git.internal/platform/sso/merge/67", "Platform #67", 96, ""),
            (10, 6, 30, "WMS High-Bay Crane Heartbeat Tuning", "Increase telemetry timeout from 3s to 5s to eliminate false alarms.", wmsTeam, demoUsers[2], [wmsCore], [plant2], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://git.internal/wms/crane/merge/118", "WMS #118", 72, ""),
            (9, 18, 60, "DB Cluster Connection Pool Upgrade", "Increase max pooled connections and enable read-replica routing for BI.", infraTeam, demoUsers[3], [dbCluster, biDwh], [globalSite], ChangeCategory.Normal, ImpactLevel.BriefInterruption, RiskLevel.Medium, "https://git.internal/platform/db/merge/155", "Platform #155", 120, ""),
            (8, 7, 30, "Order Ingestion Idempotency Key", "Prevent duplicate order creation on flaky mobile client retries.", erpTeam, demoUsers[0], [apiOrders], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://git.internal/erp/orders/merge/345", "Repo #345", 48, ""),
            (7, 17, 30, "WMS Sprint Release 2026.50", "Enable batch wave picking for express shipping lanes.", wmsTeam, demoUsers[2], [wmsCore], [plant2], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/wms/core/merge/225", "WMS #225", 96, ""),
            (6, 16, 40, "MES Label & Line 1 Sync Queue", "Unify barcode queue serialization between Line 1 and label spooler.", mesTeam, demoUsers[1], [mesLine1, mesLabel], [plant1], ChangeCategory.Normal, ImpactLevel.BriefInterruption, RiskLevel.Medium, "https://git.internal/mes/labels/merge/301", "MES #301", 72, ""),
            (5, 6, 30, "Plant 2 Wi-Fi Controller Firmware", "Apply stability patch to warehouse handheld access point controllers.", infraTeam, demoUsers[3], [netCore], [plant2], ChangeCategory.Standard, ImpactLevel.BriefInterruption, RiskLevel.Low, "https://git.internal/platform/net/merge/102", "Platform #102", 72, ""),
            (4, 15, 25, "BI Scrap Rate Dashboard Query Fix", "Correct scrap percentage aggregation for partial shifts.", biTeam, demoUsers[5], [biDwh], [hq], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/bi/dash/merge/58", "BI #58", 48, ""),
            (3, 18, 30, "EDI Retry Dead-Letter Monitoring", "Expose dead-letter queue count to internal operations portal.", ediTeam, demoUsers[4], [ediGw, portalInt], [globalSite], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://git.internal/edi/monitor/merge/91", "EDI #91", 72, ""),
            (3, 10, 20, "Hotfix: Order API Memory Leak", "Patch unclosed HTTP stream in order attachment parser.", erpTeam, demoUsers[0], [apiOrders], [hq], ChangeCategory.Emergency, ImpactLevel.BriefInterruption, RiskLevel.High, "https://git.internal/erp/orders/merge/360", "Repo #360", 1, ""),
            (2, 16, 30, "ERP Purchase Order Approval Workflow", "Add secondary threshold approval for capex purchase orders.", erpTeam, demoUsers[0], [erpCore], [hq], ChangeCategory.Normal, ImpactLevel.None, RiskLevel.Low, "https://tracker.internal/browse/ERP-4521", "Ticket ERP-4521", 72, ""),
            (1, 20, 30, "MES Line 1 Shift Calendar 2027", "Import 2027 shift calendar and holiday schedules.", mesTeam, demoUsers[1], [mesLine1], [plant1], ChangeCategory.Standard, ImpactLevel.None, RiskLevel.Low, "https://tracker.internal/browse/MES-940", "Ticket MES-940", 96, "")
        };

        foreach (var p in pastSpecs)
        {
            var start = now.Date.AddDays(-p.DaysAgo).AddHours(p.Hour);
            var end = start.AddMinutes(p.DurMin);
            AddChange(
                p.Title, p.Summary, p.Team.Id, p.Team.Name, p.Actor, p.Sys, p.Sites,
                p.Cat, ChangeStatus.Completed, start, end, end,
                p.Imp, p.Imp == ImpactLevel.None ? 0 : Math.Min(15, p.DurMin),
                p.Risk, TestStatus.TestedOnStaging, RollbackCapability.AutomatedOrSimple,
                "Revert deployment tag to previous stable image.",
                p.Link, p.Label, p.LeadHrs, p.Freeze);
        }

        // 4 Rolled-back / Incident-causing changes (2 within last 48h for Incident Lookup demos!)
        AddChange(
            "WMS DB Connection Pool Shrink",
            "Reduced idle connection pool size on shared DB cluster during off-peak.",
            infraTeam.Id, infraTeam.Name, demoUsers[3], [dbCluster], [globalSite],
            ChangeCategory.Normal, ChangeStatus.RolledBack,
            now.AddDays(-15).AddHours(-2), now.AddDays(-15).AddHours(-1), now.AddDays(-15).AddHours(-1),
            ImpactLevel.None, 0, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Restore connection pool config to 150 max.",
            "https://git.internal/platform/db/merge/148", "Platform #148",
            48, "", causedIncident: true,
            incidentUrl: "https://tracker.internal/browse/INC-804",
            incidentNotes: "Triggered WMS connection exhaustion during morning shift start.");

        AddChange(
            "Order Service Async Batching",
            "Changed synchronous order confirmation to 5-second micro-batching.",
            erpTeam.Id, erpTeam.Name, demoUsers[0], [apiOrders, apiBilling], [hq],
            ChangeCategory.Normal, ChangeStatus.RolledBack,
            now.AddDays(-9).AddHours(-3), now.AddDays(-9).AddHours(-2), now.AddDays(-9).AddHours(-2),
            ImpactLevel.None, 0, RiskLevel.High, TestStatus.Untested,
            RollbackCapability.ManualStepsRequired, "Disable batching feature flag and drain pending queue.",
            "https://git.internal/erp/orders/merge/338", "Repo #338",
            24, "", causedIncident: true,
            incidentUrl: "https://tracker.internal/browse/INC-819",
            incidentNotes: "Delayed invoice generation for express shipments.");

        // Within last 36 hours on EDI-GW (1-hop upstream of MES-LINE1, 2-hop upstream of MES-LABEL!)
        AddChange(
            "EDI XML Parser Strict Encoding Update",
            "Enabled strict schema validation on inbound shopfloor and warehouse messages.",
            ediTeam.Id, ediTeam.Name, demoUsers[4], [ediGw], [globalSite],
            ChangeCategory.Normal, ChangeStatus.Completed,
            now.AddHours(-28), now.AddHours(-27), now.AddHours(-27),
            ImpactLevel.None, 0, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Toggle strict schema validation flag off and restart EDI worker.",
            "https://git.internal/edi/parser/merge/96", "EDI #96",
            48, "", causedIncident: true,
            incidentUrl: "https://tracker.internal/browse/INC-842",
            incidentNotes: "Rejected legacy MES Line 1 confirmation payloads containing trailing whitespace.");

        // Within last 12 hours on MES-LABEL
        AddChange(
            "Label Template Barcode Density Adjustment",
            "Updated ZPL template DPI settings for high-speed pallet printers.",
            mesTeam.Id, mesTeam.Name, demoUsers[1], [mesLabel], [plant1, plant2],
            ChangeCategory.Normal, ChangeStatus.RolledBack,
            now.AddHours(-12), now.AddHours(-11), now.AddHours(-11),
            ImpactLevel.BriefInterruption, 5, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Restore ZPL template v14 from config repo.",
            "https://git.internal/mes/labels/merge/308", "MES #308",
            36, "", causedIncident: false);

        // 3 Overdue Approved changes (including 2 for adminTeamId so PendingFeedbackBanner shows immediately!)
        AddChange(
            "Portal Maintenance Banner Update",
            "Publish scheduled year-end inventory notice on internal operations portal.",
            adminTeamId, defaultTeam?.Name ?? "General IT", primaryActor, [portalInt], [globalSite],
            ChangeCategory.Standard, ChangeStatus.Approved,
            now.AddHours(-8), now.AddHours(-7), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.VerifiedInProductionLike,
            RollbackCapability.AutomatedOrSimple, "Revert banner config JSON.",
            "https://git.internal/platform/portal/merge/74", "Platform #74", 48);

        AddChange(
            "Auth & Order Service Health Endpoint Hardening",
            "Restrict internal readiness metrics endpoints to cluster subnet.",
            adminTeamId, defaultTeam?.Name ?? "General IT", primaryActor, [authSso, apiOrders], [globalSite],
            ChangeCategory.Normal, ChangeStatus.Approved,
            now.AddHours(-5), now.AddHours(-4), null,
            ImpactLevel.None, 0, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Restore ingress network policy.",
            "https://git.internal/platform/sso/merge/79", "Platform #79", 48);

        AddChange(
            "BI Warehouse Staging Table Cleanup",
            "Drop deprecated 2024 staging tables to reclaim 120 GB disk space.",
            biTeam.Id, biTeam.Name, demoUsers[5], [biDwh], [hq],
            ChangeCategory.Standard, ChangeStatus.Approved,
            now.AddHours(-16), now.AddHours(-15), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.NotApplicable,
            RollbackCapability.NoDirectRollback, "Restore from nightly snapshot if needed.",
            "https://git.internal/bi/dwh/merge/63", "BI #63", 72);

        // 9 Upcoming Scheduled changes (next 1..7 days, including overlaps, freeze conflict, NeedsClarification, DiscussionRequested)
        var tomorrow10 = now.Date.AddDays(1).AddHours(10);
        AddChange(
            "ERP Core Ledger Patch & Billing Sync",
            "Apply cumulative tax calculation patch across ERP Core and Billing service.",
            erpTeam.Id, erpTeam.Name, demoUsers[0], [erpCore, apiBilling], [hq, globalSite],
            ChangeCategory.Normal, ChangeStatus.Scheduled,
            tomorrow10, tomorrow10.AddHours(1), null,
            ImpactLevel.MaintenanceWindow, 30, RiskLevel.High, TestStatus.TestedOnStaging,
            RollbackCapability.ManualStepsRequired, "Restore pre-patch DB snapshot and redeploy billing v3.8.",
            "https://tracker.internal/browse/ERP-4550", "Ticket ERP-4550", 72);

        // Deliberate overlap with tomorrow 10:00 on dependent system EDI-GW
        AddChange(
            "EDI Gateway Queue Consumer Upgrade",
            "Upgrade message broker client library to fix reconnect stalls.",
            ediTeam.Id, ediTeam.Name, demoUsers[4], [ediGw], [globalSite],
            ChangeCategory.Normal, ChangeStatus.Scheduled,
            tomorrow10.AddMinutes(15), tomorrow10.AddMinutes(60), null,
            ImpactLevel.BriefInterruption, 5, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Roll back container tag to v2.4.1.",
            "https://git.internal/edi/gw/merge/104", "EDI #104", 48,
            discussionRequested: true);

        AddChange(
            "MES Assembly Line 1 & Label Spooler Upgrade",
            "Deploy synchronized work-order printing pipeline across Line 1 and label service.",
            mesTeam.Id, mesTeam.Name, demoUsers[1], [mesLine1, mesLabel], [plant1],
            ChangeCategory.Normal, ChangeStatus.NeedsClarification,
            now.Date.AddDays(2).AddHours(6), now.Date.AddDays(2).AddHours(7), null,
            ImpactLevel.BriefInterruption, 10, RiskLevel.High, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Switch active deployment slot back to v5.1.",
            "https://tracker.internal/browse/MES-955", "Ticket MES-955", 48);

        AddChange(
            "DB Cluster Minor Engine Patch",
            "Apply minor security update on PostgreSQL cluster nodes with rolling failover.",
            infraTeam.Id, infraTeam.Name, demoUsers[3], [dbCluster], [globalSite],
            ChangeCategory.Normal, ChangeStatus.Scheduled,
            now.Date.AddDays(2).AddHours(20), now.Date.AddDays(2).AddHours(22), null,
            ImpactLevel.BriefInterruption, 5, RiskLevel.High, TestStatus.VerifiedInProductionLike,
            RollbackCapability.ManualStepsRequired, "Promote standby replica and pin engine version.",
            "https://git.internal/platform/db/merge/168", "Platform #168", 96);

        // Scheduled inside future HardFreeze (Day +4) with FreezeExceptionReason
        AddChange(
            "WMS Emergency Inventory Scanner Patch",
            "Fix battery drain regression on warehouse scanners ahead of physical stocktake.",
            wmsTeam.Id, wmsTeam.Name, demoUsers[2], [wmsCore], [plant2],
            ChangeCategory.Normal, ChangeStatus.Scheduled,
            now.Date.AddDays(4).AddHours(7), now.Date.AddDays(4).AddHours(8), null,
            ImpactLevel.None, 0, RiskLevel.Medium, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Re-push previous scanner APK profile.",
            "https://git.internal/wms/scanner/merge/130", "WMS #130", 48,
            freezeReason: "Required to keep warehouse scanners operational during stocktake");

        AddChange(
            "Order Ingestion Rate Limiter Config",
            "Tune burst rate limits for internal B2B batch imports.",
            erpTeam.Id, erpTeam.Name, demoUsers[0], [apiOrders], [hq],
            ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.Date.AddDays(2).AddHours(14), now.Date.AddDays(2).AddHours(14).AddMinutes(30), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Revert config map.",
            "https://git.internal/erp/orders/merge/372", "Repo #372", 48);

        AddChange(
            "Portal Dark Mode Accessibility Contrast Update",
            "Adjust shift calendar contrast ratios on operations portal.",
            infraTeam.Id, infraTeam.Name, demoUsers[3], [portalInt], [globalSite],
            ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.Date.AddDays(2).AddHours(15), now.Date.AddDays(2).AddHours(15).AddMinutes(30), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Revert CSS bundle.",
            "https://git.internal/platform/portal/merge/82", "Platform #82", 48);

        AddChange(
            "BI Warehouse Holiday Calendar Dimension",
            "Load 2027 manufacturing plant calendar into reporting warehouse.",
            biTeam.Id, biTeam.Name, demoUsers[5], [biDwh], [hq],
            ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.Date.AddDays(2).AddHours(16), now.Date.AddDays(2).AddHours(16).AddMinutes(30), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "Restore dimension table backup.",
            "https://git.internal/bi/etl/merge/71", "BI #71", 48,
            discussionRequested: true);

        AddChange(
            "Core Network Firewall Rule Cleanup",
            "Remove decommissioned test-lab VLAN routes from core firewall.",
            infraTeam.Id, infraTeam.Name, demoUsers[3], [netCore], [plant1, plant2, hq],
            ChangeCategory.Standard, ChangeStatus.Scheduled,
            now.Date.AddDays(7).AddHours(6), now.Date.AddDays(7).AddHours(7), null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.NotApplicable,
            RollbackCapability.AutomatedOrSimple, "Re-apply saved firewall ruleset.",
            "https://git.internal/platform/net/merge/115", "Platform #115", 96);

        // 4 Team Drafts (including 2 for adminTeamId so Team Drafts tab is populated immediately!)
        AddChange(
            "Distributed Tracing Correlation Header",
            "Propagate correlation IDs across Order Ingestion, Billing, and EDI Gateway.",
            adminTeamId, defaultTeam?.Name ?? "General IT", primaryActor, [apiOrders, apiBilling, ediGw], [globalSite],
            ChangeCategory.Normal, ChangeStatus.Draft, null, null, null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "",
            "https://git.internal/erp/orders/merge/380", "Repo #380", 12);

        AddChange(
            "SSO MFA Grace Period Adjustment",
            "Adjust MFA token lifetime for engineering workstations.",
            adminTeamId, defaultTeam?.Name ?? "General IT", primaryActor, [authSso], [globalSite],
            ChangeCategory.Standard, ChangeStatus.Draft, null, null, null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "",
            "https://git.internal/platform/sso/merge/84", "Platform #84", 8);

        AddChange(
            "MES Line 1 Sensor Calibration Export",
            "Export hourly torque wrench calibration records to BI warehouse.",
            mesTeam.Id, mesTeam.Name, demoUsers[1], [mesLine1, biDwh], [plant1],
            ChangeCategory.Normal, ChangeStatus.Draft, null, null, null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.Untested,
            RollbackCapability.AutomatedOrSimple, "",
            "https://git.internal/mes/plc/merge/240", "MES #240", 6);

        AddChange(
            "WMS Automated Packing Slip Printer",
            "Switch Plant 2 packing slip printer queue to redundant print node.",
            wmsTeam.Id, wmsTeam.Name, demoUsers[2], [wmsCore, mesLabel], [plant2],
            ChangeCategory.Standard, ChangeStatus.Draft, null, null, null,
            ImpactLevel.None, 0, RiskLevel.Low, TestStatus.TestedOnStaging,
            RollbackCapability.AutomatedOrSimple, "",
            "https://git.internal/wms/core/merge/241", "WMS #241", 4);

        db.ChangeRequests.AddRange(changes);
        db.AuditEvents.AddRange(auditEvents);

        // 9. 3 Closed Past CAB Meetings
        var closedMeetings = new List<CabMeeting>();
        for (var w = 3; w >= 1; w--)
        {
            var meetingDate = now.Date.AddDays(-7 * w).AddHours(13);
            var weekChanges = changes
                .Where(c => c.PlannedStartUtc.HasValue
                    && c.PlannedStartUtc.Value >= meetingDate.AddDays(-2)
                    && c.PlannedStartUtc.Value <= meetingDate.AddDays(5))
                .Take(6)
                .ToList();

            var meeting = new CabMeeting
            {
                Id = Guid.NewGuid(),
                ScheduledAtUtc = meetingDate,
                StartedAtUtc = meetingDate,
                ClosedAtUtc = meetingDate.AddMinutes(35),
                Status = CabMeetingStatus.Closed,
                TimeboxSecondsPerItem = 90,
                StartedByUserId = demoUsers[0].Id,
                Notes = $"Weekly CAB session (Week -{w}). All critical systems reviewed.",
                SummaryMarkdownSnapshot = $"# CAB Meeting Summary ({meetingDate:yyyy-MM-dd HH:mm} UTC)\n\n## Approved Changes ({weekChanges.Count})\n"
                    + string.Join("\n", weekChanges.Select(c => $"- {c.Title} ({c.PlannedStartUtc:yyyy-MM-dd HH:mm} UTC)")),
                SummaryPlainTextSnapshot = $"CAB MEETING SUMMARY ({meetingDate:yyyy-MM-dd HH:mm} UTC)\nApproved: {weekChanges.Count} item(s)."
            };

            var order = 1;
            foreach (var wc in weekChanges)
            {
                meeting.Items.Add(new CabMeetingItem
                {
                    CabMeetingId = meeting.Id,
                    ChangeRequestId = wc.Id,
                    SortOrder = order++,
                    Section = wc.Category == ChangeCategory.Standard ? "For Information Only" : "Scheduled Changes",
                    Decision = CabItemDecision.Approved,
                    DecidedAtUtc = meetingDate.AddMinutes(order * 3)
                });
            }

            foreach (var t in teams)
            {
                meeting.TeamAttendances.Add(new CabMeetingTeamAttendance
                {
                    CabMeetingId = meeting.Id,
                    TeamId = t.Id,
                    ConfirmedNoChanges = !weekChanges.Any(wc => wc.SubmittingTeamId == t.Id),
                    ConfirmedAtUtc = meetingDate.AddMinutes(30)
                });
            }

            closedMeetings.Add(meeting);
        }
        db.CabMeetings.AddRange(closedMeetings);

        if (changes.Count > 0)
        {
            db.ChangeComments.Add(new ChangeComment
            {
                ChangeRequestId = changes[0].Id,
                AuthorUserId = primaryActor.Id,
                AuthorDisplayName = primaryActor.DisplayName,
                AuthorTeamName = teams.FirstOrDefault(t => t.Id == adminTeamId)?.Name ?? "IT",
                Body = "Pre-change check completed. Monitoring dashboards are ready.",
                CreatedAtUtc = now.AddDays(-2)
            });
            if (changes.Count > 1)
            {
                db.ChangeComments.Add(new ChangeComment
                {
                    ChangeRequestId = changes[1].Id,
                    AuthorUserId = primaryActor.Id,
                    AuthorDisplayName = primaryActor.DisplayName,
                    AuthorTeamName = teams.FirstOrDefault(t => t.Id == adminTeamId)?.Name ?? "IT",
                    Body = "Coordinated with operations lead for the target maintenance window.",
                    CreatedAtUtc = now.AddDays(-1)
                });
            }
        }

        // 10. 3 Change Templates
        var tpl1 = new ChangeTemplate
        {
            Name = "WMS Sprint Release",
            TeamId = wmsTeam.Id,
            DefaultCategory = ChangeCategory.Standard,
            DefaultTitle = "WMS Sprint Release",
            DefaultSummary = "Bi-weekly warehouse management feature and rule deployment.",
            DefaultRollbackNotes = "Roll back container deployment to previous sprint tag.",
            RecurrencePattern = RecurrencePattern.BiWeekly,
            DayOfWeek = DayOfWeek.Thursday,
            StartHourUtc = 17,
            StartMinuteUtc = 0,
            DurationMinutes = 30,
            AnchorDateUtc = now.Date.AddDays(-7),
            AffectedSystems = [new ChangeTemplateAffectedSystem { ManagedSystemId = wmsCore.Id }]
        };
        var tpl2 = new ChangeTemplate
        {
            Name = "Order & Billing Microservice Train",
            TeamId = erpTeam.Id,
            DefaultCategory = ChangeCategory.Normal,
            DefaultTitle = "Order & Billing Weekly Release",
            DefaultSummary = "Coordinated weekly deployment of Order Ingestion and Billing services.",
            DefaultRollbackNotes = "Revert Helm chart release across both services.",
            RecurrencePattern = RecurrencePattern.Weekly,
            DayOfWeek = DayOfWeek.Tuesday,
            StartHourUtc = 7,
            StartMinuteUtc = 0,
            DurationMinutes = 45,
            AnchorDateUtc = now.Date,
            AffectedSystems =
            [
                new ChangeTemplateAffectedSystem { ManagedSystemId = apiOrders.Id },
                new ChangeTemplateAffectedSystem { ManagedSystemId = apiBilling.Id }
            ]
        };
        var tpl3 = new ChangeTemplate
        {
            Name = "Platform Security Patchday",
            TeamId = infraTeam.Id,
            DefaultCategory = ChangeCategory.Normal,
            DefaultImpactLevel = ImpactLevel.BriefInterruption,
            DefaultDowntimeMinutes = 10,
            DefaultRiskLevel = RiskLevel.Medium,
            DefaultTitle = "Monthly Infrastructure OS Patching",
            DefaultSummary = "Apply monthly OS security updates on SQL cluster and SSO broker.",
            DefaultRollbackNotes = "Fail over to standby node and snapshot revert.",
            RecurrencePattern = RecurrencePattern.Monthly,
            DayOfWeek = DayOfWeek.Wednesday,
            StartHourUtc = 19,
            StartMinuteUtc = 0,
            DurationMinutes = 60,
            AnchorDateUtc = now.Date,
            AffectedSystems =
            [
                new ChangeTemplateAffectedSystem { ManagedSystemId = dbCluster.Id },
                new ChangeTemplateAffectedSystem { ManagedSystemId = authSso.Id }
            ]
        };
        db.ChangeTemplates.AddRange(tpl1, tpl2, tpl3);

        await db.SaveChangesAsync(cancellationToken);

        return new SampleSeedResult(
            AlreadySeeded: false,
            TeamsCreated: teams.Length,
            SystemsCreated: systems.Length,
            ChangesCreated: changes.Count,
            MeetingsCreated: closedMeetings.Count,
            Message: $"Created {teams.Length} teams, {systems.Length} systems, {changes.Count} changes across 30 days, and {closedMeetings.Count} closed CAB meetings.");
    }

    private AppUser CreateUser(string username, string displayName, string email, UserRole role, Guid teamId, DateTime now)
    {
        var user = new AppUser
        {
            Username = username,
            DisplayName = displayName,
            Email = email,
            Role = role,
            TeamId = teamId,
            IsLocalAccount = true,
            IsActive = true,
            CreatedAtUtc = now
        };
        user.PasswordHash = _passwordHasher.HashPassword(user, "DemoUser!2026");
        return user;
    }
}

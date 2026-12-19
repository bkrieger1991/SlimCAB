using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Changes;
using SlimCAB.Application.Features.Governance;
using SlimCAB.Domain.Entities;
using SlimCAB.Domain.Enums;
using SlimCAB.Infrastructure.Auth;

namespace SlimCAB.Web.Endpoints;

/// <summary>
/// Maps authenticated CSV and PDF download endpoints for QM reporting and audits.
/// </summary>
public static class ReportEndpoints
{
    public static IEndpointRouteBuilder MapReportEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/reports/csv", async (
            DateTime? from,
            DateTime? to,
            Guid? siteId,
            Guid? systemId,
            Guid? teamId,
            GovernanceReportService reportService,
            ICsvAuditExporter csvExporter,
            ICurrentUserAccessor currentUserAccessor,
            IAppDbContextFactory dbFactory,
            IAuditWriter auditWriter,
            CancellationToken ct) =>
        {
            var (valid, fromUtc, toUtc, error) = TryNormalizeAndValidateRange(from, to);
            if (!valid)
            {
                return Results.BadRequest(new { error });
            }

            var report = await reportService.BuildReportAsync(
                new ReportFilterQuery(fromUtc, toUtc, siteId, systemId, teamId), ct);

            await RecordExportAuditAsync(currentUserAccessor, dbFactory, auditWriter,
                $"Exported changes CSV ({fromUtc:yyyy-MM-dd} to {toUtc:yyyy-MM-dd})", Guid.Empty, ct);

            var bytes = csvExporter.ExportChangesCsv(report.AllChangesInPeriod);
            var filename = $"slimcab-changes-{fromUtc:yyyyMMdd}-{toUtc:yyyyMMdd}.csv";
            return Results.File(bytes, "text/csv; charset=utf-8", filename);
        }).RequireAuthorization(AuthPolicies.Viewer).RequireRateLimiting("reports");

        app.MapGet("/api/reports/pdf", async (
            DateTime? from,
            DateTime? to,
            Guid? siteId,
            Guid? systemId,
            Guid? teamId,
            GovernanceReportService reportService,
            IPdfManagementReportExporter pdfExporter,
            ICurrentUserAccessor currentUserAccessor,
            IAppDbContextFactory dbFactory,
            IAuditWriter auditWriter,
            CancellationToken ct) =>
        {
            var (valid, fromUtc, toUtc, error) = TryNormalizeAndValidateRange(from, to);
            if (!valid)
            {
                return Results.BadRequest(new { error });
            }

            var report = await reportService.BuildReportAsync(
                new ReportFilterQuery(fromUtc, toUtc, siteId, systemId, teamId), ct);
            var actor = await currentUserAccessor.GetCurrentUserAsync(ct);

            await RecordExportAuditAsync(currentUserAccessor, dbFactory, auditWriter,
                $"Exported management PDF report ({fromUtc:yyyy-MM-dd} to {toUtc:yyyy-MM-dd})", Guid.Empty, ct);

            var bytes = pdfExporter.ExportManagementReportPdf(report, actor?.DisplayName ?? "System");
            var filename = $"slimcab-management-report-{fromUtc:yyyyMMdd}-{toUtc:yyyyMMdd}.pdf";
            return Results.File(bytes, "application/pdf", filename);
        }).RequireAuthorization(AuthPolicies.Viewer).RequireRateLimiting("reports");

        app.MapGet("/api/changes/{id:guid}/audit.csv", async (
            Guid id,
            ChangeQueryService changeQueryService,
            ICsvAuditExporter csvExporter,
            ICurrentUserAccessor currentUserAccessor,
            IAppDbContextFactory dbFactory,
            IAuditWriter auditWriter,
            CancellationToken ct) =>
        {
            var detail = await changeQueryService.GetDetailAsync(id, ct);
            if (detail is null)
            {
                return Results.NotFound();
            }

            await RecordExportAuditAsync(currentUserAccessor, dbFactory, auditWriter,
                $"Exported single-change audit log for '{detail.Change.Title}'", id, ct);

            var bytes = csvExporter.ExportSingleChangeAuditCsv(id, detail.Change.Title, detail.AuditHistory);
            return Results.File(bytes, "text/csv; charset=utf-8", $"slimcab-audit-{id:N}.csv");
        }).RequireAuthorization(AuthPolicies.Viewer).RequireRateLimiting("reports");

        return app;
    }

    private static async Task RecordExportAuditAsync(
        ICurrentUserAccessor currentUserAccessor,
        IAppDbContextFactory dbFactory,
        IAuditWriter auditWriter,
        string summary,
        Guid entityId,
        CancellationToken ct)
    {
        var actor = await currentUserAccessor.GetCurrentUserAsync(ct);
        if (actor is null) return;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        auditWriter.Record(
            db,
            AuditEventType.ReportExported,
            entityId == Guid.Empty ? "GovernanceReport" : nameof(ChangeRequest),
            entityId,
            actor,
            summary,
            changeRequestId: entityId == Guid.Empty ? null : entityId);
        await db.SaveChangesAsync(ct);
    }

    private const double MaxReportRangeDays = 1096;

    private static (bool IsValid, DateTime FromUtc, DateTime ToUtc, string? Error) TryNormalizeAndValidateRange(DateTime? from, DateTime? to)
    {
        var now = DateTime.UtcNow;
        var toUtc = to.HasValue ? DateTime.SpecifyKind(to.Value, DateTimeKind.Utc) : now.AddDays(1);
        var fromUtc = from.HasValue ? DateTime.SpecifyKind(from.Value, DateTimeKind.Utc) : now.AddDays(-30);

        if (fromUtc > toUtc)
        {
            return (false, fromUtc, toUtc, "'from' date must be on or before 'to' date.");
        }

        if ((toUtc - fromUtc).TotalDays > MaxReportRangeDays)
        {
            return (false, fromUtc, toUtc, $"Report date range cannot exceed {(int)MaxReportRangeDays} days.");
        }

        return (true, fromUtc, toUtc, null);
    }
}
